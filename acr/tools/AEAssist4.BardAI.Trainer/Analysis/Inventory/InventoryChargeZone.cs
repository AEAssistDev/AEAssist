using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 充能类资源的**攒层区**：<c>cap × per</c>（充能上限 × 单层复唱），两个因子都取职业事实。
///
/// <para>
/// <b>攒层区回答"从哪一毫秒开始扣"</b>：从零层攒到满层要 <c>cap × per</c> 毫秒，所以在窗头 <c>W</c>
/// 之前的这最后一段里，任何一次消费都补不回来；再往前，充能本来就会溢出（池子上限挡着），照常打不亏。
/// 那个长度只在"消费时池子是空的"（<c>c = 0</c>）时才是可无损扣住的宽度。
/// </para>
/// <para>
/// <b>但判"这一发扣住亏不亏"必须逐发看</b>，见 <see cref="BankableWindowMsOf"/>：多充能池的复唱计时器
/// 持续在跑、到 <c>cap</c> 封顶，所以窗间那一发消费可无损扣住的区间宽度是
/// <c>(cap − c) × per</c>——<c>c</c> 是那一发被消费时的层数。<c>c = 0</c> 时才是 <c>cap × per</c>，
/// <c>c = 1</c> 时只剩 <c>(cap − 1) × per</c>，<c>c = cap</c> 时恒为 0。用一条 <c>cap × per</c> 的区间
/// 盖住整段窗间，会把"池子只剩一层时打掉的那一发"也算成省得下，系统性多报。
/// </para>
/// <para>
/// <b>单充能动作（侧风诱导箭、九天连箭）恒为 0，自动出局</b>：它们就绪时必然 <c>c = cap = 1</c>，
/// 宽度 0。扣住不消费不会让复唱继续转——复唱是在消费那一刻才起算的，所以扣住只是把下一次就绪时间
/// 整体后移，是**相位搬移**，不是无损攒层；净收益取决于剩余战斗长度（可能白丢一发）。
/// 这一列单独记在 <see cref="GapRow.PhaseShiftable"/>，不与无损混在一起，也不需要给动作 id 打特例。
/// </para>
/// <para>
/// <b>刻意忽略"军神歌诗心推进复唱组"</b>（<c>BardGaugeModel.GrantRepertoire</c> 对复唱组做的
/// 提前量）：诗心会把碎心箭的实际复唱压短，真实的可无损扣住区间因此**比这里算出来的短**。
/// 用较长的区间意味着读数偏长（保守），且把真实更短区间里本来补得回来的消费也算进
/// <see cref="GapRow.BankableCharges"/>——那一列因此是**上界**：宁可多报、不漏报，
/// 只用于给队列排序，不能当判决。
/// </para>
/// <para>
/// <b>为什么这里可以用复唱而账本不用</b>：账本拒绝用 <c>per</c> 去补"窗间长出来多少"（那条路会把
/// 真实读数算错，见 <see cref="InventoryResource"/> 的注释）；攒层区问的是另一件事——
/// "多长时间内消费掉的一层补不回来"，它本来就只由复唱与上限决定，不需要知道窗间到底涨了几层。
/// 两者的共同点是：都不许拿它去改写账本那一列下界。
/// </para>
/// <para>
/// <b>非充能资源返回 null</b>：诗心（按发数清层）、尾声与两条 DoT（余量类）没有"攒层区"这个概念，
/// 给 0 会被读成"攒层区是零"，返回 null 才是"这一类不按充能计时"。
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
    ///
    /// <para>
    /// <paramref name="charges"/> 是那一发被消费那一刻的层数（由账本的逐帧采样给出）。
    /// 宽度 0 就是"扣住只把下一次就绪整体后移"（单充能动作恒在此列），
    /// 宽度不足到窗头的距离就意味着扣住会让池子提前封顶、白丢一层：那一发不算省得下。
    /// </para>
    /// </summary>
    public static long BankableWindowMsOf(int cap, long charges, long recastMs) =>
        charges >= cap ? 0 : (cap - charges) * recastMs;

    /// <summary>
    /// 这一发窗间消费是否**可无损扣住**（逐发判据的唯一出处，三条跑道共用）。
    ///
    /// <para>
    /// 它只回答"这一发扣住会不会溢出"：<c>c &lt; cap</c> 且到窗头的距离不超过
    /// <c>(cap − c) × per</c>。<c>c = 0</c> 在实测里不会出现（打得出这一发就至少有一层），
    /// 真读到 0 只说明采样侧退回了结算后读数——那一发宁可不判，也不把 <c>(cap − 0) × per</c>
    /// 当成无损区（多充能动作的形状见 <see cref="BankableWindowMsOf"/> 的说明）。
    /// </para>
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
    ///
    /// <para>
    /// 那一列的算式 <c>pot × (f − 1) − pot</c> 假设"扣住 = 窗内少打一发"。只有把这一发搬到窗头
    /// 会真的把下一次就绪推到战斗结束之后时，这个假设才成立；位移短于复唱时，扣住只是把就绪时间
    /// 整体后移几秒，**不必然丢发**（真机日志里侧风诱导箭 60 s 复唱、窗头前 4019 ms 打出，
    /// 晚 4 秒打一发都不少）。丢不丢发取决于还剩多久战斗，日志里没有这个量，所以那一列留空。
    /// </para>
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
