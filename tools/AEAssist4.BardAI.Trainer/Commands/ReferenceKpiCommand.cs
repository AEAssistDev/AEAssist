using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi-reference`：**参考侧**（FFLogs top parse）的五原则 KPI。三条硬约束：
///   1. 与 `eval kpi` 共用同一个 <see cref="BardKpiCalculator.Calculate"/> 与同一个
///      <see cref="BardKpiInput"/> 形状——这里只负责把 v2 事件 + 重放铺成那个形状；
///   2. 不建世界（没有 <see cref="TrainingWorld"/> / <see cref="BardEpisodeRunner"/> / KPI 采样器，
///      也不读 `Output/`），事实只来自 `artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl` 与 v2 缓存；
///   3. 拿不到输入就跳过并逐条报出原因（**不补 0**、不静默少算）：控制台上每份一行，汇总 JSON 里逐条列。
///
/// 输出：每份 parse 一份 <c>&lt;root&gt;/&lt;set&gt;/kpi-&lt;code&gt;-f&lt;fight&gt;.json</c>
/// （<see cref="BardKpiJson"/>，tag = `a5-&lt;set&gt;`）+ 一份汇总（<see cref="BardReferenceKpiSummary"/>）。
/// 退出码：任何集 measured = 0 → 2；`--require-full` 且有缺失 → 1；否则 0。
/// </summary>
internal static class ReferenceKpiCommand
{
    /// <summary>`--out` 的默认值：v2 缓存的数据根，同时也是逐份报告的落盘根。</summary>
    public const string DefaultDataRoot = "artifacts/fflogs";

    /// <summary>`--json` 的默认值：汇总文件（A6 吃这一份）。</summary>
    public const string DefaultJsonPath = "artifacts/reports/kpi/reference-summary.json";

    /// <summary>逐份报告 JSON 的 tag 前缀（后面接集名，标明这是参考侧）。</summary>
    public const string TagPrefix = "a5-";

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // 这两条与 `eval kpi` 同口径：手写臂没有参考侧输入（参考侧来自日志，不来自策略），
        // `--fail-below` 是 `eval` 的分数门（KPI 的门在 A7）。静默接受会让人以为它们生效了。
        if (string.Equals(options.RotationName, "handwritten", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "eval kpi-reference reads the reference set from FFLogs; --rotation=handwritten has no reference input.");
        }

        if (options.FailBelow is not null)
            throw new ArgumentException("--fail-below is not supported by eval kpi-reference (gates arrive with A7).");

        var dataRoot = ResolvePath(options.OutputPath, DefaultDataRoot);
        var jsonPath = ResolvePath(options.JsonPath, DefaultJsonPath);

        var sets = new List<BardReferenceKpiSetSummary>(options.Sets.Count);
        string? formulaHash = null;
        for (var index = 0; index < options.Sets.Count; index++)
        {
            var set = RunSet(options.Sets[index], dataRoot, options.Limit, ref formulaHash);
            sets.Add(set);
            PrintSetSummary(set, formulaHash);
        }

        var summary = new BardReferenceKpiSummary
        {
            FormulaHash = formulaHash ?? string.Empty,
            Sets = sets,
        };
        var directory = Path.GetDirectoryName(jsonPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(jsonPath, summary.ToJson());
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"kpi-reference-summary={Display(jsonPath)} formulaHash={ShortHash(formulaHash)}"));

        for (var index = 0; index < sets.Count; index++)
        {
            if (sets[index].Measured != 0)
                continue;
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"kpi-reference: set={sets[index].Name} measured=0 (nothing to compare)"));
            return 2;
        }

        if (options.RequireFull)
        {
            var missing = 0;
            for (var index = 0; index < sets.Count; index++)
                missing += sets[index].Missing;
            if (missing > 0)
            {
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"kpi-reference: {missing} parse(s) were skipped and --require-full was given"));
                return 1;
            }
        }

        return 0;
    }

    // 一个集：按 rank 升序逐条定位 → 读事实 → 出报告 → 落盘 → 打一行；跳过的逐条记原因。
    private static BardReferenceKpiSetSummary RunSet(
        string setName,
        string dataRoot,
        int limit,
        ref string? formulaHash)
    {
        var sequencesPath = Path.Combine(dataRoot, setName, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(sequencesPath))
        {
            throw new InvalidDataException(
                $"Reference sequence file not found for set '{setName}': {Display(sequencesPath)}");
        }

        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(sequencesPath));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        var total = sequences.Count;
        if (limit > 0 && sequences.Count > limit)
            sequences.RemoveRange(limit, sequences.Count - limit);

        var reports = new List<BardKpiReport>(sequences.Count);
        var skipped = new List<BardReferenceKpiSkippedParse>();
        for (var index = 0; index < sequences.Count; index++)
        {
            var sequence = sequences[index];
            var match = BardReferenceKpiDatasetLocator.Locate(dataRoot, sequence, out var locateReason);
            if (match is null)
            {
                skipped.Add(SkipRow(sequence, locateReason!));
                PrintSkipped(setName, sequence, locateReason!);
                continue;
            }

            // 身份读数进报告：哪份缓存、命中率多少、诗人 actor 从哪来，都是"这个数从哪来"的一部分。
            var identity = string.Create(
                CultureInfo.InvariantCulture,
                $"cache={match.Label} identityHitRate={match.HitRate:0.####} rows={match.Matched}/{match.Expected} "
                + $"bardActorId={match.BardActorId} pickedFrom={match.PickedFrom}");
            var facts = BardReferenceKpiFactReader.Read(match.Dataset, sequence, identity);
            if (!facts.IsMeasured)
            {
                skipped.Add(SkipRow(sequence, facts.SkippedReason!));
                PrintSkipped(setName, sequence, facts.SkippedReason!);
                continue;
            }

            var input = BardReferenceKpiInputBuilder.Build(facts, out var droppedCasts);
            if (droppedCasts > 0)
            {
                // 重放丢发会让一整段停在满层、凭空记出空转——正常必须是 0，非 0 就不许静默。
                var note = string.Create(
                    CultureInfo.InvariantCulture,
                    $"castReplayDropped={droppedCasts} (a cast arrived with 0 charges; replay re-armed it)");
                facts.AddReading(new FflogsV2Reading("cast-replay", note, FflogsV2Evidence.Derived));
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"kpi-reference: {sequence.ReportId} f{sequence.FightId} droppedCasts={droppedCasts}"));
            }

            var report = BardKpiCalculator.Calculate(input);
            if (formulaHash is null)
            {
                formulaHash = report.FormulaHash;
            }
            else if (!string.Equals(formulaHash, report.FormulaHash, StringComparison.Ordinal))
            {
                // 两侧 / 逐份之间公式面哈希不一致 = 装配 bug（指标集合或方向漂了），不许静默取其一。
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"formula hash mismatch at {sequence.ReportId} f{sequence.FightId}: "
                    + $"{report.FormulaHash} != {formulaHash} (assembly bug)"));
            }

            WriteReport(dataRoot, setName, sequence, report);
            reports.Add(report);
            // `abc-uptime` 在参考侧被掩码，但控制台那一行仍要显示它算出来的值（诊断用）：
            // 用同一份事实再算一遍"不装掩码"的报告，只取这一个数。
            var abcText = Number(report.Metric("abc-uptime"));
            if (report.Metric("abc-uptime") is { Status: not BardKpiStatus.Measured })
                abcText = Number(BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(facts, maskMetrics: false, out _)).Metric("abc-uptime"));
            PrintMeasured(setName, sequence, report, abcText, match);
        }

        return BardReferenceKpiSetSummary.From(setName, total, sequences.Count, reports, skipped);
    }

    private static BardReferenceKpiSkippedParse SkipRow(FflogsReferenceSequence sequence, string reason) => new()
    {
        Rank = sequence.Rank,
        Report = sequence.ReportId,
        Fight = sequence.FightId,
        Reason = reason,
    };

    private static void WriteReport(
        string dataRoot,
        string setName,
        FflogsReferenceSequence sequence,
        BardKpiReport report)
    {
        var directory = Path.Combine(dataRoot, setName);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(
            directory,
            string.Create(
                CultureInfo.InvariantCulture,
                $"kpi-{sequence.ReportId}-f{sequence.FightId}.json"));
        File.WriteAllText(path, BardKpiJson.Build([report], TagPrefix + setName));
    }

    private static void PrintMeasured(
        string setName,
        FflogsReferenceSequence sequence,
        BardKpiReport report,
        string abc,
        BardReferenceKpiDatasetLocator.Match match)
    {
        var idle = Number(report.Metric("idle-free"));
        // 身份也进这一行：哪份缓存、命中率、采信的诗人 actor（readings 只在内存里，A3 的可追性靠这一行）。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"set={setName} rank={sequence.Rank} report={sequence.ReportId} f={sequence.FightId} "
            + $"status=measured frames={report.FrameCount} abc={abc} idle-free={idle} windows={report.Windows.Count} "
            + $"cache={match.Label} hitRate={match.HitRate:0.####} bard={match.BardActorId}/{match.PickedFrom}"));
    }

    private static void PrintSkipped(string setName, FflogsReferenceSequence sequence, string reason)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"set={setName} rank={sequence.Rank} report={sequence.ReportId} f={sequence.FightId} "
            + $"status=skipped reason={reason}"));
    }

    private static void PrintSetSummary(BardReferenceKpiSetSummary set, string? formulaHash)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"set={set.Name} parses={set.Parses} considered={set.Considered} measured={set.Measured} "
            + $"missing={set.Missing} formulaHash={ShortHash(formulaHash)}"));
    }

    private static string Number(BardKpiMetric? metric) =>
        metric is { Status: BardKpiStatus.Measured, Value: { } value }
            ? value.ToString("0.####", CultureInfo.InvariantCulture)
            : "n/a";

    private static string ShortHash(string? hash) =>
        string.IsNullOrEmpty(hash) ? "none" : hash[..Math.Min(12, hash.Length)];

    // 相对路径按仓库根解析（与 `RepositoryRoot.Find` 的其它消费者同一条规则）。
    private static string ResolvePath(string? path, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(path) ? fallback : path;
        return Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(RepositoryRoot.Find(), value));
    }

    // 打给人看的路径：能表示成仓库内相对路径就用它，否则只留文件名（不把绝对路径写进产物 / 日志）。
    private static string Display(string path)
    {
        var root = RepositoryRoot.Find();
        var relative = Path.GetRelativePath(root, path);
        if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            return relative.Replace('\\', '/');
        return Path.GetFileName(path);
    }
}
