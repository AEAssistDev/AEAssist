using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P4 的 `ogcd-loss` 子命令：每个 boss 跑**一场默认臂**，打印并落盘 `SecondOgcd` 的
/// planned / recovered / replaced / lost 与按动作的分桶。
///
/// <para>
/// 默认臂与 `eval --schedule=&lt;boss&gt;` 同装配：同一份权重、生产起手 `3g100`、pull 跑道、
/// `Model + Beam 8/8 + WindowPlan.Auto + SongPlan.Auto`、时长 `FightSchedules.DurationFor`。
/// 只跑**无手动控制**的那一面（free）；不带死亡、不换开关、不加任何 hook。
/// </para>
///
/// <para>
/// `--targets=1|2`：1（默认）= 沿用 boss 轴自己的目标声明；2 = 与 `death-recovery` 同一套
/// <see cref="DeathScheduleFactory.BuildBaseline"/> 构造（两个对称 `focus`）。两条路都只跑一场，
/// 没有矩阵，所以 2 目标的成本与 1 目标相同。
/// </para>
///
/// <para>
/// **只读**：诊断挂在策略上只记账，不改决策/权重/搜索缓冲；报告写 `report.md` 与 `report.json`。
/// </para>
/// </summary>
internal static class OgcdLossRunner
{
    /// <summary>`--out` 没给时的默认落点（`report.md` / `report.json` 写在它下面）。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/ogcd-loss";

    /// <summary>起手 plan：与 `eval` / `death-recovery` 的默认臂一致（生产 3G100 序列）。</summary>
    internal const string OpenerName = "3g100";

    /// <summary>默认 boss 轴（`Schedules/*.json` 的 id；顺序就是报告顺序）。</summary>
    internal static IReadOnlyList<string> DefaultBosses { get; } = ["lindwurm", "m1s", "m2s"];

    /// <summary>跑全部 boss，打印 markdown、写报告，返回进程退出码（诊断没有门，恒 0）。</summary>
    internal static int Run(CliOptions options)
    {
        var weights = options.WeightsPath is { } path
            ? GenomeLoader.LoadWeights(path)
            : BardTuning.Prior.ToWeights();
        var weightsLabel = options.WeightsPath ?? "<prior>";

        // boss 轴是数据文件：先注册再 Resolve（`CliOptions.Parse` 已经加载过一遍，这里幂等）。
        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

        var bossIds = options.BossList ?? DefaultBosses;
        var targetCount = options.OgcdLossTargets;
        var rows = new List<OgcdLossRow>(bossIds.Count);
        var opener = BardAiRotationEntry.OpenerPlanKey(OpenerName);
        for (var index = 0; index < bossIds.Count; index++)
        {
            var bossId = bossIds[index];
            var schedule = FightSchedules.Resolve(bossId);
            // 目标数只换目标表：1 目标沿用 boss 轴声明，2 目标换成两个对称 focus（与 P2.5 同一套构造）。
            var runSchedule = DeathScheduleFactory.BuildBaseline(schedule, targetCount);
            // 时长与 `eval --schedule=<boss>` 同一条推算（没给 --episode-ms 时由时间轴定）。
            var durationMs = FightSchedules.DurationFor(schedule);

            // T3：`SecondOgcd` 的落点记账在训练器侧（发布包只留接缝），每个 boss 一份新实现。
            var observer = new BardOgcdCommitDiagnostics();
            var episode = new EpisodeOptions(DurationMs: durationMs, Schedule: runSchedule);
            var policy = BardPolicy.Create(episode.ToPolicyOptions(weights) with { OgcdCommitObserver = observer });
            var result = new BardEpisodeRunner(policy, opener).Run(
                episode,
                new EpisodeScenario("ogcd-loss"));
            var report = observer.BuildReport();
            var row = new OgcdLossRow
            {
                Boss = bossId,
                TargetCount = targetCount,
                DurationMs = durationMs,
                GcdSubmissions = result.GcdSubmissions,
                OgcdSubmissions = result.OgcdSubmissions,
                ObjectiveValue = result.ObjectiveValue,
                Report = report,
            };
            rows.Add(row);
            var stats = report.Total;
            Console.WriteLine(
                $"[{index + 1}/{bossIds.Count}] {bossId} targets={targetCount} cycles={report.Cycles} "
                + $"planned={stats.Planned} recovered={stats.Recovered} replaced={stats.Replaced} lost={stats.Lost} "
                + $"lostRate={stats.LostRate.ToString("0.0%", CultureInfo.InvariantCulture)}");
        }

        Console.WriteLine();
        Console.WriteLine(OgcdLossReport.BuildMarkdown(rows, options.CommandLine, weightsLabel, targetCount));

        var outputDirectory = options.OutputPath ?? DefaultOutputDirectory;
        OgcdLossReport.WriteFiles(rows, outputDirectory, options.CommandLine, weightsLabel, targetCount);
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, OgcdLossReport.MarkdownFileName))}");
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, OgcdLossReport.JsonFileName))}");
        return 0;
    }
}
