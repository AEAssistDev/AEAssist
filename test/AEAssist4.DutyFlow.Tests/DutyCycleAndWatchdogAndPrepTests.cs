using System.Numerics;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

// Tests for StuckWatchdog (3s->7s->180s), PrepAndRecoveryPlanner (no false repaired report), and DutyCycleOrchestrator.
public sealed class DutyCycleAndWatchdogAndPrepTests
{
    private sealed class FakePrepPort : IDutyPrepPort
    {
        public DutyDurabilitySnapshot CurrentDurability { get; set; } = new(12, 10, 4, true);
        public bool ConfirmRepair { get; set; }
        public bool SelfRepairAccepted { get; init; } = true;
        public bool NpcWindowCloses { get; init; } = true;
        public int CloseCalls { get; private set; }
        public DutyDurabilitySnapshot ReadDurability(int thresholdPercent) => CurrentDurability;
        public DutyFlowPortResult EquipRecommendedGear() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult RequestSelfRepair() =>
            SelfRepairAccepted ? DutyFlowPortResult.Succeeded : DutyFlowPortResult.Failed("NoDarkMatter");
        public DutyFlowPortResult AdvanceNpcRepair(ulong npcGameObjectId) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult CloseNpcRepair()
        {
            CloseCalls++;
            return NpcWindowCloses ? DutyFlowPortResult.Succeeded : DutyFlowPortResult.Waiting();
        }
        public bool IsRepairConfirmed(in DutyDurabilitySnapshot before, in DutyDurabilitySnapshot after) =>
            ConfirmRepair && after.LowestConditionPercent > before.LowestConditionPercent;
        public bool HasExtractableMateria() => false;
        public DutyFlowPortResult RequestExtractMateria() => DutyFlowPortResult.Succeeded;
        public bool IsMateriaExtractionConfirmed() => true;
        public DutyFlowPortResult TryUseConsumable(uint itemId, ulong playerGameObjectId) => DutyFlowPortResult.Succeeded;
    }

    private sealed class FakeCyclePort : IDutyCyclePort
    {
        public int OpenPanelCalls { get; private set; }
        public int QueueCalls { get; private set; }
        public uint LastConditionId { get; private set; }
        public DutyQueueState QueueState { get; set; } = DutyQueueState.Idle;
        /// <summary>前多少次排本调用返回等待（面板未就绪或游戏还没选中目标副本）。</summary>
        public int QueueWaitsBeforeSuccess { get; set; }
        public DutyFlowPortResult OpenDutyPanel(DutyEntryMode entryMode) { OpenPanelCalls++; return DutyFlowPortResult.Succeeded; }
        public DutyFlowPortResult QueueDuty(DutyEntryMode entryMode, uint contentFinderConditionId, ReadOnlySpan<byte> trustMemberIds, in DutyQueueOptions options)
        {
            QueueCalls++;
            LastConditionId = contentFinderConditionId;
            return QueueCalls <= QueueWaitsBeforeSuccess
                ? DutyFlowPortResult.Waiting("QueuePanelNotReady")
                : DutyFlowPortResult.Succeeded;
        }
        public DutyQueueState GetQueueState() => QueueState;
        public void CancelQueue() => QueueState = DutyQueueState.Idle;
        public DutyFlowPortResult ConfirmDutyEntry() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult LeaveDuty(bool forced) => DutyFlowPortResult.Succeeded;
        public int CopyPendingLoot(Span<DutyPendingLootItem> destination) => 0;
        public DutyFlowPortResult RollLoot(int slotIndex, DutyLootAction action) => DutyFlowPortResult.Succeeded;
    }

    private sealed class NullFlowPort : IDutyFlowPort
    {
        public DutyFlowCapabilities Capabilities => DutyFlowCapabilities.None;
        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryUseReturn() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmRevive() => DutyFlowPortResult.Succeeded;
        public void SetCombatActive(bool active, bool suspendAutoTarget) { }
        public DutyFlowPortResult TryLeaveDuty(bool forced) => DutyFlowPortResult.Succeeded;
    }

    [Fact]
    public void StuckWatchdogEscalatesAt3s7sAnd180s()
    {
        var watchdog = new StuckWatchdog(StuckWatchdogConfig.Default);
        var pos = new Vector3(0f, 0f, 0f);
        var dir = new Vector3(0f, 0f, 1f);

        Assert.Equal(StuckRecoveryStage.Normal, watchdog.Evaluate(pos, dir, true, nowSec: 0f).Stage);
        Assert.Equal(StuckRecoveryStage.Normal, watchdog.Evaluate(pos, dir, true, nowSec: 2.5f).Stage);

        var deflect = watchdog.Evaluate(pos, dir, true, nowSec: 3.1f);
        Assert.Equal(StuckRecoveryStage.MicroDeflect, deflect.Stage);
        Assert.True(deflect.ShouldDeflect);
        Assert.False(deflect.ShouldReplan);
        Assert.False(deflect.ShouldAbortDuty);

        var replan = watchdog.Evaluate(pos, dir, true, nowSec: 7.2f);
        Assert.Equal(StuckRecoveryStage.NavexReplan, replan.Stage);
        Assert.True(replan.ShouldReplan);
        Assert.False(replan.ShouldAbortDuty);

        var abort = watchdog.Evaluate(pos, dir, true, nowSec: 180.5f);
        Assert.Equal(StuckRecoveryStage.AbortAndRequeue, abort.Stage);
        Assert.True(abort.ShouldAbortDuty);
    }

    [Fact]
    public void PrepPlannerDoesNotReportRepairedWithoutDurabilityRecoveryConfirmation()
    {
        var port = new FakePrepPort
        {
            CurrentDurability = new DutyDurabilitySnapshot(12, 10, 4, HasBrokenItem: true),
            ConfirmRepair = false
        };
        var planner = new PrepAndRecoveryPlanner(port);
        var options = new DutyPrepOptions
        {
            RepairMode = DutyRepairMode.SelfDarkMatter,
            RepairThresholdPercent = 30,
            RepairConfirmTimeoutSec = 5f
        };
        var consumables = default(DutyConsumableSnapshot);

        planner.BeginPrep(options);
        var ctx0 = new DutyFlowContext { NowSec = 0f };
        // CheckingDurability -> SelfRepairing
        Assert.Equal(DutyPrepState.SelfRepairing, planner.Tick(in ctx0, options, in consumables).State);

        // SelfRepairing submits repair, durability has NOT increased -> WaitingRepairConfirmation (NOT Completed/Repaired!).
        var ctx1 = new DutyFlowContext { NowSec = 1f };
        var waitStatus = planner.Tick(in ctx1, options, in consumables);
        Assert.Equal(DutyPrepState.WaitingRepairConfirmation, waitStatus.State);
        Assert.False(waitStatus.RepairConfirmed);
        Assert.False(planner.RepairConfirmed);

        // Timeout without durability increase -> explicit Failed(RepairNotConfirmed).
        var ctxTimeout = new DutyFlowContext { NowSec = 7f };
        var failedStatus = planner.Tick(in ctxTimeout, options, in consumables);
        Assert.Equal(DutyPrepState.Failed, failedStatus.State);
        Assert.Equal(DutyPrepFailureReason.RepairNotConfirmed, failedStatus.FailureReason);
        Assert.False(failedStatus.RepairConfirmed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelfRepairThatFailsOrDoesNothingFallsBackToTheRepairNpc(bool accepted)
    {
        var port = new FakePrepPort { SelfRepairAccepted = accepted };
        var status = RunPrep(port, DutyRepairMode.SelfThenNpc, untilSec: 40f);

        Assert.Equal(DutyPrepFailureReason.RepairNotConfirmed, status.FailureReason);
        Assert.True(status.UsedNpcRepair);
        Assert.Equal(1, port.CloseCalls);
    }

    [Fact]
    public void ARepairWindowThatStaysOpenIsReportedInsteadOfQueueing()
    {
        var port = new FakePrepPort { ConfirmRepair = true, NpcWindowCloses = false };
        var status = RunPrep(port, DutyRepairMode.NpcRepair, untilSec: 40f, onTick: now =>
        {
            if (now > 2f)
                port.CurrentDurability = new DutyDurabilitySnapshot(12, 100, 0, false);
        });

        Assert.Equal(DutyPrepFailureReason.NpcRepairNotClosed, status.FailureReason);
        Assert.True(status.RepairConfirmed);
    }

    private static DutyPrepStatus RunPrep(FakePrepPort port, DutyRepairMode mode, float untilSec, Action<float>? onTick = null)
    {
        var planner = new PrepAndRecoveryPlanner(port);
        var options = new DutyPrepOptions { RepairMode = mode };
        DutyFlowActor[] npcs =
        [
            new DutyFlowActor { GameObjectId = 7UL, Kind = DutyFlowActorKind.Npc, IsInteractable = true, IsRepairNpc = true }
        ];
        planner.BeginPrep(options);
        DutyPrepStatus status = default;
        for (var now = 0f; now < untilSec && status.State != DutyPrepState.Failed; now += 0.25f)
        {
            onTick?.Invoke(now);
            var ctx = new DutyFlowContext { NowSec = now, NearbyActors = npcs };
            status = planner.Tick(in ctx, options, default);
        }

        return status;
    }

    [Fact]
    public void ARejectedFlowFileNamesTheNodeAndRule()
    {
        var json = """{ "schemaVersion": 1, "territoryId": 1040, "dutyKey": "t", "nodes": [ { "id": "dup" }, { "id": "dup" } ] }"""u8;
        Assert.False(DutyFlowCatalog.TryParseAndValidate("t.flow.json", json, default, out _, out var error));
        Assert.Contains("dup", error!.Message);
        Assert.Contains("[DF_", error.Message);
    }

    [Fact]
    public void DutyCycleOrchestratorSelectsMatchesLevelBandAndStopsCleanly()
    {
        var catalog = new DutyFlowCatalog();
        var doc = new DutyFlowDocument
        {
            TerritoryId = 1040u,
            ContentFinderConditionId = 6u,
            DutyKey = "haukke",
            MinLevel = 28,
            PartySize = 4,
            Nodes = [new DutyFlowNode { Id = "n1", Position = new DutyFlowVector3(0f, 1f, 0f) }]
        };
        var tempDir = Path.Combine(Path.GetTempPath(), $"ae4_dutyflow_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(doc, DutyFlowJsonContext.Default.DutyFlowDocument);
            File.WriteAllText(Path.Combine(tempDir, "1040.flow.json"), json);
            Assert.Equal(1, catalog.LoadFromDirectory(tempDir));
            Assert.True(catalog.TryGetByTerritory(1040u, out var loadedDoc));

            var cyclePort = new FakeCyclePort();
            var prepPlanner = new PrepAndRecoveryPlanner(new FakePrepPort { CurrentDurability = new DutyDurabilitySnapshot(12, 100, 0, false) });
            var flowEngine = new DutyFlowEngine(new NullFlowPort());
            var orchestrator = new DutyCycleOrchestrator(catalog, cyclePort, prepPlanner, flowEngine);

            var plan = new DutyCyclePlan
            {
                EntryMode = DutyEntryMode.DutySupport,
                TargetRunCount = 1,
                LevelBandRules = [new DutyLevelBandRule { MinLevel = 28, MaxLevel = 40, TerritoryId = 1040u, ContentFinderConditionId = 6u }],
                PrepOptions = new DutyPrepOptions { RepairMode = DutyRepairMode.Disabled }
            };

            orchestrator.Start(plan, nowSec: 0f);
            Assert.Equal(DutyCycleState.SelectingDuty, orchestrator.State);

            var ctx = new DutyCycleContext
            {
                PlayerLevel = 30,
                IsDutyPanelOpen = true,
                FlowContext = new DutyFlowContext { NowSec = 1f, PlayerRole = DutyFlowRoleCategory.Tank }
            };

            var step = orchestrator.Tick(in ctx);
            Assert.Equal(1040u, step.SelectedTerritoryId);
            Assert.Equal(6u, step.SelectedConditionId);
            Assert.Same(loadedDoc, orchestrator.SelectedDocument);

            orchestrator.Stop();
            Assert.Equal(DutyCycleState.Stopped, orchestrator.State);
            Assert.Null(orchestrator.SelectedDocument);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void StartingAlreadyInsideAnUnmappedDutyFailsImmediatelyWithoutRunningPrep()
    {
        var catalog = new DutyFlowCatalog();
        var cyclePort = new FakeCyclePort();
        var prepPlanner = new PrepAndRecoveryPlanner(new FakePrepPort());
        var flowEngine = new DutyFlowEngine(new NullFlowPort());
        var orchestrator = new DutyCycleOrchestrator(catalog, cyclePort, prepPlanner, flowEngine);

        orchestrator.Start(new DutyCyclePlan(), nowSec: 0f);
        var ctx = new DutyCycleContext
        {
            PlayerLevel = 100,
            IsDutyPanelOpen = true,
            FlowContext = new DutyFlowContext { NowSec = 1f, TerritoryId = 1193u, InDuty = true, IsDutyStarted = true }
        };

        var step = orchestrator.Tick(in ctx);
        Assert.Equal(DutyCycleState.Error, step.State);
        Assert.Contains("Entered territory 1193", orchestrator.ErrorDetail);
    }

    [Fact]
    public void QueueWaitsForTargetDutySelectionBeforeRegistering()
    {
        var cyclePort = new FakeCyclePort { QueueWaitsBeforeSuccess = 2 };
        var orchestrator = CreateTrustTestOrchestrator(cyclePort, out var tempDir);
        try
        {
            orchestrator.Start(CreateTrustTestPlan(), nowSec: 0f);
            // SelectingDuty -> Preparing，再经检查耐久、维护消耗品两帧战备后进入 Queueing。
            orchestrator.Tick(CycleContextAt(1.0f));
            Assert.Equal(DutyCycleState.Preparing, orchestrator.State);
            orchestrator.Tick(CycleContextAt(2.0f));
            Assert.Equal(DutyCycleState.Preparing, orchestrator.State);
            orchestrator.Tick(CycleContextAt(3.0f));
            Assert.Equal(DutyCycleState.Queueing, orchestrator.State);

            // 前两次排本调用返回等待（面板未就绪或游戏还没切到目标副本），循环保持 Queueing 且不推进。
            orchestrator.Tick(CycleContextAt(4.0f));
            Assert.Equal(DutyCycleState.Queueing, orchestrator.State);
            Assert.Equal(1, cyclePort.QueueCalls);
            Assert.Equal(6u, cyclePort.LastConditionId);

            // 5 秒重试间隔内不重复调用。
            orchestrator.Tick(CycleContextAt(5.0f));
            Assert.Equal(1, cyclePort.QueueCalls);

            orchestrator.Tick(CycleContextAt(9.0f));
            Assert.Equal(2, cyclePort.QueueCalls);
            Assert.Equal(DutyCycleState.Queueing, orchestrator.State);

            // 第三次调用时游戏已选中目标副本，登记成功并进入等待匹配。
            orchestrator.Tick(CycleContextAt(14.0f));
            Assert.Equal(3, cyclePort.QueueCalls);
            Assert.Equal(DutyCycleState.WaitingForMatch, orchestrator.State);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void QueueThatNeverGetsTheTargetDutySelectedStopsWithAReason()
    {
        var cyclePort = new FakeCyclePort { QueueWaitsBeforeSuccess = int.MaxValue };
        var orchestrator = CreateTrustTestOrchestrator(cyclePort, out var tempDir);
        try
        {
            orchestrator.Start(CreateTrustTestPlan(), nowSec: 0f);
            orchestrator.Tick(CycleContextAt(1.0f));
            orchestrator.Tick(CycleContextAt(2.0f));
            orchestrator.Tick(CycleContextAt(3.0f));

            // 选本一直没生效时每 5 秒重试一次，12 次排本调用用完后报错退出，不无限空转。
            for (var i = 0; i <= 12; i++)
                orchestrator.Tick(CycleContextAt(4.0f + (i * 5f)));

            Assert.Equal(DutyCycleState.Error, orchestrator.State);
            Assert.Contains("unlocked", orchestrator.ErrorDetail);
            Assert.Equal(12, cyclePort.QueueCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static DutyCycleOrchestrator CreateTrustTestOrchestrator(FakeCyclePort cyclePort, out string tempDir)
    {
        var catalog = new DutyFlowCatalog();
        var doc = new DutyFlowDocument
        {
            TerritoryId = 1040u,
            ContentFinderConditionId = 6u,
            DutyKey = "haukke",
            MinLevel = 28,
            PartySize = 4,
            SupportsTrust = true,
            Nodes = [new DutyFlowNode { Id = "n1", Position = new DutyFlowVector3(0f, 1f, 0f) }]
        };
        tempDir = Path.Combine(Path.GetTempPath(), $"ae4_dutyflow_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var json = System.Text.Json.JsonSerializer.Serialize(doc, DutyFlowJsonContext.Default.DutyFlowDocument);
        File.WriteAllText(Path.Combine(tempDir, "1040.flow.json"), json);
        Assert.Equal(1, catalog.LoadFromDirectory(tempDir));
        var prepPlanner = new PrepAndRecoveryPlanner(new FakePrepPort { CurrentDurability = new DutyDurabilitySnapshot(12, 100, 0, false) });
        return new DutyCycleOrchestrator(catalog, cyclePort, prepPlanner, new DutyFlowEngine(new NullFlowPort()));
    }

    private static DutyCyclePlan CreateTrustTestPlan() => new()
    {
        EntryMode = DutyEntryMode.Trust,
        SelectionMode = DutySelectionMode.SpecificDuty,
        TargetTerritoryId = 1040u,
        TargetConditionId = 6u,
        TargetRunCount = 1,
        PrepOptions = new DutyPrepOptions { RepairMode = DutyRepairMode.Disabled }
    };

    private static DutyCycleContext CycleContextAt(float nowSec) => new()
    {
        PlayerLevel = 30,
        IsDutyPanelOpen = true,
        FlowContext = new DutyFlowContext { NowSec = nowSec }
    };
}
