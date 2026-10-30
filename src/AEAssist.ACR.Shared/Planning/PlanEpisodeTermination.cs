namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一次标注/续跑为什么停下来**：真实的终局，还是我们只是不再往下看了。
///
/// <para>
/// 计划 §7.1 第 3 条的原话是"真实战斗结束为 terminal；预算截止是 truncated，
/// **不给零尾回报**"。这一档就是那句话的可编译形式。
/// </para>
/// <para>
/// <b>为什么不能靠 <see cref="PlanTeacherConfidence"/> 代替。</b>
/// 那三档说的是"我有多信这个数"（已证最优 / 预算内最好 / 不可用），而本类型说的是
/// "视界之外还有没有未来"。两者**正交**：
/// 一次把视界钉在战斗终点上的穷举既是 <c>Proven</c> 又是真终局；
/// 一次在战斗打到一半时到点的搜索既 <c>BudgetLimited</c> 又是截断。
/// 而最容易出错的是第三种：**搜索很干净地穷尽了，但它穷尽的是一个提前钉死的窗口**——
/// 那时 `OptimalityProven` 为真、`CapReached` 为假、读数上一切正常，
/// 只有"这个窗口早于战斗终点"这一个事实能说明末端那笔 <c>TerminalValue = 0</c> 是
/// "我算到这儿为止"，不是"以后什么都没有"。
/// </para>
/// <para>
/// 本仓已经在这个形状上错过一次（`PlanTeacher.ReplayTerminalValue` 曾把
/// <c>CombatEndMs</c> 钉在视界上，于是 48 个样本的 <c>tv</c> 全是 0，而
/// <c>Validate()</c> 只查 <c>NaN</c> 不查 0，一路绿灯）。把"窗口早于终点"记成一个
/// 独立字段，是让那个错误在读数上**不可能再隐形**的唯一办法。
/// </para>
/// </summary>
public enum PlanEpisodeTermination : byte
{
    /// <summary>
    /// 不知道：没跑到末端（没找到方案），或调用方没有给出可判定的视界。
    /// **它既不是终局也不是截断**——两句话都不许说。
    /// </summary>
    Unknown = 0,

    /// <summary>真实终局：**战斗结束时刻**已到（<c>CombatEndMs</c> 已知且不晚于末端）。</summary>
    CombatEnded = 1,

    /// <summary>真实终局：角色死亡。</summary>
    Died = 2,

    /// <summary>
    /// **截断**：视界到了，而战斗终点在视界之后（或未知）。
    /// 末端那笔估值是"窗口结束"，不是"没有未来"。
    /// </summary>
    HorizonReached = 3,

    /// <summary>**截断**：oracle 的自身上限（动作数/等待数/候选缓冲/计划长度/推进数）剪过枝。</summary>
    CapReached = 4,

    /// <summary>**截断**：节点预算用完，还有节点没展开。</summary>
    BudgetReached = 5,

    /// <summary>
    /// **截断**：某条末端的收益读不出（<c>NaN</c>）。
    ///
    /// <para>
    /// 它单独一档而不是并进"预算不够"，因为处置方向不同：
    /// 那几档靠加预算能改善，这一档要靠**补一条事实**（DoT 快照未锁定、战斗终点未知）。
    /// </para>
    /// </summary>
    InformationGap = 6
}

/// <summary>
/// <see cref="PlanEpisodeTermination"/> 的判据与合并规则。
/// </summary>
public static class PlanEpisodeTerminations
{
    /// <summary>
    /// **这是不是真实终局**（视界之外确实没有未来）。
    ///
    /// <para>
    /// 只有 <see cref="PlanEpisodeTermination.CombatEnded"/> 与
    /// <see cref="PlanEpisodeTermination.Died"/> 为真。
    /// <see cref="PlanEpisodeTermination.Unknown"/> 为假：不知道不能读成知道。
    /// </para>
    /// </summary>
    public static bool IsTerminal(this PlanEpisodeTermination termination) =>
        termination is PlanEpisodeTermination.CombatEnded or PlanEpisodeTermination.Died;

    /// <summary>
    /// **这是不是截断**（我们只是不再往下看了）。
    ///
    /// <para>
    /// 截断的末端估价**不得**被当作 0 参与任何和：那会把"没算"变成"没有"。
    /// </para>
    /// </summary>
    public static bool IsTruncated(this PlanEpisodeTermination termination) =>
        termination is PlanEpisodeTermination.HorizonReached
            or PlanEpisodeTermination.CapReached
            or PlanEpisodeTermination.BudgetReached
            or PlanEpisodeTermination.InformationGap;

    /// <summary>这一档是否给出了结论（既不是终局也不是截断，就是没结论）。</summary>
    public static bool IsKnown(this PlanEpisodeTermination termination) =>
        termination.IsTerminal() || termination.IsTruncated();

    /// <summary>
    /// **合并两份读数时取哪一档**：取更不可信的那一份。
    ///
    /// <para>
    /// 规则只有三条，按顺序：
    /// </para>
    /// <list type="number">
    /// <item><description>任一方是 <see cref="PlanEpisodeTermination.Unknown"/> ⇒ 也是 Unknown。
    /// 一条不知道来路的标签会污染均值，"不知道"不能与"知道"取平均；</description></item>
    /// <item><description>任一方是截断 ⇒ 报那一方的截断档（都截断时取更靠后的那一档，
    /// 因为它的处置更贵：<c>InformationGap</c> 要补事实，<c>BudgetReached</c> 只要加预算）；</description></item>
    /// <item><description>都是真终局 ⇒ <see cref="PlanEpisodeTermination.Died"/> 优先于
    /// <see cref="PlanEpisodeTermination.CombatEnded"/>：死亡截短了未来，
    /// 把它读成"战斗打完了"会让那条世界线的均值偏高。</description></item>
    /// </list>
    /// </summary>
    public static PlanEpisodeTermination Combine(
        this PlanEpisodeTermination left,
        PlanEpisodeTermination right)
    {
        if (left == PlanEpisodeTermination.Unknown || right == PlanEpisodeTermination.Unknown)
            return PlanEpisodeTermination.Unknown;
        if (left.IsTruncated() && right.IsTruncated())
            return (byte)left >= (byte)right ? left : right;
        if (left.IsTruncated())
            return left;
        if (right.IsTruncated())
            return right;
        return left == PlanEpisodeTermination.Died || right == PlanEpisodeTermination.Died
            ? PlanEpisodeTermination.Died
            : PlanEpisodeTermination.CombatEnded;
    }

    /// <summary>一行可读描述（不含中文，进读数）。</summary>
    public static string Describe(this PlanEpisodeTermination termination) => termination switch
    {
        PlanEpisodeTermination.Unknown => "unknown",
        PlanEpisodeTermination.CombatEnded => "combat-ended",
        PlanEpisodeTermination.Died => "died",
        PlanEpisodeTermination.HorizonReached => "horizon-reached",
        PlanEpisodeTermination.CapReached => "cap-reached",
        PlanEpisodeTermination.BudgetReached => "budget-reached",
        PlanEpisodeTermination.InformationGap => "information-gap",
        _ => "unrecognised"
    };

    /// <summary>
    /// 从"起点 + 视界 + oracle 读数"判定终止档。
    ///
    /// <para>
    /// <b>判据必须用调用方给的 <c>CombatEndMs</c>，不能用搜索内部那份。</b>
    /// <see cref="PlanOracle.Solve"/> 会把起点的战斗终点**收紧**到本次视界
    /// （<c>HorizonOf</c>），那是为了让末端估值可读。但"收紧过"这件事本身正是本类型要报的：
    /// 用收紧后的状态去判，每一次搜索都长成"战斗在窗口末端结束"，于是
    /// <see cref="PlanEpisodeTermination.HorizonReached"/> 这一档永远不可达。
    /// </para>
    /// </summary>
    /// <param name="start">标注的起点（**用调用方给的那一份，不要用被钉过终点的副本**）。</param>
    /// <param name="horizonMs">本次视界（绝对时刻）。</param>
    /// <param name="statistics">oracle 读数（用来区分三种截断）。</param>
    public static PlanEpisodeTermination Classify(
        in PlannerState start,
        long horizonMs,
        in PlanOracleStatistics statistics)
    {
        // 起点就死了 / 战斗已经结束：真实的终局，不需要看搜索怎么停的。
        if (start.IsDead)
            return PlanEpisodeTermination.Died;
        if (start.IsCombatEnded || start.HasCombatEndedBy(start.NowMs))
            return PlanEpisodeTermination.CombatEnded;

        // **搜索侧的截断优先于"到点"。**
        //
        // 一次在 300ms 处被节点预算掐断的搜索，它的末端根本不在视界上；
        // 若先判"视界到了"就会把"我没展开完"写成"窗口结束"，
        // 而那两句话的处置完全不同（加预算 vs 换视界）。
        //
        // 三档的分辨只在处置：读不出的末端要**补一条事实**，节点预算要**加钱**，
        // 自身上限要**改上限**。压成一个"截断"布尔会让这三件事在日志上同形。
        if (statistics.UnscoredTerminals > 0)
            return PlanEpisodeTermination.InformationGap;
        if (statistics.Search.BudgetReached)
            return PlanEpisodeTermination.BudgetReached;
        if (statistics.CapReached)
            return PlanEpisodeTermination.CapReached;

        return ClassifyWindow(start, horizonMs);
    }

    /// <summary>
    /// 不依赖 <see cref="PlanOracleStatistics"/> 的判定入口，给**不用 oracle 的**搜索用
    /// （<see cref="PlanRollingTeacher"/> 逐段跑 oracle，但对外只留一个"有没有截断过"的布尔）。
    /// </summary>
    /// <param name="start">标注的起点。</param>
    /// <param name="horizonMs">本次视界（绝对时刻）。</param>
    /// <param name="searchTruncated">搜索有没有被任何一种上限剪过枝。</param>
    /// <param name="informationGap">有没有末端因为读不出数而没被评估。</param>
    public static PlanEpisodeTermination Classify(
        in PlannerState start,
        long horizonMs,
        bool searchTruncated,
        bool informationGap = false)
    {
        if (start.IsDead)
            return PlanEpisodeTermination.Died;
        if (start.IsCombatEnded || start.HasCombatEndedBy(start.NowMs))
            return PlanEpisodeTermination.CombatEnded;

        if (informationGap)
            return PlanEpisodeTermination.InformationGap;
        if (searchTruncated)
            return PlanEpisodeTermination.CapReached;

        return ClassifyWindow(start, horizonMs);
    }

    // "搜索本身干净"这一档的判定：窗口结束 vs 战斗结束。
    private static PlanEpisodeTermination ClassifyWindow(in PlannerState start, long horizonMs)
    {
        if (!PlannerClock.IsKnown(horizonMs))
            return PlanEpisodeTermination.Unknown;

        // **视界早于战斗终点 ⇒ 这是截断，不是终局。**
        // 战斗终点未知时同样只能算截断：不知道后面还有多久，不等于"没有后面"。
        if (!PlannerClock.IsKnown(start.CombatEndMs) || horizonMs < start.CombatEndMs)
            return PlanEpisodeTermination.HorizonReached;

        // 战斗终点落在窗口之内：走到视界就是走到终点，0 是精确读数。
        return PlanEpisodeTermination.CombatEnded;
    }
}
