namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 内核事件种类。同刻事件的结算顺序是契约，不是实现细节：顺序写在这里，枚举值本身就是序（小者先结算），
/// <see cref="PlanEventOrder"/> 逐项绑定并测边界。每一条顺序都能从机制推出来：
///
/// <para>
/// <see cref="CombatTerminal"/> 最先——战斗已结束，后面的事件都不再有意义；
/// <see cref="ActionConfirmed"/> 早于一切到期类——本地确认晚到不得判机制失败、也不得触发重复补招；
/// 到期类（CastFinished/AnimationLockEnded/GcdReady/ChargeRestored）早于施加/刷新——本刻刚转好的复唱才能被本刻动作用掉；
/// <see cref="StatusApplied"/> 早于 <see cref="BuffExpired"/>——同刻"刷新"与"到期"同时发生时刷新续上、到期作废，
/// 否则一次续期会被算成两跳；<see cref="DotTick"/> 早于 <see cref="ObligationDeadline"/>——义务要看这一跳有没有发生，
/// 否则截止点前的最后一跳会被义务判定吞掉；出现/可攻击性变化早于 <see cref="EnemyDisappeared"/>——
/// 同刻"旧身体消失、新身体出现"按先出现再消失结算，身份复用不会被误判成同一个连续目标；
/// <see cref="WaitBoundary"/> 最后——它是派生事件，同刻的真实机制事件必须先结算完。
/// </para>
/// <para>
/// 环境事件各自成格同理：时间轴事件的四类若无对应种类，"已知的环境事件影响决策"就不成立（事件被填进状态也没人读）。
/// <see cref="DamageTaken"/> 排在 <see cref="DotTick"/> 之后（先结自己投资兑现的那一跳，再结环境收的账），
/// 且必须早于 <see cref="ObligationDeadline"/>；<see cref="Knockback"/> 排在 <see cref="DamageTaken"/> 之后——
/// 先后者决定"活没活下来"，位移改的是之后的射程与站位；<see cref="PhaseChanged"/> 排在
/// <see cref="EnemyTargetabilityChanged"/> 之前——阶段是因、区间是果。
/// </para>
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
    /// <summary>
    /// 已知的环境伤害落到玩家身上（时间轴宣布的伤害事件）。只提供边界与义务锚点，不提供伤害量：
    /// <see cref="PlanTimelineEvent"/> 不带威力/数值，凭空造一个数会让收益与真实结算脱钩且没有可见症状。
    /// </summary>
    DamageTaken = 10,
    /// <summary>击退落地（时间轴宣布的击退事件）。同 <see cref="DamageTaken"/>：位移量不可表示，所以不改距离读数。</summary>
    Knockback = 11,
    /// <summary>敌人出现。</summary>
    EnemyAppeared = 12,
    /// <summary>
    /// 阶段切换（时间轴宣布的阶段事件）。目标阶段号不可表示（<see cref="PlanTimelineEvent"/> 没有这个字段），
    /// 所以它是"一个必须停下来的时刻"，不是"把 <see cref="PlannerState.Phase"/> 设成某个值"。
    /// </summary>
    PhaseChanged = 13,
    /// <summary>敌人可攻击性变化（含免疫/不可选中）。</summary>
    EnemyTargetabilityChanged = 14,
    /// <summary>敌人消失。</summary>
    EnemyDisappeared = 15,
    /// <summary>随机机制判定（离线世界的确定性节拍也走这一格）。</summary>
    RandomResolution = 16,
    /// <summary>义务截止点。</summary>
    ObligationDeadline = 17,
    /// <summary>
    /// 开怪时刻（倒计时归零、第一发真正该命中目标的边界）。这一格补的是"搜索表示不了"的缺口，不是"少了一个事件种类"：
    /// 倒计时期间的推进路径只认机制事件，而 <see cref="PlannerState.PullAtMs"/> 不在事件表里，于是"等到开怪再出招"
    /// 在搜索空间里根本不存在（实测在还剩 14900ms 就交了猛者）。真正的修法在估值那一侧（倒计时期间增伤记 0），
    /// 这一格是它的配套：不给这个时刻，搜索连"停在这里等"都表示不了。
    /// 结算序必须在 <see cref="WaitBoundary"/> 之前——派生事件最后结算，所以这里是 18、WaitBoundary 是 19。
    /// </summary>
    PullBoundary = 18,
    /// <summary>等待边界（派生事件，只在有意义事件附近生成）。</summary>
    WaitBoundary = 19
}
