using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using Xunit;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using MemApiNativeActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using MemApiResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 在 <see cref="SimulatedCombatWorld"/> 的真实动作队列 / GCD / 战果落地延迟上验证延迟补偿设置：
/// 排队窗口、优化 GCD 偏移（含帧间隔余量）、延迟补偿对插槽的真实影响，以及能力技确认栅栏开关。
/// </summary>
public sealed class LatencyCompensationSimulationTests
{
    [Fact]
    public void GcdQueueWindowAndOptimizedOffsetKeepTheSameSimulatedGcdCadence()
    {
        var baseline = RunGcdCadenceSimulation(queueWindowMs: 450, optimize: false);
        var shortened = RunGcdCadenceSimulation(queueWindowMs: 300, optimize: false);
        var optimized = RunGcdCadenceSimulation(queueWindowMs: 450, optimize: true);

        // 三种窗口都必须在同一个 GCD 边界放行下一发，不能因为缩短提前量而丢 GCD。
        long[] expectedFires = [0, 2_500, 5_000, 7_500];
        Assert.Equal(expectedFires, baseline.Fires);
        Assert.Equal(expectedFires, shortened.Fires);
        Assert.Equal(expectedFires, optimized.Fires);

        // 30 FPS（33ms 帧）下：默认 450ms 窗口 2079ms 入队，300ms 窗口 2211ms，优化偏移 + 帧间隔 2475ms。
        Assert.Equal([0L, 2_079L, 4_554L, 7_062L], baseline.Requests);
        Assert.Equal([0L, 2_211L, 4_719L, 7_227L], shortened.Requests);
        Assert.Equal([0L, 2_475L, 4_983L, 7_458L], optimized.Requests);
        Assert.True(baseline.Requests[1] < shortened.Requests[1]);
        Assert.True(shortened.Requests[1] < optimized.Requests[1]);
    }

    [Fact]
    public void LatencyCompensationSettingChangesSimulatedWeaveCapacity()
    {
        var lowLatency = RunWeaveCapacitySimulation(latencyMs: 80);
        var highLatency = RunWeaveCapacitySimulation(latencyMs: 500);

        // 低延迟：GCD + 3 个 oGCD 都能在同一个 3 秒 GCD 内提交。
        Assert.Equal([0L, 608L, 1_216L, 1_824L], lowLatency);
        // 高延迟：第三个 oGCD 被插槽容量挡住；到 2.5 秒观察窗结束时只有 GCD + 前两个 oGCD。
        Assert.Equal([0L, 608L, 1_216L], highLatency);
    }

    [Fact]
    public void IgnoreAbilityAckBarrierLetsSecondOgcdRunWhileServerConfirmationIsPending()
    {
        var withBarrier = RunOgcdBarrierSimulation(ignoreAbilityAck: false);
        var withoutBarrier = RunOgcdBarrierSimulation(ignoreAbilityAck: true);

        // GCD 仍会等待自己的 ActionEffect（750ms），所以第一个 oGCD 同时刻提交。
        // 默认栅栏：第二个 oGCD 要等第一个 oGCD 的回包落地，1504ms 才提交。
        Assert.Equal([0L, 752L, 1_504L], withBarrier);
        // 关闭能力技栅栏：第一个 oGCD 的 600ms 动画锁在 1360ms 结束即可提交第二个，早 144ms。
        Assert.Equal([0L, 752L, 1_360L], withoutBarrier);
        Assert.True(withBarrier[2] - withoutBarrier[2] >= 100,
            $"expected the ack barrier to delay the second oGCD, got {withBarrier[2]}ms vs {withoutBarrier[2]}ms");
    }

    [Fact]
    public async Task ConfiguredLatencySettingsFlowThroughRealHostIntoSimulatedWorld()
    {
        var baseline = await RunHostSimulationAsync(queueWindowMs: 450, optimize: false);
        var shortened = await RunHostSimulationAsync(queueWindowMs: 300, optimize: false);
        var optimized = await RunHostSimulationAsync(queueWindowMs: 450, optimize: true);

        long[] expectedFires = [0, 2_500, 5_000, 7_500];
        Assert.Equal(expectedFires, baseline.Fires);
        Assert.Equal(expectedFires, shortened.Fires);
        Assert.Equal(expectedFires, optimized.Fires);
        // 真实宿主还会经过模拟世界的原生 CanQueueGcd 校验（450ms 前瞻），与配置的 450ms 上限一致。
        Assert.Equal([0L, 2_079L, 4_554L, 7_062L], baseline.Requests);
        Assert.Equal([0L, 2_211L, 4_719L, 7_227L], shortened.Requests);
        Assert.Equal([0L, 2_475L, 4_983L, 7_458L], optimized.Requests);
    }

    [Fact]
    public async Task HighLatencySettingsFlowThroughRealHostIntoSimulatedWorld()
    {
        var withBarrier = await RunHostHighLatencySimulationAsync(ignoreAbilityAck: false);
        var withoutBarrier = await RunHostHighLatencySimulationAsync(ignoreAbilityAck: true);

        Assert.Equal([(8001u, 0L), (8002u, 752L), (8003u, 1_504L)], withBarrier);
        Assert.Equal([(8001u, 0L), (8002u, 752L), (8003u, 1_360L)], withoutBarrier);
    }

    [Fact]
    public async Task LatencyCompensationSettingFlowsThroughRealHostIntoSimulatedWorld()
    {
        var lowLatency = await RunHostWeaveCapacitySimulationAsync(latencyMs: 80);
        var highLatency = await RunHostWeaveCapacitySimulationAsync(latencyMs: 500);

        Assert.Equal([0L, 608L, 1_216L, 1_824L], lowLatency);
        Assert.Equal([0L, 608L, 1_216L], highLatency);
    }

    private static async Task<(List<long> Requests, List<long> Fires)> RunHostSimulationAsync(int queueWindowMs, bool optimize)
    {
        SimAction[] actions = [
            new("sim.gcd", 7001, ContractActionKind.Gcd, SimulatedActionSpec.Gcd(7001, recastMs: 2_500, rangeYalms: 25))
        ];
        var result = await RunHostScenarioAsync(
            actions,
            effectLandDelayMs: 0,
            frameMs: 33,
            frameCount: 250,
            settings =>
            {
                settings.GcdQueueWindowMs = queueWindowMs;
                settings.OptimizeGcdOffset = optimize;
                settings.GcdOffsetMs = 10;
            },
            catalog => new RepeatingGcdRotation(catalog, JobId.Monk, BuildIntents(actions)[0]));
        var requests = result.Attempts
            .Where(attempt => attempt.ActualId == 7001)
            .Select(attempt => attempt.SubmittedAtMs)
            .ToList();
        var fires = result.UseLog
            .Where(entry => entry.ActionId == 7001)
            .Select(entry => entry.AtMs)
            .ToList();
        return (requests, fires);
    }

    private static async Task<List<(uint ActionId, long AtMs)>> RunHostHighLatencySimulationAsync(bool ignoreAbilityAck)
    {
        SimAction[] actions = [
            new("sim.gcd", 8001, ContractActionKind.Gcd, SimulatedActionSpec.Gcd(8001, recastMs: 3_000, rangeYalms: 25)),
            new("sim.ogcd.1", 8002, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(8002, recastMs: 30_000, rangeYalms: 25)),
            new("sim.ogcd.2", 8003, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(8003, recastMs: 30_000, rangeYalms: 25))
        ];
        var result = await RunHostScenarioAsync(
            actions,
            effectLandDelayMs: 750,
            frameMs: 16,
            frameCount: 160,
            settings => settings.IgnoreAbilityServerAck = ignoreAbilityAck,
            catalog => new SequenceRotation(catalog, BuildIntents(actions)));
        return result.Attempts
            .Select(attempt => (attempt.ActualId, attempt.SubmittedAtMs))
            .ToList();
    }

    private static async Task<List<long>> RunHostWeaveCapacitySimulationAsync(float latencyMs)
    {
        SimAction[] actions = [
            new("sim.gcd", 8101, ContractActionKind.Gcd, SimulatedActionSpec.Gcd(8101, recastMs: 3_000, rangeYalms: 25)),
            new("sim.ogcd.1", 8102, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(8102, recastMs: 30_000, rangeYalms: 25)),
            new("sim.ogcd.2", 8103, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(8103, recastMs: 30_000, rangeYalms: 25)),
            new("sim.ogcd.3", 8104, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(8104, recastMs: 30_000, rangeYalms: 25))
        ];
        var result = await RunHostScenarioAsync(
            actions,
            effectLandDelayMs: 0,
            frameMs: 16,
            frameCount: 160,
            settings =>
            {
                settings.LatencyCompensationMs = (int)latencyMs;
                settings.AllowTripleWeave = true;
            },
            catalog => new SequenceRotation(catalog, BuildIntents(actions)));
        return result.Attempts.Select(attempt => attempt.SubmittedAtMs).ToList();
    }

    private static async Task<(List<ActionAttempt> Attempts, List<(long AtMs, uint ActionId)> UseLog)> RunHostScenarioAsync(
        SimAction[] actions,
        long effectLandDelayMs,
        int frameMs,
        int frameCount,
        Action<CombatRoutineSettings> configureSettings,
        Func<ActionCatalog, IRotationCallbackHost> createRotation)
    {
        var world = NewCombatWorld(effectLandDelayMs);
        world.SetPlayer(SimulatedPlayer.Default with
        {
            Job = JobId.Monk,
            Level = 100,
            Role = JobRole.MeleeDps,
            CurrentMp = 10_000,
            MaxMp = 10_000
        });
        world.DeclareRange(actions.Select(action => action.Spec).ToArray());
        var targetId = SeedTarget(world);
        world.SetCurrentTarget(targetId);
        world.SetUserTargetObservation(TargetObservationOrigin.User, targetId, CombatEntityCategory.Hostile);

        var settings = new CombatRoutineSettings();
        configureSettings(settings);
        var config = new Configuration
        {
            Probe = new ProbeSettings { Enabled = false },
            CombatRoutine = settings
        };
        config.TargetSelector.Enabled = false;
        var auras = CombatRoutineServiceStubs.Aura();
        using var combat = new CombatRoutineService(
            world,
            auras,
            CombatRoutineServiceStubs.Client(),
            world,
            config,
            CombatRoutineServiceStubs.PluginInterface(),
            new EncounterTimelineLoader(),
            null,
            new WorldProbe(config, world, auras));

        var catalog = BuildCatalog(actions);
        using var rotation = createRotation(catalog);
        using var directory = new TemporaryDirectory();
        var ui = new RotationUiService();
        var identity = new RotationIdentity(new("test"), new("latency-e2e"));
        await using var session = ui.CreateSession(
            identity,
            rotation.SessionKey,
            directory.Path,
            new RotationUi([], [], []),
            new HashSet<string>());
        ((ICombatRoutineHost)combat).SetCurrentRotation(
            new LoadedRotation("latency-e2e", "latency-e2e.dll", rotation, session, identity, rotation.SessionKey));
        combat.IsEnabled = true;

        var dispatcher = new RecordingDispatcher();
        var hotkeys = new CombatRoutineHotkeys(ui, dispatcher, new RecordingInput
        {
            State = new(IsFocused: true, IsTyping: false, IsPaused: false, InCombat: true,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false),
        }, new HotkeyCapture());
        var timeline = new TimelineInterpreter();

        for (var frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            if (frameIndex > 0)
                world.Advance(frameMs);
            combat.ProcessFrame(hotkeys, timeline, dispatcher);
        }

        return (combat.Snapshot.Attempts.ToList(), world.UseLog.ToList());
    }

    private static (List<long> Requests, List<long> Fires) RunGcdCadenceSimulation(int queueWindowMs, bool optimize)
    {
        const uint gcdId = 3001;
        const int frameMs = 33;
        var world = NewCombatWorld(0);
        world.DeclareRange([
            SimulatedActionSpec.Gcd(gcdId, recastMs: 2_500, rangeYalms: 25)
        ]);
        var targetId = SeedTarget(world);
        var publisher = new CombatFramePublisher(world, new TargetMemory(), eventCapacity: 64);
        var scheduler = new CombatScheduler();
        var gcdKey = new ActionCatalogKey("sim.gcd");
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(gcdKey, ContractActionKind.Gcd, gcdId, ActionTargetCompatibility.Hostile, false)
        ]);
        using var rotation = new RepeatIntentRotation(catalog, "gcd",
            new ActionIntent(gcdKey, ContractActionKind.Gcd, ActionLane.Gcd,
                AEAssist4.CombatRoutine.Contracts.ActionTarget.CurrentTarget, Source: "test"));
        scheduler.InstallPublication(rotation);
        var host = new SimExecutionHost(world, targetId, new Dictionary<string, uint> { [gcdKey.Value] = gcdId });
        var cycles = new GcdCycleTracker();

        for (var frameIndex = 0; frameIndex < 250; frameIndex++)
        {
            if (frameIndex > 0)
                world.Advance(frameMs);
            Assert.True(publisher.TryPublish(frame =>
            {
                var state = BuildState(in frame, world, cycles, frameIndex == 0 ? 0f : frameMs,
                    latencyMs: 80, safetyMarginMs: 100, queueWindowMs, optimize, offsetMs: 10, ignoreAbilityAck: false,
                    allowTriple: false);
                scheduler.ExecuteFrame(in frame, state, host, rotation, enabled: true, paused: false);
            }));
        }

        var requests = scheduler.Attempts
            .Where(attempt => attempt.ActualId == gcdId)
            .Select(attempt => attempt.SubmittedAtMs)
            .ToList();
        var fires = world.UseLog
            .Where(entry => entry.ActionId == gcdId)
            .Select(entry => entry.AtMs)
            .ToList();
        return (requests, fires);
    }

    private static List<long> RunWeaveCapacitySimulation(float latencyMs)
    {
        return RunSequenceSimulation(0, [
            new SimAction("sim.gcd", 5001, ContractActionKind.Gcd, SimulatedActionSpec.Gcd(5001, recastMs: 3_000, rangeYalms: 25)),
            new SimAction("sim.ogcd.1", 5002, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(5002, recastMs: 30_000, rangeYalms: 25)),
            new SimAction("sim.ogcd.2", 5003, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(5003, recastMs: 30_000, rangeYalms: 25)),
            new SimAction("sim.ogcd.3", 5004, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(5004, recastMs: 30_000, rangeYalms: 25))
        ], latencyMs, ignoreAbilityAck: false);
    }

    private static List<long> RunOgcdBarrierSimulation(bool ignoreAbilityAck)
    {
        return RunSequenceSimulation(750, [
            new SimAction("sim.gcd", 6001, ContractActionKind.Gcd, SimulatedActionSpec.Gcd(6001, recastMs: 3_000, rangeYalms: 25)),
            new SimAction("sim.ogcd.1", 6002, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(6002, recastMs: 30_000, rangeYalms: 25)),
            new SimAction("sim.ogcd.2", 6003, ContractActionKind.Ogcd, SimulatedActionSpec.Ogcd(6003, recastMs: 30_000, rangeYalms: 25))
        ], latencyMs: 80, ignoreAbilityAck);
    }

    private static List<long> RunSequenceSimulation(
        long effectLandDelayMs,
        SimAction[] actions,
        float latencyMs,
        bool ignoreAbilityAck)
    {
        const int frameMs = 16;
        var world = NewCombatWorld(effectLandDelayMs);
        world.DeclareRange(actions.Select(action => action.Spec).ToArray());
        var targetId = SeedTarget(world);
        var publisher = new CombatFramePublisher(world, new TargetMemory(), eventCapacity: 64);
        var scheduler = new CombatScheduler();
        var catalog = BuildCatalog(actions);
        using var rotation = new SequenceRotation(catalog, BuildIntents(actions));
        scheduler.InstallPublication(rotation);
        var host = new SimExecutionHost(world, targetId,
            actions.ToDictionary(action => action.Key, action => action.Id, StringComparer.Ordinal));
        var cycles = new GcdCycleTracker();

        for (var frameIndex = 0; frameIndex < 160; frameIndex++)
        {
            if (frameIndex > 0)
                world.Advance(frameMs);
            Assert.True(publisher.TryPublish(frame =>
            {
                var state = BuildState(in frame, world, cycles, frameIndex == 0 ? 0f : frameMs,
                    latencyMs, safetyMarginMs: 100, queueWindowMs: 450, optimize: false, offsetMs: 10,
                    ignoreAbilityAck, allowTriple: true);
                scheduler.ExecuteFrame(in frame, state, host, rotation, enabled: true, paused: false);
            }));
        }

        return scheduler.Attempts.Select(attempt => attempt.SubmittedAtMs).ToList();
    }

    private readonly record struct SimAction(string Key, uint Id, ContractActionKind Kind, SimulatedActionSpec Spec);

    private static ActionCatalog BuildCatalog(SimAction[] actions) => new(actions
        .Select(action => new ActionCatalogEntry(
            new ActionCatalogKey(action.Key), action.Kind, action.Id, ActionTargetCompatibility.Hostile, false))
        .ToArray());

    private static ActionIntent[] BuildIntents(SimAction[] actions) => actions
        .Select(action => new ActionIntent(
            new ActionCatalogKey(action.Key),
            action.Kind,
            action.Kind == ContractActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd,
            AEAssist4.CombatRoutine.Contracts.ActionTarget.CurrentTarget,
            Source: "test"))
        .ToArray();

    private static SimulatedCombatWorld NewCombatWorld(long effectLandDelayMs)
    {
        var world = new SimulatedCombatWorld { EffectLandDelayMs = effectLandDelayMs };
        world.SetEncounter(world.Encounter with
        {
            InCombat = true,
            IsPvp = false,
            DutyState = DutyState.InProgress,
            IsDutyStarted = true
        });
        return world;
    }

    private static ulong SeedTarget(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadCurrentTarget(out var currentTarget));
        Assert.NotNull(currentTarget.ObjectId);
        var targetId = currentTarget.ObjectId!.Value;
        var enemy = CombatRoutineServiceFixture.Enemy(targetId, 100) with
        {
            InCombat = true,
            PositionYalms = new(1, 0, 0)
        };
        if (world.TryReadLiveEntity(world.Player.ObjectId, out var player))
            world.SetEntities([new(player, "Player"), new(enemy, "Boss")]);
        else
            world.SetEntities([new(enemy, "Boss")]);
        return targetId;
    }

    private static ExecutionHostState BuildState(
        in CombatFrame frame,
        SimulatedCombatWorld world,
        GcdCycleTracker cycles,
        float frameIntervalMs,
        float latencyMs,
        float safetyMarginMs,
        int queueWindowMs,
        bool optimize,
        int offsetMs,
        bool ignoreAbilityAck,
        bool allowTriple)
    {
        var gcdRemaining = world.GetRemainingGCDMs();
        var gcdDuration = world.GetGCDDurationMs();
        return new ExecutionHostState(
            frame.Header.SampledAtMs,
            world.Player.ObjectId,
            gcdRemaining,
            gcdDuration,
            world.AnimationLock,
            false,
            LatencyMs: latencyMs,
            SafetyMarginMs: safetyMarginMs,
            GcdCycle: cycles.Advance(frame.Header.SampledAtMs, gcdRemaining, gcdDuration),
            AllowTripleWeave: allowTriple)
        {
            GcdQueueWindowMs = queueWindowMs,
            OptimizeGcdOffset = optimize,
            GcdOffsetMs = offsetMs,
            IgnoreOgcdAckBarrier = ignoreAbilityAck,
            FrameIntervalMs = frameIntervalMs
        };
    }

    private sealed class SimExecutionHost(
        SimulatedCombatWorld world,
        ulong targetId,
        IReadOnlyDictionary<string, uint> actions) : IActionExecutionHost
    {
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame)
            => new(ContractErrorCode.None, actions[intent.ActionKey.Value],
                MemApiResolvedActionTarget.ForObjectId(targetId));

        public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, MemApiResolvedActionTarget target)
            => ContractErrorCode.None;

        public bool Request(ActionIntent intent, uint actualId, MemApiResolvedActionTarget target)
            => world.TryUseAction(actualId, MemApiNativeActionKind.Action, target).Succeeded;
    }

    private sealed class RepeatIntentRotation(
        ActionCatalog catalog,
        string resolverKey,
        ActionIntent intent) : IRotationCallbackHost
    {
        public string Name => "repeat";
        public string Author => "test";
        public ActionCatalog ActionCatalog => catalog;
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new(resolverKey, ResolverLane.Gcd)];
        public ResolverResult Resolve(ICombatFrame frame, string key, long epoch)
            => string.Equals(key, resolverKey, StringComparison.Ordinal)
                ? ResolverResult.Execute(intent)
                : ResolverResult.NoDecision;
        public void Dispose() { }
    }

    private sealed class RepeatingGcdRotation(
        ActionCatalog catalog,
        JobId job,
        ActionIntent intent) : IRotationCallbackHost
    {
        public string Name => "latency-e2e";
        public string Author => "test";
        public IReadOnlyList<JobId> SupportedJobs => [job];
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("gcd", ResolverLane.Gcd)];
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("latency-e2e");
        public ActionCatalog ActionCatalog => catalog;
        public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
            => string.Equals(resolverKey, "gcd", StringComparison.Ordinal)
                ? ResolverResult.Execute(intent)
                : ResolverResult.NoDecision;
        public void Dispose() { }
    }

    private sealed class SequenceRotation(ActionCatalog catalog, ActionIntent[] sequence) : IRotationCallbackHost
    {
        private int _index;
        public string Name => "sequence";
        public string Author => "test";
        public IReadOnlyList<JobId> SupportedJobs => [JobId.Monk];
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("latency-e2e-sequence");
        public ActionCatalog ActionCatalog => catalog;
        public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
            [new("ogcd", ResolverLane.Ogcd), new("gcd", ResolverLane.Gcd)];
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            if (_index >= sequence.Length)
                return ResolverResult.NoDecision;
            var next = sequence[_index];
            var lane = next.Lane == ActionLane.Gcd ? "gcd" : "ogcd";
            if (!string.Equals(resolverKey, lane, StringComparison.Ordinal))
                return ResolverResult.NoDecision;
            _index++;
            return ResolverResult.Execute(next);
        }
        public void Dispose() { }
    }
}
