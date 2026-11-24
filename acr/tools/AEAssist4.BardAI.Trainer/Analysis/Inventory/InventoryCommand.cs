using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze inventory`：窗口库存账（研究工具，不进生产策略、不改任何判据）。
///
/// <para>
/// 它回答的问题与既有发现器不同：不是"这一拍有没有更好的选择"，而是
/// <b>"每个爆发窗开始的那一刻，各项资源到手多少、窗间至少长出来过多少、差的那部分是谁花掉的"</b>
///（口径见 <see cref="WindowInventoryLedger"/> 与 <see cref="WindowInventoryWindows"/>）。
/// </para>
/// <para>
/// <b>两把尺子</b>：<c>selection</c> 走 episode 探针（<see cref="BardEpisodeRunner"/> 的逐停点轨迹），
/// fflogs 集走 replay 探针（<see cref="ScenarioRunner"/> + 世界出手日志）。两者的窗口起点与施放
/// 时刻来源不同、读数不可比，所以每组头都打 <c>probe=</c>；并排看之前先确认它们是同一把尺。
/// </para>
/// <para>
/// 用法：<c>analyze inventory --allow-research [--sets=selection|reference,...] [--copies=N]
/// [--step-ms=N] [--out=path]</c>。
/// </para>
/// <list type="bullet">
/// <item><description><c>selection</c> = 五场 episode 选择集（生产策略，验收锚在这条）；</description></item>
/// <item><description>其余名字 = fflogs 集（<c>artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl</c> 的前 N 条，
/// 重放宿主的策略出口）。</description></item>
/// </list>
/// <para>退出码：参数错 / 数据缺失 / 读不出来 → 2；跑通 → 0。</para>
/// </summary>
internal static class InventoryCommand
{
    private const string DefaultReportPath = "artifacts/reports/inventory/inventory-report.json";

    private const int DefaultCopies = 20;
    private const int DefaultStepMs = 100;

    // 报告里的关键行键：本功能的由头（碎心箭）。日志入口也从这里取，不另抄一份动作 id。
    internal const string HeartbreakKey = "heartbreak-shot";

    // 碎心箭的规范动作 id（`GeneratedFacts` 与 `BardActions` 同一份）：只用来数总发数。
    private const uint HeartbreakGameId = 36_975u;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "analyze"，args[1] = "inventory"）。</summary>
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
                "analyze inventory replays whole fights to read the inventory at every burst window; "
                + "it is research-only; pass --allow-research.");
            return 2;
        }

        if (fromLogPath is not null)
            return InventoryLogCommand.RunInventory(fromLogPath, outputPath);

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

        List<InventoryReportGroup> groups = [];
        try
        {
            foreach (var loaded in InventorySetRunner.Load(sets, copies, stepMs))
                groups.Add(BuildGroup(loaded.Set, loaded.Probe, loaded.Scenario, loaded.Ledgers));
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

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"inventory sets={string.Join(',', sets)} copies={copies} stepMs={stepMs} research-only"));

        // 这一列的口径必须写在读数旁边：它是"窗间至少长出来过多少"，可以大于 cap（池会重新长满），
        // 判"窗头攒不攒得满"是拿它与 cap 比；不写清楚就会被读成"下界比容量还大 = 账错了"。
        Console.WriteLine(
            "note capacityLowerBound is a lower bound on how much grew during the gap; it can exceed cap "
            + "(the pool refills) and arrived+spentOutside never exceeds it. kind compares it with cap.");

        foreach (var group in groups)
            PrintGroup(group, stepMs);

        var report = new InventoryReport(copies, stepMs, groups);
        var resolvedPath = RepositoryPath.Resolve(outputPath, DefaultReportPath);
        var directory = Path.GetDirectoryName(resolvedPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(resolvedPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"out={RepositoryPath.Display(resolvedPath)}");
        return 0;
    }

    // 一组：一个集的同一场景 N 个副本。副本数 > 1 时顺手核对它们是否逐位相同。
    private static InventoryReportGroup BuildGroup(
        string set,
        string probe,
        string scenario,
        List<WindowInventoryLedger> ledgers)
    {
        var first = ledgers[0];
        var deterministic = true;
        var signature = Signature(first);
        for (var index = 1; index < ledgers.Count; index++)
        {
            if (!string.Equals(signature, Signature(ledgers[index]), StringComparison.Ordinal))
            {
                deterministic = false;
                break;
            }
        }

        var heartbreakCasts = CountCasts(first.Casts, HeartbreakGameId, long.MinValue, long.MaxValue);
        List<long> perWindow = new(first.WindowCount);
        List<InventoryReportWindow> windows = new(first.WindowCount);
        long inside = 0;
        for (var index = 0; index < first.WindowCount; index++)
        {
            var window = first.Windows[index];
            var row = window.Rows.Count == 0 ? null : window.RowOf(HeartbreakKey);
            var used = row?.UsedInside ?? 0;
            inside += used;
            perWindow.Add(used);
            windows.Add(new InventoryReportWindow(
                window.Index,
                window.StartMs,
                window.EndMs,
                window.LengthMs,
                window.WeaveSlotsEstimate,
                [.. window.Rows.Select(ToReportRow)]));
        }

        return new InventoryReportGroup(
            set,
            probe,
            scenario,
            first.DurationMs,
            ledgers.Count,
            first.IsReadable,
            deterministic,
            first.WindowCount,
            heartbreakCasts,
            inside,
            first.CastsAfterLastWindow,
            perWindow,
            windows);
    }

    private static InventoryReportRow ToReportRow(InventoryResourceRow row) =>
        new(
            row.Key,
            row.Unit,
            row.Cap,
            row.CarriedOver,
            row.Arrived,
            row.Headroom,
            row.Increments,
            row.CapacityLowerBound,
            row.SpentOutside,
            row.UsedInside,
            InventoryKindLabel.Of(row.Kind),
            row.Inconsistent,
            row.SampledAtMs,
            row.Note);

    // 逐位相同的判据：窗区间 + 每行的到手量/窗间增量/消耗。副本之间只允许完全一致。
    private static string Signature(WindowInventoryLedger ledger)
    {
        List<string> parts = new(ledger.WindowCount + 1);
        for (var index = 0; index < ledger.WindowCount; index++)
        {
            var window = ledger.Windows[index];
            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"[{window.StartMs},{window.EndMs})");
            foreach (var row in window.Rows)
            {
                line += string.Create(
                    CultureInfo.InvariantCulture,
                    $"{row.Key}:{row.Arrived}:{FormatNullable(row.Headroom)}:{FormatNullable(row.CapacityLowerBound)}:"
                    + $"{row.SpentOutside}:{row.UsedInside}:{row.Kind}:{row.Inconsistent};");
            }

            parts.Add(line);
        }

        return string.Join('|', parts);
    }

    // 可空数值列在控制台上一律打成 n/a：null 不是 0，别让读者拿 0 去算缺口。
    private static string FormatNullable(long? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "n/a";

    private static int CountCasts(
        IReadOnlyList<(long AtMs, uint GameId)> casts,
        uint gameId,
        long fromMs,
        long toMs)
    {
        var count = 0;
        for (var index = 0; index < casts.Count; index++)
        {
            var cast = casts[index];
            if (cast.GameId != gameId || cast.AtMs < fromMs || cast.AtMs >= toMs)
                continue;
            count++;
        }

        return count;
    }

    // 控制台表：一场 × 一窗 × 一行。英文表头与列名，数字一律不变长（报告 JSON 才是机器读的）。
    // 组头带 `probe=` 与 `stepMs=`：同一个 `analyze inventory` 会同时出现两把尺子。
    private static void PrintGroup(InventoryReportGroup group, int stepMs)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"group set={group.Set} probe={group.Probe} stepMs={stepMs} scenario={group.Scenario} "
            + $"durationMs={group.DurationMs} "
            + $"readable={group.IsReadable} replicas={group.Replicas} deterministic={group.Deterministic} "
            + $"windows={group.WindowCount} heartbreakShots={group.HeartbreakCasts} "
            + $"heartbreakInside={group.HeartbreakCastsInsideWindows} "
            + $"castsAfterLastWindow={group.CastsAfterLastWindow} "
            + $"perWindow={string.Join(',', group.HeartbreakShotsPerWindow)}"));

        // time-unbounded 行（DoT / 尾声）只在窗头读绝对值，不参与缺口归因，
        // 所以从窗表里摘出来，等所有窗打印完再单独成段——混在归因表里会被读成"缺口=0 就是没问题"。
        List<(int WindowIndex, InventoryReportRow Row)> unbounded = [];
        foreach (var window in group.Windows)
        {
            var heartbreak = window.Resources.FirstOrDefault(row => row.Key == HeartbreakKey);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  window {window.Index} [{window.StartMs},{window.EndMs}) lengthMs={window.LengthMs} "
                + $"weaveSlotsEstimate={window.WeaveSlotsEstimate} "
                + $"heartbreakShots={heartbreak?.UsedInside ?? 0}"));
            foreach (var row in window.Resources)
            {
                // DoT/尾声行只报窗头余量，统一挪到窗口之后的单独一段（它们不参与缺口归因）。
                if (row.Kind == "time-unbounded")
                {
                    unbounded.Add((window.Index, row));
                    continue;
                }

                // 诗心行的 headroom 与 capacityLowerBound 是 null：缺口不可归因，打印成 n/a，
                // 不要让它看起来像一列可以手算的缺口。
                var headroom = FormatNullable(row.Headroom);
                var capacityLowerBound = FormatNullable(row.CapacityLowerBound);
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    {row.Key,-20} unit={row.Unit,-13} arrived={row.Arrived,6} cap={row.Cap,6} "
                    + $"headroom={headroom,6} capacityLowerBound={capacityLowerBound,6} "
                    + $"increments={row.Increments,4} carried={row.CarriedOver,6} "
                    + $"spentOutside={row.SpentOutside,3} usedInside={row.UsedInside,3} "
                    + $"kind={row.Kind,-14} inconsistent={row.Inconsistent}"));
            }
        }

        if (unbounded.Count > 0)
        {
            Console.WriteLine(
                "  time-unbounded rows (window-head remainder only; these three do not take part in gap "
                + "attribution; read arrived for DoT uptime, arrived=0 means the DoT was not on the target):");
            foreach (var (windowIndex, row) in unbounded)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    window {windowIndex} {row.Key,-20} unit={row.Unit,-6} arrived={row.Arrived,6} "
                    + $"cap={row.Cap,6} headroom={FormatNullable(row.Headroom),6} unbounded=true "
                    + $"spentOutside={row.SpentOutside,3} usedInside={row.UsedInside,3} "
                    + $"kind={row.Kind,-14} inconsistent={row.Inconsistent}"));
            }
        }

        PrintNotes(group);
    }

    // 每行资源的口径说明只打一次（JSON 里逐行带着同一句），避免长句重复几十遍。
    private static void PrintNotes(InventoryReportGroup group)
    {
        if (group.Windows.Count == 0)
            return;

        List<string> lines = [];
        foreach (var row in group.Windows[0].Resources)
        {
            if (!string.IsNullOrEmpty(row.Note))
                lines.Add($"    {row.Key}: {row.Note}");
        }

        if (lines.Count == 0)
            return;

        Console.WriteLine("  notes:");
        foreach (var line in lines)
            Console.WriteLine(line);
    }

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
