namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 敌人的一个槽位：生命周期身份、HP、可攻击性、距离/范围事实、自身状态与 DoT 快照。
///
/// <para>
/// 契约"每个敌人"一组要的是"生命周期身份、HP、可攻击性、距离/范围事实、状态、自身 DoT 快照"。
/// 身份用 <see cref="PlanTargetId"/>（带生命周期序号），所以同一 <c>ObjectId</c> 重生后这里是**另一个槽位**，
/// 旧 DoT 快照不会跟着新身体走。
/// </para>
/// </summary>
public struct PlanEnemySlot
{
    /// <summary>生命周期身份；<see cref="PlanTargetId.None"/> 表示这个槽位没用。</summary>
    public PlanTargetId Identity;

    /// <summary>当前 HP；未知为 <see cref="PlannerClock.UnknownMs"/> 这一档的哨兵（用 <see cref="HasKnownHp"/> 判断）。</summary>
    public uint Hp;

    /// <summary>最大 HP。</summary>
    public uint MaxHp;

    /// <summary>HP 是否读得到。</summary>
    public bool HasKnownHp;

    /// <summary>当前是否可被选中为目标。</summary>
    public bool IsTargetable;

    /// <summary>当前是否免疫伤害。</summary>
    public bool IsInvulnerable;

    /// <summary>距离玩家的距离（千分之一雅尔姆）；未知为 -1。</summary>
    public int DistanceMilliYalms;

    /// <summary>碰撞箱半径（千分之一雅尔姆）；未知为 -1。</summary>
    public int HitboxRadiusMilliYalms;

    /// <summary>
    /// 预计还能在场多久（毫秒）；未知为 <see cref="UnknownRemainingLifeMs"/>。
    ///
    /// <para>
    /// <b>这个字段存在的唯一理由是 DoT 的收益挂在它上面。</b>一条 DoT 说"45 秒"，但目标 3 秒后
    /// 就消失时，那 45 秒的跳数一条也跳不出来；没有这个事实，估值会把整条 DoT 按满跳计价，
    /// 于是搜索优先给一个马上要消失的目标铺 DoT —— 而读数上完全看不出这是错的
    /// （<c>PassiveValueOver</c> 只按 <c>ExpiresAtMs</c> 算跳数，它不知道目标会先走）。
    /// </para>
    /// <para>
    /// 未知用一个**显式的负哨兵**，不是"活到无穷"：把"不知道"当成"永久存活"是乐观默认值，
    /// 它会让"读不到寿命"与"确定能活很久"同价。判据见 <see cref="DotTicksWithin"/>。
    /// </para>
    /// <para>
    /// 哨兵是 -1 而不是 0，因为 0 是结构体的默认值：`PlannerState` 到处按值复制、还有大量
    /// 只填了 `Identity`/`IsTargetable` 的夹具，若把"0"读成"寿命零点"（也就是"马上就要消失"），
    /// 那些夹具会**全部**被判成"这条 DoT 一跳也跳不出来"，整条 DoT 线在默认状态上消失。
    /// 这个坑在 `BardExactValueTests` 上直接炸过（`life=0` ⇒ 分值差 −180），所以哨兵与本类型的
    /// 零值必须分开：零值表示"没人填过"，等于未知。
    /// </para>
    /// </summary>
    public int EstimatedRemainingLifeMs;

    /// <summary>寿命未知的哨兵值。见 <see cref="EstimatedRemainingLifeMs"/> 关于"为什么不是 0"的说明。</summary>
    public const int UnknownRemainingLifeMs = -1;

    /// <summary>这个敌人的状态/DoT 表；DoT 槽位的 <see cref="PlanStatusSlot.ExpiresAtMs"/> 就是快照到期。</summary>
    public PlanEnemyStatusTable Statuses;

    /// <summary>这个敌人读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实敌人。</summary>
    public readonly bool IsUsed => !Identity.IsNone;

    /// <summary>
    /// 此刻能否对它使用需要目标的动作（可选中 + 不免疫 + 读数**可靠**）。
    ///
    /// <para>
    /// "可靠"是 <see cref="PlanFactStamp.IsReliable"/>（<see cref="PlanFactConfidence.Measured"/> 或
    /// <see cref="PlanFactConfidence.Exact"/>），不是"已知"。估计值（<see cref="PlanFactConfidence.Estimated"/>）
    /// 是跨帧推断出来的，可以拿来排序候选，但**不能**进硬可行性判定：
    /// 拿一个估计出来的"它还活着"去证明"这一发打得到"，就是把猜测当成了证据。
    /// </para>
    /// </summary>
    public readonly bool IsActionable =>
        IsUsed && IsTargetable && !IsInvulnerable && Stamp.IsReliable;

    /// <summary>
    /// 现在给它铺一条 <paramref name="durationMs"/> 长的 DoT，**最多**能跳出几跳。
    ///
    /// <para>
    /// 上限取"这条 DoT 的时长"与"它还能在场多久"的较小者。寿命未知时按整条时长算——
    /// 不知道就不要据此缩短，那是把猜测当成不利证据；但**也不因此加长**。
    /// </para>
    /// <para>
    /// "未知"包含**非正值**：<see cref="UnknownRemainingLifeMs"/> 是显式哨兵，而 0 是结构体默认值
    /// （没人填过）。两者都表示"没有可信的寿命读数"。真正的"还有 0 毫秒"不会以这个字段到达这里——
    /// 那种目标已经不可选中，走的是 <see cref="IsActionable"/> 那条门。
    /// </para>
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
