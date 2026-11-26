using System.Globalization;
using System.Text.Json;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `baseline` / `eval`（含 `eval --suite=`）这一域：一份权重跑一场或一整族 episode，报均值、跨度与
/// 聚合分，报完之后再按 `--fail-below` 判可选退出码。入口是 `EvalCommand.Baseline` 与
/// `EvalCommand.Eval`（由 `Program.Main` 分发）；`Suite` 是 `eval --suite=` 那一支。
/// </summary>
internal static class EvalCommand
{
    internal static int Baseline(CliOptions options)
    {
        Console.WriteLine("baseline");
        foreach (var scenario in options.ResolveScenarios(allWhenUnspecified: true))
        {
            var result = EpisodeEvaluation.Evaluate(options.Episode, scenario);
            Console.WriteLine($"{scenario.Name}: {result.Summary()}");
            if (options.ScheduleName is not null)
                Console.WriteLine($"  schedule: {result.Schedule}");
            Console.WriteLine($"  objective={result.ObjectiveValue:0}  actions: {result.DescribeActions()}");
            // 覆盖率只在 `--kpi` 打开的场次有采样，没开就不打印（不是打一行 0 空转）。
            if (result.ActionCoverage.Count > 0)
                Console.WriteLine($"  {result.DescribeCoverage()}");
            EpisodeEvaluation.ReportViolations(result);
        }

        return 0;
    }

    // ---- eval 的可选门 ----

    // 判门的纯函数：给了 `--fail-below` 且分数严格小于门限 → 1（相等通过），否则 0。
    // 只回答"过不过"，不打印；打印在 `ReportFailBelow` 里，单测直接调这一条。
    internal static int FailBelowExitCode(double? failBelow, double score) =>
        failBelow is { } floor && score < floor ? 1 : 0;

    // 报完分数之后才判门：不过就打一行人话（分数、门限、判定来源），然后返回 1。
    // 这里只写一行，不抛异常——脚本要的是退出码，不是栈。
    private static int ReportFailBelow(CliOptions options, string scoreName, double score)
    {
        var exitCode = FailBelowExitCode(options.FailBelow, score);
        if (exitCode != 0)
        {
            Console.WriteLine(
                $"fail-below: {scoreName}={score.ToString("0.##", CultureInfo.InvariantCulture)} is below "
                + $"--fail-below={options.FailBelow!.Value.ToString(CultureInfo.InvariantCulture)} -> exit 1"
                + " (judged by --fail-below, not a crash).");
        }

        return exitCode;
    }

    internal static int Eval(CliOptions options)
    {
        // 手写对照组不需要权重；AI 路径必须有。
        var procScript = ProcScriptLoader.LoadProcScript(options);
        if (options.SuiteName is { } suiteName)
            return Suite(options, suiteName, procScript);

        ProcScriptLoader.ReportProcScript(options, procScript);
        var episode = ProcScriptLoader.WithProcScript(options.Episode, procScript);
        var scenarios = options.ResolveScenarios(allWhenUnspecified: true);
        var total = 0d;
        var runs = 0;
        var leadReports = options.LeadTime ? new List<LeadTimeReport>() : null;
        for (var repeat = 0; repeat < options.Repeats; repeat++)
        {
            foreach (var scenario in scenarios)
            {
                var result = EpisodeEvaluation.Evaluate(episode, scenario);
                total += result.ObjectiveValue;
                runs++;
                Console.WriteLine($"run {repeat + 1}/{options.Repeats} {scenario.Name}: {result.Summary()}");
                if (options.ScheduleName is not null)
                    Console.WriteLine($"  schedule: {result.Schedule}");
                Console.WriteLine($"  objective={result.ObjectiveValue:0}  actions: {result.DescribeActions()}");
                if (result.ActionCoverage.Count > 0)
                    Console.WriteLine($"  {result.DescribeCoverage()}");
                EpisodeEvaluation.ReportViolations(result);
                if (leadReports is not null)
                {
                    var report = LeadTimeAnalyzer.Analyze(
                        scenario.Name, result.Decisions, result.Trace, result.ResurrectedAtMs, result.DecisionsTruncated);
                    leadReports.Add(report);
                    PrintLeadTime(report);
                }
            }
        }

        var average = total / runs;
        Console.WriteLine($"average objective={average:0.##}");
        if (leadReports is not null)
        {
            var merged = LeadTimeReportMerge.Merge(options.ScheduleName ?? "single", LeadTimeAnalyzer.Definition, leadReports);
            PrintLeadTime(merged);
            WriteLeadTimeJson(options, merged);
        }
        // 门在报完分数之后判：先让人看见数，再看退出码。
        return ReportFailBelow(options, "average objective", average);
    }

    // 场景级并行的度数：`--threads` 默认是核数；夹到 `[1, 核数]`，`--threads=1` 就是串行
    // （排查/对照时想要"一条一条跑"的读数，不必改代码）。
    private static int EpisodeScenarioWorkers(CliOptions options) =>
        Math.Clamp(options.Threads, 1, Environment.ProcessorCount);

    // `--suite` 的场次解析是 `eval` 与 `eval kpi` 的同一份映射：两边各写一份会让同名的
    // "selection" 跑出不同的场次。未知名字当场抛，不静默退回默认集。
    // `reference` 是三副本参考集（只服务 KPI 只读门，不是选优尺子）。
    internal static EpisodeScenario[] ResolveSuite(CliOptions options, string suiteName) =>
        suiteName.Trim().ToLowerInvariant() switch
        {
            "train" => EpisodeScenarios.Training(0, options.Seed).Where(s => s.Schedule is not null).ToArray(),
            "heldout" or "held-out" or "test" => EpisodeScenarios.HeldOut.ToArray(),
            "selection" => EpisodeScenarios.Selection(),
            "reference" => EpisodeScenarios.Reference(),
            "death" => EpisodeScenarios.Death(),
            "phase" => EpisodeScenarios.Phase(),
            _ => throw new ArgumentException(
                $"Unknown --suite '{suiteName}' (expected train|heldout|selection|reference|death|phase)."),
        };

    // 场次族评测：报均值与跨度，不报单点。一个改进如果在某一场上赚 2%、另一场上亏 1.9%，
    // 单点报告会把它写成"赚 2%"；这里给的是"平均 + 最差"，那才是一个策略的属性。
    private static int Suite(CliOptions options, string suiteName, SimulatedProcScript? procScript)
    {
        var scenarios = ResolveSuite(options, suiteName);
        var episode = ProcScriptLoader.WithProcScript(options.Episode, procScript);
        Console.WriteLine($"suite={suiteName} schedules={scenarios.Length}"
                          + ProcScriptLoader.DescribeProcScript(options, procScript));

        // 场景之间互相独立：并行跑，结果按原下标放回（打印顺序、聚合顺序都不变）。
        var workers = EpisodeScenarioWorkers(options);
        var results = EpisodeEvaluation.EvaluateIndependent(episode, scenarios, workers);
        var potencies = new List<double>(scenarios.Length);
        var rated = new List<double>(scenarios.Length);
        var objectives = new List<double>(scenarios.Length);
        var partyBuff = new List<double>(scenarios.Length);
        var leadReports = options.LeadTime ? new List<LeadTimeReport>() : null;
        for (var index = 0; index < scenarios.Length; index++)
        {
            var scenario = scenarios[index];
            var result = results[index];
            potencies.Add(result.WeightedPotency);
            rated.Add(result.RatedPotency);
            objectives.Add(result.ObjectiveValue);
            partyBuff.Add(result.PartyBuffDamage);
            Console.WriteLine($"  schedule: {result.Schedule}");
            var line = $"{scenario.Name,-12} rated={result.RatedPotency,7:0} potency={result.WeightedPotency,7:0} "
                       + $"objective={result.ObjectiveValue,7:0} partyBuff={result.PartyBuffDamage,6:0} "
                       + $"gcd={result.GcdSubmissions,3} dot={result.DotUptime,6:P1} "
                       + $"waste={result.WastedBurstMs,6}ms active={result.ActiveMs / 1000.0,5:0.0}s "
                       + $"resurrected={result.ResurrectedAtMs}ms recovery={result.PostResurrectionGcds}gcd/{result.PostResurrectionPotency:0}pot";

            Console.WriteLine(line);
            // 逐场九项观测读数：与 `trace`/`eval` 的 summary 同一份口径。
            Console.WriteLine($"  {result.ObservabilitySuffix()}");
            EpisodeEvaluation.ReportViolations(result);
            if (leadReports is not null)
            {
                var report = LeadTimeAnalyzer.Analyze(
                    scenario.Name, result.Decisions, result.Trace, result.ResurrectedAtMs, result.DecisionsTruncated);
                leadReports.Add(report);
                PrintLeadTime(report);
            }
        }

        Console.WriteLine($"mean   rated={Stats.Mean(rated),7:0} potency={Stats.Mean(potencies),7:0} [{Stats.Min(potencies):0}..{Stats.Max(potencies):0}] "
                          + $"objective={Stats.Mean(objectives),7:0} [{Stats.Min(objectives):0}..{Stats.Max(objectives):0}] "
                          + $"partyBuff={Stats.Mean(partyBuff),6:0} [{Stats.Min(partyBuff):0}..{Stats.Max(partyBuff):0}]");
        var aggregate = EpisodeSuite.Aggregate(scenarios, results);
        Console.WriteLine($"aggregate objective={aggregate:0.##} (120s-normalised)");
        // 尾部读数：均值 + 最差一场 + 加权总体标准差 + 四条硬下限门。
        // 只打印、不进目标：`tail score=` 不是第二个 objective，门不过也不改退出码
        // （退出码仍只由 `--fail-below` 判 aggregate）。两个系数只影响这一行。
        var tail = SuiteTailScore.Compute(scenarios, results, options.WorstWeight, options.StdevWeight);
        Console.WriteLine(tail.DescribeScoreLine());
        // phase 族的三根轴现在都带适应度压力：GCD 与 DoT 改威力账，支援窗平移改「哪些伤害落进
        // +15% 窗口」，两者都进 `ObjectiveValue = RatedPotency / ActiveMs × 120_000`
        //（`EpisodeResult.cs`）。策略侧 `BardObservation.PartyBuffPhase` 仍只按 elapsedMs 与常量算
        //（`Runtime/BardObservation.cs:703`），所以这根轴当前测的是"世界窗口动了、读数跟着动"，
        // 不是"策略会把爆发挪过去"——后者要观测层先认相位，不在这一族里做。
        if (string.Equals(suiteName, "phase", StringComparison.Ordinal))
            Console.WriteLine("phase axes fitness=gcd,dot,party");
        Console.WriteLine(tail.DescribeFloorsLine());
        // 死亡族的孪生损失口径：每格同时跑一遍同轴无死亡孪生，追加一块 loss 读数。
        // 只追加——`aggregate objective=` / `tail score=` / `floors` 三行一个字不动，
        // 损失也不进 `--fail-below` 与 `--fail-on-floors` 的判定（见 DeathTwinLoss 的类注释）。
        if (string.Equals(suiteName, "death", StringComparison.Ordinal))
            DeathTwinLoss.Measure(episode, scenarios, results, workers, options.WorstWeight, options.StdevWeight)?.Print();
        if (leadReports is not null)
        {
            var merged = LeadTimeReportMerge.Merge(suiteName, LeadTimeAnalyzer.Definition, leadReports);
            PrintLeadTime(merged);
            WriteLeadTimeJson(options, merged);
        }

        // `eval --suite=...` 的门判的是聚合分（`--fail-below` 与单个场景的 average 无关）。
        // 硬下限门默认 advisory：只有显式 `--fail-on-floors` 才让 FAIL 变成退出码 1。
        var exitCode = ReportFailBelow(options, "aggregate objective", aggregate);
        return exitCode != 0 ? exitCode : FloorsExitCode(options, tail);
    }

    /// <summary>
    /// `--fail-on-floors` 的判定：默认关（advisory），开门后任一条硬下限 FAIL → 退出码 1。
    /// 单测直接调这一条，判的就是真实退出码，不另写一份规则。
    /// </summary>
    internal static int FloorsExitCode(CliOptions options, SuiteTailScore tail)
    {
        if (!options.FailOnFloors || tail.FloorsPassed)
            return 0;

        Console.Error.WriteLine("--fail-on-floors: a hard floor is not met.");
        return 1;
    }

    // ---- 提交提前量 ----

    private static void PrintLeadTime(LeadTimeReport report)
    {
        var stats = report.Stats;
        var exclusions = report.Exclusions.Count == 0
            ? "none"
            : string.Join(",", report.Exclusions.Select(pair => $"{pair.Key}={pair.Value}"));
        Console.WriteLine(
            $"lead-time {report.Scope}: n={stats.N} p50={stats.P50:0.##}ms p90={stats.P90:0.##}ms "
            + $"p99={stats.P99:0.##}ms min={stats.Min}ms max={stats.Max}ms "
            + $"finalP50={report.FinalLeadStats.P50:0.##}ms finalP90={report.FinalLeadStats.P90:0.##}ms "
            + $"finalP99={report.FinalLeadStats.P99:0.##}ms "
            + $"truncated={report.Truncated.ToString().ToLowerInvariant()} "
            + $"speed-changed={report.SpeedChangedSamples} exclusions={exclusions}");
    }

    private static void WriteLeadTimeJson(CliOptions options, LeadTimeReport report)
    {
        var path = options.LeadTimeJsonPath
                   ?? Path.Combine("artifacts", "reports", "lead-time", report.Scope + ".json");
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(report, LeadTimeJsonOptions));
        Console.WriteLine($"lead-time report: {path}");
    }

    private static readonly JsonSerializerOptions LeadTimeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}
