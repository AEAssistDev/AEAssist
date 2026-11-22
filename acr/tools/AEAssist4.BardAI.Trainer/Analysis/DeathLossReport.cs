using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze death-loss` 的报告面：控制台摘要、`report.md`、`report.json`。
///
/// <para>
/// 三个出口共用同一份 <see cref="DeathLossResult"/>，且都把两件事写在最显眼处：
/// **这是损失归因，不是 regret**（对比的是两个分支的 `lossVsTwin` 组均值，不是 rollout 的
/// 贪心期望与最优值之差），以及**建议只落到既有 gate 的位置、本阶段不改默认值**。
/// </para>
/// </summary>
internal static class DeathLossReport
{
    /// <summary>markdown 报告文件名（`--out` 目录下）。</summary>
    internal const string MarkdownFileName = "report.md";

    /// <summary>JSON 报告文件名（`--out` 目录下）。</summary>
    internal const string JsonFileName = "report.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>控制台摘要：口径声明、分组表、top 表与落盘路径。</summary>
    internal static void PrintSummary(DeathLossResult result, string outputDirectory)
    {
        ArgumentNullException.ThrowIfNull(result);

        Console.WriteLine("death loss attribution (LOSS ATTRIBUTION, NOT REGRET):");
        Console.WriteLine(
            "  compares per-branch mean `lossVsTwin` (twin objective - death objective) within a phase bucket; "
            + "it is not a rollout regret ledger.");
        Console.WriteLine($"  cells={result.Cells.Count} entries={result.Entries.Count} top={result.Top.Count}");
        Console.WriteLine($"  opener={result.Opener} (none = policy decides the opener, same as `eval --suite=death`)");
        Console.WriteLine();
        foreach (var group in result.Groups)
        {
            Console.WriteLine(
                $"  {group.Category,-12} phase={group.Phase,-16} branch={group.Branch,-8} "
                + $"cells={group.Cells} mean={Format(group.MeanLoss)} worst={Format(group.WorstLoss)}");
        }

        Console.WriteLine();
        Console.WriteLine($"top {result.Top.Count}:");
        foreach (var (entry, index) in result.Top.Select((entry, index) => (entry, index)))
        {
            Console.WriteLine(
                $"  #{index + 1} at={entry.AtMs}ms {entry.Category} cell={entry.CellName} "
                + $"{entry.Chosen} vs {entry.Alternative} chosenLoss={Format(entry.ChosenLoss)} "
                + $"altLoss={Format(entry.AlternativeLoss)} delta={Format(entry.Delta)} verdict={entry.Verdict}");
            Console.WriteLine($"     gate: {entry.GateTarget}");
        }

        Console.WriteLine();
        Console.WriteLine($"report: {outputDirectory}");
    }

    /// <summary>写 `report.md` + `report.json`（目录不存在就建；两个文件都覆盖写）。</summary>
    internal static void WriteFiles(DeathLossResult result, string outputDirectory)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        var fullDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullDirectory);
        File.WriteAllText(Path.Combine(fullDirectory, MarkdownFileName), BuildMarkdown(result), Encoding.UTF8);
        File.WriteAllText(Path.Combine(fullDirectory, JsonFileName), BuildJson(result), Encoding.UTF8);
    }

    /// <summary>整份 markdown：口径声明、分组表、top 表、逐格明细。</summary>
    internal static string BuildMarkdown(DeathLossResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var text = new StringBuilder(4_096);
        text.AppendLine("# Death loss attribution (T10)");
        text.AppendLine();
        text.AppendLine("**This is LOSS ATTRIBUTION, not regret.** The comparison is between the per-branch mean");
        text.AppendLine("`lossVsTwin` (twin objective - death objective) inside one phase bucket, not the gap between");
        text.AppendLine("a rollout's greedy expectation and its best rollout value. Nothing here is a regret ledger.");
        text.AppendLine();
        text.AppendLine($"- command: `{result.CommandLine}`");
        text.AppendLine($"- opener: `{result.Opener}` (the eval-suite default is `none`; the `death-recovery` matrix uses `3g100`)");
        text.AppendLine($"- cells: {result.Cells.Count}");
        text.AppendLine($"- entries: {result.Entries.Count}");
        text.AppendLine("- suggestions map to existing gates only; no default value is changed by this report.");
        text.AppendLine();
        text.AppendLine("Reading note: the `cells` column of a group is its sample size. A bucket with `cells=1`");
        text.AppendLine("is a lead to confirm with a paired run, not a conclusion; every verdict inherits its");
        text.AppendLine("group's sample size. The `cell loss` column is that one cell's `lossVsTwin`, not the mean.");
        text.AppendLine();
        text.AppendLine("## Groups");
        text.AppendLine();
        text.AppendLine("| category | phase | branch | cells | mean loss | worst loss |");
        text.AppendLine("| --- | --- | --- | ---: | ---: | ---: |");
        foreach (var group in result.Groups)
        {
            text.AppendLine(
                $"| {group.Category} | {group.Phase} | {group.Branch} | {group.Cells} "
                + $"| {Format(group.MeanLoss)} | {Format(group.WorstLoss)} |");
        }

        text.AppendLine();
        text.AppendLine($"## Top {result.Top.Count}");
        text.AppendLine();
        text.AppendLine("| # | at (ms) | category | cell | chosen | alternative | chosen mean | alt mean "
                        + "| cell loss | delta | verdict |");
        text.AppendLine("| ---: | ---: | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |");
        foreach (var (entry, index) in result.Top.Select((entry, index) => (entry, index)))
        {
            text.AppendLine(
                $"| {index + 1} | {entry.AtMs} | {entry.Category} | {entry.CellName} | {entry.Chosen} "
                + $"| {entry.Alternative} | {Format(entry.ChosenLoss)} | {Format(entry.AlternativeLoss)} "
                + $"| {Format(entry.CellLoss)} | {Format(entry.Delta)} | {entry.Verdict} |");
        }

        text.AppendLine();
        text.AppendLine("## Gate targets");
        text.AppendLine();
        foreach (var entry in result.Top.DistinctBy(entry => entry.Category, StringComparer.Ordinal))
            text.AppendLine($"- {entry.Category}: `{entry.GateTarget}`");

        text.AppendLine();
        text.AppendLine("## Cells");
        text.AppendLine();
        text.AppendLine("| cell | key point | resurrected (ms) | phase | first song | kept | burst | dot "
                        + "| loss | dot uptime |");
        text.AppendLine("| --- | --- | ---: | --- | --- | --- | --- | --- | ---: | ---: |");
        foreach (var cell in result.Cells)
        {
            text.AppendLine(
                $"| {cell.Name} | {(cell.KeyPoint.Length == 0 ? "-" : cell.KeyPoint)} | {cell.ResurrectedAtMs} "
                + $"| {cell.Phase} | {cell.FirstSong} | {cell.KeptSong} "
                + $"| {(cell.ReopenedBurst > 0 ? DeathLossExperiment.CommitBranch : DeathLossExperiment.HoldBranch)} "
                + $"| {(cell.DotRefreshes > 0 ? DeathLossExperiment.RefreshBranch : DeathLossExperiment.SkipBranch)} "
                + $"| {Format(cell.Loss)} | {cell.DotUptime.ToString("0.####", CultureInfo.InvariantCulture)} |");
        }

        return text.ToString();
    }

    /// <summary>整份 JSON：口径字段 + 逐格 + 分组 + 全部条目 + top（键序固定，重复运行逐位相同）。</summary>
    internal static string BuildJson(DeathLossResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var payload = new
        {
            kind = "loss-attribution",
            regret = false,
            scale = "lossVsTwin = twin objective - death objective (120s-normalised)",
            commandLine = result.CommandLine,
            opener = result.Opener,
            sampleSizeNote = "group.cells is the bucket sample size; a cells=1 bucket is a lead, not a conclusion",
            cells = result.Cells.Select(cell => new
            {
                cell = cell.Name,
                keyPoint = cell.KeyPoint,
                resurrectedAtMs = cell.ResurrectedAtMs,
                phase = cell.Phase,
                firstSong = cell.FirstSong,
                keptSong = cell.KeptSong,
                songDelayMs = cell.SongDelayMs,
                songHoleMs = cell.SongHoleMs,
                wmAlignErrMs = cell.WmAlignErrMs,
                burstHeldAtEnd = cell.BurstHeldAtEnd,
                reopenedBurst = cell.ReopenedBurst,
                dotRefreshes = cell.DotRefreshes,
                dotUptime = cell.DotUptime,
                recoveryElapsedMs = cell.RecoveryElapsedMs,
                objective = cell.Objective,
                twinObjective = cell.TwinObjective,
                loss = cell.Loss,
            }),
            groups = result.Groups.Select(group => new
            {
                category = group.Category,
                phase = group.Phase,
                branch = group.Branch,
                cells = group.Cells,
                meanLoss = group.MeanLoss,
                worstLoss = group.WorstLoss,
            }),
            entries = result.Entries.Select(ToEntry),
            top = result.Top.Select(ToEntry),
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static object ToEntry(DeathLossEntry entry) => new
    {
        category = entry.Category,
        cell = entry.CellName,
        keyPoint = entry.KeyPoint,
        atMs = entry.AtMs,
        chosen = entry.Chosen,
        alternative = entry.Alternative,
        chosenMeanLoss = entry.ChosenLoss,
        alternativeMeanLoss = entry.AlternativeLoss,
        cellLoss = entry.CellLoss,
        delta = entry.Delta,
        verdict = entry.Verdict,
        gate = entry.GateTarget,
        regret = false,
    };

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
