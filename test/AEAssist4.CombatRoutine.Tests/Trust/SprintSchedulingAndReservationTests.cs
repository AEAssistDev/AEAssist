using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 v2 Phase 1A：疾跑 <c>host.utility.3</c> 真实提交修复、非阻塞预约器与双阶段职业护栏、
/// Hard PONR 强断读条抢交、暂停态安全直通门控、同帧时间轴阶段对齐、
/// 63.0s 跨阶段预留顾问与降级告警，以及离线仿真世界疾跑物理联动。
/// </summary>
public sealed class SprintSchedulingAndReservationTests
{
    private const uint FillerGcdActionId = 1001;
    private const uint CastedGcdActionId = 1002;
    private const uint ArmsLengthActionId = 7548;

    [Fact]
    public void HostUtilitySprintSubmitsEndToEndAppliesStatusAndLinksMovementSpeed()
    {
        var world = CreateBaseWorld(inCombat: true);
        var movement = new MockMemApiMovement(world);
        Assert.Equal(6.0f, movement.GetMovementSpeed());

        using var env = CreateServiceEnv(world);
        // 不装载任何 ACR rotation 时仍允许提交 host.utility.3，无 resolve miss。
        var reqResult = env.Service.RequestSprint("test-sprint");
        Assert.True(reqResult.Succeeded);

        world.Advance(100);
        env.StepFrame();

        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(SharedCombatFacts.SprintActionId, world.LastSuccessfulActionId);
        Assert.Equal(1, world.UsedActionCount(SharedCombatFacts.SprintActionId));
        Assert.False(world.IsActionOffCooldown(SharedCombatFacts.SprintActionId));
        Assert.InRange(world.GetCooldownMs(SharedCombatFacts.SprintActionId), 59_000f, 60_000f);

        // 等待 StatusLandDelayMs（300ms）后 StatusId=50 落地，移动速度联动为 7.8 y/s 并按 7.8 y/s 积分位移。
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));
        Assert.Equal(7.8f, movement.GetMovementSpeed());

        movement.MoveInDirection(Vector3.UnitX);
        world.Advance(1_000);
        Assert.InRange(world.Player.PositionYalms.X, 7.75f, 7.85f);

        // 手动速度覆盖仍受尊重。
        movement.MovementSpeedOverrideYalmsPerSec = 4.2f;
        Assert.Equal(4.2f, movement.GetMovementSpeed());
        movement.MovementSpeedOverrideYalmsPerSec = null;
        Assert.Equal(7.8f, movement.GetMovementSpeed());

        // 战斗内疾跑总时长 10_000ms 到期后自动回落 6.0 y/s。
        world.Advance(9_100);
        Assert.False(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));
        Assert.Equal(6.0f, movement.GetMovementSpeed());
    }

    [Fact]
    public void SimulatedWorldSprintLasts20SecondsOutOfCombatAnd10SecondsInCombat()
    {
        var world = CreateBaseWorld(inCombat: false);
        var result = world.TryUseAction(
            SharedCombatFacts.SprintActionId,
            NativeActionKind.Action,
            ResolvedActionTarget.ForObjectId(world.Player.ObjectId));
        Assert.True(result.Succeeded);

        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));

        world.Advance(15_000);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));

        world.Advance(5_100);
        Assert.False(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));
    }

    [Fact]
    public void NonBlockingScheduledSprintNeverBlocksGcdMitigationOrAntiKnockback()
    {
        // 1. oGCD 窗口关闭（GCD 剩 300ms，处于 GCD 排队窗内）时，预约疾跑绝不阻塞正常 GCD；
        //    随后 GCD 出手进入动画锁结束后，自然 oGCD 窗口打开时疾跑顺畅织入。
        var world = CreateBaseWorld(inCombat: true);
        world.DeclareRange([
            SimulatedActionSpec.Gcd(FillerGcdActionId, castMs: 0, recastMs: 2_500, rangeYalms: 25) with { Level = 1 },
            SimulatedActionSpec.Ogcd(ArmsLengthActionId, recastMs: 120_000, rangeYalms: 0) with { Level = 32 },
        ]);
        var enemy = new SimEntity(
            new EntitySnapshot(20, 100, CombatEntityCategory.Hostile, new Vector3(5f, 0f, 0f), 1f, 0f,
                null, null, null, null, true, true, false, true, 100_000, 100_000, null, null, null),
            "Boss");
        world.SetEntities([enemy]);
        world.SetCurrentTarget(20);
        // 预先打一发 GCD 并推进至剩余 300ms（CanSubmitGcd=true, CanSubmitOgcd=false）。
        Assert.True(world.TryUseAction(FillerGcdActionId, NativeActionKind.Action, ResolvedActionTarget.ForObjectId(20)).Succeeded);
        world.Advance(2_200);
        Assert.InRange(world.GetRemainingGCDMs(), 250f, 350f);

        using var env = CreateServiceEnv(world);
        var gcdIntent = new ActionIntent(new ActionCatalogKey("filler"), ContractActionKind.Gcd, ActionLane.Gcd, ActionTarget.CurrentTarget, Source: "test-gcd");
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(new ActionCatalogKey("filler"), ContractActionKind.Gcd, FillerGcdActionId, ActionTargetCompatibility.Hostile, false)
        ]);
        env.InstallRotation(catalog, gcdIntent);

        var now = world.MonotonicTimeMs;
        var scheduled = env.Service.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: now,
            PonrMs: now + 3_000,
            DeadlineMs: now + 5_000,
            Priority: SprintSchedulePriority.ContingencySafety,
            Source: "trust-soft"));
        Assert.True(scheduled.Succeeded);
        Assert.NotNull(env.Service.PendingScheduledSprint);

        // 本帧 GCD 窗开、oGCD 窗未开：绝不阻塞 GCD，应直接排出/打出 FillerGcd，疾跑继续挂起。
        env.StepFrame();
        Assert.NotNull(env.Service.PendingScheduledSprint);
        Assert.Equal(2, world.ActionRequests + (world.ReadActionQueue()?.ActionId == FillerGcdActionId ? 1 : 0));

        // 推进让排队的 GCD 出手并过掉 600ms 动画锁，此时 GCD 剩 ~1900ms（自然 oGCD 窗口开放）。
        world.Advance(950);
        env.StepFrame();

        Assert.Equal(SharedCombatFacts.SprintActionId, world.LastSuccessfulActionId);
        Assert.Null(env.Service.PendingScheduledSprint);
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));

        // 2. 预约疾跑在 EarliestMs 之前（或等待中）绝不阻塞防击退框架技（亲疏自行 7548）与减伤。
        var kbWorld = CreateBaseWorld(inCombat: true);
        Assert.True(kbWorld.TryReadLiveEntity(kbWorld.Player.ObjectId, out var kbPlayer));
        kbWorld.SetEntities([new(kbPlayer, "Player")]);
        kbWorld.DeclareRange([
            SimulatedActionSpec.Ogcd(ArmsLengthActionId, recastMs: 120_000, rangeYalms: 0) with { Level = 32 }
        ]);
        var kbSchedule = new TimelineSchedule(60_000, [], [], [], [], [], new TimelinePhaseGraph("p1",
        [
            new("p1", "Phase 1", null, [],
            [
                new("kb-1", 10_000, 8001, "Knockback", 3_000, 3_000,
                    TimelineEncounterEventKind.Knockback, TimelineDamageType.Unknown, TimelineEventSeverity.High, "p1")
            ], [], [])
        ]));
        var timelineService = new CombatTimelineService();
        timelineService.Set(kbSchedule);
        timelineService.SetPhaseState(new TimelinePhaseState("p1", 10_500, 0));

        using var kbEnv = CreateServiceEnv(kbWorld, timelineService: timelineService, autoAntiKnockback: true);
        kbWorld.Advance(100);
        // 挂入未来才到 EarliestMs 的疾跑预约：防击退必须当帧照常放行。
        Assert.True(kbEnv.Service.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: kbWorld.MonotonicTimeMs + 5_000,
            PonrMs: kbWorld.MonotonicTimeMs + 8_000,
            DeadlineMs: kbWorld.MonotonicTimeMs + 9_000,
            Priority: SprintSchedulePriority.ContingencySafety,
            Source: "future-sprint")).Succeeded);

        kbEnv.StepFrame();
        Assert.Equal(ArmsLengthActionId, kbWorld.LastSuccessfulActionId);
        Assert.NotNull(kbEnv.Service.PendingScheduledSprint);

        // 超过 DeadlineMs 后自动清理过期预约。
        kbWorld.Advance(9_500);
        kbEnv.StepFrame();
        Assert.Null(kbEnv.Service.PendingScheduledSprint);
    }

    [Fact]
    public void NonBlockingScheduledSprintDoesNotBlockMitigationWhileDeferred()
    {
        var scheduler = new CombatScheduler(
            settings: new CombatRoutineSettings { IsEnabled = true, AutoMitigation = true, DisableAutoMitigationInHighEndDuty = false },
            aoeActions: () => new HashSet<uint> { 9001u });
        var mitigationKey = new ActionCatalogKey("mit");
        var rotation = new MitigationTestRotation(mitigationKey, 200u);
        var recordingHost = new RecordingExecutionHost(200u);

        // 预约疾跑在 Soft 窗内且玩家携带 RDM 连咏（1249），应暂缓疾跑并放行减伤！
        Assert.True(scheduler.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: 100,
            PonrMs: 5_000,
            DeadlineMs: 6_000,
            Priority: SprintSchedulePriority.ContingencySafety,
            Source: "soft-wait")).Succeeded);

        var boss = new EntitySnapshot(30, 10, CombatEntityCategory.Hostile, Vector3.Zero, 1f, 0f,
            false, true, 9001u, 1_500, true, true, false, true, 10_000, 10_000, null, null, null);
        WithFrame(frame =>
        {
            var statusFrame = frame with
            {
                Encounter = frame.Encounter with { InCombat = true, DutyState = DutyState.InProgress, IsPvp = false },
                Entities = new[] { boss },
                ActionStates = new[] { ItemState(mitigationKey, 0) },
                Statuses = new[] { new StatusSnapshot(frame.Player.ObjectId, SprintJobGuardrails.RedMageDualcastStatusId, frame.Player.ObjectId, 15_000, 1) }
            };
            var res = scheduler.ExecuteFrame(statusFrame, State(100, gcd: 1_500), recordingHost, rotation, true, false);
            Assert.True(res.Succeeded);
        }, nowMs: 100);

        Assert.Equal(1, rotation.Calls);
        Assert.Equal(200u, recordingHost.LastActualId);
        Assert.NotNull(scheduler.PendingScheduledSprint);
    }

    [Theory]
    [InlineData(SprintJobGuardrails.RedMageDualcastStatusId)]
    [InlineData(SprintJobGuardrails.NinjaMudraStatusId)]
    [InlineData(SprintJobGuardrails.NinjaTenChiJinStatusId)]
    [InlineData(SprintJobGuardrails.AstrologianCollectiveUnconsciousStatusId)]
    [InlineData(SprintJobGuardrails.MachinistFlamethrowerStatusId)]
    [InlineData(SprintJobGuardrails.DancerImprovisationStatusId)]
    [InlineData(SprintJobGuardrails.PaladinPassageOfArmsStatusId)]
    public void SoftWindowDefersSprintDuringAllJobDisruptiveStatusesAndFiresOnceCleared(uint disruptiveStatusId)
    {
        var world = CreateBaseWorld(inCombat: true);
        world.SetStatuses([new StatusSnapshot(world.Player.ObjectId, disruptiveStatusId, world.Player.ObjectId, 10_000, 1)]);

        using var env = CreateServiceEnv(world);
        var now = world.MonotonicTimeMs;
        Assert.True(env.Service.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: now,
            PonrMs: now + 3_000,
            DeadlineMs: now + 5_000,
            Priority: SprintSchedulePriority.MandatoryHard,
            Source: "soft-guard")).Succeeded);

        // Soft 窗（now < PonrMs - 350）内必须暂缓不发。
        world.Advance(100);
        env.StepFrame();
        Assert.Equal(0, world.ActionRequests);
        Assert.NotNull(env.Service.PendingScheduledSprint);

        // 破坏态消失后，在自然窗口立刻发出疾跑。
        world.SetStatuses([]);
        world.Advance(100);
        env.StepFrame();
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(SharedCombatFacts.SprintActionId, world.LastSuccessfulActionId);
        Assert.Null(env.Service.PendingScheduledSprint);
    }

    [Fact]
    public void HardPonrMandatorySprintCancelsActiveCastIgnoresGuardrailsAndFiresNextFrame()
    {
        var world = CreateBaseWorld(inCombat: true);
        world.DeclareRange([
            SimulatedActionSpec.Gcd(CastedGcdActionId, castMs: 2_500, recastMs: 2_500, rangeYalms: 25) with { Level = 1 }
        ]);
        var enemy = new SimEntity(
            new EntitySnapshot(20, 100, CombatEntityCategory.Hostile, new Vector3(5f, 0f, 0f), 1f, 0f,
                null, null, null, null, true, true, false, true, 100_000, 100_000, null, null, null),
            "Boss");
        world.SetEntities([enemy]);
        world.SetCurrentTarget(20);
        // 启动 2.5s 长读条，并同时挂上 RDM 连咏 1249 与 NIN 结印 496。
        Assert.True(world.TryUseAction(CastedGcdActionId, NativeActionKind.Action, ResolvedActionTarget.ForObjectId(20)).Succeeded);
        Assert.Equal(CastedGcdActionId, world.CastingActionId);
        world.SetStatuses([
            new StatusSnapshot(world.Player.ObjectId, SprintJobGuardrails.RedMageDualcastStatusId, world.Player.ObjectId, 10_000, 1),
            new StatusSnapshot(world.Player.ObjectId, SprintJobGuardrails.NinjaMudraStatusId, world.Player.ObjectId, 6_000, 1)
        ]);

        using var env = CreateServiceEnv(world);
        var now = world.MonotonicTimeMs;

        // 先验证非 MandatoryHard（ContingencySafety）即便进入 PonrMs - 350 也不得强断读条。
        Assert.True(env.Service.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: now,
            PonrMs: now + 300,
            DeadlineMs: now + 2_000,
            Priority: SprintSchedulePriority.ContingencySafety,
            Source: "non-hard")).Succeeded);
        world.Advance(50);
        env.StepFrame();
        Assert.Equal(0, world.CancelledCastCount);
        Assert.Equal(CastedGcdActionId, world.CastingActionId);
        Assert.Equal(0, world.ActionRequests);

        // 升级为 MandatoryHard 且命中 Hard PONR（nowMs >= PonrMs - 350）：当帧触发强断读条，下一无锁帧无视职业护栏强交疾跑！
        Assert.True(env.Service.RequestSprintScheduled(new SprintScheduleRequest(
            EarliestMs: now,
            PonrMs: now + 350,
            DeadlineMs: now + 2_000,
            Priority: SprintSchedulePriority.MandatoryHard,
            Source: "hard-ponr")).Succeeded);

        world.Advance(50);
        env.StepFrame();
        Assert.Equal(1, world.CancelledCastCount);
        Assert.Equal(0u, world.CastingActionId);

        // 下一可用帧立即强交疾跑（无视 1249 / 496）。
        world.Advance(50);
        env.StepFrame();
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(SharedCombatFacts.SprintActionId, world.LastSuccessfulActionId);
        Assert.Null(env.Service.PendingScheduledSprint);

        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));
    }

    [Fact]
    public void PausedSprintDirectEnforcesAllSafetyGatesAndFiresOnlyWhenSafe()
    {
        var world = CreateBaseWorld(inCombat: true);
        world.DeclareRange([
            SimulatedActionSpec.Gcd(CastedGcdActionId, castMs: 2_500, recastMs: 2_500, rangeYalms: 25) with { Level = 1 }
        ]);
        var enemy = new SimEntity(
            new EntitySnapshot(20, 100, CombatEntityCategory.Hostile, new Vector3(5f, 0f, 0f), 1f, 0f,
                null, null, null, null, true, true, false, true, 100_000, 100_000, null, null, null),
            "Boss");
        world.SetEntities([enemy]);
        world.SetCurrentTarget(20);

        var occupied = false;
        var auras = DispatchProxyStub.Create<IMemApiAura>((method, _) => method.Name switch
        {
            nameof(IMemApiAura.IsInCombat) => world.IsInCombat,
            nameof(IMemApiAura.IsBetweenAreas) => world.IsBetweenAreas,
            nameof(IMemApiAura.IsPlayerOccupied) => occupied,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var client = DispatchProxyStub.Create<IMemApiClient>((method, _) => method.Name switch
        {
            nameof(IMemApiClient.IsLoggedIn) => world.IsLoggedIn,
            nameof(IMemApiClient.IsDead) => world.IsPlayerDead,
            nameof(IMemApiClient.CurrentJob) => world.Player.Job,
            nameof(IMemApiClient.LocalPlayer) => new PlayerInfo("Player", world.Player.Level, world.Player.Job, (uint)world.Player.ObjectId),
            _ => DispatchProxyStub.Default(method.ReturnType)
        });

        using var env = CreateServiceEnv(world, aurasOverride: auras, clientOverride: client);
        env.Service.IsPaused = true;
        world.Advance(100);
        env.StepFrame();

        var request = new SprintScheduleRequest(
            EarliestMs: world.MonotonicTimeMs,
            PonrMs: world.MonotonicTimeMs + 500,
            DeadlineMs: world.MonotonicTimeMs + 3_000,
            Priority: SprintSchedulePriority.MandatoryHard,
            Source: "trust-paused");

        // 1. actionsSuppressed=true 必须严拒（热病/停手）。
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: true, imminentSpecialBlocksAction: false));

        // 2. imminentSpecialBlocksAction=true 必须严拒（热病/冻结）。
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: true));

        // 3. occupied=true 必须严拒。
        occupied = true;
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: false));
        occupied = false;

        // 4. 死亡状态必须严拒。
        world.SetPlayer(world.Player with { IsDead = true });
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: false));
        world.SetPlayer(world.Player with { IsDead = false });

        // 5. 读条中必须严拒。
        Assert.True(world.TryUseAction(CastedGcdActionId, NativeActionKind.Action, ResolvedActionTarget.ForObjectId(20)).Succeeded);
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: false));
        Assert.True(world.TryCancelCast(world.Player.ObjectId));

        // 6. 全部禁令解除且暂停中：直通成功释放疾跑，并在冷却期间再次调用被冷却门拦截。
        Assert.True(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: false));
        Assert.Equal(SharedCombatFacts.SprintActionId, world.LastSuccessfulActionId);
        Assert.False(env.Service.TryExecutePausedSprintDirect(in request, actionsSuppressed: false, imminentSpecialBlocksAction: false));

        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(world.HasPlayerStatus(SharedCombatFacts.SprintStatusId));
    }

    [Fact]
    public void PhaseStateSyncsBeforeTrustFrameConsumerWithZeroFrameLag()
    {
        using var dir = new TemporaryDirectory();
        var timelinesRoot = Path.Combine(dir.Path, "Timelines");
        var encounterDir = Path.Combine(timelinesRoot, "encounters", "default");
        Directory.CreateDirectory(encounterDir);

        const uint testTerritoryId = 9991;
        const string encounterJson = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "id": "phase-sync-test",
              "territoryId": 9991,
              "schedule": {
                "lengthMs": 120000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "name": "Phase 1",
                      "transitions": [
                        {
                          "targetPhaseId": "p2",
                          "trigger": { "kind": "time", "atMs": 5000 }
                        }
                      ]
                    },
                    {
                      "id": "p2",
                      "name": "Phase 2"
                    }
                  ]
                }
              }
            }
            """;
        File.WriteAllText(Path.Combine(encounterDir, "phase-sync-test.encounter.json"), encounterJson);

        var world = CreateBaseWorld(inCombat: true);
        world.SetHeader(testTerritoryId, runtimeSessionId: 1);
        var timelineService = new CombatTimelineService();
        var observedPhases = new List<string?>();
        var consumer = new RecordingTrustConsumer(() => observedPhases.Add(timelineService.PhaseState.PhaseId));

        using var env = CreateServiceEnv(world, timelineService: timelineService, trustConsumer: consumer);
        env.Service.SetTimelinesDirectory(timelinesRoot);
        var catalog = new ActionCatalog([]);
        env.InstallRotation(catalog, null);

        // 首帧进入战斗（t=100）：Trust 帧消费者当帧即可看到 p1（无 1 帧滞后）。
        world.Advance(100);
        env.StepFrame();
        Assert.Equal("p1", observedPhases[^1]);

        // 推进至转阶段边界（+5000ms）：Trust 帧消费者在转阶段当帧即刻看到 p2，而非下一帧！
        world.Advance(5_000);
        env.StepFrame();
        Assert.Equal("p2", observedPhases[^1]);
    }

    [Fact]
    public void TimelineSprintReservationAdvisorScans63sAcrossPhaseGraphAndFlagsDegradePlan()
    {
        // 构建三阶段图：
        // p1 --(Time 40s)--> p2 --(Time 20s)--> p3 (p3@15s 有 sprint_required)
        // 并含一条分支 p1 --(Any(Time 80s, HpBelow 30))--> p2_fast (p2_fast@50s 有 mandatory_sprint)
        // 验证：最短转阶段下界防压血跳阶段、精确 63.0s 窗口边界、非硬请求封锁、破锁后 <60s 降级告警。
        var p3Events = new TimelineEncounterEvent[]
        {
            new("p3-sprint", 15_000, 9101, "Crystallize Sprint", 3_000, 3_000,
                TimelineEncounterEventKind.Mechanic, TimelineDamageType.Unknown, TimelineEventSeverity.Lethal,
                "p3", tags: ["sprint_required"])
        };
        var graph = new TimelinePhaseGraph("p1",
        [
            new("p1", "Phase 1", null, [], [], [
                new("p2", TimelinePhaseTrigger.Time(40_000), Priority: 1)
            ], []),
            new("p2", "Phase 2", null, [], [], [
                new("p3", TimelinePhaseTrigger.Time(20_000), Priority: 1)
            ], []),
            new("p3", "Phase 3", null, [], p3Events, [], [])
        ]);
        var schedule = new TimelineSchedule(180_000, [], [], [], [], [], graph);
        var timelineService = new CombatTimelineService();
        timelineService.Set(schedule);
        var advisor = new TimelineSprintReservationAdvisor(timelineService);

        // 1. p1@0ms：距 p3@15s 总下界 = 40s + 20s + 15s = 75s > 63s → 不预留。
        timelineService.SetPhaseState(new TimelinePhaseState("p1", 0, 0));
        var farState = advisor.Evaluate(nowMs: 1_000);
        Assert.False(farState.IsReservedForUpcomingMechanic);
        Assert.Null(farState.NextMandatoryWindowInMs);
        Assert.False(farState.IsDegradePlanRequired);
        Assert.True(TimelineSprintReservationAdvisor.AllowsSprintRequest(SprintSchedulePriority.UptimeOptimization, in farState));

        // 2. p1@12_000ms：距 p3@15s = 28s + 20s + 15s = 63_000ms（精准命中 63s 边界）→ 启动预留！
        timelineService.SetPhaseState(new TimelinePhaseState("p1", 12_000, 0));
        var boundaryState = advisor.Evaluate(nowMs: 13_000);
        Assert.True(boundaryState.IsReservedForUpcomingMechanic);
        Assert.Equal(63_000L, boundaryState.NextMandatoryWindowInMs);
        Assert.Equal("sprint_required", boundaryState.NextMandatoryWindowTag);
        Assert.Equal("p3", boundaryState.NextMandatoryPhaseId);
        Assert.False(TimelineSprintReservationAdvisor.AllowsSprintRequest(SprintSchedulePriority.UptimeOptimization, in boundaryState));
        Assert.False(TimelineSprintReservationAdvisor.AllowsSprintRequest(SprintSchedulePriority.ContingencySafety, in boundaryState));
        Assert.True(TimelineSprintReservationAdvisor.AllowsSprintRequest(SprintSchedulePriority.MandatoryHard, in boundaryState));

        // 3. 在 61_500ms（>= 60s CD）破锁消费疾跑：虽然仍在 63s 预留窗内，但 60s CD 能在硬窗前转好 → IsDegradePlanRequired=false。
        timelineService.SetPhaseState(new TimelinePhaseState("p1", 13_500, 0));
        advisor.NotifyMandatoryHardSprintConsumed(nowMs: 14_500);
        var recoverableState = advisor.Evaluate(nowMs: 14_500);
        Assert.True(recoverableState.IsReservedForUpcomingMechanic);
        Assert.Equal(61_500L, recoverableState.NextMandatoryWindowInMs);
        Assert.False(recoverableState.IsDegradePlanRequired);

        // 4. 在距离硬窗仅 45_000ms（< 60s CD）破锁消费疾跑 → 自动置位 IsDegradePlanRequired=true！
        timelineService.SetPhaseState(new TimelinePhaseState("p1", 30_000, 0));
        advisor.NotifyMandatoryHardSprintConsumed(nowMs: 31_000);
        var degradeState = advisor.Evaluate(nowMs: 31_000);
        Assert.True(degradeState.IsReservedForUpcomingMechanic);
        Assert.Equal(45_000L, degradeState.NextMandatoryWindowInMs);
        Assert.True(degradeState.IsDegradePlanRequired);

        // 5. 压血跳阶段防漏预留（HpBelow 下界 0ms）与 SprintWindowHint 支持。
        var skipGraph = new TimelinePhaseGraph("p1",
        [
            new("p1", "P1", null, [], [], [
                new("p2", TimelinePhaseTrigger.Any([TimelinePhaseTrigger.Time(90_000), TimelinePhaseTrigger.HpBelow(30f)]), Priority: 1)
            ], []),
            new("p2", "P2", null, [], [], [], [])
        ]);
        var skipSchedule = new TimelineSchedule(180_000, [], [], [], [], [], skipGraph);
        var hints = new SprintWindowHint[] { new("p2", 35_000, "pantokrator_sprint", IsMandatory: true) };
        var freshAdvisor = new TimelineSprintReservationAdvisor();
        var skipState = freshAdvisor.Evaluate(skipSchedule, new TimelinePhaseState("p1", 0, 0), nowMs: 1_000, declaredHints: hints);
        Assert.True(skipState.IsReservedForUpcomingMechanic);
        Assert.Equal(35_000L, skipState.NextMandatoryWindowInMs);
        Assert.Equal("pantokrator_sprint", skipState.NextMandatoryWindowTag);
        Assert.Equal("p2", skipState.NextMandatoryPhaseId);
    }

    private static SimulatedCombatWorld CreateBaseWorld(bool inCombat)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Bard, Role = JobRole.RangedDps, Level = 100 });
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with
        {
            InCombat = inCombat,
            IsPvp = false,
            DutyState = DutyState.InProgress
        });
        return world;
    }

    private static ServiceTestEnv CreateServiceEnv(
        SimulatedCombatWorld world,
        CombatTimelineService? timelineService = null,
        bool autoAntiKnockback = false,
        IMemApiAura? aurasOverride = null,
        IMemApiClient? clientOverride = null,
        ITrustCombatFrameConsumer? trustConsumer = null)
    {
        var config = new Configuration
        {
            Probe = new ProbeSettings { Enabled = false },
            CombatRoutine = new CombatRoutineSettings
            {
                IsEnabled = true,
                AutoAntiKnockback = autoAntiKnockback,
                DisableAutoAntiKnockbackInHighEndDuty = false
            }
        };
        var auras = aurasOverride ?? CombatRoutineServiceStubs.Aura();
        var client = clientOverride ?? CombatRoutineServiceStubs.Client();
        var service = new CombatRoutineService(
            world,
            auras,
            client,
            world,
            config,
            CombatRoutineServiceStubs.PluginInterface(),
            new EncounterTimelineLoader(),
            timelineService,
            new WorldProbe(config, world, auras),
            trustFrameConsumer: trustConsumer);
        service.IsEnabled = true;

        var dispatcher = DispatchProxyStub.Create<IBindingDispatcher>((_, _) => null);
        var hotkeys = new CombatRoutineHotkeys(
            new RotationUiService(),
            dispatcher,
            DispatchProxyStub.Create<ICombatHotkeyInput>((method, _) => DispatchProxyStub.Default(method.ReturnType)),
            new HotkeyCapture());
        var timeline = new TimelineInterpreter();
        return new ServiceTestEnv(service, hotkeys, timeline, dispatcher);
    }

    private sealed class ServiceTestEnv(
        CombatRoutineService service,
        CombatRoutineHotkeys hotkeys,
        TimelineInterpreter timeline,
        IBindingDispatcher dispatcher) : IDisposable
    {
        private readonly TemporaryDirectory _settingsDir = new();

        public CombatRoutineService Service { get; } = service;

        public void StepFrame() => Service.ProcessFrame(hotkeys, timeline, dispatcher);

        public void InstallRotation(ActionCatalog catalog, ActionIntent? gcdIntent)
        {
            var identity = new RotationIdentity(new PackageId("test.pkg"), new RotationId("test.rot"));
            var proxy = new SimpleRotationCallbackHost(PackageSessionKey.Create("test.sprint"), catalog, gcdIntent);
            var uiService = new RotationUiService();
            var uiSession = uiService.CreateSession(
                identity,
                proxy.SessionKey,
                Path.Combine(_settingsDir.Path, "rot"),
                new RotationUi([], [], []),
                new HashSet<string>(StringComparer.Ordinal));
            uiService.SetCurrent(uiSession);
            ((ICombatRoutineHost)Service).SetCurrentRotation(
                new LoadedRotation("test.pkg", "test.pkg.dll", proxy, uiSession, identity, proxy.SessionKey));
        }

        public void Dispose()
        {
            Service.Dispose();
            _settingsDir.Dispose();
        }
    }

    private sealed class SimpleRotationCallbackHost(
        PackageSessionKey sessionKey,
        ActionCatalog catalog,
        ActionIntent? gcdIntent) : IRotationCallbackHost
    {
        public string Name => "test-sprint";
        public string Author => "test";
        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
        public PackageSessionKey SessionKey { get; } = sessionKey;
        public ActionCatalog ActionCatalog { get; } = catalog;
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations { get; } =
            gcdIntent.HasValue
                ? [new ResolverRegistration("Gcd:filler-gcd", ResolverLane.Gcd)]
                : [];
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
            => gcdIntent is { } intent ? ResolverResult.Execute(intent) : ResolverResult.NoDecision;
        public void Dispose() { }
    }

    private sealed class RecordingExecutionHost(uint frozenActualId) : IActionExecutionHost
    {
        public uint LastActualId { get; private set; }
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame)
            => new(ContractErrorCode.None, frozenActualId, ResolvedActionTarget.ForObjectId(frame.Player.ObjectId));
        public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target)
            => ContractErrorCode.None;
        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
        {
            LastActualId = actualId;
            return true;
        }
    }

    private sealed class MitigationTestRotation(ActionCatalogKey mitigationKey, uint actionId) : IRotationCallbackHost
    {
        public string Name => "mit-test";
        public string Author => "test";
        public bool SupportsMitigation => true;
        public ActionCatalog ActionCatalog { get; } = new([
            new ActionCatalogEntry(mitigationKey, ContractActionKind.Ogcd, actionId, ActionTargetCompatibility.Self, false)
        ]);
        public int Calls { get; private set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public MitigationAction? ResolveMitigation(ICombatFrame frame, MitigationRequest request, long epoch)
        {
            Calls++;
            return new MitigationAction(mitigationKey, ActionTarget.Self);
        }
        public void Dispose() { }
    }

    private sealed class RecordingTrustConsumer(Action onFrame) : ITrustCombatFrameConsumer
    {
        public bool RequiresFullFrameSampling => true;
        public void OnCombatFrame(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped) => onFrame();
        public void OnFrameUnavailable() { }
    }
}
