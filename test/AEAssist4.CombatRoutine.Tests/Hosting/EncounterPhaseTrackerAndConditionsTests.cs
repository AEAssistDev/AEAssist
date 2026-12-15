using System.Numerics;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 宿主运行时回归测试：覆盖 <see cref="EncounterPhaseTracker"/>（转移、边沿、SyncPoints 校准、复位与零分配）、
/// 条件求值、<see cref="TimelineJobLowering"/> 确定性下沉与 <see cref="AcrCapabilityExporter"/>。
/// </summary>
public sealed class EncounterPhaseTrackerAndConditionsTests
{
    [Fact]
    public void RetirementDetectsBossAfterManyMechanicActors()
    {
        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(new TimelinePhaseGraph("a", [
            new("a", null, null, [], [], [new("b", TimelinePhaseTrigger.TargetableChanged(false, entityDataId: 100))], []),
            new("b", null, null, [], [], [], []),
        ]));
        var h = new HeadlessCombatHarness { NowMs = 1000 };
        h.Entities.Clear();
        for (uint id = 1; id <= 160; id++)
            h.Entities.Add(Entity(id, 101, 100, 100));
        h.Entities.Add(Entity(161, 100, 1, 1000));
        Assert.Equal("a", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 100;
        h.Entities[^1] = h.Entities[^1] with { IsTargetable = false };
        Assert.Equal("b", TickTracker(tracker, h, true).PhaseId);
    }

    [Fact]
    public void RetirementRequiresBothSignalsFromOneInstanceAndRecoveryKeepsElapsedTime()
    {
        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(new TimelinePhaseGraph("boss",
        [
            new("boss", null, null, [], [], [new("gap", TimelinePhaseTrigger.All([
                TimelinePhaseTrigger.HpBelow(1, entityDataId: 100), TimelinePhaseTrigger.TargetableChanged(false, entityDataId: 100)]))], []),
            new("gap", null, null, [], [], [new("next", TimelinePhaseTrigger.AbilityCast(42)) { EntryOffsetMs = 7282 }], []),
            new("next", null, null, [], [], [new("end", TimelinePhaseTrigger.AbilityCast(42))], []),
            new("end", null, null, [], [], [], []),
        ]));
        var h = new HeadlessCombatHarness { NowMs = 1000 };
        h.Entities.Clear();
        h.Entities.Add(Entity(10, 100, 1, 1000));
        h.Entities.Add(Entity(11, 100, 800, 1000));
        Assert.Equal("boss", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 100;
        h.Entities[1] = h.Entities[1] with { IsTargetable = false };
        Assert.Equal("boss", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 100;
        h.Entities[0] = h.Entities[0] with { IsTargetable = false };
        Assert.Equal("gap", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 13000;
        h.Entities.Add(Entity(12, 200, 1000, 1000, isCasting: true, castActionId: 42));
        Assert.Equal(7282, TickTracker(tracker, h, true).PhaseElapsedMs);
        h.NowMs += 100;
        Assert.Equal(new TimelinePhaseState("next", 7382, 2), TickTracker(tracker, h, true));
    }

    [Fact]
    public void OnePolledCastCountsOnceEvenWithAnEventAndMultipleFrames()
    {
        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(new TimelinePhaseGraph("a", [
            new("a", null, null, [], [], [new("b", TimelinePhaseTrigger.AbilityCast(42, occurrence: 2))], []),
            new("b", null, null, [], [], [], []),
        ]));
        var h = new HeadlessCombatHarness { NowMs = 1000 };
        h.Entities.Clear();
        h.Entities.Add(Entity(10, 100, 500, 1000, isCasting: true, castActionId: 42));
        h.Events.Add(new CombatEvent(CombatEventKind.CastStarted, 10, 42, h.NowMs, 1, 1));
        Assert.Equal("a", TickTracker(tracker, h, true).PhaseId);
        h.Events.Clear();
        h.NowMs += 100;
        Assert.Equal("a", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 100;
        h.Entities[0] = Entity(10, 100, 500, 1000);
        Assert.Equal("a", TickTracker(tracker, h, true).PhaseId);
        h.NowMs += 100;
        h.Entities[0] = Entity(10, 100, 500, 1000, isCasting: true, castActionId: 42);
        Assert.Equal("b", TickTracker(tracker, h, true).PhaseId);
    }

    [Fact]
    public void PhaseTrackerTransitionsOnHpBelowAndPriorityOrder()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase(
                "p1",
                "Opening",
                TimelinePhaseTrigger.Time(0),
                [],
                [],
                [
                    new TimelinePhaseTransition("p2-low", TimelinePhaseTrigger.HpBelow(70f, entityDataId: 100), Priority: 5),
                    new TimelinePhaseTransition("p2-high", TimelinePhaseTrigger.HpBelow(70f, entityDataId: 100), Priority: 10),
                ],
                []),
            new TimelinePhase("p2-low", "Low Priority", null, [], [], [], []),
            new TimelinePhase("p2-high", "High Priority", null, [], [], [], []),
        ]);

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);

        var harness = new HeadlessCombatHarness { NowMs = 1000 };
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 800, maxHp: 1000, isBoss: true));

        var s1 = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p1", s1.PhaseId);
        Assert.Equal(0, s1.TransitionCount);

        harness.NowMs = 3000;
        harness.Entities[0] = Entity(10, 100, hp: 650, maxHp: 1000, isBoss: true);
        var s2 = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p2-high", s2.PhaseId);
        Assert.Equal(0, s2.PhaseElapsedMs);
        Assert.Equal(1, s2.TransitionCount);

        harness.NowMs = 5500;
        var s3 = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p2-high", s3.PhaseId);
        Assert.Equal(2500, s3.PhaseElapsedMs);
    }

    [Fact]
    public void PhaseTrackerEvaluatesRandomBranchesWithAnyAllAndResetsOutOfCombatOrSessionChange()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase(
                "p1",
                "Phase 1",
                null,
                [],
                [],
                [
                    new TimelinePhaseTransition(
                        "p2-fire",
                        TimelinePhaseTrigger.All(
                        [
                            TimelinePhaseTrigger.AbilityCast(5001, entityDataId: 100),
                            TimelinePhaseTrigger.Any(
                            [
                                TimelinePhaseTrigger.HpBelow(80f, entityDataId: 100),
                                TimelinePhaseTrigger.Variable("branch", "fire"),
                            ]),
                        ]),
                        Priority: 1),
                    new TimelinePhaseTransition(
                        "p2-ice",
                        TimelinePhaseTrigger.ActorSpawn(nameId: 777),
                        Priority: 1),
                ],
                []),
            new TimelinePhase("p2-fire", "Fire", null, [], [], [], []),
            new TimelinePhase("p2-ice", "Ice", null, [], [], [], []),
        ]);

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);

        var harness = new HeadlessCombatHarness { NowMs = 1000 };
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 900, maxHp: 1000, isBoss: true, isCasting: true, castActionId: 5001));
        var vars = new Dictionary<string, TimelineValue>(StringComparer.Ordinal)
        {
            ["branch"] = TimelineValue.FromUtf8String("fire"),
        };

        var s1 = TickTracker(tracker, harness, inCombat: true, vars);
        Assert.Equal("p2-fire", s1.PhaseId);
        Assert.Equal(1, s1.TransitionCount);

        // 脱战复位到初始阶段。
        var outCombat = TickTracker(tracker, harness, inCombat: false, vars);
        Assert.Equal("p1", outCombat.PhaseId);
        Assert.Equal(0, outCombat.TransitionCount);

        // 重新进战：第 1 帧记录已有实体，第 2 帧刷新小怪触发 ActorSpawn。
        harness.NowMs = 10_000;
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 900, maxHp: 1000, isBoss: true));
        Assert.Equal("p1", TickTracker(tracker, harness, inCombat: true).PhaseId);

        harness.NowMs = 12_000;
        harness.Entities.Add(Entity(20, 200, hp: 500, maxHp: 500, bnpcNameId: 777));
        var spawned = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p2-ice", spawned.PhaseId);

        // 运行时会话变化必须复位回初始阶段。
        harness.RuntimeSessionId++;
        harness.NowMs = 13_000;
        harness.Entities.RemoveAt(1);
        var reset = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p1", reset.PhaseId);
        Assert.Equal(0, reset.TransitionCount);
    }

    [Fact]
    public void PhaseTrackerCalibratesPhaseElapsedViaSyncPointsWithinWindow()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase(
                "p1",
                "Sync Test",
                null,
                [],
                [],
                [],
                [
                    new TimelinePhaseSyncPoint(
                        ExpectedOffsetMs: 20_000,
                        WindowBeforeMs: 3_000,
                        WindowAfterMs: 3_000,
                        Trigger: TimelinePhaseTrigger.ActionEffect(9001)),
                ]),
        ]);

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);

        var harness = new HeadlessCombatHarness { NowMs = 1_000 };
        Assert.Equal(0, TickTracker(tracker, harness, inCombat: true).PhaseElapsedMs);

        // 窗外触发不校准（elapsed = 10_000 < 17_000）。
        harness.NowMs = 11_000;
        harness.Events.Add(new CombatEvent(CombatEventKind.ActionEffect, 10, 9001, 11_000, 1, 1));
        Assert.Equal(10_000, TickTracker(tracker, harness, inCombat: true).PhaseElapsedMs);

        // 窗内触发（elapsed = 18_500 ∈ [17_000, 23_000]）把相位时钟校准到 20_000。
        harness.Events.Clear();
        harness.NowMs = 19_500;
        harness.Events.Add(new CombatEvent(CombatEventKind.ActionEffect, 10, 9001, 19_500, 1, 2));
        Assert.Equal(20_000, TickTracker(tracker, harness, inCombat: true).PhaseElapsedMs);

        // 下一帧继续在 20_000 基准上推进，且同一同步点不会重复触发。
        harness.Events.Clear();
        harness.NowMs = 21_000;
        Assert.Equal(21_500, TickTracker(tracker, harness, inCombat: true).PhaseElapsedMs);
    }

    [Fact]
    public void PhaseTrackerAndConditionEvaluatorAllocateZeroBytesInSteadyState()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase(
                "p1",
                "Steady",
                null,
                [],
                [],
                [
                    new TimelinePhaseTransition("p2", TimelinePhaseTrigger.HpBelow(10f, entityDataId: 100), Priority: 1),
                ],
                []),
            new TimelinePhase("p2", "End", null, [], [], [], []),
        ]);

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);

        var harness = new HeadlessCombatHarness { NowMs = 1_000 };
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 900, maxHp: 1000, isBoss: true));
        harness.Party.Clear();
        harness.Party.Add(new PartyMemberSnapshot(1, 1, JobId.Bard, 100, 100, 100, 1000, 1000, false));
        harness.Statuses.Clear();
        harness.Statuses.Add(new StatusSnapshot(10, 555, 1, 5000, 1));

        var phaseCond = new TimelinePhaseCondition(TimelinePhaseFact.PhaseId, TimelineCompareOperator.Equal, PhaseId: "p1");
        var entityCond = new TimelineEntityCondition(TimelineEntityFact.HpPercent, TimelineCompareOperator.Greater, 50, DataId: 100);
        var statusCond = new TimelineSourceStatusCondition(555, 0, TargetScope: TimelineStatusTargetScope.Boss);
        var eventCond = new TimelineEventCondition((byte)CombatEventKind.ActionEffect, ActorDataId: 100);

        // 预热 JIT
        for (var i = 0; i < 64; i++)
        {
            harness.NowMs += 16;
            Assert.True(harness.Publish(frame =>
            {
                var ps = tracker.Tick(in frame);
                _ = TimelineConditionEvaluator.Evaluate(phaseCond, in frame, phaseState: ps);
                _ = TimelineConditionEvaluator.Evaluate(entityCond, in frame, phaseState: ps);
                _ = TimelineConditionEvaluator.Evaluate(statusCond, in frame, phaseState: ps);
                _ = TimelineConditionEvaluator.Evaluate(eventCond, in frame, phaseState: ps);
            }));
        }

        var minAllocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            long allocated = 0;
            Assert.True(harness.Publish(frame =>
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 100; i++)
                {
                    var ps = tracker.Tick(in frame);
                    _ = TimelineConditionEvaluator.Evaluate(phaseCond, in frame, phaseState: ps);
                    _ = TimelineConditionEvaluator.Evaluate(entityCond, in frame, phaseState: ps);
                    _ = TimelineConditionEvaluator.Evaluate(statusCond, in frame, phaseState: ps);
                    _ = TimelineConditionEvaluator.Evaluate(eventCond, in frame, phaseState: ps);
                }
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }));
            minAllocated = Math.Min(minAllocated, allocated);
        }

        Assert.Equal(0, minAllocated);
    }

    [Fact]
    public void NewConditionsEvaluateWithUnknownOnMissingData()
    {
        var harness = new HeadlessCombatHarness { NowMs = 1_000 };
        harness.Entities.Clear();
        harness.Statuses.Clear();
        harness.Events.Clear();
        harness.CurrentTarget = new CurrentTargetSnapshot(null);

        // 缺失阶段 / 缺失实体 / 缺失目标 / 缺失 Boss 时统一返回 Unknown，不是 False。
        var phaseCond = new TimelinePhaseCondition(TimelinePhaseFact.PhaseId, TimelineCompareOperator.Equal, PhaseId: "p1");
        var entityHpCond = new TimelineEntityCondition(TimelineEntityFact.HpPercent, TimelineCompareOperator.Less, 50, BossOnly: true);
        var statusCurrentTarget = new TimelineSourceStatusCondition(999, 0, TargetScope: TimelineStatusTargetScope.CurrentTarget);
        var statusBoss = new TimelineSourceStatusCondition(999, 0, TargetScope: TimelineStatusTargetScope.Boss);

        Assert.True(harness.Publish(frame =>
        {
            Assert.Equal(TimelineTruth.Unknown, TimelineConditionEvaluator.Evaluate(phaseCond, in frame));
            Assert.Equal(TimelineTruth.Unknown, TimelineConditionEvaluator.Evaluate(entityHpCond, in frame));
            Assert.Equal(TimelineTruth.Unknown, TimelineConditionEvaluator.Evaluate(statusCurrentTarget, in frame));
            Assert.Equal(TimelineTruth.Unknown, TimelineConditionEvaluator.Evaluate(statusBoss, in frame));
        }));

        // 铺入实体、状态与事件后全部正确求值。
        harness.Entities.Add(Entity(10, 19287, hp: 400, maxHp: 1000, isBoss: true, isTargetable: true, isCasting: true, castActionId: 3333, castRemainingMs: 1200));
        harness.CurrentTarget = new CurrentTargetSnapshot(10);
        harness.Statuses.Add(new StatusSnapshot(10, 999, 1, 5000, 1));
        harness.Statuses.Add(new StatusSnapshot(harness.Player!.Value.ObjectId, 888, 1, 3000, 1));
        harness.Events.Add(new CombatEvent(CombatEventKind.ActionEffect, 10, 4444, 1000, 1, 1));

        var phaseState = new TimelinePhaseState("p1", 1500, 0);
        Assert.True(harness.Publish(frame =>
        {
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(phaseCond, in frame, phaseState: phaseState));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelinePhaseCondition(TimelinePhaseFact.PhaseElapsedMs, TimelineCompareOperator.GreaterOrEqual, 1500),
                in frame, phaseState: phaseState));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(entityHpCond, in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineEntityCondition(TimelineEntityFact.HpPermille, TimelineCompareOperator.Equal, 400, DataId: 19287), in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineEntityCondition(TimelineEntityFact.CastActionId, TimelineCompareOperator.Equal, 3333, DataId: 19287), in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(statusCurrentTarget, in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(statusBoss, in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineSourceStatusCondition(888, 0, TargetScope: TimelineStatusTargetScope.Player), in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineSourceStatusCondition(888, 0, TargetScope: TimelineStatusTargetScope.AnyParty), in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineSourceStatusCondition(999, 0, TargetDataId: 19287), in frame));
            Assert.Equal(TimelineTruth.True, TimelineConditionEvaluator.Evaluate(
                new TimelineEventCondition((byte)CombatEventKind.ActionEffect, ActorDataId: 19287), in frame));
            Assert.Equal(TimelineTruth.False, TimelineConditionEvaluator.Evaluate(
                new TimelineEventCondition((byte)CombatEventKind.ActionEffect, ActorDataId: 99999), in frame));
        }));
    }

    [Fact]
    public void PhaseTrackerRequiresObservedOccurrenceCountBeforeTransition()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase(
                "p1",
                "Opening",
                null,
                [],
                [],
                [
                    new TimelinePhaseTransition(
                        "p2",
                        TimelinePhaseTrigger.AbilityCast(5001, entityDataId: 100, occurrence: 2),
                        Priority: 0),
                ],
                []),
            new TimelinePhase("p2", "Second", null, [], [], [], []),
        ]);

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);

        var harness = new HeadlessCombatHarness { NowMs = 1000 };
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 900, maxHp: 1000, isBoss: true));

        harness.Events.Clear();
        harness.Events.Add(new CombatEvent(CombatEventKind.CastStarted, 10, 5001, harness.NowMs, 1, 1));
        Assert.Equal("p1", TickTracker(tracker, harness, inCombat: true).PhaseId);

        // 同一技能的第 1 次读条已计数但未达标，下一次读条才推进。
        harness.Events.Clear();
        harness.NowMs = 2500;
        Assert.Equal("p1", TickTracker(tracker, harness, inCombat: true).PhaseId);

        harness.Events.Clear();
        harness.NowMs = 4000;
        harness.Events.Add(new CombatEvent(CombatEventKind.CastStarted, 10, 5001, harness.NowMs, 1, 2));
        var transitioned = TickTracker(tracker, harness, inCombat: true);
        Assert.Equal("p2", transitioned.PhaseId);
        Assert.Equal(1, transitioned.TransitionCount);
    }

    [Fact]
    public void RecoverySkipsExpiredMitigationButStillCoversPendingImpact()
    {
        var schedule = new TimelineSchedule(60_000, [], [], [], [], [], new TimelinePhaseGraph("a", [
            new("a", null, null, [], [], [new("b", TimelinePhaseTrigger.Time(1000)) { EntryOffsetMs = 7282 }], []),
            new("b", null, null, [], [
                new("expired", 2000, 10, null, 2000, 2000, TimelineEncounterEventKind.Raidwide,
                    TimelineDamageType.Magical, TimelineEventSeverity.High),
                new("pending", 6000, 11, null, 3000, 3000, TimelineEncounterEventKind.Raidwide,
                    TimelineDamageType.Magical, TimelineEventSeverity.High),
            ], [], []),
        ]));
        using var doc = JsonDocument.Parse("""
            {"schemaVersion":4,"acrId":"ai.bard","mitigationPlan":[
                {"eventId":"expired","command":"old"},{"eventId":"pending","command":"current"}]}
            """);
        var owner = PackageSessionKey.Create("ai.bard");
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(TimelineJobLowering.Lower(doc.RootElement, schedule, owner), owner));
        var harness = new HeadlessCombatHarness { NowMs = 1000,
            Encounter = new EncounterSnapshot(true, 0, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100) };
        Assert.True(harness.Publish(frame => interpreter.Tick(in frame)));
        harness.NowMs += 1000;
        Assert.True(harness.Publish(frame => interpreter.Tick(in frame)));
        var action = Assert.Single(interpreter.DrainDispatched().ToArray());
        Assert.Equal("current", Assert.IsType<NamedCommandInvocationAction>(action).Name);
    }

    [Fact]
    public void JobLoweringDeterministicallyLowersBurstMitigationAndRules()
    {
        var encounterSchedule = new TimelineSchedule(
            120_000,
            [],
            [],
            [],
            [],
            [],
            new TimelinePhaseGraph("p1",
            [
                new TimelinePhase(
                    "p1",
                    "Opening",
                    null,
                    [],
                    [
                        new TimelineEncounterEvent("rw-1", 18_000, 10001, "Raidwide", 4000, 4000,
                            TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                    ],
                    [],
                    []),
            ]));

        const string jobJson = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "ai.bard",
              "encounterId": "test-fight",
              "burstPlan": [
                { "startMs": 2000, "endMs": 22000, "mode": "allowed" },
                { "startMs": 45000, "endMs": 55000, "mode": "forbidden" }
              ],
              "mitigationPlan": [
                { "eventId": "rw-1", "leadMs": 3000, "command": "mit.party.troubadour" }
              ],
              "jobResponse": {
                "songAxis": []
              },
              "rules": [
                {
                  "when": { "kind": "entity", "bossOnly": true, "fact": "IsCasting", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "util.anti_kb" } ]
                }
              ]
            }
            """;

        using var doc = JsonDocument.Parse(jobJson);
        var owner = PackageSessionKey.Create("ai.bard");
        var pub1 = TimelineJobLowering.Lower(doc.RootElement, encounterSchedule, owner, "job.json");
        var pub2 = TimelineJobLowering.Lower(doc.RootElement, encounterSchedule, owner, "job.json");

        Assert.NotNull(pub1.Schedule);
        Assert.Equal(2, pub1.Schedule!.BurstWindows.Count);
        Assert.Equal(TimelineBurstMode.Allowed, pub1.Schedule.BurstWindows[0].Mode);
        Assert.Equal(TimelineBurstMode.Forbidden, pub1.Schedule.BurstWindows[1].Mode);
        Assert.NotNull(pub1.Schedule.ResponsePayload);
        Assert.Equal(TimelineScheduleHash.Of(encounterSchedule), pub1.Schedule.ResponsePayload!.ScheduleHash);

        // 确定性验证：同样输入两次下沉产物在结构上一致。
        var parallel1 = Assert.IsType<TimelineParallelNode>(pub1.Root);
        var parallel2 = Assert.IsType<TimelineParallelNode>(pub2.Root);
        Assert.Equal(parallel1.Children.Length, parallel2.Children.Length);

        // 验证 mitigationPlan 确实把 rw-1 (offsetMs=18000, leadMs=3000) 下沉成了 phase=p1 && phaseElapsedMs>=15000。
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(pub1, owner));

        var harness = new HeadlessCombatHarness { NowMs = 1_000 };
        harness.Encounter = new EncounterSnapshot(true, 0, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Entities.Clear();
        harness.Entities.Add(Entity(10, 100, hp: 1000, maxHp: 1000, isBoss: true));

        // 15_000ms 前不派发 mit.party.troubadour。
        Assert.True(harness.Publish(frame => interpreter.Tick(in frame)));
        Assert.DoesNotContain(interpreter.DrainDispatched().ToArray(),
            a => a is NamedCommandInvocationAction { Name: "mit.party.troubadour" });

        // 16_000ms（阶段流逝 15_000ms）精确派发 mit.party.troubadour。
        harness.NowMs = 16_000;
        Assert.True(harness.Publish(frame => interpreter.Tick(in frame)));
        Assert.Contains(interpreter.DrainDispatched().ToArray(),
            a => a is NamedCommandInvocationAction { Name: "mit.party.troubadour" });
    }

    [Fact]
    public void CapacityLimitsMatchPhase1Profile()
    {
        Assert.Equal(1024, TimelineLimits.NodeCapacity);
        Assert.Equal(1024, TimelineLimits.ActionCapacity);
        Assert.Equal(64, TimelineLimits.VariableCapacity);
        Assert.Equal(1024, TimelineLimits.MaxStepsPerFrame);
    }

    [Fact]
    public void AcrCapabilityExporterExportsRotationAndJobSurface()
    {
        var info = new RotationInfo(new("ai.test"), "Test Rotation", "Author", [JobId.Bard]);
        var catalog = new ActionCatalog([
            new(new("heavy-shot"), AEAssist4.CombatRoutine.Contracts.ActionKind.Gcd, 97, ActionTargetCompatibility.Hostile, false),
            new(new("troubadour"), AEAssist4.CombatRoutine.Contracts.ActionKind.Ogcd, 7405, ActionTargetCompatibility.Self, false),
        ]);
        var ui = new RotationUi(
            [],
            [],
            [new("hotkey.kb", "kb", new HotkeyChord(0x41), new Binding(BindingKind.Command, "util.anti_kb"))],
            [new("custom.mut", "flag", SettingValue.FromBool(true))]);
        var rotation = Rotation.Create()
            .ActionCatalog(catalog)
            .Ui(ui)
            .Facts(new RotationFactDeclaration("burst.ready", RotationFactKind.Bool))
            .Command("mit.party.troubadour", static (_, _) => NamedCommandResult.Completed)
            .Command("util.anti_kb", static (_, _) => NamedCommandResult.Completed)
            .Resolver(ResolverLane.Gcd, "gcd", static (_, _) => ResolverResult.NoDecision);

        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, JobCatalog.For(JobId.Bard));

        Assert.Equal("ai.test", manifest.AcrId);
        Assert.Equal(["heavy-shot", "troubadour"], manifest.ActionKeys);
        Assert.Equal(["burst.off", "burst.on", "custom.mut", "interrupt.off", "interrupt.on"], manifest.MutationKeys);
        Assert.Equal(["mit.party.troubadour", "util.anti_kb"], manifest.CommandNames);
        Assert.Equal(["hotkey.kb"], manifest.HotkeyKeys);
        Assert.Equal(["burst.ready"], manifest.FactNames);
        Assert.Equal(["ActiveSong", "CodaCount", "Repertoire", "SongRemainingMs", "SoulVoice"], manifest.JobGaugeFields);
    }

    private static TimelinePhaseState TickTracker(
        EncounterPhaseTracker tracker,
        HeadlessCombatHarness harness,
        bool inCombat,
        IReadOnlyDictionary<string, TimelineValue>? variables = null)
    {
        harness.Encounter = new EncounterSnapshot(inCombat, inCombat ? 1_000 : 0, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        TimelinePhaseState result = default;
        Assert.True(harness.Publish(frame => result = tracker.Tick(in frame, variables)));
        return result;
    }

    private static EntitySnapshot Entity(
        ulong objectId,
        uint dataId,
        uint hp,
        uint maxHp,
        bool isBoss = false,
        bool isTargetable = true,
        bool isCasting = false,
        uint castActionId = 0,
        long castRemainingMs = 0,
        uint? bnpcNameId = null) =>
        new(objectId, dataId, CombatEntityCategory.Hostile, Vector3.Zero, 1f, 0f,
            false, isCasting, isCasting ? castActionId : null, isCasting ? castRemainingMs : null,
            isTargetable, true, false, true, hp, maxHp, 0, 0, null)
        {
            IsBoss = isBoss,
            BattleNpcNameId = bnpcNameId,
        };
}
