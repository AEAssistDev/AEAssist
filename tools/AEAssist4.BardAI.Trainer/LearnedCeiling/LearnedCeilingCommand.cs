using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval learned-ceiling`（P0.5 天花板）：读 artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl，对每份参考 parse
/// 做结构性状态上的 CRN 续跑 regret 评估，写 <see cref="DefaultReportPath"/>。
/// 参数：`--sets=`（默认三集）、`--limit=`（每集前 N 条，0 = 全部）、`--out=`（报告路径）。
/// 退出码：没有可评估的 parse → 2；否则 0。
/// </summary>
internal static class LearnedCeilingCommand
{
    /// <summary>默认报告路径（artifacts 已 gitignore）。</summary>
    public const string DefaultReportPath = "artifacts/reports/learned-ceiling/ceiling.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var outPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var parses = new List<LearnedCeilingParseResult>();
        for (var setIndex = 0; setIndex < options.Sets.Count; setIndex++)
        {
            var setName = options.Sets[setIndex];
            var sequencesPath = Path.Combine(dataRoot, setName, FflogsSequenceImporter.SequencesFileName);
            if (!File.Exists(sequencesPath))
            {
                throw new InvalidDataException(
                    $"Reference sequence file not found for set '{setName}': {RepositoryPath.Display(sequencesPath)}");
            }

            var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(sequencesPath));
            sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
            if (options.Limit > 0 && sequences.Count > options.Limit)
                sequences.RemoveRange(options.Limit, sequences.Count - options.Limit);

            foreach (var parse in sequences)
                parses.Add(LearnedCeilingParseEvaluator.Evaluate(parse, setName, setIndex));
        }

        if (parses.Count == 0)
            return 2;

        var report = LearnedCeilingAggregator.Build(parses, LearnedCeilingParseEvaluator.DefaultBaseSeed, options.Sets);
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"learned-ceiling parses={report.Parses} states={report.States} regretSumPct={report.RegretSumPct:0.####}% "
            + $"medianRelPct={report.PerStateRelativePct.Median:0.####}% p90RelPct={report.PerStateRelativePct.P90:0.####}% "
            + $"verdict={(report.RegretSumPct < LearnedCeilingAggregator.ThresholdPct ? "route-stop-suggested" : "above-threshold")} "
            + $"out={RepositoryPath.Display(outPath)}"));
        return 0;
    }
}
