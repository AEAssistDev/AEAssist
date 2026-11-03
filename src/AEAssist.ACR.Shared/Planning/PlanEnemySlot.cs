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

    /// <summary>
    /// **以这个目标为 AoE 中心时，一发群体技能能覆盖到的敌对单位数**（含它自己；0 = 没算过）。
    ///
    /// <para>
    /// 用户的原话（2026-11-03）："这个位置关系，我觉得不能简单的记录坐标，这个没啥意义，
    /// 应该是根据 AoE 技能的目标选择逻辑，来确定当前选哪个目标，可以让 AoE 技能覆盖比较多的单位
    /// （贪心算法即可，不要求精准，高难环境几乎很少需要使用 AoE 技能的时候）。"
    /// </para>
    /// <para>
    /// 所以这里存的是**答案**而不是原料：不是 `PositionYalms` 那类坐标，而是
    /// "在这个目标身上放一发 AoE 会打到几个"。位置关系确实存在于观测层
    /// （`EntitySnapshot.PositionYalms` / `HitboxRadiusYalms`），但把它原样记进规划状态
    /// 有两个问题：一是每个目标若存原始坐标要多占 12 字节（3 个 float），8 个目标多占 96 字节；
    /// 二是**规划器还得自己再算一遍**"覆盖几个"，而那个算法（圆/扇形/直线的相交判定）
    /// 属于几何，不属于决策。
    /// </para>
    /// <para>
    /// 贪心就够：用户说"不要求精准"。真正的最优是"选哪个中心 + 用哪个形状"的联合选择，
    /// 那要枚举所有 (中心, 形状) 组合、每次过一遍实体表；这里只算"**以这个目标为中心**"
    /// 那一个维度，形状用诗人 AoE 的公共口径（见投影层的 `GreedyCoverage`）。
    /// </para>
    /// <para>
    /// **0 表示没算过**（投影层没填），与"算了但只覆盖到 0 个"不同——后者不会发生，
    /// 因为中心自己一定被覆盖。消费方看到 0 应退回"按单体处理"，而不是"这发打不到人"。
    /// </para>
    /// <para>
    /// 放在 <see cref="IsInvulnerable"/> 之后是刻意的：它落在结构体原有的填充里，
    /// 加它时实测 `PlanEnemySlot` 仍是 336 字节、`PlannerState` 仍是 7760 字节。
    /// （2026-11-04 之后两者分别是 272 / 6992——那是重排 <see cref="PlanStatusSlot"/> 字段顺序的收益，
    /// 与本字段无关；判据始终是 `PlannerStatePurityTests.StateStaysWithinByteBudget` 的实测读数。）
    /// </para>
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
