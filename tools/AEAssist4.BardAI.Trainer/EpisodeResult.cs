using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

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

    /// <summary>总威力（直伤 + DoT，不含增伤/暴击，与 ACT 的 potency 同口径）。</summary>
    public required float TotalPotency { get; init; }

    /// <summary>直伤威力。</summary>
    public required float DirectPotency { get; init; }

    /// <summary>DoT 威力。</summary>
    public required float DotPotency { get; init; }

    /// <summary>暴击/直击调整后的威力。</summary>
    public required float AdjustedPotency { get; init; }

    /// <summary>实际伤害（乘完所有倍率）。</summary>
    public required float DamageDealt { get; init; }

    /// <summary>
    /// 期望伤害：同一份威力，暴击/直击按当时的发动率取期望（不按判定结果）。
    ///
    /// 这是评分口径，不是报告口径。实际伤害里的暴击/直击在本环境里是确定性累加器节拍，
    /// 计划换一个动作就能把整条相位重新对齐，实测刷出过 +6~8% 的假收益（设计文档 §17）；
    /// 期望值对相位不敏感，且仍然奖励"把爆发打进增伤窗口"（发动率增益也按窗口生效）。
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
    /// 窗内新挂的 DoT 在窗后的跳要等它跳出来才进账（E1 的 Δ 与它同口径）。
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
    /// 毫秒数才是真正的浪费量（§24 的验收标准之一）。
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
    /// 刚进场时一样只有帧（S7 的验收读数）。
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

    /// <summary>决策轨迹是否因容量上限被截断；true 时 B4 的分位数只覆盖前段。</summary>
    public bool DecisionsTruncated { get; init; }

    /// <summary>
    /// KPI 采样集（`--kpi` 打开时才有）：每帧一条 <see cref="BardKpiFrame"/> + 全部动作行。
    /// null = 这一场没开采样（默认）。采样只读：开与不开的读数逐位相同，A3 才消费它算指标。
    /// </summary>
    public BardKpiSamples? KpiSamples { get; init; }

    /// <summary>
    /// 唯一目标：每 120 秒的原始总威力（改造方案 §5.1 北极星 D2）。
    /// 分子是世界结算的 <see cref="TotalPotency"/>（直伤 + DoT，不含增伤/暴击，与
    /// ACT / <c>config/fflogs-top20.json</c> 的 simPriced 同口径），分母用 <see cref="ActiveMs"/>
    /// （已扣被迫空转），折算到 120 秒视界。
    ///
    /// 为什么换掉旧的 <c>ExpectedDamage + PartyBuffDamage</c>：那是两层手写常数估值出来的
    /// "期望贡献"，把"指标好看"当成"打得高"；代理 KPI 会把真实威力的提升误判成回归
    /// （见交接文档 §3.2 与实测 m2s PP 依赖偏序 +495 威力却被旧门判 regression=2）。
    /// 这里改成世界真实结算的原始威力，判据与 FFLogs 对照同轴。
    ///
    /// 没有塑形项：DoT 覆盖率、GCD 漏拍、团辅增量都只作诊断，不进目标——它们的收益
    /// 已经落在 <see cref="TotalPotency"/> 里或根本不是威力账。
    /// </summary>
    public double ObjectiveValue => TotalPotency / (double)Math.Max(1, ActiveMs) * 120_000d;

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
        $"objective={ObjectiveValue:0} scenario={Scenario} potency={TotalPotency:0} (direct={DirectPotency:0}/dot={DotPotency:0}) adjusted={AdjustedPotency:0} "
        + $"damage={DamageDealt:0} expected={ExpectedDamage:0} party={PartyDamage:0} partyBuff={PartyBuffDamage:0} "
        + $"gcd={GcdSubmissions} ogcd={OgcdSubmissions} kinds={DistinctActions} "
        + $"gap={GcdGaps} first={FirstGcdMs}ms interval={MinGcdIntervalMs}/{AverageGcdIntervalMs}/{MaxGcdIntervalMs}ms "
        + $"forced={ForcedIdleMs}ms invuln={InvulnerableMs}ms active={ActiveMs}ms "
        + $"dotUptime={DotUptime:P1} buffDmg={BuffCoveredDamageRatio:P1} empyreal={EmpyrealCoverage:P1} heartbreak={HeartbreakCasts} "
        + $"wasteBurst={WastedBurstMs}ms violations={ControlViolations} "
        + $"resurrected={ResurrectedAtMs}ms recovery={PostResurrectionGcds}gcd/{PostResurrectionPotency:0}pot";

    /// <summary>按动作名字打印使用次数，给人工核对"这一版到底在打什么"。</summary>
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

