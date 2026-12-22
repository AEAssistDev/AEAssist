using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 Wave 2A：2D 战术雷达零分配快照、5 层渲染纯逻辑与 DI 安全解析、
/// <see cref="CompositeWorldHintsProvider"/> 互斥/回退语义、<see cref="TrustSolverHintsAdapter"/> 映射，
/// 以及 <see cref="CombatRoutineService"/> 的暂停解耦同步帧回调。
/// </summary>
public sealed class RadarSnapshotAndWorldHintsBridgeTests
{
    [Fact]
    public void RadarRenderSnapshotFillHotPathAllocatesZeroBytesAndEnforcesFixedCapacities()
    {
        var snapshot = new RadarRenderSnapshot();
        var doubleBuffer = new RadarSnapshotDoubleBuffer();
        var arena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f);
        var patch = new RollingWalkablePatch();
        patch.UpdateAnchor(new Vector2(10f, 20f), sessionEpoch: 1UL);
        patch.MarkWalkableAt(new Vector2(10f, 20f));
        patch.MarkBlockedAt(new Vector2(13f, 20f));

        // 准备超过容量上限的输入以同时验证截断保护与零分配。
        var rawHazards = new HazardPrimitive[RadarRenderSnapshot.MaxHazards + 6];
        for (var i = 0; i < rawHazards.Length; i++)
        {
            rawHazards[i] = HazardPrimitive.CreateCircle(
                new Vector2(95f + (i % 10), 95f + (i / 10)),
                radiusYalms: 4f,
                startSec: 10f + (i % 6),
                endSec: 18f,
                certainty: i == 0 ? HazardCertainty.AllyOwnedDynamic : HazardCertainty.DeterministicStatic,
                ownerEntityId: i == 0 ? 7001UL : 0UL,
                id: (uint)(i + 1));
        }

        var coopVisuals = new[]
        {
            new CooperativeHazardVisual
            {
                HazardId = 1,
                OwnerEntityId = 7001UL,
                State = CooperativeHazardState.AlertPrepare,
                TimeUntilSrdSec = 0.65f,
                EscapeTimeSec = 1.1f,
                SuggestedEscapeDir = new Vector2(1f, 0f)
            }
        };

        var allies = new AllySnapshot[RadarRenderSnapshot.MaxAllies + 2];
        for (var i = 0; i < allies.Length; i++)
        {
            allies[i] = new AllySnapshot
            {
                EntityId = 7001UL + (ulong)i,
                Position = new Vector2(98f + i, 101f),
                FacingRadians = 0.5f,
                Role = i == 0 ? JobRole.Tank : i == 1 ? JobRole.MagicDps : JobRole.MeleeDps,
                IsNpcBuddy = i % 2 == 1,
                IsCasting = i == 1
            };
        }

        var waypoints = new Vector2[RadarRenderSnapshot.MaxPathPoints + 4];
        for (var i = 0; i < waypoints.Length; i++)
            waypoints[i] = new Vector2(100f + (i * 0.5f), 100f);

        var solverResult = new SolverResult
        {
            NeedsMove = true,
            TargetPoint = new Vector2(110f, 100f),
            NextWaypoint = new Vector2(102f, 100f),
            WaypointCount = waypoints.Length,
            HasSippWait = true,
            WaitPoint = new Vector2(105f, 100f),
            WaitDurationSec = 0.75f,
            TimeUntilMandatoryMoveSec = 1.2f,
            PreferredSlidecastDir = new Vector2(1f, 0f),
            Tier = SolveTier.L2AnalyticRefined,
            ElapsedMicroseconds = 180
        };

        var boss = new RadarBossEntry
        {
            HasBoss = true,
            EntityId = 9001UL,
            Position = new Vector2(100f, 96f),
            FacingRadians = 0f,
            HitboxRadiusYalms = 3.5f,
            IsOmnidirectional = false
        };

        void FillOnce(RadarRenderSnapshot target, bool useCorridor)
        {
            target.Clear();
            target.SetTiming(12_345, 9.5f);
            if (useCorridor)
                target.CopyCorridorPatch(patch);
            else
                target.SetBossArena(in arena);
            target.SetSelf(new Vector2(100f, 103f), 0f, 0f, 0.25f);
            target.SetBoss(in boss);
            target.CopyHazards(rawHazards, nowSec: 9.5f, coopVisuals);
            target.CopyAllies(allies, coopVisuals);
            target.SetPlanFromSolver(in solverResult, waypoints, groundY: 0f, RadarPositionalSector.Rear);
            target.SetStatsFromSolver(in solverResult, PartyPlayMode.HumanPartyMode);
        }

        // 预热 JIT。
        FillOnce(snapshot, useCorridor: false);
        FillOnce(snapshot, useCorridor: true);
        var warmupSlot = doubleBuffer.BeginWrite();
        FillOnce(warmupSlot, useCorridor: false);
        doubleBuffer.CommitWrite();
        Assert.True(doubleBuffer.TryGetReadable(out _));

        // 实测热路径（含 Boss 场地与走廊位图双缓冲切换）严格 0 B 堆分配（最后一次写入为 BossArena）。
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var iter = 0; iter < 50; iter++)
        {
            var writeSlot = doubleBuffer.BeginWrite();
            FillOnce(writeSlot, useCorridor: (iter & 1) == 0);
            doubleBuffer.CommitWrite();
            _ = doubleBuffer.TryGetReadable(out _);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);

        // 验证最新可读快照内容、容量截断与协同标注保真。
        Assert.True(doubleBuffer.TryGetReadable(out var latest));
        Assert.Equal(RadarAreaKind.BossArena, latest.AreaKind);
        Assert.Equal(RadarRenderSnapshot.MaxHazards, latest.HazardCount);
        Assert.Equal(RadarRenderSnapshot.MaxPathPoints, latest.PathPointCount);
        Assert.Equal(RadarRenderSnapshot.MaxAllies, latest.AllyCount);
        Assert.Equal(RadarCoopState.AlertPrepare, latest.Hazards[0].CoopState);
        Assert.Equal(TrustRadarLocKeys.CoopAlertPrepare, latest.Hazards[0].HintKey);
        Assert.True(latest.Allies[0].IsMechanicOwner);
        Assert.Equal((byte)0, latest.Allies[0].ResolvePriorityLevel());
        Assert.Equal((byte)1, latest.Allies[1].ResolvePriorityLevel());
        Assert.Equal(SolveTier.L2AnalyticRefined, latest.Stats.Tier);
        Assert.Equal(180L, latest.Stats.ElapsedMicroseconds);
        Assert.Equal(PartyPlayMode.HumanPartyMode, latest.Stats.PartyMode);
        Assert.True(latest.Plan.HasSippWait);
        Assert.Equal(RadarPositionalSector.Rear, latest.Plan.DesiredPositional);

        // 验证走廊位图副本拷贝保真。
        FillOnce(snapshot, useCorridor: true);
        Assert.Equal(RadarAreaKind.CorridorPatch, snapshot.AreaKind);
        Assert.True(snapshot.HasCorridorPatch);
        Assert.Equal(RadarRenderSnapshot.CorridorCellCount, snapshot.CorridorCells.Length);
        Assert.Contains(WalkableCellState.Walkable, snapshot.CorridorCells.ToArray());
        Assert.Contains(WalkableCellState.Blocked, snapshot.CorridorCells.ToArray());
    }

    [Fact]
    public void RadarRendererPureLogicComputesTimingTiersTransformAndNullFallback()
    {
        Assert.Equal((byte)0, TrustRadarOverlayRenderer.ClassifyHazardTimingTier(0.4f));
        Assert.Equal((byte)0, TrustRadarOverlayRenderer.ClassifyHazardTimingTier(1.49f));
        Assert.Equal((byte)1, TrustRadarOverlayRenderer.ClassifyHazardTimingTier(1.5f));
        Assert.Equal((byte)1, TrustRadarOverlayRenderer.ClassifyHazardTimingTier(4.0f));
        Assert.Equal((byte)2, TrustRadarOverlayRenderer.ClassifyHazardTimingTier(4.01f));

        var snapshot = new RadarRenderSnapshot();
        snapshot.SetBossArena(ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f));
        var transform = TrustRadarOverlayRenderer.ComputeCanvasTransform(
            snapshot,
            canvasMinScreen: new Vector2(10f, 20f),
            canvasScreenSize: new Vector2(400f, 400f),
            RadarOrientationMode.NorthUp,
            zoomScale: 1f,
            dpiScale: 2f);

        Assert.True(transform.IsValid);
        Assert.Equal(new Vector2(100f, 100f), transform.WorldCenter);
        Assert.Equal(2f, transform.DpiScale);
        Assert.Equal(new Vector2(210f, 220f), transform.WorldToScreen(new Vector2(100f, 100f)));

        Assert.False(NullTrustRadarStateSource.Instance.IsRadarVisible);
        Assert.False(NullTrustRadarStateSource.Instance.Is3DProjectionEnabled);
        Assert.False(NullTrustRadarStateSource.Instance.TryGetSnapshot(out _));
    }

    [Fact]
    public void CompositeWorldHintsProviderEnforcesExclusivityWhenTrustActiveAndFallsBackWhenInactive()
    {
        var channel = new TrustWorldHintsChannel();
        var bmrFallback = new StubWorldHintsProvider
        {
            Active = true,
            Output = new WorldHintsFrameOutput(
                WorldHints: new WorldHints { IsAvailable = true, MaxCastTimeMs = 1_200, IsPositionSafe = false },
                HoldCasts: true,
                ForceCancelCast: true,
                SuppressActions: true,
                MaxCastTimeMs: 1_200,
                KnockbackAtMs: 5_500,
                HasActiveModule: true),
            PositionSafeResult = false,
            DashSafeResult = false
        };
        var composite = new CompositeWorldHintsProvider(channel, bmrFallback);
        var frame = CreateDutyFrame(sampledAtMs: 1_000, isPvp: false);
        var options = new WorldHintsReadOptions();

        // 1. 内置 Trust 未激活：无缝透传给 BMR。
        Assert.False(composite.IsTrustSolverActive);
        Assert.True(composite.IsActiveFor(in frame));
        var fallbackResult = composite.Evaluate(in frame, in options);
        Assert.Equal(1, bmrFallback.EvaluateCount);
        Assert.True(fallbackResult.HoldCasts);
        Assert.True(fallbackResult.ForceCancelCast);
        Assert.True(fallbackResult.SuppressActions);
        Assert.Equal(5_500L, fallbackResult.KnockbackAtMs);
        Assert.False(composite.IsPositionSafe(in frame, Vector3.Zero));
        Assert.False(composite.IsDashSafe(in frame, Vector3.Zero, new Vector3(5f, 0f, 0f)));

        // 2. 内置 Trust 激活（发布安全无打断输出）：独占写入权，绝不调用也不叠加 BMR 的 HoldCasts / ForceCancelCast / SuppressActions！
        var trustSafeResult = new SolverResult
        {
            NeedsMove = false,
            TimeUntilMandatoryMoveSec = float.PositiveInfinity,
            MustInterruptCast = false,
            Tier = SolveTier.L0Stay
        };
        channel.PublishFromSolver(in trustSafeResult, TrustSolverHintsContext.Create(sampledAtMs: 1_100, isMovingToSafety: false));
        channel.SetGeometrySafetyProbes(_ => true, (_, _) => true);

        Assert.True(composite.IsTrustSolverActive);
        Assert.True(composite.IsActiveFor(in frame));
        var exclusiveResult = composite.Evaluate(in frame, in options);
        Assert.Equal(1, bmrFallback.EvaluateCount); // BMR 未被再次调用。
        Assert.Equal(1, bmrFallback.ResetCount);    // 切换为独占时自动清空 BMR 旧缓存。
        Assert.True(exclusiveResult.IsExclusive);
        Assert.False(exclusiveResult.HoldCasts);
        Assert.False(exclusiveResult.ForceCancelCast);
        Assert.False(exclusiveResult.SuppressActions);
        Assert.Null(exclusiveResult.KnockbackAtMs);
        Assert.Equal(true, exclusiveResult.WorldHints.IsPositionSafe);
        Assert.True(composite.IsPositionSafe(in frame, Vector3.Zero));
        Assert.True(composite.IsDashSafe(in frame, Vector3.Zero, new Vector3(5f, 0f, 0f)));

        // 3. PvP 区域强制禁用且返回 default。
        var pvpFrame = CreateDutyFrame(sampledAtMs: 1_200, isPvp: true);
        Assert.False(composite.IsActiveFor(in pvpFrame));
        Assert.Equal(default, composite.Evaluate(in pvpFrame, in options));

        // 4. 停用 Trust 通道后立即恢复 BMR 透传。
        channel.Deactivate();
        Assert.False(composite.IsTrustSolverActive);
        var resumedFallback = composite.Evaluate(in frame, in options);
        Assert.Equal(2, bmrFallback.EvaluateCount);
        Assert.True(resumedFallback.ForceCancelCast);
        Assert.Equal(1_200L, resumedFallback.MaxCastTimeMs);
    }

    [Fact]
    public void TrustSolverHintsAdapterMapsSolverResultToWorldHintsAndHostExecutionSignals()
    {
        // Case A：宽裕移动窗（允许完成短读条再滑步，不提前 HoldCasts 也不强断）。
        var slideWindowResult = new SolverResult
        {
            NeedsMove = true,
            TimeUntilMandatoryMoveSec = 1.85f,
            MustInterruptCast = false,
            WantAntiKnockback = false,
            Tier = SolveTier.L0Analytic
        };
        var slideOutput = TrustSolverHintsAdapter.Convert(
            in slideWindowResult,
            TrustSolverHintsContext.Create(sampledAtMs: 2_000, isMovingToSafety: false));

        Assert.True(slideOutput.IsExclusive);
        Assert.True(slideOutput.WorldHints.IsAvailable);
        Assert.Equal(1_850L, slideOutput.MaxCastTimeMs);
        Assert.Equal(1_850L, slideOutput.WorldHints.MaxCastTimeMs);
        Assert.False(slideOutput.HoldCasts);
        Assert.False(slideOutput.ForceCancelCast);
        Assert.Equal(false, slideOutput.WorldHints.IsPositionSafe);
        Assert.Null(slideOutput.KnockbackAtMs);

        // Case B：紧急强断 + 防击退请求（精确计算 KnockbackAtMs）。
        var interruptResult = new SolverResult
        {
            NeedsMove = true,
            TimeUntilMandatoryMoveSec = 0.0f,
            MustInterruptCast = true,
            WantAntiKnockback = true,
            Tier = SolveTier.L2AnalyticRefined
        };
        var kbCtx = TrustSolverHintsContext.Create(sampledAtMs: 10_000, isMovingToSafety: true) with
        {
            NextKnockbackInSec = 2.4f,
            KnockbackLeadMs = 3_000
        };
        var interruptOutput = TrustSolverHintsAdapter.Convert(in interruptResult, in kbCtx);

        Assert.Equal(0L, interruptOutput.MaxCastTimeMs);
        Assert.Equal(0L, interruptOutput.WorldHints.MaxCastTimeMs);
        Assert.True(interruptOutput.HoldCasts);
        Assert.True(interruptOutput.ForceCancelCast);
        Assert.Equal(12_400L, interruptOutput.KnockbackAtMs);

        // Case C：WantAntiKnockback = true 但未提供精确击退剩余秒数时，仍产出窗口内兜底 KnockbackAtMs。
        var fallbackKbCtx = TrustSolverHintsContext.Create(sampledAtMs: 20_000, isMovingToSafety: false);
        var fallbackKbOutput = TrustSolverHintsAdapter.Convert(in interruptResult, in fallbackKbCtx);
        Assert.Equal(21_500L, fallbackKbOutput.KnockbackAtMs);

        // Case D：L0Stay 原地安全。
        var stayResult = new SolverResult
        {
            NeedsMove = false,
            TimeUntilMandatoryMoveSec = float.PositiveInfinity,
            MustInterruptCast = false,
            Tier = SolveTier.L0Stay
        };
        var stayOutput = TrustSolverHintsAdapter.Convert(in stayResult, TrustSolverHintsContext.Create(sampledAtMs: 30_000));
        Assert.Null(stayOutput.MaxCastTimeMs);
        Assert.False(stayOutput.HoldCasts);
        Assert.False(stayOutput.ForceCancelCast);
        Assert.Equal(true, stayOutput.WorldHints.IsPositionSafe);
    }

    [Fact]
    public void CombatRoutineServiceRunsTrustFrameConsumerWhilePausedWithoutExecutingCombatActions()
    {
        var world = new SimulatedCombatWorld();
        var useActionCount = 0;
        var cancelCastCount = 0;
        var castingActionId = 100u;

        var actions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name switch
        {
            nameof(IMemApiAction.CurrentCastingActionId) => castingActionId,
            nameof(IMemApiAction.TryCancelCast) => ++cancelCastCount > 0,
            nameof(IMemApiAction.TryUseAction) => ++useActionCount > 0,
            nameof(IMemApiAction.GetRemainingGCDMs) => 0f,
            nameof(IMemApiAction.GetGCDDurationMs) => 2_500f,
            nameof(IMemApiAction.IsUnlocked) => true,
            nameof(IMemApiAction.IsLevelEnough) => true,
            nameof(IMemApiAction.IsReady) => true,
            nameof(IMemApiAction.CheckActionRange) => ActionRangeCheck.Ok,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });

        var channel = new TrustWorldHintsChannel();
        var bmrFallback = new StubWorldHintsProvider
        {
            Active = true,
            Output = new WorldHintsFrameOutput(ForceCancelCast: true, HoldCasts: true)
        };
        var composite = new CompositeWorldHintsProvider(channel, bmrFallback);
        var radarBuffer = new RadarSnapshotDoubleBuffer();
        var consumer = new RecordingTrustConsumer(channel, radarBuffer);

        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var auras = CombatRoutineServiceStubs.Aura();
        var plugins = CombatRoutineServiceStubs.PluginInterface();
        using var service = new CombatRoutineService(
            actions,
            auras,
            CombatRoutineServiceStubs.Client(),
            world,
            config,
            plugins,
            new EncounterTimelineLoader(),
            null,
            new WorldProbe(config, actions, auras),
            worldHintsProvider: composite,
            trustFrameConsumer: consumer);

        var gcdResolverCalls = 0;
        var gcdKey = new ActionCatalogKey("test.gcd");
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(gcdKey, ContractActionKind.Gcd, 100u, ActionTargetCompatibility.Self, false)
        ]);
        using var rotation = InstallTestRotation(
            service,
            catalog,
            (_, _) =>
            {
                gcdResolverCalls++;
                return ResolverResult.Execute(new ActionIntent(gcdKey, ContractActionKind.Gcd, ActionLane.Gcd, ActionTarget.Self, Source: "test"));
            },
            (_, _) => ResolverResult.NoDecision);

        service.IsEnabled = true;
        service.IsPaused = true;

        var dispatcher = new RecordingDispatcher();
        var hotkeys = CreateHotkeys(dispatcher);
        var timeline = new TimelineInterpreter();

        // 1. 暂停态：同步帧消费者必须持续运行并刷新雷达快照，但绝不调用战斗循环或提交战斗动作、绝不触发强断读条。
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);

        Assert.Equal(1, consumer.CallCount);
        Assert.True(consumer.LastIsPaused);
        Assert.False(consumer.LastIsStopped);
        Assert.True(radarBuffer.TryGetReadable(out var pausedSnapshot));
        Assert.Equal(world.MonotonicTimeMs, pausedSnapshot.FrameTimestampMs);
        Assert.Equal(0, gcdResolverCalls);
        Assert.Equal(0, useActionCount);
        Assert.Equal(0, cancelCastCount);
        Assert.Equal(0, bmrFallback.EvaluateCount);

        // 2. 解除暂停：消费者同帧发布 Trust 独占强断信号 -> 宿主执行 TryCancelCast，且次级 BMR 保持 0 调用（互斥不叠加）。
        service.IsPaused = false;
        world.Advance(250);
        service.ProcessFrame(hotkeys, timeline, dispatcher);

        Assert.Equal(2, consumer.CallCount);
        Assert.False(consumer.LastIsPaused);
        Assert.Equal(1, cancelCastCount);
        Assert.Equal(0, bmrFallback.EvaluateCount);
    }

    [Fact]
    public void ServiceRegistrarResolvesRadarOverlayAndCompositeWorldHintsWithoutWave2BStateSource()
    {
        var world = new SimulatedCombatWorld();
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(world));
        ServiceRegistrar.Register(services);
        SimulatorEnvironment.Apply(services, world);

        using var provider = services.BuildServiceProvider();

        var hintsProvider = provider.GetRequiredService<IWorldHintsProvider>();
        Assert.IsType<CompositeWorldHintsProvider>(hintsProvider);
        Assert.NotNull(provider.GetRequiredService<TrustWorldHintsChannel>());
        Assert.NotNull(provider.GetRequiredService<CombatRoutineService>());

        var overlays = provider.GetServices<IUiOverlayRenderer>().ToArray();
        Assert.Contains(overlays, static o => o is TrustRadarOverlayRenderer);
    }

    private static IDisposable InstallTestRotation(
        CombatRoutineService service,
        ActionCatalog catalog,
        ResolverCallback resolveGcd,
        ResolverCallback resolveOgcd)
    {
        var sessionKey = PackageSessionKey.Create("trust-bridge-test");
        var registry = new PackageInvocationRegistry();
        registry.RegisterSession(sessionKey, () => { });
        var frozen = AEAssist4.CombatRoutine.Contracts.Rotation.Create()
            .ActionCatalog(catalog)
            .Resolver(ResolverLane.Gcd, "gcd", resolveGcd)
            .Resolver(ResolverLane.Ogcd, "ogcd", resolveOgcd)
            .Freeze();
        var metadata = new RotationMetadata(
            new RotationIdentity(new PackageId("trust.bridge.test.package"), new RotationId("trust.bridge.test.rotation")),
            "trust-bridge-test",
            "test",
            [JobId.BlackMage],
            1,
            100,
            "Combat",
            ResolverRegistrations: frozen.Resolvers,
            ActionCatalog: catalog);
        var callbacks = new PackageCallbackMap
        {
            Resolvers = new Dictionary<string, CallbackId>(StringComparer.Ordinal)
            {
                ["Gcd:gcd"] = registry.Register(sessionKey, PackageCallbackKind.Resolve, resolveGcd),
                ["Ogcd:ogcd"] = registry.Register(sessionKey, PackageCallbackKind.Resolve, resolveOgcd)
            },
            Commands = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Plans = new Dictionary<string, CallbackId>(StringComparer.Ordinal)
        };
        var proxy = new PackageRotationProxy(registry, sessionKey, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));
        var ui = DispatchProxyStub.Create<IRotationUiSession>((method, _) => method.Name switch
        {
            "get_Definition" => RotationUi.Empty,
            "get_ContractSettings" => new Dictionary<string, SettingValue>(),
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        ((ICombatRoutineHost)service).SetCurrentRotation(new LoadedRotation("trust-bridge-test", "trust-bridge-test.dll", proxy, ui, metadata.Identity, sessionKey));
        return proxy;
    }

    private static CombatRoutineHotkeys CreateHotkeys(RecordingDispatcher dispatcher) =>
        new(new RotationUiService(), dispatcher, new RecordingInput
        {
            State = new(IsFocused: true, IsTyping: false, IsPaused: false, InCombat: true,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false)
        }, new HotkeyCapture());

    private static CombatFrame CreateDutyFrame(long sampledAtMs, bool isPvp)
    {
        return new CombatFrame
        {
            Header = new(sampledAtMs, 1, 1001),
            Encounter = new EncounterSnapshot
            {
                DutyState = DutyState.InProgress,
                InCombat = true,
                IsPvp = isPvp,
                TerritoryId = 1001
            },
            Player = new PlayerSnapshot
            {
                ObjectId = 1,
                PositionYalms = Vector3.Zero
            }
        };
    }

    private sealed class StubWorldHintsProvider : IWorldHintsProvider
    {
        public bool Active { get; set; }
        public WorldHintsFrameOutput Output { get; set; }
        public bool PositionSafeResult { get; set; } = true;
        public bool DashSafeResult { get; set; } = true;
        public int EvaluateCount { get; private set; }
        public int ResetCount { get; private set; }

        public bool IsActiveFor(in CombatFrame frame) => Active && frame.Encounter.IsPvp != true;

        public WorldHintsFrameOutput Evaluate(in CombatFrame frame, in WorldHintsReadOptions options)
        {
            EvaluateCount++;
            return Output;
        }

        public bool IsPositionSafe(in CombatFrame frame, Vector3 destination) => PositionSafeResult;

        public bool IsDashSafe(in CombatFrame frame, Vector3 from, Vector3 to) => DashSafeResult;

        public void Reset() => ResetCount++;
    }

    private sealed class RecordingTrustConsumer(
        TrustWorldHintsChannel channel,
        RadarSnapshotDoubleBuffer radarBuffer) : ITrustCombatFrameConsumer
    {
        public int CallCount { get; private set; }
        public bool LastIsPaused { get; private set; }
        public bool LastIsStopped { get; private set; }
        public bool RequiresFullFrameSampling => true;

        public void OnCombatFrame(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped)
        {
            CallCount++;
            LastIsPaused = isCombatPaused;
            LastIsStopped = isCombatStopped;

            var solverResult = new SolverResult
            {
                NeedsMove = true,
                TargetPoint = new Vector2(5f, 0f),
                NextWaypoint = new Vector2(5f, 0f),
                TimeUntilMandatoryMoveSec = 0f,
                MustInterruptCast = true,
                Tier = SolveTier.L0Analytic,
                ElapsedMicroseconds = 45
            };

            channel.PublishFromSolver(
                in solverResult,
                TrustSolverHintsContext.Create(frame.Header.SampledAtMs, isMovingToSafety: true));

            var slot = radarBuffer.BeginWrite();
            slot.SetTiming(frame.Header.SampledAtMs, frame.Header.SampledAtMs / 1000f);
            slot.SetPlanFromSolver(in solverResult, ReadOnlySpan<Vector2>.Empty, groundY: 0f);
            slot.SetStatsFromSolver(in solverResult, PartyPlayMode.NpcTrustMode);
            radarBuffer.CommitWrite();
        }
    }
}
