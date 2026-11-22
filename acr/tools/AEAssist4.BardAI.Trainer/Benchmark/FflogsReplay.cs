using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 FFLogs parse 的重放：把归一化后的施法序列交给 <see cref="SequenceRotationHost"/>，
/// 用生产调度器 + 模拟世界跑满这条 parse 的时长，返回原始威力与提交账。
///
/// 这条路径记的是 **objective v2 的口径**（历史）：指标是 `TotalPotency`（不含增伤/暴击/信念，与 ACT 的 potency
/// 同口径），不是伤害——参考序列是 cast-only 行，不含 `damage` 事件，伤害读不出来；重放环境的
/// `TotalDamageDealt` 只给保真度当旁证（`aDPS × 时长` 的对照），不进目标。**现行目标函数见
/// `acr/docs/contracts/objective-v3.md`**：`WeightedPotency = Σ 威力 × 增伤倍率`，v2 的原始威力读数与之不可比。
///
/// 同一个世界：每条 parse 都从 `TrainingWorld.Create(pullReady: true)` 的跑道开局、把同一条
/// boss 轴装进世界、时长取 parse 自己的 `durationMs`；除了 "谁做决策" 换成序列重放，其余
/// （帧发布、窗口、提交、结算）与训练/评测是同一条管线。
///
/// 给了 <see cref="SimulatedProcScript"/> 时，脚本在世界建好之后、推演开始之前声明进去
/// （`DeclareProcScript`）：鹰眼/诗心从此是这份脚本，而不是世界的内置节拍——重放的两跑因此可以
/// 在"同一套运气"下逐位比较。没给（null）= 保持既有行为。
/// </summary>
public static class FflogsReplay
{
    /// <summary>强制时刻重放：到点就交、不等待；返回每次尝试与世界的 DoT 日志。</summary>
    public static ForceResult RunForce(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long dotPhaseMs = 0,
        long? gcdDurationMs = null,
        int stepMs = 100,
        SimulatedProcScript? procScript = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(schedule);
        var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var options = new EpisodeOptions(DurationMs: durationMs, StepMs: stepMs, EvaluationsPerStep: 2, Schedule: schedule);
        FidelityRotationHost? host = null;
        SimulatedCombatWorld? world = null;
        var runner = new BardEpisodeRunner(w =>
        {
            world = w;
            w.SetDotTickPhase(dotPhaseMs);
            w.DeclareProcScript(procScript);
            host = new FidelityRotationHost(parse.Actions, w.IsReady);
            return host;
        }, gcdDurationMs: gcdDurationMs);
        var episode = runner.Run(options, scenario);
        if (host is null || world is null)
            throw new InvalidOperationException("The fidelity runner did not build its host.");
        return new ForceResult(episode, host.Attempts, host.Skipped, world.DamageLog, world.GetGCDDurationMs());
    }

    public sealed record ForceResult(
        EpisodeResult Episode,
        IReadOnlyList<FidelityRotationHost.Attempt> Attempts,
        int Skipped,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog,
        float GcdDurationMs);

    /// <summary>
    /// 派生脚本的同口径对齐（benchmark 的 derived 路径）：先用未对齐脚本跑一次，取世界接受的 GCD 序列，
    /// 据此推出接受前缀再派生脚本，最多 3 轮；接受数不升就保留前一轮的脚本（与 <c>AlignProcScript</c> 同口径）。
    /// </summary>
    public static Result RunAligned(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        Func<IReadOnlyList<int>?, ProcScriptDeriver.Derivation> derive,
        long dotPhaseMs = 0)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(derive);

        var recordedGcdIds = parse.Actions.Where(static row => row.Kind == "gcd").Select(static row => row.Id).ToArray();
        var derivation = derive(null);
        var best = Run(parse, schedule, derivation.Script, dotPhaseMs);
        var bestDerivation = derivation;
        var bestAccepted = AcceptedGcdCount(best);

        for (var round = 0; round < 3; round++)
        {
            var accepted = AcceptedGcdIds(best);
            AcceptedGcdPrefix.Result aligned;
            try
            {
                aligned = AcceptedGcdPrefix.Build(recordedGcdIds, accepted);
            }
            catch (InvalidOperationException)
            {
                // 对位失败（重放没有按记录顺序提交）：这条 parse 保留未对齐结果，不硬凑。
                break;
            }

            var next = derive(aligned.Prefix);
            if (FidelityFightRunner.IsSameProcScript(next.Script, bestDerivation.Script))
                break;

            var rerun = Run(parse, schedule, next.Script, dotPhaseMs);
            if (AcceptedGcdCount(rerun) <= bestAccepted)
                break;

            best = rerun;
            bestDerivation = next;
            bestAccepted = AcceptedGcdCount(rerun);
        }

        return best;
    }

    private static int AcceptedGcdCount(Result result) => result.Trace.Count(static entry => entry.IsGcd);

    private static IReadOnlyList<uint> AcceptedGcdIds(Result result) =>
        result.Trace.Where(static entry => entry.IsGcd).Select(static entry => entry.ActionId).ToArray();

    /// <summary>跑一条 parse 并返回读数。<paramref name="procScript"/> 为 null = 用世界的内置 proc 节拍。</summary>
    public static Result Run(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        SimulatedProcScript? procScript = null,
        long dotPhaseMs = 0)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(schedule);

        var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
        // `EpisodeScenario.Free` 钉死 150 秒；重放必须用 parse 自己的时长（用 `with` 覆盖）。
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var options = new EpisodeOptions(DurationMs: durationMs, Schedule: schedule);

        // host 的就绪读数必须来自本场那个世界，所以由跑步器把世界交给工厂再构造。
        // 脚本也在这里落地：工厂拿到的是本场的世界，此刻还没推进过时间（setup 阶段）。
        SequenceRotationHost? sequence = null;
        SimulatedCombatWorld? capturedWorld = null;
        var runner = new BardEpisodeRunner(world =>
        {
            capturedWorld = world;
            world.SetDotTickPhase(dotPhaseMs);
            world.DeclareProcScript(procScript);
            // 两个以上时间轴目标（m2s）：日志里的 boss / boss2 按声明顺序落回第一/第二个目标；
            // 单目标轴不传解析器，行为不变。解析在提交时才读世界（工厂此刻还没装时间轴）。
            Func<string, ulong?>? resolveTarget = schedule.Timeline.Targets.Count >= 2
                ? label =>
                {
                    var targets = world.TimelineTargets;
                    var slot = label == "boss" ? 0 : 1;
                    return slot < targets.Length && targets[slot].IsPresent && targets[slot].IsTargetable
                        ? targets[slot].ObjectId
                        : null;
                }
                : null;
            sequence = new SequenceRotationHost(parse.Actions, world.IsReady, resolveTarget);
            return sequence;
        });
        var episode = runner.Run(options, scenario);
        if (sequence is null)
            throw new InvalidOperationException("The replay runner did not build its sequence host.");

        var submittedIds = new uint[episode.Trace.Count];
        for (var index = 0; index < submittedIds.Length; index++)
            submittedIds[index] = episode.Trace[index].ActionId;

        // 诊断用的运行边界：trace 的 `[drop]` 行在本次 Run 内先输出，这一行紧随其后收口，
        // 之间的 drop 行数应等于 dropped，才能把占比换算成逐 run 的精确归因。
        if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_REPLAY") is not null)
            Console.Error.WriteLine($"[run] rank={parse.Rank} submitted={sequence.Submitted} dropped={sequence.Dropped} delayed={sequence.Delayed}");

        return new Result(
            Rank: parse.Rank,
            Player: parse.Player,
            Server: parse.Server,
            DurationMs: parse.DurationMs,
            TotalPotency: episode.TotalPotency,
            TotalDamageDealt: episode.DamageDealt,
            GcdCount: episode.GcdSubmissions,
            OgcdCount: episode.OgcdSubmissions,
            GcdSubmitted: sequence.GcdSubmitted,
            GcdTotal: sequence.GcdTotal,
            OgcdSubmitted: sequence.OgcdSubmitted,
            OgcdTotal: sequence.OgcdTotal,
            DotUptime: episode.DotUptime,
            Submitted: sequence.Submitted,
            Delayed: sequence.Delayed,
            Dropped: sequence.Dropped,
            Skipped: sequence.Skipped,
            Pending: sequence.Pending,
            TotalActions: sequence.TotalActions,
            ADps: parse.ADps,
            RDps: parse.RDps,
            SubmittedActionIds: submittedIds,
            Trace: episode.Trace,
            DamageLog: capturedWorld?.DamageLog ?? []);
    }

    /// <summary>一组 parse 时长的中位数（AI 臂就在这个时长上跑；偶数取中间两个的平均）。</summary>
    public static long MedianDurationMs(IReadOnlyList<FflogsReferenceSequence> parses)
    {
        ArgumentNullException.ThrowIfNull(parses);
        if (parses.Count == 0)
            return 0;
        var durations = new long[parses.Count];
        for (var index = 0; index < durations.Length; index++)
            durations[index] = parses[index].DurationMs;
        Array.Sort(durations);
        var middle = durations.Length / 2;
        return durations.Length % 2 == 1
            ? durations[middle]
            : (durations[middle - 1] + durations[middle]) / 2;
    }

    /// <summary>
    /// 一条 parse 的重放读数。提交账与威力分开读：`Submitted` 是 host 交出去的决策数，
    /// `GcdCount`/`TotalPotency` 是世界里真的结算出来的量——两者对不上时能看出"交了但被宿主拒了"。
    /// </summary>
    /// <param name="Rank">榜名次。</param>
    /// <param name="Player">玩家名（原文）。</param>
    /// <param name="Server">服务器名。</param>
    /// <param name="DurationMs">parse 的战斗时长。</param>
    /// <param name="TotalPotency">重放得到的总威力（原始口径）。</param>
    /// <param name="TotalDamageDealt">重放得到的总伤害（只作保真度旁证）。</param>
    /// <param name="GcdCount">世界里成功结算的 GCD 发数。</param>
    /// <param name="OgcdCount">世界里成功结算的 oGCD 发数。</param>
    /// <param name="GcdSubmitted">host 在 GCD 通道交出去的决策数。</param>
    /// <param name="GcdTotal">记录里可重放的 GCD 条目数（通道提交率的分母）。</param>
    /// <param name="OgcdSubmitted">host 在 oGCD 通道交出去的决策数。</param>
    /// <param name="OgcdTotal">记录里可重放的 oGCD 条目数（通道提交率的分母）。</param>
    /// <param name="DotUptime">两条 DoT 的覆盖率（0..1）。</param>
    /// <param name="Submitted">host 提交的决策数。</param>
    /// <param name="Delayed">至少迟到一次的动作数。</param>
    /// <param name="Dropped">落后超过阈值被丢掉的动作数。</param>
    /// <param name="Skipped">不可重放（item/unknown/unmapped）的动作数。</param>
    /// <param name="Pending">
    /// 战斗结束时还排在队里、一次都没轮到的动作数。
    /// 它与 <paramref name="Dropped"/> 不是一回事：丢弃是"落后太多被放弃"，未轮到是"根本没轮到"。
    /// 加它之前账目是漏的（每场 38–46 发无处可去），而漏账会让提交率变成一个读不出分母的量。
    /// </param>
    /// <param name="TotalActions">序列里的动作总数。</param>
    /// <param name="ADps">原 parse 的 aDPS。</param>
    /// <param name="RDps">原 parse 的 rDPS。</param>
    /// <param name="SubmittedActionIds">世界里实际结算的动作 id（按提交顺序）。</param>
    /// <param name="Trace">
    /// 世界里实际结算的逐发轨迹（时刻 / 动作 id / 是否 GCD），诊断用。
    /// 不要拿它当解析侧的时刻：它是提交成功的发、时刻是世界结算时刻；意图一致率的解析臂
    /// 已改为直接用记录（`IntentArm.FromRecordedCasts`）。
    /// </param>
    public sealed record Result(
        int Rank,
        string Player,
        string Server,
        long DurationMs,
        double TotalPotency,
        double TotalDamageDealt,
        int GcdCount,
        int OgcdCount,
        int GcdSubmitted,
        int GcdTotal,
        int OgcdSubmitted,
        int OgcdTotal,
        float DotUptime,
        int Submitted,
        int Delayed,
        int Dropped,
        int Skipped,
        int Pending,
        int TotalActions,
        double ADps,
        double RDps,
        IReadOnlyList<uint> SubmittedActionIds,
        IReadOnlyList<EpisodeTrace> Trace,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog)
    {
        /// <summary>提交率（分母含不可重放的 item/unknown）。</summary>
        public double SubmissionRate => TotalActions == 0 ? 0d : (double)Submitted / TotalActions;

        /// <summary>GCD 通道提交率。门只看这一条：oGCD 的队头阻塞是另一个问题。</summary>
        public double GcdSubmissionRate => GcdTotal == 0 ? 0d : (double)GcdSubmitted / GcdTotal;

        /// <summary>oGCD 通道提交率（诊断用；不设门）。</summary>
        public double OgcdSubmissionRate => OgcdTotal == 0 ? 0d : (double)OgcdSubmitted / OgcdTotal;

        /// <summary>`aDPS × 时长`：重放伤害的对照量（含外部团辅与普攻，重放这两个都没有）。</summary>
        public double ADpsDamage => ADps * DurationMs / 1000d;

        /// <summary>重放伤害 / `aDPS × 时长`；分母为 0 时返回 0。</summary>
        public double FidelityRatio => ADpsDamage <= 0 ? 0d : TotalDamageDealt / ADpsDamage;

        /// <summary>账目是否闭合：<c>total = submitted + dropped + skipped + pending</c>。</summary>
        public bool Reconciles => Submitted + Dropped + Skipped + Pending == TotalActions;

        /// <summary>
        /// 按丢弃补偿后的参考威力：把被丢掉与被卡住的动作按"本场平均每发提交威力"补回去。
        ///
        /// <para>
        /// 它不是精确重量（真按原时刻重打会改变窗口与 DoT 相位），而是把读数从明显偏低拉回中性的
        /// 一阶补偿。理由是 m2s 的 <c>R = 1.074</c> 在补偿后落到 <c>1.0045</c>，
        /// 而它与提交率的相关性是 <c>r = −0.82</c>（lindwurm/m1s 是 −0.97）。
        /// 也就是说"AI 打赢了参考"这个读法来自重放掉动作，不来自策略。
        /// </para>
        /// <para>
        /// 读法：<see cref="TotalPotency"/> 是下界（少打了就是少打了），本字段是"如果那些动作
        /// 也打出去了会是多少"的中性估计。两个数一起看，比值才不至于被重放损耗悄悄污染。
        /// </para>
        /// </summary>
        public double CompensatedPotency
        {
            get
            {
                if (Submitted <= 0)
                    return TotalPotency;
                var perSubmitted = TotalPotency / Submitted;
                return TotalPotency + (Dropped + Pending) * perSubmitted;
            }
        }
    }
}
