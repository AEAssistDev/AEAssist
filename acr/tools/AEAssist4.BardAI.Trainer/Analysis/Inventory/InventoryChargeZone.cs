using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 充能类资源的**攒层区**：<c>cap × per</c>（充能上限 × 单层复唱），两个因子都取职业事实。
/// <para>
/// 攒层区回答「从哪一毫秒开始扣」：从零层攒到满层要 <c>cap × per</c> 毫秒，所以在窗头之前的这最后一段里，
/// 任何一次消费都补不回来；再往前充能本来就会溢出（池子上限挡着），照常打不亏。
/// </para>
/// <para>
/// 判「这一发扣住亏不亏」必须逐发看（见 <see cref="BankableWindowMsOf"/>）：窗间那一发可无损扣住的宽度是
/// <c>(cap − c) × per</c>，<c>c</c> 是那一发被消费时的层数。用一条 <c>cap × per</c> 的区间盖住整段窗间，
/// 会把「池子只剩一层时打掉的那一发」也算成省得下，系统性多报。
/// </para>
/// <para>
/// 单充能动作（侧风诱导箭、九天连箭）恒为 0，自动出局：复唱在消费那一刻才起算，扣住只是把下一次就绪整体后移，
/// 是**相位搬移**不是无损攒层。这一列单独记在 <see cref="GapRow.PhaseShiftable"/>，不需要给动作 id 打特例。
/// </para>
/// <para>
/// 刻意忽略「军神歌诗心推进复唱组」：真实的可无损扣住区间因此比这里算出来的短，读数偏长（保守），
/// <see cref="GapRow.BankableCharges"/> 那一列是**上界**，只用于给队列排序，不能当判决。
/// </para>
/// <para>
/// 为什么这里可以用复唱而账本不用：攒层区本来就只由复唱与上限决定，不需要知道窗间到底涨了几层；
/// 两者都不许拿它去改写账本那一列下界。非充能资源（诗心、尾声、两条 DoT）返回 null——给 0 会被读成「攒层区是零」。
/// </para>
/// </summary>
internal static class InventoryChargeZone
{
    /// <summary>
    /// 这一行的攒层区毫秒数（<c>cap × per</c>，即 <c>c = 0</c> 时的可无损扣住宽度）；
    /// 不是充能记账（<see cref="InventoryAccounting.Charges"/>）的资源返回 null。
    /// </summary>
    public static long? ZoneMsOf(InventoryResource resource, int cap)
    {
        if (resource.Accounting != InventoryAccounting.Charges || cap <= 0)
            return null;

        return cap * RecastMsOf(resource.Slot);
    }

    /// <summary>
    /// 一发消费**可无损扣住**的区间宽度：<c>(cap − c) × per</c>，<c>c ≥ cap</c> 时为 0。
    /// <paramref name="charges"/> 是那一发被消费那一刻的层数；宽度不足以到窗头就意味着扣住会让池子提前封顶、白丢一层。
    /// </summary>
    public static long BankableWindowMsOf(int cap, long charges, long recastMs) =>
        charges >= cap ? 0 : (cap - charges) * recastMs;

    /// <summary>
    /// 这一发窗间消费是否**可无损扣住**（逐发判据的唯一出处，三条跑道共用）：只回答「扣住会不会溢出」。
    /// <c>c = 0</c> 在实测里不会出现（打得出这一发就至少有一层），真读到 0 只说明采样侧退回了结算后读数，
    /// 那一发宁可不判，也不把 <c>(cap − 0) × per</c> 当成无损区。
    /// </summary>
    /// <param name="cap">池子上限（<c>chg</c> 的后半，或资源表的声明值）。</param>
    /// <param name="charges">那一发**打出前**池里的层数 <c>c</c>（日志取 <c>chgBefore</c>）。</param>
    /// <param name="distanceMs">那一发距窗头的毫秒数（窗头 − 施放时刻）。</param>
    /// <param name="recastMs">单层复唱（职业事实）。</param>
    public static bool IsBankable(int cap, long charges, long distanceMs, long recastMs) =>
        cap > 1 && charges > 0 && charges < cap
        && distanceMs <= BankableWindowMsOf(cap, charges, recastMs);

    /// <summary>
    /// 这一发窗间消费是否只能**相位搬移**：单充能动作（<c>cap ≤ 1</c>）落在最后一段复唱里。
    /// 它不进无损那一列——扣住不消费只是把下一次就绪整体后移（复唱在消费那一刻才起算）。
    /// </summary>
    /// <param name="cap">池子上限。</param>
    /// <param name="distanceMs">那一发距窗头的毫秒数。</param>
    /// <param name="recastMs">复唱（职业事实；单充能动作就是它自己的复唱）。</param>
    public static bool IsPhaseShiftable(int cap, long distanceMs, long recastMs) =>
        cap <= 1 && distanceMs <= recastMs;

    /// <summary>
    /// <see cref="GapRow.PhaseShiftNetPotencyAtStake"/> 的前提是否成立：位移不短于复唱。
    /// 只有把这一发搬到窗头会真的把下一次就绪推到战斗结束之后时，「扣住 = 窗内少打一发」才成立；位移短于复唱时
    /// 扣住只是把就绪整体后移几秒，不必然丢发。丢不丢发取决于还剩多久战斗，日志里没有这个量，那一列留空。
    /// </summary>
    public static bool PhaseShiftPremiseHolds(long displacementMs, long recastMs) =>
        displacementMs >= recastMs;

    /// <summary>该资源一发多少威力（职业事实的基础威力）；取不到返回 null。</summary>
    public static float? PotencyPerCastOf(InventorySlot slot) => ActionOf(slot).BasePotency;

    /// <summary>单层复唱毫秒数（职业事实，未计歌与急速）。</summary>
    public static long RecastMsOf(InventorySlot slot) =>
        (long)Math.Round(ActionOf(slot).RecastMs, MidpointRounding.AwayFromZero);

    // 槽位 → 动作：只映射表里真实存在的七行；加槽位时这里与 `InventorySlot` 一起补。
    private static BardActionDef ActionOf(InventorySlot slot) => slot switch
    {
        InventorySlot.HeartbreakShot => BardActions.Of(BardAction.HeartbreakShot),
        InventorySlot.EmpyrealArrow => BardActions.Of(BardAction.EmpyrealArrow),
        InventorySlot.Sidewinder => BardActions.Of(BardAction.Sidewinder),
        InventorySlot.PitchPerfect => BardActions.Of(BardAction.PitchPerfect),
        InventorySlot.Coda => BardActions.Of(BardAction.RadiantFinale),
        InventorySlot.CausticBite => BardActions.Of(BardAction.CausticBite),
        InventorySlot.Stormbite => BardActions.Of(BardAction.Stormbite),
        _ => throw new ArgumentOutOfRangeException(
            nameof(slot), slot, "Inventory slot has no catalog action; add it here with the slot."),
    };
}
