using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一次 episode 的胜负记录：既给优化器算分，也给报告拆开看。</summary>
public sealed class EpisodeResult
{
    /// <summary>这一场用的场景名（free / burst-locked / dot-locked / banned / custom）。</summary>
    public required string Scenario { get; init; }

    /// <summary>这一场用的时间轴（一行摘要；木桩是 `free (no windows)`）。</summary>
    public required string Schedule { get; init; }

    /// <summary>推演时长（毫秒）。</summary>
    public required long DurationMs { get; init; }

    /// <summary>时间轴按住玩家的累计时长（不可选中 + 锁行动）。这段时间里"没打"不算漏拍。</summary>
    public required long ForcedIdleMs { get; init; }

    /// <summary>伤害作废的累计时长（免疫窗口）。</summary>
    public required long InvulnerableMs { get; init; }

    /// <summary>能正常输出的累计时长（<see cref="DurationMs"/> 减 <see cref="ForcedIdleMs"/>）。</summary>
    public required long ActiveMs { get; init; }

    /// <summary>按 2500ms 一格算，这段时间里本该打出的 GCD 发数（`GcdSubmissions` 的对照，诊断用）。</summary>
    public required double ExpectedGcds { get; init; }

    /// <summary>
    /// 总威力（直伤 + DoT，不含增伤/暴击，与 ACT 的 potency 同口径）。
    /// 只作 ACT/FFLogs 对照与诊断，不进评分与报告主行。
    /// </summary>
    public required float TotalPotency { get; init; }

    /// <summary>直伤威力（原始口径，诊断用）。</summary>
    public required float DirectPotency { get; init; }

    /// <summary>DoT 威力（原始口径，诊断用）。</summary>
    public required float DotPotency { get; init; }

    // 加权威力另立三本账，而不是把 `TotalPotency`/`DirectPotency`/`DotPotency` 改语义：
    // 原始分表仍被 ACT/FFLogs 对照（`docs/contracts/objective-v2.md`）与死亡恢复窗的基线消费，
    // 改语义会让那些读数悄悄换口径。报告主行只读加权三本，判据因此仍然只有一个。

    /// <summary>
    /// 加权威力（直伤 + DoT）：每次伤害结算的威力乘上本次增伤倍率——直伤按结算当帧、
    /// DoT 按施加那一刻的快照。这是唯一判据的分子：含增伤，不含信念/暴击/直击/DoT 速度。
    /// </summary>
    public required float WeightedPotency { get; init; }

    /// <summary>直伤加权威力。</summary>
    public required float WeightedDirectPotency { get; init; }

    /// <summary>DoT 加权威力（倍率是施加那一刻的快照）。</summary>
    public required float WeightedDotPotency { get; init; }

    /// <summary>实际伤害（乘完所有倍率）。内部账：只服务保真门与测试，不进评分与报告主行。</summary>
    public required float DamageDealt { get; init; }

    /// <summary>
    /// 期望伤害：同一份威力，暴击/直击按当时的发动率取期望（不按判定结果）。
    ///
    /// 内部账：只服务保真门（`Analysis/PriorityFidelity`）与测试，不进评分与报告主行——
    /// 评分的分子已经是 <see cref="WeightedPotency"/>。保留它是因为保真门要拿"把暴击/直击
    /// 折成期望之后该打多少"去对照优先级模型。
    /// </summary>
    public required double ExpectedDamage { get; init; }

    /// <summary>
    /// 队友伤害（`SimulatedPartySpec`）：固定倍率于自己的基准 DPS，乘上玩家的团辅与团辅爆发窗口。
    ///
    /// 为什么它进评分：只算自己时"把爆发叠在一起"只值 0.3%（猛者 +15% 与战斗之声 +5% 的窗口
    /// 本来就在同一段里互相覆盖），任何优化器都不会为它学一个连起来的开场。队友是 3 倍于自己的
    /// 伤害、还在每 120 秒的第 5~30 秒里翻倍，于是同一份团辅在窗口里的价值是窗口外的两倍——
    /// 这才是"开场把爆发连起来开"在真机上值钱的原因。
    /// </summary>
    public required double PartyDamage { get; init; }

    /// <summary>
    /// 玩家团辅给队友带来的增量伤害（`PartyDamage - PartyBaseDamage`）。
    ///
    /// 评估"诗人总贡献"时加的是这一份：队友的基础 DPS 不是诗人打出来的，把 `PartyDamage`
    /// 整份加进来会把一个与策略无关的常数算成诗人数值。两套策略对比时它虽然会同时被加上，
    /// 但报告会误导人；训练评分用增量，才能让"团辅落在队友窗口里"直接变成可比较的收益。
    /// </summary>
    public required double PartyBuffDamage { get; init; }

    /// <summary>GCD 成功提交数。</summary>
    public required int GcdSubmissions { get; init; }

    /// <summary>oGCD 成功提交数。</summary>
    public required int OgcdSubmissions { get; init; }

    /// <summary>用过的动作种数。</summary>
    public required int DistinctActions { get; init; }

    /// <summary>整整一格 GCD 空转的次数。</summary>
    public required int GcdGaps { get; init; }

    /// <summary>第一发 GCD 的时刻。</summary>
    public required long FirstGcdMs { get; init; }

    /// <summary>相邻两发 GCD 的最小/平均/最大间隔。</summary>
    public required long MinGcdIntervalMs { get; init; }

    /// <summary>相邻两发 GCD 的平均间隔。</summary>
    public required long AverageGcdIntervalMs { get; init; }

    /// <summary>相邻两发 GCD 的最大间隔。</summary>
    public required long MaxGcdIntervalMs { get; init; }

    /// <summary>两条 DoT 的覆盖率（0..1，按理论满跳数折算）。</summary>
    public required float DotUptime { get; init; }

    /// <summary>
    /// 每个观察窗的期望伤害（`EpisodeOptions.WatchWindows` 的顺序；空列表 = 没有观察窗）。
    ///
    /// 读数口径是 `TotalExpectedDamage` 在窗起点与窗终点第一次被跨过时的差分——窗内真的结算了
    /// 多少期望伤害，不是"这一窗的威力"。DoT 的期末存量（`RemainingDotExpectedDamage`）不在里面：
    /// 窗内新挂的 DoT 在窗后的跳要等它跳出来才进账（窗口差分口径）。
    /// 窗可以不相邻；终点超出本场时用收场值，起点也没走到时记 0（不是负值）。
    /// </summary>
    public IReadOnlyList<double> WindowExpectedDamage { get; init; } = [];

    /// <summary>
    /// 每个观察窗的原始威力（`TotalPotency` 的差分，与 <see cref="PostResurrectionPotency"/> 同口径）。
    /// 死亡恢复的基线要用它：同一段 30 秒窗，在没有死亡的场次里打了多少威力。
    /// </summary>
    public IReadOnlyList<double> WindowPotency { get; init; } = [];

    /// <summary>
    /// 爆发开关（猛者/战斗之声/光明神/纷乱箭）按下去之后，buff 时长里落在免疫窗口的毫秒数。
    ///
    /// 这是"知道未来值多少"的直接读数：数发数会把"只损失 5 秒"和"整段白打"记成一样，
    /// 毫秒数才是真正的浪费量。
    /// </summary>
    public required long WastedBurstMs { get; init; }

    /// <summary>
    /// 违反本场景限制的提交次数。必须为 0：它只可能来自 mask 漏了某个动作，
    /// 或策略走了别的提交路径。训练/评测都在这里对一次账。
    /// </summary>
    public required int ControlViolations { get; init; }

    /// <summary>
    /// 复活时刻（世界毫秒，= `PlayerDead` 窗口结束那一刻）；0 = 这一场没死过。
    ///
    /// 恢复口径从世界的复活边量起，不是从包里的某个状态：策略本身无状态，复活那一刻它和
    /// 刚进场时一样只有帧。
    /// </summary>
    public long ResurrectedAtMs { get; init; }

    /// <summary>复活后 30 秒恢复窗里的原始威力（与 <see cref="TotalPotency"/> 同口径）。</summary>
    public double PostResurrectionPotency { get; init; }

    /// <summary>复活后 30 秒恢复窗里成功提交的 GCD 数。</summary>
    public int PostResurrectionGcds { get; init; }

    /// <summary>逐发轨迹（时间/动作 id/是否 GCD）。</summary>
    public required IReadOnlyList<EpisodeTrace> Trace { get; init; }

    /// <summary>诊断：每发提交时刻的（灵魂之声、诗心层数）；只给 trace 命令用，默认空。</summary>
    public IReadOnlyList<(long AtMs, int SoulVoice, int Repertoire)> GaugeAtSubmit { get; init; } = [];

    /// <summary>每个动作 id 的成功提交次数。</summary>
    public required IReadOnlyDictionary<uint, int> UsedActions { get; init; }

    /// <summary>被调度器拒绝的提交，按错误码计数（用来分辨"没选"与"选了但被宿主拒"）。</summary>
    public required IReadOnlyDictionary<AEAssist4.CombatRoutine.Contracts.ErrorCode, int> Failures { get; init; }

    /// <summary>前若干次求值的决策快照（`trace` 子命令打印）。</summary>
    public required IReadOnlyList<DecisionTrace> Decisions { get; init; }

    /// <summary>决策轨迹是否因容量上限被截断；true 时分位数只覆盖前段。</summary>
    public bool DecisionsTruncated { get; init; }

    /// <summary>
    /// KPI 采样集（`--kpi` 打开时才有）：每帧一条 <see cref="BardKpiFrame"/> + 全部动作行。
    /// null = 这一场没开采样（默认）。采样只读：开与不开的读数逐位相同，指标计算才消费它。
    /// </summary>
    public BardKpiSamples? KpiSamples { get; init; }

    /// <summary>
    /// 唯一目标：每 120 秒的**加权威力**（北极星读数，`docs/contracts/objective-v3.md`）。
    /// 分子是 <see cref="WeightedPotency"/>：每次伤害结算的威力乘上本次增伤倍率（直伤按当帧、
    /// DoT 按施加时的快照），含队伍支援窗的 +15%，不含信念/暴击/直击/DoT 速度；分母用
    /// <see cref="ActiveMs"/>（已扣被迫空转），折算到 120 秒视界。
    ///
    /// 与 v2 的读数**不可比**：v2 的分子是原始威力（不含任何增伤），同一个计划在 v2 下是
    /// 24880 这类数，v3 会大出「窗口内伤害占比 × 15%」。旧基线因此整体作废，不要拿两代
    /// objective 做前后对比，也不要拿两代的 `--fail-below` 门限互套。
    ///
    /// 没有塑形项：DoT 覆盖率、GCD 漏拍、团辅增量都只作诊断，不进目标——它们的收益
    /// 已经落在 <see cref="WeightedPotency"/> 里或根本不是威力账。
    /// </summary>
    public double ObjectiveValue => WeightedPotency / (double)Math.Max(1, ActiveMs) * 120_000d;

    /// <summary>
    /// 直伤 GCD/oGCD 落在 Raging / Battle Voice / Radiant Finale 窗口里的比例。
    /// 只作诊断：它回答"爆发里有没有先上 buff 再打直伤"，不进目标。
    /// </summary>
    public double BuffCoveredDamageRatio { get; init; }

    /// <summary>九天连箭实际提交数 / 满覆盖期望数（`floor(duration/15s)+1`）。</summary>
    public double EmpyrealCoverage { get; init; }

    /// <summary>碎心箭实际提交数（每 15 分钟不超过一个充能时间的溢出要另看充能账）。</summary>
    public int HeartbreakCasts { get; init; }

    /// <summary>
    /// 逐 oGCD 冷却覆盖率（`--kpi` 打开的场次才有；没有采样集时是空表）。
    /// 口径见 <see cref="BardActionCoverageCalculator"/>：`空转 = 1 − 实际次数 / 可用次数`。
    /// </summary>
    public IReadOnlyList<BardActionCoverageRow> ActionCoverage { get; init; } = [];

    /// <summary>
    /// 九项观测读数（歌断档 / 复唱余量 / DoT 快照桶 / PP 层数 / Coda / buff 交叠 / 动画锁 /
    /// 容量门拒绝 / 5 秒搁置）。只读诊断，不进目标函数；口径见
    /// `acr/openspec/changes/bard-strategy-discovery/design.md` §2。
    /// </summary>
    internal ObservabilityReadings Observability { get; init; }

    /// <summary>按"空转比例降序"打印一行覆盖率读数，给人工核对"哪个 CD 在睡大觉"。</summary>
    public string DescribeCoverage()
    {
        if (ActionCoverage.Count == 0)
            return "coverage=<none>";
        var ordered = ActionCoverage
            .OrderByDescending(row => row.IdleShare)
            .ThenBy(row => row.Action, StringComparer.Ordinal);
        return "coverage=" + string.Join(
            " ",
            ordered.Select(row =>
                $"{row.Action}:{row.Casts}/{row.Opportunities:0.#}(idle={row.IdleShare:P0},ready={row.ReadyCappedMs}ms)"));
    }

    /// <summary>一行摘要，训练日志与报告共用。</summary>
    public string Summary() =>
        $"objective={ObjectiveValue:0} scenario={Scenario} potency={WeightedPotency:0} (direct={WeightedDirectPotency:0}/dot={WeightedDotPotency:0}) "
        + $"party={PartyDamage:0} partyBuff={PartyBuffDamage:0} "
        + $"gcd={GcdSubmissions} ogcd={OgcdSubmissions} kinds={DistinctActions} "
        + $"gap={GcdGaps} first={FirstGcdMs}ms interval={MinGcdIntervalMs}/{AverageGcdIntervalMs}/{MaxGcdIntervalMs}ms "
        + $"forced={ForcedIdleMs}ms invuln={InvulnerableMs}ms active={ActiveMs}ms "
        + $"dotUptime={DotUptime:P1} buffDmg={BuffCoveredDamageRatio:P1} empyreal={EmpyrealCoverage:P1} heartbreak={HeartbreakCasts} "
        + $"wasteBurst={WastedBurstMs}ms violations={ControlViolations} "
        + $"resurrected={ResurrectedAtMs}ms recovery={PostResurrectionGcds}gcd/{PostResurrectionPotency:0}pot "
        + ObservabilitySuffix();

    /// <summary>
    /// 九项读数（外加观测层自己的两个诚实度读数）的一行形态，`eval --suite=` 的逐场报告也用它。
    /// `noteSkipped=song:X/burst:Y` 的 song 侧是**搁置段数**（一段 = 从第一次被判非法到真的切出去，
    /// 窗口里按 `SongCutRetryMs` 重问多少次都只算一段），burst 侧是逐次搁置的次数。
    /// 两侧口径不同是有意的：歌的搁置窗口连整条歌轴，次数只能按段读；爆发项每次只停那一件。
    /// </summary>
    internal string ObservabilitySuffix() =>
        $"songLapse={Observability.SongLapseMs}ms/{Observability.SongLapseCount} recastMargin={DescribeRecastMargin()} "
        + $"dotSnapshot={DescribeDotSnapshot()} ironJaws={DescribeIronJaws()} ppStacks={DescribePpStacks()} coda={DescribeCoda()} "
        + $"buffOverlap={DescribeBuffOverlap()} lockPerAction={DescribeLocks()} "
        + $"weaveDenied={Observability.WeaveDenied} noteSkipped=song:{Observability.NoteSkippedSong}/{Observability.NoteSkippedBurst} "
        + $"obsGapMs={Observability.GapMs} skippedFrames={Observability.SkippedFrames}";

    /// <summary>
    /// 观测层的分项报告（`trace` 打印）：每次切歌一条 `margin`/`lapse` 行，九项各一行。
    /// 与 <see cref="Summary"/> 同一份读数，只是拆开看。没有切点读数时返回一行说明。
    /// </summary>
    internal string DescribeObservability()
    {
        var readings = Observability;
        var cuts = readings.Cuts ?? [];
        var lines = new List<string>(12)
        {
            "-- observability --",
            $"songLapse={readings.SongLapseMs}ms/{readings.SongLapseCount} byPair={readings.SongLapseByPair ?? "none"}",
        };
        foreach (var cut in cuts)
        {
            var ready = cut.RecastReadyMs < 0 ? "first" : $"{cut.RecastReadyMs}ms";
            var margin = cut.MarginMs is { } value ? $"{value}ms" : "first";
            // 负余量就是负余量：它是"切点比复唱就绪还早多少"，读数在 `margin` 里已经说完了，
            // 这里只标出这一刀是"提前"（`late=recastMargin` 指余量为负）。
            // **不能**再打 `noteSkipped=song`：那是调度器真的拒过一次切歌（见 `BardScheduler.NoteSkipped`），
            // 负余量时切歌只是被**推迟**（充能没转好就不叫到期），一次都没被拒过，
            // summary 的 `noteSkipped=song:0/2` 与这里必须能对上。
            var early = cut.MarginMs is < 0 ? " early=recastMargin" : string.Empty;
            lines.Add(
                $"  cut {cut.Pair} at={cut.AtMs}ms due={cut.DueMs}ms ready={ready} margin={margin} lapse={cut.LapseMs}ms{early}");
        }

        lines.Add($"dotSnapshot={DescribeDotSnapshot()}");
        lines.Add($"ironJaws={DescribeIronJaws()}");
        lines.Add($"ppStacks={DescribePpStacks()}");
        lines.Add($"coda={DescribeCoda()}");
        lines.Add($"buffOverlap={DescribeBuffOverlap()}");
        lines.Add($"lockPerAction={DescribeLocks()}");
        lines.Add(
            $"weaveDenied={readings.WeaveDenied} noteSkipped=song:{readings.NoteSkippedSong}/{readings.NoteSkippedBurst} "
            + $"obsGapMs={readings.GapMs} skippedFrames={readings.SkippedFrames}");
        return string.Join('\n', lines);
    }

    // 最差的一次切点余量（负 = 切在复唱就绪之前，会触发 5 秒搁置）。
    private string DescribeRecastMargin()
    {
        long? worst = null;
        var pair = "-";
        foreach (var cut in Observability.Cuts ?? [])
        {
            if (cut.MarginMs is not { } margin)
                continue;
            if (worst is null || margin < worst)
            {
                worst = margin;
                pair = cut.Pair;
            }
        }

        return worst is null ? "none" : $"{worst}ms@{pair}";
    }

    // DoT 快照按**原始倍率**直方图打印（不并区间）：药水的 1.10 与团辅/猛者的 1.15 必须分开，
    // 叠乘（1.15×1.15=1.3225 → 1.32）单独成档。倍率两位小数，落档 ε 为 0.005（四舍五入到 0.01）。
    private string DescribeDotSnapshot()
    {
        var alive = Observability.DotAliveMs;
        if (alive <= 0)
            return "n/a";
        var buckets = Observability.DotBuckets ?? [];
        if (buckets.Count == 0)
            return "n/a";
        return string.Join(
            " ",
            buckets.Select(bucket =>
                $"{bucket.Multiplier.ToString("0.00", CultureInfo.InvariantCulture)}:"
                + (bucket.Ms * 100.0 / alive).ToString("0.0", CultureInfo.InvariantCulture) + "%"));
    }

    // 每发伶牙俐齿的落地时刻与它实际锁进去的倍率（`烈毒/狂风` 两条各一个）。
    // 判据是"新倍率是否比旧倍率值钱"，所以这条读数必须与直方图并排看：直方图给分布，这里给因果。
    private string DescribeIronJaws()
    {
        var readings = Observability.IronJawsSnapshots ?? [];
        if (readings.Count == 0)
            return "none";

        static string Milli(double multiplier) => multiplier < 0
            ? "-"
            : multiplier.ToString("0.00", CultureInfo.InvariantCulture);

        return string.Join(
            " ",
            readings.Select(reading =>
                (reading.AtMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)
                + "s@" + Milli(reading.CausticMultiplier) + "/" + Milli(reading.StormMultiplier)));
    }

    // 每次 PP 交出去时的诗心层数（1/2/3）。层数读的是施放**前**的量谱：PP 会一次清空全部诗心。
    private string DescribePpStacks() =>
        $"1:{Observability.PpStacks1} 2:{Observability.PpStacks2} 3:{Observability.PpStacks3}";

    // 光明神施放时的尾声数只能从上一帧 `PlannerState` 读：没有策略的场次报 `rf:n/a`，不报假数。
    // 返场余音的档位来自世界身上的 3863 层数（`DamageMultiplierFor` 那条链），所以没有策略也照常报真值。
    private string DescribeCoda()
    {
        var codas = Observability.HasPolicyState
            ? $"rf1:{Observability.RadiantFinaleCodas1} rf2:{Observability.RadiantFinaleCodas2} rf3:{Observability.RadiantFinaleCodas3}"
            : "rf:n/a";
        return $"{codas} enc1:{Observability.EncoreTier1} enc2:{Observability.EncoreTier2} enc3:{Observability.EncoreTier3}";
    }

    private string DescribeBuffOverlap()
    {
        static string Seconds(long ms) => (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s";
        return $"raging:{Seconds(Observability.RagingOverlapMs)} bv:{Seconds(Observability.BattleVoiceOverlapMs)} "
            + $"rf:{Seconds(Observability.RadiantFinaleOverlapMs)} pot:{Seconds(Observability.PotionOverlapMs)}";
    }

    private string DescribeLocks()
    {
        var locks = Observability.Locks ?? [];
        if (locks.Count == 0)
            return "none";
        return string.Join(
            " ",
            locks.Select(reading =>
                $"{reading.Action}:{reading.Count}(peak={reading.PeakMs:0}ms,span={reading.SpanMs}ms)"));
    }

    /// <summary>按动作名字打印使用次数，给人工核对"到底在打什么"。</summary>
    public string DescribeActions()
    {
        var lines = new List<string>(UsedActions.Count);
        foreach (var (id, count) in UsedActions.OrderByDescending(pair => pair.Value))
            lines.Add($"{ActionName(id)}={count}");
        return string.Join(" ", lines);
    }

    /// <summary>动作 id 的短名（报告里用）。</summary>
    public static string ActionName(uint actionId)
    {
        foreach (var def in BardActions.Defs)
            if (def.CanonicalId == actionId)
                return def.Key.Value;
        return actionId.ToString();
    }
}

/// <summary>逐发轨迹的一条。</summary>
public readonly record struct EpisodeTrace(long AtMs, uint ActionId, bool IsGcd);

/// <summary>一次求值的决策快照（诊断用）：哪条 lane 被问了、最高分是谁、有没有出手。</summary>
public readonly record struct DecisionTrace(
    long AtMs,
    bool HasGcd,
    BardAction? GcdCandidate,
    float GcdScore,
    bool HasOgcd,
    BardAction? OgcdCandidate,
    float OgcdScore,
    long GcdRemainingMs = -1,
    long GcdCycle = -1);

