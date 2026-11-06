using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// `eval pi0`（P1 π₀ 行为克隆）：读 artifacts/fflogs/&lt;set&gt;/reference-sequences.jsonl（reference / reference-101 / reference-102，共 60 parse），
/// 建 N=1（主）与 N=3（敏感性）两套决策点数据集；训练（boss 留出 + parse 留出）；
/// 用 boss 留出模型（N=1）在 reference-102 的 20 副本与 selection 五场上做闭环；写 <see cref="Pi0Constants.ReportPath"/>。
/// 退出码：无数据 → 2；否则 0（判定结果写在报告里，不靠退出码）。
/// </summary>
internal static class Pi0Command
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口。</summary>
    public static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var outPath = RepositoryPath.Resolve(options.OutputPath, Pi0Constants.ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var entries = LoadEntries(dataRoot);
        if (entries.Count == 0)
            return 2;

        var n1 = new Dictionary<int, Pi0ParseDataset>();
        var n3 = new Dictionary<int, Pi0ParseDataset>();
        foreach (var entry in entries)
        {
            n1[entry.Index] = Pi0Dataset.BuildParse(entry.Sequence, entry.Set, entry.Index, Pi0Constants.DefaultLabelN);
            n3[entry.Index] = Pi0Dataset.BuildParse(entry.Sequence, entry.Set, entry.Index, Pi0Constants.SensitivityLabelN);
        }

        var bossTrainSets = Pi0Constants.BossTrainSets;
        var bossTrainN1 = Flatten(entries.Where(e => bossTrainSets.Contains(e.Set)), n1);
        var bossValN1 = Flatten(entries.Where(e => e.Set == Pi0Constants.BossHeldOutSet), n1);
        var bossTrainN3 = Flatten(entries.Where(e => bossTrainSets.Contains(e.Set)), n3);
        var bossValN3 = Flatten(entries.Where(e => e.Set == Pi0Constants.BossHeldOutSet), n3);

        var bossModelN1 = Pi0Trainer.Train(bossTrainN1, Pi0Constants.TrainSeed);
        var bossModelN3 = Pi0Trainer.Train(bossTrainN3, Pi0Constants.TrainSeed);
        var bossReadingN1 = Holdout("boss-holdout N=1 (train reference+reference-101 / validate reference-102)", bossModelN1, bossTrainN1, bossValN1);
        var bossReadingN3 = Holdout("boss-holdout N=3 (sensitivity)", bossModelN3, bossTrainN3, bossValN3);

        var split = Pi0ParseSplit.Split(entries.Count, Pi0Constants.SplitSeed, Pi0Constants.ParseTrainPercent);
        var parseTrainEntries = split.Train.Select(index => entries[index]).ToList();
        var parseValEntries = split.Validation.Select(index => entries[index]).ToList();
        var parseTrainN1 = Flatten(parseTrainEntries, n1);
        var parseValN1 = Flatten(parseValEntries, n1);
        var parseModelN1 = Pi0Trainer.Train(parseTrainN1, Pi0Constants.TrainSeed);
        var parseReadingN1 = Holdout("parse-holdout N=1 (random 80/20, fixed seed)", parseModelN1, parseTrainN1, parseValN1);

        // 闭环：boss 留出模型（N=1），只在 reference-102 的 20 副本上跑（训练集副本不进闭环，见 deviations）。
        var pi0ByAction = new Dictionary<uint, double>();
        var refByAction = new Dictionary<uint, double>();
        var replicas = new List<Pi0ReplicaReading>();
        foreach (var entry in entries.Where(e => e.Set == Pi0Constants.BossHeldOutSet))
        {
            replicas.Add(Pi0ClosedLoop.RunReplica(entry, bossModelN1, pi0ByAction));
            foreach (var (action, value) in Pi0ClosedLoop.ReferenceByAction(entry.Sequence))
                refByAction[action] = refByAction.GetValueOrDefault(action) + value;
        }

        var gaps = GapRows(refByAction, pi0ByAction);
        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var ratioSummary = Pi0Bootstrap.Summarize(ratios, Pi0Constants.BootstrapSeed, Pi0Constants.BootstrapResamples);

        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var selection = EpisodeScenarios.Selection()
            .Select(scenario => Pi0ClosedLoop.RunScenario(scenario, bossModelN1)).ToList();

        var violations = replicas.Sum(r => r.ControlViolations) + selection.Sum(s => s.ControlViolations);
        var (verdict, failure) = Judge(replicas, selection, ratioSummary);

        var report = new Pi0Report(
            Schema: "pi0-report-v1",
            Constants: Snapshot(),
            Classes: bossModelN1.Classes,
            Features: bossModelN1.Features,
            ParameterCount: bossModelN1.ParameterCount,
            DecisionPointsN1: n1.Values.Sum(d => d.Points.Count),
            DecisionPointsN3: n3.Values.Sum(d => d.Points.Count),
            Datasets: DatasetStats(entries, n1),
            BossHoldoutN1: bossReadingN1,
            BossHoldoutN3: bossReadingN3,
            ParseHoldoutN1: parseReadingN1,
            ClosedLoopRatio: ratioSummary,
            Replicas: replicas,
            GapByAction: gaps,
            Selection: selection,
            ControlViolations: violations,
            KpiStatus: "未测：eval kpi 的采样面挂在 BardPolicy 的 PolicyRotationHost 上，π₀ 宿主未接 BardKpiSampler；未补 0。",
            Verdict: verdict,
            FailureReason: failure,
            Deviations: Deviations());

        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"pi0 decisionPointsN1={report.DecisionPointsN1} bossTop1={bossReadingN1.Top1:0.####} bossNll={bossReadingN1.MeanNll:0.####} "
            + $"parseTop1={parseReadingN1.Top1:0.####} closedLoopMedianR={ratioSummary.Median:0.####} "
            + $"violations={violations} verdict={verdict} out={RepositoryPath.Display(outPath)}"));
        return 0;
    }

    private static List<Pi0ParseEntry> LoadEntries(string dataRoot)
    {
        var entries = new List<Pi0ParseEntry>();
        foreach (var set in Pi0Constants.AllSets)
        {
            var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
            if (!File.Exists(path))
                continue;
            var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
            sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
            foreach (var sequence in sequences)
                entries.Add(new Pi0ParseEntry(set, entries.Count, sequence));
        }

        return entries;
    }

    private static List<Pi0DecisionPoint> Flatten(IEnumerable<Pi0ParseEntry> entries, IReadOnlyDictionary<int, Pi0ParseDataset> datasets)
    {
        var points = new List<Pi0DecisionPoint>();
        foreach (var entry in entries)
            points.AddRange(datasets[entry.Index].Points);
        return points;
    }

    private static Pi0HoldoutReading Holdout(string name, Pi0Model model, IReadOnlyList<Pi0DecisionPoint> train, IReadOnlyList<Pi0DecisionPoint> validation)
    {
        var metrics = Pi0Metrics.Evaluate(model, validation);
        return new Pi0HoldoutReading(name, train.Count, validation.Count, metrics.Top1, metrics.MeanNll);
    }

    private static Pi0ConstantsSnapshot Snapshot() => new(
        Pi0Constants.StepMs,
        Pi0Constants.SlotMs,
        Pi0Constants.DefaultLabelN,
        Pi0Constants.SensitivityLabelN,
        Pi0Constants.Epochs,
        Pi0Constants.LearningRate,
        Pi0Constants.BatchSize,
        Pi0Constants.L2,
        $"0x{Pi0Constants.ProcSeed:X}",
        $"0x{Pi0Constants.TrainSeed:X}",
        $"0x{Pi0Constants.SplitSeed:X}",
        $"0x{Pi0Constants.BootstrapSeed:X}",
        Pi0Constants.BootstrapResamples,
        Pi0Constants.ParseTrainPercent);

    // 按动作威力差（参考 − π₀）的绝对值降序取前 12，用于定位闭环差距来源。
    private static List<Pi0ActionGap> GapRows(Dictionary<uint, double> reference, Dictionary<uint, double> pi0)
    {
        var keys = reference.Keys.Union(pi0.Keys).ToList();
        var rows = keys.Select(key =>
        {
            var name = BardActions.TryFindByCanonicalId(key, out var action)
                ? BardActions.Of(action).Key.Value
                : $"status:{key}";
            return new Pi0ActionGap(name, key, reference.GetValueOrDefault(key), pi0.GetValueOrDefault(key));
        })
            .OrderByDescending(row => Math.Abs(row.ReferencePotency - row.Pi0Potency))
            .Take(12)
            .ToList();
        return rows;
    }

    private static List<Pi0SetStats> DatasetStats(IReadOnlyList<Pi0ParseEntry> entries, IReadOnlyDictionary<int, Pi0ParseDataset> n1)
    {
        var stats = new List<Pi0SetStats>();
        foreach (var set in Pi0Constants.AllSets)
        {
            var members = entries.Where(e => e.Set == set).ToList();
            var points = members.SelectMany(e => n1[e.Index].Points).ToList();
            stats.Add(new Pi0SetStats(
                set,
                members.Count,
                points.Count(p => p.Lane == Pi0Lane.Gcd),
                points.Count(p => p.Lane == Pi0Lane.Ogcd),
                points.Count(p => p.Lane == Pi0Lane.Ogcd && p.Label == Pi0Candidates.NoneIndex),
                members.Sum(e => n1[e.Index].GcdAnchors),
                members.Sum(e => n1[e.Index].ForcedGcd),
                members.Sum(e => n1[e.Index].ForcedOgcd)));
        }

        return stats;
    }

    private static (string Verdict, string? Failure) Judge(
        IReadOnlyList<Pi0ReplicaReading> replicas,
        IReadOnlyList<Pi0SelectionReading> selection,
        Pi0RatioSummary ratio)
    {
        var reasons = new List<string>();
        var illegal = replicas.Count(r => r.ControlViolations > 0 || !r.Completed || r.Error is not null)
                      + selection.Count(s => s.ControlViolations > 0 || !s.Completed || s.Error is not null);
        if (illegal > 0)
            reasons.Add($"非法或未完赛的场次 {illegal} 个（违规或未完赛或异常）");
        if (double.IsNaN(ratio.Median))
            reasons.Add("闭环 R 无有效样本");
        else if (ratio.Median < 1.0)
            reasons.Add($"闭环 R 中位 {ratio.Median:0.####} < 1.0");

        if (reasons.Count > 0)
            return ("π₀ 作废、P2 从随机初始化起步", string.Join("；", reasons));
        return ("闭环数值门通过（完赛合法、R 中位 ≥ 1.0）；P1 出口仍缺 KPI 五原则读数，未达 §6 全部出口，保留待定", null);
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "特征未含计划 §2 的窗口距离与溢出比（闭环中未来时间轴不可见；溢出只通过就绪与充能间接体现）。",
        "oGCD 决策点每个 GCD 锚点只产出 1 个（窗口 (t_g, t_g+N·700]），未展开为 3 个织入槽（SlotsPerGcd=3 常量未用）。",
        "闭环只在 reference-102 的 20 副本上跑（boss 留出模型，N=1）；训练集 40 副本未进闭环，R 不含训练内读数。",
        "selection 五场无逐场参考威力，只给合法性（完赛、违规）；它与参考威力比不可比。",
        "KPI 五原则未测（见 kpiStatus），不用 0 代替。",
        "N=3 只给留出敏感性，闭环与判定只用 N=1 主模型。",
    ];
}

