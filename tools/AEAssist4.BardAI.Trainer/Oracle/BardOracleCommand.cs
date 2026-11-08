using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `oracle` 子命令：给"150 秒无轴单体木桩"算一个可执行的上界方案。
///
/// <para>
/// **它不训练、不改包**，只做三件事：
/// </para>
/// <list type="number">
/// <item><description>用训练器同款跑道（<see cref="TrainingWorld"/>）建世界，发一帧，把当帧事实
/// 投影成 <see cref="PlannerState"/>（起点就是生产起手那一刻，而不是 <c>CreateStart</c> 的满资源夹具）；</description></item>
/// <item><description>用 <see cref="BardOracleBeam"/> 在**完整候选域**（关掉内核的战术剪枝）上做束搜索，
/// 每一步都由 <see cref="BardPlanningKernel.Apply"/> 结算；</description></item>
/// <item><description>把方案摊成 <c>(t, action id)</c> 序列，交给 <c>SequenceRotationHost</c> 在同一个世界里
/// 重放，拿真实世界读数对账。</description></item>
/// </list>
/// <para>
/// **搜索分与回放读数必须分开报**：前者是内核的期望伤害口径，后者是世界真的打出来的数。两者的偏差
/// 就是"模型漂移"，阈值按计划 ≤2%；超了就是内核事实表与世界的分叉，不是方案的问题。
/// </para>
/// <para>
/// 方案本身落盘为 JSONL（首行元数据，其后每行一个动作），供 Phase 2 的逐槽差距分解与 Phase 3 的
/// 模仿标签使用。
/// </para>
/// </summary>
public static class BardOracleCommand
{
    /// <summary>木桩场时长：与真机那场 150 秒同口径。</summary>
    public const int DummyDurationMs = 150_000;

    /// <summary>搜索视界相对起点多给 1 秒余量，避免末发被视界裁掉。</summary>
    private const int HorizonPadMs = 1_000;

    /// <summary>默认 GCD 时长（毫秒）：帧里的窗口读不到时用它兜底，与内核的默认周期同源。</summary>
    private const long DefaultGcdDurationMs = 2_500;

    /// <summary>纯填充（爆发射击）：方案行因缺 proc 打不出来时用它顶上那一格 GCD。</summary>
    private const uint BurstShotId = 16_495;

    /// <summary>跑一次 oracle；返回进程退出码（0 = 有可交方案，2 = 用法/环境不满足）。</summary>
    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.AllowResearch)
        {
            Console.Error.WriteLine("oracle is a research command: pass --allow-research.");
            return 2;
        }

        TrainingWorld.Configure(allowResearch: true);
        var start = ProjectStart(out _);

        // 起手帧的 GCD 剩余读不到（还没交过第一发），而内核把"未知"当"没有合法 GCD"。
        // 木桩起手在真实玩法里就是"GCD 转好、可以立刻交"，所以这里把未知归一成 0；
        // 不这么做，候选域只剩 Wait，搜索会交出一条"全程不出手"的假上界。
        if (start.GcdRemainingUnknown)
        {
            start.GcdRemainingMs = 0;
            start.GcdRemainingUnknown = false;
        }

        if (start.GcdDurationMs <= 0)
            start.GcdDurationMs = DefaultGcdDurationMs;

        // 起手帧里"动画锁还剩多久"没有读数，而内核把未知当"不能交任何动作"。木桩起手没有动画锁，
        // 归一成 0（同 `GcdRemainingUnknown` 的理由）。
        if (start.AnimationLockUnknown)
        {
            start.AnimationLockRemainingMs = 0;
            start.AnimationLockUnknown = false;
        }

        // 编织容量是**宿主当帧**的读数，答案永远是"这一帧还能塞几个"。离线求上界时它不在场：
        // 内核用 GCD/动画锁自己排织入，把窗口读数带进来只会按"起手这一格是 0"锁死全部 oGCD。
        start.WeaveCapacityKnown = false;

        var horizonMs = start.NowMs + DummyDurationMs + HorizonPadMs;
        var kernel = new BardPlanningKernel(
            horizonMs,
            animationLockMs: 600,
            pruneCandidateDomain: false);

        List<OracleMove> moves;
        float searchScore;
        int rounds;
        long truncatedRounds;
        string mode;
        if (options.OracleScript)
        {
            moves = BardOracleScript.Build(kernel, start, horizonMs, out searchScore, out _);
            rounds = moves.Count;
            truncatedRounds = 0;
            mode = "script";
            if (moves.Count == 0)
            {
                Console.Error.WriteLine("oracle: the script produced no action.");
                return 2;
            }
        }
        else
        {
            var beam = BardOracleBeam.Search(kernel, start, horizonMs);
            if (!beam.Complete)
            {
                Console.Error.WriteLine("oracle: no complete path reached the horizon.");
                return 2;
            }

            moves = beam.Moves;
            searchScore = beam.Score;
            rounds = beam.Rounds;
            truncatedRounds = beam.TruncatedRounds;
            mode = "beam";
        }

        var rows = BuildRows(moves, start.NowMs);
        WriteArtifact(rows, mode, searchScore, rounds, truncatedRounds, horizonMs);

        // 回放：同一份跑道、同一份动作序列，但由世界回答"就绪了吗"。
        // 时刻照抄方案（`sequential: false`）：世界按记录时刻放行，落后超过 6 秒的行会被丢弃，
        // 这个丢弃数正是"这份方案的时序在世界里站不站得住"的读数。
        SequenceRotationHost? replay = null;
        var gcdGateCalls = 0;
        var gcdGateOpen = 0;
        var weaveGateCalls = 0;
        var weaveGateOpen = 0;
        var runner = new BardEpisodeRunner(
            world =>
            {
                // 与产线 `--ai-run` 同一份队伍支援窗（120 s 周期、[5 s, 25 s) ×1.15）：
                // 不加这一条，oracle 的读数天然比产线低一截，两边根本不可比。
                world.DeclareParty(SimulatedPartySpec.Default);
                // 确认式驱动：车道是否真的能接这一发，按世界读数回答，而不是按记录时刻猜。
                var weavesThisGcd = 0;
                var lastGcdRemaining = 0f;
                bool GcdFree()
                {
                    var remaining = world.GetRemainingGCDMs();
                    if (remaining > lastGcdRemaining)
                        weavesThisGcd = 0;
                    lastGcdRemaining = remaining;
                    var open = remaining == 0 && world.AnimationLock == 0;
                    gcdGateCalls++;
                    if (open) gcdGateOpen++;
                    return open;
                }

                bool WeaveFree()
                {
                    var remaining = world.GetRemainingGCDMs();
                    if (remaining > lastGcdRemaining)
                        weavesThisGcd = 0;
                    lastGcdRemaining = remaining;
                    var open = world.AnimationLock == 0 && remaining > 0 && weavesThisGcd < 2;
                    weaveGateCalls++;
                    if (open)
                    {
                        weaveGateOpen++;
                        weavesThisGcd++;
                    }

                    return open;
                }

                replay = new SequenceRotationHost(
                    rows,
                    id => world.IsReady(id),
                    sequential: true,
                    gcdWindow: GcdFree,
                    weaveWindow: WeaveFree,
                    gcdFillIn: BurstShotId);
                return replay;
            },
            gcdDurationMs: DefaultGcdDurationMs);
        var outcome = runner.Run(
            new EpisodeOptions(DurationMs: DummyDurationMs),
            new EpisodeScenario("oracle-dummy-150", DurationMs: DummyDurationMs));

        var expected = (double)outcome.ExpectedDamage;
        var deviation = expected <= 0d ? double.NaN : (searchScore - expected) / expected;

        Console.WriteLine(
            $"oracle: mode={mode} moves={moves.Count} rows={rows.Count} "
            + $"rounds={rounds} truncatedRounds={truncatedRounds}");
        Console.WriteLine(
            $"oracle search: score={searchScore:0} expected={outcome.ExpectedDamage:0} "
            + $"deviation={deviation:P2} (threshold 2%)");
        Console.WriteLine(
            $"oracle replay: damage={outcome.DamageDealt:0} potency={outcome.TotalPotency:0} "
            + $"gcd={outcome.GcdSubmissions} ogcd={outcome.OgcdSubmissions} dotUptime={outcome.DotUptime:P1} "
            + $"buffDmg={outcome.BuffCoveredDamageRatio:P1}");
        Console.WriteLine($"oracle actions: {outcome.DescribeActions()}");
        if (replay is not null)
        {
            Console.WriteLine(
                $"oracle replay ledger: rows={rows.Count} gcd={replay.GcdTotal} ogcd={replay.OgcdTotal} "
                + $"submitted={replay.Submitted} dropped={replay.Dropped} delayed={replay.Delayed} "
                + $"pending={replay.Pending} skipped={replay.Skipped} reconciles={replay.Reconciles} filled={replay.FilledIn}");
            Console.WriteLine(
                $"oracle replay gates: gcdOpen={gcdGateOpen}/{gcdGateCalls} weaveOpen={weaveGateOpen}/{weaveGateCalls}");
        }
        if (outcome.ActionCoverage.Count > 0)
            Console.WriteLine($"oracle {outcome.DescribeCoverage()}");
        Console.WriteLine($"oracle artifact: {ArtifactPath()}");
        return 0;
    }

    // 起点：发一帧（空 rotation → 不产生任何决策），再用**生产投影**把它折成规划起点。
    // 不直接用 `CreateStart`：那是满复唱/满资源的训练夹具，会把"开场就有灵魂之声"编进上界里。
    private static PlannerState ProjectStart(out CombatFrame frame)
    {
        var world = TrainingWorld.Create(pullReady: true);
        var idle = new SequenceRotationHost([], _ => false);
        var pump = new WorldFramePump(world, idle);
        var captured = default(CombatFrame);
        var got = false;

        pump.Run(
            durationMs: 200,
            stepMs: 100,
            evaluationsPerStep: 1,
            onFrame: value =>
            {
                if (got)
                    return;
                captured = value;
                got = true;
            },
            stop: () => got);

        if (!got)
            throw new InvalidOperationException("oracle: the first frame was never published.");

        frame = captured;
        var kernel = new BardPlanningKernel(DummyDurationMs + HorizonPadMs, animationLockMs: 600);
        var observation = new BardObservation();
        observation.Refresh(captured);
        return new BardStateProjector().Project(kernel, observation, captured);
    }

    // 把方案摊成可重放的行：只保留真正交出去的动作（等待步不占行）。
    //
    // 时刻**不照抄搜索时刻**：内核的 GCD 是"军神里会掉到 2.2 秒"的那套算术，回放世界只认它自己的面板，
    // 照抄会让每一行都比世界早一点点，`delayed` 累积、超过 6 秒就整行丢弃（实测 77 行只落下 66 行）。
    // 所以这里按"序列"排时间：一个 GCD 一格（2.5 秒），落在同一格里的 oGCD 依次插在 +600 / +1200 毫秒。
    private static List<FflogsReferenceSequence.ActionRow> BuildRows(
        List<OracleMove> moves,
        long startMs)
    {
        const long gcdFloorMs = 2_500;
        const long lockMs = 600;
        const long tailGuardMs = 1_000;

        var rows = new List<FflogsReferenceSequence.ActionRow>(moves.Count);
        var cellStartMs = startMs;
        var weaveIndex = 0;
        foreach (var move in moves)
        {
            if (move.ActionId == 0)
                continue;

            long atMs;
            if (move.Kind == PlanActionKind.Gcd)
            {
                cellStartMs += gcdFloorMs;
                weaveIndex = 0;
                atMs = cellStartMs;
            }
            else
            {
                weaveIndex++;
                atMs = cellStartMs + (lockMs * weaveIndex);
            }

            // 尾巴放不下的行不排：排了也只会成为 pending，反而让账目看起来像"方案超长"。
            if (atMs - startMs > DummyDurationMs - tailGuardMs)
                continue;

            rows.Add(new FflogsReferenceSequence.ActionRow
            {
                T = atMs - startMs,
                Id = move.ActionId,
                Name = BardActions.TryFindByCanonicalId((uint)move.ActionId, out var known)
                    ? BardActions.Of(known).Key.Value
                    : move.ActionId.ToString(),
                Kind = move.Kind == PlanActionKind.Gcd ? "gcd" : "ogcd",
                Mapped = true,
                Target = "boss",
            });
        }

        return rows;
    }

    private static string ArtifactPath() =>
        Path.Combine(RepositoryRoot.Find(), "artifacts", "oracle", "dummy-150.jsonl");

    // 首行元数据 + 每行一个动作。写文件失败只告警，不影响读数（命令仍可当一次性查询用）。
    private static void WriteArtifact(
        List<FflogsReferenceSequence.ActionRow> rows,
        string mode,
        float score,
        int rounds,
        long truncatedRounds,
        long horizonMs)
    {
        var path = ArtifactPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writer = new StreamWriter(path);
            writer.WriteLine(
                $"{{\"kind\":\"oracle\",\"mode\":\"{mode}\",\"horizonMs\":{horizonMs},\"rounds\":{rounds},"
                + $"\"actions\":{rows.Count},\"score\":{score:0.###},"
                + $"\"truncatedRounds\":{truncatedRounds}}}");
            foreach (var row in rows)
            {
                writer.WriteLine(
                    $"{{\"t\":{row.T},\"id\":{row.Id},\"key\":\"{row.Name}\",\"kind\":\"{row.Kind}\"}}");
            }
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"oracle: artifact write failed: {error.Message}");
        }
    }
}
