using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval prefix-cost`（P0-④ 方案 b）：对参考集每份 parse 做三类测量——
/// (1) 整条一次重放耗时；(2) 在 <see cref="PrefixReplay.DefaultCutsPerParse"/> 个切点上，从零重放到切点的前缀耗时；
/// (3) 同一前缀跑两次的逐位一致性，以及前缀与整条重放在切点之前历史的逐位一致性。
/// 写 `artifacts/reports/state-injection/prefix-replay-cost.json`。只读 `artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl`。
/// 参数：`--sets=`（默认三集）、`--limit=`（每集前 N 条，0 = 全部）、`--out=`（报告文件路径）。
/// 退出码：任何逐位不一致 → 1；无 parse 可测 → 2；否则 0。
/// </summary>
internal static class PrefixCostCommand
{
    /// <summary>默认数据根（只读）。</summary>
    public const string DefaultDataRoot = "artifacts/fflogs";

    /// <summary>默认报告文件（artifacts 已 gitignore，不入库）。</summary>
    public const string DefaultReportPath = "artifacts/reports/state-injection/prefix-replay-cost.json";

    /// <summary>估算用的采样点数 K（plan §5：每轮 5000 状态）。</summary>
    public const int SamplePoints = 5_000;

    /// <summary>并行核数假设（plan §5：20 核）。</summary>
    public const int AssumedCores = 20;

    private const string MethodText =
        "DirectWorldReplay (FightSchedule.Free, stepMs=10, gcd=median parse GCD, dotPhaseMs=0, statusTimeline on, "
        + "ReplayStateProbe on). Cut points = PrefixReplay.CutIndices(parse, 10) over executable gcd/ogcd rows. "
        + "prefix = Truncate(parse, cutIndex) replayed from t=0. "
        + "sameRunMismatch: the same prefix is replayed twice and compared field by field (rows, totalDamageDealt, damageLog, statusTimeline, attempts, queuedFires). "
        + "prefixOfFullMismatch: prefix vs full replay compared on rows, damageLog and statusTimeline at AtMs <= cutMs. "
        + "Estimate = K * mean(prefix ms) with K=5000; 20-core figure = single-core / 20.";

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var outPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);

        var sets = new List<PrefixCostSet>();
        foreach (var setName in options.Sets)
            sets.Add(RunSet(setName, RepositoryPath.Resolve(DefaultDataRoot), options.Limit));

        var allCuts = sets.SelectMany(set => set.Lines).SelectMany(parse => parse.Cuts).ToList();
        var measured = sets.Sum(set => set.Measured);
        var sameRun = allCuts.Count(cut => cut.SameRunMismatch is not null);
        var prefixOfFull = allCuts.Count(cut => cut.PrefixOfFullMismatch is not null);
        var prefixMs = allCuts.Select(cut => cut.PrefixMs).ToList();
        var meanPrefix = prefixMs.Count == 0 ? 0d : prefixMs.Average();
        var report = new PrefixCostReport
        {
            Method = MethodText,
            SamplePoints = SamplePoints,
            CutsPerParse = PrefixReplay.DefaultCutsPerParse,
            Measured = measured,
            SameRunMismatches = sameRun,
            PrefixOfFullMismatches = prefixOfFull,
            MedianPrefixMs = Median(prefixMs),
            MeanPrefixMs = meanPrefix,
            EstimatedSecondsForSamplePoints = SamplePoints * meanPrefix / 1_000d,
            EstimatedSecondsOn20Cores = SamplePoints * meanPrefix / 1_000d / AssumedCores,
            Sets = sets,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, PrefixCostReport.JsonOptions));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"prefix-cost measured={measured} cuts={allCuts.Count} sameRunMismatch={sameRun} prefixOfFullMismatch={prefixOfFull} "
            + $"medianPrefixMs={report.MedianPrefixMs:0.#} meanPrefixMs={report.MeanPrefixMs:0.#} "
            + $"estK={report.EstimatedSecondsForSamplePoints:0.#}s est20core={report.EstimatedSecondsOn20Cores:0.#}s out={RepositoryPath.Display(outPath)}"));

        if (measured == 0)
            return 2;
        return sameRun + prefixOfFull > 0 ? 1 : 0;
    }

    // 一个集：按 rank 升序取前 limit 条，逐条测量。
    private static PrefixCostSet RunSet(string setName, string dataRoot, int limit)
    {
        var sequencesPath = Path.Combine(dataRoot, setName, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(sequencesPath))
        {
            throw new InvalidDataException(
                $"Reference sequence file not found for set '{setName}': {RepositoryPath.Display(sequencesPath)}");
        }

        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(sequencesPath));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        var total = sequences.Count;
        if (limit > 0 && sequences.Count > limit)
            sequences.RemoveRange(limit, sequences.Count - limit);

        var lines = new List<PrefixCostParse>(sequences.Count);
        foreach (var parse in sequences)
            lines.Add(MeasureParse(parse));

        var cuts = lines.SelectMany(line => line.Cuts).ToList();
        var prefixMs = cuts.Select(cut => cut.PrefixMs).ToList();
        var meanPrefix = prefixMs.Count == 0 ? 0d : prefixMs.Average();
        return new PrefixCostSet
        {
            Set = setName,
            Source = RepositoryPath.Display(sequencesPath),
            Parses = total,
            Measured = lines.Count,
            CutCount = cuts.Count,
            MedianPrefixMs = Median(prefixMs),
            MeanPrefixMs = meanPrefix,
            MedianFullMs = Median(lines.Select(line => line.FullMs).ToList()),
            EstimatedSecondsForSamplePoints = SamplePoints * meanPrefix / 1_000d,
            SameRunMismatches = cuts.Count(cut => cut.SameRunMismatch is not null),
            PrefixOfFullMismatches = cuts.Count(cut => cut.PrefixOfFullMismatch is not null),
            Lines = lines,
        };
    }

    // 一份 parse：整条重放 + 每个切点的前缀重放、两次同前缀比对、前缀对整条的历史比对。
    private static PrefixCostParse MeasureParse(FflogsReferenceSequence parse)
    {
        var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
        var fullClock = Stopwatch.StartNew();
        var full = PrefixReplayRun.Execute(parse, gcd);
        fullClock.Stop();

        var sorted = PrefixReplay.SortedRows(parse);
        var cuts = new List<PrefixCostCut>();
        foreach (var index in PrefixReplay.CutIndices(parse, PrefixReplay.DefaultCutsPerParse))
        {
            var prefixParse = PrefixReplay.Truncate(parse, index);
            var cutMs = sorted[index].T;

            var first = Stopwatch.StartNew();
            var firstRun = PrefixReplayRun.Execute(prefixParse, gcd);
            first.Stop();
            var secondRun = PrefixReplayRun.Execute(prefixParse, gcd);

            cuts.Add(new PrefixCostCut
            {
                CutIndex = index,
                CutMs = cutMs,
                ReplayedRows = prefixParse.Actions.Count,
                PrefixMs = first.Elapsed.TotalMilliseconds,
                SameRunMismatch = PrefixReplayIdentity.FirstMismatch(firstRun, secondRun),
                PrefixOfFullMismatch = PrefixReplayIdentity.PrefixMismatch(firstRun, full, cutMs),
            });
        }

        return new PrefixCostParse
        {
            Rank = parse.Rank,
            ReportId = parse.ReportId,
            FightId = parse.FightId,
            DurationMs = parse.DurationMs,
            GcdMs = gcd,
            FullMs = fullClock.Elapsed.TotalMilliseconds,
            Cuts = cuts,
        };
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return 0d;
        var sorted = values.OrderBy(value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2d;
    }
}
