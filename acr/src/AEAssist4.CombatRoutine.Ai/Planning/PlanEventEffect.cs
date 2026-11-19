namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个状态事件的**数值效果类别**。与 <see cref="PlanEventKind"/> 分工不同：
/// 后者回答"这件事在同刻全序里排第几"，前者回答"它改变了什么量"。
///
/// <para>
/// 分开是因为两者的一对多关系真实存在：<see cref="PlanEventKind.BuffExpired"/> 既可能是
/// "DoT 到期"（少若干跳伤害）也可能是"自身 buff 到期"（前提变假），
/// 而 <see cref="PlanEventKind.ChargeRestored"/> 与 <see cref="PlanEventKind.GcdReady"/>
/// 的数值效果是同一类。把它们压成一档，读事件的一方就必须靠猜。
/// </para>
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
