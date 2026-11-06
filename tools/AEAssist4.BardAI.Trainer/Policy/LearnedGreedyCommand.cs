using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// `eval greedy`（贪心基线，不训练）：对 --sets 指定的集（默认 reference,reference-101,reference-102）各取前 --copies 个副本
/// 跑闭环，口径同 P2-c；输出 JSON 报告。参数：--sets=a,b,c、--copies=N、--out=路径（其余交给 CliOptions，如 --allow-research）。
/// 退出码：参数错误 / 数据缺失 → 2；否则 0（读数写在报告里，不靠退出码判定达标）。
/// </summary>
internal static class LearnedGreedyCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/greedy-baseline/greedy-report.json";

    /// <summary>入口（args[0] = "eval"，args[1] = "greedy"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string[] sets;
        int copies;
        CliOptions options;
        try
        {
            var split = SplitArgs(args, out sets, out copies);
            options = CliOptions.Parse(split);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var outPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var summaries = new List<GreedySetSummary>();
        foreach (var set in sets)
        {
            var parses = LoadParses(dataRoot, set);
            if (parses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                return 2;
            }

            var replicas = new List<GreedyReplicaReading>();
            foreach (var parse in parses.Take(copies))
                replicas.Add(GreedyReplicaRunner.Run(parse, set));
            summaries.Add(Summarize(set, replicas));
        }

        var heldOut = summaries.FirstOrDefault(s => s.Set == LearnedPolicyConstants.HeldOutSet);
        IReadOnlyList<GreedyActionRow> table = heldOut is null ? new List<GreedyActionRow>() : ActionTable(heldOut.Replicas);
        var report = new GreedyEvalReport(
            Schema: "greedy-baseline-v1",
            Policy: "LearnedGreedyRoutineHost（不训练；GCD/oGCD 车道即时威力贪心；DoT=刷新后等价值−被顶替值；oGCD 最优≤0 选 NONE）",
            AoeMode: AoeHandlingScope.Current.ToString(),
            AoeNote: "AoE 按单体结算（SingleTargetUniform）；≥3 目标替换规则本次不生效（闭环 targets=1）。",
            BootstrapResamples: LearnedPolicyConstants.BootstrapResamples,
            BootstrapSeed: LearnedPolicyConstants.BootstrapSeed,
            Sets: summaries,
            HeldOutActionTable: table,
            Deviations: Deviations());

        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        foreach (var summary in summaries)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"greedy set={summary.Set} copies={summary.Copies} median={summary.Median:0.####} "
                + $"lower95={summary.LowerOneSided95:0.####} upper95={summary.UpperOneSided95:0.####} "
                + $"violations={summary.ControlViolations} completed={summary.Completed}/{summary.Copies}"));
        }

        Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
        return 0;
    }

    // 拆分参数：--sets / --copies 由本命令处理，其余原序交给 CliOptions。
    private static string[] SplitArgs(string[] args, out string[] sets, out int copies)
    {
        sets = [LearnedPolicyConstants.HeldOutSet, .. LearnedPolicyConstants.TrainSets];
        copies = 20;
        var remaining = new List<string>();
        // args[0] = "eval"，args[1] = "greedy"，不属于参数。
        foreach (var arg in args.Skip(2))
        {
            if (arg.StartsWith("--sets=", StringComparison.Ordinal))
            {
                sets = arg["--sets=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (sets.Length == 0)
                    throw new ArgumentException("--sets expects a comma-separated list.");
            }
            else if (arg.StartsWith("--copies=", StringComparison.Ordinal))
            {
                if (!int.TryParse(arg["--copies=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out copies) || copies <= 0)
                    throw new ArgumentException($"--copies expects a positive integer, got '{arg["--copies=".Length..]}'.");
            }
            else
            {
                remaining.Add(arg);
            }
        }

        return remaining.ToArray();
    }

    // 汇总一集：R 的中位与 bootstrap 上下界（2000 次、固定种子）、违规与完成数、NONE 次数。
    private static GreedySetSummary Summarize(string set, IReadOnlyList<GreedyReplicaReading> replicas)
    {
        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var summary = Pi0Bootstrap.Summarize(ratios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        return new GreedySetSummary(
            set,
            replicas.Count,
            summary.Median,
            summary.LowerOneSided95Median,
            summary.UpperOneSided95Median,
            replicas.Sum(r => r.ControlViolations),
            replicas.Count(r => r.Completed && r.Error is null),
            replicas.Sum(r => r.NoneChoices),
            replicas);
    }

    // 按动作合并 ref-102 各副本的施放次数与威力（策略 vs 参考），威力差按策略减参考。
    private static List<GreedyActionRow> ActionTable(IReadOnlyList<GreedyReplicaReading> replicas)
    {
        var policy = new Dictionary<(string Name, bool IsDot), (int Casts, double Potency)>();
        var reference = new Dictionary<(string Name, bool IsDot), (int Casts, double Potency)>();
        foreach (var replica in replicas)
        {
            foreach (var tally in replica.PolicyActions)
                Accumulate(policy, (tally.Action, tally.IsDot), tally.Casts, tally.Potency);
            foreach (var tally in replica.ReferenceActions)
                Accumulate(reference, (tally.Action, tally.IsDot), tally.Casts, tally.Potency);
        }

        var keys = policy.Keys.Concat(reference.Keys).Distinct().OrderBy(k => k.Name, StringComparer.Ordinal).ToList();
        var rows = new List<GreedyActionRow>(keys.Count);
        foreach (var key in keys)
        {
            var p = policy.GetValueOrDefault(key);
            var r = reference.GetValueOrDefault(key);
            rows.Add(new GreedyActionRow(key.Name, key.IsDot, p.Casts, r.Casts, p.Potency, r.Potency, p.Potency - r.Potency));
        }

        return rows;
    }

    private static void Accumulate(Dictionary<(string Name, bool IsDot), (int Casts, double Potency)> map, (string Name, bool IsDot) key, int casts, double potency)
    {
        var current = map.GetValueOrDefault(key);
        map[key] = (current.Casts + casts, current.Potency + potency);
    }

    // 读取某集的 parse，按 Rank 升序；文件缺失时返回空列表（调用方据此报错，不补数）。
    private static List<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            return [];
        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences;
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "贪心基线不训练、不积攒、不溢出预测、不爆发规划；资源按现状即时使用。",
        "闭环候选的 Timing 偏移未实现：同一动作即时施放（与 P2-c 同口径）。",
        "AoE ≥3 目标替换规则本次不生效（闭环 targets=1，AoE 按单体结算）。",
        "KPI 五原则未测（宿主未接 BardKpiSampler），不以 0 代替。",
        "Radiant Encore（36977）按层数 1100/800/700 取档的层数不在世界公开读数里，本基线一律按 700 计（偏低，已知偏差）。",
    ];
}
