using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡矩阵的报告面：控制台的 markdown 表、`report.md`、`report.json`。三个出口共用同一份
/// `DeathRecoveryCell` 列表，所以控制台看到的数与落盘的两个文件逐字一致。
///
/// 确定性：不写时间戳、不写墙钟、不依赖 `Dictionary` 的遍历顺序（分组顺序按格子出现顺序记录）；
/// 同一组输入两次跑出逐位相同的两个文件。数值在 markdown 里四舍五入只为读，门在矩阵里按原值判。
/// </summary>
internal static class DeathRecoveryReport
{
    /// <summary>markdown 报告的文件名（`--out` 目录下）。</summary>
    internal const string MarkdownFileName = "report.md";

    /// <summary>JSON 报告的文件名（`--out` 目录下）。</summary>
    internal const string JsonFileName = "report.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>整份 markdown（控制台直接打印它，`report.md` 落盘同一份文本）。</summary>
    internal static string BuildMarkdown(
        IReadOnlyList<DeathRecoveryCell> cells, string commandLine, string weightsLabel, int deathWindowMs)
    {
        var summaries = Summaries(cells);
        var skipped = cells.Where(cell => cell.Skipped).ToArray();
        var failed = cells.Where(cell => cell.Failed).ToArray();
        var builder = new StringBuilder(4_096);
        builder.AppendLine("# Death recovery matrix (P2.5)");
        builder.AppendLine();
        builder.AppendLine($"- command: `{commandLine}`");
        builder.AppendLine($"- weights: `{weightsLabel}`");
        builder.AppendLine($"- death window: {deathWindowMs}ms; recovery window: 30000ms from the resurrection edge");
        builder.AppendLine(
            $"- gates: recovery completed within {DeathScheduleFactory.RecoveryBudgetMs}ms of resurrection; "
            + "burst gate released by end; reopenedBurst == 0 when phase == BurstJustOpened; "
            + "DeathCount == 1 and ResurrectionCount == 1");
        builder.AppendLine(
            "- informational (not gates): 30s post/baseline ratio, recoveryGcds, songDeferred");
        builder.AppendLine(
            $"- cells: {cells.Count} planned, {cells.Count - skipped.Length} run, {skipped.Length} skipped, {failed.Length} failed");
        builder.AppendLine();

        builder.AppendLine("## Matrix");
        builder.AppendLine();
        builder.AppendLine("| boss | targets | deathMs | phase | recoveryMs | burstHeld | post | base | ratio | recoveryGcds | songDeferred |");
        builder.AppendLine("| --- | ---: | ---: | --- | ---: | --- | ---: | ---: | ---: | ---: | --- |");
        foreach (var cell in cells)
        {
            if (cell.Skipped)
            {
                builder.AppendLine(
                    $"| {cell.Boss} | {cell.TargetCount} | {cell.DeathAtMs} | skipped | - | - | - | - | - | - | - |");
                continue;
            }

            builder.AppendLine(
                $"| {cell.Boss} | {cell.TargetCount} | {cell.DeathAtMs} | {cell.PhaseName} "
                + $"| {cell.RecoveryElapsedMs} | {cell.BurstHeldAtEnd} "
                + $"| {Format(cell.PostPotency)} | {Format(cell.BaselinePotency)} | {Format(cell.Ratio)} "
                + $"| {cell.RecoveryGcds} | {cell.SongDeferred} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Summary per boss and phase");
        builder.AppendLine();
        builder.AppendLine(
            "| boss | phase | cells | ratio mean | ratio worst | recovery mean | recovery worst | not recovered | reopened | gate |");
        builder.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
        foreach (var summary in summaries)
        {
            builder.AppendLine(
                $"| {summary.Boss} | {summary.Phase} | {summary.Cells} | {Format(summary.MeanRatio)} "
                + $"| {Format(summary.WorstRatio)} | {summary.MeanRecoveryGcds.ToString("0.##", CultureInfo.InvariantCulture)} "
                + $"| {summary.WorstRecoveryGcds} | {summary.Unrecovered} | {summary.ReopenedBurst} "
                + $"| {(summary.GatePassed ? "pass" : "FAIL")} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Skipped");
        builder.AppendLine();
        if (skipped.Length == 0)
        {
            builder.AppendLine("None.");
        }
        else
        {
            foreach (var cell in skipped)
                builder.AppendLine($"- `{cell.Coordinate}`: skipped, {cell.SkipReason}");
        }

        builder.AppendLine();
        builder.AppendLine("## Failed cells");
        builder.AppendLine();
        if (failed.Length == 0)
        {
            builder.AppendLine("None.");
        }
        else
        {
            foreach (var cell in failed)
            {
                var reopened = cell.ReopenedActions.Count == 0
                    ? string.Empty
                    : $" reopened=[{string.Join(';', cell.ReopenedActions)}]";
                builder.AppendLine(
                    $"- `{cell.Coordinate}` phase={cell.PhaseName} gates={string.Join(',', cell.FailedGates)} "
                    + $"recoveryElapsed={cell.RecoveryElapsedMs}ms burstHeld={cell.BurstHeldAtEnd} "
                    + $"post={Format(cell.PostPotency)} base={Format(cell.BaselinePotency)} ratio={Format(cell.Ratio)} "
                    + $"windowPost={Format(cell.DeathWindowPotency)} "
                    + $"recoveryGcds={cell.RecoveryGcds} worldRecoveryGcds={cell.WorldRecoveryGcds} reopened={cell.ReopenedBurst} "
                    + $"deaths={cell.DeathCount} resurrections={cell.ResurrectionCount}{reopened}");
            }
        }

        return builder.ToString();
    }

    /// <summary>写 `report.md` + `report.json`（目录不存在就建；两个文件都覆盖写）。</summary>
    internal static void WriteFiles(
        IReadOnlyList<DeathRecoveryCell> cells, string directory, string commandLine, string weightsLabel, int deathWindowMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var fullDirectory = Path.GetFullPath(directory);
        Directory.CreateDirectory(fullDirectory);
        File.WriteAllText(
            Path.Combine(fullDirectory, MarkdownFileName),
            BuildMarkdown(cells, commandLine, weightsLabel, deathWindowMs));
        File.WriteAllText(Path.Combine(fullDirectory, JsonFileName), BuildJson(cells, commandLine, weightsLabel, deathWindowMs));
    }

    /// <summary>整份 JSON：格子逐条 + 逐 boss/相位汇总 + 跳过/失败清单（键序固定，重复运行逐位相同）。</summary>
    internal static string BuildJson(
        IReadOnlyList<DeathRecoveryCell> cells, string commandLine, string weightsLabel, int deathWindowMs)
    {
        var summaries = Summaries(cells);
        var skipped = cells.Where(cell => cell.Skipped).ToArray();
        var failed = cells.Where(cell => cell.Failed).ToArray();
        var payload = new Dictionary<string, object?>
        {
            ["command"] = commandLine,
            ["weights"] = weightsLabel,
            ["deathWindowMs"] = deathWindowMs,
            ["recoveryWindowMs"] = DeathScheduleFactory.RecoveryWindowMs,
            ["recoveryBudgetMs"] = DeathScheduleFactory.RecoveryBudgetMs,
            ["reopenWindowMs"] = DeathRecoveryMatrix.ReopenWindowMs,
            ["gates"] = new Dictionary<string, object?>
            {
                ["recoveryWithinBudgetMs"] = DeathScheduleFactory.RecoveryBudgetMs,
                ["burstReleasedByEnd"] = true,
                ["reopenedBurstOnlyForJustOpened"] = true,
                ["requireSingleDeathEdge"] = true,
            },
            ["totals"] = new Dictionary<string, object?>
            {
                ["planned"] = cells.Count,
                ["run"] = cells.Count - skipped.Length,
                ["skipped"] = skipped.Length,
                ["failed"] = failed.Length,
            },
            ["cells"] = cells.Select(DescribeCell).ToArray(),
            ["summary"] = summaries.Select(DescribeSummary).ToArray(),
            ["skipped"] = skipped.Select(DescribeSkipped).ToArray(),
            ["failedCells"] = failed.Select(DescribeFailedCell).ToArray(),
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    // 一格：坐标 + 全部门读数。跳过的格没有读数，只留坐标与原因（不把默认值伪装成测量值）。
    private static Dictionary<string, object?> DescribeCell(DeathRecoveryCell cell)
    {
        if (cell.Skipped)
            return DescribeSkipped(cell);

        return new Dictionary<string, object?>
        {
            ["boss"] = cell.Boss,
            ["targets"] = cell.TargetCount,
            ["deathMs"] = cell.DeathAtMs,
            ["deathWindowMs"] = cell.DeathWindowMs,
            ["skipped"] = false,
            ["phase"] = cell.PhaseName,
            ["resurrectedAtMs"] = cell.ResurrectedAtMs,
            ["policyDeathAtMs"] = cell.PolicyDeathAtMs,
            ["policyResurrectedAtMs"] = cell.PolicyResurrectedAtMs,
            ["postPotency"] = cell.PostPotency,
            ["deathWindowPotency"] = cell.DeathWindowPotency,
            ["baselinePotency"] = cell.BaselinePotency,
            ["ratio"] = cell.Ratio,
            ["recoveryGcds"] = cell.RecoveryGcds,
            ["recoveryElapsedMs"] = cell.RecoveryElapsedMs,
            ["burstHeldAtEnd"] = cell.BurstHeldAtEnd,
            ["worldRecoveryGcds"] = cell.WorldRecoveryGcds,
            ["songDeferred"] = cell.SongDeferred,
            ["reopenedBurst"] = cell.ReopenedBurst,
            ["reopenedActions"] = cell.ReopenedActions.ToArray(),
            ["deathCount"] = cell.DeathCount,
            ["resurrectionCount"] = cell.ResurrectionCount,
            ["failedGates"] = cell.FailedGates.ToArray(),
        };
    }

    private static Dictionary<string, object?> DescribeSkipped(DeathRecoveryCell cell) => new()
    {
        ["boss"] = cell.Boss,
        ["targets"] = cell.TargetCount,
        ["deathMs"] = cell.DeathAtMs,
        ["deathWindowMs"] = cell.DeathWindowMs,
        ["skipped"] = true,
        ["skipReason"] = cell.SkipReason,
    };

    private static Dictionary<string, object?> DescribeFailedCell(DeathRecoveryCell cell) => new()
    {
        ["cell"] = cell.Coordinate,
        ["phase"] = cell.PhaseName,
        ["failedGates"] = cell.FailedGates.ToArray(),
        ["ratio"] = cell.Ratio,
        ["recoveryGcds"] = cell.RecoveryGcds,
        ["reopenedBurst"] = cell.ReopenedBurst,
    };

    private static Dictionary<string, object?> DescribeSummary(DeathRecoverySummary summary) => new()
    {
        ["boss"] = summary.Boss,
        ["phase"] = summary.Phase,
        ["cells"] = summary.Cells,
        ["meanRatio"] = summary.MeanRatio,
        ["worstRatio"] = summary.WorstRatio,
        ["meanRecoveryGcds"] = summary.MeanRecoveryGcds,
        ["worstRecoveryGcds"] = summary.WorstRecoveryGcds,
        ["unrecovered"] = summary.Unrecovered,
        ["reopenedBurst"] = summary.ReopenedBurst,
        ["gatePassed"] = summary.GatePassed,
        ["failedCells"] = summary.FailedCells.ToArray(),
    };

    // 按 `(boss, phase)` 分组：顺序 = 格子第一次出现的顺序（bosses 顺序 × 死亡时刻 × 目标数），
    // 不用 `Dictionary` 的哈希序，报告才是确定的。跳过的格不进任何组。
    private static IReadOnlyList<DeathRecoverySummary> Summaries(IReadOnlyList<DeathRecoveryCell> cells)
    {
        var order = new List<(string Boss, string Phase)>();
        var groups = new Dictionary<(string Boss, string Phase), List<DeathRecoveryCell>>();
        foreach (var cell in cells)
        {
            if (cell.Skipped)
                continue;
            var key = (cell.Boss, cell.PhaseName);
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(cell);
        }

        var summaries = new List<DeathRecoverySummary>(order.Count);
        foreach (var key in order)
        {
            var group = groups[key];
            var ratios = group.Where(cell => cell.Ratio is not null).Select(cell => cell.Ratio!.Value).ToArray();
            summaries.Add(new DeathRecoverySummary
            {
                Boss = key.Boss,
                Phase = key.Phase,
                Cells = group.Count,
                MeanRatio = ratios.Length == 0 ? null : ratios.Average(),
                WorstRatio = ratios.Length == 0 ? null : ratios.Min(),
                MeanRecoveryGcds = group.Average(cell => (double)cell.RecoveryGcds),
                WorstRecoveryGcds = group.Max(cell => cell.RecoveryGcds),
                Unrecovered = group.Count(cell => cell.RecoveryGcds < 0),
                ReopenedBurst = group.Sum(cell => cell.ReopenedBurst),
                GatePassed = group.All(cell => cell.Passed),
                FailedCells = group.Where(cell => cell.Failed).Select(cell => cell.Coordinate).ToArray(),
            });
        }

        return summaries;
    }

    // markdown 的数字：可算的比值 / 威力保留 3~4 位，无法计算（基线 <= 0）写 n/a。
    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Format(double? value) =>
        value is { } number ? number.ToString("0.####", CultureInfo.InvariantCulture) : "n/a";
}
