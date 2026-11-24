using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// <see cref="GapRow.Why"/> 与队列口径 <see cref="GapRow.Kind"/> 的唯一出处：每个分支一句事实，
/// 不写"应该怎么做"。
///
/// <para>
/// 分支顺序就是可咎责性的判断顺序：先排除"这一行根本不适用"（非适用 / 诗心 / 余量类），
/// 再看账本本身是否自相一致（<c>arrived &gt; cap</c> 的行不可归因），最后才落在
/// `full` → `regen-capped` → `headroom` 三档上。`headroom` 里再按逐发判出来的两列分成三句：
/// 有无损省得下的（<see cref="GapRow.BankableCharges"/>）、只有相位搬移的
/// （<see cref="GapRow.PhaseShiftable"/>），以及两列都是 0 的。
/// </para>
/// <para>
/// <b>相位搬移与无损是两件事</b>：单充能动作扣住不消费只是把下一次就绪整体后移
/// （复唱在消费那一刻才起算），净收益是<b>负</b>的——窗内少打一发（<c>−pot</c>）加上那一发
/// 搬进窗里多吃的倍率（<c>+pot × (f − 1)</c>），合计 <c>pot × (f − 2)</c>，只有倍率差抵得过
/// 那一发本身（<c>f ≥ 2</c>）时才为正。所以它单独给一个口径 <see cref="PhaseShiftKind"/>，
/// 不进 <see cref="GapRow.Actionable"/>，也不参与排序。
/// </para>
/// </summary>
internal static class GapWhy
{
    /// <summary>窗头本来就满：没有缺口，谈不上咎责。</summary>
    public const string Full = "window head was already full, nothing was missing";

    /// <summary>窗间长得不够：这是产出约束，不是选择造成的。</summary>
    public const string RegenCapped = "the gap did not regrow enough to fill the window head";

    /// <summary>窗头有缺、账本也说长得够，但逐发折算下来省不出任何一层，也没有相位搬移。</summary>
    public const string NotBankable = "the head had room but no window-side cast could have been banked losslessly";

    /// <summary>诗心按发数清层，不可按充能归因。</summary>
    public const string ObservedOnly = "repertoire stacks are not attributable to a held charge";

    /// <summary>余量类（DoT / 尾声）：只报窗头余量，不参与缺口归因。</summary>
    public const string TimeUnbounded = "remainder row: only the window-head value is reported";

    /// <summary>上限为 0：这一行不适用。</summary>
    public const string NotApplicable = "the resource does not apply at this cap";

    /// <summary>窗头到手超过上限：账本自己就说不一致，不能拿去咎责。</summary>
    public const string Inconsistent = "arrived exceeds cap at the window head, so the row is not attributable";

    /// <summary>
    /// 日志跑道：这一行没有窗头读数（`use` 日志只有施放那一刻的池子，没有逐帧 gauge）。
    /// 它不是"窗头空着"——那是可咎责的判断——所以既不报缺口数额也不判咎责；
    /// 这一行能看的只有窗内/窗外施放数，以及逐发的 <c>c</c>（来自 <c>chgBefore</c>）。
    /// </summary>
    public const string Unobserved =
        "no window-head reading in this log: the head snapshot does not exist in a use log, so arrived/headroom "
        + "are unknown; only cast counts and the per-cast c from chgBefore are known";

    /// <summary>
    /// 队列口径的独立分档：<c>headroom</c> 上只有相位搬移、没有无损攒层的那一行。
    /// 它与账本的六档并列，但**只在队列里**出现（账本报告仍用 <see cref="InventoryKindLabel"/>）。
    /// </summary>
    public const string PhaseShiftKind = "phase-shift";

    /// <summary>
    /// 日志跑道：窗头快照仍然没有，但这一段里有带 <c>chgBefore</c> 的充能施放，逐发那几列可判。
    /// 它取代旧的"整行都不可判"：可判的列照算，只有真正缺读数的列（arrived / headroom）留空。
    /// 这一档仍然不可咎责——缺口多大无从谈起。
    /// </summary>
    public const string Partial =
        "this log carries chgBefore for some window-side casts, so those casts are judged one by one and the "
        + "per-cast columns are computed; the window-head snapshot still does not exist in a use log, so "
        + "arrived/headroom remain unknown";

    /// <summary>
    /// <see cref="GapRow.PhaseShiftNetPotencyAtStake"/> 的前提：<c>pot × (f − 1) − pot</c> 假设
    /// "扣住一发单充能动作 = 窗内真的少打一发"。位移不短于复唱时成立；更短时见
    /// <see cref="PhaseShiftUndecidable"/>。
    /// </summary>
    public const string PhaseShiftPremise =
        "phaseShiftNetPotencyAtStake assumes holding a single-charge cast loses exactly one cast: "
        + "pot x (f - 1) - pot, i.e. the displacement is at least one recast";

    /// <summary>
    /// 相位搬移净额的前提不成立（位移短于复唱）：扣住只把下一次就绪整体后移，丢不丢发取决于
    /// 战斗还剩多久；日志里没有这个量，所以这一列写 unknown，不编收益。
    ///
    /// <para>
    /// 真机日志里的反例：侧风诱导箭单充能、60 秒复唱，在窗头前 4019 ms 打出——晚 4 秒打不会丢发，
    /// 按旧式却算出 <c>400 × (1.219 − 2) ≈ −312</c>，把一轮纯赚读成了亏损。
    /// </para>
    /// </summary>
    public static string PhaseShiftUndecidable(long displacementMs, long recastMs) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "phase-shift net is unknown: that cast was {0} ms before the window head, shorter than the "
            + "{1} ms recast, so holding it only moves the next ready time later; whether a cast is actually "
            + "lost depends on how much fight remains, and a use log cannot tell",
            displacementMs,
            recastMs);

    /// <summary>
    /// 日志跑道"部分可判"那一句：先给可判与可攒的发数，再说窗头那几列为什么仍然未知；
    /// 相位搬移的前提不成立时把原因接在后面（与 <see cref="PhaseShiftPremise"/> 同一句文案）。
    /// </summary>
    private static string PartialRow(InventoryResourceRow row, long bankableCharges, long recastMs)
    {
        var judgeable = row.LogCharges?.JudgeableOutside ?? bankableCharges;
        var text = string.Format(
            CultureInfo.InvariantCulture,
            "{0} window-side cast(s) carry chgBefore and were judged one by one; {1} of them could have been "
            + "banked losslessly. The window-head snapshot does not exist in a use log, so arrived/headroom "
            + "remain unknown and the row is not attributable",
            judgeable,
            bankableCharges);
        if (row.LogCharges?.PhaseShiftMinDistanceMs is { } displacementMs
            && !InventoryChargeZone.PhaseShiftPremiseHolds(displacementMs, recastMs))
        {
            text += " " + PhaseShiftUndecidable(displacementMs, recastMs);
        }

        return text;
    }

    /// <summary>
    /// 可咎责那一支：把算式写出来——几次消费、它们被消费**之前**池里还剩几层 <c>c</c>、
    /// 以及由 <c>c</c> 决定的真实判据宽度 <c>(cap − c) × per</c>。
    ///
    /// <para>
    /// 宽度必须按 <c>(cap − c) × per</c> 写，不能写 <c>cap × per</c>：后者只是 <c>c = 0</c> 那一个
    /// 退化情形的宽度。拿它描述判据，`c = 1` 的行会被读成"最后 45 秒里的消费都算"，而真实边界
    /// 只有 30 秒——`reference#1` 窗 2 的三发里只有两发落在 30 秒内，文案却把 45 秒当成判据。
    /// </para>
    /// </summary>
    /// <param name="bankableCharges">判据成立、可无损扣住的消费次数（已按缺口截断）。</param>
    /// <param name="cap">该资源的层数上限。</param>
    /// <param name="recastMs">单层复唱（职业事实）。</param>
    /// <param name="heldMin">那几次施放被消费前的层数区间下界（= 最宽的宽度用它算）。</param>
    /// <param name="heldMax">同一区间的上界（= 最窄的宽度用它算）。</param>
    public static string Banked(long bankableCharges, int cap, long recastMs, long heldMin, long heldMax)
    {
        var widestMs = (cap - heldMin) * recastMs;
        var narrowestMs = (cap - heldMax) * recastMs;
        var zoneText = heldMin == heldMax
            ? Number(widestMs)
            : Number(narrowestMs) + ".." + Number(widestMs);
        var heldText = heldMin == heldMax
            ? Number(heldMin)
            : Number(heldMin) + ".." + Number(heldMax);

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} charge(s) were spent while the pool held c = {1} of {2}, i.e. inside the last {3} ms before "
            + "the window head, the width the criterion allows at that c: (cap {2} - c) x {4} ms "
            + "(at c = 0 it would be {5} ms, which is not what was tested)",
            bankableCharges,
            heldText,
            cap,
            zoneText,
            recastMs,
            cap * recastMs);
    }

    /// <summary>整数的固定格式（文案用；与文化无关）。</summary>
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 相位搬移那一支：说清它不是无损、而且净额是负的——复唱在消费那一刻才起算，扣住只把就绪时间后移。
    /// </summary>
    public static string PhaseShift(long phaseShiftable) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "{0} single-charge cast(s) in the recast before the window head could only be phase-shifted: "
            + "the recast clock starts on use, so holding shifts the next ready time later instead of banking a "
            + "charge. That is not lossless - holding one = one fewer cast (-pot) plus that cast's multiplier "
            + "inside the window (+pot x (f - 1)), net pot x (f - 2) < 0: a loss, not upside, and only worth it "
            + "when the multiplier difference outweighs the cast itself (f >= 2)",
            phaseShiftable);

    /// <summary>
    /// 队列口径的分档：账本档位原样，或在 <c>headroom</c> 上只有相位搬移时标成
    /// <see cref="PhaseShiftKind"/>。判据与 <see cref="Of"/> 的分支一一对应，两列不会互相打架。
    /// </summary>
    public static string KindLabelOf(InventoryResourceRow row, long bankableCharges, long phaseShiftable)
    {
        ArgumentNullException.ThrowIfNull(row);

        var label = InventoryKindLabel.Of(row.Kind);
        if (row.Kind == InventoryRowKind.Headroom && !row.Inconsistent && bankableCharges == 0 && phaseShiftable > 0)
            return PhaseShiftKind;

        return label;
    }

    /// <summary>
    /// 按账本的分档与逐发折算结果给出这一行的 <see cref="GapRow.Why"/>。
    /// </summary>
    /// <param name="row">账本行（只读）。</param>
    /// <param name="bankableCharges">窗间可无损扣住的消费次数（已按 <paramref name="row"/> 的上限截断）。</param>
    /// <param name="phaseShiftable">窗间只能相位搬移的消费次数（单充能动作，已按上限截断）。</param>
    /// <param name="recastMs">单层复唱（职业事实；非充能资源为 0，那几个分支不读它）。</param>
    /// <param name="heldMin">可无损那几次被消费前的层数下界（= 判据最宽的那一发）。</param>
    /// <param name="heldMax">同一区间的上界（= 判据最窄的那一发）。</param>
    public static string Of(
        InventoryResourceRow row,
        long bankableCharges,
        long phaseShiftable,
        long recastMs,
        long heldMin,
        long heldMax)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.Kind switch
        {
            InventoryRowKind.NotApplicable => NotApplicable,
            InventoryRowKind.ObservedOnly => ObservedOnly,
            InventoryRowKind.TimeUnbounded => TimeUnbounded,
            InventoryRowKind.Unobserved => Unobserved,
            // 日志跑道"部分可判"：窗头那几列仍然未知，逐发那几列已经有了；文案必须同时说这两件事，
            // 不能退回整行不可判那句。
            InventoryRowKind.Partial => PartialRow(row, bankableCharges, recastMs),
            _ when row.Inconsistent => Inconsistent,
            InventoryRowKind.Full => Full,
            InventoryRowKind.RegenCapped => RegenCapped,
            InventoryRowKind.Headroom when bankableCharges > 0 =>
                Banked(bankableCharges, row.Cap, recastMs, heldMin, heldMax),
            InventoryRowKind.Headroom when phaseShiftable > 0 => PhaseShift(phaseShiftable),
            _ => NotBankable,
        };
    }
}
