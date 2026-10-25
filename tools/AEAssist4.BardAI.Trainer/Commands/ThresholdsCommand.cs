using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi-thresholds`（A6）：把参考侧汇总（`brd-kpi-reference-summary` version 2）落成相对门槛
/// JSON（`brd-thresholds-v1`），并镜像一份进 git 的 `config/thresholds-&lt;version&gt;.json` 供 A7 的 CI 只读。
///
/// 不建世界、不碰机制 profile（分发点在 `TrainingWorld.Configure` 之前，与 `eval kpi-reference` 同一条）。
/// 参数 / 输入坏一律抛 <see cref="ArgumentException"/> / <see cref="InvalidDataException"/>（`Program` 映射为退出码 2）：
/// `--summary` / `--version` / `--generated-on` 必填，`--generated-on` 不读墙钟。
/// `--against` 只打控制台、不落新 schema：旧汇总（v2 有逐份值）→ 两样本 bootstrap；旧 v1 汇总或旧 thresholds
/// （只有聚合）→ 只报点差并标 `no-samples`。
/// </summary>
internal static class ThresholdsCommand
{
    /// <summary>`--out` 的默认目录（gitignored 的工作副本）。</summary>
    public const string DefaultOutputDirectory = "artifacts/reports/kpi";

    /// <summary>`--config-out` 的默认目录（进 git 的那一份）。</summary>
    public const string DefaultConfigDirectory = "config";

    private static readonly JsonSerializerOptions SummaryReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // 与 `eval kpi` / `eval kpi-reference` 同口径：门在 A7，这里收下只会让人以为门生效了。
        if (options.FailBelow is not null)
        {
            throw new ArgumentException(
                "--fail-below is not supported by eval kpi-thresholds (gating arrives with A7).");
        }

        if (string.IsNullOrWhiteSpace(options.SummaryPath))
        {
            throw new ArgumentException(
                "--summary=<path> is required by eval kpi-thresholds (a brd-kpi-reference-summary JSON).");
        }

        var version = RequireVersion(options.ThresholdVersion);
        var generatedOn = RequireGeneratedOn(options.GeneratedOn);
        var summary = LoadSummary(Resolve(options.SummaryPath));
        var thresholds = BardThresholdsCalculator.Calculate(
            summary,
            version,
            generatedOn,
            options.SetsSpecified ? options.Sets : null,
            options.FightMap);
        // `--against` 先读、先解析、先定分支：坏文件不该在报错前先写出两份产物。
        var against = options.AgainstPath is null ? null : LoadAgainst(Resolve(options.AgainstPath));
        var json = thresholds.ToJson();

        var outPath = Resolve(options.OutputPath, $"{DefaultOutputDirectory}/thresholds-{version}.json");
        var configPath = Resolve(options.ConfigOutPath, $"{DefaultConfigDirectory}/thresholds-{version}.json");
        WriteJson(outPath, json);
        WriteJson(configPath, json);

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"thresholds={Display(outPath)}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"thresholds-config={Display(configPath)}"));
        for (var index = 0; index < thresholds.Fights.Count; index++)
            PrintFight(thresholds.Fights[index]);

        if (against is not null)
            PrintAgainst(against, thresholds, summary);

        return 0;
    }

    // `--version`：只做文件名与 JSON 字段，不收路径分隔符 / 空白（坏值会让落盘跑到别的目录）。
    private static string RequireVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("--version=<game version, e.g. 7.5> is required by eval kpi-thresholds.");
        var version = value.Trim();
        for (var index = 0; index < version.Length; index++)
        {
            var character = version[index];
            var allowed = char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-';
            if (!allowed)
            {
                throw new ArgumentException(
                    $"--version '{version}' may only contain letters, digits, '.', '_' and '-'.");
            }
        }

        return version;
    }

    // `--generated-on`：严格 `YYYY-MM-DD`，只原样落盘——不读墙钟，否则两跑不逐字节相同。
    private static string RequireGeneratedOn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "--generated-on=YYYY-MM-DD is required by eval kpi-thresholds (it is never read from the clock).");
        }

        var generatedOn = value.Trim();
        if (!DateTime.TryParseExact(
                generatedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new ArgumentException($"--generated-on '{generatedOn}' must be written as YYYY-MM-DD.");
        }

        return generatedOn;
    }

    private static BardReferenceKpiSummary LoadSummary(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"summary file not found: {Display(path)}.");
        var text = File.ReadAllText(path);
        try
        {
            return JsonSerializer.Deserialize<BardReferenceKpiSummary>(text, SummaryReadOptions)
                ?? throw new InvalidDataException($"summary file is empty or not an object: {Display(path)}.");
        }
        catch (JsonException exception)
        {
            // 坏 JSON / 缺 required 字段 / 类型不符都是用户输入错：退出码 2，不把栈打出来。
            throw new InvalidDataException($"summary file is not a valid JSON document: {Display(path)}.", exception);
        }
    }

    private static void WriteJson(string path, string json)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, json);
    }

    private static void PrintFight(BardThresholdsFight fight)
    {
        var measured = 0;
        var insufficient = 0;
        var masked = 0;
        var notApplicable = 0;
        var reportOnly = 0;
        for (var index = 0; index < fight.Metrics.Count; index++)
        {
            switch (fight.Metrics[index].Status)
            {
                case BardThresholds.MeasuredStatus: measured++; break;
                case BardThresholds.InsufficientSamplesStatus: insufficient++; break;
                case BardThresholds.MaskedStatus: masked++; break;
                case BardThresholds.NotApplicableStatus: notApplicable++; break;
                default: reportOnly++; break;
            }
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"fight={fight.Fight} set={fight.Set} samples={fight.Samples} status={fight.Status} "
            + $"metrics-measured={measured} insufficient-samples={insufficient} masked={masked} "
            + $"not-applicable={notApplicable} report-only={reportOnly} perAction={fight.PerAction.Count}"));
    }

    /// <summary>
    /// `--against` 的读入结果：解析与分支判定在落盘**之前**完成；坏文件抛
    /// <see cref="InvalidDataException"/>（Program 映射为退出码 2），不会先写出两份产物。
    /// </summary>
    internal sealed class AgainstInput
    {
        /// <summary>文件路径（打印用）。</summary>
        public required string Path { get; init; }

        /// <summary>文件里读到的 schema。</summary>
        public required string Schema { get; init; }

        /// <summary>`two-sample` / `no-samples`。</summary>
        public required string Mode { get; init; }

        /// <summary>旧参考侧汇总（schema = brd-kpi-reference-summary 时非 null）。</summary>
        public BardReferenceKpiSummary? OldSummary { get; init; }

        /// <summary>旧门槛（schema = brd-thresholds-v1 时非 null）。</summary>
        public BardThresholds? OldThresholds { get; init; }
    }

    // `--against`：只打控制台。先读文件、先看 schema 定分支，数字不进新门槛 JSON。
    internal static AgainstInput LoadAgainst(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"--against file not found: {Display(path)}.");
        var text = File.ReadAllText(path);
        var schema = ReadSchema(text, "--against", path) ?? string.Empty;

        if (string.Equals(schema, BardReferenceKpiSummary.SchemaName, StringComparison.Ordinal))
        {
            BardReferenceKpiSummary old;
            try
            {
                old = JsonSerializer.Deserialize<BardReferenceKpiSummary>(text, SummaryReadOptions)
                    ?? throw new InvalidDataException($"--against file is empty or not an object: {Display(path)}.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"--against summary is not a valid JSON document: {Display(path)}.", exception);
            }

            var mode = old.Version >= BardReferenceKpiSummary.SchemaVersion ? "two-sample" : "no-samples";
            return new AgainstInput { Path = path, Schema = schema, Mode = mode, OldSummary = old };
        }

        if (string.Equals(schema, BardThresholds.SchemaName, StringComparison.Ordinal))
        {
            BardThresholds old;
            try
            {
                old = BardThresholds.FromJson(text);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"--against thresholds file is not a valid JSON document: {Display(path)}.", exception);
            }

            return new AgainstInput { Path = path, Schema = schema, Mode = "no-samples", OldThresholds = old };
        }

        throw new ArgumentException(
            $"--against schema '{schema}' is neither '{BardReferenceKpiSummary.SchemaName}' "
            + $"nor '{BardThresholds.SchemaName}'.");
    }

    // 读顶层 schema：坏 JSON / 非对象根 / schema 非字符串都包成 InvalidDataException（带文件路径）。
    private static string? ReadSchema(string text, string label, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{label} file is not a JSON object: {Display(path)}.");
            if (!document.RootElement.TryGetProperty("schema", out var element))
                return null;
            if (element.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"{label} file has a non-string schema: {Display(path)}.");
            return element.GetString();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{label} file is not valid JSON: {Display(path)}.", exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException($"{label} file is not a JSON object: {Display(path)}.", exception);
        }
    }

    private static void PrintAgainst(AgainstInput against, BardThresholds thresholds, BardReferenceKpiSummary summary)
    {
        if (against.OldSummary is not null)
            CompareAgainstSummary(against, thresholds, summary);
        else
            CompareAgainstThresholds(against, thresholds);
    }

    // 旧汇总分支：v2（有逐份值）走两样本 bootstrap；v1 只有聚合 → 点差 + no-samples。
    private static void CompareAgainstSummary(
        AgainstInput against,
        BardThresholds thresholds,
        BardReferenceKpiSummary summary)
    {
        var old = against.OldSummary!;
        var mode = against.Mode;
        var header = string.Create(
            CultureInfo.InvariantCulture,
            $"against={Display(against.Path)} schema={BardReferenceKpiSummary.SchemaName} mode={mode}");
        Console.WriteLine(mode == "no-samples"
            ? header + " (the old summary carries no per-parse values)"
            : header);

        var printed = 0;
        var skipped = 0;
        for (var fightIndex = 0; fightIndex < thresholds.Fights.Count; fightIndex++)
        {
            var fight = thresholds.Fights[fightIndex];
            var oldSet = FindSet(old, fight.Set);
            var newSet = FindSet(summary, fight.Set);
            if (oldSet is null || newSet is null)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"  set={fight.Set} missing in one side; skipped"));
                skipped++;
                continue;
            }

            for (var index = 0; index < fight.Metrics.Count; index++)
            {
                var row = fight.Metrics[index];
                var oldMetric = FindMetric(oldSet, row.Id);
                var newMetric = FindMetric(newSet, row.Id);
                if (row.Status != BardThresholds.MeasuredStatus || row.R is null
                    || oldMetric is null || oldMetric.Mean is null || newMetric is null)
                {
                    skipped++;
                    continue;
                }

                var newValues = newMetric.Values;
                var oldValues = oldMetric.Values;
                var line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"  fight={fight.Fight} metric={row.Id} n={row.N}/{oldMetric.N} "
                    + $"r={Format(row.R)} old={Format(oldMetric.Mean)} diff={Format(RowDiff(row.R, oldMetric.Mean))}");
                if (mode == "two-sample" && newValues is { Count: > 0 } && oldValues is { Count: > 0 })
                {
                    var (low, high) = BardBootstrap.MeanDifferenceConfidenceInterval(
                        newValues, oldValues, BardBootstrap.SeedFor(fight.Fight + "|against|" + row.Id));
                    line += $" ci95=[{Format(Round(low))}..{Format(Round(high))}]";
                }
                else
                {
                    line += " ci95=n/a";
                }

                Console.WriteLine(line);
                printed++;
            }

            for (var index = 0; index < fight.PerAction.Count; index++)
            {
                var row = fight.PerAction[index];
                var oldAction = FindAction(oldSet, row.Metric, row.Action);
                var newAction = FindAction(newSet, row.Metric, row.Action);
                if (row.Status != BardThresholds.MeasuredStatus || row.R is null
                    || oldAction is null || oldAction.Mean is null || newAction is null)
                {
                    skipped++;
                    continue;
                }

                var newValues = newAction.Values;
                var oldValues = oldAction.Values;
                var line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"  fight={fight.Fight} action={row.Metric}/{row.Action} n={row.N}/{oldAction.N} "
                    + $"r={Format(row.R)} old={Format(oldAction.Mean)} "
                    + $"diff={Format(RowDiff(row.R, oldAction.Mean))}");
                if (mode == "two-sample" && newValues is { Count: > 0 } && oldValues is { Count: > 0 })
                {
                    var seed = BardBootstrap.SeedFor($"{fight.Fight}|against|{row.Metric}|{row.Action}");
                    var (low, high) = BardBootstrap.MeanDifferenceConfidenceInterval(newValues, oldValues, seed);
                    line += $" ci95=[{Format(Round(low))}..{Format(Round(high))}]";
                }
                else
                {
                    line += " ci95=n/a";
                }

                Console.WriteLine(line);
                printed++;
            }
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"against-rows={printed} skipped={skipped} mode={mode}"));
    }

    // 旧 thresholds 分支：只有聚合，点差 + no-samples。
    private static void CompareAgainstThresholds(AgainstInput against, BardThresholds thresholds)
    {
        var old = against.OldThresholds!;
        var header = string.Create(
            CultureInfo.InvariantCulture,
            $"against={Display(against.Path)} schema={BardThresholds.SchemaName} mode=no-samples");
        Console.WriteLine(header + " (thresholds JSON only carries aggregates)");
        var printed = 0;
        var skipped = 0;
        for (var fightIndex = 0; fightIndex < thresholds.Fights.Count; fightIndex++)
        {
            var fight = thresholds.Fights[fightIndex];
            var oldFight = FindFight(old, fight.Fight);
            if (oldFight is null)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"  fight={fight.Fight} missing in the old thresholds; skipped"));
                skipped++;
                continue;
            }

            for (var index = 0; index < fight.Metrics.Count; index++)
            {
                var row = fight.Metrics[index];
                var oldMetric = FindOldMetric(oldFight, row.Id);
                if (row.R is null || oldMetric?.R is null)
                {
                    skipped++;
                    continue;
                }

                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  fight={fight.Fight} metric={row.Id} n={row.N}/{oldMetric.N} "
                    + $"r={Format(row.R)} old={Format(oldMetric.R)} "
                    + $"diff={Format(RowDiff(row.R, oldMetric.R))} ci95=n/a"));
                printed++;
            }

            for (var index = 0; index < fight.PerAction.Count; index++)
            {
                var row = fight.PerAction[index];
                var oldAction = FindOldAction(oldFight, row.Metric, row.Action);
                if (row.R is null || oldAction?.R is null)
                {
                    skipped++;
                    continue;
                }

                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  fight={fight.Fight} action={row.Metric}/{row.Action} n={row.N}/{oldAction.N} "
                    + $"r={Format(row.R)} old={Format(oldAction.R)} "
                    + $"diff={Format(RowDiff(row.R, oldAction.R))} ci95=n/a"));
                printed++;
            }
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"against-rows={printed} skipped={skipped} mode=no-samples"));
    }

    private static BardReferenceKpiSetSummary? FindSet(BardReferenceKpiSummary summary, string name)
    {
        for (var index = 0; index < summary.Sets.Count; index++)
        {
            if (string.Equals(summary.Sets[index].Name, name, StringComparison.Ordinal))
                return summary.Sets[index];
        }

        return null;
    }

    private static BardReferenceKpiMetricSummary? FindMetric(BardReferenceKpiSetSummary set, string id)
    {
        for (var index = 0; index < set.Metrics.Count; index++)
        {
            if (string.Equals(set.Metrics[index].Id, id, StringComparison.Ordinal))
                return set.Metrics[index];
        }

        return null;
    }

    private static BardReferenceKpiActionSummary? FindAction(
        BardReferenceKpiSetSummary set, string metric, string action)
    {
        for (var index = 0; index < set.PerAction.Count; index++)
        {
            var row = set.PerAction[index];
            if (string.Equals(row.Metric, metric, StringComparison.Ordinal)
                && string.Equals(row.Action, action, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return null;
    }

    private static BardThresholdsFight? FindFight(BardThresholds thresholds, string fight)
    {
        for (var index = 0; index < thresholds.Fights.Count; index++)
        {
            if (string.Equals(thresholds.Fights[index].Fight, fight, StringComparison.Ordinal))
                return thresholds.Fights[index];
        }

        return null;
    }

    private static BardThresholdsMetric? FindOldMetric(BardThresholdsFight fight, string id)
    {
        for (var index = 0; index < fight.Metrics.Count; index++)
        {
            if (string.Equals(fight.Metrics[index].Id, id, StringComparison.Ordinal))
                return fight.Metrics[index];
        }

        return null;
    }

    private static BardThresholdsAction? FindOldAction(BardThresholdsFight fight, string metric, string action)
    {
        for (var index = 0; index < fight.PerAction.Count; index++)
        {
            var row = fight.PerAction[index];
            if (string.Equals(row.Metric, metric, StringComparison.Ordinal)
                && string.Equals(row.Action, action, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return null;
    }

    private static double RowDiff(double? left, double? right) =>
        Math.Round(left!.Value - right!.Value, 6);

    private static double Round(double value) => Math.Round(value, 6);

    private static string Format(double? value) =>
        value is { } number ? number.ToString("0.######", CultureInfo.InvariantCulture) : "n/a";

    // 相对路径按仓库根解析（与 `TrainingWorld` / `ReferenceKpiCommand` 同一条规则）。
    private static string Resolve(string path) => Path.IsPathRooted(path)
        ? Path.GetFullPath(path)
        : Path.GetFullPath(Path.Combine(RepositoryRoot.Find(), path));

    private static string Resolve(string? path, string fallback) =>
        Resolve(string.IsNullOrWhiteSpace(path) ? fallback : path);

    // 打给人看的路径：能表示成仓库内相对路径就用它（不把绝对路径写进产物 / 日志）。
    private static string Display(string path)
    {
        var root = RepositoryRoot.Find();
        var relative = Path.GetRelativePath(root, path);
        if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            return relative.Replace('\\', '/');
        return Path.GetFileName(path);
    }
}
