namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanConstraintOwnership"/> 的第一个读者：给定一条约束，回答"规划器能不能自己选它"。
/// 三档归属不是分类装饰——<see cref="PlanConstraintOwnership.Automatic"/> 可以选也可以绕过（它本来是启发式）；
/// <see cref="PlanConstraintOwnership.PlayerHeld"/> 不得主动放弃，但声明过的紧急策略可覆盖；
/// <see cref="PlanConstraintOwnership.ExternalHeld"/> 既不得放弃也不得覆盖。
///
/// <para>
/// "不作为自选"与"算不算可行性证据"必须分开：玩家按住的动作，规划器不该主动挑它（玩家自己会打，再挑等于算两次），
/// 但它一旦与某个窗口冲突，那条冲突照样是真实的不可行证据。压成一个"要不要忽略这条约束"的布尔，
/// 会让"不该选"与"不算数"两种完全不同的情形同形。
/// </para>
/// </summary>
public static class PlanOwnershipGate
{
    /// <summary>规划器是否可以主动选择这个动作。PlayerHeld 返回 <c>false</c>：玩家自己会打，再挑一次等于重复计算同一发。</summary>
    public static bool IsSelfSelectable(PlanConstraintOwnership ownership) =>
        ownership == PlanConstraintOwnership.Automatic;

    /// <summary>
    /// 这条约束能否被声明过的紧急策略覆盖。<see cref="PlanConstraintOwnership.ExternalHeld"/> 一律不行：
    /// 那是别人给的限制，规划器无权单方面取消（与 <see cref="PlanConstraintSet.OverrideWithEmergencyPolicy"/> 同一口径）。
    /// </summary>
    public static bool IsOverridableByEmergencyPolicy(PlanConstraintOwnership ownership) =>
        ownership != PlanConstraintOwnership.ExternalHeld;

    /// <summary>
    /// 这条约束算不算不可行证据。三档全部算，这一格刻意没有分支：把 PlayerHeld 排除在证据之外，
    /// 等于说"玩家按住的动作造成的冲突不必报告"，而冲突是真的，只是解决方式不同。
    /// 用常量而不是省略：两者编译结果一样，之后改的人却无从分辨当初写的是哪一种。
    /// </summary>
    public static bool CountsAsInfeasibilityEvidence(PlanConstraintOwnership ownership) =>
        ownership is PlanConstraintOwnership.Automatic
            or PlanConstraintOwnership.PlayerHeld
            or PlanConstraintOwnership.ExternalHeld;
}
