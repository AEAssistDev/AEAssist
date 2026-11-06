using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2.5 的离线诊断矩阵（`death-recovery` 子命令）：**3 个 boss × 8 个死亡时刻 × 1/2 目标**。
///
/// 每一格跑两次 episode，共用同一个 30 秒观察窗（复活边起算）：
/// 1. 死亡场：把 `[t, t+deathMs)` 钉成 <see cref="FightWindow.PlayerDead"/>（死亡优先、裁掉重叠段）；
/// 2. 无死亡基线：同 boss / 同目标数 / 同时长，**只去掉死亡段**。
///
/// 指标：`PostResurrectionPotency / baseline.WindowPotency[0]`（同口径的原始威力差分）、
/// 策略侧恢复所需 GCD、复活后 10 秒内重开的爆发发数、死亡/复活边沿计数。
///
/// 门（逐格与汇总检查，任一格失败退出码 1）：
/// * `death-edge`：`DeathCount == 1 && ResurrectionCount == 1`（策略真的看到了唯一的死亡/复活边）；
/// * `recovery-incomplete`：恢复未完成（`recoveryElapsedMs < 0`）；
/// * `recovery-over-budget`：恢复时间超过 120 秒预算（`recoveryElapsedMs > RecoveryBudgetMs`）；
/// * `burst-held`：推演结束时仍按着爆发门（`policy.BurstSwitchesHeld` 说明 120 秒内未回到正常循环）；
/// * `reopened-burst`：`BurstJustOpened` 相位下在复活后 10 秒内重开爆发（`reopenedBurst != 0`）。
/// 注：30s post/baseline ratio、recoveryGcds、songDeferred 仅作诊断信息（informational），不进门。
/// 任一格失败退出码 1。**诊断不改策略**：失败就失败，不调门限、不改权重。
/// </summary>
internal static class DeathRecoveryMatrix
{
    /// <summary>`--death-ms` 的默认值：8 秒躺地（与计划里的死亡轴同量级）。</summary>
    internal const int DefaultDeathWindowMs = 8_000;

    /// <summary>"复活后重开爆发"的观察窗：复活边之后的 10 秒。</summary>
    internal const int ReopenWindowMs = 10_000;

    /// <summary>`--out` 没给时的默认落点（`report.md` / `report.json` 写在它下面）。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/death-recovery";

    /// <summary>起手 plan：与 `eval` / `trace` 的默认臂一致（生产 3G100 序列）。</summary>
    internal const string OpenerName = "3g100";

    /// <summary>默认矩阵的 boss 轴（`Schedules/*.json` 的 id；顺序就是报告顺序）。</summary>
    internal static IReadOnlyList<string> DefaultBosses { get; } = ["lindwurm", "m1s", "m2s"];

    /// <summary>默认矩阵的死亡时刻（毫秒）。</summary>
    internal static IReadOnlyList<long> DeathTimesMs { get; } = [0, 30_000, 60_000, 100_000, 120_000, 130_000, 180_000, 300_000];

    /// <summary>跑整个矩阵，打印 markdown、写报告，返回进程退出码（有任何失败格 = 1）。</summary>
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
        var deathWindowMs = options.DeathWindowMs;
        var cells = new List<DeathRecoveryCell>(bossIds.Count * DeathTimesMs.Count * 2);
        var planned = bossIds.Count * DeathTimesMs.Count * 2;
        var index = 0;
        foreach (var bossId in bossIds)
        {
            var schedule = FightSchedules.Resolve(bossId);
            var totalLengthMs = DeathScheduleFactory.TotalLengthMs(schedule);
            foreach (var deathAtMs in DeathTimesMs)
            {
                for (var targetCount = 1; targetCount <= 2; targetCount++)
                {
                    index++;
                    // 恢复预算从复活边（`t + deathMs`）起算 120 秒：总长不够就没有可量的那一格。
                    var requiredMs = deathAtMs + deathWindowMs + DeathScheduleFactory.RecoveryBudgetMs;
                    if (totalLengthMs < requiredMs)
                    {
                        Console.WriteLine(
                            $"[{index}/{planned}] {bossId} deathMs={deathAtMs} targets={targetCount} skipped");
                        cells.Add(new DeathRecoveryCell
                        {
                            Boss = bossId,
                            TargetCount = targetCount,
                            DeathAtMs = deathAtMs,
                            DeathWindowMs = deathWindowMs,
                            Skipped = true,
                            SkipReason = $"boss length {totalLengthMs}ms < death {deathAtMs}ms + death window "
                                         + $"{deathWindowMs}ms + recovery budget "
                                         + $"{DeathScheduleFactory.RecoveryBudgetMs}ms",
                        });
                        continue;
                    }

                    var cell = RunCell(weights, bossId, schedule, deathAtMs, deathWindowMs, targetCount);
                    Console.WriteLine(
                        $"[{index}/{planned}] {bossId} deathMs={deathAtMs} targets={targetCount} "
                        + $"phase={cell.PhaseName} ratio={(cell.Ratio is { } value ? value.ToString("0.###", CultureInfo.InvariantCulture) : "n/a")} "
                        + $"recoveryGcds={cell.RecoveryGcds} reopened={cell.ReopenedBurst} "
                        + $"worldGcds={cell.WorldRecoveryGcds} windowPost={cell.DeathWindowPotency.ToString("0.#", CultureInfo.InvariantCulture)} "
                        + (cell.Failed ? $"FAIL({string.Join(',', cell.FailedGates)})" : "pass"));
                    cells.Add(cell);
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine(DeathRecoveryReport.BuildMarkdown(cells, options.CommandLine, weightsLabel, deathWindowMs));

        var outputDirectory = options.OutputPath ?? DefaultOutputDirectory;
        DeathRecoveryReport.WriteFiles(cells, outputDirectory, options.CommandLine, weightsLabel, deathWindowMs);

        var run = cells.Count(cell => !cell.Skipped);
        var failed = cells.Count(cell => cell.Failed);
        Console.WriteLine($"result: {(failed == 0 ? "PASS" : "FAIL")} ({run} cells run, {cells.Count - run} skipped, {failed} failed)");
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, DeathRecoveryReport.MarkdownFileName))}");
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, DeathRecoveryReport.JsonFileName))}");
        return failed == 0 ? 0 : 1;
    }

    // 一格：死亡场 + 同口径无死亡基线。两场各自一份策略实例（策略的跨帧死亡状态不能串场）。
    private static DeathRecoveryCell RunCell(
        float[] weights, string bossId, FightSchedule schedule, long deathAtMs, int deathWindowMs, int targetCount)
    {
        var deathSchedule = DeathScheduleFactory.BuildDeath(schedule, deathAtMs, deathWindowMs, targetCount);
        var baselineSchedule = DeathScheduleFactory.BuildBaseline(schedule, targetCount);
        var durationMs = DeathScheduleFactory.EpisodeDurationMs(schedule, deathAtMs, deathWindowMs);
        var resurrectedAtMs = deathAtMs + deathWindowMs;
        // 两场用**同一个**观察窗：同一段 30 秒的原始威力差分才是同口径。
        IReadOnlyList<(long StartMs, long EndMs)> watchWindows =
            [(resurrectedAtMs, resurrectedAtMs + DeathScheduleFactory.RecoveryWindowMs)];
        var opener = BardAiRotationEntry.OpenerPlanKey(OpenerName);

        var policy = BardPolicy.Create(weights);
        var result = new BardEpisodeRunner(policy, opener).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: deathSchedule, WatchWindows: watchWindows),
            new EpisodeScenario("death-matrix"));

        var baseline = new BardEpisodeRunner(
            BardPolicy.Create(weights), opener).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: baselineSchedule, WatchWindows: watchWindows),
            new EpisodeScenario("death-matrix-baseline"));

        var baselinePotency = baseline.WindowPotency.Count > 0 ? baseline.WindowPotency[0] : 0d;
        var postPotency = result.PostResurrectionPotency;
        var deathWindowPotency = result.WindowPotency.Count > 0 ? result.WindowPotency[0] : 0d;
        double? ratio = baselinePotency > 0d ? postPotency / baselinePotency : null;
        var (reopenedBurst, reopenedActions) = CountReopenedBurst(result.Trace, resurrectedAtMs);
        var phase = policy.BurstPhaseAtDeath;
        var recoveryElapsedMs = policy.RecoveryCompletedAtMs == long.MinValue
            ? -1
            : policy.RecoveryCompletedAtMs - resurrectedAtMs;
        var failedGates = new List<string>(4);
        if (policy.DeathCount != 1 || policy.ResurrectionCount != 1)
            failedGates.Add("death-edge");
        if (recoveryElapsedMs < 0)
            failedGates.Add("recovery-incomplete");
        else if (recoveryElapsedMs > DeathScheduleFactory.RecoveryBudgetMs)
            failedGates.Add("recovery-over-budget");
        // 推演跑到复活边 + 125 秒；结束时还按着爆发门说明 120 秒内没回到正常循环。
        if (policy.BurstSwitchesHeld)
            failedGates.Add("burst-held");
        if (phase == BardBurstPhase.BurstJustOpened && reopenedBurst != 0)
            failedGates.Add("reopened-burst");

        return new DeathRecoveryCell
        {
            Boss = bossId,
            TargetCount = targetCount,
            DeathAtMs = deathAtMs,
            DeathWindowMs = deathWindowMs,
            Phase = phase,
            ResurrectedAtMs = resurrectedAtMs,
            PolicyDeathAtMs = policy.DeathAtMs,
            PolicyResurrectedAtMs = policy.ResurrectedAtMs,
            PostPotency = postPotency,
            BaselinePotency = baselinePotency,
            Ratio = ratio,
            DeathWindowPotency = deathWindowPotency,
            WorldRecoveryGcds = result.PostResurrectionGcds,
            RecoveryGcds = policy.RecoveryGcds,
            RecoveryElapsedMs = recoveryElapsedMs,
            BurstHeldAtEnd = policy.BurstSwitchesHeld,
            ReopenedBurst = reopenedBurst,
            SongDeferred = policy.RecoverySongDeferred,
            ReopenedActions = reopenedActions,
            DeathCount = policy.DeathCount,
            ResurrectionCount = policy.ResurrectionCount,
            FailedGates = failedGates,
        };
    }

    // 复活后 10 秒内的爆发开关提交。三件开关 = 猛者 / 战斗之声 / 光明神（与 `BardPolicy.IsBurstSwitch` 同一条）。
    // 只读 trace：这一格是不是"刚开完就死"由 `BurstPhaseAtDeath` 判，重开只看事实。
    private static (int Count, List<string> Actions) CountReopenedBurst(
        IReadOnlyList<EpisodeTrace> trace, long resurrectedAtMs)
    {
        var actions = new List<string>(2);
        var endMs = resurrectedAtMs + ReopenWindowMs;
        foreach (var entry in trace)
        {
            if (entry.AtMs < resurrectedAtMs || entry.AtMs >= endMs)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (action is not (BardAction.RagingStrikes or BardAction.BattleVoice or BardAction.RadiantFinale))
                continue;
            actions.Add($"{entry.AtMs}ms:{BardActions.Of(action).Key.Value}");
        }

        return (actions.Count, actions);
    }
}

