using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.TrustReplay.Adjudication;
using AEAssist4.TrustReplay.Data;
using AEAssist4.TrustReplay.Waymarks;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.TrustReplay.Engine;

/// <summary>
/// 三引擎无伤害闭环仿真内核：
/// 在同一 <see cref="CombatFrame"/> 与共享 <see cref="IRunBlackboard"/> 上，
/// 同时驱动 <b>Timeline（职业对策轴）</b> + <b>Trust（Boss 机制与 10Hz/150ms 避险）</b> + <b>ACR（动态加载 23 职业 DLL）</b>，
/// 替代 1 名 0 死亡目标玩家（支持跨职业替身），完全剥离伤害随机数并实时耦合走位断读条、身位射程、位移技能回写与防击退/团辅对齐。
/// </summary>
public sealed class TriEngineReplayRunner
{
    private const long BaseSimTimeMs = 1_000L;
    private const float DefaultMoveSpeed = 6.0f;
    private const float SprintMoveSpeed = 7.8f;
    private const float SprintDurationSec = 10.0f;
    private const float SprintCooldownSec = 60.0f;
    private const float DefaultBossMeleeBonus = 3.0f;

    // 进程级单实例门禁：CoreEntry.Initialize 会写入静态 App 服务定位器，不可并发创建两个宿主实例。
    private static readonly SemaphoreSlim HostInitGate = new(1, 1);

    /// <summary>对给定 <see cref="EncounterTape"/> 执行三引擎无伤害闭环回放。</summary>
    public TriEngineReplayReport Run(EncounterTape tape, TriEngineReplayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tape);
        options ??= new TriEngineReplayOptions();

        HostInitGate.Wait();
        try
        {
            return RunCore(tape, options);
        }
        finally
        {
            HostInitGate.Release();
        }
    }

    private static TriEngineReplayReport RunCore(EncounterTape tape, TriEngineReplayOptions options)
    {
        var wallSw = Stopwatch.StartNew();
        var timeline = tape.Timeline;
        var stepMs = Math.Max(10L, options.StepMs);
        var stepSec = stepMs * 0.001f;
        var totalDurationMs = options.MaxSimDurationMs > 0
            ? Math.Min(Math.Max(stepMs, timeline.DurationMs), options.MaxSimDurationMs)
            : Math.Max(stepMs, timeline.DurationMs);

        // 1. 选择 0 死亡替换目标（允许跨职业替身）。
        var substitution = SubstitutionTargetSelector.Select(
            tape,
            requestedJobId: options.RequestedJobId,
            explicitActorId: options.ExplicitTargetActorId,
            explicitPosition: options.ExplicitPartyPosition);

        var subJob = substitution.SubstituteJobId;
        var subRole = ReplayInputLoader.ResolveJobRole(subJob);
        var subPos = substitution.Target.PartyPosition != PartyPosition.None
            ? substitution.Target.PartyPosition
            : PartyPosition.D1;

        var effectiveSelection = ResolveStrategySelection(options);
        var effectivePresetId = !string.IsNullOrWhiteSpace(effectiveSelection?.PresetId)
            ? effectiveSelection.PresetId
            : TrustSettings.StrategyProfileGame8;
        var resolvedModuleKey = !string.IsNullOrWhiteSpace(options.ModuleKey)
            ? options.ModuleKey!.Trim()
            : (!string.IsNullOrWhiteSpace(tape.EncounterKey) ? tape.EncounterKey : "auto");

        // 2. 构建无伤害模式世界（SimulationMode.MechanicsOnly）。
        var world = new SimulatedCombatWorld
        {
            Mode = SimulationMode.MechanicsOnly,
            EnforcePositionals = subRole == JobRole.MeleeDps,
            RecordDiagnostics = true,
        };

        var actorById = new Dictionary<long, ReplayActorTrack>(timeline.Actors.Count);
        var allyTracks = new List<ReplayActorTrack>(8);
        var worldTracks = new List<ReplayActorTrack>(timeline.Actors.Count);
        foreach (var track in timeline.Actors)
        {
            actorById[track.ActorId] = track;
            if (track.Kind == ReplayEntityKind.Player)
            {
                if (track.ActorId != substitution.Target.ActorId)
                    allyTracks.Add(track);
            }
            else
            {
                worldTracks.Add(track);
            }
        }

        var selfTrack = substitution.Ghost.OriginalTrack;
        var selfObjectId = selfTrack?.ObjectId ?? 0x1000_0001UL;
        var startXZ = Vector2.Zero;
        var startFacing = 0f;
        if (selfTrack is not null)
            SparseTrajectoryReconstructor.SamplePoseClamped(selfTrack, 0L, out startXZ, out startFacing, out _, out _, out _);

        var playerPos = new Vector3(startXZ.X, 0f, startXZ.Y);
        var playerFacing = startFacing;

        world.SetPlayer(SimulatedPlayer.Default with
        {
            ObjectId = selfObjectId,
            Job = subJob,
            Role = subRole,
            Level = 100,
            PositionYalms = playerPos,
            FacingRadians = playerFacing,
            IsMoving = false,
        });

        var jobDef = JobCatalog.For(subJob);
        if (jobDef is not null)
        {
            world.DeclareRange(jobDef.World.ActionsForLevel(100));
            if (jobDef.World.Potion is { } potion)
            {
                world.Declare(potion);
                world.SetPotionItemId(potion.ActionId);
            }

            world.SetGauge(jobDef.World.CreateGaugeModel().GetPayload());
        }

        // 将 7 名队友的真实 FFLogs 团辅窗口注入无伤害世界，保证确定性威力账本反映真实团辅漂移。
        var filteredRaidBuffs = tape.PartyRaidBuffs
            .Where(w => w.SourceActorId != substitution.Target.ActorId)
            .ToList();
        var supportWindows = filteredRaidBuffs
            .Select(static w => new SimulatedSupportWindow(w.StartMs, w.EndMs))
            .ToArray();
        if (supportWindows.Length > 0)
        {
            world.DeclareParty(SimulatedPartySpec.Default with { SupportWindows = supportWindows });
        }

        world.SetEncounter(world.Encounter with
        {
            InCombat = true,
            InBossBattle = true,
            DutyState = DutyState.InProgress,
            IsHighEndDuty = true,
            TerritoryId = timeline.TerritoryId,
            WeatherId = timeline.InitialWeatherId,
        });

        var tempConfigDir = Path.Combine(Path.GetTempPath(), "ae-tri-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempConfigDir);
        var timelineStaged = false;
        if (options.EnableTimeline && !string.IsNullOrWhiteSpace(options.JobTimelineJson))
        {
            timelineStaged = TryStageTimelineFiles(tempConfigDir, options.EncounterTimelineJson, options.JobTimelineJson);
        }

        var clock = new ReplayComputeClock();
        var simNowMs = BaseSimTimeMs;
        var hasActiveWaymarks = !options.DisableWaymarks && tape.Waymarks is { HasAnyActive: true };
        var waymarkSource = options.DisableWaymarks ? "disabled" : (hasActiveWaymarks ? tape.WaymarkSource : "none");

        using var packLoader = CreatePackLoader(options);
        using var delayedExecutor = new ReplayDelayedTacticalExecutor(() => simNowMs, kernel: null, defaultSimulatedComputeLatencyMs: options.SimulatedComputeLatencyMs);
        var quantizer = new ReplayPacketQuantizer(options.NetworkProfile);
        var host = new MockDalamudHost(world, tempConfigDir);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);

        try
        {
            using var core = CoreEntry.Initialize(services, overrides =>
            {
                overrides.AddSingleton(world);
                SimulatorEnvironment.Apply(overrides, world);
                overrides.AddSingleton<ICombatHotkeyInput>(new TriReplayHotkeyInput());
            });

            // 注入可选场地标点到 MockMemApiFieldMarkers（无标点则保持默认全未激活，零影响）。
            if (App.Resolve<IMemApiFieldMarkers>() is MockMemApiFieldMarkers mockMarkers)
            {
                if (hasActiveWaymarks)
                    mockMarkers.Load(tape.Waymarks!.ToFieldMarkerStates());
                else
                    mockMarkers.ClearAll();
            }

            var config = App.Resolve<Configuration>();
            config.Probe.Enabled = false;
            config.Trust.Enabled = options.EnableTrust;
            config.Trust.AsyncSolverEnabled = options.AsyncSolverEnabled;
            config.Trust.Radar.Enabled = false;
            config.Trust.Coop.ForceHumanPartyMode = true;
            config.Trust.ActiveStrategyProfileId = NormalizeGlobalStrategyId(effectivePresetId);
            if (effectiveSelection is not null)
                config.Trust.EncounterStrategies[resolvedModuleKey] = effectiveSelection.Clone();

            var runBlackboard = App.Resolve<RunBlackboardService>();
            runBlackboard.ResetRun(1L);
            using var trustHost = new TrustEncounterHost(packLoader, clock, runBlackboardService: runBlackboard, configuration: config);

            // 可选加载真实 ACR 包。
            var acrLoaded = false;
            string? loadedRotationId = null;
            var combatService = App.Resolve<ICombatRoutineService>();
            if (options.EnableAcr && !string.IsNullOrWhiteSpace(options.AcrDirectory) && Directory.Exists(options.AcrDirectory))
            {
                var manager = App.Resolve<RotationManager>();
                manager.SetAcrRootDirectory(options.AcrDirectory);
                manager.ReloadAll();

                var candidates = manager.Snapshot.LoadedRotations;
                var picked = candidates.FirstOrDefault(r =>
                    !string.IsNullOrWhiteSpace(options.RotationId)
                    && string.Equals(r.Identity.RotationId.Value, options.RotationId, StringComparison.OrdinalIgnoreCase))
                    ?? candidates.FirstOrDefault(r => r.SupportedJobs.Contains(subJob));

                if (picked is not null && manager.SelectRotationByKey(picked.Key))
                {
                    acrLoaded = true;
                    loadedRotationId = picked.Identity.RotationId.Value;
                    combatService.IsEnabled = true;
                    combatService.IsBurstEnabled = true;
                    combatService.IsAoeEnabled = true;
                    combatService.PartyPositionOverride = subPos;
                }
            }

            var strategyCatalog = new StrategyProfileCatalog(ParseStrategyPresetKind(effectivePresetId));
            var coordinator = new TrustCombatCoordinator(
                config,
                new TrustWorldHintsChannel(),
                new AutoHazardSensor(new EmptyActionGeometryData()),
                new AllyKinematicsTracker(),
                new CooperativeHazardResolver(),
                new HybridAvoidanceSolver(),
                new BuiltInDungeonCatalog(),
                new RollingWalkablePatch(),
                new RadarSnapshotDoubleBuffer(),
                computeClock: clock,
                sprintReservationAdvisor: new TimelineSprintReservationAdvisor(),
                strategyCatalog: strategyCatalog,
                choreographyBuilder: new ChoreographyGraphBuilder(),
                slotSolver: new CombinatorialSlotSolver(),
                computeExecutor: delayedExecutor,
                realtimeGuard: new SyncRealtimeGuard(),
                encounterHost: trustHost);

            if (options.EnableTrust)
            {
                if (options.ModuleInstance is not null)
                {
                    trustHost.ActivateModule(options.ModuleInstance, resolvedModuleKey, timeline.TerritoryId);
                    if (effectiveSelection is not null)
                        options.ModuleInstance.ApplyStrategySelection(effectiveSelection);
                }
                else if (trustHost.TryActivateForEncounter(timeline.TerritoryId, 0u, resolvedModuleKey)
                    && trustHost.ActiveModule is not null
                    && effectiveSelection is not null)
                {
                    trustHost.ActiveModule.ApplyStrategySelection(effectiveSelection);
                }
            }

            var adjudicator = new MechanicAdjudicator();
            var previousHazards = new List<HazardPrimitive>(32);
            var previousMandatoryGoals = new List<SdkGoalSpec>(8);
            var activeStatuses = new Dictionary<(ulong Target, uint StatusId), (ulong Source, uint StatusId, long ExpireAtMs, byte Stacks, ushort ExtraParam)>();
            var activeRaidBuffKeys = new HashSet<(ulong Target, uint StatusId)>();
            var worldStatusCopyBuf = new StatusSnapshot[SimulatedCombatWorld.StatusCapacity];
            var activeCasts = new Dictionary<ulong, (uint ActionId, long EndAtMs)>();
            var bossTrack = worldTracks.FirstOrDefault(static t => t.Kind == ReplayEntityKind.Boss);

            var traceFrames = options.CaptureFrameTrace ? new List<TriReplayFrameSnapshot>((int)(totalDurationMs / stepMs / Math.Max(1, options.TraceSampleEveryTicks)) + 4) : null;
            var bossTrackBars = new List<GanttBarItem>(64);
            var timelineBars = new List<GanttBarItem>(32);
            var substituteCastBars = new List<GanttBarItem>(256);

            var lastObservedTargetId = 0UL;
            var eventCursor = 0;
            var lastUseLogCursor = 0;
            var lastMoveInterruptCount = 0;
            var displacementActionsApplied = 0;
            var sprintActivations = 0;
            var sprintBuffRemSec = 0f;
            var sprintCooldownRemSec = 0f;
            var totalMoveDistance = 0.0;
            var bossTargetableSec = 0.0;
            var outOfRangeLossMs = 0L;
            var actionsInRaidBuff = 0;
            var estimatedGcds = 0;
            long lastGcdAtMs = -10_000L;
            long tickIndex = 0L;
            bool wipedEarly = false;
            long? wipedAtMs = null;

            var entitiesBuf = new List<EntitySnapshot>(32);
            var partyBuf = new List<PartyMemberSnapshot>(8);
            var statusBuf = new List<StatusSnapshot>(48);
            var frameActionEffects = new List<ReplayTimelineEvent>(8);
            var frameEventsBuf = new List<CombatEvent>(16);

            for (long elapsedMs = 0L; elapsedMs <= totalDurationMs; elapsedMs += stepMs)
            {
                tickIndex++;
                simNowMs = BaseSimTimeMs + elapsedMs;
                if (elapsedMs > 0L)
                    world.Advance(stepMs);

                delayedExecutor.FlushDueDeliveries(simNowMs);
                PruneExpired(activeCasts, activeStatuses, elapsedMs, world);
                if (sprintCooldownRemSec > 0f)
                    sprintCooldownRemSec = MathF.Max(0f, sprintCooldownRemSec - stepSec);
                if (sprintBuffRemSec > 0f)
                    sprintBuffRemSec = MathF.Max(0f, sprintBuffRemSec - stepSec);

                // (a) 收集外生事件窗口 [prev, elapsedMs]。
                frameEventsBuf.Clear();
                frameActionEffects.Clear();
                ushort ordinal = 0;

                while (eventCursor < timeline.Events.Count && timeline.Events[eventCursor].AtMs <= elapsedMs)
                {
                    var te = timeline.Events[eventCursor++];
                    var srcObjId = ResolveObjectId(te.SourceActorId, actorById, selfObjectId);
                    var tgtObjId = te.TargetActorId.HasValue
                        ? ResolveObjectId(te.TargetActorId.Value, actorById, selfObjectId)
                        : (ulong?)null;

                    switch (te.Kind)
                    {
                        case ReplayTimelineEventKind.CastStarted:
                            if (!actorById.TryGetValue(te.SourceActorId, out var cSrc) || cSrc.Kind != ReplayEntityKind.Player)
                            {
                                var dur = te.CastDurationMs ?? 3_000L;
                                activeCasts[srcObjId] = (te.ActionId, te.AtMs + dur);
                                bossTrackBars.Add(new GanttBarItem(te.AtMs, te.AtMs + dur, te.Label ?? $"Cast {te.ActionId}", te.ActionId, "boss-cast"));
                                frameEventsBuf.Add(new CombatEvent(CombatEventKind.CastStarted, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, tgtObjId));
                            }
                            break;

                        case ReplayTimelineEventKind.ActionEffect:
                            frameActionEffects.Add(te);
                            if (!actorById.TryGetValue(te.SourceActorId, out var aeSrc) || aeSrc.Kind != ReplayEntityKind.Player)
                            {
                                frameEventsBuf.Add(new CombatEvent(CombatEventKind.ActionEffect, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, tgtObjId, AuxiliaryValue: te.AuxValue));
                            }
                            break;

                        case ReplayTimelineEventKind.StatusApplied:
                            var stTarget = tgtObjId ?? srcObjId;
                            var stDur = te.DurationMs ?? 15_000L;
                            var stStacks = (byte)Math.Clamp(te.AuxValue, 1u, 255u);
                            activeStatuses[(stTarget, te.ActionId)] = (srcObjId, te.ActionId, te.AtMs + stDur, stStacks, 0);
                            world.ApplyNpcStatus(stTarget, te.ActionId, srcObjId, stDur, stStacks);
                            frameEventsBuf.Add(new CombatEvent(CombatEventKind.StatusApplied, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, stTarget, AuxiliaryValue: te.AuxValue));
                            break;

                        case ReplayTimelineEventKind.StatusRemoved:
                            var rmTarget = tgtObjId ?? srcObjId;
                            activeStatuses.Remove((rmTarget, te.ActionId));
                            world.RemoveNpcStatus(rmTarget, te.ActionId);
                            frameEventsBuf.Add(new CombatEvent(CombatEventKind.StatusRemoved, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, rmTarget));
                            break;

                        case ReplayTimelineEventKind.Headmarker:
                            frameEventsBuf.Add(new CombatEvent(CombatEventKind.Headmarker, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, tgtObjId, AuxiliaryValue: te.AuxValue));
                            break;

                        case ReplayTimelineEventKind.Tether:
                            frameEventsBuf.Add(new CombatEvent(CombatEventKind.Tether, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, tgtObjId, AuxiliaryValue: te.AuxValue));
                            break;

                        case ReplayTimelineEventKind.NpcYell:
                            frameEventsBuf.Add(new CombatEvent(CombatEventKind.NpcYell, srcObjId, te.ActionId, simNowMs, ++ordinal, (ulong)te.Sequence, tgtObjId, AuxiliaryValue: te.AuxValue));
                            break;

                        case ReplayTimelineEventKind.WeatherChanged:
                            world.SetEncounter(world.Encounter with { WeatherId = (byte)Math.Clamp(te.AuxValue, 1u, 255u) });
                            break;
                    }
                }

                // (b) 结算本帧敌方 ActionEffect 对替身的几何受击/减伤/防击退判定。
                var ghostXZ = startXZ;
                var ghostFacing = startFacing;
                if (selfTrack is not null)
                    SparseTrajectoryReconstructor.SamplePoseClamped(selfTrack, elapsedMs, out ghostXZ, out ghostFacing, out _, out _, out _);

                var serverNowXZ = quantizer.GetServerPositionAt(simNowMs);
                var playerHasMitigation = HasActiveMitigation(world, elapsedMs);
                var playerKbImmune = HasActiveKnockbackImmunity(world);

                for (var i = 0; i < frameActionEffects.Count; i++)
                {
                    var ae = frameActionEffects[i];
                    if (actorById.TryGetValue(ae.SourceActorId, out var srcT) && srcT.Kind == ReplayEntityKind.Player)
                        continue;

                    if (timeline.HitRules.TryGetValue(ae.ActionId, out var rule))
                    {
                        if (rule.Kind == ReplayHitRuleKind.Unavoidable)
                        {
                            adjudicator.RecordHazardCheck(elapsedMs, trustHost.ActivePhaseId, ae.ActionId, ae.Label, ae.SourceDataId,
                                isUnavoidable: true, wasHit: true, isFatal: false, serverNowXZ, ghostXZ, 0f, 0.0, "Unavoidable");
                            adjudicator.RecordMitigationCheck(elapsedMs, ae.ActionId, ae.Label, playerHasMitigation, serverNowXZ, ghostXZ);
                        }
                        else if (previousHazards.Count > 0)
                        {
                            EvaluateHazardHit(adjudicator, previousHazards, quantizer, simNowMs, elapsedMs, trustHost.ActivePhaseId, ae, serverNowXZ, ghostXZ);
                        }
                    }
                    else if (previousHazards.Count > 0)
                    {
                        EvaluateHazardHit(adjudicator, previousHazards, quantizer, simNowMs, elapsedMs, trustHost.ActivePhaseId, ae, serverNowXZ, ghostXZ);
                    }

                    if (ae.Kind == ReplayTimelineEventKind.ActionEffect && ae.IsUnavoidable)
                        adjudicator.RecordMitigationCheck(elapsedMs, ae.ActionId, ae.Label, playerHasMitigation, serverNowXZ, ghostXZ);
                }

                // (c) 装配 8 人小队 + Boss/Helper/EventObj 快照并同步至无伤害世界。
                partyBuf.Clear();
                entitiesBuf.Clear();
                var traceActors = traceFrames is not null && (tickIndex % Math.Max(1, options.TraceSampleEveryTicks) == 0)
                    ? new List<ReplayActorFramePose>(16)
                    : null;

                partyBuf.Add(new PartyMemberSnapshot(1, selfObjectId, subJob, 100, 100_000u, 100_000u, 10_000u, 10_000u, false)
                {
                    Role = subRole,
                    ResolvedPartyPosition = subPos,
                    PositionYalms = playerPos,
                    FacingRadians = playerFacing,
                });

                var slot = 2;
                foreach (var ally in allyTracks)
                {
                    if (partyBuf.Count >= 8)
                        break;
                    var sampleMs = elapsedMs;
                    if (options.Perturbation is { DelayAllySec: > 0f } p
                        && (!p.DelayAllyPosition.HasValue || p.DelayAllyPosition == ally.PartyPosition))
                    {
                        sampleMs = Math.Max(0L, elapsedMs - (long)MathF.Round(p.DelayAllySec * 1000f));
                    }

                    SparseTrajectoryReconstructor.SamplePoseClamped(ally, sampleMs, out var axz, out var afacing, out _, out _, out _);
                    var dead = ally.DeathAtMs.HasValue && elapsedMs >= ally.DeathAtMs.Value;
                    if (options.Perturbation is { KillAllyAtMs: { } kMs } kp && kp.KillAllyPosition == ally.PartyPosition && elapsedMs >= kMs)
                        dead = true;

                    partyBuf.Add(new PartyMemberSnapshot((byte)slot++, ally.ObjectId, ally.JobId, 100, dead ? 0u : 100_000u, 100_000u, 10_000u, 10_000u, dead)
                    {
                        Role = ally.Role,
                        ResolvedPartyPosition = ally.PartyPosition,
                        PositionYalms = new Vector3(axz.X, 0f, axz.Y),
                        FacingRadians = afacing,
                    });
                    traceActors?.Add(new ReplayActorFramePose(ally.ActorId, "Player", ally.PartyPosition.ToString(), axz.X, axz.Y, afacing, !dead));
                }

                EntitySnapshot? primaryBoss = null;
                Vector2? bossPosXZ = null;
                float bossHitbox = 4f;
                foreach (var wt in worldTracks)
                {
                    if (!wt.IsPresentAt(elapsedMs))
                        continue;

                    SparseTrajectoryReconstructor.SamplePoseClamped(wt, elapsedMs, out var wxz, out var wfacing, out var wmoving, out var wtargetable, out _);
                    var hasCast = activeCasts.TryGetValue(wt.ObjectId, out var cInfo);
                    var snap = new EntitySnapshot(
                        wt.ObjectId,
                        wt.DataId,
                        wt.Kind == ReplayEntityKind.Boss ? CombatEntityCategory.Hostile : CombatEntityCategory.Friendly,
                        new Vector3(wxz.X, 0f, wxz.Y),
                        wt.HitboxRadiusYalms,
                        wfacing,
                        wmoving,
                        hasCast,
                        hasCast ? cInfo.ActionId : null,
                        hasCast ? Math.Max(0L, cInfo.EndAtMs - elapsedMs) : null,
                        wtargetable,
                        wt.Kind == ReplayEntityKind.Boss,
                        false,
                        true,
                        wt.MaxHp,
                        wt.MaxHp,
                        null,
                        null,
                        selfObjectId)
                    {
                        IsBoss = wt.Kind == ReplayEntityKind.Boss,
                    };
                    entitiesBuf.Add(snap);
                    if (primaryBoss is null && wt.Kind == ReplayEntityKind.Boss)
                    {
                        primaryBoss = snap;
                        bossPosXZ = wxz;
                        bossHitbox = wt.HitboxRadiusYalms;
                    }

                    traceActors?.Add(new ReplayActorFramePose(wt.ActorId, wt.Kind.ToString(), null, wxz.X, wxz.Y, wfacing, true));
                }

                world.SetParty(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(partyBuf));
                if (entitiesBuf.Count > 0)
                {
                    var simEnts = new SimEntity[entitiesBuf.Count];
                    for (var i = 0; i < entitiesBuf.Count; i++)
                        simEnts[i] = new SimEntity(entitiesBuf[i], $"Entity_{entitiesBuf[i].ObjectId}");
                    world.SetEntities(simEnts);
                    if (primaryBoss is { } bossSnap && bossSnap.IsTargetable == true)
                    {
                        world.SetCurrentTarget(bossSnap.ObjectId);
                        if (lastObservedTargetId != bossSnap.ObjectId)
                        {
                            lastObservedTargetId = bossSnap.ObjectId;
                            world.SetUserTargetObservation(TargetObservationOrigin.User, bossSnap.ObjectId, CombatEntityCategory.Hostile);
                        }
                    }
                }

                // 增量同步真实团辅状态至模拟世界（绝不调用 SetStatuses 覆盖 ACR 自身 Buff/Proc/减伤/DoT）。
                for (var b = 0; b < filteredRaidBuffs.Count; b++)
                {
                    var wb = filteredRaidBuffs[b];
                    ulong targetId = wb.IsTargetDebuff && primaryBoss is { } bossRef ? bossRef.ObjectId : selfObjectId;
                    var key = (targetId, wb.StatusId);
                    var shouldBeActive = elapsedMs >= wb.StartMs && elapsedMs <= wb.EndMs;
                    if (shouldBeActive && activeRaidBuffKeys.Add(key))
                    {
                        var remMs = Math.Max(500L, wb.EndMs - elapsedMs);
                        world.ApplyNpcStatus(targetId, wb.StatusId, (ulong)Math.Max(1L, wb.SourceActorId), remMs, 1);
                    }
                    else if (!shouldBeActive && activeRaidBuffKeys.Remove(key))
                    {
                        world.RemoveNpcStatus(targetId, wb.StatusId);
                    }
                }

                // 读取模拟世界实时全量状态（包含 ACR 自身的沉稳/亲疏/减伤/疾跑/DoT + 注入的敌方点名与队友团辅）。
                statusBuf.Clear();
                if (world.TryCopyStatuses(worldStatusCopyBuf, out var liveStatusCount))
                {
                    for (var s = 0; s < liveStatusCount; s++)
                        statusBuf.Add(worldStatusCopyBuf[s]);
                }
                else
                {
                    foreach (var kv in activeStatuses)
                    {
                        var st = kv.Value;
                        statusBuf.Add(new StatusSnapshot(kv.Key.Target, st.StatusId, st.Source, Math.Max(0L, st.ExpireAtMs - elapsedMs), st.Stacks)
                        {
                            ExtraParam = st.ExtraParam,
                        });
                    }
                }

                // (d) 触发宿主框架帧 → TimelineInterpreter + ACR CombatScheduler 在同一帧运行。
                host.MockFramework.TriggerFrame();

                // (e) 检查 ACR 是否打出了新的技能（位移技能立即回写坐标 + 记录甘特条 + 统计团辅内施法）。
                while (lastUseLogCursor < world.UseLog.Count)
                {
                    var (useAtMs, usedActionId) = world.UseLog[lastUseLogCursor++];
                    var inBuff = RaidBuffCatalog.ComputeCombinedMultiplier(filteredRaidBuffs, elapsedMs, out _) > 1.001f;
                    if (inBuff)
                        actionsInRaidBuff++;

                    var isGcd = elapsedMs - lastGcdAtMs >= 1_800L;
                    if (isGcd)
                    {
                        estimatedGcds++;
                        lastGcdAtMs = elapsedMs;
                    }

                    substituteCastBars.Add(new GanttBarItem(elapsedMs, elapsedMs + (isGcd ? 2_400L : 600L), $"Action {usedActionId}", usedActionId, isGcd ? "gcd" : "ogcd", inBuff));

                    if (DefensiveActionMap.TryGet(usedActionId, out var defSpec))
                    {
                        timelineBars.Add(new GanttBarItem(elapsedMs, elapsedMs + defSpec.DurationMs, defSpec.Name, usedActionId, defSpec.Category.ToString(), true));
                        if (defSpec.Category == DefensiveActionCategory.Sprint && sprintCooldownRemSec <= 0f)
                        {
                            sprintActivations++;
                            sprintBuffRemSec = SprintDurationSec;
                            sprintCooldownRemSec = SprintCooldownSec;
                        }
                    }

                    if (ActionDisplacementCatalog.TryGet(usedActionId, out var dispSpec))
                    {
                        var nextXZ = ActionDisplacementCatalog.ApplyDisplacement(dispSpec, new Vector2(playerPos.X, playerPos.Z), playerFacing, bossPosXZ, bossHitbox);
                        var d = Vector2.Distance(new Vector2(playerPos.X, playerPos.Z), nextXZ);
                        if (d > 0.05f)
                        {
                            playerPos = new Vector3(nextXZ.X, 0f, nextXZ.Y);
                            totalMoveDistance += d;
                            displacementActionsApplied++;
                            world.SetPlayer(world.Player with { PositionYalms = playerPos, FacingRadians = playerFacing });
                            quantizer.RecordClientSample(simNowMs, nextXZ, playerFacing, isMoving: false, forceExplicitTeleport: true);
                        }
                    }
                }

                // 检查是否发生了因滑步外移动导致的真实读条打断。
                if (world.MoveInterruptedCastCount > lastMoveInterruptCount)
                {
                    lastMoveInterruptCount = world.MoveInterruptedCastCount;
                    adjudicator.RecordCastInterrupt(elapsedMs, new Vector2(playerPos.X, playerPos.Z), ghostXZ, "Movement interrupted cast outside 500ms slidecast window");
                }

                // (f) 驱动 Trust 引擎求解（读取同一帧 + 共享黑板 + 防击退状态）。
                var trustFrame = new CombatFrame
                {
                    Header = new CombatFrameHeader(simNowMs, timeline.TerritoryId, 42UL),
                    Encounter = world.Encounter,
                    Player = new PlayerSnapshot(
                        selfObjectId,
                        subJob,
                        100,
                        playerPos,
                        playerFacing,
                        100_000u,
                        100_000u,
                        10_000u,
                        10_000u,
                        world.Player.IsMoving,
                        world.CastRemainingMs is > 0,
                        null,
                        world.CastRemainingMs,
                        false,
                        true,
                        primaryBoss?.ObjectId)
                    {
                        Role = subRole,
                    },
                    Entities = entitiesBuf.ToArray(),
                    Party = partyBuf.ToArray(),
                    Statuses = statusBuf.ToArray(),
                    Events = new CombatEventBatch(simNowMs, simNowMs, new EventLoss(EventLossKind.Complete, null), frameEventsBuf.ToArray()),
                };

                float? moveTargetX = null;
                float? moveTargetZ = null;
                var moved = false;

                if (options.EnableTrust)
                {
                    coordinator.OnCombatFrame(in trustFrame, isCombatPaused: false, isCombatStopped: false);

                    if (coordinator.ConsumeScheduledSprintRequest(out _, out _, out _, out _) && sprintCooldownRemSec <= 0f)
                    {
                        sprintActivations++;
                        sprintBuffRemSec = SprintDurationSec;
                        sprintCooldownRemSec = SprintCooldownSec;
                        timelineBars.Add(new GanttBarItem(elapsedMs, elapsedMs + 10_000L, "Sprint", 3u, "Sprint", true));
                    }

                    var micro = coordinator.LatestMicroRequest;
                    var speed = sprintBuffRemSec > 0f ? SprintMoveSpeed : DefaultMoveSpeed;
                    if (micro.IsActive)
                    {
                        var curXZ = new Vector2(playerPos.X, playerPos.Z);
                        var dstXZ = new Vector2(micro.TargetPoint3D.X, micro.TargetPoint3D.Z);
                        moveTargetX = dstXZ.X;
                        moveTargetZ = dstXZ.Y;

                        var delta = dstXZ - curXZ;
                        var dist = delta.Length();
                        if (dist > 0.05f)
                        {
                            var stepDist = MathF.Min(dist, speed * stepSec);
                            var nextXZ = curXZ + (delta / dist) * stepDist;
                            playerPos = new Vector3(nextXZ.X, 0f, nextXZ.Y);
                            playerFacing = MathF.Atan2(delta.X, delta.Y);
                            totalMoveDistance += stepDist;
                            moved = true;
                        }
                    }

                    previousHazards.Clear();
                    previousMandatoryGoals.Clear();
                    if (trustHost.IsModuleActive)
                    {
                        var hzSpan = trustHost.Sink.Hazards;
                        for (var h = 0; h < hzSpan.Length; h++)
                            previousHazards.Add(hzSpan[h]);
                        var gSpan = trustHost.Sink.RawGoals;
                        for (var g = 0; g < gSpan.Length; g++)
                        {
                            if (gSpan[g].IsMandatory)
                                previousMandatoryGoals.Add(gSpan[g]);
                        }
                    }
                }

                // 回写移动状态至模拟世界（若正在读条且剩 > 500ms 则由 SimulatedCombatWorld 原生触发真实打断！）。
                world.SetPlayer(world.Player with
                {
                    PositionYalms = playerPos,
                    FacingRadians = playerFacing,
                    IsMoving = moved,
                });
                quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), playerFacing, moved);

                // 统计近战输出圈保持率。
                if (primaryBoss is { IsTargetable: true } && bossPosXZ.HasValue)
                {
                    bossTargetableSec += stepSec;
                    var distToBoss = Vector2.Distance(new Vector2(playerPos.X, playerPos.Z), bossPosXZ.Value);
                    if (subRole == JobRole.MeleeDps && distToBoss > bossHitbox + DefaultBossMeleeBonus)
                        outOfRangeLossMs += stepMs;
                }

                // (g) 记录双影 2D 帧快照。
                if (traceFrames is not null && traceActors is not null)
                {
                    var traceHazards = new List<ReplayHazardTraceItem>(previousHazards.Count);
                    for (var h = 0; h < previousHazards.Count; h++)
                    {
                        var hz = previousHazards[h];
                        traceHazards.Add(new ReplayHazardTraceItem(hz.Id, hz.Kind.ToString(), hz.Origin.X, hz.Origin.Y, hz.Param1, hz.Param2, hz.FacingRadians));
                    }

                    traceFrames.Add(new TriReplayFrameSnapshot
                    {
                        AtMs = elapsedMs,
                        PhaseId = trustHost.ActivePhaseId,
                        ClientX = playerPos.X,
                        ClientZ = playerPos.Z,
                        ClientFacingRad = playerFacing,
                        ServerX = serverNowXZ.X,
                        ServerZ = serverNowXZ.Y,
                        GhostX = ghostXZ.X,
                        GhostZ = ghostXZ.Y,
                        GhostFacingRad = ghostFacing,
                        MoveTargetX = moveTargetX,
                        MoveTargetZ = moveTargetZ,
                        SprintActive = sprintBuffRemSec > 0f,
                        KnockbackImmune = playerKbImmune,
                        Actors = traceActors,
                        Hazards = traceHazards,
                    });
                }

                if (options.AdjudicationMode == AdjudicationMode.StrictWipeOnFatal && adjudicator.HasFatalViolation)
                {
                    wipedEarly = true;
                    wipedAtMs = elapsedMs;
                    break;
                }
            }

            // 组装转阶段与团辅及 HumanGhost 甘特条。
            foreach (var ph in tape.PhaseTransitions)
                bossTrackBars.Add(new GanttBarItem(ph.AtMs, ph.AtMs + 2_000L, ph.Label, (uint)ph.PhaseId, "phase", true));

            var raidBuffBars = filteredRaidBuffs
                .Select(static w => new GanttBarItem(w.StartMs, w.EndMs, $"{w.SourcePartyPosition}:{w.Name}", w.StatusId, "raid-buff", true))
                .ToList();

            var ghostBars = substitution.Ghost.CastEvents
                .Select(static c => new GanttBarItem(c.AtMs, c.AtMs + 1_200L, c.Label ?? $"#{c.ActionId}", c.ActionId, "ghost-cast", c.InRaidBuff))
                .ToList();

            var activeSec = Math.Max(0.1, (wipedAtMs ?? totalDurationMs) * 0.001);
            var totalActions = world.UseLog.Count;
            var inBuffRatio = totalActions > 0 ? (double)actionsInRaidBuff / totalActions : 0.0;

            var (scorecard, ghostDiff) = adjudicator.Finalize(
                substitution,
                activeDurationSec: activeSec,
                bossTargetableSec: bossTargetableSec,
                totalActionsUsed: totalActions,
                totalGcdCount: estimatedGcds,
                totalBasePotency: world.TotalPotency,
                totalWeightedPotency: world.TotalWeightedPotency,
                castInterrupts: world.MoveInterruptedCastCount,
                positionalHitRate: world.PositionalHitRate,
                outOfRangeFailures: world.OutOfRangeFailureCount,
                outOfRangeLossMs: outOfRangeLossMs,
                displacementActionsApplied: displacementActionsApplied,
                totalMoveDistanceYalms: totalMoveDistance,
                sprintActivations: sprintActivations,
                actionsInRaidBuffRatio: inBuffRatio);

            wallSw.Stop();

            return new TriEngineReplayReport
            {
                FightKey = timeline.FightKey,
                EncounterKey = tape.EncounterKey,
                ModuleKey = trustHost.ActiveModuleKey ?? resolvedModuleKey,
                StrategyPresetId = effectivePresetId,
                WaymarkSource = waymarkSource,
                HasWaymarks = hasActiveWaymarks,
                Calibration = tape.Calibration,
                Fidelity = tape.Fidelity,
                Substitution = substitution,
                AcrLoaded = acrLoaded,
                LoadedRotationId = loadedRotationId,
                TimelineLoaded = timelineStaged,
                WipedEarly = wipedEarly,
                WipedAtMs = wipedAtMs,
                ElapsedWallMs = wallSw.ElapsedMilliseconds,
                Scorecard = scorecard,
                GhostComparison = ghostDiff,
                Anomalies = adjudicator.Anomalies,
                HitEvents = adjudicator.HitEvents,
                Gantt = new GanttTimelineTrackData
                {
                    BossTrack = bossTrackBars,
                    RaidBuffTrack = raidBuffBars,
                    TimelineCommandTrack = timelineBars,
                    SubstituteCastTrack = substituteCastBars,
                    GhostCastTrack = ghostBars,
                },
                Frames = traceFrames ?? [],
            };
        }
        finally
        {
            if (Directory.Exists(tempConfigDir))
            {
                try { Directory.Delete(tempConfigDir, recursive: true); }
                catch { }
            }
        }
    }

    private static void EvaluateHazardHit(
        MechanicAdjudicator adjudicator,
        List<HazardPrimitive> hazards,
        ReplayPacketQuantizer quantizer,
        long simNowMs,
        long elapsedMs,
        string? phaseId,
        ReplayTimelineEvent ae,
        Vector2 serverPosXZ,
        Vector2 ghostXZ)
    {
        var worstSdf = float.MaxValue;
        HazardPrimitive worst = default;
        for (var h = 0; h < hazards.Count; h++)
        {
            var sdf = hazards[h].SignedDistance(serverPosXZ);
            if (sdf < worstSdf)
            {
                worstSdf = sdf;
                worst = hazards[h];
            }
        }

        if (worstSdf == float.MaxValue)
            return;

        var wasHit = worstSdf < 0f;
        var marginMs = wasHit
            ? 0.0
            : quantizer.ComputeSafetyLeadTimeMs(simNowMs, BaseSimTimeMs, p => worst.SignedDistance(p) >= 0f);

        adjudicator.RecordHazardCheck(
            elapsedMs,
            phaseId,
            ae.ActionId,
            ae.Label,
            ae.SourceDataId,
            isUnavoidable: false,
            wasHit: wasHit,
            isFatal: wasHit && worst.Kind != HazardKind.Circle,
            serverPlayerXZ: serverPosXZ,
            ghostXZ: ghostXZ,
            safetyMarginYalms: worstSdf,
            safetyMarginMs: marginMs,
            reason: $"ActiveHazard:{worst.Kind}");
    }

    private static bool HasActiveMitigation(SimulatedCombatWorld world, long elapsedMs)
    {
        foreach (var (atMs, actionId) in world.UseLog)
        {
            if (!DefensiveActionMap.TryGet(actionId, out var spec))
                continue;
            if (spec.Category is DefensiveActionCategory.PersonalMitigation
                or DefensiveActionCategory.PartyMitigation
                or DefensiveActionCategory.TargetDebuffMitigation
                && elapsedMs >= atMs
                && elapsedMs <= atMs + spec.DurationMs)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasActiveKnockbackImmunity(SimulatedCombatWorld world) =>
        world.HasPlayerStatus(1209u) || world.HasPlayerStatus(160u) || world.HasPlayerStatus(1177u);

    private static void PruneExpired(
        Dictionary<ulong, (uint ActionId, long EndAtMs)> casts,
        Dictionary<(ulong Target, uint StatusId), (ulong Source, uint StatusId, long ExpireAtMs, byte Stacks, ushort ExtraParam)> statuses,
        long elapsedMs,
        SimulatedCombatWorld world)
    {
        List<ulong>? expiredCasts = null;
        foreach (var kv in casts)
        {
            if (kv.Value.EndAtMs <= elapsedMs)
                (expiredCasts ??= []).Add(kv.Key);
        }

        if (expiredCasts is not null)
        {
            foreach (var k in expiredCasts)
                casts.Remove(k);
        }

        List<(ulong Target, uint StatusId)>? expiredStatuses = null;
        foreach (var kv in statuses)
        {
            if (kv.Value.ExpireAtMs <= elapsedMs)
                (expiredStatuses ??= []).Add(kv.Key);
        }

        if (expiredStatuses is not null)
        {
            foreach (var k in expiredStatuses)
            {
                statuses.Remove(k);
                world.RemoveNpcStatus(k.Target, k.StatusId);
            }
        }
    }

    private static ulong ResolveObjectId(long actorId, Dictionary<long, ReplayActorTrack> actorById, ulong fallbackSelfId) =>
        actorById.TryGetValue(actorId, out var track) ? track.ObjectId : fallbackSelfId;

    private static TrustPackLoader CreatePackLoader(TriEngineReplayOptions options) =>
        !string.IsNullOrWhiteSpace(options.PacksDirectory) && Directory.Exists(options.PacksDirectory)
            ? new TrustPackLoader(options.PacksDirectory)
            : new TrustPackLoader();

    private static EncounterStrategySelection? ResolveStrategySelection(TriEngineReplayOptions options)
    {
        if (options.StrategySelection is not null)
            return options.StrategySelection.Clone();
        if (!string.IsNullOrWhiteSpace(options.StrategyPresetId))
            return new EncounterStrategySelection { PresetId = options.StrategyPresetId.Trim() };
        return null;
    }

    private static string NormalizeGlobalStrategyId(string presetId) => presetId.ToLowerInvariant() switch
    {
        "moogle" or "cn" or "cnpug" or "cn-pug" or "guozhi" or "guozi" => TrustSettings.StrategyProfileMoogle,
        "wild" or "wildunified" => TrustSettings.StrategyProfileWildUnified,
        "naur" or "na" or "eu" or "napf" => TrustSettings.StrategyProfileNaPf,
        _ => TrustSettings.StrategyProfileGame8,
    };

    private static StrategyPresetKind ParseStrategyPresetKind(string presetId) => presetId.ToLowerInvariant() switch
    {
        "moogle" or "cn" or "cnpug" or "cn-pug" or "guozhi" or "guozi" => StrategyPresetKind.Moogle,
        "wild" or "wildunified" => StrategyPresetKind.WildUnified,
        "naur" or "na" or "eu" or "napf" => StrategyPresetKind.NaPf,
        _ => StrategyPresetKind.Game8,
    };

    private static bool TryStageTimelineFiles(string configDir, string? encounterJsonOrPath, string jobJsonOrPath)
    {
        try
        {
            var tlDir = Path.Combine(configDir, "Timelines", "replay");
            Directory.CreateDirectory(tlDir);
            var jobText = File.Exists(jobJsonOrPath) ? File.ReadAllText(jobJsonOrPath) : jobJsonOrPath;
            File.WriteAllText(Path.Combine(tlDir, "replay.job.json"), jobText);
            if (!string.IsNullOrWhiteSpace(encounterJsonOrPath))
            {
                var encText = File.Exists(encounterJsonOrPath) ? File.ReadAllText(encounterJsonOrPath) : encounterJsonOrPath;
                File.WriteAllText(Path.Combine(tlDir, "replay.encounter.json"), encText);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed class TriReplayHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> EmptyKeys = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(
                IsFocused: true,
                IsTyping: false,
                IsPaused: isPaused,
                InCombat: inCombat,
                PressedKeys: EmptyKeys,
                Control: false,
                Shift: false,
                Alt: false);
    }

    private sealed class EmptyActionGeometryData : IMemApiData
    {
        public string? GetActionName(uint actionId) => null;

        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = string.Empty;
            description = string.Empty;
            macro = string.Empty;
            return false;
        }

        public string? GetItemName(uint itemId) => null;
        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];

        public bool TryGetActionGeometry(uint actionId, out ActionGeometryInfo info)
        {
            info = default;
            return false;
        }
    }

    private sealed class ReplayComputeClock : IComputeClock
    {
        public long ElapsedMicroseconds => (Stopwatch.GetTimestamp() * 1_000_000L) / Stopwatch.Frequency;
    }
}
