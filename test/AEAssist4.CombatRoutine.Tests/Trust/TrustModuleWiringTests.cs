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

        // TrustCombatCoordinator 必须与 ITrustCombatFrameConsumer / ITrustRadarStateSource 严格指向同一单例实例。
        Assert.Same(coordinator, frameConsumer);
        Assert.Same(coordinator, radarSource);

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
        Assert.Equal(DutyEntryMode.Trust, reloaded.Trust.GetActiveRunPlan().EntryMode);
        Assert.Equal(TrustRosterStrategy.LowestLevelFirst, reloaded.Trust.GetActiveRunPlan().RosterStrategy);
        Assert.Equal(7, reloaded.Trust.GetActiveRunPlan().TargetRunCount);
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
            TrustRadarLocKeys.LegendSafeTarget
        ];

        foreach (var key in requiredKeys)
        {
            Assert.True(zhDoc.RootElement.TryGetProperty(key, out var zhVal), $"Missing zh-cn key: {key}");
            Assert.True(enDoc.RootElement.TryGetProperty(key, out var enVal), $"Missing en key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(zhVal.GetString()), $"Empty zh-cn key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(enVal.GetString()), $"Empty en key: {key}");
        }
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
}
