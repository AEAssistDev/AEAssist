namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// <see cref="PlanConstraintOwnership"/> 的**第一个读者**：给定一条约束，回答"规划器能不能自己选它"。
///
/// <para>
/// 三档归属在 P0/P1 只有类型、没有判定点。它们不是分类装饰，而是两种不同的问题：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="PlanConstraintOwnership.Automatic"/>：规划器自己推的。
/// 规划器可以选它、也可以在更优方案里**绕过**它（它本来就是个启发式）；</description></item>
/// <item><description><see cref="PlanConstraintOwnership.PlayerHeld"/>：玩家按住的意图
/// （"这一发我要打"）。规划器**不得主动放弃**它，但在声明过的紧急策略下可以被覆盖；</description></item>
/// <item><description><see cref="PlanConstraintOwnership.ExternalHeld"/>：外部系统/时间轴给的。
/// 规划器**既不得放弃也不得覆盖**。</description></item>
/// </list>
/// <para>
/// <b>为什么"不作为自选"与"算不算可行性证据"必须分开</b>：一条玩家按住的动作，
/// 规划器不该主动挑它（玩家自己会打，规划器挑它等于把同一发算两次）；
/// 但它一旦与某个窗口冲突，那条冲突**照样是真实的不可行证据**——
/// "因为玩家按住了这一发，所以那个窗口里排不下"是真话。把这件事压成一个
/// "要不要忽略这条约束"的布尔，会让两种完全不同的情形（不该选 / 不算数）同形。
/// </para>
/// </summary>
public static class PlanOwnershipGate
{
    /// <summary>
    /// 规划器是否**可以主动选择**这个动作。
    /// <see cref="PlanConstraintOwnership.PlayerHeld"/> 在这里返回 <c>false</c>：
    /// 玩家自己会打，规划器再挑一次等于重复计算同一发。
    /// </summary>
    public static bool IsSelfSelectable(PlanConstraintOwnership ownership) =>
        ownership == PlanConstraintOwnership.Automatic;

    /// <summary>
    /// 这条约束能否被**声明过的紧急策略**覆盖。
    /// <see cref="PlanConstraintOwnership.ExternalHeld"/> 一律不行——那是别人给的限制，
    /// 规划器无权单方面取消（与 <see cref="PlanConstraintSet.OverrideWithEmergencyPolicy"/> 同一条口径）。
    /// </summary>
    public static bool IsOverridableByEmergencyPolicy(PlanConstraintOwnership ownership) =>
        ownership != PlanConstraintOwnership.ExternalHeld;

    /// <summary>
    /// 这条约束**算不算**不可行证据。
    ///
    /// <para>
    /// 三档**全部算**。这一格刻意没有分支：把 <see cref="PlanConstraintOwnership.PlayerHeld"/>
    /// 排除在证据之外，就等于"玩家按住的动作造成的冲突不必报告"，而那句话是错的——
    /// 冲突是真的，只是解决方式不同（要么等玩家松手，要么报给他看）。
    /// 这里用常量而不是省略，是因为"省略"与"算过并决定全部算"在代码上长得一样，
    /// 而后来改的人无从分辨当初是哪一个。
    /// </para>
    /// </summary>
    public static bool CountsAsInfeasibilityEvidence(PlanConstraintOwnership ownership) =>
        ownership is PlanConstraintOwnership.Automatic
            or PlanConstraintOwnership.PlayerHeld
            or PlanConstraintOwnership.ExternalHeld;
}
