using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval r-read`（P0-① R 读数）：对参考集每份 parse 做 `DirectWorldReplay`（FightSchedule.Free）重放，
/// 在每个爆发窗起点读资源、IJ 读剩余与覆盖浪费、oGCD 读距溢出/距窗口，落盘人类参考分布。
/// 只读 `artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl`，不改源数据；输出 `artifacts/reports/r-read/&lt;set&gt;.json`。
/// 参数：`--sets=`（默认三集）、`--limit=`（每集前 N 条，0 = 全部）、`--out=`（报告目录，默认 artifacts/reports/r-read）。
/// 退出码：任何集 measured = 0 → 2；否则 0。
/// </summary>
internal static class RReadCommand
{
    /// <summary>默认数据根（只读）。</summary>
    public const string DefaultDataRoot = "artifacts/fflogs";

    /// <summary>默认报告目录。</summary>
    public const string DefaultReportDirectory = "artifacts/reports/r-read";

    // 报告口径说明（写入每个集合报告，便于读者知道数字怎么来的）。
    private const string MethodText =
        "DirectWorldReplay (FightSchedule.Free, stepMs=10, gcd=median parse GCD, dotPhaseMs=0, statusTimeline on); "
        + "burst window = maximal overlap of RagingStrikes(125) ∧ BattleVoice(141) ∧ RadiantFinale(2964) on player 1; "
        + "window-start readings = first replayed row inside the window; "
        + "overflow-loss = Σ over windows of Bloodletter at-cap time in the 30 s before window start; "
        + "IJ waste = overwritten Caustic + Stormbite remaining (cap 45 s); "
        + "oGCD overflow-to-window ratio via LearnedOverflowFeature.OverflowToWindowRatio.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var reportDirectory = RepositoryPath.Resolve(options.OutputPath, DefaultReportDirectory);
        Directory.CreateDirectory(reportDirectory);

        var exitCode = 0;
        foreach (var setName in options.Sets)
        {
            var report = RunSet(setName, RepositoryPath.Resolve(DefaultDataRoot), options.Limit);
            var path = Path.Combine(reportDirectory, setName + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, JsonOptions));
            PrintSet(report, path);
            if (report.Measured == 0)
                exitCode = 2;
        }

        return exitCode;
    }

    // 一个集：按 rank 升序取前 limit 条，逐条重放并出行，再折成汇总。
    private static RReadSetReport RunSet(string setName, string dataRoot, int limit)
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

        var lines = new List<RReadParseLine>(sequences.Count);
        foreach (var sequence in sequences)
        {
            var line = RReadParseRunner.Run(sequence);
            lines.Add(line);
        }

        return new RReadSetReport
        {
            Set = setName,
            Source = RepositoryPath.Display(sequencesPath),
            Method = MethodText,
            Parses = total,
            Measured = lines.Count,
            Summary = RReadSetSummarizer.Summarize(lines),
            Lines = lines,
        };
    }

    private static void PrintSet(RReadSetReport report, string path)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"r-read set={report.Set} parses={report.Parses} measured={report.Measured} out={RepositoryPath.Display(path)}"));
        foreach (var metric in report.Summary)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {metric.Name} n={metric.N} missing={metric.Missing} median={Number(metric.Median)} "
                + $"p25={Number(metric.P25)} p75={Number(metric.P75)} unit={metric.Unit}"));
        }
    }

    private static string Number(double? value) =>
        value is { } v ? v.ToString("0.###", CultureInfo.InvariantCulture) : "n/a";
}
