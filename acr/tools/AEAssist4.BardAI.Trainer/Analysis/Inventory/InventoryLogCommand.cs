using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 日志账本的一行。<b>可空列就是"未知"</b>：真机日志只有 <c>use</c> 行，没有窗头快照，
/// 所以 arrived / carried / headroom / increments / capacityLowerBound 一律 null（打印成 <c>unknown</c>），
/// 不能落成 0——0 在账本里是"窗头池子空着"的可咎责事实，与"没看见"相反。
/// 精确的只有两列：<see cref="SpentOutside"/> 与 <see cref="UsedInside"/> 的施放数。
/// </summary>
internal sealed record InventoryLogRow(
    string Key,
    string Unit,
    int Cap,
    long? CarriedOver,
    long? Arrived,
    long? Headroom,
    long? Increments,
    long? CapacityLowerBound,
    long SpentOutside,
    long UsedInside,
    string Kind,
    bool Inconsistent,
    long? SampledAtMs,
    string? Note,
    // 逐发可判的两列：只有日志跑道有（其余跑道这一行根本不存在）。它们和窗头那几列无关，
    // 所以没有窗头快照时它们照样是精确读数——判读时要看的是这两列，不是 Kind。
    long JudgeableOutside,
    long BankableOutside);

/// <summary>日志账本的一个窗（区间与 <see cref="InventoryWindow"/> 逐位同源，都由 <see cref="WindowInventoryWindows"/> 推）。</summary>
internal sealed record InventoryLogWindow(
    int Index,
    long StartMs,
    long EndMs,
    long LengthMs,
    int WeaveSlotsEstimate,
    IReadOnlyList<InventoryLogRow> Rows);

/// <summary>
/// `analyze inventory|gaps --from-log` 的输出（控制台逐行来源 + 报告 JSON 的形状）。
///
/// <para>
/// <see cref="Summary"/> 是**打印顺序**的摘要行：日志计数、窗口数、每个充能资源的上限、
/// 以及"这份日志没有 c"之类的口径提示。把它做成数据而不是在打印函数里现拼，
/// 是为了让测试能直接断言提示存在，而不必去抓控制台。
/// </para>
/// </summary>
internal sealed record InventoryLogReport(
    string Source,
    string Probe,
    WorldUseLogStats Stats,
    int SessionIndex,
    int SessionCount,
    long DurationMs,
    bool Readable,
    int WindowCount,
    long HeartbreakCasts,
    long HeartbreakCastsInsideWindows,
    long CastsAfterLastWindow,
    IReadOnlyList<long> HeartbreakShotsPerWindow,
    int ChargeReadings,
    IReadOnlyList<LogChargeCap> ChargeCaps,
    IReadOnlyList<string> Summary,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<InventoryLogWindow> Windows);

/// <summary>
/// `analyze gaps --from-log` 的报告（队列行 + 日志读数）。报告里 <see cref="GapRow"/> 的
/// <c>Arrived</c> / <c>Headroom</c> 在这一模式下**没有观测**（写 0 / null 只是因为形状固定），
/// 判读要以 <c>Kind</c> 与既有的精确列 <c>SpentOutside</c> / <c>UsedInside</c> 为准：
/// <c>unobserved</c> 是"一发都判不了"，<c>partial</c> 是"有一部分按发判得了"（两列计数见
/// <c>JudgeableOutside</c> / <c>BankableOutside</c>，后者已扣掉按发判据不成立的发）。
/// </summary>
internal sealed record GapLogReport(
    string Source,
    string Probe,
    WorldUseLogStats Stats,
    int SessionIndex,
    int SessionCount,
    int ChargeReadings,
    IReadOnlyList<LogChargeCap> ChargeCaps,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<GapRow> Rows);

/// <summary>
/// 真机日志入口：把 <see cref="WorldUseLog"/> 的解析结果装成与场景跑道同一套报告/队列。
///
/// <para>
/// <b>只复用、不另起一套</b>：窗口来自 <see cref="WindowInventoryWindows.Derive"/>，消耗计数来自
/// <see cref="WindowInventoryLedger.CountCasts"/>，逐发 <c>c</c> 走 <see cref="WindowInventoryLedger.ReadingAt"/>，
/// 队列照旧调 <see cref="GapQueue.Build"/>。日志跑道换掉的只有"样本从哪来"，
/// 口径与 episode / replay 必须逐位一致——否则三个 <c>probe=</c> 的读数没法并排看。
/// </para>
/// <para>
/// <b>进日志模式就不跑场景</b>：不配置训练世界、不读战斗轴、不读 fflogs。
/// 这是这条入口的意义：读一份真机产物不该依赖本地数据是否齐全。
/// </para>
/// </summary>
internal static class InventoryLogCommand
{
    /// <summary>命令行开关（`--from-log=path` 或 `--from-log path`）。</summary>
    public const string OptionName = "--from-log";

    private const string DefaultReportPath = "artifacts/reports/inventory/inventory-log-report.json";
    private const string DefaultGapsReportPath = "artifacts/reports/inventory/gaps-log-report.json";

    // 队列里的集名：日志没有 `--sets`，用固定的名字，别让读者以为它对应某个 fflogs 集。
    private const string LogSetName = "log";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>
    /// 装配函数：解析结果 → 报告（纯函数，不碰控制台与文件）。`analyze inventory --from-log` 打的就是它，
    /// 端到端测试也直接调它。
    /// </summary>
    /// <param name="source">来源标签（文件路径；内嵌日志用别的字符串）。</param>
    /// <param name="log">解析结果。</param>
    /// <param name="session">段下标；null = 最后一段（最近一场）。</param>
    public static InventoryLogReport Build(string source, WorldUseLogDocument log, int? session = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(log);

        var reading = LogInventoryProbe.Run(log, session);
        var ledger = reading.Ledger;
        var heartbreak = HeartbreakResource();
        var heartbreakCasts = WindowInventoryLedger.CountCasts(
            ledger.Casts, heartbreak.ConsumerGameIds, long.MinValue, long.MaxValue);

        List<InventoryLogWindow> windows = new(ledger.WindowCount);
        List<long> perWindow = new(ledger.WindowCount);
        long inside = 0;
        for (var index = 0; index < ledger.WindowCount; index++)
        {
            var window = ledger.Windows[index];
            var used = window.RowOf(heartbreak.Key).UsedInside;
            inside += used;
            perWindow.Add(used);

            List<InventoryLogRow> rows = new(window.Rows.Count);
            foreach (var row in window.Rows)
                rows.Add(ToLogRow(row));

            windows.Add(new InventoryLogWindow(
                window.Index,
                window.StartMs,
                window.EndMs,
                window.LengthMs,
                window.WeaveSlotsEstimate,
                rows));
        }

        List<string> summary = BuildSummary(source, reading);
        return new InventoryLogReport(
            source,
            LogInventoryProbe.ProbeName,
            log.Stats,
            reading.SessionIndex,
            log.SessionCount,
            ledger.DurationMs,
            ledger.IsReadable,
            ledger.WindowCount,
            heartbreakCasts,
            inside,
            ledger.CastsAfterLastWindow,
            perWindow,
            reading.ChargeReadings,
            reading.ChargeCaps,
            summary,
            reading.Warnings,
            windows);
    }

    /// <summary>`analyze inventory --from-log`：只读日志，打印账本并写报告。</summary>
    public static int RunInventory(string source, string? outputPath)
    {
        InventoryLogReport report;
        try
        {
            report = Build(source, WorldUseLog.ParseFile(source));
        }
        catch (Exception exception) when (exception is
            ArgumentException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        Print(report);
        WriteReport(report, RepositoryPath.Resolve(outputPath, DefaultReportPath));
        return 0;
    }

    /// <summary>`analyze gaps --from-log`：只读日志，照旧用 <see cref="GapQueue.Build"/> 排队列。</summary>
    public static int RunGaps(string source, string? outputPath)
    {
        WorldUseLogDocument log;
        InventoryLogReport inventory;
        List<GapRow> queue;
        try
        {
            log = WorldUseLog.ParseFile(source);
            inventory = Build(source, log);
            var reading = LogInventoryProbe.Run(log);

            // 队列口径原样：Set/Probe/Scenario 只用来说明"这三行读数从哪来"，不影响任何判据。
            queue = GapQueue.Sort(GapQueue.Build(
                LogSetName,
                LogInventoryProbe.ProbeName,
                source,
                reading.Ledger));
        }
        catch (Exception exception) when (exception is
            ArgumentException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        PrintHeader("gaps");
        PrintBody(inventory);
        GapsCommand.PrintLogQueue(inventory, queue);
        WriteReport(
            new GapLogReport(
                source,
                LogInventoryProbe.ProbeName,
                log.Stats,
                inventory.SessionIndex,
                inventory.SessionCount,
                inventory.ChargeReadings,
                inventory.ChargeCaps,
                inventory.Warnings,
                queue),
            RepositoryPath.Resolve(outputPath, DefaultGapsReportPath));
        return 0;
    }

    // 摘要行：先报"读到了什么"（行数 / 窗口数 / 上限），再报"缺什么"（c 的覆盖率与为什么缺）。
    // 缺 c 不是失败：窗口与窗内/窗外发数照样是精确读数，所以提示语必须把"哪些列还能读"说清楚。
    private static List<string> BuildSummary(string source, LogInventoryReading reading)
    {
        var stats = reading.Log.Stats;
        var ledger = reading.Ledger;

        // 覆盖率必须与窗口、发数同一段：一份日志按小时追加、可能叠着好几场，拿整份文件的
        // chgBefore 行数当分子、再拿整份文件的 ok 行数当分母，会读出一个"看起来覆盖了一半"的假数。
        var (sessionFrom, sessionTo) = reading.Log.SessionRange(reading.SessionIndex);
        var sessionOk = 0;
        var sessionChgBefore = 0;
        for (var position = sessionFrom; position < sessionTo; position++)
        {
            if (reading.Log.Records[position].Ok)
                sessionOk++;
            if (reading.Log.Records[position].ChargesBefore is not null)
                sessionChgBefore++;
        }

        var coverage = sessionOk == 0 ? 0d : (double)sessionChgBefore / sessionOk;

        List<string> summary =
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"log source={source} probe={LogInventoryProbe.ProbeName} lines={stats.TotalLines} "
                + $"useLines={stats.UseLines} okLines={stats.OkLines} unparsedLines={stats.UnparsedLines} "
                + $"chgBeforeLines={stats.ChargesBeforeLines} sessions={reading.Log.SessionCount} "
                + $"session={reading.SessionIndex}"),
            string.Create(
                CultureInfo.InvariantCulture,
                $"log windows={ledger.WindowCount} chargeReadings={reading.ChargeReadings} "
                + $"chgBeforeCoverage={coverage * 100:0.0}% (session {reading.SessionIndex}: "
                + $"chgBeforeLines={sessionChgBefore} of okLines={sessionOk})"),
        ];

        foreach (var cap in reading.ChargeCaps)
        {
            var observed = cap.ObservedCaps.Count == 0
                ? "none"
                : string.Join(',', cap.ObservedCaps.Select(value => value.ToString(CultureInfo.InvariantCulture)));
            summary.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"log chargeCap {cap.Key} cap={cap.Cap?.ToString(CultureInfo.InvariantCulture) ?? "unknown"} "
                + $"declared={DeclaredCapOf(cap.Key)} observedChgCaps={observed} casts={cap.Casts}"));
        }

        if (reading.ChargeReadings == 0)
        {
            summary.Add(
                "note this log has no usable chgBefore (the field was added to the probe on 2026-11-24), so the "
                + "charge count before each cast - the c column - is unknown here: every column that needs c "
                + "prints unknown instead of 0, while the window spans and the inside/outside cast counts below "
                + "are still exact. Lines written before that date simply do not carry the field.");
        }
        else if (reading.ChargeReadings < sessionOk)
        {
            summary.Add(
                "note chgBefore covers only some of the casts: a charge reading is given only for lines that "
                + "carry it, and the other casts stay unknown (chg + 1 is never used as a fallback - it is a "
                + "different arithmetic and it is wrong when two casts land on the same frame).");
        }

        if (stats.UnparsedLines > 0)
        {
            summary.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"note unparsedLines={stats.UnparsedLines}: lines that carried the use marker but whose fields "
                + $"could not be read were counted and skipped, not guessed."));
        }

        if (reading.Log.SessionCount > 1)
        {
            summary.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"note the file holds {reading.Log.SessionCount} sessions (t restarts at each probe run); only "
                + $"session {reading.SessionIndex} is analysed, so window spans from different fights are never "
                + $"merged."));
        }

        summary.Add(
            "note a use log has no gauge lines: the window-head snapshot (arrived / carried / headroom / "
            + "increments / capacityLowerBound) and the coda count do not exist here. Rows with chgBefore on some "
            + "window-side cast are kind=partial: their per-cast columns (judgeableOutside / bankableOutside) are "
            + "exact and the gap queue prices them, but the head-snapshot columns stay unknown. Rows without any "
            + "such cast stay kind=unobserved and report cast counts only. The window multiplier is a lower bound "
            + "either way (finale stacks fall back to 0, the world side's fallback).");

        return summary;
    }

    // 从资源表取数据：窗口用的团辅 id、碎心箭 id、上限都不在这里抄第二份。
    private static InventoryResource HeartbreakResource()
    {
        foreach (var resource in InventoryResourceTable.All)
        {
            if (string.Equals(resource.Key, InventoryCommand.HeartbreakKey, StringComparison.Ordinal))
                return resource;
        }

        throw new InvalidOperationException(
            $"InventoryResourceTable has no '{InventoryCommand.HeartbreakKey}' row, so the report cannot count heartbreak shots.");
    }

    private static int? DeclaredCapOf(string key)
    {
        foreach (var resource in InventoryResourceTable.All)
        {
            if (string.Equals(resource.Key, key, StringComparison.Ordinal))
                return resource.Cap;
        }

        return null;
    }

    // 占位值在报告里落成 null：账本行是 0（形状要求），但 0 会被读成"窗头空着"，两者不能混。
    // partial 档与 unobserved 档同样没有窗头读数：那几列照 null，逐发那两列单独给。
    private static InventoryLogRow ToLogRow(InventoryResourceRow row)
    {
        var noHeadReadings = row.Kind is InventoryRowKind.Unobserved or InventoryRowKind.Partial;
        var tally = row.LogCharges ?? LogChargeTally.None;
        return new InventoryLogRow(
            row.Key,
            row.Unit,
            row.Cap,
            noHeadReadings ? null : row.CarriedOver,
            noHeadReadings ? null : row.Arrived,
            row.Headroom,
            noHeadReadings ? null : row.Increments,
            row.CapacityLowerBound,
            row.SpentOutside,
            row.UsedInside,
            InventoryKindLabel.Of(row.Kind),
            row.Inconsistent,
            noHeadReadings ? null : row.SampledAtMs,
            row.Note,
            tally.JudgeableOutside,
            tally.BankableOutside);
    }

    /// <summary>打印摘要 + 组头 + 逐窗表（未知列写 <c>unknown</c>，不写 0）。</summary>
    public static void Print(InventoryLogReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        PrintHeader("inventory");
        PrintBody(report);
    }

    /// <summary>`analyze gaps --from-log` 的头行：读数来自同一份日志，但命令不是 inventory。</summary>
    private static void PrintHeader(string command)
    {
        // 头行写着命令名与 mode：这份输出来自日志而不是模拟世界，读者第一眼就该知道口径不同。
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{command} from-log research-only"));
    }

    private static void PrintBody(InventoryLogReport report)
    {
        foreach (var line in report.Summary)
            Console.WriteLine(line);

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"group set={LogSetName} probe={report.Probe} scenario={report.Source} "
            + $"durationMs={report.DurationMs} readable={report.Readable} windows={report.WindowCount} "
            + $"heartbreakShots={report.HeartbreakCasts} heartbreakInside={report.HeartbreakCastsInsideWindows} "
            + $"castsAfterLastWindow={report.CastsAfterLastWindow} "
            + $"perWindow={string.Join(',', report.HeartbreakShotsPerWindow)}"));

        foreach (var window in report.Windows)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  window {window.Index} [{window.StartMs},{window.EndMs}) lengthMs={window.LengthMs} "
                + $"weaveSlotsEstimate={window.WeaveSlotsEstimate} "
                + $"heartbreakShots={window.Rows.FirstOrDefault(row => row.Key == InventoryCommand.HeartbreakKey)?.UsedInside ?? 0}"));

            foreach (var row in window.Rows)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    {row.Key,-20} unit={row.Unit,-13} arrived={FormatUnknown(row.Arrived),6} cap={row.Cap,6} "
                    + $"headroom={FormatUnknown(row.Headroom),6} "
                    + $"capacityLowerBound={FormatUnknown(row.CapacityLowerBound),6} "
                    + $"increments={FormatUnknown(row.Increments),4} carried={FormatUnknown(row.CarriedOver),6} "
                    + $"spentOutside={row.SpentOutside,3} judgeableOutside={row.JudgeableOutside,3} "
                    + $"bankableOutside={row.BankableOutside,3} usedInside={row.UsedInside,3} "
                    + $"kind={row.Kind,-14} inconsistent={row.Inconsistent}"));
            }
        }

        PrintNotes(report);
    }

    private static void PrintNotes(InventoryLogReport report)
    {
        if (report.Windows.Count == 0)
            return;

        List<string> lines = [];
        foreach (var row in report.Windows[0].Rows)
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

    // 未知列的字面量就是 unknown：不写 n/a、更不写 0，读者不该在这一列上做算术。
    private static string FormatUnknown(long? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "unknown";

    private static void WriteReport<T>(T report, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"out={RepositoryPath.Display(path)}");
    }
}
