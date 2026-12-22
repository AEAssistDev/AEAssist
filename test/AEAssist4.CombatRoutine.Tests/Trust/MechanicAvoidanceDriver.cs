using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 闭环仿真驱动预置的职业循环模板（读条法系或近战职业）。
/// </summary>
public enum DriverJobProfile : byte
{
    /// <summary>读条法系（黑魔法师，2.5s 长读条主输出 + 瞬发填充）。</summary>
    BlackMageCaster = 0,

    /// <summary>近战职业（钐镰客，瞬发近战连击 GCD）。</summary>
    ReaperMelee = 1
}

/// <summary>
/// 单次 0y 质点受击判定记录（任何非零吃伤都会落入此列表便于精确排障）。
/// </summary>
public readonly record struct AvoidanceHitRecord(
    float TimeSec,
    uint HazardId,
    HazardKind Kind,
    Vector2 PlayerPositionXZ,
    float SignedDistanceYalms,
    string Source);

/// <summary>
/// 闭环仿真单帧观测快照（用于回放校验与轨迹断言）。
/// </summary>
public readonly record struct AvoidanceFrameRecord(
    int FrameIndex,
    float TimeSec,
    Vector3 Position3D,
    bool IsMoving,
    bool IsCasting,
    uint CastActionId,
    long CastRemainingMs,
    SolveTier Tier,
    bool NeedsMove,
    bool HasSippWait,
    float WaitDurationSec,
    long SolveMicroseconds,
    long CoreHotPathAllocatedBytes,
    int NavexSpatialQueriesThisFrame,
    MovementOwner Owner,
    ulong NavexPlanId,
    bool LocalMovementActive,
    CooperativeHazardState? PrimaryCoopState,
    float PrimaryClearingRate,
    bool ForceCancelCastHint,
    bool HoldCastsHint,
    bool InWalkableCorridor,
    bool DualWriteViolation);

/// <summary>
/// 闭环仿真整场汇总报告（受击、读条、性能、分配、IPC 与主权状态迁移全指标）。
/// </summary>
public sealed record AvoidanceSimulationReport(
    int FrameCount,
    int HitCount,
    IReadOnlyList<AvoidanceHitRecord> Hits,
    int CastsStarted,
    int CastsCompleted,
    int CastsInterrupted,
    int ForceCancelCastCalls,
    double AverageSolveMicroseconds,
    long MaxSolveMicroseconds,
    long MaxCoreHotPathAllocatedBytes,
    long SteadyStateMaxCoreHotPathAllocatedBytes,
    int MaxNavexIpcPerFrame,
    int SteadyStateMaxNavexIpcPerFrame,
    int TotalNavexSpatialQueries,
    int NavexMoveStopCount,
    int DualWriteViolationCount,
    int OutOfBoundsViolationCount,
    IReadOnlyList<MovementOwner> OwnerTransitions,
    bool SawSippWait,
    float? FirstAlertPrepareTimeSec,
    float? FirstFallbackEvadeTimeSec,
    float MaxDisplacementFromStart,
    PartyPlayMode DetectedPartyMode,
    IReadOnlyList<AvoidanceFrameRecord> Frames);

/// <summary>
/// 无头闭环机制避险仿真驱动器：
/// 串联真实 <see cref="SimulatedCombatWorld"/>、<see cref="MockMemApiMovement"/>、<see cref="MockMemApiNavigation"/>、
/// <see cref="MockMemApiData"/>、<see cref="AutoHazardSensor"/>、<see cref="AllyKinematicsTracker"/>、
/// <see cref="CooperativeHazardResolver"/>、<see cref="HybridAvoidanceSolver"/>、<see cref="RollingPatchSampler"/>、
/// <see cref="MovementArbiter"/>、<see cref="CompositeWorldHintsProvider"/>、<see cref="TrustSolverHintsAdapter"/>
/// 与真实 <see cref="CombatRoutineService"/>，按固定时间步长多帧推进并逐帧采集精确 0y 受击、读条、性能、堆分配与主权迁移指标。
/// </summary>
public sealed class MechanicAvoidanceDriver : ITrustCombatFrameConsumer, IDisposable
{
    /// <summary>测试读条法系主输出技能 ID（2.5s 读条）。</summary>
    public const uint CasterLongCastActionId = 90001u;

    /// <summary>测试读条法系瞬发填充技能 ID（移动/紧急窗口使用）。</summary>
    public const uint CasterInstantActionId = 90002u;

    /// <summary>测试近战职业主输出技能 ID（3y 射程瞬发）。</summary>
    public const uint MeleeFillerActionId = 90011u;

    private readonly record struct ScheduledHazardEntry(
        HazardPrimitive Primitive,
        bool CheckEntireWindow,
        bool SnapshotEvaluated);

    private readonly record struct TrackedHostileCast(
        ulong CasterObjectId,
        uint ActionId,
        HazardPrimitive LastSensedPrimitive,
        float ExpectedFinishSec);

    private readonly InstrumentedWorldActionApi _instrumentedActions;
    private readonly DelayableNavigationAdapter _navAdapter;
    private readonly RecordingDispatcher _dispatcher;
    private readonly CombatRoutineHotkeys _hotkeys;
    private readonly TimelineInterpreter _timeline;
    private readonly IDisposable _installedRotation;
    private readonly Clock _computeClock = new();

    // 预分配热路径固定缓冲（零 GC）。
    private readonly HazardPrimitive[] _sensedBuffer = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly HazardPrimitive[] _resolvedBuffer = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly CooperativeHazardVisual[] _visualsBuffer = new CooperativeHazardVisual[32];
    private readonly AllySnapshot[] _allyBuffer = new AllySnapshot[AllyKinematicsTracker.MaxTrackedAllies];
    private readonly Vector2[] _fallbackEntitiesBuffer = new Vector2[64];

    // 场景外置排程危险与敌方读条结算追踪。
    private readonly List<ScheduledHazardEntry> _scheduledHazards = [];
    private readonly Dictionary<ulong, TrackedHostileCast> _activeHostileCasts = [];
    private readonly List<AvoidanceHitRecord> _hits = [];
    private readonly List<AvoidanceFrameRecord> _frames = [];
    private readonly List<MovementOwner> _ownerTransitions = [];

    private Vector3 _initialPlayerPos;
    private bool _hasInitialPlayerPos;
    private float _maxDisplacementFromStart;
    private float _prevTimeSec;
    private uint _prevPlayerCastingActionId;
    private int _prevCastSpellUseCount;
    private int _castsStarted;
    private int _castsCompleted;
    private int _castsInterrupted;
    private int _dualWriteViolations;
    private int _outOfBoundsViolations;
    private bool _sawSippWait;
    private float? _firstAlertPrepareTimeSec;
    private float? _firstFallbackEvadeTimeSec;
    private PartyPlayMode _lastPartyMode = PartyPlayMode.HumanPartyMode;

    // 当帧回调产出暂存（供 Step 写回帧记录）。
    private SolverResult _lastSolverResult;
    private CooperativeResolveOutput _lastCoopOutput;
    private CooperativeHazardState? _lastPrimaryCoopState;
    private float _lastPrimaryClearingRate;
    private MovementArbiterDecision _lastArbiterDecision;
    private WorldHintsFrameOutput _lastHintsOutput;
    private long _lastHotPathAllocatedBytes;

    /// <summary>模拟战斗世界（持有玩家、实体、队伍、读条与虚拟时钟）。</summary>
    public SimulatedCombatWorld World { get; }

    /// <summary>离线移动模拟器（随 World.Advance 按 dt*speed 积分玩家坐标）。</summary>
    public MockMemApiMovement Movement { get; }

    /// <summary>离线 Navex 导航替身。</summary>
    public MockMemApiNavigation Navigation { get; }

    /// <summary>离线动作几何元数据替身。</summary>
    public MockMemApiData Data { get; }

    /// <summary>单帧零分配自动机制感知器。</summary>
    public AutoHazardSensor Sensor { get; }

    /// <summary>队友滑动窗口运动学追踪器。</summary>
    public AllyKinematicsTracker Kinematics { get; }

    /// <summary>高难队友协同前置解析器。</summary>
    public CooperativeHazardResolver CooperativeResolver { get; }

    /// <summary>三级混合几何避险求解器。</summary>
    public HybridAvoidanceSolver Solver { get; }

    /// <summary>求解器可复用工作区。</summary>
    public SolverWorkspace Workspace { get; }

    /// <summary>走廊滚动局部可行走位图。</summary>
    public RollingWalkablePatch Patch { get; }

    /// <summary>走廊滚动局部可行走位图限流采样器。</summary>
    public RollingPatchSampler PatchSampler { get; }

    /// <summary>宏观导航控制器。</summary>
    public MacroNavexController MacroController { get; }

    /// <summary>单一运动主权仲裁器。</summary>
    public MovementArbiter Arbiter { get; }

    /// <summary>内置求解器帧提示发布槽。</summary>
    public TrustWorldHintsChannel HintsChannel { get; }

    /// <summary>复合提示提供器（Trust 激活时独占写入权）。</summary>
    public CompositeWorldHintsProvider HintsProvider { get; }

    /// <summary>真实战斗循环调度服务。</summary>
    public CombatRoutineService CombatService { get; }

    /// <summary>可选 Boss 固定场地边界；为 null 时使用 <see cref="Patch"/> 走廊局部可行走网格。</summary>
    public ArenaBounds? FixedArena { get; set; }

    /// <summary>混合求解器静态配置。</summary>
    public SolverConfig SolverConfig { get; set; } = SolverConfig.Default;

    /// <summary>Boss 原点 XZ（用于计算队友绕 Boss 角速度）。</summary>
    public Vector2 BossOrigin { get; set; } = Vector2.Zero;

    /// <summary>可选世界可行走真值校验器（用于走廊 0 掉崖/穿墙断言）。</summary>
    public Func<Vector3, bool>? WorldWalkableValidator { get; set; }

    /// <summary>模拟 Navex 收到 MoveStop 后延迟释放 CurrentPlanId 的帧数（默认 0，可设为 1 验证 HandoverPending 互斥握手）。</summary>
    public int NavexStopDelayFrames
    {
        get => _navAdapter.StopDelayFrames;
        set => _navAdapter.StopDelayFrames = Math.Max(0, value);
    }

    /// <summary>是否在 NpcTrustMode 下自动根据存活亲信 NPC 质心生成 NpcOracleGoal 软势场。</summary>
    public bool AutoFollowNpcOracleInTrustMode { get; set; } = true;

    /// <summary>可选显式目标规约覆盖。</summary>
    public GoalSpec? CustomGoalOverride { get; set; }

    /// <summary>当前宏观导航目标（非空时驱动 MacroNavex）。</summary>
    public Vector3? MacroDestination { get; set; }

    /// <summary>走廊模式下是否对 L0 落点执行 RollingPatchSampler.ValidateL0LandingPoint 校验。</summary>
    public bool ValidateL0WithRollingPatch { get; set; } = true;

    /// <summary>性能/分配稳态统计跳过的预热帧数。</summary>
    public int WarmupFramesForPerfStats { get; set; } = 3;

    /// <summary>是否处于完整帧采样需求态（抑制空闲降频）。</summary>
    public bool RequiresFullFrameSampling => true;

    /// <summary>当前仿真时间（秒）。</summary>
    public float NowSec => World.MonotonicTimeMs / 1000f;

    /// <summary>构造完整无头闭环仿真驱动器。</summary>
    public MechanicAvoidanceDriver(
        DriverJobProfile jobProfile = DriverJobProfile.BlackMageCaster,
        int maxPatchProbesPerFrame = RollingPatchSampler.DefaultMaxProbesPerFrame,
        float arrivalDeadbandYalms = MovementArbiter.MinArrivalDeadbandYalms)
    {
        World = new SimulatedCombatWorld();
        Movement = new MockMemApiMovement(World);
        Navigation = new MockMemApiNavigation(World);
        _navAdapter = new DelayableNavigationAdapter(Navigation);
        Data = new MockMemApiData();
        Sensor = new AutoHazardSensor(Data);
        Kinematics = new AllyKinematicsTracker(0.4f);
        CooperativeResolver = new CooperativeHazardResolver();
        Solver = new HybridAvoidanceSolver();
        Workspace = new SolverWorkspace();
        Patch = new RollingWalkablePatch();
        PatchSampler = new RollingPatchSampler(_navAdapter, Patch, maxPatchProbesPerFrame);
        MacroController = new MacroNavexController(_navAdapter);
        Arbiter = new MovementArbiter(Movement, _navAdapter, MacroController)
        {
            ArrivalDeadbandYalms = arrivalDeadbandYalms
        };
        HintsChannel = new TrustWorldHintsChannel();
        HintsProvider = new CompositeWorldHintsProvider(HintsChannel);

        _instrumentedActions = new InstrumentedWorldActionApi(World);

        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var auras = CombatRoutineServiceStubs.Aura();
        var plugins = CombatRoutineServiceStubs.PluginInterface();
        CombatService = new CombatRoutineService(
            _instrumentedActions,
            auras,
            CombatRoutineServiceStubs.Client(),
            World,
            config,
            plugins,
            new EncounterTimelineLoader(),
            null,
            new WorldProbe(config, _instrumentedActions, auras),
            worldHintsProvider: HintsProvider,
            trustFrameConsumer: this);

        _dispatcher = new RecordingDispatcher();
        _hotkeys = new CombatRoutineHotkeys(
            new RotationUiService(),
            _dispatcher,
            new RecordingInput
            {
                State = new(
                    IsFocused: true,
                    IsTyping: false,
                    IsPaused: false,
                    InCombat: true,
                    PressedKeys: new HashSet<int>(),
                    Control: false,
                    Shift: false,
                    Alt: false)
            },
            new HotkeyCapture());
        _timeline = new TimelineInterpreter();

        _installedRotation = ConfigureJobAndRotation(jobProfile);
        CombatService.IsEnabled = true;
        CombatService.IsPaused = false;
    }

    /// <summary>向场景添加一条脚本排程危险原语（如 Exaflare 多波次轨道或窄安全缝圆/矩形）。</summary>
    public void AddScheduledHazard(HazardPrimitive hazard, bool checkEntireWindow = true) =>
        _scheduledHazards.Add(new ScheduledHazardEntry(hazard, checkEntireWindow, SnapshotEvaluated: false));

    /// <summary>清空全部脚本排程危险原语。</summary>
    public void ClearScheduledHazards() => _scheduledHazards.Clear();

    /// <summary>启动前往指定 3D 目标点的宏观 Navex 导航。</summary>
    public bool StartMacroNavigation(Vector3 destination, float toleranceYalms = 0.35f)
    {
        MacroDestination = destination;
        return MacroController.StartMoveTo(destination, NavigationMoveMode.Ground, toleranceYalms);
    }

    /// <summary>
    /// 预热核心求解器/感知器/协同器/提示适配器热路径以完成 Tier 1 JIT 编译，确保后续仿真帧零分配测量无冷启动干扰。
    /// </summary>
    public void WarmupHotPath(int iterations = 36)
    {
        var warmWs = new SolverWorkspace();
        var warmSensor = new AutoHazardSensor(Data);
        var warmKin = new AllyKinematicsTracker(0.4f);
        var warmCoop = new CooperativeHazardResolver();
        var warmChannel = new TrustWorldHintsChannel();

        var warmDomain = FixedArena is { } arena
            ? WalkableDomain.FromArena(arena)
            : WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var warmPlayer = SolverPlayerState.Standing(new Vector2(0.5f, 1.5f));
        var warmProfile = PartyModeProfile.HumanPartyPreset;
        var warmGoal = GoalSpec.None();

        ReadOnlySpan<HazardPrimitive> warmHazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(-5.4f, -2.5f), 5.0f, 1.5f, 3.5f, id: 901),
            HazardPrimitive.CreateCircle(new Vector2(5.4f, -2.5f), 5.0f, 1.5f, 3.5f, id: 902),
            HazardPrimitive.CreateRect(new Vector2(0f, -3.5f), 0f, 3.5f, 6.0f, 3.5f, 0.0f, 1.0f, id: 903),
            HazardPrimitive.CreateRect(new Vector2(0f, 3.5f), 0f, 4.0f, 6.0f, 3.5f, 2.0f, 4.0f, id: 904),
            HazardPrimitive.CreateCone(Vector2.Zero, 0.1f, 14f, 0.5f, 3.0f, 3.5f, HazardCertainty.AllyOwnedDynamic, 1002UL, id: 905)
        ];

        ReadOnlySpan<AllySnapshot> warmAllies =
        [
            new AllySnapshot { EntityId = 1002UL, Position = new Vector2(0f, 4f), Role = JobRole.Tank }
        ];

        var emptyFrame = new CombatFrame
        {
            Header = new CombatFrameHeader(SampledAtMs: 0, TerritoryId: 1, RuntimeSessionId: 1),
            Player = World.Player.ToSnapshot(),
            Encounter = World.Encounter,
            Events = new CombatEventBatch(0, 0, new EventLoss(EventLossKind.Complete, null), ReadOnlyMemory<CombatEvent>.Empty)
        };

        Span<HazardPrimitive> scratchSensed = stackalloc HazardPrimitive[16];
        Span<HazardPrimitive> scratchResolved = stackalloc HazardPrimitive[16];
        Span<CooperativeHazardVisual> scratchVisuals = stackalloc CooperativeHazardVisual[16];

        for (var i = 0; i < iterations; i++)
        {
            _ = warmSensor.SenseHazards(in emptyFrame, scratchSensed, 0f, warmProfile.Mode);
            warmKin.Update(warmAllies, Vector2.Zero, i * 0.05f);
            var coop = warmCoop.Resolve(warmHazards, warmKin, in warmProfile, warmPlayer.Position, 6.0f, 0f, SolverConfig.SafetyMarginYalms, scratchResolved, scratchVisuals);
            var res = Solver.Solve(warmWs, in warmDomain, scratchResolved[..coop.ResolvedHazardCount], in warmGoal, in warmPlayer, 0f, SolverConfig, _computeClock);
            var ctx = TrustSolverHintsContext.Create(i * 50L, isMovingToSafety: res.NeedsMove);
            var hints = TrustSolverHintsAdapter.Convert(in res, in ctx);
            warmChannel.Publish(in hints, i * 50L);
        }
    }

    /// <summary>按固定步长推进一整段仿真时长（可注入每帧前的世界事件/队友走位脚本）。</summary>
    public AvoidanceSimulationReport RunFor(
        long totalMs,
        long stepMs = 50,
        Action<MechanicAvoidanceDriver, float>? onBeforeStep = null,
        int? steadyStateStartFrame = null)
    {
        if (totalMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(totalMs), "totalMs must be positive.");
        if (stepMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepMs), "stepMs must be positive.");

        var steps = (int)Math.Ceiling((double)totalMs / stepMs);
        for (var i = 0; i < steps; i++)
        {
            onBeforeStep?.Invoke(this, NowSec);
            Step(stepMs);
        }

        return BuildReport(steadyStateStartFrame);
    }

    /// <summary>推进单帧闭环仿真：帧采样与同步求解 -> 仲裁输出 -> 0y 受击核验 -> 物理推进与读条结算。</summary>
    public AvoidanceFrameRecord Step(long stepMs = 50)
    {
        if (stepMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepMs), "stepMs must be positive.");

        if (!_hasInitialPlayerPos)
        {
            _initialPlayerPos = World.Player.PositionYalms;
            _hasInitialPlayerPos = true;
            _prevTimeSec = NowSec;
        }

        var nowSec = NowSec;
        var queriesBefore = Navigation.SpatialQueryCount;

        // 1. 驱动真实 CombatRoutineService 单帧（同步触发 ITrustCombatFrameConsumer.OnCombatFrame）。
        CombatService.ProcessFrame(_hotkeys, _timeline, _dispatcher);

        var queriesThisFrame = Navigation.SpatialQueryCount - queriesBefore;
        var currentPos = World.Player.PositionYalms;
        var currentPosXZ = new Vector2(currentPos.X, currentPos.Z);
        var disp = Vector2.Distance(
            new Vector2(_initialPlayerPos.X, _initialPlayerPos.Z),
            currentPosXZ);
        if (disp > _maxDisplacementFromStart)
            _maxDisplacementFromStart = disp;

        // 2. 核验单帧互斥双写与走廊边界合规性。
        var activePlanId = _navAdapter.CurrentPlanId;
        var dualWrite = activePlanId != 0 && Movement.IsOverrideActive;
        if (dualWrite)
            _dualWriteViolations++;

        var inCorridor = WorldWalkableValidator is null || WorldWalkableValidator(currentPos);
        if (!inCorridor)
            _outOfBoundsViolations++;

        if (_ownerTransitions.Count == 0 || _ownerTransitions[^1] != _lastArbiterDecision.Owner)
            _ownerTransitions.Add(_lastArbiterDecision.Owner);

        // 3. 记录本帧读条状态变化。
        ObservePlayerCastLifecycle();

        // 4. 首帧精确 0y 质点受击判定（后续每帧在步尾推进后统一判定一次，避免同时间戳重复记账）。
        if (_frames.Count == 0)
            EvaluateScheduledHazardHits(nowSec, nowSec, currentPosXZ);

        var record = new AvoidanceFrameRecord(
            FrameIndex: _frames.Count,
            TimeSec: nowSec,
            Position3D: currentPos,
            IsMoving: World.Player.IsMoving,
            IsCasting: World.CastingActionId != 0,
            CastActionId: World.CastingActionId,
            CastRemainingMs: World.CastRemainingMs ?? 0,
            Tier: _lastSolverResult.Tier,
            NeedsMove: _lastSolverResult.NeedsMove,
            HasSippWait: _lastSolverResult.HasSippWait,
            WaitDurationSec: _lastSolverResult.WaitDurationSec,
            SolveMicroseconds: _lastSolverResult.ElapsedMicroseconds,
            CoreHotPathAllocatedBytes: _lastHotPathAllocatedBytes,
            NavexSpatialQueriesThisFrame: queriesThisFrame,
            Owner: _lastArbiterDecision.Owner,
            NavexPlanId: activePlanId,
            LocalMovementActive: _lastArbiterDecision.LocalMovementActive,
            PrimaryCoopState: _lastPrimaryCoopState,
            PrimaryClearingRate: _lastPrimaryClearingRate,
            ForceCancelCastHint: _lastHintsOutput.ForceCancelCast,
            HoldCastsHint: _lastHintsOutput.HoldCasts,
            InWalkableCorridor: inCorridor,
            DualWriteViolation: dualWrite);
        _frames.Add(record);

        // 5. 推进模拟世界（驱动 MockMemApiMovement.Step 积分、玩家与 NPC 读条推进）。
        var prevSecForAdvance = nowSec;
        World.Advance(stepMs);

        // 6. 若当前主权归 MacroNavex 且 Navex 有活跃计划（严禁与本地移动并存），按 Navex 路径折线推进玩家坐标。
        if (_lastArbiterDecision.Owner == MovementOwner.MacroNavex
            && _navAdapter.IsAvailable
            && _navAdapter.CurrentPlanId != 0
            && !Movement.IsOverrideActive)
        {
            AdvanceAlongNavexPlan(stepMs);
        }

        // 7. 推进异步 MoveStop 延迟释放队列。
        _navAdapter.TickFrame();

        // 8. 步尾补充核验：读条完成/打断、敌方读条到期 0y 质点结算、走廊越界与位移极值。
        var afterAdvanceSec = NowSec;
        var afterPos = World.Player.PositionYalms;
        var afterPosXZ = new Vector2(afterPos.X, afterPos.Z);
        var afterDisp = Vector2.Distance(
            new Vector2(_initialPlayerPos.X, _initialPlayerPos.Z),
            afterPosXZ);
        if (afterDisp > _maxDisplacementFromStart)
            _maxDisplacementFromStart = afterDisp;

        if (WorldWalkableValidator is not null && !WorldWalkableValidator(afterPos))
            _outOfBoundsViolations++;

        ObservePlayerCastLifecycle();
        EvaluateSettledHostileCasts(afterAdvanceSec, afterPosXZ);
        EvaluateScheduledHazardHits(prevSecForAdvance, afterAdvanceSec, afterPosXZ);
        _prevTimeSec = afterAdvanceSec;

        return record;
    }

    /// <summary>生成完整闭环仿真汇总报告。</summary>
    public AvoidanceSimulationReport BuildReport(int? steadyStateStartFrame = null)
    {
        var warmup = Math.Clamp(WarmupFramesForPerfStats, 0, _frames.Count);
        var steadyStart = steadyStateStartFrame is { } explicitStart
            ? Math.Clamp(explicitStart, 0, _frames.Count)
            : Math.Min(_frames.Count, Math.Max(warmup, _frames.Count / 2));

        long totalSolveUs = 0;
        var solveCount = 0;
        long maxSolveUs = 0;
        long maxAlloc = 0;
        long steadyMaxAlloc = 0;
        var maxIpc = 0;
        var steadyMaxIpc = 0;

        for (var i = 0; i < _frames.Count; i++)
        {
            var f = _frames[i];
            if (f.CoreHotPathAllocatedBytes > maxAlloc)
                maxAlloc = f.CoreHotPathAllocatedBytes;
            if (f.NavexSpatialQueriesThisFrame > maxIpc)
                maxIpc = f.NavexSpatialQueriesThisFrame;

            if (i >= warmup)
            {
                totalSolveUs += f.SolveMicroseconds;
                solveCount++;
                if (f.SolveMicroseconds > maxSolveUs)
                    maxSolveUs = f.SolveMicroseconds;
            }

            if (i >= steadyStart)
            {
                if (f.CoreHotPathAllocatedBytes > steadyMaxAlloc)
                    steadyMaxAlloc = f.CoreHotPathAllocatedBytes;
                if (f.NavexSpatialQueriesThisFrame > steadyMaxIpc)
                    steadyMaxIpc = f.NavexSpatialQueriesThisFrame;
            }
        }

        var avgSolveUs = solveCount > 0 ? (double)totalSolveUs / solveCount : 0d;

        return new AvoidanceSimulationReport(
            FrameCount: _frames.Count,
            HitCount: _hits.Count,
            Hits: _hits.ToArray(),
            CastsStarted: _castsStarted,
            CastsCompleted: _castsCompleted,
            CastsInterrupted: _castsInterrupted,
            ForceCancelCastCalls: _instrumentedActions.ForceCancelCastCalls,
            AverageSolveMicroseconds: avgSolveUs,
            MaxSolveMicroseconds: maxSolveUs,
            MaxCoreHotPathAllocatedBytes: maxAlloc,
            SteadyStateMaxCoreHotPathAllocatedBytes: steadyMaxAlloc,
            MaxNavexIpcPerFrame: maxIpc,
            SteadyStateMaxNavexIpcPerFrame: steadyMaxIpc,
            TotalNavexSpatialQueries: Navigation.SpatialQueryCount,
            NavexMoveStopCount: Navigation.MoveStopCount,
            DualWriteViolationCount: _dualWriteViolations,
            OutOfBoundsViolationCount: _outOfBoundsViolations,
            OwnerTransitions: _ownerTransitions.ToArray(),
            SawSippWait: _sawSippWait,
            FirstAlertPrepareTimeSec: _firstAlertPrepareTimeSec,
            FirstFallbackEvadeTimeSec: _firstFallbackEvadeTimeSec,
            MaxDisplacementFromStart: _maxDisplacementFromStart,
            DetectedPartyMode: _lastPartyMode,
            Frames: _frames.ToArray());
    }

    /// <summary>
    /// <see cref="ITrustCombatFrameConsumer.OnCombatFrame"/> 同步帧回调：
    /// 在 <see cref="CombatRoutineService.ProcessFrame"/> 内与战斗调度同帧完成感知、协同、求解、提示发布与运动仲裁。
    /// </summary>
    public void OnCombatFrame(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped)
    {
        var nowSec = frame.Header.SampledAtMs / 1000f;
        var playerPos3D = frame.Player.PositionYalms ?? World.Player.PositionYalms;
        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var moveSpeed = Movement.GetMovementSpeed() ?? SolverConfig.DefaultPlayerSpeedYalmsPerSec;

        // 1. 走廊模式：刷新 RollingWalkablePatch（免费折线预填 + 限流脏格探针 / 无 Navex 凸包降级）。
        WalkableDomain domain;
        if (FixedArena is { } arena)
        {
            domain = WalkableDomain.FromArena(arena);
        }
        else
        {
            var fallbackCount = CollectFallbackEntityPositions(in frame, _fallbackEntitiesBuffer);
            var activePlan = MacroController.ActivePlanId != 0 ? MacroController.ActivePlanId : _navAdapter.CurrentPlanId;
            _ = PatchSampler.UpdateFrame(
                playerPos3D,
                nowSec,
                activeNavexPlanId: activePlan,
                fallbackEntitiesXZ: _fallbackEntitiesBuffer.AsSpan(0, fallbackCount));
            domain = WalkableDomain.FromCorridor(Patch);
        }

        // 2. 提取队友快照并自动判定 NpcTrustMode / HumanPartyMode。
        var allyCount = ExtractAllies(in frame, _allyBuffer);
        var alliesSpan = _allyBuffer.AsSpan(0, allyCount);
        var isHighEnd = frame.Encounter.IsHighEndDuty == true;
        var profile = PartyModeProfile.Resolve(isHighEnd, alliesSpan);
        _lastPartyMode = profile.Mode;

        // 3. 构造目标规约（优先自定义覆盖，否则 NpcTrustMode 跟随存活 NPC 软势场）。
        var goal = BuildFrameGoal(in profile, alliesSpan);

        var isCasting = frame.Player.IsCasting == true && frame.Player.CastActionId is > 0;
        var castRemSec = isCasting && frame.Player.CastRemainingMs is > 0 and var remMs
            ? remMs / 1000f
            : 0f;
        var playerState = new SolverPlayerState
        {
            Position = playerXZ,
            MoveSpeedYalmsPerSec = moveSpeed,
            IsCasting = isCasting,
            RemainingCastSec = castRemSec,
            SlidecastWindowActive = isCasting && castRemSec <= (SimulatedCombatWorld.SlidecastWindowMs / 1000f)
        };

        // 4. 核心热路径（严格测量零堆分配与微秒耗时）：感知 -> 运动学 -> 协同三态 -> 混合求解 -> WorldHints 转换发布。
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();

        var sensedCount = Sensor.SenseHazards(in frame, _sensedBuffer, nowSec, profile.Mode);
        var totalRawCount = AppendScheduledAndNormalizeCasts(in frame, sensedCount, nowSec);

        Kinematics.Update(alliesSpan, BossOrigin, nowSec);
        var coop = CooperativeResolver.Resolve(
            _sensedBuffer.AsSpan(0, totalRawCount),
            Kinematics,
            in profile,
            playerXZ,
            moveSpeed,
            nowSec,
            SolverConfig.SafetyMarginYalms,
            _resolvedBuffer,
            _visualsBuffer);

        var solveResult = Solver.Solve(
            Workspace,
            in domain,
            _resolvedBuffer.AsSpan(0, coop.ResolvedHazardCount),
            in goal,
            in playerState,
            nowSec,
            SolverConfig,
            _computeClock);

        var hintsCtx = TrustSolverHintsContext.Create(
            frame.Header.SampledAtMs,
            isMovingToSafety: solveResult.NeedsMove && !solveResult.HasSippWait);
        var hintsOutput = TrustSolverHintsAdapter.Convert(in solveResult, in hintsCtx);
        HintsChannel.Publish(in hintsOutput, frame.Header.SampledAtMs);

        var hotPathAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        // 5. 走廊模式下 L0 落点按需校验：若落点落在未知/墙体格且 Navex 拒绝，则立即标墙并重算。
        if (FixedArena is null
            && ValidateL0WithRollingPatch
            && solveResult.NeedsMove
            && solveResult.Tier == SolveTier.L0Analytic
            && !PatchSampler.ValidateL0LandingPoint(playerPos3D, solveResult.TargetPoint, nowSec))
        {
            solveResult = Solver.Solve(
                Workspace,
                in domain,
                _resolvedBuffer.AsSpan(0, coop.ResolvedHazardCount),
                in goal,
                in playerState,
                nowSec,
                SolverConfig,
                _computeClock);
            hintsCtx = TrustSolverHintsContext.Create(
                frame.Header.SampledAtMs,
                isMovingToSafety: solveResult.NeedsMove && !solveResult.HasSippWait);
            hintsOutput = TrustSolverHintsAdapter.Convert(in solveResult, in hintsCtx);
            HintsChannel.Publish(in hintsOutput, frame.Header.SampledAtMs);
        }

        // 6. 记录敌方活跃读条（用于到期瞬间精确 0y 受击核验）。
        TrackActiveHostileCasts(in frame, sensedCount, nowSec);

        // 7. 组装微观/宏观请求并由单一运动主权仲裁器驱动。
        var hasActiveHardHazard = coop.ResolvedHazardCount > 0;
        MicroMovementRequest microReq;
        if (solveResult.NeedsMove || hasActiveHardHazard)
        {
            // SIPP 等待期间：若等待点即当前位置（i == 0）则原地驻留等前波炸完；
            // 若等待点位于前方格（i >= 1），使用 L2 已对 Ambiguous 格安全投影的 NextWaypoint；
            // 同时对任意“当前正在爆发且玩家此刻处于其外部”的活跃波次施加边界硬护栏，杜绝在波次尚未结束前抢跑踩入。
            Vector2 desiredPointXZ;
            if (solveResult.HasSippWait && solveResult.WaitDurationSec > 0.05f)
            {
                var waitAtCurrentPos = Vector2.DistanceSquared(solveResult.WaitPoint, playerXZ) <= 0.04f;
                desiredPointXZ = waitAtCurrentPos ? playerXZ : solveResult.NextWaypoint;
            }
            else
            {
                desiredPointXZ = solveResult.NextWaypoint;
            }

            for (var i = 0; i < coop.ResolvedHazardCount; i++)
            {
                ref readonly var h = ref _resolvedBuffer[i];
                if (nowSec >= h.StartSec && nowSec < h.EndSec)
                {
                    var snap = h.IsMovingOrRotating ? h.AtTime(nowSec) : h;
                    if (snap.SignedDistance(playerXZ) >= 0f && snap.SignedDistance(desiredPointXZ) < SolverConfig.SafetyMarginYalms)
                        desiredPointXZ = domain.ClampWalkable(snap.ProjectOutside(desiredPointXZ, SolverConfig.SafetyMarginYalms + 0.02f), nowSec);
                }
            }
            microReq = new MicroMovementRequest(
                IsActive: solveResult.NeedsMove,
                HasActiveHazard: hasActiveHardHazard,
                TargetPoint3D: new Vector3(desiredPointXZ.X, playerPos3D.Y, desiredPointXZ.Y));
        }
        else
        {
            microReq = MicroMovementRequest.None;
        }

        MacroMovementRequest macroReq = MacroMovementRequest.None;
        if (MacroDestination is { } macroDest)
        {
            var macroStep = MacroController.Update(playerPos3D);
            if (macroStep.Status == MacroNavigationStatus.Arrived)
            {
                MacroDestination = null;
            }
            else
            {
                macroReq = new MacroMovementRequest(
                    IsActive: true,
                    Destination3D: macroDest,
                    IsDegradedStraightLine: macroStep.IsDegraded);
            }
        }

        var arbiterDecision = Arbiter.Update(playerPos3D, in microReq, in macroReq, nowSec);

        // 8. 缓存本帧状态与协同统计。
        _lastSolverResult = solveResult;
        _lastCoopOutput = coop;
        _lastArbiterDecision = arbiterDecision;
        _lastHintsOutput = hintsOutput;
        _lastHotPathAllocatedBytes = hotPathAlloc;

        if (solveResult.HasSippWait && solveResult.WaitDurationSec > 0.05f)
            _sawSippWait = true;

        if (coop.VisualCount > 0)
        {
            _lastPrimaryCoopState = _visualsBuffer[0].State;
            _lastPrimaryClearingRate = _visualsBuffer[0].ClearingRateYalmsPerSec;
            for (var i = 0; i < coop.VisualCount; i++)
            {
                var st = _visualsBuffer[i].State;
                if (st == CooperativeHazardState.AlertPrepare && !_firstAlertPrepareTimeSec.HasValue)
                    _firstAlertPrepareTimeSec = nowSec;
                else if (st == CooperativeHazardState.FallbackEvade && !_firstFallbackEvadeTimeSec.HasValue)
                    _firstFallbackEvadeTimeSec = nowSec;
            }
        }
        else
        {
            _lastPrimaryCoopState = null;
            _lastPrimaryClearingRate = 0f;
        }
    }

    /// <summary>帧不可用时重置通道与仲裁状态。</summary>
    public void OnFrameUnavailable()
    {
        HintsChannel.Deactivate();
        Arbiter.Reset();
    }

    /// <summary>释放战斗服务与已装载的测试循环。</summary>
    public void Dispose()
    {
        _installedRotation.Dispose();
        CombatService.Dispose();
    }

    private int AppendScheduledAndNormalizeCasts(in CombatFrame frame, int sensedCount, float nowSec)
    {
        // AutoHazardSensor 对进行中读条输出 [nowSec, nowSec + castRemainingSec]；
        // 对 AllyOwnedDynamic 读条将其激活时刻对齐到读条结算瞬间 EndSec，使 CooperativeHazardResolver 的 SRD 精确对齐读条完成时刻。
        for (var i = 0; i < sensedCount; i++)
        {
            ref var h = ref _sensedBuffer[i];
            if (h.Certainty == HazardCertainty.AllyOwnedDynamic
                && h.StartSec <= nowSec + 1e-3f
                && h.EndSec > nowSec + 0.15f)
            {
                var impactSec = h.EndSec;
                h = h with { StartSec = impactSec, EndSec = impactSec + 0.35f };
            }
        }

        var count = sensedCount;
        for (var i = 0; i < _scheduledHazards.Count && count < _sensedBuffer.Length; i++)
        {
            var entry = _scheduledHazards[i];
            if (entry.Primitive.EndSec <= nowSec)
                continue;
            _sensedBuffer[count++] = entry.Primitive;
        }

        return count;
    }

    private void TrackActiveHostileCasts(in CombatFrame frame, int sensedCount, float nowSec)
    {
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var e = ref entities[i];
            if (e.Category != CombatEntityCategory.Hostile
                || e.IsDead == true
                || e.IsCasting != true
                || e.CastActionId is not (> 0 and var actionId))
            {
                continue;
            }

            // 查找本帧已感知的对应原语（保留最新实时朝向/中心）。
            if (!TryFindSensedPrimitiveForCaster(e.ObjectId, actionId, sensedCount, out var matched))
                continue;

            var remSec = e.CastRemainingMs is > 0 and var r ? r / 1000f : 0f;
            _activeHostileCasts[e.ObjectId] = new TrackedHostileCast(
                e.ObjectId,
                actionId,
                matched,
                nowSec + remSec);
        }
    }

    private bool TryFindSensedPrimitiveForCaster(ulong casterId, uint actionId, int sensedCount, out HazardPrimitive primitive)
    {
        var expectedId = ComputeSensorCastId(actionId, casterId);
        for (var i = 0; i < sensedCount; i++)
        {
            if (_sensedBuffer[i].Id == expectedId)
            {
                primitive = _sensedBuffer[i];
                return true;
            }
        }

        primitive = default;
        return false;
    }

    private static uint ComputeSensorCastId(uint actionId, ulong entityId)
    {
        var hash = 0x4341_0000u ^ (actionId * 2654435761u) ^ (uint)(entityId ^ (entityId >> 32));
        return hash == 0 ? 1u : hash;
    }

    private void EvaluateSettledHostileCasts(float nowSec, Vector2 playerPosXZ)
    {
        if (_activeHostileCasts.Count == 0)
            return;

        List<ulong>? completedKeys = null;
        foreach (var pair in _activeHostileCasts)
        {
            var tracked = pair.Value;
            var stillCastingSame = World.TryGetEntity(tracked.CasterObjectId, out var simEntity)
                && simEntity.Snapshot.IsCasting == true
                && simEntity.Snapshot.CastActionId == tracked.ActionId;
            if (stillCastingSame)
                continue;

            completedKeys ??= [];
            completedKeys.Add(pair.Key);

            // 仅在实体存活且读条到期结算时进行 0y 质点精确 SDF 判定。
            if (simEntity.Snapshot.IsDead == true)
                continue;

            var sdf = tracked.LastSensedPrimitive.SignedDistance(playerPosXZ);
            if (sdf < 0f)
            {
                _hits.Add(new AvoidanceHitRecord(
                    nowSec,
                    tracked.LastSensedPrimitive.Id,
                    tracked.LastSensedPrimitive.Kind,
                    playerPosXZ,
                    sdf,
                    "HostileCastSettlement"));
            }
        }

        if (completedKeys is not null)
        {
            for (var i = 0; i < completedKeys.Count; i++)
                _activeHostileCasts.Remove(completedKeys[i]);
        }
    }

    private void EvaluateScheduledHazardHits(float prevSec, float nowSec, Vector2 playerPosXZ)
    {
        for (var i = 0; i < _scheduledHazards.Count; i++)
        {
            var entry = _scheduledHazards[i];
            var h = entry.Primitive;

            // 1. 跨越激活时刻 StartSec 的瞬间快照判定。
            var crossedStart = !entry.SnapshotEvaluated && nowSec >= h.StartSec && prevSec <= h.StartSec;
            if (crossedStart)
            {
                var snap = h.IsMovingOrRotating ? h.AtTime(h.StartSec) : h;
                var sdf = snap.SignedDistance(playerPosXZ);
                if (sdf < 0f)
                {
                    _hits.Add(new AvoidanceHitRecord(
                        nowSec,
                        h.Id,
                        h.Kind,
                        playerPosXZ,
                        sdf,
                        "ScheduledSnapshot"));
                }

                _scheduledHazards[i] = entry with { SnapshotEvaluated = true };
                continue;
            }

            // 2. 持续生效窗口 [StartSec, EndSec) 内的逐帧 0y 质点判定（如 Exaflare 持续波次）。
            if (entry.CheckEntireWindow && nowSec >= h.StartSec && nowSec < h.EndSec)
            {
                var snap = h.IsMovingOrRotating ? h.AtTime(nowSec) : h;
                var sdf = snap.SignedDistance(playerPosXZ);
                if (sdf < 0f)
                {
                    _hits.Add(new AvoidanceHitRecord(
                        nowSec,
                        h.Id,
                        h.Kind,
                        playerPosXZ,
                        sdf,
                        "ScheduledActiveWindow"));
                }
            }
        }
    }

    private void ObservePlayerCastLifecycle()
    {
        var curCast = World.CastingActionId;
        var curUseCount = World.UsedActionCount(CasterLongCastActionId);

        if (_prevPlayerCastingActionId == 0 && curCast != 0)
        {
            _castsStarted++;
            _prevCastSpellUseCount = curUseCount;
        }
        else if (_prevPlayerCastingActionId != 0 && curCast == 0)
        {
            if (curUseCount > _prevCastSpellUseCount)
                _castsCompleted++;
            else
                _castsInterrupted++;
            _prevCastSpellUseCount = curUseCount;
        }
        else if (_prevPlayerCastingActionId != 0 && curCast != _prevPlayerCastingActionId)
        {
            if (curUseCount > _prevCastSpellUseCount)
                _castsCompleted++;
            else
                _castsInterrupted++;
            _castsStarted++;
            _prevCastSpellUseCount = curUseCount;
        }

        _prevPlayerCastingActionId = curCast;
    }

    private void AdvanceAlongNavexPlan(long stepMs)
    {
        var planId = _navAdapter.CurrentPlanId;
        var info = _navAdapter.PlanGetInfo(planId);
        if (info is not { Waypoints.Count: > 0 } plan || plan.State != NavigationPlanState.Moving)
            return;

        var speed = MathF.Max(0f, Movement.MovementSpeedYalmsPerSec);
        var budget = speed * (stepMs / 1000f);
        if (budget <= 0f)
            return;

        var pos = World.Player.PositionYalms;
        var lastFacing = World.Player.FacingRadians;
        var waypoints = plan.Waypoints;

        // 寻找路径折线上玩家前方的最近下一个目标点并沿折线步进。
        var targetIdx = FindNextWaypointIndex(pos, waypoints);
        var moved = false;
        while (budget > 1e-4f && targetIdx < waypoints.Count)
        {
            var wp = waypoints[targetIdx];
            var dx = wp.X - pos.X;
            var dz = wp.Z - pos.Z;
            var dist = MathF.Sqrt((dx * dx) + (dz * dz));
            if (dist <= 0.1f)
            {
                targetIdx++;
                continue;
            }

            var step = MathF.Min(budget, dist);
            var inv = 1f / dist;
            pos = new Vector3(pos.X + (dx * inv * step), wp.Y, pos.Z + (dz * inv * step));
            lastFacing = MathF.Atan2(dx, dz);
            budget -= step;
            moved = true;
            if (step >= dist - 1e-4f)
                targetIdx++;
        }

        var dest = plan.Destination ?? waypoints[^1];
        var arrived = Vector2.Distance(
            new Vector2(pos.X, pos.Z),
            new Vector2(dest.X, dest.Z)) <= Arbiter.ArrivalDeadbandYalms;

        World.SetPlayer(World.Player with
        {
            PositionYalms = pos,
            FacingRadians = lastFacing,
            IsMoving = moved && !arrived
        });

        if (arrived)
            Navigation.CompleteCurrentMove();
    }

    private static int FindNextWaypointIndex(Vector3 pos, IReadOnlyList<Vector3> waypoints)
    {
        if (waypoints.Count <= 1)
            return 0;

        // 找到当前位置投影在折线上的最近分段，前进至该分段终点。
        var bestSeg = 0;
        var bestDistSq = float.PositiveInfinity;
        var p = new Vector2(pos.X, pos.Z);

        for (var i = 0; i < waypoints.Count - 1; i++)
        {
            var a = new Vector2(waypoints[i].X, waypoints[i].Z);
            var b = new Vector2(waypoints[i + 1].X, waypoints[i + 1].Z);
            var ab = b - a;
            var lenSq = ab.LengthSquared();
            var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f) : 0f;
            var proj = a + (ab * t);
            var dSq = Vector2.DistanceSquared(p, proj);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestSeg = i;
            }
        }

        var nextIdx = bestSeg + 1;
        var nextWp = new Vector2(waypoints[nextIdx].X, waypoints[nextIdx].Z);
        if (Vector2.DistanceSquared(p, nextWp) <= 0.04f && nextIdx + 1 < waypoints.Count)
            nextIdx++;

        return nextIdx;
    }

    private static int CollectFallbackEntityPositions(in CombatFrame frame, Span<Vector2> dest)
    {
        var count = 0;
        if (frame.Player.PositionYalms is { } pp && count < dest.Length)
            dest[count++] = new Vector2(pp.X, pp.Z);

        var party = frame.Party.Span;
        for (var i = 0; i < party.Length && count < dest.Length; i++)
        {
            if (party[i].IsDead != true && party[i].PositionYalms is { } mp)
                dest[count++] = new Vector2(mp.X, mp.Z);
        }

        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length && count < dest.Length; i++)
        {
            if (entities[i].IsDead != true && entities[i].PositionYalms is { } ep)
                dest[count++] = new Vector2(ep.X, ep.Z);
        }

        return count;
    }

    private static int ExtractAllies(in CombatFrame frame, Span<AllySnapshot> dest)
    {
        var playerId = frame.Player.ObjectId;
        var party = frame.Party.Span;
        var count = 0;

        for (var i = 0; i < party.Length && count < dest.Length; i++)
        {
            ref readonly var m = ref party[i];
            if (m.ObjectId == 0 || m.ObjectId == playerId || m.PositionYalms is not { } pos)
                continue;

            dest[count++] = new AllySnapshot
            {
                EntityId = m.ObjectId,
                Position = new Vector2(pos.X, pos.Z),
                FacingRadians = 0f,
                Role = m.Role ?? JobRole.MeleeDps,
                IsNpcBuddy = m.IsNpcBuddy,
                IsCasting = false,
                StatusFlags = m.IsDead == true ? AllyStatusFlags.Dead : AllyStatusFlags.None
            };
        }

        return count;
    }

    private GoalSpec BuildFrameGoal(in PartyModeProfile profile, ReadOnlySpan<AllySnapshot> allies)
    {
        if (CustomGoalOverride is { } custom)
            return profile.GateGoal(in custom);

        if (AutoFollowNpcOracleInTrustMode && profile.EnableNpcOracleGoal)
        {
            var sum = Vector2.Zero;
            var aliveNpcCount = 0;
            for (var i = 0; i < allies.Length; i++)
            {
                if (allies[i].IsNpcBuddy && (allies[i].StatusFlags & AllyStatusFlags.Incapacitated) == 0)
                {
                    sum += allies[i].Position;
                    aliveNpcCount++;
                }
            }

            if (aliveNpcCount > 0)
            {
                var centroid = sum / aliveNpcCount;
                var oracle = GoalSpec.CreateNpcOracleGoal(centroid, oracleWeight: profile.NpcOracleWeight, deadbandYalms: 0.75f) with
                {
                    DistanceWeight = MathF.Min(0.15f, profile.NpcOracleWeight * 0.4f)
                };
                return profile.GateGoal(in oracle);
            }
        }

        return GoalSpec.None();
    }

    private IDisposable ConfigureJobAndRotation(DriverJobProfile profile)
    {
        if (profile == DriverJobProfile.BlackMageCaster)
        {
            World.SetPlayer(new SimulatedPlayer(
                ObjectId: 1001UL,
                Name: "SimCaster",
                Job: JobId.BlackMage,
                Level: 100,
                PositionYalms: Vector3.Zero,
                FacingRadians: 0f,
                CurrentHp: 100_000,
                MaxHp: 100_000,
                CurrentMp: 10_000,
                MaxMp: 10_000,
                IsDead: false)
            {
                Role = JobRole.MagicDps
            });

            World.Declare(new SimulatedActionSpec(
                ActionId: CasterLongCastActionId,
                CanonicalId: 0,
                Kind: SimulatedActionKind.Gcd,
                RecastMs: 2500f,
                Charges: 1,
                RangeYalms: 25f,
                ResourceCost: 0,
                ReplacementInto: 0,
                CastMs: 2500,
                AnimationLockMs: 100f,
                RecastGroup: SimulatedActionTiming.GcdRecastGroup)
            {
                Potency = 320f
            });

            World.Declare(new SimulatedActionSpec(
                ActionId: CasterInstantActionId,
                CanonicalId: 0,
                Kind: SimulatedActionKind.Gcd,
                RecastMs: 2500f,
                Charges: 1,
                RangeYalms: 25f,
                ResourceCost: 0,
                ReplacementInto: 0,
                CastMs: 0,
                AnimationLockMs: 600f,
                RecastGroup: SimulatedActionTiming.GcdRecastGroup)
            {
                Potency = 220f
            });

            var castKey = new ActionCatalogKey("sim.caster.long_cast");
            var instantKey = new ActionCatalogKey("sim.caster.instant");
            var catalog = new ActionCatalog([
                new ActionCatalogEntry(castKey, ContractActionKind.Gcd, CasterLongCastActionId, ActionTargetCompatibility.Hostile, false),
                new ActionCatalogEntry(instantKey, ContractActionKind.Gcd, CasterInstantActionId, ActionTargetCompatibility.Hostile, false)
            ]);

            return InstallRotation(
                JobId.BlackMage,
                catalog,
                (frame, _) =>
                {
                    if (frame.CurrentTarget.ObjectId is not { } targetId)
                        return ResolverResult.NoDecision;

                    var maxCastMs = frame.WorldHints.MaxCastTimeMs;
                    var canLongCast = frame.Player.IsMoving != true && (maxCastMs is null || maxCastMs.Value >= 2500L);
                    var key = canLongCast ? castKey : instantKey;
                    return ResolverResult.Execute(new ActionIntent(
                        key,
                        ContractActionKind.Gcd,
                        ActionLane.Gcd,
                        ActionTarget.ForObjectId(targetId),
                        Source: "sim-caster"));
                });
        }

        // 近战职业模板（钐镰客，3y 射程瞬发 GCD）。
        World.SetPlayer(new SimulatedPlayer(
            ObjectId: 1001UL,
            Name: "SimMelee",
            Job: JobId.Reaper,
            Level: 100,
            PositionYalms: Vector3.Zero,
            FacingRadians: 0f,
            CurrentHp: 120_000,
            MaxHp: 120_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsDead: false)
        {
            Role = JobRole.MeleeDps
        });

        World.Declare(new SimulatedActionSpec(
            ActionId: MeleeFillerActionId,
            CanonicalId: 0,
            Kind: SimulatedActionKind.Gcd,
            RecastMs: 2500f,
            Charges: 1,
            RangeYalms: 3f,
            ResourceCost: 0,
            ReplacementInto: 0,
            CastMs: 0,
            AnimationLockMs: 600f,
            RecastGroup: SimulatedActionTiming.GcdRecastGroup)
        {
            Potency = 320f
        });

        var meleeKey = new ActionCatalogKey("sim.melee.gcd");
        var meleeCatalog = new ActionCatalog([
            new ActionCatalogEntry(meleeKey, ContractActionKind.Gcd, MeleeFillerActionId, ActionTargetCompatibility.Hostile, false)
        ]);

        return InstallRotation(
            JobId.Reaper,
            meleeCatalog,
            (frame, _) =>
            {
                if (frame.CurrentTarget.ObjectId is not { } targetId)
                    return ResolverResult.NoDecision;

                return ResolverResult.Execute(new ActionIntent(
                    meleeKey,
                    ContractActionKind.Gcd,
                    ActionLane.Gcd,
                    ActionTarget.ForObjectId(targetId),
                    Source: "sim-melee"));
            });
    }

    private IDisposable InstallRotation(JobId jobId, ActionCatalog catalog, ResolverCallback resolveGcd)
    {
        var sessionKey = PackageSessionKey.Create("mechanic-avoidance-driver");
        var registry = new PackageInvocationRegistry();
        registry.RegisterSession(sessionKey, () => { });

        ResolverCallback resolveOgcd = (_, _) => ResolverResult.NoDecision;

        var frozen = AEAssist4.CombatRoutine.Contracts.Rotation.Create()
            .ActionCatalog(catalog)
            .Resolver(ResolverLane.Gcd, "gcd", resolveGcd)
            .Resolver(ResolverLane.Ogcd, "ogcd", resolveOgcd)
            .Freeze();

        var metadata = new RotationMetadata(
            new RotationIdentity(new PackageId("trust.e2e.driver.package"), new RotationId("trust.e2e.driver.rotation")),
            "mechanic-avoidance-driver",
            "test",
            [jobId],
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
        ((ICombatRoutineHost)CombatService).SetCurrentRotation(
            new LoadedRotation("mechanic-avoidance-driver", "mechanic-avoidance-driver.dll", proxy, ui, metadata.Identity, sessionKey));
        return proxy;
    }

    /// <summary>
    /// 为 <see cref="SimulatedCombatWorld"/> 补充 <see cref="IMemApiAction.TryCancelCast"/> 真实断条接线与调用计数。
    /// </summary>
    private sealed class InstrumentedWorldActionApi(SimulatedCombatWorld inner) : IMemApiAction
    {
        public int ForceCancelCastCalls { get; private set; }

        public void ScheduleOwnedStatusRemoval(uint statusId, long delayMs) => inner.ScheduleOwnedStatusRemoval(statusId, delayMs);
        public float AnimationLock => inner.AnimationLock;
        public uint? SkillSpeed => inner.SkillSpeed;
        public uint? SpellSpeed => inner.SpellSpeed;
        public uint? CriticalHit => inner.CriticalHit;
        public uint? DirectHit => inner.DirectHit;
        public uint? Determination => inner.Determination;
        public bool IsUnlocked(uint spellId) => inner.IsUnlocked(spellId);
        public bool IsReady(uint spellId) => inner.IsReady(spellId);
        public bool IsReadyOnTarget(uint spellId, ulong targetObjectId) => ((IMemApiAction)inner).IsReadyOnTarget(spellId, targetObjectId);
        public PhantomActionSlots ReadPhantomActions() => ((IMemApiAction)inner).ReadPhantomActions();
        public bool CanQueueGcd(uint spellId, float cooldownRemainingMs, ulong targetObjectId = 0xE000_0000) => inner.CanQueueGcd(spellId, cooldownRemainingMs, targetObjectId);
        public bool IsLevelEnough(uint spellId) => inner.IsLevelEnough(spellId);
        public bool IsActionOffCooldown(uint spellId) => inner.IsActionOffCooldown(spellId);
        public bool IsResourceSufficient(uint spellId) => inner.IsResourceSufficient(spellId);
        public float GetGCDDurationMs() => inner.GetGCDDurationMs();
        public float GetRemainingGCDMs() => inner.GetRemainingGCDMs();
        public ComboSnapshot? ReadCombo() => ((IMemApiAction)inner).ReadCombo();
        public float GetCooldownMs(uint spellId) => inner.GetCooldownMs(spellId);
        public float GetNextChargeMs(uint spellId) => inner.GetNextChargeMs(spellId);
        public TimeSpan GetRecastTime(uint spellId) => inner.GetRecastTime(spellId);
        public uint CurrentCharges(uint spellId) => inner.CurrentCharges(spellId);
        public int MaxCharges(uint spellId) => inner.MaxCharges(spellId);
        public uint CheckActionChange(uint spellId) => inner.CheckActionChange(spellId);
        public ActionRangeCheck CheckActionRange(uint spellId, ResolvedActionTarget frozenTarget) => inner.CheckActionRange(spellId, frozenTarget);
        public float GetActionRange(uint spellId) => inner.GetActionRange(spellId);
        public ushort? RecastGroup(uint spellId) => inner.RecastGroup(spellId);
        public uint CurrentCastingActionId() => inner.CurrentCastingActionId();
        public BattleCastRead? ReadCurrentCast() => ((IMemApiAction)inner).ReadCurrentCast();
        public void SuppressCombatActions(ulong expectedPlayerId) => inner.SuppressCombatActions(expectedPlayerId);
        public void SuppressAutoAttack(ulong expectedPlayerId) => ((IMemApiAction)inner).SuppressAutoAttack(expectedPlayerId);

        public bool TryCancelCast(ulong expectedPlayerId)
        {
            if (inner.IsSourceLost || inner.Player.ObjectId != expectedPlayerId || inner.CastingActionId == 0)
                return false;

            ForceCancelCastCalls++;
            inner.SuppressCombatActions(expectedPlayerId);
            return true;
        }

        public long GetCastTimeMs(uint spellId) => inner.GetCastTimeMs(spellId);
        public ItemStateRead ReadItemState(uint itemId) => inner.ReadItemState(itemId);
        public ActionSequenceRead ReadActionSequence() => inner.ReadActionSequence();
        public ActionQueueRead? ReadActionQueue() => inner.ReadActionQueue();
        public void PulseHotbarAction(uint actionId) => ((IMemApiAction)inner).PulseHotbarAction(actionId);
        public ActionUseResult TryUseAction(uint actionId, NativeActionKind actionKind, ResolvedActionTarget target) => inner.TryUseAction(actionId, actionKind, target);
    }

    /// <summary>
    /// 包装 <see cref="MockMemApiNavigation"/>，可配置 <c>MoveStop()</c> 后延迟 N 帧释放 <c>CurrentPlanId</c>，
    /// 用于在多帧仿真中真实复现 Navex 异步 RMIWalk 释放与 <see cref="MovementOwner.HandoverPending"/> 互斥握手。
    /// </summary>
    private sealed class DelayableNavigationAdapter(MockMemApiNavigation inner) : IMemApiNavigation
    {
        private ulong _pendingStoppedPlanId;
        private int _remainingDelayFrames;

        public int StopDelayFrames { get; set; }

        public bool IsAvailable => inner.IsAvailable;
        public long SessionEpoch => inner.SessionEpoch;
        public bool IsGroundReady => inner.IsGroundReady;

        public ulong CurrentPlanId =>
            !inner.IsAvailable
                ? 0UL
                : (_remainingDelayFrames > 0 ? _pendingStoppedPlanId : inner.CurrentPlanId);

        public bool QueryGroundContains(Vector3 point, float halfExtentY = 2.0f) => inner.QueryGroundContains(point, halfExtentY);
        public Vector3? QueryGroundNearestPoint(Vector3 point, Vector3 halfExtents) => inner.QueryGroundNearestPoint(point, halfExtents);
        public bool QueryGroundIsConnected(Vector3 from, Vector3 to) => inner.QueryGroundIsConnected(from, to);
        public bool QueryGroundHasLineOfSight(Vector3 from, Vector3 to) => inner.QueryGroundHasLineOfSight(from, to);
        public ulong PlanCreate(Vector3 from, Vector3 to, NavigationMoveMode mode = NavigationMoveMode.Ground, float tolerance = 0.25f) => inner.PlanCreate(from, to, mode, tolerance);
        public bool PlanCancel(ulong planId) => inner.PlanCancel(planId);
        public NavigationPlanInfo? PlanGetInfo(ulong planId) => inner.PlanGetInfo(planId);
        public void PlanRelease(ulong planId) => inner.PlanRelease(planId);
        public ulong MoveTo(Vector3 destination, NavigationMoveMode mode = NavigationMoveMode.Ground, float tolerance = 0.25f)
        {
            _remainingDelayFrames = 0;
            _pendingStoppedPlanId = 0UL;
            return inner.MoveTo(destination, mode, tolerance);
        }

        public bool MoveExecute(ulong planId)
        {
            _remainingDelayFrames = 0;
            _pendingStoppedPlanId = 0UL;
            return inner.MoveExecute(planId);
        }

        public void MoveStop()
        {
            var prevPlan = inner.CurrentPlanId;
            inner.MoveStop();
            if (StopDelayFrames > 0 && prevPlan != 0)
            {
                _pendingStoppedPlanId = prevPlan;
                _remainingDelayFrames = StopDelayFrames;
            }
            else
            {
                _pendingStoppedPlanId = 0UL;
                _remainingDelayFrames = 0;
            }
        }

        public void MoveSetPaused(bool paused) => inner.MoveSetPaused(paused);

        public void TickFrame()
        {
            if (_remainingDelayFrames > 0)
            {
                _remainingDelayFrames--;
                if (_remainingDelayFrames == 0)
                    _pendingStoppedPlanId = 0UL;
            }
        }
    }
}
