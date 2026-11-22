using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 参考集套件（`--suite=reference`）：三条实战轴 `lindwurm` / `m1s` / `m2s`，场景名与
/// `config/thresholds-*.json` 的 `fights[].fight` 同名，所以 `eval kpi --thresholds` 能逐副本判相对门槛，
/// 不再只判 `lindwurm`。
///
/// 本类钉三件事：套件的形状、三条副本与 `BardThresholdsCalculator.DefaultFightMap` 同源且都被落盘门槛覆盖、
/// 真实分发链（`eval kpi --suite=reference`）能跑到退出码 0。
/// </summary>
public class ReferenceSuiteTests
{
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
