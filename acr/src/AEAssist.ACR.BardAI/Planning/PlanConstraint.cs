namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条约束。字段与契约（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）逐项对应，另加"已知结束"标志 <see cref="HasKnownEnd"/>。
/// <see cref="Source"/> 是这条约束凭什么存在的说明，会进不可行证据，于是"为什么不可行"能追到提出约束的一方。
/// <see cref="Version"/> 是这条约束自己的版本，与 <see cref="PlanConstraintSet.Version"/> 两级：集合版本管整批换了，单条版本管这一条被改了。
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
    /// 这条约束是否作用于给定时刻。结束未知时从 <see cref="StartMs"/> 起一直生效，不退化成"到某个默认终点"。
    /// </summary>
    public bool AppliesAt(long atMs) =>
        HasKnownEnd ? atMs >= StartMs && atMs < EndMs : atMs >= StartMs;

    /// <summary>
    /// 这条约束是否全程覆盖给定区间。结束未知时只有区间也未知才算覆盖，否则无从判断，返回 <c>false</c>。
    /// </summary>
    public bool Covers(long startMs, long endMs) =>
        HasKnownEnd
            ? StartMs <= startMs && endMs <= EndMs
            : StartMs <= startMs && !PlannerClock.IsKnown(endMs);

    /// <summary>硬约束违反即可不可行；软约束只扣分。</summary>
    public bool IsHard => Hardness == PlanHardness.Hard;

    /// <summary>是否是"必须做"的一类（义务）。</summary>
    public bool IsObligation => Kind is PlanConstraintKind.ActionObligation
        or PlanConstraintKind.EffectObligation
        or PlanConstraintKind.TriggerRequirement
        or PlanConstraintKind.TargetObligation;

    /// <summary>这条约束的窗口是否非空（只有结束已知时才可判定）。</summary>
    public bool HasWindow => HasKnownEnd && EndMs > StartMs;

    /// <summary>
    /// 构造一条结束时刻已知的约束并校验形状：窗口非空、来源写清楚。
    /// 没有来源的约束不许进集合——它进不了不可行证据，也就无法被追责。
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
    /// 构造一条只知道已经生效、不知道何时解禁的约束。逼调用方编一个结束时刻就是让它把未知写成乐观值。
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
