using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze gaps`：机制缺口队列（研究工具，不进生产策略、不改任何判据、不新增策略分支）。
///
/// <para>
/// 它是窗口库存账（<see cref="InventoryCommand"/>）的下一步：账本只回答"窗头差几层、窗间长出来多少"，
/// 而这个命令回答<b>"这段缺口里有多少是选择造成的、值多少威力"</b>——用充能区间算术把窗间消费
/// 折成"本来省得下的层数"（<see cref="GapRow.BankableCharges"/>），再按威力折算排出一张队列。
/// </para>
/// <para>
/// <b>按发判，不按区判</b>：多充能池的复唱计时器持续在跑、到 <c>cap</c> 封顶，所以窗间那一发消费
/// 可无损扣住的区间宽度是 <c>(cap − c) × per</c>（<c>c</c> = 那一发被消费时的层数），
/// 而不是固定的 <c>cap × per</c>。<c>c = cap</c> 时宽度为 0——单充能动作就绪即 <c>c = cap</c>，
/// 因此天然出局，不需要给动作 id 打特例。这一列是
/// <see cref="GapRow.BankableCharges"/>（可咎责只用它）。
/// </para>
/// <para>
/// <b>相位搬移是另一列 &gt; 0 时是亏的</b>：单充能动作扣住不消费只是把下一次就绪整体后移
/// （复唱在消费那一刻才起算），净额 = 窗内少打一发（<c>−pot</c>）+ 那一发搬进窗里多吃的倍率
/// （<c>+pot × (f − 1)</c>）= <c>pot × (f − 2) &lt; 0</c>。它记在
/// <see cref="GapRow.PhaseShiftable"/>，净额在 <see cref="GapRow.PhaseShiftNetPotencyAtStake"/>
/// （恒为负：<b>扣住会少打一发，只有倍率差抵得过那一发本身时才划算</b>），
/// 不进可咎责、也<b>不参与排序</b>——拿它当次键会把亏得最多的行排到队头。
/// </para>
/// <para>
/// <b>两把尺子照旧不可比</b>：<c>selection</c> 走 episode 探针，其余集名走 fflogs replay 探针，
/// 每行都带 <c>probe=</c> 与 <c>set=</c>；窗口起点与施放时刻来源不同，读数不能并排当同一件事。
/// </para>
/// <para>
/// <b>毛额与可兑现是两列</b>：<see cref="GapRow.GrossPotencyAtStake"/> 假设攒下的层都能在窗内花掉，
/// 只表示倍率差；<see cref="GapRow.DeliverablePotencyAtStake"/> 再被这一窗实际腾得出的格数卡一次
/// （<c>min(bankableCharges, spareWeaveSlots)</c>，其中 spare 已扣掉窗内排班之外的 oGCD 占用）。
/// <b>队列按后者排序</b>——格数不够时毛额会把打不出去的行排到队头。
/// </para>
/// <para>
/// 用法：<c>analyze gaps --allow-research [--sets=selection|reference,...] [--copies=N]
/// [--step-ms=N] [--out=path]</c>。退出码：参数错 / 数据缺失 / 读不出来 → 2；跑通 → 0。
/// </para>
/// </summary>
internal static class GapsCommand
{
    private const string DefaultReportPath = "artifacts/reports/inventory/gaps-report.json";
    private const int DefaultCopies = 20;
    private const int DefaultStepMs = 100;

    // 控制台只打队首：参考集 20 副本会出几百行，全打出来没人读；JSON 里是完整的。
    private const int DefaultConsoleRows = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "analyze"，args[1] = "gaps"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        List<string> sets = [InventorySetRunner.SelectionSetName];
        var copies = DefaultCopies;
        var stepMs = DefaultStepMs;
        string? outputPath = null;
        string? fromLogPath = null;
        var allowResearch = false;

        try
        {
            for (var index = 2; index < args.Length; index++)
            {
                var arg = args[index];
                if (arg == "--allow-research")
                {
                    allowResearch = true;
                    continue;
                }

                if (TryTakeValue(args, ref index, "--sets", out var setsValue))
                {
                    sets = SplitList(setsValue);
                    continue;
                }

                if (TryTakeValue(args, ref index, "--copies", out var copiesValue))
                {
                    copies = ParsePositiveInt(copiesValue, "--copies");
                    continue;
                }

                if (TryTakeValue(args, ref index, "--step-ms", out var stepValue))
                {
                    stepMs = ParsePositiveInt(stepValue, "--step-ms");
                    continue;
                }

                if (TryTakeValue(args, ref index, "--out", out var outValue))
                {
                    outputPath = outValue;
                    continue;
                }

                // 日志模式：只读这一份产物，不跑场景（下面的 Configure/Load 都不会被执行到）。
                if (TryTakeValue(args, ref index, InventoryLogCommand.OptionName, out var fromLogValue))
                {
                    fromLogPath = fromLogValue;
                    continue;
                }

                throw new ArgumentException($"Unknown argument '{arg}'.");
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!allowResearch)
        {
            Console.Error.WriteLine(
                "analyze gaps replays whole fights to turn every burst-window gap into a ranked queue; "
                + "it is research-only; pass --allow-research.");
            return 2;
        }

        if (fromLogPath is not null)
            return InventoryLogCommand.RunGaps(fromLogPath, outputPath);

        try
        {
            TrainingWorld.Configure(allowResearch);
            FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        List<InventorySetGroup> groups;
        try
        {
            groups = InventorySetRunner.Load(sets, copies, stepMs);
        }
        catch (Exception exception) when (exception is
            ArgumentException or InvalidDataException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (groups.Count == 0)
        {
            Console.Error.WriteLine("no replica could be replayed for the requested sets.");
            return 2;
        }

        List<GapRow> rows = [];
        List<GapGroupCount> counts = new(groups.Count);
        foreach (var group in groups)
        {
            // 副本之间必须逐位相同：不同就用第一份并在头里报 deterministic=False（不平均、不合并）。
            List<GapRow> first = GapQueue.Build(group.Set, group.Probe, group.Scenario, group.Ledgers[0]);
            var deterministic = true;
            for (var index = 1; index < group.Ledgers.Count; index++)
            {
                if (first.SequenceEqual(GapQueue.Build(
                        group.Set, group.Probe, group.Scenario, group.Ledgers[index])))
                {
                    continue;
                }

                deterministic = false;
                break;
            }

            counts.Add(new GapGroupCount(
                group.Set,
                group.Probe,
                group.Scenario,
                group.Ledgers.Count,
                deterministic,
                group.Ledgers[0].WindowCount,
                first.Count,
                GapQueue.CountActionable(first)));
            rows.AddRange(first);
        }

        var queue = GapQueue.Sort(rows);
        var actionable = GapQueue.CountActionable(queue);
        var gross = GapQueue.SumGrossPotencyAtStake(queue);
        var deliverable = GapQueue.SumDeliverablePotencyAtStake(queue);
        var phaseShiftNet = GapQueue.SumPhaseShiftNetPotencyAtStake(queue);

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"gaps sets={string.Join(',', sets)} copies={copies} stepMs={stepMs} research-only"));
        Console.WriteLine(
            "note bankableCharges is judged per cast, not per zone: a window-side cast can be held losslessly "
            + "only when the charge count c at that cast is below the cap and the time to the window head fits "
            + "in (cap - c) x recast. c = 0 therefore has the widest window (cap x recast), c = 1 has "
            + "(cap - 1) x recast and c = cap has none. A charge cast always consumes a charge, so in measured "
            + "data c is 1..cap: c = 0 never occurs, and the widest window actually tested is (cap - 1) x recast "
            + "(the why= line states the c and the width it implies). Single-charge actions are always at "
            + "c = cap on use, so their bankable count is 0 by construction. The song that advances the "
            + "heartbreak recast group is ignored, so the real window is shorter and this column is an upper "
            + "bound. actionable = kind==headroom && !inconsistent && bankableCharges > 0. bankableRaw is the "
            + "same count before it is truncated to headroom.");
        Console.WriteLine(
            "note phaseShiftable is the other column: single-charge window-side casts inside the last recast "
            + "before the window head. Holding those only moves the next ready time later (the recast clock "
            + "starts on use), so it is not lossless and it never enters actionable. "
            + "phaseShiftNetPotencyAtStake is their NET: one fewer cast inside the window (-pot) plus that "
            + "cast's multiplier (+pot x (f - 1)), i.e. pot x (f - 2), which is negative - holding loses a "
            + "cast and only pays off when the multiplier difference outweighs it (f >= 2). It does not "
            + "participate in the sort.");
        Console.WriteLine(
            "note the queue states facts and arithmetic only: it does not say which row should change. "
            + "grossPotencyAtStake assumes every banked charge is spent inside the window and states only the "
            + "multiplier difference. deliverablePotencyAtStake is what the window can actually fit: "
            + "min(bankableCharges, spareWeaveSlots). spareWeaveSlots = max(0, weaveSlotsEstimate - unplanned "
            + "ogcd casts inside the window), where weaveSlotsEstimate = floor(lengthMs / gcdSlotMs) * "
            + "maxOgcdsPerGcdSlot minus the burst-head oGCDs the schedule places inside the window. That estimate "
            + "is NEITHER a strict upper nor a strict lower bound: floor drops the incomplete tail slot (too "
            + "small), the real GCD grid is anchored at the burst anchor rather than the window head (too large), "
            + "and other oGCDs inside the window were not deducted (too large). otherOgcdUsesInside deducts the "
            + "last one per row; it counts every non-scheduled oGCD cast (from the world action table's kind, not "
            + "an id list) except this row's own consumers. The queue is sorted by the deliverable column. Both "
            + "columns are null when the multiplier could not be read (never guessed).");

        foreach (var count in counts)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"group set={count.Set} probe={count.Probe} scenario={count.Scenario} "
                + $"replicas={count.Replicas} deterministic={count.Deterministic} "
                + $"windows={count.Windows} rows={count.Rows} actionable={count.Actionable}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"queue rows={queue.Count} actionable={actionable} "
            + $"grossPotencyAtStake={FormatPotency(gross)} "
            + $"deliverablePotencyAtStake={FormatPotency(deliverable)} "
            + $"phaseShiftNetPotencyAtStake={FormatPotency(phaseShiftNet)} "
            + $"rowsWithGross={CountWithGross(queue)} "
            + $"rowsWhereDeliverableDiffers={CountWhereDeliverableDiffers(queue)} "
            + $"rowsWithPhaseShift={CountWithPhaseShift(queue)}"));
        PrintResourceBreakdown(queue);
        PrintSpareDistribution(queue);

        var shown = Math.Min(queue.Count, DefaultConsoleRows);
        var orderNote =
            "deliverablePotencyAtStake desc, null last; ties by resource, set, scenario, window "
            + "(gross is shown but not sorted on; the phase-shift net column is negative and does not participate)";
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"queue top {shown} of {queue.Count} ({orderNote}):"));
        for (var index = 0; index < shown; index++)
            PrintRow(index + 1, queue[index]);

        var report = new GapReport(copies, stepMs, queue);
        var resolvedPath = RepositoryPath.Resolve(outputPath, DefaultReportPath);
        var directory = Path.GetDirectoryName(resolvedPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(resolvedPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"out={RepositoryPath.Display(resolvedPath)}");
        return 0;
    }

    // 按资源汇总：队列里哪几类资源在撑行数、有多少行真的可咎责、三列各值多少威力（毛额 / 可兑现 / 相位净额）。
    internal static void PrintResourceBreakdown(IReadOnlyList<GapRow> rows)
    {
        SortedDictionary<string, (int Rows, int Actionable, float Gross, float Deliverable, float PhaseShiftNet)>
            byResource = new(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            byResource.TryGetValue(row.Resource, out var bucket);
            byResource[row.Resource] = (
                bucket.Rows + 1,
                bucket.Actionable + (row.Actionable ? 1 : 0),
                bucket.Gross + (row.GrossPotencyAtStake ?? 0f),
                bucket.Deliverable + (row.DeliverablePotencyAtStake ?? 0f),
                bucket.PhaseShiftNet + (row.PhaseShiftNetPotencyAtStake ?? 0f));
        }

        foreach (var pair in byResource)
        {
            var gross = pair.Value.Gross.ToString("0.###", CultureInfo.InvariantCulture);
            var deliverable = pair.Value.Deliverable.ToString("0.###", CultureInfo.InvariantCulture);
            var phaseShiftPotency = pair.Value.PhaseShiftNet.ToString("0.###", CultureInfo.InvariantCulture);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  resource {pair.Key,-20} rows={pair.Value.Rows,4} actionable={pair.Value.Actionable,4} "
                + $"grossPotencyAtStake={gross} deliverablePotencyAtStake={deliverable} "
                + $"phaseShiftNetPotencyAtStake={phaseShiftPotency}"));
        }
    }

    private static int CountWithGross(IReadOnlyList<GapRow> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (row.GrossPotencyAtStake is not null)
                count++;
        }

        return count;
    }

    // 可兑现与毛额不同的行数：格数没卡住时两列逐位相同，这个数就是"容量真的在说话"的规模。
    private static int CountWhereDeliverableDiffers(IReadOnlyList<GapRow> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (row.GrossPotencyAtStake is { } gross && row.DeliverablePotencyAtStake is { } deliverable
                && gross != deliverable)
            {
                count++;
            }
        }

        return count;
    }

    // 每窗的余格：占用是按窗数的（排班之外的 oGCD 施放总数），同一窗里各行的 SpareWeaveSlots 相同。
    // 报最小/中位/最大，是为了让"容量到底卡不卡"能一眼看出来，而不是只留在 JSON 里。
    internal static void PrintSpareDistribution(IReadOnlyList<GapRow> rows)
    {
        HashSet<(string Set, string Scenario, int Window)> seen = [];
        List<int> spares = [];
        foreach (var row in rows)
        {
            if (!seen.Add((row.Set, row.Scenario, row.WindowIndex)))
                continue;

            spares.Add(row.SpareWeaveSlots);
        }

        if (spares.Count == 0)
            return;

        spares.Sort();
        var median = spares.Count % 2 == 1
            ? spares[spares.Count / 2]
            : (spares[(spares.Count / 2) - 1] + spares[spares.Count / 2]) / 2d;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"spareWeaveSlots windows={spares.Count} min={spares[0]} median={median:0.###} max={spares[^1]}"));
    }

    private static int CountWithPhaseShift(IReadOnlyList<GapRow> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (row.PhaseShiftNetPotencyAtStake is not null)
                count++;
        }

        return count;
    }

    private static void PrintRow(int rank, GapRow row)
    {
        PrintRow(rank, row, fromLog: false, chargeUnknown: false);
    }

    /// <summary>
    /// 一行队列读数。<paramref name="fromLog"/> 时 <c>arrived</c> / <c>headroom</c> 打 <c>unknown</c>
    /// （日志没有窗头快照，0 会被读成"窗头空着"）；<paramref name="chargeUnknown"/> 或这一行没有可判的发
    /// 时两列充能打 <c>unknown</c>（日志里没有 <c>chgBefore</c>，0 会被读成"测过，省不下一层"）。
    /// </summary>
    internal static void PrintRow(int rank, GapRow row, bool fromLog, bool chargeUnknown)
    {
        var arrived = fromLog ? "unknown" : row.Arrived.ToString(CultureInfo.InvariantCulture);
        var headroom = fromLog ? "unknown" : FormatNullable(row.Headroom);
        // 整份日志没有 chgBefore 是全局事实，但"这一行可判几发"逐行不同：一行一发都判不了时，
        // 两列充能同样打 unknown——那里的 0 是"没判过"，不是"判过、省不下一层"。
        var rowChargesUnknown = chargeUnknown || (fromLog && row.JudgeableOutside is not > 0);
        var bankable = rowChargesUnknown ? "unknown" : row.BankableCharges.ToString(CultureInfo.InvariantCulture);
        var bankableRaw = rowChargesUnknown ? "unknown" : row.BankableRaw.ToString(CultureInfo.InvariantCulture);
        var phaseShiftable = rowChargesUnknown ? "unknown" : row.PhaseShiftable.ToString(CultureInfo.InvariantCulture);
        var phaseShiftRaw = rowChargesUnknown ? "unknown" : row.PhaseShiftRaw.ToString(CultureInfo.InvariantCulture);
        // 只有日志跑道有这一列；其余跑道不打印，既有输出因此逐字节不变。
        var judgeableOutside = fromLog
            ? $" judgeableOutside={FormatNullable(row.JudgeableOutside)}"
            : string.Empty;
        var premise = row.PhaseShiftPremise is { } text
            ? $" phaseShiftPremise={text}"
            : string.Empty;

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  #{rank,3} {row.Resource,-20} set={row.Set} scenario={row.Scenario} window={row.WindowIndex} "
            + $"startMs={row.WindowStartMs} lengthMs={row.WindowLengthMs} "
            + $"weaveSlotsEstimate={row.WeaveSlotsEstimate} "
            + $"arrived={arrived} cap={row.Cap} headroom={headroom} "
            + $"spentOutside={row.SpentOutside}{judgeableOutside} usedInside={row.UsedInside} "
            + $"otherOgcdUsesInside={row.OtherOgcdUsesInside} spareWeaveSlots={row.SpareWeaveSlots} kind={row.Kind} "
            + $"chargeZoneMs={FormatNullable(row.ChargeZoneMs)} windowLeadMs={row.WindowLeadMs} "
            + $"bankable={bankable} bankableRaw={bankableRaw} "
            + $"phaseShiftable={phaseShiftable} phaseShiftRaw={phaseShiftRaw} actionable={row.Actionable} "
            + $"grossPotencyAtStake={FormatPotency(row.GrossPotencyAtStake)} "
            + $"deliverablePotencyAtStake={FormatPotency(row.DeliverablePotencyAtStake)} "
            + $"phaseShiftNetPotencyAtStake={FormatPotency(row.PhaseShiftNetPotencyAtStake)}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"        why={row.Why} potencyPerCast={FormatPotency(row.PotencyPerCast)} "
            + $"windowMultiplier={FormatMultiplier(row.WindowMultiplier)}{premise}"));
    }

    /// <summary>
    /// 日志模式的队列打印：口径说明只留"逐发判"这一条（其余几条讲的是窗头缺口与格数，
    /// 而日志里这两列本来就是未知）。
    /// </summary>
    internal static void PrintLogQueue(InventoryLogReport inventory, IReadOnlyList<GapRow> queue)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(queue);

        var chargeUnknown = inventory.ChargeReadings == 0;
        Console.WriteLine(chargeUnknown
            ? "note bankableCharges is judged per cast from chgBefore (the charge count at that cast, c). This log "
              + "carries no chgBefore, so c is unknown and both charge columns print unknown: 0 there would mean "
              + "'measured, nothing could be banked', which is a different claim, and chg + 1 is never used as a "
              + "fallback (it is a different arithmetic and it is wrong when two casts land on the same frame). "
              + "judgeableOutside=0 on every row says the same thing: this log has nothing to judge per cast."
            : "note bankableCharges is judged per cast from chgBefore (the charge count at that cast, c): a "
              + "window-side cast can be held losslessly only when c < cap and the time to the window head fits "
              + "in (cap - c) x recast. Lines without chgBefore are skipped, not filled in with chg + 1. Rows "
              + "carrying at least one chgBefore print kind=partial with judgeableOutside=N (those per-cast "
              + "columns are exact); arrived/headroom still print unknown because a use log has no window-head "
              + "snapshot.");

        var actionable = GapQueue.CountActionable(queue);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"queue rows={queue.Count} actionable={actionable} "
            + $"grossPotencyAtStake={FormatPotency(GapQueue.SumGrossPotencyAtStake(queue))} "
            + $"deliverablePotencyAtStake={FormatPotency(GapQueue.SumDeliverablePotencyAtStake(queue))} "
            + $"phaseShiftNetPotencyAtStake={FormatPotency(GapQueue.SumPhaseShiftNetPotencyAtStake(queue))} "
            + $"rowsWithGross={CountWithGross(queue)} "
            + $"rowsWhereDeliverableDiffers={CountWhereDeliverableDiffers(queue)} "
            + $"rowsWithPhaseShift={CountWithPhaseShift(queue)}"));
        PrintResourceBreakdown(queue);
        PrintSpareDistribution(queue);

        var shown = Math.Min(queue.Count, DefaultConsoleRows);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"queue top {shown} of {queue.Count} (deliverablePotencyAtStake desc, null last; ties by resource, "
            + $"set, scenario, window):"));
        for (var index = 0; index < shown; index++)
            PrintRow(index + 1, queue[index], fromLog: true, chargeUnknown);
    }

    private static string FormatNullable(long? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "n/a";

    internal static string FormatPotency(float? value) =>
        value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "n/a";

    private static string FormatMultiplier(float? value) =>
        value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "n/a";

    private static bool TryTakeValue(string[] args, ref int index, string name, out string value)
    {
        var arg = args[index];
        if (arg.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = arg[(name.Length + 1)..];
            return true;
        }

        if (string.Equals(arg, name, StringComparison.Ordinal))
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"'{name}' needs a value.");
            index++;
            value = args[index];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static List<string> SplitList(string value)
    {
        List<string> items = [];
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            items.Add(part);
        if (items.Count == 0)
            throw new ArgumentException("'--sets' needs at least one set name.");
        return items;
    }

    private static int ParsePositiveInt(string value, string name)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            throw new ArgumentException($"'{name}' needs a positive integer, got '{value}'.");
        return parsed;
    }
}
