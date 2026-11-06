namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条约束。字段与契约（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）逐项对应：
/// <c>{ Kind, Hardness, Ownership, Subject, StartMs, EndMs, Source, Version }</c>，
/// 另加契约要求的"已知结束"标志 <see cref="HasKnownEnd"/>。
///
/// <para>
/// <see cref="Source"/> 是**这条约束凭什么存在**的字符串（例如"时间轴第二阶段停手"）。
/// 它进不可行证据，于是"为什么这个方案不可行"能一路追到提出约束的那一方，
/// 而不是只报告"有个硬约束被违反"。
/// </para>
/// <para>
/// <see cref="Version"/> 是**这条约束自己的**版本（同一个 <see cref="Subject"/> 被改写时递增）。
/// 它与 <see cref="PlanConstraintSet.Version"/> 是两级：集合版本管"整批换了"，
/// 单条版本管"这一条被改了"，缓存失效需要两级都看。
/// </para>
/// <para>
/// <b>"知道禁令、不知道什么时候解禁"是可表达的状态，不是缺省。</b>契约要求
/// "只知道当前开关而不知道未来恢复时刻时标记未知（<c>EndMs</c> 允许未知，配显式"已知结束"标志）"。
/// 所以 <see cref="EndMs"/> 在 <see cref="HasKnownEnd"/> 为假时是
/// <see cref="PlannerClock.UnknownMs"/>，且 <see cref="AppliesAt"/> / <see cref="Covers"/>
/// 会走"永远覆盖"的分支——**绝不**把未知当成"到视界为止"或"已结束"这类看起来合理的猜测。
/// 已知的定时解禁（<see cref="HasKnownEnd"/> 为真）必须进入未来规划。
/// </para>
/// </summary>
public readonly record struct PlanConstraint(
    // 约束种类。
    PlanConstraintKind Kind,
    // 硬度。
    PlanHardness Hardness,
    // 归属。
    PlanConstraintOwnership Ownership,
    // 主体：动作 id / 状态 id / 目标身份 / 类别，按 Kind 解释。
    int Subject,
    // 窗口起点（含），战斗毫秒。
    long StartMs,
    // 窗口终点（不含），战斗毫秒；HasKnownEnd 为假时是 UnknownMs。
    long EndMs,
    // 这条约束的来源说明。
    string Source,
    // 这条约束自己的版本。
    long Version,
    // 结束时刻是否已知。假表示"知道它此刻生效，但不知道什么时候解禁"。
    bool HasKnownEnd)
{
    /// <summary>
    /// 这条约束是否作用于给定时刻。
    ///
    /// <para>
    /// 结束时刻已知时按半开区间 <c>[StartMs, EndMs)</c>；未知时**从 <see cref="StartMs"/> 起一直生效**
    /// （"还没解禁"）。未知分支不能退化成"到某个默认终点"，那样会把一条仍然生效的禁令悄悄放掉。
    /// </para>
    /// </summary>
    public bool AppliesAt(long atMs) =>
        HasKnownEnd ? atMs >= StartMs && atMs < EndMs : atMs >= StartMs;

    /// <summary>
    /// 这条约束是否全程覆盖给定区间（用于"整个窗口都在禁令里"这类判断）。
    /// 结束时刻未知时只有在区间本身也未知的前提下才算覆盖——否则无从判断，返回 <c>false</c>。
    /// </summary>
    public bool Covers(long startMs, long endMs) =>
        HasKnownEnd
            ? StartMs <= startMs && endMs <= EndMs
            : StartMs <= startMs && !PlannerClock.IsKnown(endMs);

    /// <summary>硬约束违反即可不可行；软约束只扣分。</summary>
    public bool IsHard => Hardness == PlanHardness.Hard;

    /// <summary>是否是"必须做"的一类（义务），而不是"不许做"的一类（禁令）。</summary>
    public bool IsObligation => Kind is PlanConstraintKind.ActionObligation
        or PlanConstraintKind.EffectObligation
        or PlanConstraintKind.TriggerRequirement
        or PlanConstraintKind.TargetObligation;

    /// <summary>是否是"不许做"的一类。</summary>
    public bool IsProhibition => Kind is PlanConstraintKind.ActionBan
        or PlanConstraintKind.CategoryBan
        or PlanConstraintKind.WindowBan
        or PlanConstraintKind.TargetBan
        or PlanConstraintKind.ActionLock;

    /// <summary>这条约束的窗口是否非空（只有结束已知时才可判定；未知结束时返回 <c>false</c>）。</summary>
    public bool HasWindow => HasKnownEnd && EndMs > StartMs;

    /// <summary>
    /// 构造一条**结束时刻已知**的约束并校验形状：窗口必须非空、来源必须写清楚。
    /// **没有来源的约束不许进集合**——它进不了不可行证据，也就无法被追责。
    /// </summary>
    public static PlanConstraint Create(
        PlanConstraintKind kind,
        PlanHardness hardness,
        PlanConstraintOwnership ownership,
        int subject,
        long startMs,
        long endMs,
        string source,
        long version = 1)
    {
        if (!PlannerClock.IsKnown(startMs) || !PlannerClock.IsKnown(endMs))
            throw new ArgumentOutOfRangeException(nameof(startMs), startMs, "A constraint needs a known window.");
        if (endMs <= startMs)
            throw new ArgumentOutOfRangeException(nameof(endMs), endMs, "A constraint window must be non-empty.");
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("A constraint must name its source.", nameof(source));
        return new(kind, hardness, ownership, subject, startMs, endMs, source, version, HasKnownEnd: true);
    }

    /// <summary>
    /// 构造一条**只知道已经生效、不知道何时解禁**的约束。
    ///
    /// <para>
    /// 这个入口存在的理由：真实时间轴里"玩家刚被点名，禁到什么时候要等机制自己宣布"是常态。
    /// 逼调用方编一个结束时刻，就是逼它把未知写成一个确定的乐观值——而未知恰恰是这里最要紧的信息。
    /// </para>
    /// </summary>
    public static PlanConstraint CreateOpenEnded(
        PlanConstraintKind kind,
        PlanHardness hardness,
        PlanConstraintOwnership ownership,
        int subject,
        long startMs,
        string source,
        long version = 1)
    {
        if (!PlannerClock.IsKnown(startMs))
            throw new ArgumentOutOfRangeException(nameof(startMs), startMs, "A constraint needs a known start.");
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("A constraint must name its source.", nameof(source));
        return new(kind, hardness, ownership, subject, startMs, PlannerClock.UnknownMs, source, version, HasKnownEnd: false);
    }
}
