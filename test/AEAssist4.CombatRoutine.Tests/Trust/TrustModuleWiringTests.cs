using System.Numerics;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 Wave 2B：亲信战友模块全量 DI 装配与单实例转发、<see cref="UpdatePriorities"/> 升序不复用空槽、
/// <see cref="Configuration"/> 嵌套规范化与持久化往返、<c>/ae trust</c> 命令、
/// <see cref="TrustCombatCoordinator"/> 帧闭环（<see cref="TrustWorldHintsChannel"/> + <see cref="RadarSnapshotDoubleBuffer"/> + 微观请求与零分配），
/// 以及 <see cref="TrustFrameUpdater"/> 宏观驱动与 PvP 静默保护。
/// </summary>
public sealed class TrustModuleWiringTests
{
    [Fact]
    public void ServiceRegistrarWiresAllTrustServicesAcyclicallyWithSingleCoordinatorInstance()
    {
        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);

        using var provider = services.BuildServiceProvider();

        var coordinator = provider.GetRequiredService<TrustCombatCoordinator>();
        var frameConsumer = provider.GetRequiredService<ITrustCombatFrameConsumer>();
        var radarSource = provider.GetRequiredService<ITrustRadarStateSource>();
        var hintsProvider = provider.GetRequiredService<IWorldHintsProvider>();
        var hintsChannel = provider.GetRequiredService<TrustWorldHintsChannel>();
        var frameUpdater = provider.GetRequiredService<TrustFrameUpdater>();
        var dutyCycle = provider.GetRequiredService<DutyCycleOrchestrator>();
        var flowEngine = provider.GetRequiredService<DungeonFlowEngine>();
        var arbiter = provider.GetRequiredService<MovementArbiter>();
        var sampler = provider.GetRequiredService<RollingPatchSampler>();
        var catalog = provider.GetRequiredService<BuiltInDungeonCatalog>();
        var migrator = provider.GetRequiredService<LegacyTrustConfigMigrator>();
        var combatService = provider.GetRequiredService<CombatRoutineService>();
        var hostCommands = provider.GetRequiredService<HostCommandService>();

        // v2 绝本编排、攻略流派、8 人 CSP、63s 预留、脚本桥接与双轨异步求解引擎必须全部无环解析。
        var sprintAdvisor = provider.GetRequiredService<TimelineSprintReservationAdvisor>();
        var strategyCatalog = provider.GetRequiredService<StrategyProfileCatalog>();
        var graphBuilder = provider.GetRequiredService<ChoreographyGraphBuilder>();
        var slotSolver = provider.GetRequiredService<CombinatorialSlotSolver>();
        var scriptBridge = provider.GetRequiredService<TrustTimelineScriptBridge>();
        var pipelineKernel = provider.GetRequiredService<TacticalPipelineKernel>();
        var kernelInterface = provider.GetRequiredService<ITacticalSolveKernel>();
        var asyncHost = provider.GetRequiredService<AsyncTacticalComputeHost>();
        var executorInterface = provider.GetRequiredService<ITacticalComputeExecutor>();
        var realtimeGuard = provider.GetRequiredService<SyncRealtimeGuard>();

        // TrustCombatCoordinator 必须与 ITrustCombatFrameConsumer / ITrustRadarStateSource 严格指向同一单例实例。
        Assert.Same(coordinator, frameConsumer);
        Assert.Same(coordinator, radarSource);
        Assert.Same(pipelineKernel, kernelInterface);
        Assert.Same(asyncHost, executorInterface);

        Assert.IsType<CompositeWorldHintsProvider>(hintsProvider);
        Assert.NotNull(hintsChannel);
        Assert.NotNull(dutyCycle);
        Assert.NotNull(flowEngine);
        Assert.NotNull(arbiter);
        Assert.NotNull(sampler);
        Assert.True(catalog.Count >= 2);
        Assert.NotNull(migrator);
        Assert.NotNull(combatService);
        Assert.NotNull(hostCommands);
        Assert.NotNull(sprintAdvisor);
        Assert.Equal("Game8", strategyCatalog.ActiveProfile.DisplayCode);
        Assert.NotNull(graphBuilder);
        Assert.NotNull(slotSolver);
        Assert.NotNull(scriptBridge);
        Assert.NotNull(realtimeGuard);

        // IFrameworkUpdate 必须包含同一 TrustFrameUpdater 单例，优先级为 10。
        var updates = provider.GetServices<IFrameworkUpdate>().ToArray();
        var trustUpdate = Assert.Single(updates, static u => u is TrustFrameUpdater);
        Assert.Same(frameUpdater, trustUpdate);
        Assert.Equal(UpdatePriorities.TrustFrameUpdate, trustUpdate.Priority);

        // IModule 必须包含 TrustModule 且顺序位于 Automation(175) 与 TargetSelector(200) 之间。
        var modules = provider.GetServices<IModule>().ToArray();
        var trustModule = Assert.Single(modules, static m => m.Info.Id == "trust");
        Assert.Equal("module.trust", trustModule.Info.LocKey);
        Assert.Equal(ModuleOrder.Trust, trustModule.Info.Order);
        Assert.True(ModuleOrder.Automation < ModuleOrder.Trust);
        Assert.True(ModuleOrder.Trust < ModuleOrder.TargetSelector);

        // 2D 战术雷达浮层渲染器已挂载。
        var overlays = provider.GetServices<IUiOverlayRenderer>().ToArray();
        Assert.Contains(overlays, static o => o is TrustRadarOverlayRenderer);
    }

    [Fact]
    public void UpdatePrioritiesAreStrictlyAscendingAndNeverReuseHistoricalEmptySlots()
    {
        int[] ordered =
        [
            UpdatePriorities.SyncContextDrain,
            UpdatePriorities.Timer,
            UpdatePriorities.MemApiActionTracking,
            UpdatePriorities.CombatRoutine,
            UpdatePriorities.ModuleUpdate,
            UpdatePriorities.OverlayLayoutFlush,
            UpdatePriorities.DtrBar,
            UpdatePriorities.WaymarkPeerDiscovery,
            UpdatePriorities.TrustFrameUpdate
        ];

        for (var i = 1; i < ordered.Length; i++)
            Assert.True(ordered[i] > ordered[i - 1], $"Priority at index {i} ({ordered[i]}) must exceed previous ({ordered[i - 1]}).");

        Assert.Equal(10, UpdatePriorities.TrustFrameUpdate);
        Assert.DoesNotContain(2, ordered);
        Assert.DoesNotContain(4, ordered);
    }

    [Fact]
    public void ConfigurationNormalizeRepairsNullTrustAndRoundTripsPersistence()
    {
        using var dir = new TemporaryDirectory();
        var plugin = new MockPluginInterface(null!, dir.Path);

        // 1. 显式写入 null 经 Normalize 必须自动兜底并生成开箱即用刷本方案。
        var broken = new Configuration { Trust = null! };
        broken.Normalize();
        Assert.NotNull(broken.Trust);
        Assert.False(broken.Trust.Enabled);
        Assert.False(broken.Trust.Radar.Enabled);
        Assert.NotEmpty(broken.Trust.RunPlans);

        // 2. 修改并落盘再读回，验证完整往返与越界值归一化。
        broken.Trust.Enabled = true;
        broken.Trust.Radar.Enabled = true;
        broken.Trust.Radar.Orientation = RadarOrientationMode.CameraUp;
        broken.Trust.Radar.ZoomScale = 2.25f;
        broken.Trust.Radar.ShowWorld3DOverlay = false;
        broken.Trust.Coop.SafetyMarginYalms = 0.45f;
        broken.Trust.Coop.SrdAlertLeadSec = 1.4f;
        broken.Trust.Coop.ForceHumanPartyMode = true;
        broken.Trust.AsyncSolverEnabled = false;
        broken.Trust.NetworkLatencyCapMs = 240f; // 超过 150ms 必须在 Normalize 时硬钳制至 150ms。
        broken.Trust.ActiveStrategyProfileId = "wild-unified";
        broken.Trust.AutoSprintEnabled = false;
        broken.Trust.SprintReservationEnabled = false;
        var plan = broken.Trust.GetActiveRunPlan();
        plan.EntryMode = DutyEntryMode.Trust;
        plan.RosterStrategy = TrustRosterStrategy.LowestLevelFirst;
        plan.TargetRunCount = 7;

        broken.Save(plugin);

        var reloaded = Assert.IsType<Configuration>(new MockPluginInterface(null!, dir.Path).GetPluginConfig());
        reloaded.Normalize();

        Assert.True(reloaded.Trust.Enabled);
        Assert.True(reloaded.Trust.Radar.Enabled);
        Assert.Equal(RadarOrientationMode.CameraUp, reloaded.Trust.Radar.Orientation);
        Assert.Equal(2.25f, reloaded.Trust.Radar.ZoomScale);
        Assert.False(reloaded.Trust.Radar.ShowWorld3DOverlay);
        Assert.Equal(0.45f, reloaded.Trust.Coop.SafetyMarginYalms);
        Assert.Equal(1.4f, reloaded.Trust.Coop.SrdAlertLeadSec);
        Assert.True(reloaded.Trust.Coop.ForceHumanPartyMode);
        Assert.False(reloaded.Trust.AsyncSolverEnabled);
        Assert.Equal(150f, reloaded.Trust.NetworkLatencyCapMs);
        Assert.Equal(TrustSettings.StrategyProfileWildUnified, reloaded.Trust.ActiveStrategyProfileId);
        Assert.False(reloaded.Trust.AutoSprintEnabled);
        Assert.False(reloaded.Trust.SprintReservationEnabled);
        Assert.Equal(DutyEntryMode.Trust, reloaded.Trust.GetActiveRunPlan().EntryMode);
        Assert.Equal(TrustRosterStrategy.LowestLevelFirst, reloaded.Trust.GetActiveRunPlan().RosterStrategy);
        Assert.Equal(7, reloaded.Trust.GetActiveRunPlan().TargetRunCount);
    }

    [Fact]
    public void TrustSettingsNormalizeHardClampsNetworkLatencyCapTo150MsAndNormalizesProfiles()
    {
        var defaults = new TrustSettings().Normalize();
        Assert.True(defaults.AsyncSolverEnabled);
        Assert.Equal(150f, defaults.NetworkLatencyCapMs);
        Assert.Equal(TrustSettings.StrategyProfileGame8, defaults.ActiveStrategyProfileId);
        Assert.True(defaults.AutoSprintEnabled);
        Assert.True(defaults.SprintReservationEnabled);

        defaults.NetworkLatencyCapMs = 320f;
        defaults.ActiveStrategyProfileId = "moogle";
        defaults.Normalize();
        Assert.Equal(150f, defaults.NetworkLatencyCapMs);
        Assert.Equal(TrustSettings.StrategyProfileMoogle, defaults.ActiveStrategyProfileId);

        defaults.NetworkLatencyCapMs = -40f;
        defaults.ActiveStrategyProfileId = "na-pf";
        defaults.Normalize();
        Assert.Equal(0f, defaults.NetworkLatencyCapMs);
        Assert.Equal(TrustSettings.StrategyProfileNaPf, defaults.ActiveStrategyProfileId);

        defaults.NetworkLatencyCapMs = float.NaN;
        defaults.ActiveStrategyProfileId = "   ";
        defaults.Normalize();
        Assert.Equal(150f, defaults.NetworkLatencyCapMs);
        Assert.Equal(TrustSettings.StrategyProfileGame8, defaults.ActiveStrategyProfileId);

        defaults.NetworkLatencyCapMs = 95f;
        defaults.Normalize();
        Assert.Equal(95f, defaults.NetworkLatencyCapMs);
    }

    [Fact]
    public void HostCommandServiceTrustSubcommandsControlStateRadarStepAndStatus()
    {
        using var dir = new TemporaryDirectory();
        var chatMessages = new List<string>();
        var chatErrors = new List<string>();
        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var plugin = new MockPluginInterface(null!, dir.Path);

        var chatGui = DispatchProxyStub.Create<IChatGui>((method, args) =>
        {
            if (method.Name == "Print" && args is { Length: > 0 })
                chatMessages.Add(args[0]?.ToString() ?? string.Empty);
            else if (method.Name == "PrintError" && args is { Length: > 0 })
                chatErrors.Add(args[0]?.ToString() ?? string.Empty);
            return null;
        });

        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);
        services.AddSingleton<IDalamudPluginInterface>(plugin);
        services.AddSingleton(chatGui);

        using var provider = services.BuildServiceProvider();
        var config = provider.GetRequiredService<Configuration>();
        var commands = provider.GetRequiredService<HostCommandService>();
        var dutyCycle = provider.GetRequiredService<DutyCycleOrchestrator>();
        var flowEngine = provider.GetRequiredService<DungeonFlowEngine>();
        var radarSource = provider.GetRequiredService<ITrustRadarStateSource>();
        var arbiter = provider.GetRequiredService<MovementArbiter>();

        // 1. /ae trust on
        commands.Dispatch("trust on");
        Assert.True(config.Trust.Enabled);
        Assert.Equal(DutyCycleState.SelectingDuty, dutyCycle.State);
        Assert.NotEmpty(chatMessages);

        // 2. /ae trust radar (toggle on -> explicit off)
        Assert.False(radarSource.IsRadarVisible);
        commands.Dispatch("trust radar");
        Assert.True(config.Trust.Radar.Enabled);
        Assert.True(radarSource.IsRadarVisible);
        commands.Dispatch("trust radar off");
        Assert.False(config.Trust.Radar.Enabled);
        Assert.False(radarSource.IsRadarVisible);

        // 3. /ae trust step <n>
        var sastasha = BuiltInDungeonCatalog.CreateSastashaManifest();
        flowEngine.StartDungeon(sastasha, config.Trust.GetActiveRunPlan(), Vector3.Zero);
        commands.Dispatch("trust step 2");
        Assert.Equal(2, flowEngine.CurrentStepIndex);
        Assert.Equal(DungeonFlowState.AdvancingCheckpoint, flowEngine.State);

        commands.Dispatch("trust step 999");
        Assert.Equal(2, flowEngine.CurrentStepIndex);
        Assert.NotEmpty(chatErrors);

        // 4. /ae trust status
        var beforeCount = chatMessages.Count;
        commands.Dispatch("trust status");
        Assert.Equal(beforeCount + 1, chatMessages.Count);
        Assert.Contains("ON", chatMessages[^1], StringComparison.Ordinal);
        Assert.Contains("2/", chatMessages[^1], StringComparison.Ordinal);

        // 5. /ae trust off
        commands.Dispatch("trust off");
        Assert.False(config.Trust.Enabled);
        Assert.Equal(DutyCycleState.Stopped, dutyCycle.State);
        Assert.Equal(MovementOwner.None, arbiter.Owner);
    }

    [Fact]
    public void TrustCombatCoordinatorClosedLoopPublishesHintsRadarAndMicroMoveWithZeroAllocation()
    {
        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.Radar.Enabled = true;

        var data = new StubActionGeometryData();
        data.RegisterCircle(actionId: 9001u, radiusYalms: 6);

        var channel = new TrustWorldHintsChannel();
        var composite = new CompositeWorldHintsProvider(channel, fallbackProvider: null);
        var sensor = new AutoHazardSensor(data);
        var kinematics = new AllyKinematicsTracker();
        var coopResolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var catalog = new BuiltInDungeonCatalog();
        var patch = new RollingWalkablePatch();
        var radarBuffer = new RadarSnapshotDoubleBuffer();

        var coordinator = new TrustCombatCoordinator(
            config,
            channel,
            sensor,
            kinematics,
            coopResolver,
            solver,
            catalog,
            patch,
            radarBuffer);

        var arena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 18f);
        coordinator.SetActiveFlowContext(in arena, activeManifest: null);
        coordinator.DesiredPositional = RadarPositionalSector.Rear;

        var frame = BuildDangerFrame(sampledAtMs: 10_000, playerPos: new Vector3(100f, 0f, 100f), aoeActionId: 9001u, isPvp: false, npcBuddy: true);

        // 即使战斗循环处于暂停状态，同步帧协调器仍必须求解并推送提示与雷达快照。
        coordinator.OnCombatFrame(in frame, isCombatPaused: true, isCombatStopped: false);

        Assert.True(coordinator.RequiresFullFrameSampling);
        Assert.True(channel.IsTrustSolverActive);
        Assert.True(composite.IsActiveFor(in frame));
        var hints = composite.Evaluate(in frame, new WorldHintsReadOptions());
        Assert.True(hints.IsExclusive);
        Assert.True(hints.WorldHints.IsAvailable);
        Assert.Equal(PartyPlayMode.NpcTrustMode, coordinator.LastPartyMode);
        Assert.True(coordinator.LastRawHazardCount >= 1);
        Assert.True(coordinator.LastSolverResult.NeedsMove);
        Assert.True(coordinator.LatestMicroRequest.IsActive);
        Assert.True(Vector2.Distance(
            new Vector2(coordinator.LatestMicroRequest.TargetPoint3D.X, coordinator.LatestMicroRequest.TargetPoint3D.Z),
            new Vector2(100f, 100f)) >= 6.0f);

        // 验证雷达双缓冲快照完整填充。
        Assert.True(coordinator.TryGetSnapshot(out var snapshot));
        Assert.Equal(RadarAreaKind.BossArena, snapshot.AreaKind);
        Assert.True(snapshot.HazardCount >= 1);
        Assert.Equal(1, snapshot.AllyCount);
        Assert.Equal(PartyPlayMode.NpcTrustMode, snapshot.Stats.PartyMode);
        Assert.Equal(RadarPositionalSector.Rear, snapshot.Plan.DesiredPositional);
        Assert.True(snapshot.Plan.NeedsMove);

        // 预热后实测单帧热路径严格 0 B 堆分配（复用同一帧底层只读切片，仅推进值类型 Header 时间戳）。
        for (var i = 0; i < 10; i++)
        {
            var f = frame with { Header = new CombatFrameHeader(10_100 + (i * 50), frame.Header.TerritoryId, frame.Header.RuntimeSessionId) };
            coordinator.OnCombatFrame(in f, isCombatPaused: false, isCombatStopped: false);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++)
        {
            var f = frame with { Header = new CombatFrameHeader(11_000 + (i * 50), frame.Header.TerritoryId, frame.Header.RuntimeSessionId) };
            coordinator.OnCombatFrame(in f, isCombatPaused: false, isCombatStopped: false);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);

        // PvP 区域自动静默安全退出。
        var pvpFrame = BuildDangerFrame(sampledAtMs: 15_000, playerPos: new Vector3(100f, 0f, 100f), aoeActionId: 9001u, isPvp: true, npcBuddy: false);
        coordinator.OnCombatFrame(in pvpFrame, isCombatPaused: false, isCombatStopped: false);
        Assert.False(channel.IsTrustSolverActive);
        Assert.False(coordinator.LatestMicroRequest.IsActive);
        Assert.False(coordinator.TryGetSnapshot(out _));
    }

    [Fact]
    public void TrustFrameUpdaterDrivesMacroCycleAndExitsSilentlyInPvp()
    {
        var world = new SimulatedCombatWorld();
        var host = new MockDalamudHost(world);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);

        var pvpFlag = false;
        var stubDuty = DispatchProxyStub.Create<IMemApiDuty>((method, _) => method.Name switch
        {
            "IsPvP" => pvpFlag,
            "IsBoundByDuty" => false,
            "IsDutyStarted" => false,
            "IsOver" => false,
            "InBossBattle" => false,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        services.AddSingleton(stubDuty);

        using var provider = services.BuildServiceProvider();
        var config = provider.GetRequiredService<Configuration>();
        var updater = provider.GetRequiredService<TrustFrameUpdater>();
        var dutyCycle = provider.GetRequiredService<DutyCycleOrchestrator>();
        var arbiter = provider.GetRequiredService<MovementArbiter>();

        // 默认关闭时不启动循环。
        updater.TickFrame();
        Assert.Equal(DutyCycleState.Stopped, dutyCycle.State);
        Assert.Equal(MovementOwner.None, arbiter.Owner);

        // 开启后 TickFrame 推进外层刷本循环（即使脱战/未开 ACR）。
        config.Trust.Enabled = true;
        updater.TickFrame();
        Assert.NotEqual(DutyCycleState.Stopped, dutyCycle.State);

        // 进入 PvP 区域：自动静默安全停止循环与移动控制。
        pvpFlag = true;
        updater.TickFrame();
        Assert.Equal(DutyCycleState.Stopped, dutyCycle.State);
        Assert.Equal(MovementOwner.None, arbiter.Owner);
    }

    [Fact]
    public void AllTrustRadarAndModuleLocKeysExistInZhCnAndEnDictionaries()
    {
        var root = FindRepoRoot();
        using var zhDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "Config", "loc", "zh-cn.json")));
        using var enDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "Config", "loc", "en.json")));

        string[] requiredKeys =
        [
            "module.trust",
            "command.trust_usage",
            "command.trust_enabled",
            "command.trust_disabled",
            "command.trust_radar_enabled",
            "command.trust_radar_disabled",
            "command.trust_step_jumped",
            "command.trust_step_failed",
            "command.trust_status",
            TrustRadarLocKeys.WindowTitle,
            TrustRadarLocKeys.ModeNpc,
            TrustRadarLocKeys.ModeParty,
            TrustRadarLocKeys.OrientationNorth,
            TrustRadarLocKeys.OrientationCamera,
            TrustRadarLocKeys.AreaBossArena,
            TrustRadarLocKeys.AreaCorridor,
            TrustRadarLocKeys.CoopTrustOwner,
            TrustRadarLocKeys.CoopAlertPrepare,
            TrustRadarLocKeys.CoopFallbackEvade,
            TrustRadarLocKeys.StatusSippWait,
            TrustRadarLocKeys.StatusUnavoidable,
            TrustRadarLocKeys.LegendSafeTarget,
            TrustRadarLocKeys.SprintReady,
            TrustRadarLocKeys.SprintActive,
            TrustRadarLocKeys.SprintReserved,
            TrustRadarLocKeys.SprintCooldown,
            TrustRadarLocKeys.GuardActive,
            "trust.async_solver_enabled",
            "trust.async_solver_enabled_hint",
            "trust.strategy_profile",
            "trust.strategy_profile_hint",
            "trust.strategy_game8",
            "trust.strategy_moogle",
            "trust.strategy_wild_unified",
            "trust.strategy_na_pf",
            "trust.network_latency_cap_ms",
            "trust.network_latency_cap_ms_hint",
            "trust.auto_sprint_enabled",
            "trust.auto_sprint_enabled_hint",
            "trust.sprint_reservation_enabled",
            "trust.sprint_reservation_enabled_hint",
            "trust.metric_async_compute",
            "trust.metric_latency_lag",
            "trust.metric_sprint_state",
            "trust.metric_strategy_profile",
            "trust.radar_telemetry_section"
        ];

        foreach (var key in requiredKeys)
        {
            Assert.True(zhDoc.RootElement.TryGetProperty(key, out var zhVal), $"Missing zh-cn key: {key}");
            Assert.True(enDoc.RootElement.TryGetProperty(key, out var enVal), $"Missing en key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(zhVal.GetString()), $"Empty zh-cn key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(enVal.GetString()), $"Empty en key: {key}");
        }
    }

    [Fact]
    public void ChoreographyToPlannerAdapterBridgesSingleAndMultiStageWithZeroAllocation()
    {
        var input = new TacticalInputSlot
        {
            Epoch = 1,
            Generation = 2,
            InputSampledAtMs = 10_000,
            NowSec = 10.0f,
            SolveOriginTimeSec = 10.02f,
            HasExplicitSolveOrigin = true,
            SelfPositionXZ = new Vector2(0f, 0f),
            ExtrapolatedSelfXZ = new Vector2(0f, 0f),
            MoveSpeedYalmsPerSec = 6.0f,
            ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f) },
            LatencyBudget = LatencyBudgetModel.FromMeasuredRttP95(120f),
            SolverConfig = SolverConfig.Default,
            AllyCount = 1
        };
        input.Allies[0] = new TacticalAllyPose
        {
            EntityId = 2002UL,
            PositionXZ = new Vector2(18f, 0f),
            VelocityXZ = Vector2.Zero,
            PartyPosition = PartyPosition.H1,
            Role = JobRole.Healer,
            IsAlive = true
        };

        var problem = new MultiStagePlanProblem();

        // 1. 无多阶段剧本时自动退回单阶段精确求解。
        var isMultiEmpty = ChoreographyToPlannerAdapter.PopulateProblem(input, graph: null, default, default, problem);
        Assert.False(isMultiEmpty);
        Assert.Equal(1, problem.StageCount);

        // 2. 构建 3 阶段剧本（含槽位、Return 回返、连线距离带、友方水晶禁区、凝视与静止窗）。
        var buffer = new ChoreographySubmissionBuffer();
        ReadOnlySpan<ChoreographySlotCandidate> slots =
        [
            new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-6f, 0f), PreferredPosition = PartyPosition.D4 },
            new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(12f, 0f), PreferredPosition = PartyPosition.H1 }
        ];
        buffer.SubmitSlotAssignment(SlotAssignmentRule.Create(101u, 0, 10.0f, 13.0f, SlotAssignmentMode.PriorityQueue, slots));
        buffer.SubmitCoupledBand(new CoupledBandConstraint
        {
            RuleId = 201u,
            StageIndex = 0,
            Kind = CoupledConstraintKind.DistanceBand,
            EntityAId = 1001UL,
            EntityBId = 2002UL,
            ActivateAtSec = 10.0f,
            ResolveAtSec = 14.0f,
            MinDistanceYalms = 16f,
            MaxDistanceYalms = 26f
        });
        buffer.SubmitCoupledBand(new CoupledBandConstraint
        {
            RuleId = 202u,
            StageIndex = 1,
            Kind = CoupledConstraintKind.FriendlyExclusionMinkowski,
            StaticAnchorXZ = new Vector2(0f, -10f),
            ActivateAtSec = 13.0f,
            ResolveAtSec = 16.0f,
            ProtectedRadiusYalms = 2.0f,
            PlayerAoeRadiusYalms = 5.0f
        });
        buffer.SubmitTemporalAnchor(new TemporalAnchorConstraint
        {
            RuleId = 301u,
            PlacementStageIndex = 0,
            ReturnStageIndex = 2,
            OwnerEntityId = 1001UL,
            PlaceAtSec = 12.0f,
            StunAtSec = 17.5f,
            ReturnAtSec = 18.0f,
            HasRecordedAnchor = true,
            RecordedAnchorXZ = new Vector2(-6f, 0f),
            RequiresPreStunFacingLock = true,
            FaceAwayFromGazeSource = true,
            GazeSourceXZ = Vector2.Zero,
            GazeHalfAngleRad = MathF.PI * 0.25f,
            RequireBackwardIntersection = true
        });
        buffer.SubmitKinematicsOverride(new KinematicsOverrideSpec
        {
            RuleId = 401u,
            StageIndex = 1,
            Kind = KinematicsOverrideKind.Pyretic,
            TargetEntityId = 1001UL,
            StartSec = 14.5f,
            EndSec = 15.5f
        });

        var builder = new ChoreographyGraphBuilder();
        var graph = new ChoreographyGraph();
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        builder.Build(buffer, strategy, input.Allies.AsSpan(0, 1), input.LatencyBudget, 10.0f, Vector2.Zero, graph);

        var slotSolver = new CombinatorialSlotSolver();
        ReadOnlySpan<SlotMemberState> members =
        [
            new SlotMemberState { EntityId = 1001UL, PartyPosition = PartyPosition.D4, Role = JobRole.MagicDps, PositionXZ = Vector2.Zero, IsAlive = true, IsSelf = true },
            new SlotMemberState { EntityId = 2002UL, PartyPosition = PartyPosition.H1, Role = JobRole.Healer, PositionXZ = new Vector2(18f, 0f), IsAlive = true }
        ];
        var primaryAssigns = new TacticalSlotAssignment[8];
        var reservation = new SprintReservationState(true, 45_000, "mandatory_sprint", false, "P2");

        // 预热后实测 0 B 堆分配。
        var multi = ChoreographyToPlannerAdapter.PopulateProblemWithSlotSolver(
            input, graph, slotSolver, strategy, members, problem, primaryAssigns, out var assignCount, in reservation, selfEntityId: 1001UL);
        Assert.True(multi);
        Assert.Equal(3, problem.StageCount);
        Assert.Equal(2, assignCount);
        Assert.Equal(1, problem.TetherCount);
        Assert.True(problem.SprintReservedByTimeline);
        Assert.True((problem.Stages[1].Flags & StageFlags.HasAllyCrystalZone) != 0);
        Assert.True((problem.Stages[1].Flags & StageFlags.HasStillnessWindow) != 0);
        Assert.True((problem.Stages[2].Flags & StageFlags.HasReturnTrigger) != 0);
        Assert.Equal((sbyte)0, problem.Stages[2].ReturnAnchorStageIndex);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++)
        {
            _ = ChoreographyToPlannerAdapter.PopulateProblemWithSlotSolver(
                input, graph, slotSolver, strategy, members, problem, primaryAssigns, out _, in reservation, selfEntityId: 1001UL);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);

        // 经 TacticalPipelineKernel 求解应保留多阶段锚点与 8 人槽位分配。
        input.HasMultiStageChoreography = true;
        input.ChoreographyProblem.CopyFrom(problem);
        input.SlotAssignmentCount = assignCount;
        Array.Copy(primaryAssigns, input.SlotAssignments, assignCount);

        var kernel = new TacticalPipelineKernel();
        var output = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;
        kernel.Solve(input, output, ref cancel);
        Assert.True(output.IsValid);
        Assert.Equal(3, output.StageAnchorCount);
        Assert.Equal(2, output.SlotAssignmentCount);
    }

    [Fact]
    public void V2CoordinatorMainThreadAsyncClosedLoopWiresGuardsHintsRadarAndZeroAllocation()
    {
        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.Radar.Enabled = true;
        config.Trust.AsyncSolverEnabled = true;
        config.Trust.NetworkLatencyCapMs = 140f;

        var data = new StubActionGeometryData();
        data.RegisterCircle(actionId: 9001u, radiusYalms: 5);

        var channel = new TrustWorldHintsChannel();
        var sensor = new AutoHazardSensor(data);
        var kinematics = new AllyKinematicsTracker();
        var coopResolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var catalog = new BuiltInDungeonCatalog();
        var patch = new RollingWalkablePatch();
        var radarBuffer = new RadarSnapshotDoubleBuffer();
        var clock = new Clock();
        var timelineService = new CombatTimelineService();
        var sprintAdvisor = new TimelineSprintReservationAdvisor(timelineService);
        var strategyCatalog = new StrategyProfileCatalog(StrategyPresetKind.Game8);
        var graphBuilder = new ChoreographyGraphBuilder();
        var slotSolver = new CombinatorialSlotSolver();
        using var scriptBridge = new TrustTimelineScriptBridge(clock);
        var kernel = new TacticalPipelineKernel(clock);
        using var asyncHost = new AsyncTacticalComputeHost(kernel, clock);
        var realtimeGuard = new SyncRealtimeGuard();

        var stubScript = new StubChoreographyScript();
        scriptBridge.BindChoreographyScript(stubScript, "v2-wiring-test.cs");

        var coordinator = new TrustCombatCoordinator(
            config,
            channel,
            sensor,
            kinematics,
            coopResolver,
            solver,
            catalog,
            patch,
            radarBuffer,
            computeClock: clock,
            timelineService: timelineService,
            sprintReservationAdvisor: sprintAdvisor,
            strategyCatalog: strategyCatalog,
            choreographyBuilder: graphBuilder,
            slotSolver: slotSolver,
            scriptBridge: scriptBridge,
            computeExecutor: asyncHost,
            realtimeGuard: realtimeGuard);

        var arena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 18f);
        coordinator.SetActiveFlowContext(in arena, activeManifest: null);

        var baseFrame = BuildDangerFrame(sampledAtMs: 10_000, playerPos: new Vector3(100f, 0f, 100f), aoeActionId: 9001u, isPvp: false, npcBuddy: false);

        // 等待后台求解线程发布首个多阶段承诺轨迹。
        var deadline = Environment.TickCount64 + 2_000L;
        var step = 0;
        while (coordinator.LastCommittedGeneration == 0 && Environment.TickCount64 < deadline)
        {
            var f = baseFrame with { Header = new CombatFrameHeader(10_000 + (step++ * 16L), baseFrame.Header.TerritoryId, baseFrame.Header.RuntimeSessionId) };
            coordinator.OnCombatFrame(in f, isCombatPaused: false, isCombatStopped: false);
            if (coordinator.LastCommittedGeneration == 0)
                Thread.Sleep(5);
        }

        Assert.True(coordinator.IsAsyncEngineActive);
        Assert.True(coordinator.LastCommittedGeneration > 0, "Expected AsyncTacticalComputeHost to commit at least one plan.");
        Assert.True(coordinator.TryGetSnapshot(out var snap));
        Assert.True(snap.Stats.AsyncSolverActive);
        Assert.Equal(140f, snap.Stats.EffectiveLatencyMs);
        Assert.True(snap.TetherLinkCount >= 1);
        Assert.True(snap.StageWaypointCount >= 2);
        Assert.True(snap.Plan.HasReturnAnchor);
        Assert.True(snap.Allies[0].HasAssignedAnchor);

        // 验证 v2 特殊机制护栏（凝视禁止弧 + SuppressTargetFacingActions）已完整透传至 TrustWorldHintsChannel。
        Assert.True(channel.IsTrustSolverActive);
        var composite = new CompositeWorldHintsProvider(channel, fallbackProvider: null);
        var hints = composite.Evaluate(in baseFrame, new WorldHintsReadOptions());
        Assert.True(hints.SuppressTargetFacingActions);
        Assert.True(hints.WorldHints.ForbiddenDirectionsActive);

        // 预热后实测主线程热路径严格 0 B 堆分配。
        for (var i = 0; i < 10; i++)
        {
            var f = baseFrame with { Header = new CombatFrameHeader(12_000 + (i * 16L), baseFrame.Header.TerritoryId, baseFrame.Header.RuntimeSessionId) };
            coordinator.OnCombatFrame(in f, isCombatPaused: false, isCombatStopped: false);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++)
        {
            var f = baseFrame with { Header = new CombatFrameHeader(13_000 + (i * 16L), baseFrame.Header.TerritoryId, baseFrame.Header.RuntimeSessionId) };
            coordinator.OnCombatFrame(in f, isCombatPaused: false, isCombatStopped: false);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);

        // 验证切阶段 / 重开调用 InvalidateAsyncEpoch 立即递增纪元并废弃旧解。
        var prevEpoch = coordinator.CurrentAsyncEpoch;
        coordinator.InvalidateAsyncEpoch();
        Assert.True(coordinator.CurrentAsyncEpoch > prevEpoch);
        Assert.Equal(0L, coordinator.LastCommittedGeneration);
    }

    [Fact]
    public void RadarRenderSnapshotV2TelemetryTetherAndMultiStageFillAllocatesZeroBytes()
    {
        var buffer = new RadarSnapshotDoubleBuffer();
        var arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        var allies = new[]
        {
            new AllySnapshot { EntityId = 2002UL, Position = new Vector2(4f, 4f), Role = JobRole.Healer }
        };
        var slots = new[]
        {
            new TacticalSlotAssignment { EntityId = 2002UL, AssignedSlot = PartyPosition.H1, AssignedAnchorXZ = new Vector2(-8f, -6f), StageIndex = 0 }
        };
        var tethers = new[]
        {
            new RadarTetherLink { SourceXZ = Vector2.Zero, TargetXZ = new Vector2(4f, 4f), CurrentDist = 5.65f, MinDist = 10f, MaxDist = 20f, BandStatus = RadarTetherBandStatus.Violated },
            new RadarTetherLink { SourceXZ = Vector2.Zero, TargetXZ = new Vector2(15f, 0f), CurrentDist = 15f, MinDist = 10f, MaxDist = 20f, BandStatus = RadarTetherBandStatus.Normal }
        };
        var anchors = new[]
        {
            new TacticalStageAnchor { StageIndex = 0, PositionXZ = new Vector2(-6f, 0f), ArriveAtSec = 12f, DwellSec = 0.5f },
            new TacticalStageAnchor { StageIndex = 1, PositionXZ = new Vector2(6f, 6f), ArriveAtSec = 15f, DwellSec = 0.5f },
            new TacticalStageAnchor { StageIndex = 2, PositionXZ = new Vector2(-6f, 0f), ArriveAtSec = 18f, DwellSec = 0.5f }
        };
        var waypoints = new[] { Vector2.Zero, new Vector2(-6f, 0f), new Vector2(6f, 6f) };
        var plan = new RadarPlanSnapshot
        {
            NeedsMove = true,
            HasTargetPoint = true,
            TargetPoint = new Vector2(6f, 6f),
            HasSprintTrigger = true,
            SprintTriggerPoint = new Vector2(-3f, 2f),
            SprintTriggerInSec = 0.8f,
            SprintReservedByTimeline = true,
            SprintCooldownSec = 0f,
            SprintBuffRemainingSec = 0f,
            HasReturnAnchor = true,
            ReturnAnchorPoint = new Vector2(-6f, 0f)
        };
        var stats = new RadarSolveStats
        {
            Tier = SolveTier.L2AnalyticRefined,
            ElapsedMicroseconds = 95,
            PartyMode = PartyPlayMode.HumanPartyMode,
            AsyncSolverActive = true,
            AsyncComputeMicroseconds = 2_400,
            SnapshotStalenessMs = 138,
            EffectiveLatencyMs = 150f,
            CommittedGeneration = 42,
            GuardFallbackActive = false
        };

        void FillOnce()
        {
            var s = buffer.BeginWrite();
            s.SetTiming(20_000, 20.0f);
            s.SetBossArena(in arena);
            s.SetSelf(Vector2.Zero, 0f, 0f);
            s.CopyAllies(allies, default, slots);
            s.CopyTetherLinks(tethers);
            s.CopyStageWaypointsFromAnchors(anchors, hasReturnAnchor: true, returnAnchorXZ: new Vector2(-6f, 0f));
            s.SetPlan(in plan, waypoints);
            s.SetStats(in stats);
            buffer.CommitWrite();
        }

        FillOnce();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 50; i++)
            FillOnce();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);

        Assert.True(buffer.TryGetReadable(out var latest));
        Assert.Equal(2, latest.TetherLinkCount);
        Assert.Equal(3, latest.StageWaypointCount);
        Assert.True(latest.StageWaypoints[0].IsReturnAnchor);
        Assert.True(latest.Allies[0].HasAssignedAnchor);
        Assert.Equal(PartyPosition.H1, latest.Allies[0].AssignedSlot);
        Assert.True(latest.Plan.HasSprintTrigger);
        Assert.True(latest.Plan.SprintReservedByTimeline);
        Assert.Equal(42L, latest.Stats.CommittedGeneration);

        // 验证雷达纯逻辑延迟分级与连线带分级。
        Assert.Equal((byte)0, TrustRadarOverlayRenderer.ClassifyLatencyTelemetryLevel(80f, guardFallbackActive: false));
        Assert.Equal((byte)1, TrustRadarOverlayRenderer.ClassifyLatencyTelemetryLevel(138f, guardFallbackActive: false));
        Assert.Equal((byte)2, TrustRadarOverlayRenderer.ClassifyLatencyTelemetryLevel(155f, guardFallbackActive: false));
        Assert.Equal((byte)2, TrustRadarOverlayRenderer.ClassifyLatencyTelemetryLevel(40f, guardFallbackActive: true));
        Assert.Equal(RadarTetherBandStatus.Normal, RadarTetherLink.ClassifyBandStatus(15f, 10f, 20f));
        Assert.Equal(RadarTetherBandStatus.Warning, RadarTetherLink.ClassifyBandStatus(10.5f, 10f, 20f));
        Assert.Equal(RadarTetherBandStatus.Violated, RadarTetherLink.ClassifyBandStatus(8f, 10f, 20f));
    }

    private static CombatFrame BuildDangerFrame(
        long sampledAtMs,
        Vector3 playerPos,
        uint aoeActionId,
        bool isPvp,
        bool npcBuddy)
    {
        var entities = new[]
        {
            new EntitySnapshot(
                ObjectId: 5001UL,
                DataId: 1204u,
                Category: CombatEntityCategory.Hostile,
                PositionYalms: playerPos,
                HitboxRadiusYalms: 2.5f,
                FacingRadians: 0f,
                IsMoving: null,
                IsCasting: true,
                CastActionId: aoeActionId,
                CastRemainingMs: 1_800,
                IsTargetable: true,
                IsHostile: true,
                IsDead: false,
                InCombat: true,
                CurrentHp: 50_000,
                MaxHp: 100_000,
                CurrentMp: 0,
                MaxMp: 0,
                CurrentTargetObjectId: 1001UL)
            {
                IsBoss = true,
                CastLocation = playerPos,
                CastRotation = 0f
            }
        };

        var party = new[]
        {
            new PartyMemberSnapshot(
                Slot: 2,
                ObjectId: 2002UL,
                JobId: JobId.Conjurer,
                Level: 90,
                CurrentHp: 40_000,
                MaxHp: 40_000,
                CurrentMp: 10_000,
                MaxMp: 10_000,
                IsDead: false)
            {
                Role = JobRole.Healer,
                PositionYalms = playerPos + new Vector3(4f, 0f, 4f),
                FacingRadians = 0f,
                IsNpcBuddy = npcBuddy
            }
        };

        return new CombatFrame
        {
            Header = new CombatFrameHeader(sampledAtMs, BuiltInDungeonCatalog.SastashaTerritoryId, 1),
            Encounter = new EncounterSnapshot
            {
                DutyState = DutyState.InProgress,
                InCombat = true,
                InBossBattle = true,
                IsHighEndDuty = false,
                IsPvp = isPvp,
                TerritoryId = BuiltInDungeonCatalog.SastashaTerritoryId
            },
            Player = new PlayerSnapshot(
                ObjectId: 1001UL,
                JobId: JobId.BlackMage,
                Level: 90,
                PositionYalms: playerPos,
                FacingRadians: 0f,
                CurrentHp: 40_000,
                MaxHp: 40_000,
                CurrentMp: 10_000,
                MaxMp: 10_000,
                IsMoving: false,
                IsCasting: true,
                CastActionId: 152u,
                CastRemainingMs: 2_200,
                IsDead: false,
                InCombat: true,
                CurrentTargetObjectId: 5001UL)
            {
                Role = JobRole.MagicDps
            },
            CurrentTarget = new CurrentTargetSnapshot(5001UL),
            Entities = entities,
            Party = party
        };
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class StubActionGeometryData : IMemApiData
    {
        private readonly Dictionary<uint, ActionGeometryInfo> _geometries = new();

        public void RegisterCircle(uint actionId, byte radiusYalms) =>
            _geometries[actionId] = new ActionGeometryInfo(
                CastType: 2,
                EffectRange: radiusYalms,
                XAxisModifier: 0);

        public string? GetActionName(uint actionId) => $"action-{actionId}";

        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = $"action-{actionId}";
            description = string.Empty;
            macro = string.Empty;
            return true;
        }

        public string? GetItemName(uint itemId) => $"item-{itemId}";
        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];

        public bool TryGetActionGeometry(uint actionId, out ActionGeometryInfo info) =>
            _geometries.TryGetValue(actionId, out info);
    }

    private sealed class StubChoreographyScript : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            var nowSec = frame.Header.SampledAtMs / 1000f;
            var center = new Vector2(100f, 100f);
            ReadOnlySpan<ChoreographySlotCandidate> slots =
            [
                new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = center + new Vector2(-6f, 0f), PreferredPosition = PartyPosition.D4 },
                new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = center + new Vector2(8f, 6f), PreferredPosition = PartyPosition.H1 }
            ];
            sink.SubmitSlotAssignment(SlotAssignmentRule.Create(701u, 0, nowSec, nowSec + 3.0f, SlotAssignmentMode.PriorityQueue, slots));
            sink.SubmitCoupledBand(new CoupledBandConstraint
            {
                RuleId = 702u,
                StageIndex = 0,
                Kind = CoupledConstraintKind.DistanceBand,
                EntityAId = frame.Player.ObjectId,
                EntityBId = 2002UL,
                ActivateAtSec = nowSec,
                ResolveAtSec = nowSec + 4.0f,
                MinDistanceYalms = 6f,
                MaxDistanceYalms = 16f
            });
            sink.SubmitTemporalAnchor(new TemporalAnchorConstraint
            {
                RuleId = 703u,
                PlacementStageIndex = 0,
                ReturnStageIndex = 1,
                OwnerEntityId = frame.Player.ObjectId,
                PlaceAtSec = nowSec + 2.0f,
                StunAtSec = nowSec + 5.5f,
                ReturnAtSec = nowSec + 6.0f,
                HasRecordedAnchor = true,
                RecordedAnchorXZ = center + new Vector2(-6f, 0f),
                RequiresPreStunFacingLock = true,
                FaceAwayFromGazeSource = true,
                GazeSourceXZ = center,
                GazeHalfAngleRad = MathF.PI * 0.25f
            });
            sink.SubmitKinematicsOverride(new KinematicsOverrideSpec
            {
                RuleId = 704u,
                StageIndex = 0,
                Kind = KinematicsOverrideKind.GazeAway,
                TargetEntityId = frame.Player.ObjectId,
                StartSec = nowSec + 0.1f,
                EndSec = nowSec + 2.5f,
                SourceOriginXZ = center,
                GazeHalfAngleRad = MathF.PI * 0.25f
            });
        }
    }
}
