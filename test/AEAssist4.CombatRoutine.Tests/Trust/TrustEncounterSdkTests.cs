using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v3 <c>AEAssist4.Trust.EncounterSdk</c> 全面回归测试：
/// 覆盖跨阶段黑板与顺时针拘束器排序、状态机转阶段生命周期、39+ 标准机制组件、流式 C# NPC 副本流程与热路径 0 B 堆分配。
/// </summary>
public sealed class TrustEncounterSdkTests
{
    // ─────────────────────────── 零分配测试输出槽 ───────────────────────────

    private sealed class RecordingMechanicSink : ITrustMechanicSink
    {
        public readonly SdkHazardSpec[] Hazards = new SdkHazardSpec[64];
        public int HazardCount;

        public SdkArenaBounds ArenaBounds;
        public bool HasArenaBounds;

        public readonly SdkGoalSpec[] Goals = new SdkGoalSpec[32];
        public int GoalCount;

        public readonly SdkSlotAssignmentSpec[] SlotAssignments = new SdkSlotAssignmentSpec[16];
        public int SlotAssignmentCount;

        public readonly SdkCoupledBandSpec[] CoupledBands = new SdkCoupledBandSpec[16];
        public int CoupledBandCount;

        public readonly SdkTemporalAnchorSpec[] TemporalAnchors = new SdkTemporalAnchorSpec[8];
        public int TemporalAnchorCount;

        public readonly SdkCloneProjectionSpec[] CloneProjections = new SdkCloneProjectionSpec[16];
        public int CloneProjectionCount;

        public readonly SdkDebuffWaveSpec[] DebuffWaves = new SdkDebuffWaveSpec[16];
        public int DebuffWaveCount;

        public readonly SdkTrailingWaveSpec[] TrailingWaves = new SdkTrailingWaveSpec[16];
        public int TrailingWaveCount;

        public readonly SdkKinematicsSpec[] Kinematics = new SdkKinematicsSpec[16];
        public int KinematicsCount;

        public readonly SdkSprintWindowSpec[] SprintWindows = new SdkSprintWindowSpec[8];
        public int SprintWindowCount;

        public readonly SdkPriorityTargetSpec[] PriorityTargets = new SdkPriorityTargetSpec[16];
        public int PriorityTargetCount;

        public readonly SdkRadarMarkerSpec[] RadarMarkers = new SdkRadarMarkerSpec[32];
        public int RadarMarkerCount;

        public readonly SdkCombatHintSpec[] CombatHints = new SdkCombatHintSpec[32];
        public int CombatHintCount;

        public byte ActiveBranchMask;
        public byte ResolvedBranchId;

        public void Clear()
        {
            HazardCount = 0;
            HasArenaBounds = false;
            GoalCount = 0;
            SlotAssignmentCount = 0;
            CoupledBandCount = 0;
            TemporalAnchorCount = 0;
            CloneProjectionCount = 0;
            DebuffWaveCount = 0;
            TrailingWaveCount = 0;
            KinematicsCount = 0;
            SprintWindowCount = 0;
            PriorityTargetCount = 0;
            RadarMarkerCount = 0;
            CombatHintCount = 0;
            ActiveBranchMask = 0;
            ResolvedBranchId = 0;
        }

        public void SubmitHazard(in SdkHazardSpec hazard)
        {
            if (HazardCount < Hazards.Length) Hazards[HazardCount++] = hazard;
        }

        public void SetArenaBounds(in SdkArenaBounds bounds)
        {
            ArenaBounds = bounds;
            HasArenaBounds = true;
        }

        public void SubmitGoal(in SdkGoalSpec goal)
        {
            if (GoalCount < Goals.Length) Goals[GoalCount++] = goal;
        }

        public void SubmitSlotAssignment(in SdkSlotAssignmentSpec assignment)
        {
            if (SlotAssignmentCount < SlotAssignments.Length) SlotAssignments[SlotAssignmentCount++] = assignment;
        }

        public void SubmitCoupledBand(in SdkCoupledBandSpec band)
        {
            if (CoupledBandCount < CoupledBands.Length) CoupledBands[CoupledBandCount++] = band;
        }

        public void SubmitTemporalAnchor(in SdkTemporalAnchorSpec anchor)
        {
            if (TemporalAnchorCount < TemporalAnchors.Length) TemporalAnchors[TemporalAnchorCount++] = anchor;
        }

        public void SubmitCloneProjection(in SdkCloneProjectionSpec clone)
        {
            if (CloneProjectionCount < CloneProjections.Length) CloneProjections[CloneProjectionCount++] = clone;
        }

        public void SubmitDebuffWave(in SdkDebuffWaveSpec wave)
        {
            if (DebuffWaveCount < DebuffWaves.Length) DebuffWaves[DebuffWaveCount++] = wave;
        }

        public void SubmitTrailingWave(in SdkTrailingWaveSpec wave)
        {
            if (TrailingWaveCount < TrailingWaves.Length) TrailingWaves[TrailingWaveCount++] = wave;
        }

        public void SubmitKinematicsOverride(in SdkKinematicsSpec kinematics)
        {
            if (KinematicsCount < Kinematics.Length) Kinematics[KinematicsCount++] = kinematics;
        }

        public void SubmitSprintWindow(in SdkSprintWindowSpec sprintWindow)
        {
            if (SprintWindowCount < SprintWindows.Length) SprintWindows[SprintWindowCount++] = sprintWindow;
        }

        public void SubmitPriorityTarget(in SdkPriorityTargetSpec priorityTarget)
        {
            if (PriorityTargetCount < PriorityTargets.Length) PriorityTargets[PriorityTargetCount++] = priorityTarget;
        }

        public void SubmitRadarMarker(in SdkRadarMarkerSpec marker)
        {
            if (RadarMarkerCount < RadarMarkers.Length) RadarMarkers[RadarMarkerCount++] = marker;
        }

        public void SubmitCombatHint(in SdkCombatHintSpec hint)
        {
            if (CombatHintCount < CombatHints.Length) CombatHints[CombatHintCount++] = hint;
        }

        public void SetBranchState(byte activeBranchMask, byte resolvedBranchId = 0)
        {
            ActiveBranchMask = activeBranchMask;
            ResolvedBranchId = resolvedBranchId;
        }
    }

    private sealed class RecordingFlowCommandSink : IDungeonFlowCommandSink
    {
        public readonly DungeonFlowCommand[] Commands = new DungeonFlowCommand[16];
        public int Count;

        public void Clear() => Count = 0;

        public void SubmitCommand(in DungeonFlowCommand command)
        {
            if (Count < Commands.Length) Commands[Count++] = command;
        }

        public void MoveTo(Vector3 targetPos, float toleranceYalms = 1.5f) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.MoveTo, TargetPos = targetPos, ParamFloat = toleranceYalms });

        public void InteractByDataId(uint dataId, bool requiresYesNo = false) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.InteractDataId, TargetDataId = dataId, Flag = requiresYesNo });

        public void InteractByEntityId(ulong entityId, bool requiresYesNo = false) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.InteractEntity, TargetEntityId = entityId, Flag = requiresYesNo });

        public void JumpToNode(string nodeId) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.JumpToNode, TargetKey = nodeId });

        public void RequestSprint(float durationSec = 5f) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.RequestSprint, ParamFloat = durationSec });

        public void SelectYesNo(bool accept = true) =>
            SubmitCommand(new DungeonFlowCommand { Kind = DungeonFlowCommandKind.SelectYesNo, Flag = accept });
    }

    private sealed class TestEncounterModule : EncounterModule
    {
        public TestEncounterModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 20f))
        {
        }
    }

    private sealed class PhaseLocalDummyComponent : EncounterComponent
    {
        public bool Deactivated { get; private set; }

        public PhaseLocalDummyComponent(EncounterModule module)
            : base(module)
        {
        }

        public override void OnDeactivated() => Deactivated = true;
    }

    private sealed class UcobCrossPhaseModule : EncounterModule
    {
        public const uint NeurolinkDataId = 2008819u;
        public const string NeurolinkTag = "neurolink";
        public const uint P1CastActionId = 9895u;
        public const uint P2CastActionId = 9900u;

        private static readonly string[] NeurolinkLabels = ["NL-1", "NL-2", "NL-3"];

        public UcobCrossPhaseModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 21f))
        {
            OnInitializeComponents();
        }

        protected override void OnInitializeComponents()
        {
            ActivateComponent(new PersistentObjectTracker(
                this,
                NeurolinkDataId,
                NeurolinkTag,
                exposeToRadar: true,
                customRadarLabels: NeurolinkLabels,
                removeOnDestroy: false));
        }

        protected override EncounterStateMachine BuildStateMachine()
        {
            var builder = new EncounterStateMachineBuilder();
            builder
                .Phase("P1_Twintania", p =>
                {
                    p.CastStart(0x100u, P1CastActionId, 10f, "p1_wait_cast")
                        .ActivateOnEnter(m => new PhaseLocalDummyComponent(m));
                    p.Timeout(0x101u, 2f, "p1_end");
                })
                .Phase("P2_Nael", p =>
                {
                    p.CastStart(0x200u, P2CastActionId, 10f, "p2_wait_cast")
                        .ActivateOnEnter(m => new CastCounter(m, P2CastActionId));
                    p.ComponentCondition<CastCounter>(0x201u, 10f, c => c.NumCasts >= 1, "p2_counter_done");
                })
                .Phase("P3_Bahamut", p =>
                {
                    p.Timeout(0x300u, 60f, "p3_trios")
                        .SetBounds(SdkArenaBounds.Circle(Vector2.Zero, 20f))
                        .Terminal();
                });
            return builder.Build();
        }
    }

    [EncounterModule("d011_chopper", 1036u, 1204u, Category = TrustEncounterCategory.DungeonBoss)]
    private sealed class D011ChopperModule : EncounterModule
    {
        public D011ChopperModule()
            : base(SdkArenaBounds.Circle(new Vector2(-42f, -310f), 14f))
        {
        }
    }

    [DungeonFlow(1036u, "d011_sastasha", ContentFinderConditionId = 4u, MinLevel = 15, MaxLevel = 18, SupportsTrust = false, SupportsDutySupport = true)]
    private sealed class SastashaFlowModule : DungeonFlowModule
    {
        public const uint ClueNoteDataId = 2000212u;
        public const uint RedCoralDataId = 2000213u;
        public const uint BlueCoralDataId = 2000214u;
        public const uint GreenCoralDataId = 2000215u;
        public const string CoralKey = "sastasha_coral_data_id";
        public const string ShortcutReadyFlag = "sastasha_shortcut_ready";

        public override void Configure(IDungeonFlowBuilder flow)
        {
            flow
                .ConfigureRole(NpcRoleCategory.Tank, new NpcRoleBehaviorProfile
                {
                    Role = NpcRoleCategory.Tank,
                    PreferredPullPolicy = PullPolicy.WallToWall,
                    MaxNpcHealerDistanceYalms = 22f,
                    DragAggroToNpcTank = false,
                    FollowNpcOracleWeight = 0.25f,
                    EngageDistanceYalms = 18f,
                    WaitForHealerMpRatio = 0.2f,
                    UseSprintBetweenPulls = true
                })
                .AddPull("pull_1", new Vector3(-20f, 0f, -120f), PullPolicy.NpcTankLead)
                .AddInteract("read_clue", ClueNoteDataId, new Vector3(-25f, 0f, -140f))
                .AddDynamicInteract("touch_coral", CoralKey, inCombatAllowed: false, requiresYesNo: true)
                .AddBoss<D011ChopperModule>(
                    "boss_1_chopper",
                    primaryDataId: 1204u,
                    arenaBounds: SdkArenaBounds.Circle(new Vector2(-42f, -310f), 14f),
                    engagePos: new Vector3(-42f, 0f, -300f),
                    waitForNpcParty: true,
                    followNpcOracleWeight: 0.55f)
                .AddBranchGate(
                    "gate_shortcut",
                    "shortcut_check",
                    (in _, bb) => bb.GetFlag(ShortcutReadyFlag),
                    trueTargetNodeId: "shortcut_jump",
                    falseTargetNodeId: "pull_2_walk")
                .AddTransition("shortcut_jump", TransitionKind.Shortcut, new Vector3(-42f, 0f, -315f), interactDataId: 2000700u, expectedTargetPos: new Vector3(100f, 0f, -450f))
                .AddPull("pull_2_walk", new Vector3(40f, 0f, -380f), PullPolicy.SinglePack);
        }

        public override void OnFrame(
            in DungeonFlowWorldView world,
            DungeonFlowBlackboard blackboard,
            IDungeonFlowCommandSink commands)
        {
            if (string.Equals(world.CurrentNodeId, "touch_coral", StringComparison.Ordinal))
            {
                var targetDataId = (uint)blackboard.GetInt64(CoralKey);
                if (targetDataId != 0u)
                    commands.InteractByDataId(targetDataId, requiresYesNo: true);
            }
        }
    }

    private static EncounterActor MakeActor(
        ulong id,
        uint dataId,
        Vector2 posXZ,
        bool isPlayer = false,
        bool isHostile = false,
        JobRole role = JobRole.None,
        int partySlot = -1,
        bool isNpcBuddy = false,
        ulong targetId = 0UL) =>
        new()
        {
            EntityId = id,
            DataId = dataId,
            Category = isHostile ? CombatEntityCategory.Hostile : CombatEntityCategory.PartyMember,
            PositionYalms = new Vector3(posXZ.X, 0f, posXZ.Y),
            HitboxRadius = 0.5f,
            IsTargetable = true,
            IsHostile = isHostile,
            IsPlayer = isPlayer,
            IsNpcBuddy = isNpcBuddy,
            Role = role,
            PartySlot = partySlot,
            TargetId = targetId
        };

    // ─────────────────────────── 1. 跨阶段黑板 + UCOB 顺时针拘束器 ───────────────────────────

    [Fact]
    public void Blackboard_PersistsNeurolinksAcrossPhases_AndSortsClockwiseRelativeToBahamut()
    {
        var module = new UcobCrossPhaseModule();
        var sink = new RecordingMechanicSink();
        var player = MakeActor(1UL, 0u, new Vector2(0f, 5f), isPlayer: true, role: JobRole.Tank, partySlot: 0);
        var party = new[] { player };

        // P1 启动并生成 3 个拘束器（分别在 南(0,+8)、东北(+7,-7)、西北(-7,-7)）。
        var p1World = new EncounterWorldView
        {
            NowSec = 10f,
            DeltaSec = 0.016f,
            TerritoryId = 733u,
            PhaseId = "P1_Twintania",
            Player = player,
            PlayerSlot = 0,
            Party = party,
            Blackboard = module.Blackboard
        };
        module.Update(in p1World);
        Assert.Equal("P1_Twintania", module.CurrentPhaseId);
        Assert.NotNull(module.FindComponent<PhaseLocalDummyComponent>());
        Assert.NotNull(module.FindComponent<PersistentObjectTracker>());

        var nlSouth = MakeActor(101UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(0f, 8f));
        var nlNorthWest = MakeActor(102UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(-7f, -7f));
        var nlNorthEast = MakeActor(103UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(7f, -7f));
        module.DispatchActorCreated(in nlSouth, 20f);
        module.DispatchActorCreated(in nlNorthWest, 40f);
        module.DispatchActorCreated(in nlNorthEast, 60f);

        // 写入奈尔台词序列与位掩码/标量。
        module.Blackboard.PushSequenceByte(0, 1);
        module.Blackboard.PushSequenceByte(0, 3);
        module.Blackboard.PushSequenceByte(0, 2);
        module.Blackboard.SetBitMask("fire_tether", PartyBitMask.FromSlot(0).With(3));
        module.Blackboard.SetInt64("trio_index", 2L);
        module.Blackboard.SetFloat("bahamut_facing", 1.57f);
        module.Blackboard.SetVector2("safe_anchor", new Vector2(12f, -4f));
        module.Blackboard.SetEntityId("nael_id", 999UL);

        // 转阶段 P1 -> P2（通过 CastStart + Timeout），再转 P2 -> P3（通过 CastCounter ComponentCondition）。
        var p1LocalComp = module.FindComponent<PhaseLocalDummyComponent>()!;
        module.StateMachine.ForcePhase("P2_Nael", module, 100f);
        Assert.Equal("P2_Nael", module.CurrentPhaseId);
        Assert.True(p1LocalComp.Deactivated);
        Assert.Null(module.FindComponent<PhaseLocalDummyComponent>());
        Assert.NotNull(module.FindComponent<PersistentObjectTracker>());

        // P2 中触发 CastCounter 满足 ComponentCondition 切到 P3。
        var nael = MakeActor(999UL, 7950u, Vector2.Zero, isHostile: true);
        var p2Cast = new ActorCastInfo { ActionId = UcobCrossPhaseModule.P2CastActionId, StartSec = 102f, EndSec = 105f };
        var p2CastBoss = new EncounterActor
        {
            EntityId = nael.EntityId,
            DataId = nael.DataId,
            IsHostile = true,
            IsCasting = true,
            CastActionId = UcobCrossPhaseModule.P2CastActionId
        };
        var p2WorldCast = new EncounterWorldView
        {
            NowSec = 103f,
            PhaseId = module.CurrentPhaseId,
            Player = player,
            PlayerSlot = 0,
            PrimaryBoss = p2CastBoss,
            HasPrimaryBoss = true,
            Party = party,
            Blackboard = module.Blackboard
        };
        module.Update(in p2WorldCast);
        module.DispatchEventCast(in nael, in p2Cast, 105f);
        var p2WorldAfter = new EncounterWorldView
        {
            NowSec = 106f,
            PhaseId = module.CurrentPhaseId,
            Player = player,
            PlayerSlot = 0,
            Party = party,
            Blackboard = module.Blackboard
        };
        module.Update(in p2WorldAfter);

        Assert.Equal("P3_Bahamut", module.CurrentPhaseId);
        var tracker = module.FindComponent<PersistentObjectTracker>();
        Assert.NotNull(tracker);
        Assert.Equal(2, tracker.PhaseChangeCount);

        // 在 P3 读取 P1 拘束器，假设巴哈刷新在正北 (0, -20)，相对巴哈方向为 (0, -1)：
        // 顺时针顺序应为：东北 (7,-7, 45°) -> 正南 (0,+8, 180°) -> 西北 (-7,-7, 315°)！
        var neurolinks = default(SpatialMarkerBuffer8);
        var count = module.Blackboard.GetSpatialsByTag(UcobCrossPhaseModule.NeurolinkTag, neurolinks);
        Assert.Equal(3, count);

        Span<PersistedSpatialMarker> slice = neurolinks;
        slice = slice.Slice(0, count);
        EncounterBlackboard.SortClockwiseAround(Vector2.Zero, new Vector2(0f, -1f), slice);
        Assert.Equal(103UL, slice[0].EntityId); // OT: 东北
        Assert.Equal(101UL, slice[1].EntityId); // Party: 正南
        Assert.Equal(102UL, slice[2].EntityId); // MT: 西北
        Assert.Equal("NL-1", module.Blackboard.TryGetSpatialByEntity(101UL, out var nl1) ? nl1.RadarLabel : string.Empty);

        // 若巴哈刷新在正东 (+20, 0)，相对巴哈方向为 (+1, 0)：
        // 顺时针顺序应为：正南 (0,+8, 90°) -> 西北 (-7,-7, 225°) -> 东北 (7,-7, 315°)！
        EncounterBlackboard.SortClockwiseAround(Vector2.Zero, new Vector2(1f, 0f), slice);
        Assert.Equal(101UL, slice[0].EntityId);
        Assert.Equal(102UL, slice[1].EntityId);
        Assert.Equal(103UL, slice[2].EntityId);

        // Emit 自动将 3 个 ExposeToRadar 地标推送至 2D 雷达。
        module.Emit(in p2WorldAfter, sink);
        Assert.Equal(3, sink.RadarMarkerCount);
        Assert.True(sink.HasArenaBounds);
        Assert.Equal(20f, sink.ArenaBounds.HalfWidthOrRadius);

        // 校验序列与标量在 P3 完整保留。
        Assert.True(module.Blackboard.TryPopSequenceByte(0, out var firstSeq));
        Assert.Equal((byte)1, firstSeq);
        Assert.Equal(2, module.Blackboard.GetSequenceLength(0));
        Assert.True(module.Blackboard.GetBitMask("fire_tether").Has(3));
        Assert.Equal(2L, module.Blackboard.GetInt64("trio_index"));
        Assert.Equal(1.57f, module.Blackboard.GetFloat("bahamut_facing"));
        Assert.Equal(new Vector2(12f, -4f), module.Blackboard.GetVector2("safe_anchor"));
        Assert.Equal(999UL, module.Blackboard.GetEntityId("nael_id"));

        // ResetRun 清空黑板并重新初始化初始常驻组件。
        module.ResetRun();
        Assert.Equal(0, module.Blackboard.SpatialCount);
        Assert.Equal(0, module.Blackboard.GetSequenceLength(0));
        Assert.Equal(0L, module.Blackboard.GetInt64("trio_index"));
        Assert.NotNull(module.FindComponent<PersistentObjectTracker>());
    }

    // ─────────────────────────── 2. 全部 39+ 标准机制组件覆盖测试 ───────────────────────────

    [Fact]
    public void AoeComponents_AllThirteenEmitExpectedHazardsGoalsAndHints()
    {
        var mod = new TestEncounterModule();
        var sink = new RecordingMechanicSink();
        var player = MakeActor(1UL, 0u, new Vector2(0f, 10f), isPlayer: true, partySlot: 0);
        var boss = MakeActor(10UL, 500u, Vector2.Zero, isHostile: true);
        var pillar = MakeActor(20UL, 777u, new Vector2(0f, 5f));
        var party = new[] { player };
        var actors = new[] { boss, pillar };

        var stdAoe = mod.ActivateComponent(new StandardCastAoe(mod, 1001u, SdkHazardShape.Circle, 6f));
        var selfAoe = mod.ActivateComponent(new SelfTargetedAoe(mod, 1002u, SdkHazardShape.Donut, 15f, 5f));
        var locAoe = mod.ActivateComponent(new LocationTargetedAoe(mod, 1003u, 4f));
        var genericAoe = mod.ActivateComponent(new GenericAoes(mod, 1004u));
        var voidzone = mod.ActivateComponent(new Voidzone(mod, 5f, entityDataId: 888u, dropActionId: 1005u));
        var concentric = mod.ActivateComponent(new ConcentricAoes(mod,
        [
            new ConcentricRingStep { Shape = SdkHazardShape.Circle, OuterRadiusYalms = 6f, DelaySec = 2f, ActionId = 1006u },
            new ConcentricRingStep { Shape = SdkHazardShape.Donut, InnerRadiusYalms = 6f, OuterRadiusYalms = 16f, DelaySec = 4f, ActionId = 1007u }
        ], triggerActionId: 1006u));
        var exaflare = mod.ActivateComponent(new Exaflare(mod, 4f, firstActionId: 1008u, moveActionId: 1009u));
        var rotating = mod.ActivateComponent(new RotatingAoe(mod, SdkHazardShape.Cone, 20f, MathF.PI / 6f, watchedActionId: 1010u));
        var chasing = mod.ActivateComponent(new ChasingAoes(mod, 3.5f, 4f, 1.0f, actionId: 1011u, iconId: 90u));
        var los = mod.ActivateComponent(new LineOfSightAoe(mod, 1012u, 40f, blockerDataId: 777u));
        var twister = mod.ActivateComponent(new Twister(mod, 1013u, 2f, 5f));
        var counter = mod.ActivateComponent(new CastCounter(mod, 1014u));
        var castHint = mod.ActivateComponent(new CastHint(mod, 1015u, SdkCombatHintKind.Interrupt, "interrupt_boss", 5, submitInterruptTarget: true));

        // 触发全部 13 类组件事件。
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1001u, EndSec = 15f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1002u, EndSec = 15f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1003u, LocationXZ = new Vector2(4f, 4f), EndSec = 15f }, 10f);
        genericAoe.AddAoe(new AoeInstance { Id = 1004u, Shape = SdkHazardShape.Cross, OriginXZ = Vector2.Zero, Param1 = 15f, Param2 = 3f, StartSec = 10f, ActivationSec = 15f });
        var puddle = MakeActor(21UL, 888u, new Vector2(-6f, 0f));
        mod.DispatchActorCreated(in puddle, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1006u, EndSec = 12f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1008u, RotationRad = 0f, EndSec = 14f }, 10f);
        rotating.AddSequence(Vector2.Zero, 0f, MathF.PI / 4f, 13f, 1.5f, 4);
        mod.DispatchEventIcon(in player, 90u, player.EntityId, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1012u, EndSec = 15f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1013u, EndSec = 12f }, 10f);
        mod.DispatchCastFinished(in boss, new ActorCastInfo { ActionId = 1013u, EndSec = 12f }, 12f);
        mod.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 1014u }, 12f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 1015u, EndSec = 15f, IsInterruptible = true }, 10f);

        var world = new EncounterWorldView
        {
            NowSec = 12.1f,
            Player = player,
            PlayerSlot = 0,
            PrimaryBoss = boss,
            HasPrimaryBoss = true,
            Party = party,
            Actors = actors,
            Blackboard = mod.Blackboard
        };
        mod.Update(in world);
        mod.Emit(in world, sink);

        Assert.Equal(1, stdAoe.ActiveCount);
        Assert.Equal(1, selfAoe.ActiveCount);
        Assert.Equal(1, locAoe.ActiveCount);
        Assert.Equal(1, voidzone.ZoneCount);
        Assert.True(concentric.IsRunning);
        Assert.Equal(1, exaflare.ActiveLineCount);
        Assert.Equal(1, rotating.ActiveSequenceCount);
        Assert.Equal(1, chasing.ActiveChaserCount);
        Assert.True(los.IsActiveCast);
        Assert.Equal(1, twister.TwisterCount);
        Assert.Equal(1, counter.NumCasts);
        Assert.True(castHint.IsCasting);

        Assert.True(sink.HazardCount >= 12);
        Assert.True(sink.TrailingWaveCount >= 2);
        Assert.True(sink.GoalCount >= 1); // LineOfSight hide anchor
        Assert.True(sink.CombatHintCount >= 1);
        Assert.True(sink.PriorityTargetCount >= 1);
    }

    [Fact]
    public void CooperativeAndTetherComponents_AllSixteenEmitExpectedSignals()
    {
        var mod = new TestEncounterModule();
        var sink = new RecordingMechanicSink();
        var mt = MakeActor(1UL, 0u, new Vector2(0f, -5f), isPlayer: true, role: JobRole.Tank, partySlot: 0);
        var st = MakeActor(2UL, 0u, new Vector2(4f, -5f), role: JobRole.Tank, partySlot: 1);
        var h1 = MakeActor(3UL, 0u, new Vector2(-6f, 6f), role: JobRole.Healer, partySlot: 2);
        var d1 = MakeActor(4UL, 0u, new Vector2(6f, 6f), role: JobRole.MeleeDps, partySlot: 3);
        var boss = MakeActor(10UL, 500u, Vector2.Zero, isHostile: true, targetId: st.EntityId);
        var party = new[] { mt, st, h1, d1 };
        var actors = new[] { boss };

        mod.ActivateComponent(new BaitAway(mod, SdkHazardShape.Circle, 5f, iconId: 201u));
        mod.ActivateComponent(new Cleave(mod, 2001u, SdkHazardShape.Cone, 15f, MathF.PI / 4f));
        mod.ActivateComponent(new Protean(mod, 2002u, 20f, MathF.PI / 8f));
        var stackGeneric = mod.ActivateComponent(new StackSpreadGeneric(mod));
        mod.ActivateComponent(new StackWithCastTargets(mod, 2003u, 6f));
        mod.ActivateComponent(new SpreadFromCastTargets(mod, 2004u, 5f));
        mod.ActivateComponent(new StackWithIcon(mod, 202u, 2005u, 6f));
        mod.ActivateComponent(new SpreadFromIcon(mod, 203u, 2006u, 5f));
        var strictStack = mod.ActivateComponent(new StrictStackSpread(mod));
        var stackTogether = mod.ActivateComponent(new StackTogether(mod, 204u, 3f));
        mod.ActivateComponent(new SharedTankbuster(mod, 2007u, 5f));
        mod.ActivateComponent(new WildCharge(mod, 2008u, 3f));
        var towers = mod.ActivateComponent(new Towers(mod, 2009u, 3f));
        mod.ActivateComponent(new Tethers(mod, 55u, minStretchDistanceYalms: 18f));
        mod.ActivateComponent(new Chains(mod, 56u, breakDistanceYalms: 22f));
        var tankSwap = mod.ActivateComponent(new TankSwap(mod, tankbusterActionId: 2010u, vulnStatusId: 901u, minVulnStacks: 2));

        // 触发全部 16 类协同组件事件。
        mod.DispatchEventIcon(in d1, 201u, d1.EntityId, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2001u, EndSec = 14f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2002u, EndSec = 14f }, 10f);
        stackGeneric.AddSpread(new SpreadInstance { TargetEntityId = h1.EntityId, RadiusYalms = 5f, ActivationSec = 15f });
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2003u, TargetEntityId = h1.EntityId, EndSec = 15f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2004u, TargetEntityId = d1.EntityId, EndSec = 15f }, 10f);
        mod.DispatchEventIcon(in h1, 202u, h1.EntityId, 10f);
        mod.DispatchEventIcon(in d1, 203u, d1.EntityId, 10f);
        strictStack.AddStack(new StackInstance { TargetEntityId = h1.EntityId, RadiusYalms = 5f, MinStackSize = 2, MaxStackSize = 4, ActivationSec = 15f });
        stackTogether.SetPair(mt.EntityId, st.EntityId, 15f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2007u, TargetEntityId = st.EntityId, EndSec = 15f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 2008u, TargetEntityId = h1.EntityId, EndSec = 15f }, 10f);
        towers.AddTower(new TowerSpec { PosXZ = new Vector2(-10f, 0f), RadiusYalms = 3f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 16f });
        mod.DispatchTethered(in mt, new ActorTetherEvent { TargetEntityId = boss.EntityId, TetherId = 55u }, 10f);
        mod.DispatchTethered(in mt, new ActorTetherEvent { TargetEntityId = d1.EntityId, TetherId = 56u }, 10f);
        mod.DispatchStatusGain(in st, new ActorStatusEvent { StatusId = 901u, Stacks = 2, RemainingSec = 20f }, 10f);

        var world = new EncounterWorldView
        {
            NowSec = 11f,
            Player = mt,
            PlayerSlot = 0,
            PrimaryBoss = boss,
            HasPrimaryBoss = true,
            Party = party,
            Actors = actors,
            Blackboard = mod.Blackboard
        };
        mod.Update(in world);
        mod.Emit(in world, sink);

        Assert.True(tankSwap.SwapRequired);
        Assert.True(sink.HazardCount >= 5);
        Assert.True(sink.GoalCount >= 4);
        Assert.True(sink.SlotAssignmentCount >= 3); // Protean + StrictStackSpread + Towers
        Assert.True(sink.CoupledBandCount >= 3); // StackTogether + Tethers + Chains
        Assert.True(sink.DebuffWaveCount >= 2);
        Assert.True(sink.RadarMarkerCount >= 2); // Tether + Chain links
        Assert.True(sink.CombatHintCount >= 2); // SharedTankbuster Mitigation + TankSwap
    }

    [Fact]
    public void KinematicsAndCombatComponents_AllElevenEmitExpectedOverridesAndHints()
    {
        var mod = new TestEncounterModule();
        var sink = new RecordingMechanicSink();
        var player = MakeActor(1UL, 0u, new Vector2(0f, 5f), isPlayer: true, partySlot: 0);
        var boss = MakeActor(10UL, 500u, Vector2.Zero, isHostile: true);
        var add = MakeActor(11UL, 501u, new Vector2(8f, 0f), isHostile: true);
        var party = new[] { player };
        var actors = new[] { boss, add };

        mod.ActivateComponent(new Knockback(mod, 3001u, 15f, isRadial: true, ignoreImmunity: false));
        mod.ActivateComponent(new ForcedMarch(mod, forwardStatusId: 3101u, marchDistanceYalms: 10f));
        mod.ActivateComponent(new Gaze(mod, 3002u));
        mod.ActivateComponent(new StayMove(mod, pyreticStatusId: 3102u, freezingStatusId: 3103u, accelerationStatusId: 3104u));
        mod.ActivateComponent(new ThinIce(mod, 3105u, 8f));
        mod.ActivateComponent(new TemporaryMisdirection(mod, 3106u));
        mod.ActivateComponent(new DirectionalParry(mod, 3107u));
        mod.ActivateComponent(new AddsPriority(mod, 501u, 95));
        mod.ActivateComponent(new CleansableDebuff(mod, 3108u));
        mod.ActivateComponent(new DispelHint(mod, 3109u));
        mod.ActivateComponent(new UnavoidableDamage(mod, 3003u, severity: 5));

        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 3001u, EndSec = 15f }, 10f);
        mod.DispatchStatusGain(in player, new ActorStatusEvent { StatusId = 3101u, RemainingSec = 5f }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 3002u, EndSec = 15f }, 10f);
        mod.DispatchStatusGain(in player, new ActorStatusEvent { StatusId = 3102u, RemainingSec = 4f }, 10f);
        mod.DispatchStatusGain(in player, new ActorStatusEvent { StatusId = 3105u, RemainingSec = 6f }, 10f);
        mod.DispatchStatusGain(in player, new ActorStatusEvent { StatusId = 3106u, RemainingSec = 6f }, 10f);
        mod.DispatchStatusGain(in boss, new ActorStatusEvent { StatusId = 3107u, RemainingSec = 8f, ExtraParam = 1 }, 10f);
        mod.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 3003u, EndSec = 15f }, 10f);

        var statuses = new[]
        {
            new EncounterStatus { TargetEntityId = player.EntityId, StatusId = 3108u, RemainingSec = 12f, CanDispel = true },
            new EncounterStatus { TargetEntityId = boss.EntityId, StatusId = 3109u, RemainingSec = 15f }
        };

        var world = new EncounterWorldView
        {
            NowSec = 11f,
            Player = player,
            PlayerSlot = 0,
            PrimaryBoss = boss,
            HasPrimaryBoss = true,
            Party = party,
            Actors = actors,
            Statuses = statuses,
            Blackboard = mod.Blackboard
        };
        mod.Emit(in world, sink);

        // 6 个运动学覆写：Knockback + ForcedMarch + Gaze + StayMove(Pyretic) + ThinIce + Misdirection。
        Assert.Equal(6, sink.KinematicsCount);
        // 4 个战斗提示：DirectionalParry + Cleanse + Dispel + Raidwide。
        Assert.Equal(4, sink.CombatHintCount);
        // 2 个优先目标：AddsPriority(501) + DispelHint(boss)。
        Assert.Equal(2, sink.PriorityTargetCount);
        Assert.Equal(1, sink.DebuffWaveCount);

        // 当玩家持有防击退免疫（1209 亲疏自行）且覆盖击退时刻时，Knockback 不再提交击退覆写。
        sink.Clear();
        var immuneStatuses = new[]
        {
            new EncounterStatus { TargetEntityId = player.EntityId, StatusId = 1209u, RemainingSec = 6f }
        };
        var immuneWorld = new EncounterWorldView
        {
            NowSec = 11f,
            Player = player,
            PlayerSlot = 0,
            PrimaryBoss = boss,
            HasPrimaryBoss = true,
            Party = party,
            Actors = actors,
            Statuses = immuneStatuses,
            Blackboard = mod.Blackboard
        };
        mod.Emit(in immuneWorld, sink);
        Assert.Equal(5, sink.KinematicsCount);
    }

    // ─────────────────────────── 3. 流式 C# NPC 副本流程 SDK（溶洞动态珊瑚 + 职能矩阵 + BranchGate） ───────────────────────────

    [Fact]
    public void DungeonFlowModule_SastashaDynamicCoralRoleMatrixAndBranchGate_WorkEndToEnd()
    {
        var flowModule = new SastashaFlowModule();
        var graph = flowModule.GetGraph();
        var blackboard = new DungeonFlowBlackboard();
        var commands = new RecordingFlowCommandSink();

        Assert.Equal(7, graph.NodeCount);
        Assert.Equal("pull_1", graph.EntryNode?.NodeId);

        // 校验强类型 Boss 节点引用 D011ChopperModule。
        var bossNode = Assert.IsType<BossNode>(graph.FindNode("boss_1_chopper"));
        Assert.Equal(typeof(D011ChopperModule), bossNode.BossModuleType);
        Assert.Equal(1204u, bossNode.PrimaryDataId);
        Assert.Equal("gate_shortcut", bossNode.NextNodeId);

        // 校验 T/H/M/R/C 职能行为矩阵（Tank 使用本副本覆盖，其余使用标准默认值）。
        var tankProfile = graph.GetRoleProfile(NpcRoleCategory.Tank);
        var healerProfile = graph.GetRoleProfile(NpcRoleCategory.Healer);
        var casterProfile = graph.GetRoleProfile(NpcRoleCategory.Caster);
        Assert.Equal(PullPolicy.WallToWall, tankProfile.PreferredPullPolicy);
        Assert.Equal(22f, tankProfile.MaxNpcHealerDistanceYalms);
        Assert.False(tankProfile.DragAggroToNpcTank);
        Assert.Equal(PullPolicy.NpcTankLead, healerProfile.PreferredPullPolicy);
        Assert.True(healerProfile.DragAggroToNpcTank);
        Assert.False(casterProfile.UseSprintBetweenPulls);

        // 模拟阅读线索后写入蓝珊瑚 DataId -> 动态交互节点正确解析并发出交互指令。
        blackboard.SetInt64(SastashaFlowModule.CoralKey, SastashaFlowModule.BlueCoralDataId);
        var coralNode = Assert.IsType<InteractNode>(graph.FindNode("touch_coral"));
        Assert.Equal(SastashaFlowModule.BlueCoralDataId, coralNode.ResolveDataId(blackboard));

        var player = MakeActor(1UL, 0u, new Vector2(-25f, -140f), isPlayer: true, role: JobRole.MeleeDps, partySlot: 0);
        var flowWorld = new DungeonFlowWorldView
        {
            NowSec = 35f,
            TerritoryId = 1036u,
            CurrentNodeId = "touch_coral",
            Player = player,
            PlayerRole = NpcRoleCategory.Melee
        };
        flowModule.OnFrame(in flowWorld, blackboard, commands);
        Assert.Equal(1, commands.Count);
        Assert.Equal(DungeonFlowCommandKind.InteractDataId, commands.Commands[0].Kind);
        Assert.Equal(SastashaFlowModule.BlueCoralDataId, commands.Commands[0].TargetDataId);
        Assert.True(commands.Commands[0].Flag);

        // 校验 BranchGate 条件跳转。
        var gate = Assert.IsType<BranchGateNode>(graph.FindNode("gate_shortcut"));
        Assert.Equal("pull_2_walk", gate.EvaluateNextNodeId(in flowWorld, blackboard));
        blackboard.SetFlag(SastashaFlowModule.ShortcutReadyFlag, true);
        Assert.Equal("shortcut_jump", gate.EvaluateNextNodeId(in flowWorld, blackboard));
    }

    // ─────────────────────────── 4. Pack 索引确定性序列化与元数据 ───────────────────────────

    [Fact]
    public void TrustPackIndex_DeterministicJsonRoundTrip_AndAttributesMatch()
    {
        var encAttr = (EncounterModuleAttribute?)Attribute.GetCustomAttribute(typeof(D011ChopperModule), typeof(EncounterModuleAttribute));
        var flowAttr = (DungeonFlowAttribute?)Attribute.GetCustomAttribute(typeof(SastashaFlowModule), typeof(DungeonFlowAttribute));
        Assert.NotNull(encAttr);
        Assert.NotNull(flowAttr);
        Assert.Equal("d011_chopper", encAttr.ModuleKey);
        Assert.Equal("d011_sastasha", flowAttr.DutyKey);

        var index = new TrustPackIndex
        {
            SchemaVersion = 1,
            GeneratedAtUtc = "2026-12-22T06:00:00Z",
            Packs =
            [
                new TrustPackEntry
                {
                    PackId = "trust-arr-dungeons",
                    AssemblyName = "AEAssist4.TrustPack.Arr.dll",
                    Version = "1.0.0",
                    ContentCategory = "Dungeon",
                    Sha256 = "abcdef0123456789",
                    Encounters =
                    [
                        new TrustEncounterIndexEntry
                        {
                            ModuleKey = encAttr.ModuleKey,
                            TypeFullName = typeof(D011ChopperModule).FullName!,
                            TerritoryId = encAttr.TerritoryId,
                            PrimaryDataId = encAttr.PrimaryDataId,
                            Category = encAttr.Category
                        }
                    ],
                    Flows =
                    [
                        new TrustFlowIndexEntry
                        {
                            DutyKey = flowAttr.DutyKey,
                            TypeFullName = typeof(SastashaFlowModule).FullName!,
                            TerritoryId = flowAttr.TerritoryId,
                            ContentFinderConditionId = flowAttr.ContentFinderConditionId,
                            MinLevel = flowAttr.MinLevel,
                            MaxLevel = flowAttr.MaxLevel,
                            SupportsTrust = flowAttr.SupportsTrust,
                            SupportsDutySupport = flowAttr.SupportsDutySupport
                        }
                    ]
                }
            ]
        };

        var json1 = index.ToDeterministicJson(indented: true);
        var json2 = index.ToDeterministicJson(indented: true);
        Assert.Equal(json1, json2);

        var parsed = TrustPackIndex.FromJson(json1);
        Assert.NotNull(parsed);
        Assert.Single(parsed.Packs);
        Assert.Single(parsed.Packs[0].Encounters);
        Assert.Single(parsed.Packs[0].Flows);
        Assert.Equal("d011_chopper", parsed.Packs[0].Encounters[0].ModuleKey);
        Assert.Equal("d011_sastasha", parsed.Packs[0].Flows[0].DutyKey);
    }

    // ─────────────────────────── 5. 稳态热路径严格 0 B 堆分配断言 ───────────────────────────

    [Fact]
    public void SteadyStateHotPath_UpdateEmitBlackboardAndFlow_AllocatesZeroBytes()
    {
        var mod = new UcobCrossPhaseModule();
        var sink = new RecordingMechanicSink();
        var flowModule = new SastashaFlowModule();
        var flowGraph = flowModule.GetGraph();
        var flowBlackboard = new DungeonFlowBlackboard();
        var flowCommands = new RecordingFlowCommandSink();

        mod.ActivateComponent(new StandardCastAoe(mod, 9001u, SdkHazardShape.Circle, 6f));
        mod.ActivateComponent(new Exaflare(mod, 4f, firstActionId: 9002u));
        mod.ActivateComponent(new Towers(mod, 9003u, 3f));
        mod.ActivateComponent(new Knockback(mod, 9004u, 12f));
        mod.ActivateComponent(new AddsPriority(mod, 700u, 80));

        var player = MakeActor(1UL, 0u, new Vector2(0f, 5f), isPlayer: true, role: JobRole.Tank, partySlot: 0);
        var boss = MakeActor(10UL, 500u, Vector2.Zero, isHostile: true);
        var add = MakeActor(11UL, 700u, new Vector2(5f, 0f), isHostile: true);
        var party = new[] { player };
        var actors = new[] { boss, add };
        var statuses = Array.Empty<EncounterStatus>();

        // 预热（完成 JIT 与初始状态机进入）。
        var nl1 = MakeActor(101UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(0f, 8f));
        var nl2 = MakeActor(102UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(-7f, -7f));
        var nl3 = MakeActor(103UL, UcobCrossPhaseModule.NeurolinkDataId, new Vector2(7f, -7f));
        mod.DispatchActorCreated(in nl1, 1f);
        mod.DispatchActorCreated(in nl2, 2f);
        mod.DispatchActorCreated(in nl3, 3f);
        mod.StateMachine.ForcePhase("P3_Bahamut", mod, 5f);
        flowBlackboard.SetInt64(SastashaFlowModule.CoralKey, SastashaFlowModule.RedCoralDataId);
        var nlTagHash = SdkMath.Fnv1a64(UcobCrossPhaseModule.NeurolinkTag);
        var coralKeyHash = SdkMath.Fnv1a64(SastashaFlowModule.CoralKey);
        var gate = (BranchGateNode)flowGraph.FindNode("gate_shortcut")!;
        var castInfo = new ActorCastInfo { ActionId = 9001u, StartSec = 10f, EndSec = 14f };

        void RunOneFrame(float nowSec)
        {
            sink.Clear();
            flowCommands.Clear();

            var world = new EncounterWorldView
            {
                NowSec = nowSec,
                DeltaSec = 0.016f,
                TerritoryId = 733u,
                PhaseId = mod.CurrentPhaseId,
                Player = player,
                PlayerSlot = 0,
                PrimaryBoss = boss,
                HasPrimaryBoss = true,
                Party = party,
                Actors = actors,
                Statuses = statuses,
                Arena = mod.CurrentBounds,
                Blackboard = mod.Blackboard
            };

            mod.DispatchCastStarted(in boss, in castInfo, nowSec);
            mod.Update(in world);
            mod.Emit(in world, sink);
            mod.DispatchCastFinished(in boss, in castInfo, nowSec);

            var spatialBuf = default(SpatialMarkerBuffer8);
            var n = mod.Blackboard.GetSpatialsByTag(nlTagHash, spatialBuf);
            Span<PersistedSpatialMarker> spatialSpan = spatialBuf;
            EncounterBlackboard.SortClockwiseAround(Vector2.Zero, new Vector2(0f, -1f), spatialSpan.Slice(0, n));

            var flowWorld = new DungeonFlowWorldView
            {
                NowSec = nowSec,
                TerritoryId = 1036u,
                CurrentNodeId = "touch_coral",
                Player = player,
                PlayerRole = NpcRoleCategory.Tank,
                Party = party,
                NearbyActors = actors
            };
            flowModule.OnFrame(in flowWorld, flowBlackboard, flowCommands);
            _ = flowBlackboard.TryGetInt64(coralKeyHash, out _);
            _ = gate.EvaluateNextNodeId(in flowWorld, flowBlackboard);
        }

        // 预热多次确保 JIT 完全稳定。
        for (var i = 0; i < 8; i++)
            RunOneFrame(10f + (i * 0.05f));

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 60; i++)
            RunOneFrame(20f + (i * 0.05f));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        Assert.Equal(0L, allocated);
    }
}
