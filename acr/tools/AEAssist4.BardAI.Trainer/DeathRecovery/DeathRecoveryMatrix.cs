using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡恢复的离线诊断矩阵（`death-recovery` 子命令）：默认 3 boss × 8 死亡时刻 × 1/2 目标；
/// `--matrix=extended` 换成 3 boss × 9 死亡时刻 × 3 死亡时长 × 4 战斗长度 × 1/2 目标（轴见
/// <see cref="DeathRecoveryAxes"/>）。
///
/// 每格跑两次 episode，共用同一个 30 秒观察窗（复活边起算）：死亡场 + 同轴无死亡孪生（按轴缓存，一轴一场）。
/// 指标：`PostResurrectionPotency / twin.WindowPotency[复活边]`、恢复所需 GCD、复活后 10 秒内重开的爆发发数、
/// 死亡/复活边沿计数、终章层数、孪生目标值与 `lossVsTwin`、DoT 停摆毫秒。
///
/// 五条门（任一格失败退出码 1）：`death-edge`（DeathCount == 1 && ResurrectionCount == 1）、
/// `recovery-incomplete`、`recovery-over-budget`（120 秒预算）、`burst-held`（结束时仍按着爆发门）、
/// `reopened-burst`（`BurstJustOpened` 相位下 `reopenedBurst != 0`）。
/// 比值、recoveryGcds、songDeferred、songDelay、coda、lossVsTwin、dotDowntimeMs 只作诊断，不进任何门。
/// </summary>
internal static class DeathRecoveryMatrix
{
    /// <summary>`--death-ms` 的默认值：8 秒躺地。</summary>
    internal const int DefaultDeathWindowMs = 8_000;

    /// <summary>"复活后重开爆发"的观察窗：复活边之后的 10 秒。</summary>
    internal const int ReopenWindowMs = 10_000;

    /// <summary>`--out` 没给时的默认落点（`report.md` / `report.json` 写在它下面）。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/death-recovery";

    /// <summary>离线对照臂 `3g100`，不是生产口径（生产与 `eval` / `trace` 默认 `--opener=none`）；
    /// 矩阵固定用它只为各期读数可比。</summary>
    internal const string OpenerName = "3g100";

    /// <summary>默认矩阵的 boss 轴（`Schedules/*.json` 的 id；顺序就是报告顺序）。</summary>
    internal static IReadOnlyList<string> DefaultBosses { get; } = ["lindwurm", "m1s", "m2s"];

    /// <summary>跑整个矩阵，打印 markdown、写报告，返回进程退出码（有任何失败格 = 1）。</summary>
    internal static int Run(CliOptions options)
    {
        // boss 轴是数据文件：先注册再 Resolve（`CliOptions.Parse` 已经加载过一遍，这里幂等）。
        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

        var bossIds = options.BossList ?? DefaultBosses;
        var extended = DeathRecoveryAxes.IsExtended(options.Matrix);
        var deathTimes = extended ? DeathRecoveryAxes.ExtendedDeathTimesMs : DeathRecoveryAxes.DefaultDeathTimesMs;
        // 默认矩阵只有 `--death-ms` 一个死亡时长；扩展矩阵把死亡时长本身当轴。
        IReadOnlyList<int> deathWindows = extended
            ? DeathRecoveryAxes.ExtendedDeathWindowMs
            : [options.DeathWindowMs];
        // 默认矩阵没有"战斗长度"这根轴（长度由 `EpisodeDurationMs` 的 125 秒尾巴决定，记 0）；
        // 扩展矩阵逐格给一个战斗长度。
        IReadOnlyList<int> lengths = extended ? DeathRecoveryAxes.ExtendedLengthsMs : [0];
        var windowStarts = deathTimes
            .SelectMany(deathAtMs => deathWindows.Select(windowMs => deathAtMs + windowMs))
            .Distinct()
            .Order()
            .ToArray();

        var planned = bossIds.Count * deathTimes.Count * deathWindows.Count * lengths.Count * 2;
        var cellPlans = new List<CellPlan>(planned);
        var twinPlanList = new List<TwinPlan>();
        var twinPlanSeen = new HashSet<(string Boss, int Targets, int EpisodeMs)>();
        foreach (var bossId in bossIds)
        {
            var schedule = FightSchedules.Resolve(bossId);
            var totalLengthMs = DeathScheduleFactory.TotalLengthMs(schedule);
            foreach (var deathAtMs in deathTimes)
            {
                foreach (var deathWindowMs in deathWindows)
                {
                    foreach (var lengthMs in lengths)
                    {
                        // 这一格的有效长度：扩展矩阵按轴给的战斗长度截断（不超过 boss 声明总长）；
                        // 默认矩阵按"死亡 + 125 秒尾巴"截断（老口径，一格都不变）。
                        var capacityMs = lengthMs > 0 ? Math.Min(lengthMs, totalLengthMs) : totalLengthMs;
                        var episodeMs = lengthMs > 0
                            ? (int)capacityMs
                            : DeathScheduleFactory.EpisodeDurationMs(schedule, deathAtMs, deathWindowMs);
                        // 恢复预算从复活边起算 120 秒：这一格的长度装不下就没有可量的那一格，是唯一的跳过理由。
                        var requiredMs = deathAtMs + deathWindowMs + DeathScheduleFactory.RecoveryBudgetMs;
                        if (capacityMs < requiredMs)
                        {
                            for (var targetCount = 1; targetCount <= 2; targetCount++)
                            {
                                var skippedCell = new DeathRecoveryCell
                                {
                                    Boss = bossId,
                                    TargetCount = targetCount,
                                    DeathAtMs = deathAtMs,
                                    DeathWindowMs = deathWindowMs,
                                    Skipped = true,
                                    SkipReason = extended
                                        ? $"episode length {capacityMs}ms < death {deathAtMs}ms + death window "
                                          + $"{deathWindowMs}ms + recovery budget "
                                          + $"{DeathScheduleFactory.RecoveryBudgetMs}ms"
                                        : $"boss length {totalLengthMs}ms < death {deathAtMs}ms + death window "
                                          + $"{deathWindowMs}ms + recovery budget "
                                          + $"{DeathScheduleFactory.RecoveryBudgetMs}ms",
                                };
                                cellPlans.Add(new CellPlan(
                                    bossId, schedule, deathAtMs, deathWindowMs, targetCount, episodeMs, capacityMs,
                                    SkippedCell: skippedCell));
                            }

                            continue;
                        }

                        // 这一根轴要给孪生喂的全部观察窗：本 boss、本长度下所有复活边（截到本场长度内）。
                        var axisWindowStarts = windowStarts
                            .Where(startMs => startMs + DeathScheduleFactory.RecoveryWindowMs <= episodeMs)
                            .ToArray();
                        for (var targetCount = 1; targetCount <= 2; targetCount++)
                        {
                            var twinKey = (bossId, targetCount, episodeMs);
                            if (twinPlanSeen.Add(twinKey))
                                twinPlanList.Add(new TwinPlan(bossId, schedule, targetCount, episodeMs, axisWindowStarts));
                            cellPlans.Add(new CellPlan(
                                bossId, schedule, deathAtMs, deathWindowMs, targetCount, episodeMs, capacityMs,
                                SkippedCell: null));
                        }
                    }
                }
            }
        }

        // 两段按索引并行：先并行计算去重后的全部无死亡孪生，再并行计算全部死亡格，
        // 主线程按原嵌套循环顺序打印与聚合，保证 100% 确定性。
        var workers = Math.Clamp(options.Threads, 1, Environment.ProcessorCount);
        var twinResults = ReplicaReplay.Run(
            twinPlanList.Count,
            workers,
            index =>
            {
                var plan = twinPlanList[index];
                return RunTwin(plan.Schedule, plan.TargetCount, plan.EpisodeMs, plan.WindowStarts);
            });
        var twins = new DeathRecoveryTwinCache();
        for (var index = 0; index < twinPlanList.Count; index++)
        {
            var plan = twinPlanList[index];
            var result = twinResults[index];
            twins.GetOrRun(plan.BossId, plan.TargetCount, plan.EpisodeMs, () => result);
        }

        var computedCells = ReplicaReplay.Run(
            cellPlans.Count,
            workers,
            index =>
            {
                var plan = cellPlans[index];
                if (plan.SkippedCell is not null)
                    return plan.SkippedCell;
                var twin = twins.GetOrRun(plan.BossId, plan.TargetCount, plan.EpisodeMs,
                    static () => throw new InvalidOperationException("twin missing from precomputed cache"));
                return RunCell(
                    plan.BossId,
                    plan.Schedule,
                    plan.DeathAtMs,
                    plan.DeathWindowMs,
                    plan.TargetCount,
                    plan.EpisodeMs,
                    twin);
            });

        var cells = new List<DeathRecoveryCell>(computedCells.Length);
        for (var i = 0; i < computedCells.Length; i++)
        {
            var plan = cellPlans[i];
            var cell = computedCells[i];
            var displayIndex = i + 1;
            if (cell.Skipped)
            {
                Console.WriteLine(
                    extended
                        ? $"[{displayIndex}/{planned}] {plan.BossId} deathMs={plan.DeathAtMs} deathWin={plan.DeathWindowMs} "
                          + $"length={plan.CapacityMs} targets={plan.TargetCount} skipped"
                        : $"[{displayIndex}/{planned}] {plan.BossId} deathMs={plan.DeathAtMs} targets={plan.TargetCount} skipped");
            }
            else
            {
                Console.WriteLine(
                    $"[{displayIndex}/{planned}] {plan.BossId} deathMs={plan.DeathAtMs} "
                    + (extended ? $"deathWin={plan.DeathWindowMs} len={plan.EpisodeMs} " : string.Empty)
                    + $"targets={plan.TargetCount} phase={cell.PhaseName} "
                    + $"ratio={(cell.Ratio is { } value ? value.ToString("0.###", CultureInfo.InvariantCulture) : "n/a")} "
                    + $"recoveryGcds={cell.RecoveryGcds} reopened={cell.ReopenedBurst} "
                    + $"worldGcds={cell.WorldRecoveryGcds} "
                    + $"dotDown={cell.DotDowntimeMs}ms "
                    + $"windowPost={cell.DeathWindowPotency.ToString("0.#", CultureInfo.InvariantCulture)} "
                    + $"coda={cell.CodaAtRf}{(cell.CodaHeldAtRf ? "(held)" : string.Empty)} "
                    + $"loss={(cell.LossVsTwin is { } loss ? loss.ToString("0.##", CultureInfo.InvariantCulture) : "untested")} "
                    + (cell.Failed ? $"FAIL({string.Join(',', cell.FailedGates)})" : "pass"));
            }

            cells.Add(cell);
        }

        Console.WriteLine();
        Console.WriteLine(DeathRecoveryReport.BuildMarkdown(cells, options.CommandLine, options.DeathWindowMs));

        var outputDirectory = options.OutputPath ?? DefaultOutputDirectory;
        DeathRecoveryReport.WriteFiles(cells, outputDirectory, options.CommandLine, options.DeathWindowMs);

        var run = cells.Count(cell => !cell.Skipped);
        var failed = cells.Count(cell => cell.Failed);
        Console.WriteLine($"result: {(failed == 0 ? "PASS" : "FAIL")} ({run} cells run, {cells.Count - run} skipped, {failed} failed)");
        Console.WriteLine(
            $"twins: {twins.Count} axes run, {cells.Count(cell => !cell.Skipped && !cell.HasLoss)} cells UNTESTED");
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, DeathRecoveryReport.MarkdownFileName))}");
        Console.WriteLine($"report: {Path.GetFullPath(Path.Combine(outputDirectory, DeathRecoveryReport.JsonFileName))}");
        return failed == 0 ? 0 : 1;
    }

    // 无死亡孪生：同 boss 轴、同目标数、同长度、同运气脚本，只去掉死亡段。
    // 观察窗一次给全（同一根轴下所有复活边），这样同一份结果能给该轴下的每一格供数。
    private static DeathRecoveryTwin RunTwin(
        FightSchedule schedule,
        int targetCount,
        int durationMs,
        IReadOnlyList<long> windowStarts)
    {
        try
        {
            var baselineSchedule = DeathScheduleFactory.BuildBaseline(schedule, targetCount);
            var watchWindows = windowStarts
                .Select(startMs => (StartMs: startMs, EndMs: startMs + DeathScheduleFactory.RecoveryWindowMs))
                .ToList();
            var opener = BardAiRotationEntry.OpenerPlanKey(OpenerName);
            var result = new BardEpisodeRunner(BardPolicy.Create(), opener).Run(
                new EpisodeOptions(DurationMs: durationMs, Schedule: baselineSchedule, WatchWindows: watchWindows),
                new EpisodeScenario("death-matrix-baseline"));

            var potencies = new Dictionary<long, double>(watchWindows.Count);
            for (var window = 0; window < watchWindows.Count && window < result.WindowPotency.Count; window++)
                potencies[watchWindows[window].StartMs] = result.WindowPotency[window];

            return new DeathRecoveryTwin
            {
                Objective = result.ObjectiveValue,
                WindowPotency = potencies,
            };
        }
        catch (Exception exception)
        {
            // 孪生跑不起来 = 这一格的损失没量到（UNTESTED），不是"损失 0"。
            return new DeathRecoveryTwin { Failure = $"{exception.GetType().Name}: {exception.Message}" };
        }
    }

    // 一格：死亡场 + 读数。孪生由调用方按轴缓存后传进来。
    private static DeathRecoveryCell RunCell(
        string bossId,
        FightSchedule schedule,
        long deathAtMs,
        int deathWindowMs,
        int targetCount,
        int episodeMs,
        DeathRecoveryTwin twin)
    {
        var deathSchedule = DeathScheduleFactory.BuildDeath(schedule, deathAtMs, deathWindowMs, targetCount);
        var resurrectedAtMs = deathAtMs + deathWindowMs;
        // 两场用同一个观察窗：同一段 30 秒的原始威力差分才是同口径。
        IReadOnlyList<(long StartMs, long EndMs)> watchWindows =
            [(resurrectedAtMs, resurrectedAtMs + DeathScheduleFactory.RecoveryWindowMs)];
        var opener = BardAiRotationEntry.OpenerPlanKey(OpenerName);

        var policy = BardPolicy.Create();
        var result = new BardEpisodeRunner(policy, opener).Run(
            new EpisodeOptions(DurationMs: episodeMs, Schedule: deathSchedule, WatchWindows: watchWindows),
            new EpisodeScenario("death-matrix"));

        var baselinePotency = twin.PotencyAt(resurrectedAtMs);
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

        var objective = result.ObjectiveValue;
        var loss = twin.Usable ? twin.Objective!.Value - objective : (double?)null;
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
            SongHoleMs = policy.RecoverySongPlan.SongHoleMs,
            WmAlignErrMs = policy.RecoverySongPlan.WmAlignErrMs,
            DotDowntimeMs = result.Observability.DotDowntimeMs,
            BurstOverlapS = policy.BurstOverlapS,
            CodaAtRf = policy.CodaAtRf,
            CodaHeldAtRf = policy.CodaHeldAtRf,
            CodaAtCast = policy.CodaAtCast,
            KeptSongMs = policy.RecoverySongPlan.KeptSong
                ? policy.RecoverySongPlan.KeptSongRemainingMs
                : 0,
            SongDelayMs = policy.RecoverySongPlan.StartDelayMs,
            Objective = objective,
            TwinObjective = twin.Usable ? twin.Objective : null,
            LossVsTwin = loss,
            Untested = twin.Usable
                ? null
                : twin.Failure ?? "twin objective is not positive",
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

    private readonly record struct TwinPlan(
        string BossId,
        FightSchedule Schedule,
        int TargetCount,
        int EpisodeMs,
        long[] WindowStarts);

    private readonly record struct CellPlan(
        string BossId,
        FightSchedule Schedule,
        long DeathAtMs,
        int DeathWindowMs,
        int TargetCount,
        int EpisodeMs,
        long CapacityMs,
        DeathRecoveryCell? SkippedCell);
}
