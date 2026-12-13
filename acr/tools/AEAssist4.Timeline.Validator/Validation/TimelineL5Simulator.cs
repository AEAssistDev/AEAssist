using System.Numerics;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>
/// L5 校验器（多路径离线仿真）：
/// 使用 <see cref="SimulatedCombatWorld"/> + <see cref="EncounterPhaseTracker"/> +
/// <see cref="TimelineInterpreter"/> + 真实 ACR 包，自动生成并执行快杀、慢杀、
/// 随机分支/乱序池排列及 ±300ms 时序扰动轨迹，并与无时间轴基线对照 DPS 回归。
/// </summary>
public static class TimelineL5Simulator
{
    private const ulong PlayerObjectId = 1;
    private const ulong BossObjectId = 10;
    private const uint BossMaxHp = 10_000_000;
    private const long StepMs = 100;

    /// <summary>执行 L5 多路径离线仿真校验（<paramref name="fastMode"/> 为 <c>true</c> 时仅跑基准 + 主正常轨迹）。</summary>
    public static (List<ValidationFinding> Findings, Dictionary<string, double> Metrics) Simulate(
        ParsedValidationContext context,
        TimelinePublication? publication,
        string? encounterJson,
        string? jobJson,
        string? acrDir,
        string? jobOrigin,
        bool fastMode = false)
    {
        var findings = new List<ValidationFinding>();
        var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
        var origin = jobOrigin ?? "<l5>";

        if (context.Schedule is not { } schedule)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L5,
                ValidationSeverity.Warning,
                "L5-NO-SCHEDULE",
                "Skipped L5 simulation because no encounter schedule is present.",
                origin));
            return (findings, metrics);
        }

        // 若无职业轴（仅副本轴验证），则跑纯阶段图仿真以确认状态机不卡死且全路径可执行。
        if (context.JobRoot is null || string.IsNullOrWhiteSpace(context.AcrId))
        {
            RunEncounterOnlyTrajectories(schedule, findings, metrics);
            return (findings, metrics);
        }

        var acrId = context.AcrId!;
        var resolvedAcrDir = CapabilitiesCommand.TryResolveAcrDirectory(acrDir);
        if (resolvedAcrDir is null)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L5,
                ValidationSeverity.Error,
                "L5-ACR-DIR-NOT-FOUND",
                $"ACR directory not found for L5 simulation of '{acrId}'. Pass --acr-dir <dir>.",
                origin));
            return (findings, metrics);
        }

        ExportedAcrPackage? pkg;
        try
        {
            var packages = CapabilitiesCommand.ExportFromAcrDirectory(resolvedAcrDir, acrId);
            pkg = packages.FirstOrDefault(p => string.Equals(p.Info.RotationId.Value, acrId, StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L5,
                ValidationSeverity.Error,
                "L5-ACR-LOAD-FAILED",
                $"Failed to inspect ACR package for '{acrId}' in '{resolvedAcrDir}': {ex.Message}",
                origin));
            return (findings, metrics);
        }

        if (pkg is null)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L5,
                ValidationSeverity.Error,
                "L5-ACR-NOT-FOUND",
                $"ACR '{acrId}' was not found in '{resolvedAcrDir}'.",
                origin));
            return (findings, metrics);
        }

        if (publication is null)
        {
            try
            {
                publication = TimelineJobLowering.Lower(context.JobRoot.Value, schedule, PackageSessionKey.Create(acrId), origin);
            }
            catch (FormatException ex)
            {
                findings.Add(new ValidationFinding(ValidationLevel.L5, ValidationSeverity.Error, "L5-LOWERING-FAILED", ex.Message, origin));
                return (findings, metrics);
            }
        }

        var expectedBurstWindows = ParseExpectedBurstWindows(context.JobRoot.Value);
        var eventLookup = BuildEncounterEventLookup(schedule);
        var expectedMitigations = ParseExpectedMitigations(context.JobRoot.Value, eventLookup);
        var sequenceWaitWatches = BuildSequenceWaitWatches(publication.Root);
        // 职业策略的期望动作来自 scope 内 command/confirmed 路径，而不是只看 mitigationPlan：
        // 新式策略常把响应写在 root 的机制窗 + 作用域里，旧口径会把整份策略当作"没有期望动作"而漏报。
        var strategyWatches = BuildStrategyCommandWatches(publication.Root, eventLookup, sequenceWaitWatches.Count, origin);
        expectedMitigations.AddRange(strategyWatches.ExpectedMitigations);
        sequenceWaitWatches.AddRange(strategyWatches.Watches);
        findings.AddRange(strategyWatches.Diagnostics);
        metrics["strategyWatches"] = strategyWatches.ExpectedMitigations.Count;
        metrics["strategyCommandGaps"] = strategyWatches.Diagnostics.Count;
        var trajectories = GenerateTrajectories(schedule);
        if (fastMode && trajectories.Count > 1)
        {
            trajectories = [trajectories[0]];
            metrics["fastMode"] = 1;
        }

        // 先跑无时间轴基线，获取正常轨迹总威力。
        var normalTrajectory = trajectories[0];
        var baselineResult = ExecuteTrajectory(
            normalTrajectory,
            schedule,
            pkg,
            resolvedAcrDir,
            encounterJson: null,
            jobJson: null,
            context.EncounterId,
            sequenceWaitWatches: [],
            jobOrigin: jobOrigin,
            captureTimeline: false);

        metrics["baselinePotency"] = baselineResult.TotalPotency;
        metrics["trajectoryCount"] = trajectories.Count;

        for (var i = 0; i < trajectories.Count; i++)
        {
            var traj = trajectories[i];
            var result = ExecuteTrajectory(
                traj,
                schedule,
                pkg,
                resolvedAcrDir,
                encounterJson,
                jobJson,
                context.EncounterId,
                sequenceWaitWatches,
                jobOrigin: jobOrigin,
                captureTimeline: true);

            if (!result.TimelineActivated)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L5,
                    ValidationSeverity.Error,
                    "L5-INTERPRETER-REJECTED",
                    $"Trajectory '{traj.Name}': timeline was not activated or was rejected by TimelineInterpreter ({result.ErrorDetail ?? "unknown reason"}).",
                    origin));
                continue;
            }

            // 1. 断言减伤命令按时触发且未被 ACR 拒绝。
            VerifyScheduledMitigations(traj, result, expectedMitigations, result.WaitConditionSatisfied, origin, findings);
            metrics[$"{traj.Name}.confirmations"] = result.Confirmations;
            metrics[$"{traj.Name}.unconfirmedCommands"] = result.UnconfirmedCommands;
            metrics[$"{traj.Name}.undecidableConfirmations"] = result.UndecidableConfirmations;
            metrics[$"{traj.Name}.phaseBoundScopeExits"] = result.PhaseBoundScopeExits;
            metrics[$"{traj.Name}.acceptedScopeCommands"] = result.AcceptedScopeCommands;
            if (result.ScopeCommandFailure is { } failure)
                findings.Add(new ValidationFinding(ValidationLevel.L5, ValidationSeverity.Error, "L5-SCOPE-COMMAND",
                    $"Trajectory '{traj.Name}': {failure}", origin));
            metrics[$"{traj.Name}.scopeTimeouts"] = result.ScopeTimeouts;
            metrics[$"{traj.Name}.scopeHoldFrames"] = result.ScopeHoldFrames;
            if (result.UnconfirmedCommands > 0)
                findings.Add(new ValidationFinding(ValidationLevel.L5, ValidationSeverity.Error, "L5-UNCONFIRMED-COMMAND",
                    $"Trajectory '{traj.Name}': {result.UnconfirmedCommands} command confirmations expired.", origin));
            // 历史截断导致"查不到"时保留未知，不把无法判定当成失败，也不把它算作漏确认。
            if (result.UndecidableConfirmations > 0)
                findings.Add(new ValidationFinding(ValidationLevel.L5, ValidationSeverity.Warning, "L5-CONFIRMATION-UNDECIDABLE",
                    $"Trajectory '{traj.Name}': {result.UndecidableConfirmations} confirmation windows were evicted from execution history; outcome stays unknown (not counted as failure).", origin));

            // 2. 断言 traversed paths 上的序列 wait 节点没有卡死。
            VerifyNoStuckSequenceWaits(traj, result, sequenceWaitWatches, origin, findings);

            // 3. 断言 burst.off / burst.on 爆发控制窗口被遵守。
            VerifyBurstControl(traj, result, expectedBurstWindows, origin, findings);

            // 4. 记录主轨迹与基线 DPS 对照。
            if (i == 0)
            {
                metrics["timelinePotency"] = result.TotalPotency;
                if (baselineResult.TotalPotency > 0)
                {
                    var ratio = result.TotalPotency / baselineResult.TotalPotency;
                    metrics["potencyRatio"] = ratio;
                    if (ratio < 0.50)
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L5,
                            ValidationSeverity.Error,
                            "L5-DPS-REGRESSION",
                            $"Severe simulated DPS drop on trajectory '{traj.Name}': timeline potency {result.TotalPotency:F0} vs baseline {baselineResult.TotalPotency:F0} ({ratio:P1}).",
                            origin));
                    }
                }
            }
        }

        return (findings, metrics);
    }

    private static void RunEncounterOnlyTrajectories(
        TimelineSchedule schedule,
        List<ValidationFinding> findings,
        Dictionary<string, double> metrics)
    {
        var trajectories = GenerateTrajectories(schedule);
        metrics["trajectoryCount"] = trajectories.Count;

        foreach (var traj in trajectories)
        {
            var tracker = new EncounterPhaseTracker();
            tracker.SetGraph(schedule.PhaseGraph);

            var driver = new PhaseTrajectoryDriver(schedule, traj);
            var visited = new HashSet<string>(StringComparer.Ordinal);

            for (long elapsed = 0; elapsed <= traj.SimDurationMs; elapsed += StepMs)
            {
                var bossHp = driver.ComputeBossHp(elapsed);
                var castId = driver.GetActiveCast(elapsed, tracker.CurrentState.PhaseId, tracker.CurrentState.PhaseElapsedMs);
                var bossEntity = new EntitySnapshot(
                    BossObjectId,
                    driver.PrimaryBossDataId,
                    CombatEntityCategory.Hostile,
                    new Vector3(0, 0, 2.5f),
                    1f,
                    0f,
                    IsMoving: false,
                    IsCasting: castId != 0,
                    CastActionId: castId == 0 ? null : castId,
                    CastRemainingMs: castId == 0 ? null : 1500L,
                    IsTargetable: driver.IsBossTargetable(elapsed, tracker.CurrentState.PhaseId, tracker.CurrentState.PhaseElapsedMs),
                    IsHostile: true,
                    IsDead: false,
                    InCombat: true,
                    CurrentHp: bossHp,
                    MaxHp: BossMaxHp,
                    CurrentMp: null,
                    MaxMp: null,
                    CurrentTargetObjectId: PlayerObjectId,
                    IsDummy: true)
                {
                    IsBoss = true,
                };

                var entities = driver.BuildEntities(elapsed, bossEntity, tracker.CurrentState.PhaseId, tracker.CurrentState.PhaseElapsedMs);
                var frame = default(CombatFrame) with
                {
                    Header = new CombatFrameHeader(1000 + elapsed, 1, 1),
                    Encounter = new EncounterSnapshot(true, elapsed, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
                    Entities = entities,
                };

                var state = tracker.Tick(in frame);
                if (state.PhaseId is not null)
                    visited.Add(state.PhaseId);
            }

            if (schedule.PhaseGraph is not { } graph)
                continue;
            var last = graph.Phases.FirstOrDefault(p => p.Id == tracker.CurrentState.PhaseId);
            // 缩短击杀与慢血量扰动可能在合法的中间阶段结束，不能据此宣称全程可达。
            // 基准轨迹及显式分支必须实际抵达终点；不能把初始节点本身当成成功。
            var complete = traj.Name == "normal" || traj.BranchChoiceByPhase.Count != 0;
            if (last is null || (complete && (last.Transitions.Count != 0 || traj.BranchChoiceByPhase.Keys.Any(id => !visited.Contains(id)))))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L5,
                    ValidationSeverity.Error,
                    "L5-PHASE-TRACKER-STUCK",
                    $"Trajectory '{traj.Name}' did not complete its phase path. Last: '{last?.Id}', visited: {string.Join(", ", visited)}."));
            }
        }
    }

    private static TrajectoryRunResult ExecuteTrajectory(
        SimulationTrajectory traj,
        TimelineSchedule schedule,
        ExportedAcrPackage pkg,
        string acrDir,
        string? encounterJson,
        string? jobJson,
        string? encounterId,
        IReadOnlyList<SequenceWaitWatch> sequenceWaitWatches,
        string? jobOrigin,
        bool captureTimeline)
    {
        var tempConfigDir = Path.Combine(Path.GetTempPath(), "ae-l5-sim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempConfigDir);

        try
        {
            if (captureTimeline && jobJson is not null)
                StageTimelineFiles(tempConfigDir, pkg.Info.RotationId.Value, encounterJson, jobJson, encounterId, jobOrigin);

            var world = new SimulatedCombatWorld();
            var role = InferJobRole(pkg.PrimaryJob);
            world.SetPlayer(SimulatedPlayer.Default with { Job = pkg.PrimaryJob, Level = 100, Role = role });
            world.SetEncounter(world.Encounter with { InCombat = true, DutyState = DutyState.InProgress, IsHighEndDuty = true });

            var jobDefinition = JobCatalog.For(pkg.PrimaryJob);
            if (jobDefinition is not null)
            {
                world.DeclareRange(jobDefinition.World.ActionsForLevel(100));
                world.SetGauge(jobDefinition.World.CreateGaugeModel().GetPayload());
            }

            var driver = new PhaseTrajectoryDriver(schedule, traj);
            var initialBoss = CreateBossSimEntity(driver, 0, BossMaxHp, 0, null, 0);
            var initialParty = BuildParty(pkg.PrimaryJob, role);
            world.SetParty(initialParty);
            world.SetEntities(BuildWorldEntities(world.Player, initialBoss, initialParty, driver, 0, null, 0));
            world.SetCurrentTarget(BossObjectId);
            world.SetUserTargetObservation(TargetObservationOrigin.User, BossObjectId, CombatEntityCategory.Hostile);
            world.SetSchedule(new FightSchedule(schedule));

            var dispatches = new List<RecordedDispatch>();
            var host = new MockDalamudHost(world, tempConfigDir);
            var services = new ServiceCollection();
            services.AddSingleton<IDalamudHost>(host);

            using var core = CoreEntry.Initialize(services, overrides =>
            {
                overrides.AddSingleton(world);
                SimulatorEnvironment.Apply(overrides, world);
                overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
                RemoveService(overrides, typeof(IBindingDispatcher));
                overrides.AddSingleton<IBindingDispatcher>(sp =>
                {
                    var inner = new BindingDispatcher(
                        sp.GetRequiredService<ICombatRoutineService>(),
                        sp.GetRequiredService<IRotationUiService>());
                    return new RecordingBindingDispatcher(inner, dispatches, world);
                });
            });

            var config = App.Resolve<Configuration>();
            config.Probe.Enabled = false;

            var manager = App.Resolve<RotationManager>();
            manager.SetAcrRootDirectory(acrDir);
            manager.ReloadAll();

            var rotationKey = $"{pkg.Identity.PackageId.Value}::{pkg.Identity.RotationId.Value}";
            if (!manager.SelectRotationByKey(rotationKey))
            {
                return new TrajectoryRunResult(
                    false,
                    $"Could not select rotation '{rotationKey}'.",
                    0,
                    [],
                    [],
                    [],
                    new Dictionary<int, bool>());
            }

            var combat = App.Resolve<ICombatRoutineService>();
            var interpreter = App.Resolve<TimelineInterpreter>();
            combat.IsEnabled = true;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;

            var phaseVisits = new List<PhaseVisitRecord>();
            var burstSamples = new List<(long ElapsedMs, bool BurstDisabled)>();
            var waitTriggeredEver = new Dictionary<int, bool>();
            var scopeHoldFrames = 0;
            var acceptedScopeCommands = 0;
            string? scopeCommandFailure = null;
            string? lastPhaseId = null;
            long lastPhaseTransitionCount = -1;
            PhaseVisitRecord? currentVisit = null;

            for (long elapsed = 0; elapsed <= traj.SimDurationMs; elapsed += StepMs)
            {
                var currentPhaseId = interpreter.PhaseState.PhaseId;
                var currentPhaseElapsed = interpreter.PhaseState.PhaseElapsedMs;
                var bossHp = driver.ComputeBossHp(elapsed);
                var bossEntity = CreateBossSimEntity(driver, elapsed, bossHp, driver.GetActiveCast(elapsed, currentPhaseId, currentPhaseElapsed), currentPhaseId, currentPhaseElapsed);
                world.SetEntities(BuildWorldEntities(world.Player, bossEntity, initialParty, driver, elapsed, currentPhaseId, currentPhaseElapsed));
                world.SetCurrentTarget(BossObjectId);

                var dispatchStart = dispatches.Count;
                world.Advance(StepMs);
                host.MockFramework.TriggerFrame();

                var state = interpreter.PhaseState;
                if (state.PhaseId is not null)
                {
                    if (!string.Equals(state.PhaseId, lastPhaseId, StringComparison.Ordinal) || state.TransitionCount != lastPhaseTransitionCount)
                    {
                        currentVisit = new PhaseVisitRecord(state.PhaseId, elapsed, state.PhaseElapsedMs, state.PhaseElapsedMs);
                        phaseVisits.Add(currentVisit);
                        lastPhaseId = state.PhaseId;
                        lastPhaseTransitionCount = state.TransitionCount;
                    }
                    else if (currentVisit is not null && state.PhaseElapsedMs > currentVisit.MaxElapsedMs)
                    {
                        currentVisit.MaxElapsedMs = state.PhaseElapsedMs;
                    }
                }

                var lastFrame = combat.Snapshot.LastFrame;
                if (interpreter.ScopeHoldsBurst)
                    scopeHoldFrames++;
                burstSamples.Add((elapsed, lastFrame.BurstDisabled));

                if (captureTimeline && sequenceWaitWatches.Count > 0)
                {
                    var nextDispatch = dispatchStart;
                    foreach (var watch in sequenceWaitWatches)
                    {
                        if (!waitTriggeredEver.GetValueOrDefault(watch.Id)
                            && TimelineConditionEvaluator.Evaluate(watch.Condition, in lastFrame, interpreter.Variables, null, state) == TimelineTruth.True)
                        {
                            waitTriggeredEver[watch.Id] = true;
                            // 独立分支的首个等待首次满足时，紧邻作用域的首条命令必须在同帧被接受。
                            // 按树的派发顺序消费，不能用前一帧或另一条同名命令重复抵账。
                            if (watch.ImmediateScope)
                            {
                                while (nextDispatch < dispatches.Count && (dispatches[nextDispatch].Kind != BindingKind.Command
                                    || dispatches[nextDispatch].Name != watch.DownstreamCommand))
                                    nextDispatch++;
                                if (nextDispatch == dispatches.Count)
                                    scopeCommandFailure ??= $"Missing scope command '{watch.DownstreamCommand}' at {elapsed}ms.";
                                else if (dispatches[nextDispatch++].Outcome != BindingDispatchOutcome.Accepted)
                                    scopeCommandFailure ??= $"Scope command '{watch.DownstreamCommand}' not accepted at {elapsed}ms.";
                                else
                                    acceptedScopeCommands++;
                            }
                        }
                    }
                }
            }

            if (captureTimeline && combat.ActiveTimelineName is null)
            {
                return new TrajectoryRunResult(
                    false,
                    "CombatRoutineService.ActiveTimelineName remained null after simulation ticks.",
                    world.TotalPotency,
                    phaseVisits,
                    dispatches,
                    burstSamples,
                    waitTriggeredEver);
            }

            return new TrajectoryRunResult(
                true,
                null,
                world.TotalPotency,
                phaseVisits,
                dispatches,
                burstSamples,
                waitTriggeredEver,
                interpreter.Confirmations, interpreter.ScopeTimeouts, scopeHoldFrames, interpreter.UnconfirmedCommands,
                acceptedScopeCommands, scopeCommandFailure, interpreter.UndecidableConfirmations, interpreter.PhaseBoundScopeExits);
        }
        finally
        {
            if (Directory.Exists(tempConfigDir))
            {
                try { Directory.Delete(tempConfigDir, recursive: true); }
                catch { /* ignore cleanup lock */ }
            }
        }
    }

    private static void VerifyScheduledMitigations(
        SimulationTrajectory traj,
        TrajectoryRunResult result,
        IReadOnlyList<ExpectedMitigation> expected,
        IReadOnlyDictionary<int, bool> satisfiedConditions,
        string origin,
        List<ValidationFinding> findings)
    {
        foreach (var item in expected)
        {
            // scope 派生的 watch 只在它的机制窗/守卫条件真正成立的那条轨迹上验证；
            // 条件没成立说明该策略分支本来就不适用于这条轨迹，不能当成漏派发。
            if (item.WatchId is { } watchId && !satisfiedConditions.GetValueOrDefault(watchId))
                continue;

            var matchingVisits = item.PhaseId is null
                ? [new PhaseVisitRecord("global", 0, traj.SimDurationMs)]
                : result.PhaseVisits.Where(v => string.Equals(v.PhaseId, item.PhaseId, StringComparison.Ordinal)).ToList();

            foreach (var visit in matchingVisits)
            {
                if (visit.MaxElapsedMs < item.TriggerOffsetMs + 500 || visit.EntryOffsetMs > item.DeadlineMs)
                    continue;

                var expectedWorldMs = visit.EnterWorldMs + Math.Max(0, item.TriggerOffsetMs - visit.EntryOffsetMs);
                var dispatched = result.Dispatches.FirstOrDefault(d =>
                    d.Kind == BindingKind.Command
                    && string.Equals(d.Name, item.Command, StringComparison.Ordinal)
                    && d.WorldMs >= visit.EnterWorldMs - 100
                    && d.WorldMs <= expectedWorldMs + 1_500);

                if (dispatched is null)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L5,
                        ValidationSeverity.Error,
                        "L5-MITIGATION-NOT-FIRED",
                        $"Trajectory '{traj.Name}': scheduled mitigation '{item.Command}' for event '{item.EventId}' (phase '{item.PhaseId ?? "global"}'@{item.TriggerOffsetMs}ms) did not dispatch.",
                        origin));
                }
                else if (dispatched.Outcome == BindingDispatchOutcome.Rejected)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L5,
                        ValidationSeverity.Error,
                        "L5-MITIGATION-REJECTED",
                        $"Trajectory '{traj.Name}': scheduled mitigation '{item.Command}' for event '{item.EventId}' was rejected at {dispatched.WorldMs}ms (likely on cooldown or unavailable).",
                        origin));
                }
            }
        }
    }

    private static void VerifyNoStuckSequenceWaits(
        SimulationTrajectory traj,
        TrajectoryRunResult result,
        IReadOnlyList<SequenceWaitWatch> watches,
        string origin,
        List<ValidationFinding> findings)
    {
        foreach (var watch in watches)
        {
            if (watch.ImmediateScope || watch.DownstreamCommand is null)
                continue;

            if (!result.WaitConditionSatisfied.GetValueOrDefault(watch.Id))
                continue;

            var fired = result.Dispatches.Any(d =>
                d.Kind == BindingKind.Command
                && string.Equals(d.Name, watch.DownstreamCommand, StringComparison.Ordinal));

            if (!fired)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L5,
                    ValidationSeverity.Error,
                    "L5-STUCK-WAIT",
                    $"Trajectory '{traj.Name}': wait node condition became True on traversed path, but downstream action '{watch.DownstreamCommand}' never fired (blocked by an earlier wait in sequence).",
                    origin));
            }
        }
    }

    private static void VerifyBurstControl(
        SimulationTrajectory traj,
        TrajectoryRunResult result,
        IReadOnlyList<ExpectedBurstWindow> windows,
        string origin,
        List<ValidationFinding> findings)
    {
        foreach (var win in windows)
        {
            if (win.EndMs - win.StartMs < 1_500)
                continue;

            var checkStart = win.StartMs + 600;
            var checkEnd = Math.Min(win.EndMs - 400, traj.SimDurationMs);
            if (checkEnd <= checkStart)
                continue;

            var sample = result.BurstSamples.FirstOrDefault(s => s.ElapsedMs >= checkStart && s.ElapsedMs <= checkEnd);
            if (sample == default && result.BurstSamples.All(s => s.ElapsedMs < checkStart))
                continue;

            var expectedDisabled = !win.Allowed;
            if (sample.BurstDisabled != expectedDisabled)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L5,
                    ValidationSeverity.Error,
                    "L5-BURST-CONTROL-VIOLATED",
                    $"Trajectory '{traj.Name}': burst window [{win.StartMs},{win.EndMs}) mode={(win.Allowed ? "allowed" : "forbidden")} expected BurstDisabled={expectedDisabled} at {sample.ElapsedMs}ms, observed {sample.BurstDisabled}.",
                    origin));
            }
        }
    }

    private static List<SimulationTrajectory> GenerateTrajectories(TimelineSchedule schedule)
    {
        var list = new List<SimulationTrajectory>();
        var nominalLen = Math.Max(5_000L, schedule.LengthMs);

        list.Add(new SimulationTrajectory("normal", nominalLen, nominalLen, 0, new Dictionary<string, int>(StringComparer.Ordinal)));

        var fastSimLen = Math.Max(15_000L, (long)(nominalLen * 0.70));
        var fastHpLen = Math.Max(10_000L, (long)(nominalLen * 0.55));
        list.Add(new SimulationTrajectory("fast-kill", fastSimLen, fastHpLen, 0, new Dictionary<string, int>(StringComparer.Ordinal)));

        var slowHpLen = (long)(nominalLen * 1.25);
        list.Add(new SimulationTrajectory("slow-kill", nominalLen, slowHpLen, 0, new Dictionary<string, int>(StringComparer.Ordinal)));

        list.Add(new SimulationTrajectory("perturb+300ms", nominalLen, nominalLen, +300, new Dictionary<string, int>(StringComparer.Ordinal)));
        list.Add(new SimulationTrajectory("perturb-300ms", nominalLen, nominalLen, -300, new Dictionary<string, int>(StringComparer.Ordinal)));

        if (schedule.PhaseGraph is { } graph)
        {
            foreach (var phase in graph.Phases)
            {
                if (phase.Transitions.Count < 2)
                    continue;

                // 非 Time 分支选项逐一覆盖，避免遗漏随机分支与乱序池顺序。
                for (var t = 0; t < phase.Transitions.Count && list.Count < 12; t++)
                {
                    if (t == 0 && !phase.Reentrant)
                        continue;

                    var choices = new Dictionary<string, int>(StringComparer.Ordinal) { [phase.Id] = t };
                    list.Add(new SimulationTrajectory($"branch-{phase.Id}-opt{t}", nominalLen, nominalLen, 0, choices));
                }
            }
        }

        return list;
    }

    private static void StageTimelineFiles(
        string tempConfigDir,
        string acrId,
        string? encounterJson,
        string jobJson,
        string? encounterId,
        string? jobOrigin)
    {
        var timelinesRoot = Path.Combine(tempConfigDir, EncounterTimelineLoader.TimelinesFolderName);
        string targetJobDir;
        if (encounterJson is not null)
        {
            var encDir = Path.Combine(timelinesRoot, "encounters", "default");
            targetJobDir = Path.Combine(timelinesRoot, "jobs", "default", acrId);
            Directory.CreateDirectory(encDir);
            Directory.CreateDirectory(targetJobDir);

            var encName = string.IsNullOrWhiteSpace(encounterId) ? "encounter" : encounterId;
            File.WriteAllText(Path.Combine(encDir, $"{encName}.encounter.json"), encounterJson);
            File.WriteAllText(Path.Combine(targetJobDir, $"{encName}.job.json"), jobJson);
        }
        else
        {
            targetJobDir = Path.Combine(timelinesRoot, "default");
            Directory.CreateDirectory(targetJobDir);
            File.WriteAllText(Path.Combine(targetJobDir, "timeline.json"), jobJson);
        }

        CopyReferencedScripts(jobJson, jobOrigin, targetJobDir);
    }

    private static void CopyReferencedScripts(string jobJson, string? jobOrigin, string targetJobDir)
    {
        if (string.IsNullOrWhiteSpace(jobOrigin) || !File.Exists(jobOrigin))
            return;

        var srcJobDir = Path.GetDirectoryName(Path.GetFullPath(jobOrigin));
        if (string.IsNullOrEmpty(srcJobDir))
            return;

        try
        {
            using var doc = JsonDocument.Parse(jobJson);
            if (!doc.RootElement.TryGetProperty("scripts", out var scriptsEl) || scriptsEl.ValueKind != JsonValueKind.Array)
                return;

            var srcDirWithSep = srcJobDir.EndsWith(Path.DirectorySeparatorChar) ? srcJobDir : srcJobDir + Path.DirectorySeparatorChar;
            var targetDirWithSep = targetJobDir.EndsWith(Path.DirectorySeparatorChar) ? targetJobDir : targetJobDir + Path.DirectorySeparatorChar;

            foreach (var entry in scriptsEl.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String || entry.GetString() is not { } rawPath)
                    continue;
                if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawPath, out var normalized, out _))
                    continue;

                var srcPath = Path.GetFullPath(Path.Combine(srcJobDir, normalized));
                var dstPath = Path.GetFullPath(Path.Combine(targetJobDir, normalized));
                if (!srcPath.StartsWith(srcDirWithSep, StringComparison.OrdinalIgnoreCase)
                    || !dstPath.StartsWith(targetDirWithSep, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(srcPath))
                {
                    continue;
                }

                var dstDir = Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(dstDir))
                    Directory.CreateDirectory(dstDir);
                File.Copy(srcPath, dstPath, overwrite: true);
            }
        }
        catch (JsonException)
        {
            // 忽略 JSON 解析异常，交由 L1/L5 报告。
        }
    }

    private static List<ExpectedBurstWindow> ParseExpectedBurstWindows(JsonElement jobRoot)
    {
        var result = new List<ExpectedBurstWindow>();
        if (!jobRoot.TryGetProperty("burstPlan", out var bp))
            return result;

        var windowsEl = bp.ValueKind == JsonValueKind.Object && bp.TryGetProperty("windows", out var w) ? w : bp;
        if (windowsEl.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var entry in windowsEl.EnumerateArray())
        {
            var startMs = entry.GetProperty("startMs").GetInt64();
            var endMs = entry.GetProperty("endMs").GetInt64();
            var mode = entry.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "allowed";
            var allowed = !string.Equals(mode, "forbidden", StringComparison.OrdinalIgnoreCase);
            result.Add(new ExpectedBurstWindow(startMs, endMs, allowed));
        }
        return result;
    }

    private static List<ExpectedMitigation> ParseExpectedMitigations(
        JsonElement jobRoot,
        IReadOnlyDictionary<string, (TimelineEncounterEvent Ev, string? PhaseId)> lookup)
    {
        var result = new List<ExpectedMitigation>();
        if (!jobRoot.TryGetProperty("mitigationPlan", out var mitEl) || mitEl.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var entry in mitEl.EnumerateArray())
        {
            if (!entry.TryGetProperty("command", out var cmdEl) || cmdEl.ValueKind != JsonValueKind.String)
                continue;
            var eventId = entry.GetProperty("eventId").GetString()!;
            if (!lookup.TryGetValue(eventId, out var resolved))
                continue;

            var leadMs = entry.TryGetProperty("leadMs", out var leadEl) && leadEl.ValueKind != JsonValueKind.Null ? leadEl.GetInt64() : 0L;
            var offsetMs = entry.TryGetProperty("offsetMs", out var offEl) && offEl.ValueKind != JsonValueKind.Null ? offEl.GetInt64() : resolved.Ev.OffsetMs;
            var phaseId = entry.TryGetProperty("phaseId", out var phaseEl) && phaseEl.ValueKind != JsonValueKind.Null ? phaseEl.GetString() : resolved.PhaseId;
            var due = Math.Max(0L, offsetMs - leadMs);
            result.Add(new ExpectedMitigation(eventId, phaseId, due, Math.Max(due, resolved.Ev.ImpactAtMs), cmdEl.GetString()!));
        }

        return result;
    }

    private static Dictionary<string, (TimelineEncounterEvent Ev, string? PhaseId)> BuildEncounterEventLookup(TimelineSchedule schedule)
    {
        var lookup = new Dictionary<string, (TimelineEncounterEvent Ev, string? PhaseId)>(StringComparer.Ordinal);
        foreach (var ev in schedule.Events)
            lookup[ev.Id] = (ev, ev.PhaseId);
        if (schedule.PhaseGraph is { } graph)
        {
            foreach (var p in graph.Phases)
                foreach (var ev in p.Events)
                    lookup[ev.Id] = (ev, ev.PhaseId ?? p.Id);
        }
        return lookup;
    }

    // 从 scope 的 command/confirmed 路径和它所属的机制窗派生 L5 期望动作；不能派生的策略命令
    // 单独诊断，避免"策略存在但没有被任何断言覆盖"的情况静默通过。
    private static StrategyWatchPlan BuildStrategyCommandWatches(
        TimelineNode root,
        IReadOnlyDictionary<string, (TimelineEncounterEvent Ev, string? PhaseId)> lookup,
        int firstWatchId,
        string origin)
    {
        var watches = new List<SequenceWaitWatch>();
        var expected = new List<ExpectedMitigation>();
        var diagnostics = new List<ValidationFinding>();
        var nextWatchId = firstWatchId;

        void VisitScope(TimelineScopeNode scope, MechanicWindow? enclosingWindow)
        {
            var path = FindScopeCommandPath(scope);
            NamedCommandInvocationAction? watchedCommand = null;
            // 离命令最近的机制窗优先：scope 自己先等窗，再看外层 sequence 的窗。
            var window = path.WindowBeforeCommand ?? enclosingWindow;
            if (path.Command is { } command && path.HasConfirmation && window is { } candidate
                && TryResolveMechanicEvent(lookup, candidate, out var encounterEvent))
            {
                var watchId = nextWatchId++;
                watches.Add(new SequenceWaitWatch(watchId, candidate.Condition, command.Name));
                expected.Add(new ExpectedMitigation(
                    encounterEvent.Id,
                    candidate.PhaseId,
                    candidate.StartMs,
                    Math.Max(candidate.StartMs, encounterEvent.ImpactAtMs),
                    command.Name,
                    watchId));
                watchedCommand = command;
            }

            var commands = new List<NamedCommandInvocationAction>();
            CollectScopeCommands(scope.Children, commands);
            foreach (var scopedCommand in commands)
            {
                if (ReferenceEquals(scopedCommand, watchedCommand))
                    continue;
                var reason = path.Command is null
                    ? "the scope has no command/confirmed path"
                    : !path.HasConfirmation
                        ? "no confirmed node follows the scoped command"
                        : window is null
                            ? "no mechanic window is bound to the enclosing branch"
                            : "the mechanic window does not resolve to an encounter event";
                diagnostics.Add(new ValidationFinding(
                    ValidationLevel.L5,
                    ValidationSeverity.Warning,
                    "L5-STRATEGY-COMMAND-UNWATCHED",
                    $"Strategy scope command '{scopedCommand.Name}' is not covered by an L5 watch: {reason}.",
                    origin));
            }

            foreach (var child in scope.Children)
                Visit(child, null);
        }

        void VisitOrdered(IReadOnlyList<TimelineNode> children, MechanicWindow? enclosingWindow)
        {
            MechanicWindow? pendingWindow = null;
            foreach (var child in children)
            {
                switch (child)
                {
                    case TimelineWaitNode wait:
                        pendingWindow = TryParseMechanicWindow(wait.Condition, out var parsed) ? parsed : null;
                        break;
                    case TimelineScopeNode scope:
                        VisitScope(scope, pendingWindow ?? enclosingWindow);
                        pendingWindow = null;
                        break;
                    default:
                        Visit(child, null);
                        pendingWindow = null;
                        break;
                }
            }
        }

        void Visit(TimelineNode node, MechanicWindow? enclosingWindow)
        {
            switch (node)
            {
                case TimelineSequenceNode sequence:
                    VisitOrdered(sequence.Children, enclosingWindow);
                    break;
                case TimelineScopeNode scope:
                    VisitScope(scope, enclosingWindow);
                    break;
                case TimelineParallelNode parallel:
                    foreach (var child in parallel.Children)
                        Visit(child, null);
                    break;
                case TimelineLoopNode loop:
                    VisitOrdered(loop.Children, enclosingWindow);
                    break;
            }
        }

        Visit(root, null);
        return new StrategyWatchPlan(watches, expected, diagnostics);
    }

    private static ScopeCommandPath FindScopeCommandPath(TimelineScopeNode scope)
    {
        NamedCommandInvocationAction? command = null;
        MechanicWindow? currentWindow = null;
        MechanicWindow? windowBeforeCommand = null;
        var confirmedAfterCommand = false;

        void Walk(TimelineNode node)
        {
            switch (node)
            {
                case TimelineScopeNode:
                    // 嵌套 scope 由它自己的 watch 负责，不能把子作用域的命令算到父作用域上。
                    break;
                case TimelineSequenceNode sequence:
                    foreach (var child in sequence.Children)
                        Walk(child);
                    break;
                case TimelineParallelNode parallel:
                    foreach (var child in parallel.Children)
                        Walk(child);
                    break;
                case TimelineLoopNode loop:
                    foreach (var child in loop.Children)
                        Walk(child);
                    break;
                case TimelineWaitNode wait:
                    if (TryParseMechanicWindow(wait.Condition, out var parsed))
                        currentWindow = parsed;
                    break;
                case TimelineActionNode action:
                    foreach (var trigger in action.Actions)
                    {
                        if (command is null && trigger is NamedCommandInvocationAction staged)
                        {
                            command = staged;
                            windowBeforeCommand = currentWindow;
                        }
                    }
                    break;
                case TimelineConfirmedNode:
                    if (command is not null)
                        confirmedAfterCommand = true;
                    break;
            }
        }

        foreach (var child in scope.Children)
            Walk(child);
        return new ScopeCommandPath(command, confirmedAfterCommand, windowBeforeCommand);
    }

    private static void CollectScopeCommands(IEnumerable<TimelineNode> nodes, List<NamedCommandInvocationAction> commands)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case TimelineScopeNode:
                    break;
                case TimelineSequenceNode sequence:
                    CollectScopeCommands(sequence.Children, commands);
                    break;
                case TimelineParallelNode parallel:
                    CollectScopeCommands(parallel.Children, commands);
                    break;
                case TimelineLoopNode loop:
                    CollectScopeCommands(loop.Children, commands);
                    break;
                case TimelineActionNode action:
                    foreach (var trigger in action.Actions)
                    {
                        if (trigger is NamedCommandInvocationAction command)
                            commands.Add(command);
                    }
                    break;
            }
        }
    }

    private static bool TryParseMechanicWindow(TimelineCondition condition, out MechanicWindow window)
    {
        window = default;
        if (condition is not TimelineAllCondition all)
            return false;

        string? phaseId = null;
        long? start = null;
        long? end = null;
        foreach (var operand in all.Operands)
        {
            if (operand is not TimelinePhaseCondition phase)
                continue;
            switch (phase.Fact)
            {
                case TimelinePhaseFact.PhaseId when phase.Operator == TimelineCompareOperator.Equal
                    && phase.PhaseId is { Length: > 0 } id:
                    if (phaseId is not null && !string.Equals(phaseId, id, StringComparison.Ordinal))
                        return false;
                    phaseId = id;
                    break;
                case TimelinePhaseFact.PhaseElapsedMs when phase.Operator == TimelineCompareOperator.GreaterOrEqual:
                    start = start is null ? phase.Value : Math.Max(start.Value, phase.Value);
                    break;
                case TimelinePhaseFact.PhaseElapsedMs when phase.Operator == TimelineCompareOperator.Less:
                    end = end is null ? phase.Value : Math.Min(end.Value, phase.Value);
                    break;
            }
        }

        if (phaseId is null || start is null || end is null || end <= start)
            return false;
        window = new MechanicWindow(phaseId, start.Value, end.Value, condition);
        return true;
    }

    private static bool TryResolveMechanicEvent(
        IReadOnlyDictionary<string, (TimelineEncounterEvent Ev, string? PhaseId)> lookup,
        MechanicWindow window,
        out TimelineEncounterEvent encounterEvent)
    {
        foreach (var entry in lookup.Values)
        {
            if (string.Equals(entry.PhaseId, window.PhaseId, StringComparison.Ordinal)
                && entry.Ev.OffsetMs >= window.StartMs
                && entry.Ev.OffsetMs < window.EndMs)
            {
                encounterEvent = entry.Ev;
                return true;
            }
        }

        encounterEvent = null!;
        return false;
    }

    private static List<SequenceWaitWatch> BuildSequenceWaitWatches(TimelineNode root)
    {
        var watches = new List<SequenceWaitWatch>();
        var nextId = 0;

        void Visit(TimelineNode node, bool inFirstWins, bool startsImmediately)
        {
            switch (node)
            {
                case TimelineScopeNode scope:
                    Visit(new TimelineSequenceNode(scope.Children), inFirstWins, false);
                    break;

                case TimelineSequenceNode seq when !inFirstWins:
                    for (var i = 0; i < seq.Children.Length; i++)
                    {
                        if (seq.Children[i] is TimelineWaitNode wait)
                        {
                            // 只重算纯阶段窗；变量、实体和脚本在派发后的快照中不一定等于解释器读到的值。
                            if (startsImmediately && i == 0 && seq.Children.Length > 1
                                && wait.Condition is TimelineAllCondition { Operands: [TimelinePhaseCondition,
                                    TimelinePhaseCondition, TimelinePhaseCondition] }
                                && seq.Children[1] is TimelineScopeNode { Children: [TimelineActionNode
                                    { Actions: [NamedCommandInvocationAction command] }, TimelineConfirmedNode, ..] })
                                watches.Add(new SequenceWaitWatch(nextId++, wait.Condition, command.Name, ImmediateScope: true));
                            string? downstreamCmd = null;
                            for (var j = i + 1; j < seq.Children.Length; j++)
                            {
                                if (seq.Children[j] is TimelineActionNode act)
                                {
                                    downstreamCmd = act.Actions.OfType<NamedCommandInvocationAction>().FirstOrDefault()?.Name;
                                    if (downstreamCmd is not null)
                                        break;
                                }
                            }
                            if (downstreamCmd is not null)
                                watches.Add(new SequenceWaitWatch(nextId++, wait.Condition, downstreamCmd));
                        }
                        else
                        {
                            Visit(seq.Children[i], inFirstWins, startsImmediately && i == 0);
                        }
                    }
                    break;

                case TimelineParallelNode par:
                    var fw = inFirstWins || par.Mode == TimelineParallelMode.FirstWins;
                    foreach (var c in par.Children)
                        Visit(c, fw, startsImmediately);
                    break;
            }
        }

        Visit(root, inFirstWins: false, startsImmediately: true);
        return watches;
    }

    private static SimEntity CreateBossSimEntity(
        PhaseTrajectoryDriver driver,
        long elapsed,
        uint bossHp,
        uint castId,
        string? phaseId,
        long phaseElapsed)
    {
        var targetable = driver.IsBossTargetable(elapsed, phaseId, phaseElapsed);
        return new SimEntity(new EntitySnapshot(
            BossObjectId,
            driver.PrimaryBossDataId,
            CombatEntityCategory.Hostile,
            new Vector3(0, 0, 2.5f),
            1f,
            0f,
            IsMoving: false,
            IsCasting: castId != 0,
            CastActionId: castId == 0 ? null : castId,
            CastRemainingMs: castId == 0 ? null : 1500L,
            IsTargetable: targetable,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: bossHp,
            MaxHp: BossMaxHp,
            CurrentMp: null,
            MaxMp: null,
            CurrentTargetObjectId: PlayerObjectId,
            IsDummy: true)
        {
            IsBoss = true,
        }, "Encounter Boss");
    }

    private static PartyMemberSnapshot[] BuildParty(JobId playerJob, JobRole playerRole) =>
    [
        new(1, PlayerObjectId, playerJob, 100, 100_000, 100_000, 10_000, 10_000, false)
        {
            Role = playerRole,
            PositionYalms = Vector3.Zero,
            IsTargetable = true,
        },
        new(2, 2, JobId.Warrior, 100, 85_000, 100_000, 10_000, 10_000, false)
        {
            Role = JobRole.Tank,
            PositionYalms = new Vector3(2f, 0, 0),
            IsTargetable = true,
        },
        new(3, 3, JobId.WhiteMage, 100, 95_000, 100_000, 10_000, 10_000, false)
        {
            Role = JobRole.Healer,
            PositionYalms = new Vector3(-2f, 0, 0),
            IsTargetable = true,
        },
    ];

    private static SimEntity[] BuildWorldEntities(
        SimulatedPlayer player,
        SimEntity boss,
        PartyMemberSnapshot[] party,
        PhaseTrajectoryDriver driver,
        long elapsed,
        string? phaseId,
        long phaseElapsed)
    {
        var list = new List<SimEntity>(8)
        {
            new(new EntitySnapshot(
                player.ObjectId,
                (uint)player.Job,
                CombatEntityCategory.PartyMember,
                Vector3.Zero,
                0.5f,
                0f,
                false,
                false,
                null,
                null,
                true,
                false,
                false,
                true,
                100_000,
                100_000,
                10_000,
                10_000,
                BossObjectId), player.Name),
            boss,
        };

        foreach (var m in party)
        {
            if (m.ObjectId == player.ObjectId)
                continue;
            list.Add(new SimEntity(new EntitySnapshot(
                m.ObjectId,
                (uint)(m.JobId ?? JobId.Paladin),
                CombatEntityCategory.PartyMember,
                m.PositionYalms ?? Vector3.Zero,
                0.5f,
                0f,
                false,
                false,
                null,
                null,
                true,
                false,
                false,
                true,
                m.CurrentHp,
                m.MaxHp,
                m.CurrentMp,
                m.MaxMp,
                BossObjectId), $"Ally-{m.Slot}"));
        }

        foreach (var extra in driver.BuildExtraEntities(elapsed, phaseId, phaseElapsed))
            list.Add(new SimEntity(extra, "PhaseActor"));

        return list.ToArray();
    }

    private static JobRole InferJobRole(JobId job) => job switch
    {
        JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker => JobRole.Tank,
        JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage => JobRole.Healer,
        JobId.Bard or JobId.Machinist or JobId.Dancer => JobRole.RangedDps,
        JobId.BlackMage or JobId.Summoner or JobId.RedMage or JobId.Pictomancer => JobRole.MagicDps,
        _ => JobRole.MeleeDps,
    };

    private static void RemoveService(IServiceCollection services, Type serviceType)
    {
        for (var i = services.Count - 1; i >= 0; i--)
        {
            if (services[i].ServiceType == serviceType)
                services.RemoveAt(i);
        }
    }

    private sealed record SimulationTrajectory(
        string Name,
        long SimDurationMs,
        long HpDurationMs,
        long PerturbMs,
        Dictionary<string, int> BranchChoiceByPhase);

    private sealed record ExpectedBurstWindow(long StartMs, long EndMs, bool Allowed);

    private sealed record ExpectedMitigation(string EventId, string? PhaseId, long TriggerOffsetMs, long DeadlineMs, string Command, int? WatchId = null);

    private sealed record SequenceWaitWatch(int Id, TimelineCondition Condition, string? DownstreamCommand, bool ImmediateScope = false);

    private sealed record StrategyWatchPlan(
        List<SequenceWaitWatch> Watches,
        List<ExpectedMitigation> ExpectedMitigations,
        List<ValidationFinding> Diagnostics);

    private readonly record struct MechanicWindow(string PhaseId, long StartMs, long EndMs, TimelineCondition Condition);

    private readonly record struct ScopeCommandPath(
        NamedCommandInvocationAction? Command,
        bool HasConfirmation,
        MechanicWindow? WindowBeforeCommand);

    private sealed class PhaseVisitRecord(string phaseId, long enterWorldMs, long maxElapsedMs, long entryOffsetMs = 0)
    {
        public string PhaseId { get; } = phaseId;
        public long EnterWorldMs { get; } = enterWorldMs;
        public long EntryOffsetMs { get; } = entryOffsetMs;
        public long MaxElapsedMs { get; set; } = maxElapsedMs;
    }

    private sealed record RecordedDispatch(long WorldMs, BindingKind Kind, string Name, BindingDispatchOutcome Outcome);

    private sealed record TrajectoryRunResult(
        bool TimelineActivated,
        string? ErrorDetail,
        double TotalPotency,
        List<PhaseVisitRecord> PhaseVisits,
        List<RecordedDispatch> Dispatches,
        List<(long ElapsedMs, bool BurstDisabled)> BurstSamples,
        Dictionary<int, bool> WaitConditionSatisfied,
        int Confirmations = 0, int ScopeTimeouts = 0, int ScopeHoldFrames = 0, int UnconfirmedCommands = 0,
        int AcceptedScopeCommands = 0, string? ScopeCommandFailure = null, int UndecidableConfirmations = 0,
        int PhaseBoundScopeExits = 0);

    private sealed class PhaseTrajectoryDriver
    {
        private readonly TimelineSchedule _schedule;
        private readonly SimulationTrajectory _traj;
        private readonly Dictionary<string, TimelinePhase> _phasesById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _visitCounts = new(StringComparer.Ordinal);
        private string? _lastSeenPhaseId;

        public uint PrimaryBossDataId { get; }

        public PhaseTrajectoryDriver(TimelineSchedule schedule, SimulationTrajectory traj)
        {
            _schedule = schedule;
            _traj = traj;
            PrimaryBossDataId = schedule.Targets.FirstOrDefault(static t => t.Role == TimelineTargetRole.Focus)?.DataId ?? 19287u;
            if (schedule.PhaseGraph is { } graph)
            {
                foreach (var p in graph.Phases)
                    _phasesById[p.Id] = p;
            }
        }

        public uint ComputeBossHp(long elapsed)
        {
            if (_traj.HpDurationMs <= 0)
                return BossMaxHp;
            var progress = Math.Clamp((double)elapsed / _traj.HpDurationMs, 0.0, 0.99);
            var hp = (uint)Math.Max(1.0, BossMaxHp * (1.0 - progress));
            return hp;
        }

        public bool IsBossTargetable(long elapsed, string? phaseId, long phaseElapsed)
        {
            foreach (var seg in _schedule.Segments)
            {
                if (elapsed >= seg.StartMs && elapsed < seg.EndMs && (seg.Window & TimelineWindowFlags.Untargetable) != 0)
                    return false;
            }

            if (phaseId is not null && _phasesById.TryGetValue(phaseId, out var phase))
            {
                foreach (var win in phase.Windows)
                {
                    if (win.TargetId is null && (win.Window & TimelineWindowFlags.Untargetable) != 0
                        && phaseElapsed >= win.OffsetMs && phaseElapsed < win.OffsetMs + win.DurationMs)
                    {
                        return false;
                    }
                }
            }

            var focus = _schedule.Targets.FirstOrDefault(static t => t.Role == TimelineTargetRole.Focus);
            if (focus is not null && focus.Targetable.Count > 0)
            {
                var insideAny = false;
                foreach (var interval in focus.Targetable)
                {
                    if (elapsed >= interval.StartMs && elapsed < interval.EndMs)
                    {
                        insideAny = true;
                        break;
                    }
                }
                if (!insideAny)
                    return false;
            }

            return true;
        }

        public uint GetActiveCast(long elapsed, string? phaseId, long phaseElapsed)
        {
            if (phaseId is null || !_phasesById.TryGetValue(phaseId, out var phase) || phase.Transitions.Count == 0)
                return 0;

            if (!string.Equals(phaseId, _lastSeenPhaseId, StringComparison.Ordinal))
            {
                _lastSeenPhaseId = phaseId;
                _visitCounts[phaseId] = _visitCounts.GetValueOrDefault(phaseId) + 1;
            }

            var chosenIdx = ResolveChosenTransitionIndex(phase);
            if (chosenIdx < 0 || chosenIdx >= phase.Transitions.Count)
                return 0;

            var tr = phase.Transitions[chosenIdx];
            if (tr.Trigger.Kind == TimelinePhaseTriggerKind.AbilityCast)
            {
                var triggerAt = EstimateTriggerOffset(phase) + _traj.PerturbMs + tr.EntryOffsetMs;
                triggerAt = Math.Max(500L, triggerAt);
                var since = phaseElapsed - triggerAt;
                if (since >= 0 && since / 1000 < tr.Trigger.Occurrence && since % 1000 < 400)
                    return tr.Trigger.ActionId;
            }

            return 0;
        }

        public EntitySnapshot[] BuildEntities(long elapsed, EntitySnapshot boss, string? phaseId, long phaseElapsed)
        {
            var extra = BuildExtraEntities(elapsed, phaseId, phaseElapsed);
            var arr = new EntitySnapshot[extra.Length + 1];
            arr[0] = boss;
            Array.Copy(extra, 0, arr, 1, extra.Length);
            return arr;
        }

        public EntitySnapshot[] BuildExtraEntities(long elapsed, string? phaseId, long phaseElapsed)
        {
            if (phaseId is null || !_phasesById.TryGetValue(phaseId, out var phase))
                return [];

            var chosenIdx = ResolveChosenTransitionIndex(phase);
            if (chosenIdx < 0 || chosenIdx >= phase.Transitions.Count)
                return [];

            var tr = phase.Transitions[chosenIdx];
            // 只给合成轨迹提供生命周期边沿；真实身份与时序必须另经 replay-encounter 校验。
            var retirement = tr.Trigger;
            long earliest = 0;
            // 暂离后会复活的首领：外层 time 只限制最早退场，内层仍为同实例的 HP + 可选中边沿。
            if (retirement.Kind == TimelinePhaseTriggerKind.All && retirement.Children.Count == 2
                && retirement.Children.FirstOrDefault(c => c.Kind == TimelinePhaseTriggerKind.Time) is { } guard
                && retirement.Children.FirstOrDefault(c => c.Kind == TimelinePhaseTriggerKind.All) is { } inner)
            {
                earliest = guard.AtMs;
                retirement = inner;
            }
            if (retirement.Kind == TimelinePhaseTriggerKind.All && retirement.Children.Count == 2
                && retirement.Children.FirstOrDefault(c => c.Kind == TimelinePhaseTriggerKind.HpBelow) is { } hp
                && retirement.Children.Any(c => c.Kind == TimelinePhaseTriggerKind.TargetableChanged && !c.Targetable))
            {
                var retired = phaseElapsed >= Math.Max(earliest, EstimateTriggerOffset(phase) + _traj.PerturbMs);
                return [default(EntitySnapshot) with
                {
                    ObjectId = 0x5000_0002UL, DataId = hp.EntityDataId ?? PrimaryBossDataId, BattleNpcNameId = hp.BnpcNameId,
                    Category = CombatEntityCategory.Hostile, IsBoss = true, IsHostile = true, InCombat = true,
                    IsTargetable = !retired, CurrentHp = retired ? 1u : BossMaxHp, MaxHp = BossMaxHp,
                }];
            }
            if (tr.Trigger.Kind == TimelinePhaseTriggerKind.ActorSpawn)
            {
                var triggerAt = Math.Max(500L, EstimateTriggerOffset(phase) + _traj.PerturbMs);
                if (phaseElapsed >= triggerAt)
                {
                    return
                    [
                        new EntitySnapshot(
                            0x5000_0001UL,
                            tr.Trigger.EntityDataId ?? 99999u,
                            CombatEntityCategory.Hostile,
                            new Vector3(0, 0, 5f),
                            1f,
                            0f,
                            false,
                            false,
                            null,
                            null,
                            true,
                            true,
                            false,
                            true,
                            100_000,
                            100_000,
                            null,
                            null,
                            null)
                        {
                            BattleNpcNameId = tr.Trigger.NameId,
                        }
                    ];
                }
            }

            return [];
        }

        private int ResolveChosenTransitionIndex(TimelinePhase phase)
        {
            if (phase.Transitions.Count == 0)
                return -1;

            if (_traj.BranchChoiceByPhase.TryGetValue(phase.Id, out var explicitIdx))
            {
                var visit = _visitCounts.GetValueOrDefault(phase.Id, 1);
                if (phase.Reentrant && phase.Transitions.Count >= 2)
                {
                    // 乱序池重入：按访问次数轮流选择分支，使全部池分支都得以执行，随后由 Variable 转移收敛。
                    var nonVarCount = phase.Transitions.Count(static t => t.Trigger.Kind != TimelinePhaseTriggerKind.Variable);
                    if (nonVarCount > 0)
                        return (explicitIdx + visit - 1) % nonVarCount;
                }
                return Math.Clamp(explicitIdx, 0, phase.Transitions.Count - 1);
            }

            return 0;
        }

        private static long EstimateTriggerOffset(TimelinePhase phase)
        {
            var maxEv = phase.Events.Count > 0 ? phase.Events.Max(static e => e.OffsetMs + 2_000L) : 5_000L;
            return Math.Max(5_000L, maxEv);
        }
    }

    private sealed class RecordingBindingDispatcher(
        IBindingDispatcher inner,
        List<RecordedDispatch> dispatches,
        SimulatedCombatWorld world) : IBindingDispatcher
    {
        public BindingDispatchResult Dispatch(Binding binding, PackageSessionKey? sessionKey = null, string? invokerKey = null)
        {
            var result = inner.Dispatch(binding, sessionKey, invokerKey);
            dispatches.Add(new RecordedDispatch(world.MonotonicTimeMs, binding.Kind, binding.Name, result.Outcome));
            return result;
        }

        public BindingDispatchResult Dispatch(PriorityRequestTemplate template, InvocationKind sourceKind, string sourceKey, PackageSessionKey? sessionKey = null) =>
            inner.Dispatch(template, sourceKind, sourceKey, sessionKey);
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> EmptyKeys = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: EmptyKeys, Control: false, Shift: false, Alt: false);
    }
}
