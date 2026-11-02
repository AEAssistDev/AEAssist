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
/// <para>
/// <b>环境事件的三格是后来补上的，理由同属上面那套规则</b>（2026-10-29）。补它们的原因是
/// <see cref="PlanTimelineEventKind"/> 的六类里有四类在推进路径上**没有对应种类**，
/// 于是"已知的环境事件影响决策"这句话始终不成立——事件被填进状态也没人读。
/// 逐条：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="DamageTaken"/> 排在 <see cref="DotTick"/> 之后：同刻两类都是伤害，
/// 先结**自己挂上去的**那一跳（那是自己的投资在兑现），再结环境收的账。
/// 它必须早于 <see cref="ObligationDeadline"/>——同一条规则：义务要看这一下打没打进来，
/// 否则"减伤覆盖了这次伤害"永远差一拍。</description></item>
/// <item><description><see cref="Knockback"/> 排在 <see cref="DamageTaken"/> 之后：击退通常伴随伤害，
/// 先把伤害结掉，"这一下活没活下来"才有答案；再处理位移，因为位移改的是**之后**的射程与站位。</description></item>
/// <item><description><see cref="PhaseChanged"/> 排在 <see cref="EnemyTargetabilityChanged"/> 之前：
/// 阶段是**因**、可攻击区间是**果**。同一毫秒里时间轴同时宣布两者时，
/// 先落阶段、再落区间，否则区间会被上一个阶段的规则判一次。</description></item>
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
    /// <summary>
    /// 已知的环境伤害落到玩家身上（时间轴宣布的伤害事件）。
    ///
    /// <para>
    /// 它只提供**边界与义务锚点**，不提供伤害量：<see cref="PlanTimelineEvent"/> 不带威力/伤害数值，
    /// 而凭空造一个数会让收益与真实结算脱钩且没有任何可见症状。
    /// 量级缺口登记在 <see cref="PlanTimelineEventKind.Damage"/> 的文档里。
    /// </para>
    /// </summary>
    DamageTaken = 10,
    /// <summary>
    /// 击退落地（时间轴宣布的击退事件）。同 <see cref="DamageTaken"/>：边界与锚点，
    /// 位移量不可表示，所以不改距离读数。
    /// </summary>
    Knockback = 11,
    /// <summary>敌人出现。</summary>
    EnemyAppeared = 12,
    /// <summary>
    /// 阶段切换（时间轴宣布的阶段事件）。
    ///
    /// <para>
    /// 排在 <see cref="EnemyTargetabilityChanged"/> 之前：阶段是因、区间是果。
    /// 目标阶段号不可表示（<see cref="PlanTimelineEvent"/> 没有这个字段），
    /// 所以它现在是"一个必须停下来的时刻"，不是"把 <see cref="PlannerState.Phase"/> 设成某个值"。
    /// </para>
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
    /// 开怪时刻（倒计时归零、第一发真正该命中目标的边界）。
    ///
    /// <para>
    /// <b>这一格补的是一个"搜索表示不了"的缺口，不是"少了一个事件种类"。</b>
    /// 在此之前倒计时期间的推进路径只认机制事件（GCD 就绪、复唱恢复、DoT 到期……），
    /// 而 <see cref="PlannerState.PullAtMs"/> **不在事件表里**，于是从当前时刻到开怪
    /// 那一段没有任何边界可以停——搜索要么现在出招、要么一路推进到某个机制事件，
    /// "等到开怪那一刻再出招"这条路径**在搜索空间里根本不存在**。
    /// </para>
    /// <para>
    /// 读数（<c>--ai-run</c> 倒计时阶段，2026-11-03）：15 000 ms 倒计时里，
    /// 规划器在还剩 **14 900 ms** 就交了猛者（101）、14 300 ms 交了战斗之声（118）。
    /// 两者都是 25 000 ms 的爆发开关，提前 14.9 秒开掉意味着整段爆发窗落在开怪之前。
    /// </para>
    /// <para>
    /// **真正的修法在估值那一侧**（`BardPlannerBridge.BuffCarryValue`：倒计时期间增伤记 0）。
    /// 这一格是它的配套：不给出这个时刻，搜索连"停在这里等"都表示不了，
    /// 于是那条修法只能改变数值、无法改变路径。
    /// </para>
    /// <para>
    /// 结算序排在 <see cref="WaitBoundary"/> **之前**：等待边界是派生事件（"下一次有意义事件"），
    /// 而开怪是世界确实进入战斗的**真实**事件，契约要求派生事件最后结算。
    /// 数值因此是 18、`WaitBoundary` 顺延到 19——那两格的相对次序没变，只是让出了下标。
    /// </para>
    /// </summary>
    PullBoundary = 18,
    /// <summary>等待边界（派生事件，只在有意义事件附近生成）。</summary>
    WaitBoundary = 19
}
