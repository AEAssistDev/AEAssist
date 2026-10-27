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
}
