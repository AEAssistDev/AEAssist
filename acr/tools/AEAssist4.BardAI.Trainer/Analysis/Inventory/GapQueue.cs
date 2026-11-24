namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把窗口库存账翻译成缺口队列：一行 = <c>(集, 场景, 窗序号, 资源)</c>，排序后按可操作性排在最前。
/// <para>
/// 每行算 <see cref="GapRow.ChargeZoneMs"/>（= <c>cap × per</c>，<c>c = 0</c> 时的可无损扣住宽度）、
/// <see cref="GapRow.WindowLeadMs"/>（窗头距上一窗结束）、<see cref="GapRow.BankableCharges"/>（窗间消费里逐发判得出
/// 可无损扣住的次数，上限是缺口）、<see cref="GapRow.PhaseShiftable"/>（单充能动作里只能相位搬移的次数，上限也是缺口），
/// 再由这些判 <see cref="GapRow.Actionable"/>；威力折算只在能算的时候算。
/// </para>
/// <para>
/// 毛额与可兑现分开：<see cref="GapRow.GrossPotencyAtStake"/> 假设攒下的层都能在窗内花掉，只表示倍率差；
/// <see cref="GapRow.DeliverablePotencyAtStake"/> 再被这一窗实际腾得出的格数卡一次（<see cref="InventoryWindow.WeaveSlotsEstimate"/>
/// 扣掉窗内排班之外的 oGCD 占用，见 <see cref="InventoryWeaveOccupancy"/>）。队列按后者排序——格数不够时毛额会系统性多报。
/// </para>
/// <para>
/// 按发判而不按区判：多充能池的复唱计时器持续在跑、到 <c>cap</c> 封顶，所以可无损扣住当且仅当 <c>c &lt; cap</c> 且
/// <c>W − 该发时刻 ≤ (cap − c) × per</c>（<c>c</c> = 那一发被消费时的层数）；用一条固定长度的区间盖住整段窗间，
/// 会把「池子只剩一层时打掉的那一发」也算成省得下，系统性多报。
/// </para>
/// <para>
/// 单充能动作自动出局：侧风诱导箭 / 九天连箭就绪时必然 <c>c = cap = 1</c>，可无损宽度恒为 0，只进
/// <see cref="GapRow.PhaseShiftable"/>；这是公式的结构性结果，不需要给动作 id 打特例。
/// </para>
/// <para>
/// 相位搬移那一列恒为负（扣住 = 窗内少打一发 <c>−pot</c> 加搬进窗里多吃的倍率 <c>+pot × (f − 1)</c>，净额
/// <c>pot × (f − 2) &lt; 0</c>），所以不参与排序；它的前提（扣住真的会丢一发）在日志跑道的位移短于复唱时不成立，
/// 那一列写 unknown 并说明原因（见 <see cref="GapWhy.PhaseShiftUndecidable"/>）。
/// </para>
/// <para>
/// 它不改账本、不改策略、不碰 <c>ObjectiveValue</c> / <c>WeightedPotency</c> / <c>ActiveMs</c>，也不给「该改成什么」的结论。
/// </para>
/// </summary>
internal static class GapQueue
{
    /// <summary>尾声行的键：光明神的最终乐章按窗头尾声数加层，倍率折算要读它。</summary>
    public const string CodaKey = "radiant-finale-coda";

    /// <summary>
    /// 两列充能的读数（<see cref="ChargeNumbersOf"/> 的返回值）。<c>Bankable</c> / <c>PhaseShiftable</c> 按缺口截断
    /// （省下的层数超过缺的那几层没有意义，也是 <see cref="GapRow.Actionable"/> 的口径）；<c>*Raw</c> 是未截断的计数，
    /// 缺口满格时截断会把「窗间其实打掉了几发」整个吃掉，所以它随行展示。日志跑道缺口未知，直接搬
    /// <see cref="LogChargeTally"/> 的计数，两列相等、也不按缺口截。<c>HeldMin</c> / <c>HeldMax</c> 是那几次可无损扣住的
    /// 施放被消费**之前**层数 <c>c</c> 的区间：判据真实宽度是 <c>(cap − c) × per</c>，文案里要写得出 <c>c</c>。
    /// </summary>
    internal readonly record struct ChargeNumbers(
        long Bankable,
        long BankableRaw,
        long HeldMin,
        long HeldMax,
        long PhaseShiftable,
        long PhaseShiftRaw);

    // 行键 → 资源（要 `ConsumerGameIds` 与 `Slot`：缺口行本身只带读数，不带"谁在花它"）。
    private static readonly Dictionary<string, InventoryResource> ByKey = BuildByKey();

    /// <summary>一个集里的一场 → 队列行（未排序）。副本数 &gt; 1 时调用方只喂第一份账本，逐位相同由命令层报 <c>deterministic=</c>。</summary>
    public static List<GapRow> Build(string set, string probe, string scenario, WindowInventoryLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(scenario);

        List<GapRow> rows = [];
        if (!ledger.IsReadable)
            return rows;

        // 与 `WindowInventoryLedger.RowOf` 同一口径：首个窗的"上一窗结束"记作 0。
        var previousEndMs = 0L;
        for (var index = 0; index < ledger.WindowCount; index++)
        {
            var window = ledger.Windows[index];
            var windowLeadMs = window.StartMs - previousEndMs;
            var codaCount = CodaAtWindowHead(window);
            var multiplier = GapWindowMultiplier.Of(ledger.Casts, window, codaCount);

            foreach (var row in window.Rows)
            {
                rows.Add(RowOf(
                    set,
                    probe,
                    scenario,
                    window,
                    row,
                    ledger,
                    previousEndMs,
                    windowLeadMs,
                    multiplier));
            }

            previousEndMs = window.EndMs;
        }

        return rows;
    }

    /// <summary>
    /// 排序：<see cref="GapRow.DeliverablePotencyAtStake"/> 降序、null 最后，然后按资源、集、场景、窗序号——同一输入因此
    /// 逐位可复现。主键取可兑现不取毛额（毛额会把打不出去的行排到队头）；相位搬移那一列不参与排序，它恒为负。
    /// </summary>
    public static List<GapRow> Sort(IEnumerable<GapRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        List<GapRow> sorted = [.. rows];
        sorted.Sort(Compare);
        return sorted;
    }

    /// <summary>队列里可咎责的行数。</summary>
    public static int CountActionable(IEnumerable<GapRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var count = 0;
        foreach (var row in rows)
        {
            if (row.Actionable)
                count++;
        }

        return count;
    }

    /// <summary>
    /// 可兑现威力：`min(BankableCharges, max(0, SpareWeaveSlots)) × PotencyPerCast × (WindowMultiplier − 1)`。
    /// 等于 0 是真实读数（这一窗一格也腾不出来），不是「算不出」；格数是估计（见 <see cref="InventoryWeaveCapacity"/>），
    /// 只用来排序，不能当收益读。
    /// </summary>
    public static float? DeliverablePotencyAtStakeOf(
        long bankableCharges,
        int spareWeaveSlots,
        float potencyPerCast,
        float windowMultiplier)
    {
        if (bankableCharges <= 0)
            return null;

        var deliverableCharges = Math.Min(bankableCharges, Math.Max(0, spareWeaveSlots));
        return deliverableCharges * potencyPerCast * (windowMultiplier - 1f);
    }

    /// <summary>毛额合计（null 不参与；一行都算不出时返回 null）。</summary>
    public static float? SumGrossPotencyAtStake(IEnumerable<GapRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        float? total = null;
        foreach (var row in rows)
        {
            if (row.GrossPotencyAtStake is not { } value)
                continue;

            total = (total ?? 0f) + value;
        }

        return total;
    }

    /// <summary>可兑现合计（与 <see cref="SumGrossPotencyAtStake"/> 同样的 null 规则）。</summary>
    public static float? SumDeliverablePotencyAtStake(IEnumerable<GapRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        float? total = null;
        foreach (var row in rows)
        {
            if (row.DeliverablePotencyAtStake is not { } value)
                continue;

            total = (total ?? 0f) + value;
        }

        return total;
    }

    /// <summary>
    /// 相位搬移那一列的净额合计（与 <see cref="SumGrossPotencyAtStake"/> 同样的 null 规则）：恒为负，是「全扣住会少打多少」，
    /// 不是上行空间；日志跑道里前提不成立的行是 null，不参与合计（未知不按 0 算）。
    /// </summary>
    public static float? SumPhaseShiftNetPotencyAtStake(IEnumerable<GapRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        float? total = null;
        foreach (var row in rows)
        {
            if (row.PhaseShiftNetPotencyAtStake is not { } value)
                continue;

            total = (total ?? 0f) + value;
        }

        return total;
    }

    // 一行：账本读数原样搬过来，再补算出来的东西（攒层区、两列充能折算、威力折算）。
    private static GapRow RowOf(
        string set,
        string probe,
        string scenario,
        InventoryWindow window,
        InventoryResourceRow row,
        WindowInventoryLedger ledger,
        long previousEndMs,
        long windowLeadMs,
        float? multiplier)
    {
        var resource = ResourceOf(row.Key);
        var headroom = row.Headroom ?? 0;
        var chargeZoneMs = InventoryChargeZone.ZoneMsOf(resource, row.Cap);
        var recastMs = InventoryChargeZone.RecastMsOf(resource.Slot);

        // 两列充能都逐发判（判据见类型注释），截断后的两列进 `Actionable`，未截断的两列随行展示。
        // 日志跑道没有窗头快照、缺口列未知：直接搬探针带回来的 `LogChargeTally`，不按缺口截断——
        // 拿未知的缺口当 0 去截，正是「可判两发读成零发」的错。
        var logCharges = row.LogCharges;
        var charges = logCharges is { } tally
            ? new ChargeNumbers(
                tally.BankableOutside,
                tally.BankableOutside,
                0,
                0,
                tally.PhaseShiftOutside,
                tally.PhaseShiftOutside)
            : ChargeNumbersOf(ledger, resource, row.Cap, previousEndMs, window.StartMs, headroom);
        var bankableCharges = charges.Bankable;
        var phaseShiftable = charges.PhaseShiftable;

        // `PhaseShiftable` 单独一列、单独折算；`Actionable` 只看无损那一列。
        var attributable = row.Kind == InventoryRowKind.Headroom && !row.Inconsistent;
        // 日志的 partial 档不可咎责（缺口未知），但逐发那几列已经有读数：威力照算，算不了的列留空。
        var priceable = attributable || row.Kind == InventoryRowKind.Partial;
        var actionable = attributable && bankableCharges > 0;
        var potencyPerCast = priceable ? InventoryChargeZone.PotencyPerCastOf(resource.Slot) : null;
        // 这一窗的织入格估计，再扣掉窗内排班之外的 oGCD 实际占用；本行自己的窗内施放已含在占用里，
        // 别的资源抢走的格则是 `EstimateOf` 完全没扣的那一项。
        var weaveSlotsEstimate = window.WeaveSlotsEstimate;
        var ogcdUses = InventoryWeaveOccupancy.Of(
            ledger.Casts, window.StartMs, window.EndMs, resource.ConsumerGameIds);
        var spareWeaveSlots = Math.Max(0, weaveSlotsEstimate - ogcdUses.Unplanned);
        float? grossPotencyAtStake = null;
        float? deliverablePotencyAtStake = null;
        float? phaseShiftNetPotencyAtStake = null;
        string? phaseShiftPremise = null;
        if (potencyPerCast is { } potency && multiplier is { } factor)
        {
            // 毛额：倍率差（factor − 1）是「这一发落在窗里多赚多少」，假设攒下的层都能在窗内花掉；倍率取不到就整列 null。
            if (bankableCharges > 0)
                grossPotencyAtStake = bankableCharges * potency * (factor - 1f);

            // 可兑现：再把窗内实际腾得出的格数扣一次（见 `DeliverablePotencyAtStakeOf`）。
            deliverablePotencyAtStake = DeliverablePotencyAtStakeOf(
                bankableCharges, spareWeaveSlots, potency, factor);
            if (phaseShiftable > 0)
            {
                // 净额 = 窗内少打的那一发（−pot）+ 它搬进窗里多吃的倍率（+pot × (f − 1)）= pot × (f − 2)，恒为负
                // （单充能动作的可无损宽度恒为 0）；只有在倍率差抵得过那一发本身时才划算，即 f ≥ 2。
                // 但「扣住 = 少打一发」本身是个前提：位移短于复唱时（日志里侧风在窗头前 4019 ms、复唱 60 s 打的那一发），
                // 晚打几秒一发都不少，扣住只是把就绪整体后移——那时写 unknown 并写明前提不成立，不编收益。
                if (logCharges is { } premiseSource
                    && premiseSource.PhaseShiftMinDistanceMs is { } displacementMs
                    && !InventoryChargeZone.PhaseShiftPremiseHolds(displacementMs, recastMs))
                {
                    phaseShiftPremise = GapWhy.PhaseShiftUndecidable(displacementMs, recastMs);
                }
                else
                {
                    if (logCharges is not null)
                        phaseShiftPremise = GapWhy.PhaseShiftPremise;

                    phaseShiftNetPotencyAtStake = phaseShiftable * (potency * (factor - 1f) - potency);
                }
            }
        }

        return new GapRow(
            set,
            probe,
            scenario,
            row.Key,
            window.Index,
            window.StartMs,
            window.LengthMs,
            weaveSlotsEstimate,
            row.Arrived,
            row.Cap,
            row.Headroom,
            row.SpentOutside,
            row.UsedInside,
            ogcdUses.Other,
            spareWeaveSlots,
            GapWhy.KindLabelOf(row, bankableCharges, phaseShiftable),
            chargeZoneMs,
            windowLeadMs,
            bankableCharges,
            charges.BankableRaw,
            phaseShiftable,
            charges.PhaseShiftRaw,
            actionable,
            GapWhy.Of(
                row,
                bankableCharges,
                phaseShiftable,
                recastMs,
                charges.HeldMin,
                charges.HeldMax),
            potencyPerCast,
            potencyPerCast is null ? null : multiplier,
            grossPotencyAtStake,
            deliverablePotencyAtStake,
            phaseShiftNetPotencyAtStake,
            // 日志跑道的两列放在最后：其余跑道是 null，JSON 里直接省略（见 `GapRow`）。
            logCharges?.JudgeableOutside,
            phaseShiftPremise);
    }

    // 窗间（[上一窗结束, 窗头)）里这一资源的两笔充能折算。逐发取「不晚于该发时刻的最后一帧」的层数，与账本窗头同口径
    // （`WindowInventoryLedger.ReadingAt`）——那一帧记的是消费之前的值，所以读到的就是判据要的 `c`。
    private static ChargeNumbers ChargeNumbersOf(
        WindowInventoryLedger ledger,
        InventoryResource resource,
        int cap,
        long previousEndMs,
        long windowStartMs,
        long headroom)
    {
        // 非充能记账（诗心 / 尾声 / DoT）没有"攒层"这个概念，两列都是 0。
        if (resource.Accounting != InventoryAccounting.Charges || cap <= 0)
            return default;

        var recastMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        long bankable = 0;
        long phaseShiftable = 0;
        long heldMin = 0;
        long heldMax = 0;
        for (var index = 0; index < ledger.Casts.Count; index++)
        {
            var (atMs, gameId) = ledger.Casts[index];
            if (atMs < previousEndMs || atMs >= windowStartMs)
                continue;
            if (!resource.ConsumerGameIds.Contains(gameId))
                continue;

            // 读不出这一拍的层数就不给可咎责读数（不补 0 冒充"池子是空的"）。
            if (ledger.ReadingAt(resource.Slot, cap, atMs) is not { } charge)
                continue;

            var distanceMs = windowStartMs - atMs;

            // 单充能动作就绪时必然 c = cap：可无损宽度恒为 0，扣住只是相位搬移。多充能读到 c = 0 在结构上不可能
            // （打得出这一发就至少有一层，样本取的是消费之前）；真读到 0 只说明样本侧退回了结算后读数——那一发宁可不判。
            if (InventoryChargeZone.IsBankable(charge.Cap, charge.Value, distanceMs, recastMs))
            {
                if (bankable == 0)
                {
                    heldMin = charge.Value;
                    heldMax = charge.Value;
                }
                else
                {
                    heldMin = Math.Min(heldMin, charge.Value);
                    heldMax = Math.Max(heldMax, charge.Value);
                }

                bankable++;
                continue;
            }

            if (InventoryChargeZone.IsPhaseShiftable(charge.Cap, distanceMs, recastMs))
                phaseShiftable++;
        }

        return new ChargeNumbers(
            Math.Min(bankable, headroom),
            bankable,
            heldMin,
            heldMax,
            Math.Min(phaseShiftable, headroom),
            phaseShiftable);
    }

    // 窗头的尾声数（光明神的最终乐章按它加层）；没有这一行时按 0（= 状态按 1 层算，与世界侧同口径）。
    private static int CodaAtWindowHead(InventoryWindow window)
    {
        foreach (var row in window.Rows)
        {
            if (string.Equals(row.Key, CodaKey, StringComparison.Ordinal))
                return (int)Math.Clamp(row.Arrived, 0, int.MaxValue);
        }

        return 0;
    }

    private static InventoryResource ResourceOf(string key)
    {
        if (ByKey.TryGetValue(key, out var resource))
            return resource;

        throw new ArgumentOutOfRangeException(
            nameof(key), key, "Inventory row key is not in InventoryResourceTable; add it there first.");
    }

    private static Dictionary<string, InventoryResource> BuildByKey()
    {
        Dictionary<string, InventoryResource> map = new(InventoryResourceTable.All.Count, StringComparer.Ordinal);
        foreach (var resource in InventoryResourceTable.All)
            map[resource.Key] = resource;

        return map;
    }

    private static int Compare(GapRow left, GapRow right)
    {
        var order = CompareStake(left.DeliverablePotencyAtStake, right.DeliverablePotencyAtStake);
        if (order != 0)
            return order;

        // 相位搬移那一列不参与排序：它恒为负（扣住会少打一发），拿它做次键会把亏得最多的排到前面。
        order = string.CompareOrdinal(left.Resource, right.Resource);
        if (order != 0)
            return order;

        order = string.CompareOrdinal(left.Set, right.Set);
        if (order != 0)
            return order;

        order = string.CompareOrdinal(left.Scenario, right.Scenario);
        if (order != 0)
            return order;

        return left.WindowIndex.CompareTo(right.WindowIndex);
    }

    // 降序、null 最后：可算的威力越大越靠前，算不出的沉底（而不是被当成 0 混进前半段）。
    private static int CompareStake(float? left, float? right)
    {
        if (left is null)
            return right is null ? 0 : 1;
        if (right is null)
            return -1;

        return right.Value.CompareTo(left.Value);
    }
}
