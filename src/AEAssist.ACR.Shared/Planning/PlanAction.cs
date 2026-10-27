namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个搜索动作：<c>PlanAction(Action, Kind, Target)</c>。
///
/// <para>
/// <see cref="ActionId"/> 是**机制侧的动作标识**（内核不认识 <c>ActionCatalogKey</c> 的字符串，
/// 也不该在热路径里比较字符串）。上层的动作目录负责 <c>ActionCatalogKey</c> ↔ <see cref="ActionId"/> 的映射，
/// 那是 P1 的职业接入工作。约定：0 表示"没有动作"，只允许 <see cref="PlanActionKind.Wait"/> 使用。
/// </para>
/// <para>
/// 等待**也是一条动作记录**（<see cref="PlanActionKind.Wait"/>），<see cref="WaitUntilMs"/> 说明等到哪一刻。
/// 这样"等待"与"放技能"在同一张候选表里被同样地比较，不需要在搜索外面特判。
/// </para>
/// </summary>
public readonly record struct PlanAction(
    // 机制侧的动作标识；Wait 时为 0。
    int ActionId,
    // 动作种类。
    PlanActionKind Kind,
    // 目标形式。
    PlanTarget Target)
{
    // 等待动作的固定标识。
    private const int WaitActionId = 0;

    /// <summary>等待到某个时刻。等待不允许带目标（没有目标可重选）。</summary>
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

    /// <summary>是否有真实动作（等待没有）。</summary>
    public bool HasAction => ActionId != WaitActionId;

    /// <summary>构造一条真实动作；Wait 种类必须走 <see cref="Wait"/>。</summary>
    public static PlanAction Of(int actionId, PlanActionKind kind, PlanTarget target)
    {
        if (actionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(actionId), actionId, "A real action needs a positive action id.");
        if (kind == PlanActionKind.Wait)
            throw new ArgumentException("Wait actions must be built through PlanAction.Wait.", nameof(kind));
        return new(actionId, kind, target);
    }

    /// <summary>同一条动作的身份（用于去重：动作 + 种类 + 目标，不含等待时刻）。</summary>
    public bool SameIdentityAs(in PlanAction other) =>
        ActionId == other.ActionId && Kind == other.Kind && Target.Equals(other.Target);
}
