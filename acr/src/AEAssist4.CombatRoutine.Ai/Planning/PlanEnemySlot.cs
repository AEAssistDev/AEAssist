namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 敌人的一个槽位：生命周期身份、HP、可攻击性、距离/范围事实、自身状态与 DoT 快照。
/// 身份用 <see cref="PlanTargetId"/>（带生命周期序号），同一 <c>ObjectId</c> 重生后这里是另一个槽位，
/// 旧 DoT 快照不会跟着新身体走。
/// </summary>
public struct PlanEnemySlot
{
    /// <summary>生命周期身份；<see cref="PlanTargetId.None"/> 表示这个槽位没用。</summary>
    public PlanTargetId Identity;

    /// <summary>当前 HP；是否可用看 <see cref="HasKnownHp"/>。</summary>
    public uint Hp;

    /// <summary>最大 HP。</summary>
    public uint MaxHp;

    /// <summary>HP 是否读得到。</summary>
    public bool HasKnownHp;

    /// <summary>当前是否可被选中为目标。</summary>
    public bool IsTargetable;

    /// <summary>当前是否免疫伤害。</summary>
    public bool IsInvulnerable;

    /// <summary>
    /// 以这个目标为 AoE 中心时，一发群体技能能覆盖到的敌对单位数（含它自己；0 = 没算过）。
    /// 存的是答案而不是原料：坐标说明不了"选哪个目标覆盖更多"，而覆盖判定属于几何不属于决策；
    /// 贪心即可，不要求精准。**0 与"算了但覆盖 0 个"不同**——后者不会发生，消费方看到 0 应退回按单体处理。
    /// 放在 <see cref="IsInvulnerable"/> 之后是刻意的：它落在原有的填充里，不抬高状态占用的字节数。
    /// </summary>
    public byte AoeCoverage;

    /// <summary>距离玩家的距离（千分之一雅尔姆）；未知为 -1。</summary>
    public int DistanceMilliYalms;

    /// <summary>碰撞箱半径（千分之一雅尔姆）；未知为 -1。</summary>
    public int HitboxRadiusMilliYalms;

    /// <summary>
    /// 预计还能在场多久（毫秒）；未知为 <see cref="UnknownRemainingLifeMs"/>。
    ///
    /// <para>
    /// 这个字段存在的唯一理由是 DoT 的收益挂在它上面：一条 45 秒的 DoT 在 3 秒后消失的目标身上一跳也跳不出来，
    /// 没有这个事实估值会按满跳计价，于是搜索优先给马上要消失的目标铺 DoT，而读数上完全看不出这是错的。
    /// 未知用显式的负哨兵，不是"活到无穷"——把"不知道"当成"永久存活"会让"读不到寿命"与"确定能活很久"同价。
    /// </para>
    /// <para>
    /// 哨兵是 -1 而不是 0：0 是结构体默认值，而 `PlannerState` 到处按值复制、还有大量只填了
    /// `Identity`/`IsTargetable` 的夹具；把 0 读成"寿命零点"会让那些夹具的 DoT 线整条消失。
    /// </para>
    /// </summary>
    public int EstimatedRemainingLifeMs;

    /// <summary>寿命未知的哨兵值（为什么不是 0 见 <see cref="EstimatedRemainingLifeMs"/>）。</summary>
    public const int UnknownRemainingLifeMs = -1;

    /// <summary>这个敌人的状态/DoT 表；DoT 槽位的 <see cref="PlanStatusSlot.ExpiresAtMs"/> 就是快照到期。</summary>
    public PlanEnemyStatusTable Statuses;

    /// <summary>这个敌人读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实敌人。</summary>
    public readonly bool IsUsed => !Identity.IsNone;

    /// <summary>
    /// 此刻能否对它使用需要目标的动作（可选中 + 不免疫 + 读数可靠）。
    /// "可靠"是 <see cref="PlanFactStamp.IsReliable"/>，不是"已知"：估计值是跨帧推断出来的，
    /// 可以拿来排序候选，但不能进硬可行性判定——那是把猜测当成证据。
    /// </summary>
    public readonly bool IsActionable =>
        IsUsed && IsTargetable && !IsInvulnerable && Stamp.IsReliable;

    /// <summary>
    /// 给它铺一条 <paramref name="durationMs"/> 长的 DoT，最多能跳出几跳：上限取 DoT 时长与"还能在场多久"的较小者。
    /// 寿命未知时按整条时长算——不知道就不要据此缩短，但也不因此加长。
    /// "未知"包含非正值：<see cref="UnknownRemainingLifeMs"/> 是显式哨兵，0 是结构体默认值（没人填过）。
    /// </summary>
    public readonly long DotTicksWithin(long durationMs, long tickMs)
    {
        if (tickMs <= 0)
            return 0;

        var usable = EstimatedRemainingLifeMs <= 0
            ? durationMs
            : Math.Min(durationMs, EstimatedRemainingLifeMs);
        return usable / tickMs;
    }
}
