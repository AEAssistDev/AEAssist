using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// `eval two-layer`（两层架构 L1，G0 口径）：对 --sets 指定的集各取前 --copies 个副本跑 L1 闭环，
/// 口径与 `eval greedy` 逐项一致，所以两者的 R 可以直接相减。参数：--sets=a,b,c、--copies=N、--out=路径。
/// 退出码：参数错误 / 数据缺失 → 2；否则 0（读数写在报告里）。
/// </summary>
internal static class TwoLayerEvalCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/two-layer/two-layer-report.json";

    /// <summary>入口（args[0] = "eval"，args[1] = "two-layer"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string[] sets;
        int copies;
        string directiveMode;
        int segments;
        int passes;
        string? modelPath;
        CliOptions options;
        try
        {
            var split = SplitArgs(args, out sets, out copies, out directiveMode, out segments, out passes, out modelPath);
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

        if (directiveMode is "g2")
        {
            var g2Set = sets[0];
            var g2Parses = LoadParses(dataRoot, g2Set);
            if (g2Parses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{g2Set}' under {dataRoot}");
                return 2;
            }

            var g2Path = RepositoryPath.Resolve(options.OutputPath, "artifacts/reports/two-layer/two-layer-g2-report.json");
            return G2CoordinateSearch.Run(g2Parses[0], g2Set, segments, passes, g2Path);
        }

        var summaries = new List<TwoLayerSetSummary>();
        foreach (var set in sets)
        {
            var parses = LoadParses(dataRoot, set);
            if (parses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                return 2;
            }

            var replicas = new List<TwoLayerReplicaReading>();
            foreach (var parse in parses.Take(copies))
                replicas.Add(TwoLayerReplicaRunner.Run(parse, set, ProviderFor(parse, directiveMode, modelPath)));
            summaries.Add(Summarize(set, replicas));
        }

        var heldOut = summaries.FirstOrDefault(s => s.Set == LearnedPolicyConstants.HeldOutSet);
        IReadOnlyList<TwoLayerActionRow> table = heldOut is null ? new List<TwoLayerActionRow>() : ActionTable(heldOut.Replicas);
        var report = new TwoLayerEvalReport(
            Schema: "two-layer-v1",
            Directive: directiveMode is "model"
                ? "模型位策略：DirectiveFeatures → 10 个逻辑回归头（反事实 DAgger 训练），位图直接驱动 L1。"
                : directiveMode is "g1"
                ? "G1：每个决策点从参考序列取该打的动作翻译成位图（Fire 组标 Fire；L1 选了别的释放组就标 Hold 再选，最多 4 轮），不做训练。"
                : "G0：放行全开（Fire 全 0），L2 未接入；读数只反映 L1 的精确威力算术与不积攒口径。",
            L1: "GreedyExecutor：Fire 优先（组内按目录序号），其余取最大即时 Gain，并列按目录序号；oGCD 最优 ≤ 0 不织；填充 GCD 永不 Hold。",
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
                $"two-layer set={summary.Set} copies={summary.Copies} median={summary.Median:0.####} "
                + $"lower95={summary.LowerOneSided95:0.####} upper95={summary.UpperOneSided95:0.####} "
                + $"violations={summary.ControlViolations} completed={summary.Completed}/{summary.Copies} "
                + $"fire={summary.FireSubmissions} targetFallbacks={summary.TargetFallbacks}"));
        }

        Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
        return 0;
    }

    // 拆分参数：--sets / --copies 由本命令处理，其余原序交给 CliOptions。
    private static string[] SplitArgs(string[] args, out string[] sets, out int copies, out string directiveMode, out int segments, out int passes, out string? modelPath)
    {
        sets = [LearnedPolicyConstants.HeldOutSet, .. LearnedPolicyConstants.TrainSets];
        directiveMode = "g0";
        segments = 4;
        passes = 2;
        copies = 20;
        modelPath = null;
        var remaining = new List<string>();
        foreach (var arg in args.Skip(2))
        {
            if (arg.StartsWith("--sets=", StringComparison.Ordinal))
            {
                sets = arg["--sets=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (sets.Length == 0)
                    throw new ArgumentException("--sets expects a comma-separated list.");
            }
            else if (arg.StartsWith("--directive=", StringComparison.Ordinal))
            {
                var requested = arg["--directive=".Length..].Trim().ToLowerInvariant();
                directiveMode = requested switch
                {
                    "g0" => "g0",
                    "g1" => "g1",
                    "g2" => "g2",
                    "model" => "model",
                    _ => throw new ArgumentException($"--directive accepts g0 or g1, got '{requested}'."),
                };
            }
            else if (arg.StartsWith("--segments=", StringComparison.Ordinal))
            {
                if (!int.TryParse(arg["--segments=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out segments) || segments < 1)
                    throw new ArgumentException($"--segments expects a positive integer, got '{arg["--segments=".Length..]}'.");
            }
            else if (arg.StartsWith("--passes=", StringComparison.Ordinal))
            {
                if (!int.TryParse(arg["--passes=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out passes) || passes < 1)
                    throw new ArgumentException($"--passes expects a positive integer, got '{arg["--passes=".Length..]}'.");
            }
            else if (arg.StartsWith("--model=", StringComparison.Ordinal))
            {
                modelPath = arg["--model=".Length..];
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

    // 按口径给副本配 L2：g0 = 无指挥（全放行），g1 = 参考序列推导位。
    private static TwoLayerRoutineHost.DirectiveSource? ProviderFor(FflogsReferenceSequence parse, string mode, string? modelPath)
    {
        if (mode is "g0")
            return null;

        if (mode is "model")
        {
            var path = RepositoryPath.Resolve(modelPath, "artifacts/two-layer/directive-policy.txt");
            if (!File.Exists(path))
                throw new InvalidDataException($"model file not found: {RepositoryPath.Display(path)}");
            if (!DirectiveNet.TryParse(File.ReadAllText(path), out var net) || net is null)
                throw new InvalidDataException($"model file is not a {DirectiveNet.FormatTag} document: {RepositoryPath.Display(path)}");
            var provider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net);
            return provider.For;
        }

        var reference = new ReferenceDirectiveProvider(parse);
        return (in PlannerState state, PlanActionKind lane) => reference.For(in state, lane);
    }

    // 汇总一集：R 的中位与 bootstrap 上下界（与贪心基线同种子、同重采样数）、违规与完成数、Fire/回退计数。
    private static TwoLayerSetSummary Summarize(string set, IReadOnlyList<TwoLayerReplicaReading> replicas)
    {
        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var summary = Pi0Bootstrap.Summarize(ratios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        return new TwoLayerSetSummary(
            set,
            replicas.Count,
            summary.Median,
            summary.LowerOneSided95Median,
            summary.UpperOneSided95Median,
            replicas.Sum(r => r.ControlViolations),
            replicas.Count(r => r.Completed && r.Error is null),
            replicas.Sum(r => r.NoneChoices),
            replicas.Sum(r => r.FireSubmissions),
            replicas.Sum(r => r.TargetFallbacks),
            replicas);
    }

    // 按动作合并 held-out 各副本的施放次数与威力（策略 vs 参考），威力差按策略减参考。
    private static List<TwoLayerActionRow> ActionTable(IReadOnlyList<TwoLayerReplicaReading> replicas)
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
        var rows = new List<TwoLayerActionRow>(keys.Count);
        foreach (var key in keys)
        {
            var p = policy.GetValueOrDefault(key);
            var r = reference.GetValueOrDefault(key);
            rows.Add(new TwoLayerActionRow(key.Name, key.IsDot, p.Casts, r.Casts, p.Potency, r.Potency, p.Potency - r.Potency));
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
        "L1 不训练、不积攒、不溢出预测、不爆发规划；G0 的指挥是放行全开（Fire 全 0），L2 的收益不在本读数里。",
        "闭环候选的 Timing 偏移未实现：同一动作即时施放（与 P2-c 同口径）。",
        "AoE ≥3 目标替换规则本次不生效（闭环 targets=1，按单体结算）；多目标 Gain 差分只在 targets=1 上有读数。",
        "KPI 五原则未测（宿主未接 BardKpiSampler），不以 0 代替。",
        "药水不在决策目录（PotionEntry.CanonicalId == 0），BarragePotion 组本次只含纷乱箭。",
        "L1 只比较即时 Gain，不含视界尾值（HorizonScore）；CombatEndMs 保持未知，节点价值不由 L1 判。",
    ];
}





