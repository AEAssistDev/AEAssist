using AEAssist.ACR.BardAI.Valuation;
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

    /// <summary>时间轴按住玩家的累计时长（不可选中 + 锁行动）；这段时间里"没打"不算漏拍。</summary>
    public required long ForcedIdleMs { get; init; }

    /// <summary>伤害作废的累计时长（免疫窗口）。</summary>
    public required long InvulnerableMs { get; init; }

    /// <summary>能正常输出的累计时长（<see cref="DurationMs"/> 减 <see cref="ForcedIdleMs"/>）。</summary>
    public required long ActiveMs { get; init; }

    /// <summary>按 2500ms 一格算，这段时间里本该打出的 GCD 发数（诊断用）。</summary>
    public required double ExpectedGcds { get; init; }

    /// <summary>总威力（直伤 + DoT，不含增伤/暴击，与 ACT 的 potency 同口径）；只作对照与诊断，不进评分。</summary>
    public required float TotalPotency { get; init; }

    /// <summary>直伤威力（原始口径，诊断用）。</summary>
    public required float DirectPotency { get; init; }

    /// <summary>DoT 威力（原始口径，诊断用）。</summary>
    public required float DotPotency { get; init; }

    // 加权三本账另立，不改上面三本的语义：原始分表仍被 ACT/FFLogs 对照与死亡恢复窗的基线消费。

    /// <summary>
    /// 加权威力（直伤 + DoT）：每次伤害结算的威力乘本次增伤倍率——直伤按结算当帧、DoT 按施加那一刻的快照。
    /// 这是 v3 判据的分子：含增伤，不含信念/暴击/直击/DoT 速度。v4 起只作历史对照与诊断，
    /// 判据改读 <see cref="RatedPotency"/>。
    /// </summary>
    public required float WeightedPotency { get; init; }

    /// <summary>
    /// 计权威力（v4 判据的分子）：在 <see cref="WeightedPotency"/> 的每一笔上再乘本次结算的期望发动率系数
    /// `e = (1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))`——直伤取结算当帧的率，
    /// DoT 每跳取施加那一刻锁进快照的率。信念与 DoT 速度仍留在 <see cref="ExpectedDamage"/> 的诊断账里。
    /// </summary>
    public required double RatedPotency { get; init; }

    /// <summary>直伤加权威力。</summary>
    public required float WeightedDirectPotency { get; init; }

    /// <summary>DoT 加权威力（倍率是施加那一刻的快照）。</summary>
    public required float WeightedDotPotency { get; init; }

    /// <summary>实际伤害（乘完所有倍率）。内部账：只服务保真门与测试，不进评分与报告主行。</summary>
    public required float DamageDealt { get; init; }

    /// <summary>期望伤害（暴击/直击按当时发动率取期望）。内部账：只服务保真门与测试——评分分子是 <see cref="WeightedPotency"/>。</summary>
    public required double ExpectedDamage { get; init; }

    /// <summary>队友伤害：固定倍率于自己的基准 DPS，乘上玩家的团辅与队友自己的爆发窗口。</summary>
    public required double PartyDamage { get; init; }

    /// <summary>
    /// 玩家团辅给队友带来的增量伤害（<see cref="PartyDamage"/> 减队友基础伤害）。
    /// 评估"诗人总贡献"与训练评分都用这一份：整份 <see cref="PartyDamage"/> 含一个与策略无关的常数。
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

    /// <summary>相邻两发 GCD 的最小间隔。</summary>
    public required long MinGcdIntervalMs { get; init; }

    /// <summary>相邻两发 GCD 的平均间隔。</summary>
    public required long AverageGcdIntervalMs { get; init; }

    /// <summary>相邻两发 GCD 的最大间隔。</summary>
    public required long MaxGcdIntervalMs { get; init; }

    /// <summary>两条 DoT 的覆盖率（0..1，按理论满跳数折算）。</summary>
    public required float DotUptime { get; init; }

    /// <summary>
    /// 每个观察窗的期望伤害（<c>EpisodeOptions.WatchWindows</c> 的顺序；空列表 = 没有观察窗）。
    /// 口径是 <c>TotalExpectedDamage</c> 在窗起点与窗终点第一次被跨过时的差分——窗内真结算了多少，不是"这一窗的威力"。
    /// DoT 的期末存量不在里面；窗可以不相邻，终点超出本场用收场值，起点也没走到时记 0（不是负值）。
    /// </summary>
    public IReadOnlyList<double> WindowExpectedDamage { get; init; } = [];

    /// <summary>每个观察窗的原始威力（<c>TotalPotency</c> 的差分）；死亡恢复的基线要用它：同一段 30 秒窗在没有死亡的场次里打了多少威力。</summary>
    public IReadOnlyList<double> WindowPotency { get; init; } = [];

    /// <summary>
    /// 爆发开关（猛者/战斗之声/光明神/纷乱箭）按下去之后，buff 时长里落在免疫窗口的毫秒数。
    /// 毫秒数才是真正的浪费量：数发数会把"只损失 5 秒"和"整段白打"记成一样。
    /// </summary>
    public required long WastedBurstMs { get; init; }

    /// <summary>违反本场景限制的提交次数。必须为 0：只可能来自 mask 漏了某个动作，或策略走了别的提交路径。</summary>
    public required int ControlViolations { get; init; }

    /// <summary>
    /// 复活时刻（世界毫秒，= <c>PlayerDead</c> 窗口结束那一刻）；0 = 这一场没死过。
    /// 恢复口径从世界的复活边量起，不是从包里的某个状态：策略本身无状态。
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

    /// <summary>前若干次求值的决策快照（<c>trace</c> 子命令打印）。</summary>
    public required IReadOnlyList<DecisionTrace> Decisions { get; init; }

    /// <summary>决策轨迹是否因容量上限被截断；true 时分位数只覆盖前段。</summary>
    public bool DecisionsTruncated { get; init; }

    /// <summary>
    /// KPI 采样集（<c>--kpi</c> 打开时才有）：每帧一条 <see cref="BardKpiFrame"/> + 全部动作行。
    /// null = 这一场没开采样（默认）。采样只读：开与不开的读数逐位相同。
    /// </summary>
    public BardKpiSamples? KpiSamples { get; init; }

    /// <summary>
    /// 唯一目标：每 120 秒的计权威力（<c>docs/contracts/objective-v4.md</c>）。
    /// 分子是 <see cref="RatedPotency"/>（含增伤与期望发动率，不含信念/DoT 速度），分母是 <see cref="ActiveMs"/>（已扣被迫空转）。
    /// 没有塑形项：DoT 覆盖率、GCD 漏拍、团辅增量只作诊断。v3（只含增伤）与 v2（原始威力）的读数都不可比，
    /// 三代的 <c>--fail-below</c> 门限也不能互套。
    /// </summary>
    public double ObjectiveValue => RatedPotency / Math.Max(1, ActiveMs) * 120_000d;

    /// <summary>直伤 GCD/oGCD 落在 Raging / Battle Voice / Radiant Finale 窗口里的比例；只作诊断，不进目标。</summary>
    public double BuffCoveredDamageRatio { get; init; }

    /// <summary>九天连箭实际提交数 / 满覆盖期望数（`floor(duration/15s)+1`）。</summary>
    public double EmpyrealCoverage { get; init; }

    /// <summary>碎心箭实际提交数（每 15 分钟不超过一个充能时间的溢出要另看充能账）。</summary>
    public int HeartbreakCasts { get; init; }

    /// <summary>
    /// 逐 oGCD 冷却覆盖率（<c>--kpi</c> 打开的场次才有；没有采样集时是空表）。
    /// 口径见 <see cref="BardActionCoverageCalculator"/>：`空转 = 1 − 实际次数 / 可用次数`。
    /// </summary>
    public IReadOnlyList<BardActionCoverageRow> ActionCoverage { get; init; } = [];

    /// <summary>
    /// 九项观测读数（歌断档 / 复唱余量 / DoT 快照桶 / PP 层数 / Coda / buff 交叠 / 动画锁 /
    /// 容量门拒绝 / 5 秒搁置）。只读诊断，不进目标函数；各项口径见 <see cref="ObservabilityReadings"/>。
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
        $"objective={ObjectiveValue:0} scenario={Scenario} rated={RatedPotency:0} potency={WeightedPotency:0} (direct={WeightedDirectPotency:0}/dot={WeightedDotPotency:0}) "
        + $"party={PartyDamage:0} partyBuff={PartyBuffDamage:0} "
        + $"gcd={GcdSubmissions} ogcd={OgcdSubmissions} kinds={DistinctActions} "
        + $"gap={GcdGaps} first={FirstGcdMs}ms interval={MinGcdIntervalMs}/{AverageGcdIntervalMs}/{MaxGcdIntervalMs}ms "
        + $"forced={ForcedIdleMs}ms invuln={InvulnerableMs}ms active={ActiveMs}ms "
        + $"dotUptime={DotUptime:P1} buffDmg={BuffCoveredDamageRatio:P1} empyreal={EmpyrealCoverage:P1} heartbreak={HeartbreakCasts} "
        + $"wasteBurst={WastedBurstMs}ms violations={ControlViolations} "
        + $"resurrected={ResurrectedAtMs}ms recovery={PostResurrectionGcds}gcd/{PostResurrectionPotency:0}pot "
        + ObservabilitySuffix();

    /// <summary>
    /// 九项读数（外加观测层自己的两个诚实度读数）的一行形态，<c>eval --suite=</c> 的逐场报告也用它。
    /// <c>noteSkipped=song:X/burst:Y</c> 两侧口径不同：song 是搁置段数（一段 = 从第一次被判非法到真的切出去），
    /// burst 是逐次搁置的次数。
    /// </summary>
    internal string ObservabilitySuffix() =>
        $"songLapse={Observability.SongLapseMs}ms/{Observability.SongLapseCount} recastMargin={DescribeRecastMargin()} "
        + $"dotSnapshot={DescribeDotSnapshot()} ironJaws={DescribeIronJaws()} ppStacks={DescribePpStacks()} coda={DescribeCoda()} "
        + $"buffOverlap={DescribeBuffOverlap()} lockPerAction={DescribeLocks()} "
        + $"weaveDenied={Observability.WeaveDenied} noteSkipped=song:{Observability.NoteSkippedSong}/{Observability.NoteSkippedBurst} "
        + $"obsGapMs={Observability.GapMs} skippedFrames={Observability.SkippedFrames}";

    /// <summary>
    /// 观测层的分项报告（<c>trace</c> 打印）：每次切歌一条 margin/lapse 行，九项各一行。
    /// 与 <see cref="Summary"/> 同一份读数，只是拆开看。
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
            // 负余量只是"切在复唱就绪之前"（推迟，不是被拒），所以不能打 noteSkipped=song：
            // 那条只给调度器真的拒过的切歌，summary 的 noteSkipped=song:0/2 与这里必须能对上。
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

    // DoT 快照按原始倍率直方图打印（不并区间）：药水的 1.10 与团辅/猛者的 1.15 必须分开，叠乘单独成档。
    // 倍率两位小数，落档 ε 为 0.005（四舍五入到 0.01）。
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

    // 每发伶牙俐齿的落地时刻与它实际锁进去的倍率（烈毒/狂风两条各一个）：
    // 判据是"新倍率是否比旧倍率值钱"，所以必须与直方图并排看——直方图给分布，这里给因果。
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

    // 每次 PP 交出去时的诗心层数（1/2/3）。层数读的是施放前的量谱：PP 会一次清空全部诗心。
    private string DescribePpStacks() =>
        $"1:{Observability.PpStacks1} 2:{Observability.PpStacks2} 3:{Observability.PpStacks3}";

    // 光明神施放时的尾声数只能从上一帧 PlannerState 读：没有策略的场次报 rf:n/a，不报假数。
    // 返场余音的档位来自世界身上的 3863 层数，所以没有策略也照常报真值。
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
