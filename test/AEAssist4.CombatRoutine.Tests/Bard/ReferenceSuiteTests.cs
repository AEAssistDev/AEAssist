using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// C4 的参考集套件（`--suite=reference`）：三条实战轴 `lindwurm` / `m1s` / `m2s`，场景名与
/// `config/thresholds-*.json` 的 `fights[].fight` 同名，所以 `eval kpi --thresholds` 能逐副本判相对门槛，
/// 不再只判 `lindwurm`。
///
/// 本类钉四件事：套件的形状（与 `Selection()` 里的 `lindwurm` 同一份）、它不在 `Selection()` 里、
/// 三条副本与 `BardThresholdsCalculator.DefaultFightMap` 同源且都被落盘门槛覆盖、真实分发链
/// （`eval kpi --suite=reference`）能跑到退出码 0。另有一条 `eval --suite=selection` 的聚合分锚，
/// 防止"顺手把参考集加进尺子"。
/// </summary>
public class ReferenceSuiteTests
{
    // 这里曾把 `eval --suite=selection --allow-research` 的 `aggregate objective=`（120 秒折算）当
    // 「不许动的基线」，现已不参与判定：KPI 一律对国服 FFLogs 同副本的统计，不自建基线。
    // 旧读数是逐次调参的流水账，换估值口径就会变，并排比较没有意义，故不再保留。
    //
    // 外部参考只有一份：`config/fflogs-top20.json` 是从 20 份国服 FFLogs parse 重放（simPriced）出来的
    // 每 120 秒威力。判定口径是「不低于 FFLogs top-20 的平均」，不是自建基线。
    private const double MinimumFflogsRatio = 1.0;

    private static CliOptions ParsedReference() => CliOptions.Parse(["eval", "--suite=reference"]);

    [Fact]
    public void TheSuiteDispatchesToTheThreeFightScenarios()
    {
        // `--suite=reference` 与其它套件走同一份 `ResolveSuite`（`eval` 与 `eval kpi` 共用）。
        var options = ParsedReference();
        Assert.Equal("reference", options.SuiteName);

        var scenarios = EvalCommand.ResolveSuite(options, "reference");
        Assert.Equal(["lindwurm", "m1s", "m2s"], scenarios.Select(scenario => scenario.Name).ToArray());

        // 与 `Selection()` 里的 `lindwurm` 同一形状：跑完整条轴、默认单目标、无控制、无禁用、无运气脚本。
        foreach (var scenario in scenarios)
        {
            Assert.Same(FightSchedules.Resolve(scenario.Name), scenario.Schedule);
            Assert.Equal(FightSchedules.DurationFor(scenario.Schedule!), scenario.DurationMs);
            Assert.False(scenario.BurstBlocked);
            Assert.False(scenario.DotBlocked);
            Assert.Equal(0UL, scenario.BannedActions);
            Assert.Null(scenario.ProcScript);
            Assert.Equal(1.0, scenario.FitnessWeight!.Value);
        }
    }

    [Fact]
    public void TheReferenceFightsAreTheThresholdFightMap()
    {
        // 集 → 副本的映射只有 `BardThresholdsCalculator.DefaultFightMap` 一处；套件的三个名字必须与
        // 它的三个值同源，否则门槛换了副本、套件还指着旧名字（KPI 门会退回 no-reference）。
        var mapFights = BardThresholdsCalculator.DefaultFightMap.Values
            .OrderBy(fight => fight, StringComparer.Ordinal).ToArray();
        var suiteFights = EpisodeScenarios.ReferenceFightNames
            .OrderBy(fight => fight, StringComparer.Ordinal).ToArray();
        Assert.Equal(mapFights, suiteFights);

        // 已落盘的门槛必须覆盖每一个参考集副本（这就是"不再打 no-reference"的直接判据）。
        var path = Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json");
        var thresholds = KpiGateThresholdsFile.LoadFile(path);
        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
            Assert.NotNull(BardKpiGateThresholds.FindFight(thresholds, fight));
    }

    [Fact]
    public void EveryReferenceFightIsJudgedAgainstTheCommittedThresholds()
    {
        // 用合成报告（每行取 R 本身 = 相等通过）钉住门的判定面：三条副本各吃到自己的门槛行，
        // 且硬项（control-violations / dot-uptime）逐副本各判一次。真实读数不在这里，在 eval kpi。
        var thresholds = KpiGateThresholdsFile.LoadFile(
            Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json"));
        var scenarios = new BardKpiGateScenario[EpisodeScenarios.ReferenceFightNames.Count];
        for (var index = 0; index < scenarios.Length; index++)
        {
            var fight = EpisodeScenarios.ReferenceFightNames[index];
            scenarios[index] = new BardKpiGateScenario(fight, HealthyReport(thresholds, fight), DotBlocked: false);
        }

        var report = BardKpiGate.Evaluate(scenarios, thresholds);
        Assert.Equal(0, report.NoReference);
        Assert.Equal(0, report.Missing);
        Assert.Equal(0, report.Regression);
        Assert.Equal(0, report.BelowMean);
        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
        {
            var rows = report.Rows.Where(row => string.Equals(row.Scenario, fight, StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(rows);
            Assert.Contains(rows, row => string.Equals(row.Status, BardKpiGate.PassStatus, StringComparison.Ordinal));
            // 硬项各一行，且与阈值无关：control-violations = 0、dot-uptime = 1.0 都通过。
            var hard = rows.Where(row => string.Equals(row.Judge, BardKpiGate.HardJudge, StringComparison.Ordinal))
                .Select(row => row.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.Equal(["control-violations", "dot-uptime"], hard);
        }
    }

    [Fact]
    public void EvalKpiAcceptsTheReferenceSuite()
    {
        // 真实分发链（三场共约 1470 模拟秒）：退出码 0 = 只读门跑通，没有因未知套件名退出 2。
        // 行级判定在上面那条纯函数用例里；这条只证明命令行收得下 `--suite=reference`。
        Assert.Equal(0, Program.Main(
        [
            "eval", "kpi", "--allow-research", "--suite=reference",
            "--thresholds=config/thresholds-7.5.json",
        ]));
    }

    [Fact]
    public void SelectionKeepsItsScenarioShapes()
    {
        // 尺子的形状不许动：名字、顺序、控制。参考集只加在 `--suite=reference` 这一支。
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var scenarios = EvalCommand.ResolveSuite(options, "selection");
        Assert.Equal(
            ["free", "burst-locked", "dot-locked", "banned", "lindwurm"],
            scenarios.Select(scenario => scenario.Name).ToArray());
        Assert.True(scenarios[1].BurstBlocked);
        Assert.True(scenarios[2].DotBlocked);
        Assert.NotEqual(0UL, scenarios[3].BannedActions);
    }

    [Fact]
    public void LindwurmKeepsUpWithTheFflogsTop20()
    {
        // 这条替换掉原来的"聚合分基线"：唯一判据是国服 FFLogs 同副本 top-20 的每 120 秒威力
        // （`config/fflogs-top20.json`，由 `fflogs-benchmark` 在同一套模拟世界里重放得出）。
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var scenarios = EvalCommand.ResolveSuite(options, "selection");
        var lindwurm = scenarios.Single(scenario => scenario.Name == "lindwurm");

        var episode = ProcScriptLoader.WithProcScript(options.Episode, ProcScriptLoader.LoadProcScript(options));
        var result = EpisodeEvaluation.Evaluate(episode, lindwurm);

        var reference = FflogsTop20.PotencyPer120s("lindwurm");
        var ours = result.TotalPotency * 120_000d / Math.Max(1, result.ActiveMs);
        Assert.True(
            ours >= reference * MinimumFflogsRatio,
            $"lindwurm 每 120 秒威力 {ours:0.0} 低于 FFLogs top-20 的 {reference:0.0}"
            + $"（potency={result.TotalPotency:0}, active={result.ActiveMs}ms）");
    }

    [Fact]
    public void ThresholdsAreFflogsStatisticsNotOurOwnBaseline()
    {
        // 门槛文件必须逐副本、逐指标都来自 FFLogs 统计：每个副本的样本数达到 `minSamples`，
        // 参与判定的每一项都带 `n`、`r` 与 95 % bootstrap 区间，被掩码的项不许带判定
        // （否则就是拿"没有参考"冒充参考）。公式哈希也要与当前计算面一致，否则那份统计
        // 与我们的读数是两套口径，比不出东西。
        var path = Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json");
        var thresholds = KpiGateThresholdsFile.LoadFile(path);

        Assert.Equal(BardKpiCalculator.FormulaSurfaceHash(), thresholds.FormulaHash);

        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
        {
            var row = BardKpiGateThresholds.FindFight(thresholds, fight);
            Assert.NotNull(row);
            Assert.True(
                row!.Samples >= thresholds.MinSamples,
                $"fight '{fight}' 只有 {row.Samples} 份 parse，低于 minSamples={thresholds.MinSamples}");
            Assert.Equal(BardKpiReferenceSetFor(fight), row.Set);

            foreach (var metric in row.Metrics)
            {
                if (string.Equals(metric.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                    continue;

                Assert.True(metric.N >= thresholds.MinSamples, $"'{fight}/{metric.Id}' 的样本数 {metric.N}");
                Assert.NotNull(metric.R);
                Assert.NotNull(metric.Ci95Low);
                Assert.NotNull(metric.Ci95High);
                Assert.True(metric.Ci95Low!.Value <= metric.R!.Value, $"'{fight}/{metric.Id}' 的 ci95Low 高于均值");
                Assert.True(metric.R.Value <= metric.Ci95High!.Value, $"'{fight}/{metric.Id}' 的 ci95High 低于均值");
            }

            foreach (var action in row.PerAction)
            {
                if (string.Equals(action.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                    continue;
                Assert.True(action.N >= thresholds.MinSamples, $"'{fight}/{action.Metric}[{action.Action}]' 的样本数 {action.N}");
                Assert.NotNull(action.R);
                Assert.NotNull(action.Ci95Low);
                Assert.NotNull(action.Ci95High);
                Assert.True(action.Ci95Low!.Value <= action.R!.Value, $"'{fight}/{action.Metric}[{action.Action}]' 的 ci95Low 高于均值");
                Assert.True(action.R.Value <= action.Ci95High!.Value, $"'{fight}/{action.Metric}[{action.Action}]' 的 ci95High 低于均值");
            }
        }
    }

    // 每个副本对应哪一份 FFLogs 参考集：与 `BardThresholdsCalculator` 的映射一致，
    // 改映射必须同时改这里，否则门槛文件可以悄悄换成另一个副本的统计。
    private static string BardKpiReferenceSetFor(string fight) => fight switch
    {
        "m1s" => "reference-101",
        "m2s" => "reference-102",
        _ => "reference",
    };

    // 合成"健康报告"：把这份门槛里参与判定的行都填成 R（单侧判定的相等点），另补两条硬项。
    // 目的只是让门把三条副本都判一遍，不声称任何真实读数。
    private static BardKpiReport HealthyReport(BardThresholds thresholds, string fight)
    {
        var thresholdsFight = BardKpiGateThresholds.FindFight(thresholds, fight)
            ?? throw new InvalidOperationException($"no thresholds for fight '{fight}'.");
        var metrics = new List<BardKpiMetric>(thresholdsFight.Metrics.Count + 2);
        foreach (var row in thresholdsFight.Metrics)
        {
            if (!string.Equals(row.Judge, BardThresholdsJudge.Metric, StringComparison.Ordinal)
                || !string.Equals(row.Status, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
                || row.R is not { } reference)
            {
                continue;
            }

            metrics.Add(BardKpiMetric.Measured(row.Id, DirectionOf(row.Direction, row.Id), reference, row.Unit));
        }

        metrics.Add(BardKpiMetric.Measured("control-violations", BardKpiDirection.Lower, 0, "count"));
        metrics.Add(BardKpiMetric.Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio"));

        var perAction = new List<BardKpiActionMetric>(thresholdsFight.PerAction.Count);
        foreach (var row in thresholdsFight.PerAction)
        {
            if (!string.Equals(row.Judge, BardThresholdsJudge.PerAction, StringComparison.Ordinal)
                || !string.Equals(row.Status, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
                || row.Action is null
                || row.R is not { } reference)
            {
                continue;
            }

            perAction.Add(new BardKpiActionMetric(row.Metric, row.Action, reference, row.Unit));
        }

        return new BardKpiReport
        {
            Scenario = fight,
            FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
            Metrics = metrics,
            PerAction = perAction,
        };
    }

    private static BardKpiDirection DirectionOf(string direction, string id) => direction switch
    {
        "higher" => BardKpiDirection.Higher,
        "lower" => BardKpiDirection.Lower,
        _ => throw new InvalidDataException($"threshold row '{id}' has direction '{direction}'."),
    };
}
