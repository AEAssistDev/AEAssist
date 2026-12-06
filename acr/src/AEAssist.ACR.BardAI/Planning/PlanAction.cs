namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个搜索动作：<c>PlanAction(Action, Kind, Target)</c>。
/// 等待也是一条动作记录（<see cref="PlanActionKind.Wait"/>），于是"等待"与"放技能"在同一张候选表里被同样地比较。
/// </summary>
public readonly record struct PlanAction(
    // 机制侧的动作标识；Wait 时为 0。
    int ActionId,
    // 动作种类。
    PlanActionKind Kind,
    // 目标形式。
    PlanTarget Target)
{
    private const int WaitActionId = 0;

    /// <summary>等待到某个时刻；等待不允许带目标。</summary>
    public static PlanAction Wait(long untilMs)
    {
        if (!PlannerClock.IsKnown(untilMs))
            throw new ArgumentOutOfRangeException(nameof(untilMs), untilMs, "A wait must end at a known instant.");
        return new(WaitActionId, PlanActionKind.Wait, PlanTarget.Self) { WaitUntilMs = untilMs };
    }

    /// <summary>等待到某个时刻的具体时刻；非等待动作是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long WaitUntilMs { get; init; } = PlannerClock.UnknownMs;

    /// <summary>是否是一个等待动作。</summary>
    public bool IsWait => Kind == PlanActionKind.Wait;

    /// <summary>构造一条真实动作；Wait 种类必须走 <see cref="Wait"/>。</summary>
    public static PlanAction Of(int actionId, PlanActionKind kind, PlanTarget target)
    {
        if (actionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(actionId), actionId, "A real action needs a positive action id.");
        if (kind == PlanActionKind.Wait)
            throw new ArgumentException("Wait actions must be built through PlanAction.Wait.", nameof(kind));
        return new(actionId, kind, target);
    }

    /// <summary>同一条动作的身份（动作 + 种类 + 目标，不含等待时刻）。</summary>
    public bool SameIdentityAs(in PlanAction other) =>
        ActionId == other.ActionId && Kind == other.Kind && Target.Equals(other.Target);
}
