namespace AEAssist.ACR.BardAI;

// 动作不合法的原因。热路径（候选枚举）只带这个值，英文文本等审计/日志要的时候才拼——
// 每条被拒的候选都插一次字符串，光这一项就是每帧约 1 KB。
public enum PlanRejectionKind : byte
{
    None = 0,
    TerminalState,
    HardConstraint,
    WaitNotForward,
    WaitPastHorizon,
    WaitSpansHardLock,
    WaitSpansDeclaredLock,
    UnknownAction,
    GcdRemainderUnknown,
    GcdSlotRunning,
    NoWeaveSlot,
    AnimationLockUnknown,
    AnimationLockRunning,
    PrePullTooEarly,
    DeclaredActionLockWindow,
    NeedsHostileTarget,
    HostileTargetNotAccepted,
    TargetNotInEnemyTable,
    TargetNotActionable,
    OutsideDeclaredTargetableWindow,
    InsideDeclaredUntargetableWindow,
    OutOfRange,
    TooFewDotTicks,
    NoRecastCharge,
    GaugePrecondition
}

// 一条拒绝：哪个原因 + 判据里的几个读数（毫秒、千分之一码、跳数），全按原值存，不预先格式化。
public readonly record struct PlanRejection(
    PlanRejectionKind Kind,
    string? Detail = null,
    long Value = 0,
    long Limit = 0,
    long Extra = 0)
{
    public static PlanRejection None => default;

    // 给审计与死路记录用的英文原因；`None` 没有原因。
    public string? Describe() => Kind switch
    {
        PlanRejectionKind.None => null,
        PlanRejectionKind.TerminalState => "the state is terminal, so no action is legal",
        PlanRejectionKind.HardConstraint => "prohibited by a hard constraint",
        PlanRejectionKind.WaitNotForward => "wait must move forward in time",
        PlanRejectionKind.WaitPastHorizon => "wait must not pass the horizon",
        PlanRejectionKind.WaitSpansHardLock => "wait spans a hard action lock",
        PlanRejectionKind.WaitSpansDeclaredLock => "wait spans a declared action-lock window",
        PlanRejectionKind.UnknownAction => "unknown action",
        PlanRejectionKind.GcdRemainderUnknown => "the GCD remainder is unknown, so a GCD cannot be committed",
        PlanRejectionKind.GcdSlotRunning => "the GCD slot is still running",
        PlanRejectionKind.NoWeaveSlot => "the host has no weave slot open this frame",
        PlanRejectionKind.AnimationLockUnknown => "the animation lock remainder is unknown, so no action can be committed",
        PlanRejectionKind.AnimationLockRunning => "the animation lock is still running",
        PlanRejectionKind.PrePullTooEarly => $"this action would land at {Value} ms, {Limit - Value} ms before the pre-pull line of {Limit} ms (the pull is at {Extra} ms)",
        PlanRejectionKind.DeclaredActionLockWindow => "the action lands inside a known action-lock window",
        PlanRejectionKind.NeedsHostileTarget => "this action must be aimed at a hostile target",
        PlanRejectionKind.HostileTargetNotAccepted => "this action does not take a hostile target",
        PlanRejectionKind.TargetNotInEnemyTable => "the target is not in the enemy table",
        PlanRejectionKind.TargetNotActionable => "the target is not actionable (untargetable, invulnerable, or its facts are unreliable)",
        PlanRejectionKind.OutsideDeclaredTargetableWindow => "a declared targetable window says this instant cannot be attacked",
        PlanRejectionKind.InsideDeclaredUntargetableWindow => "the action lands inside a known untargetable window",
        PlanRejectionKind.OutOfRange => $"the target is out of range ({Value / 1_000f} yalms > {Limit / 1_000f} yalms)",
        PlanRejectionKind.TooFewDotTicks => $"the target will only live {Value} dot ticks, below the {Limit}-tick floor",
        PlanRejectionKind.NoRecastCharge => "no charge left in the recast group",
        PlanRejectionKind.GaugePrecondition => $"gauge precondition '{Detail}' is not satisfied",
        _ => "unspecified rejection"
    };
}
