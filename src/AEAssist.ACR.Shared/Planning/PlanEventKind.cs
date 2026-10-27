namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 内核事件种类。同刻事件的结算顺序是**契约**，不是实现细节：顺序写在
/// <see cref="PlanEventOrder"/> 里，枚举值的数值就是它（小者先结算）。
///
/// <para>
/// 为什么这个顺序是这样（每一条都能从机制推出来，不是拍脑袋）：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="CombatTerminal"/> 最先：战斗已经结束，后面全部事件都不再有意义，
/// 先结算它可以让同刻的 DoT 跳与确认事件一起作废。</description></item>
/// <item><description><see cref="ActionConfirmed"/> 早于一切"状态到期"：本地确认晚到不得判机制失败，
/// 也不得触发重复补招，所以"这一发确实发生了"必须先记账。</description></item>
/// <item><description>到期类（<see cref="CastFinished"/>/<see cref="AnimationLockEnded"/>/
/// <see cref="GcdReady"/>/<see cref="ChargeRestored"/>）早于"施加/刷新"：本刻刚转好的复唱才能被本刻的动作用掉。</description></item>
/// <item><description><see cref="StatusApplied"/> 早于 <see cref="BuffExpired"/>：同一毫秒里"刷新"
/// 与"到期"同时发生时，刷新续上、到期作废，不能先到期再刷新把一次续期算成两跳。</description></item>
/// <item><description><see cref="DotTick"/> 早于 <see cref="ObligationDeadline"/>：跳伤先结算，
/// 义务再看"这一跳有没有发生"，否则截止点前的最后一跳会被义务判定吞掉。</description></item>
/// <item><description><see cref="EnemyAppeared"/>/<see cref="EnemyTargetabilityChanged"/> 早于
/// <see cref="EnemyDisappeared"/>：同刻的"旧身体消失、新身体出现"按先出现再消失结算，
/// 目标身份复用不会被误判成同一个 CONTINUOUS 目标。</description></item>
/// <item><description><see cref="WaitBoundary"/> 最后：等待边界是**派生**事件（"下一次有意义事件"），
/// 同刻的真实机制事件必须先结算完，否则等待会在机制事件之前抢走这一毫秒。</description></item>
/// </list>
/// </summary>
public enum PlanEventKind : byte
{
    /// <summary>战斗终止（击杀/团灭/离开战斗）。</summary>
    CombatTerminal = 0,
    /// <summary>本地观测到动作确认（三时刻里的 `ObservedConfirmedAtMs`）。</summary>
    ActionConfirmed = 1,
    /// <summary>动作被拒绝或确认超时。</summary>
    ActionFailed = 2,
    /// <summary>施法结束。</summary>
    CastFinished = 3,
    /// <summary>动画锁结束。</summary>
    AnimationLockEnded = 4,
    /// <summary>GCD 就绪。</summary>
    GcdReady = 5,
    /// <summary>复唱充能恢复一层。</summary>
    ChargeRestored = 6,
    /// <summary>状态被施加（含 DoT 快照锁定）。</summary>
    StatusApplied = 7,
    /// <summary>buff/proc/连击到期。</summary>
    BuffExpired = 8,
    /// <summary>DoT 跳伤。</summary>
    DotTick = 9,
    /// <summary>敌人出现。</summary>
    EnemyAppeared = 10,
    /// <summary>敌人可攻击性变化（含免疫/不可选中）。</summary>
    EnemyTargetabilityChanged = 11,
    /// <summary>敌人消失。</summary>
    EnemyDisappeared = 12,
    /// <summary>随机机制判定（离线世界的确定性节拍也走这一格）。</summary>
    RandomResolution = 13,
    /// <summary>义务截止点。</summary>
    ObligationDeadline = 14,
    /// <summary>等待边界（派生事件，只在有意义事件附近生成）。</summary>
    WaitBoundary = 15
}
