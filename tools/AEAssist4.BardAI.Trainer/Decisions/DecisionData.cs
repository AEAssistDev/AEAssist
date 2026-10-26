using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条日志 GCD 施法在重放里的**命运**。`Decidable` 是决策点；其余是例外类。
///
/// 前四类来自计划 D1 的原文（no target / untargetable / dead / stop）；后三类是这套重放
/// 真正会遇到的、**不能算进那四类**的情况，单列而不是硬塞：
/// <list type="bullet">
/// <item>`Unmapped`：日志里这一发在世界的技能表里不存在（含映射不上的 id），根本没法决策；</item>
/// <item>`Unsubmitted`：落在这条 parse 的重放视界之外（最后几帧没跑到），没有帧可决策；</item>
/// <item>`GcdNotReady`：世界这一帧的 GCD 还没转好（重放的复唱基准是这条 parse 的中位数，
///       日志里被军神压短的段落在世界里打不出来）——这是重放口径的事实，不是策略的错；</item>
/// <item>`Precondition` / `Blacklisted`：世界拒了，原因指名道姓（前提不满足 / DoT 黑名单）；</item>
/// <item>`Rejected`：世界拒了，但帧上与回执里都没有可归类的判据，单列并留原因，不猜。</item>
/// </list>
/// </summary>
internal enum DecisionExceptionKind : byte
{
    /// <summary>决策点（不是例外）。</summary>
    Decidable,
    /// <summary>没有目标。</summary>
    NoTarget,
    /// <summary>目标不可选中。</summary>
    Untargetable,
    /// <summary>玩家死亡。</summary>
    Dead,
    /// <summary>时间轴上的停手窗（锁行动）。</summary>
    Stop,
    /// <summary>世界 GCD 未转好（漂移）。</summary>
    GcdNotReady,
    /// <summary>动作在技能表外（日志映射不上）。</summary>
    Unmapped,
    /// <summary>在重放视界之外（没有帧）。</summary>
    Unsubmitted,
    /// <summary>世界拒绝且帧上四类判据都不成立。</summary>
    Rejected,
    /// <summary>动作前提不满足（例如绝峰箭需要的灵魂之声在重放世界里不够：运气不同）。</summary>
    Precondition,
    /// <summary>目标在 DoT 黑名单里（时间轴数据）。</summary>
    Blacklisted,
}

/// <summary>决策点上策略候选面的一项：动作 + 当时的分数（与 `eval ceiling` 同一把尺）。</summary>
internal readonly record struct DecisionCandidate(BardAction Action, float Score);

/// <summary>
/// 一个 GCD 决策帧上**策略看到的东西**：状态快照、它自己的 ready GCD 候选面（分数降序 / 动作序号升序，
/// 与 `BardPolicy.Select` 逐位一致）、它会不会交（`Chosen` 为 null = 这一帧 hold）、以及候选第一名。
/// `Argmax` 与 `Chosen` 分开：hold 时策略仍然有第一名，只是没交。
/// </summary>
internal sealed record DecisionProbe(
    long AtMs,
    BardState State,
    IReadOnlyList<DecisionCandidate> Candidates,
    BardAction? Chosen,
    float ChosenScore,
    BardAction? Argmax,
    float ArgmaxScore);

/// <summary>
/// 一个**可决策的 GCD 决策点**：帧时刻、日志施法时刻、时间轴窗口、策略侧的快照、人类那一发。
/// 这是 `artifacts/reports/decisions/&lt;fight&gt;.jsonl` 的语义单位（JSON 一行一条）。
///
/// `HumanApplied = false` 表示这一帧**是**可决策的（GCD 就绪、活着、有可选中目标、不在停手窗），
/// 但世界拒了人那一发（proc / 充能 / 前提不满足）——帧仍然成立，状态与我们的选择都照常记录，
/// 只是「人类选择」在这一场世界里不可执行。这些点不进一致率的分母，由 <see cref="HumanRejection"/>
/// 单独计数。
/// </summary>
internal sealed record DecisionPoint(
    int Parse,
    int Index,
    long AtMs,
    long LogAtMs,
    string Window,
    DecisionProbe Probe,
    uint HumanActionId,
    BardAction Human,
    int? HumanRank,
    bool HumanInCandidates,
    bool HumanApplied,
    string? HumanRejection);

/// <summary>
/// 一条**不可决策**的日志 GCD 施法：属于哪一类、日志时刻、动作 id、当时的窗口与原因文本。
/// 每一发日志 GCD 施法（映射到世界技能表、且可执行的那些）恰好落进 `DecisionPoint` 或这里的一项——
/// 这条划分完整性就是 D1 的门。
/// </summary>
internal sealed record DecisionException(
    DecisionExceptionKind Kind,
    long LogAtMs,
    uint ActionId,
    string Window,
    long? AtMs,
    string Detail);

/// <summary>一条 parse 的 D1 读数：决策点 + 例外 + 计数（划分必须自洽）。</summary>
internal sealed record ParseDecisionReading(
    int Ordinal,
    FflogsReferenceSequence Parse,
    long? GcdDurationMs,
    IReadOnlyList<DecisionPoint> Points,
    IReadOnlyList<DecisionException> Exceptions,
    int LogGcdCasts,
    int WorldAcceptedGcds,
    int WorldGcdSubmissions)
{
    /// <summary>可决策的 GCD 周期数 = 决策点数。</summary>
    internal int DecidableCycles => Points.Count;

    /// <summary>世界真的接受了人那一发的决策点数（一致率与后悔评估的分母）。</summary>
    internal int AppliedCycles => Points.Count(static point => point.HumanApplied);

    /// <summary>人那一发被世界拒掉的决策点数（帧可决策，动作不可执行：proc / 充能 / 前提）。</summary>
    internal int UnappliedCycles => DecidableCycles - AppliedCycles;

    /// <summary>映射可执行 + 不可映射 = 全部日志 GCD 施法（划分的分母）。</summary>
    internal int UnexecutableGcdCasts { get; init; }

    /// <summary>落在视界之外（没有帧）的那些：`LogExecutableGcdCasts − 尝试数`。</summary>
    internal int UnsubmittedGcdCasts { get; init; }

    /// <summary>映射到世界技能表、可执行的日志 GCD 施法数（划分的分母）。</summary>
    internal int ExecutableGcdCasts { get; init; }

    /// <summary>划分完整性：每一发可执行施法恰好是决策点或一个例外。</summary>
    internal bool PartitionOk =>
        DecidableCycles + Exceptions.Count(static exception => exception.Kind != DecisionExceptionKind.Unmapped)
        == ExecutableGcdCasts;

    /// <summary>世界自己记的接受发数必须与「人那一发被接受」的决策点数一致（第三方对账）。</summary>
    internal bool WorldAgrees => WorldAcceptedGcds == AppliedCycles;

    /// <summary>施法滞后（决策帧 − 日志时刻）的分布，毫秒。</summary>
    internal long LagP50Ms { get; init; }

    internal long LagP90Ms { get; init; }

    internal long LagMaxMs { get; init; }

    /// <summary>滞后超过一帧（100 ms）的决策点数。</summary>
    internal int LagBeyondFrame { get; init; }

    /// <summary>滞后超过 500 ms 的决策点数（状态可能已经包含了人类"之后"的 oGCD 效果）。</summary>
    internal int LagBeyondHalfSecond { get; init; }

    /// <summary>这一条 parse 的动作一致率（世界接受的那部分决策点上：策略会交的那一发 == 人类那一发）。</summary>
    internal double Agreement { get; init; }

    /// <summary>人类那一发在策略候选面里的比例（**只看世界接受的那些点**；不在的话 D2 的 Q(human) 无定义）。</summary>
    internal double HumanInCandidates { get; init; }

    /// <summary>世界接受的点里，策略与人类一致的发数。</summary>
    internal int Matches { get; init; }
}

/// <summary>一个副本（一个参考集）的 D1 读数：逐 parse + 逐例外类计数 + 一致率。</summary>
internal sealed record FightDecisionReading(
    string Set,
    string Fight,
    IReadOnlyList<ParseDecisionReading> Parses)
{
    /// <summary>`--verify` 的第二跑是否与第一跑逐字节相同；null = 没开校验。</summary>
    internal bool? RerunIdentical { get; init; }

    /// <summary>`--verify` 抽的 10 个决策点在两跑之间是否逐字节相同；null = 没开校验。</summary>
    internal bool? SampleIdentical { get; init; }

    /// <summary>`--verify` 抽的帧数。</summary>
    internal int VerifySample { get; init; }

    internal int Decisions => Parses.Sum(static parse => parse.DecidableCycles);

    internal int AppliedDecisions => Parses.Sum(static parse => parse.AppliedCycles);

    internal int UnappliedDecisions => Decisions - AppliedDecisions;

    internal int LogGcdCasts => Parses.Sum(static parse => parse.LogGcdCasts);

    internal int ExecutableGcdCasts => Parses.Sum(static parse => parse.ExecutableGcdCasts);

    internal int UnexecutableGcdCasts => Parses.Sum(static parse => parse.UnexecutableGcdCasts);

    internal int WorldAcceptedGcds => Parses.Sum(static parse => parse.WorldAcceptedGcds);

    internal int Matches => Parses.Sum(static parse => parse.Matches);

    internal double Agreement => AppliedDecisions == 0 ? 0d : (double)Matches / AppliedDecisions;

    internal bool PartitionOk => Parses.All(static parse => parse.PartitionOk);

    internal bool WorldAgrees => Parses.All(static parse => parse.WorldAgrees);

    /// <summary>逐例外类的计数（固定顺序，缺项写 0 不省略）。</summary>
    internal IReadOnlyDictionary<DecisionExceptionKind, int> ExceptionCounts()
    {
        var counts = new SortedDictionary<DecisionExceptionKind, int>();
        foreach (var kind in Enum.GetValues<DecisionExceptionKind>())
            counts[kind] = 0;
        foreach (var parse in Parses)
            foreach (var exception in parse.Exceptions)
                counts[exception.Kind]++;
        return counts;
    }
}
