namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个充能资源在日志里观测到的上限（`chg=x/y` 的后半），以及这一段里它被打出去几发。
///
/// <para>
/// <see cref="ObservedCaps"/> 有多个值就是数据问题：同一个动作的池上限在一份日志里不该变。
/// 这时 <see cref="Cap"/> 是 <c>null</c>——**不取最大值**，让上层把这一列当未知并从资源表取声明值。
/// </para>
/// </summary>
/// <param name="Key">资源键（与账本行同一个键）。</param>
/// <param name="ActionId">这个资源的消耗动作 id。</param>
/// <param name="ObservedCaps">日志里观测到的 `chg` 上限去重后的值（升序）。</param>
/// <param name="Casts">这一段里这个资源成功打出的发数。</param>
internal sealed record LogChargeCap(string Key, uint ActionId, IReadOnlyList<int> ObservedCaps, int Casts)
{
    /// <summary>日志里只观测到过一个上限。</summary>
    public bool IsConsistent => ObservedCaps.Count <= 1;

    /// <summary>可用的上限：只有一个观测值时就是它，否则 null（未知，不猜）。</summary>
    public int? Cap => ObservedCaps.Count == 1 ? ObservedCaps[0] : null;
}

/// <summary>
/// 从一份 `WORLD use` 日志推出来的库存账读数。
///
/// <para>
/// <see cref="Ledger"/> 的形状与 episode / replay 两条跑道完全一致（同一组 <see cref="InventoryWindow"/> /
/// <see cref="InventoryResourceRow"/> / <see cref="InventorySample"/>），所以 <see cref="GapQueue"/> 直接就能吃。
/// 但日志与那两条跑道有一处**本质差别**，读数里必须带着它：
/// </para>
/// <para>
/// <b>日志里没有窗头的库存快照</b>。`use` 行只在施放那一刻给出该动作自己的充能池读数，
/// 没有逐帧的 gauge / status 行；所以窗头到手量（以及由它算出的 headroom / capacityLowerBound /
/// increments）在日志上**观测不到**，数值列不参与判断。能精确算的是四列：窗内/窗外施放数，
/// 以及每一发被消费前的层数 <c>c</c>（`chgBefore`，与 episode/replay 两条跑道同侧同义）——
/// 后两列按发数出"这一段有几发可判、其中几发可无损攒"。有可判的施放时账本行标
/// <see cref="InventoryRowKind.Partial"/>（窗头仍未知，但不再把整行当不可判）；一发可判的都没有时
/// 才退回 <see cref="InventoryRowKind.Unobserved"/>。
/// <b>绝不拿 <c>chg + 1</c> 倒推 <c>c</c></b>：那是第二套算术，同帧两发时会算错。
/// </para>
/// </summary>
/// <param name="Log">解析结果（统计与分段）。</param>
/// <param name="SessionIndex">实际分析的是第几段（默认最后一段：最近一场）。</param>
/// <param name="Ledger">账本（窗口由 <see cref="WindowInventoryWindows.Derive"/> 推，与另两条跑道同一份算法）。</param>
/// <param name="ChargeCaps">每个充能资源在日志里观测到的上限与发数。</param>
/// <param name="ChargeReadings">能当 <c>c</c> 用的行数（`chgBefore` 有数值、且动作属于充能资源）。</param>
/// <param name="Warnings">数据问题（上限不一致、资源表与日志不一致等），按发现顺序。</param>
internal sealed record LogInventoryReading(
    WorldUseLogDocument Log,
    int SessionIndex,
    WindowInventoryLedger Ledger,
    IReadOnlyList<LogChargeCap> ChargeCaps,
    int ChargeReadings,
    IReadOnlyList<string> Warnings);

/// <summary>
/// `analyze inventory|gaps --from-log` 的探针：把 <see cref="WorldUseLog"/> 的解析结果转成账本。
///
/// <para>
/// <b>窗口不重算</b>：直接调 <see cref="WindowInventoryWindows.Derive"/>——真机日志、重放、episode
/// 三条跑道必须用同一份"团辅施放并集连通分量"的口径，各写一份就再也对不上账了。
/// </para>
/// <para>
/// <b>只取最后一段</b>：日志按小时追加，同一文件里可能叠着好几场战斗（每场的 <c>t</c> 都从头起算）。
/// 把几场混在一起会把不同场次同一毫秒的团辅并成一个窗。要看别的段时用 <c>session</c> 参数，
/// 但命令层没有开这个开关——日志的默认语义是"读最近一场"。
/// </para>
/// </summary>
internal static class LogInventoryProbe
{
    /// <summary>账本里的来源标签（命令层打印 `probe=` 用；与 episode/replay 并列）。</summary>
    public const string ProbeName = "log";

    // 日志里没有逐帧快照时，窗头那几列为什么是未知。写成一句常量，控制台与 JSON 用同一份文案。
    private const string ChargeNote =
        "log probe: a use log has no window-head gauge snapshot, so arrived/headroom/capacityLowerBound/"
        + "increments are unknown; spentOutside/usedInside are exact cast counts, and c per cast is read from "
        + "chgBefore when the line carries it";

    private const string OtherNote =
        "log probe: status/gauge lines are not parsed, so this resource has no reading in a log; only its "
        + "cast counts are known";

    // 三个充能槽位在 InventorySlot 里的下标；只给 `chgBefore` 的样本打位掩码用。
    private static readonly InventorySlot[] ChargeSlots =
        [InventorySlot.HeartbreakShot, InventorySlot.EmpyrealArrow, InventorySlot.Sidewinder];

    /// <summary>跑一份日志。默认分析最后一段（最近一场）。</summary>
    /// <param name="log">解析结果。</param>
    /// <param name="sessionIndex">段下标；null = 最后一段。</param>
    public static LogInventoryReading Run(WorldUseLogDocument log, int? sessionIndex = null)
    {
        ArgumentNullException.ThrowIfNull(log);

        var index = sessionIndex ?? log.SessionCount - 1;
        var (from, to) = log.SessionRange(index);
        var records = log.Records;

        List<(long AtMs, uint GameId)> casts = new(to - from);
        for (var position = from; position < to; position++)
        {
            var record = records[position];
            if (record.Ok)
                casts.Add((record.AtMs, record.ActionId));
        }

        List<string> warnings = [];
        List<LogChargeCap> caps = BuildChargeCaps(records, from, to, warnings);
        var (samples, chargeReadings) = BuildSamples(records, from, to);

        var spans = WindowInventoryWindows.Derive(casts);
        List<InventoryWindow> windows = new(spans.Count);
        for (var windowIndex = 0; windowIndex < spans.Count; windowIndex++)
        {
            var span = spans[windowIndex];
            var previousEndMs = windowIndex == 0 ? 0 : spans[windowIndex - 1].EndMs;
            List<InventoryResourceRow> rows = new(InventoryResourceTable.All.Count);
            for (var resourceIndex = 0; resourceIndex < InventoryResourceTable.All.Count; resourceIndex++)
            {
                var resource = InventoryResourceTable.All[resourceIndex];
                var cap = CapOf(resource, caps);
                var inconsistent = resource.Accounting == InventoryAccounting.Charges
                    && CapIsInconsistent(caps, resource);

                // 消耗区间与账本逐字同侧（`WindowInventoryLedger.CountCasts` 是唯一出处）：
                // 窗间 [上一窗结束, 窗开)、窗内 [窗开, 窗止)。这两列是日志能精确给的两列。
                var spentOutside = WindowInventoryLedger.CountCasts(
                    casts, resource.ConsumerGameIds, previousEndMs, span.StartMs);
                var usedInside = WindowInventoryLedger.CountCasts(
                    casts, resource.ConsumerGameIds, span.StartMs, span.EndMs);

                // 窗头快照缺失只让"缺口"那几列未知；窗间那几发只要带 chgBefore 就逐发可判。
                // 这两个数（可判几发、可攒几发）是日志能精确给的第三、第四列，不能因为 headroom 未知就一起置空。
                var logCharges = TallyOutside(
                    records, from, to, resource, cap, previousEndMs, span.StartMs);
                if (inconsistent)
                {
                    // 上限自相矛盾时判据用的 cap 不可信：可判的发数照给，但攒层 / 搬移两列不判，
                    // 档位也不升到 partial（宁可少报，不拿一个可能错的上限去说"这一发省得下"）。
                    logCharges = new LogChargeTally(logCharges.JudgeableOutside, 0, 0, null);
                }

                var judgeable = logCharges.JudgeableOutside > 0 && !inconsistent;

                rows.Add(new InventoryResourceRow(
                    resource.Key,
                    resource.Unit,
                    cap,
                    CarriedOver: 0,
                    Arrived: 0,
                    Headroom: null,
                    Increments: 0,
                    CapacityLowerBound: null,
                    spentOutside,
                    usedInside,
                    judgeable ? InventoryRowKind.Partial : InventoryRowKind.Unobserved,
                    inconsistent,
                    SampledAtMs: -1,
                    resource.Accounting == InventoryAccounting.Charges ? ChargeNote : OtherNote,
                    logCharges));
            }

            windows.Add(new InventoryWindow(windowIndex, span.StartMs, span.EndMs, rows));
        }

        var durationMs = to > from ? records[to - 1].AtMs : 0;
        var ledger = new WindowInventoryLedger(windows, casts, durationMs, IsReadable: to > from)
        {
            Samples = samples,
        };

        return new LogInventoryReading(log, index, ledger, caps, chargeReadings, warnings);
    }

    // 窗间那一段（[上一窗结束, 窗头)）的逐发充能账。判据不是这里写的：
    // `InventoryChargeZone.IsBankable` / `IsPhaseShiftable` 是三条跑道共用的唯一出处，
    // 这里只负责把日志的 `chgBefore` 当成 c、把窗头距离算出来喂进去。
    //
    // 与 `spentOutside` 分开统计：那个数含不可判的施放（日志能精确给"打了几发"），
    // 这两个数只回答"其中几发能判、几发可攒"，两者不能互相冒充。
    private static LogChargeTally TallyOutside(
        IReadOnlyList<WorldUseRecord> records,
        int from,
        int to,
        InventoryResource resource,
        int cap,
        long previousEndMs,
        long windowStartMs)
    {
        if (resource.Accounting != InventoryAccounting.Charges)
            return LogChargeTally.None;

        var recastMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        long judgeable = 0;
        long bankable = 0;
        long phaseShift = 0;
        long? minDistanceMs = null;

        for (var position = from; position < to; position++)
        {
            var record = records[position];
            if (!record.Ok || record.AtMs < previousEndMs || record.AtMs >= windowStartMs)
                continue;
            if (!resource.ConsumerGameIds.Contains(record.ActionId))
                continue;

            // 没有 c 的那一发不判：chg + 1 是另一套算术（同帧两发会错），不在这里补。
            if (record.ChargesBefore is not { } charges)
                continue;

            judgeable++;
            var distanceMs = windowStartMs - record.AtMs;
            if (InventoryChargeZone.IsBankable(cap, charges, distanceMs, recastMs))
            {
                bankable++;
                continue;
            }

            if (!InventoryChargeZone.IsPhaseShiftable(cap, distanceMs, recastMs))
                continue;

            phaseShift++;
            // 取最短位移：净额那一列的前提要求每一发都满足（见 `PhaseShiftPremiseHolds`）。
            minDistanceMs = minDistanceMs is { } current ? Math.Min(current, distanceMs) : distanceMs;
        }

        return new LogChargeTally(judgeable, bankable, phaseShift, minDistanceMs);
    }

    // 每个充能资源：这一段里它被打了几发、`chg` 的后半观测到过哪几个值。
    // 上限不一致是数据问题：报出来、把 cap 置 null，不静默取最大值。
    private static List<LogChargeCap> BuildChargeCaps(
        IReadOnlyList<WorldUseRecord> records,
        int from,
        int to,
        List<string> warnings)
    {
        List<LogChargeCap> caps = [];
        foreach (var resource in InventoryResourceTable.All)
        {
            if (resource.Accounting != InventoryAccounting.Charges)
                continue;

            SortedSet<int> observed = [];
            var castCount = 0;
            for (var position = from; position < to; position++)
            {
                var record = records[position];
                if (!record.Ok || !resource.ConsumerGameIds.Contains(record.ActionId))
                    continue;

                castCount++;
                if (record.Charges is { } charge)
                    observed.Add(charge.Max);
            }

            var values = observed.ToArray();
            caps.Add(new LogChargeCap(resource.Key, resource.ConsumerGameIds[0], values, castCount));

            if (values.Length > 1)
            {
                warnings.Add(
                    $"log: {resource.Key} reports more than one chg cap ({string.Join(", ", values)}); "
                    + $"the cap column is not a single fact, so the ledger uses the declared cap {resource.Cap} "
                    + "instead of picking one of the observed values");
            }
            else if (values.Length == 1 && values[0] != resource.Cap)
            {
                warnings.Add(
                    $"log: {resource.Key} reports chg cap {values[0]} but the resource table declares "
                    + $"{resource.Cap}; the ledger uses the log's {values[0]}");
            }
            else if (values.Length == 0)
            {
                warnings.Add(
                    $"log: {resource.Key} has no chg reading in this session; the ledger uses the declared cap "
                    + $"{resource.Cap}");
            }
        }

        return caps;
    }

    private static int CapOf(InventoryResource resource, IReadOnlyList<LogChargeCap> caps)
    {
        if (resource.Accounting != InventoryAccounting.Charges)
            return resource.Cap;

        foreach (var cap in caps)
        {
            if (string.Equals(cap.Key, resource.Key, StringComparison.Ordinal) && cap.Cap is { } value)
                return value;
        }

        return resource.Cap;
    }

    private static bool CapIsInconsistent(IReadOnlyList<LogChargeCap> caps, InventoryResource resource)
    {
        foreach (var cap in caps)
        {
            if (string.Equals(cap.Key, resource.Key, StringComparison.Ordinal))
                return !cap.IsConsistent;
        }

        return false;
    }

    // 逐发样本：每条 `chgBefore` 有数值的 ok 行，在它的时刻记下"该动作池在消费之前"的层数。
    // 同毫秒多发的合成一帧（位掩码取并集），否则 `ReadingAt` 只会看到同一毫秒里的最后一帧。
    //
    // 未知槽位里存的是上一次观测值，只为让结构体有位可放；**是否可读由 KnownMask 决定**，
    // `ReadingAt` 不会把没在这一拍观测到的槽位当成读数（这就是"缺失标未知、不回退 chg+1"的落点）。
    private static (List<InventorySample> Samples, int Readings) BuildSamples(
        IReadOnlyList<WorldUseRecord> records,
        int from,
        int to)
    {
        List<InventorySample> samples = [];
        int[] last = new int[7];
        var mask = 0;
        var atMs = long.MinValue;
        var readings = 0;

        for (var position = from; position < to; position++)
        {
            var record = records[position];
            if (!record.Ok || record.ChargesBefore is not { } before)
                continue;

            var slot = ChargeSlotOf(record.ActionId);
            if (slot is null)
                continue;

            readings++;
            if (atMs != record.AtMs)
            {
                if (mask != 0)
                    samples.Add(Sample(atMs, last, mask));
                atMs = record.AtMs;
                mask = 0;
            }

            last[(int)slot.Value] = before;
            mask |= 1 << (int)slot.Value;
        }

        if (mask != 0)
            samples.Add(Sample(atMs, last, mask));

        return (samples, readings);
    }

    private static InventorySample Sample(long atMs, int[] values, int mask) =>
        new(
            atMs,
            values[(int)InventorySlot.HeartbreakShot],
            values[(int)InventorySlot.EmpyrealArrow],
            values[(int)InventorySlot.Sidewinder],
            PitchPerfectStacks: 0,
            RepertoireCap: 0,
            CodaCount: 0,
            CausticRemainingMs: 0,
            StormRemainingMs: 0,
            KnownMask: (byte)mask);

    // 动作 id → 三个充能槽位之一；其余动作（团辅、GCD、DoT）不产生充能读数。
    private static InventorySlot? ChargeSlotOf(uint actionId)
    {
        foreach (var slot in ChargeSlots)
        {
            foreach (var resource in InventoryResourceTable.All)
            {
                if (resource.Slot != slot || !resource.ConsumerGameIds.Contains(actionId))
                    continue;

                return slot;
            }
        }

        return null;
    }
}
