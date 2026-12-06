namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个状态事件的数值效果类别——回答"它改变了什么量"，与 <see cref="PlanEventKind"/>（同刻全序名次）正交。
/// 分开是因为一对多关系真实存在：<see cref="PlanEventKind.BuffExpired"/> 可能是 DoT 到期也可能是自身 buff 到期，
/// 而 <see cref="PlanEventKind.ChargeRestored"/> 与 <see cref="PlanEventKind.GcdReady"/> 的数值效果同类。
/// </summary>
public enum PlanEventEffect : byte
{
    /// <summary>只发生、不改变任何数值（例如读条开始）。</summary>
    None = 0,

    /// <summary>伤害：<c>Amount</c> 是伤害量。</summary>
    Damage = 1,

    /// <summary>DoT 跳伤：<c>Amount</c> 是这一跳的伤害量。</summary>
    DotTick = 2,

    /// <summary>层数变化：<c>Amount</c> 是变化量（可负）。</summary>
    GaugeDelta = 3,

    /// <summary>获得/刷新状态：<c>AmountMs</c> 是新的剩余时长。</summary>
    StatusApplied = 4,

    /// <summary>状态到期：<c>AmountMs</c> 是它本来的剩余时长（用来对账）。</summary>
    StatusExpired = 5,

    /// <summary>复唱层数恢复：<c>AmountMs</c> 是这一层的间隔。</summary>
    ChargeRestored = 6,

    /// <summary>目标消失/出现等身份事件：不改变数值，但改变后续可打性。</summary>
    Identity = 7
}
