using System.Diagnostics;
using System.Globalization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval p2-labels`（P2-b 反事实标签数据集）：对每集每份 parse 采样切点，做 CRN 续跑与括号判定，
/// 每集写一份 JSONL 到 `--out`（默认 <see cref="DefaultOutputDirectory"/>，文件名 <c>&lt;set&gt;-&lt;seed&gt;.jsonl</c>）。
/// 参数：`--sets=`（默认三集）、`--limit=`（每集前 N 条）、`--out=`、`--states-per-parse=N`（默认 300）、`--seeds=M`（默认 8）。
/// 退出码：参数错误 / 没有可评估的 parse → 2；否则 0。
/// 分发放在 <see cref="CliOptions.Parse"/> 之前（`--seeds` 与 CliOptions 冲突，见 <see cref="LearnedLabelArgs"/>）。
/// </summary>
internal static class LearnedLabelCommand
{
    /// <summary>默认输出目录（artifacts 已 gitignore）。</summary>
    public const string DefaultOutputDirectory = "artifacts/reports/p2-labels";

    // setIndex 必须与"默认集顺序"对齐，这样只跑子集时 CRN 种子不会因下标移位而变化。
    private static readonly string[] CanonicalSets = ["reference", "reference-101", "reference-102"];

    /// <summary>入口（args[0] = "eval"，args[1] = "p2-labels"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        LearnedLabelArgs labelArgs;
        CliOptions options;
        try
        {
            labelArgs = LearnedLabelArgs.Split(args);
            options = CliOptions.Parse(labelArgs.Remaining);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        // 标签需要世界，同 learned-ceiling：先过机制 profile 门。
        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var outDirectory = RepositoryPath.Resolve(options.OutputPath, DefaultOutputDirectory);
        Directory.CreateDirectory(outDirectory);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var totalKept = 0;
        var totalDiscarded = 0;
        var totalRows = 0;
        var clock = Stopwatch.StartNew();
        foreach (var setName in options.Sets)
        {
            var setIndex = Array.IndexOf(CanonicalSets, setName);
            if (setIndex < 0)
                throw new ArgumentException($"unknown set '{setName}' (expected one of {string.Join(',', CanonicalSets)}).");

            var sequencesPath = Path.Combine(dataRoot, setName, FflogsSequenceImporter.SequencesFileName);
            if (!File.Exists(sequencesPath))
                throw new InvalidDataException($"Reference sequence file not found for set '{setName}': {RepositoryPath.Display(sequencesPath)}");

            var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(sequencesPath));
            sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
            if (options.Limit > 0 && sequences.Count > options.Limit)
                sequences.RemoveRange(options.Limit, sequences.Count - options.Limit);

            var rows = new List<LearnedLabelRow>();
            foreach (var parse in sequences)
                rows.AddRange(LearnedLabelEvaluator.Evaluate(parse, setName, setIndex, labelArgs.StatesPerParse, labelArgs.Seeds));

            var path = Path.Combine(outDirectory, LearnedLabelDataset.FileName(setName, LearnedLabelConstants.BaseSeed));
            LearnedLabelDataset.Write(path, rows);

            var kept = rows.Count(row => row.Bracket == LearnedLabelBracketStatus.Kept);
            totalKept += kept;
            totalDiscarded += rows.Count - kept;
            totalRows += rows.Count;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"p2-labels set={setName} parses={sequences.Count} rows={rows.Count} kept={kept} "
                + $"bracketDisagree={rows.Count - kept} out={RepositoryPath.Display(path)}"));
        }

        if (totalRows == 0)
            return 2;

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"p2-labels total rows={totalRows} kept={totalKept} bracketDisagree={totalDiscarded} "
            + $"statesPerParse={labelArgs.StatesPerParse} seeds={labelArgs.Seeds} elapsedSec={clock.Elapsed.TotalSeconds:0.#}"));
        return 0;
    }
}
