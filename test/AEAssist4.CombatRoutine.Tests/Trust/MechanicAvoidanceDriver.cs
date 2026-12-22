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
    ReaperMelee = 1,

    /// <summary>赤魔法师（2.0s 读条 + 瞬发连咏，供软窗 1249 护栏验收）。</summary>
    RedMageCaster = 2,

    /// <summary>忍者（瞬发近战 GCD，供软窗 496 结印护栏与 Hard PONR 验收）。</summary>
    NinjaMelee = 3
}

/// <summary>
/// v2 绝本仿真 8 人小队成员编排元数据（职能位、符号、分组、动态序号与搭档关系）。
/// </summary>
public readonly record struct V2PartyMemberMeta(
    ulong EntityId,
    PartyPosition PartyPosition,
    JobRole Role,
    PairSymbol Symbol = PairSymbol.None,
    SlotGroupTag GroupTag = SlotGroupTag.None,
    byte DynamicRank = 0,
    ulong PartnerEntityId = 0UL,
    bool IsAlive = true,
    bool IsIncapacitated = false,
    float MoveSpeedYalmsPerSec = 6.0f,
    float FacingRad = 0f);

/// <summary>
/// v2 服务端滞后真值受击校验的危险原语规约（支持 Downlink 75ms 延迟、0~80ms 服务端 tick 抖动与 ActionEffect 解封）。
/// </summary>
public readonly record struct V2TruthHazardSpec(
    HazardPrimitive TruthPrimitive,
    long ServerAnnouncedAtMs,
    bool CheckEntireWindow = false,
    bool ApplyServerTickJitter = false,
    bool ConfirmedByActionEffect = false,
    uint TrailingRuleId = 0u,
    byte TrailingWaveIndex = 0);

/// <summary>
/// v2 连线距离带滞后真值校验条目（在服务端结算瞬间核验玩家滞后坐标与搭档坐标距离）。
/// </summary>
public readonly record struct V2TruthTetherCheck(
    float ResolveAtSec,
    ulong PartnerEntityId,
    float MinDistanceYalms,
    float MaxDistanceYalms,
    string Label);

/// <summary>
/// v2 友方水晶禁区滞后真值校验条目（核验玩家携带 AOE 爆炸时滞后坐标不波及水晶）。
/// </summary>
public readonly record struct V2TruthCrystalCheck(
    float ResolveAtSec,
    Vector2 CrystalCenterXZ,
    float ExclusionRadiusYalms,
    string Label);

/// <summary>
/// v2 静止 / 热病滞后真值校验条目（核验快照时刻双拍静止、零动作以及 StatusRemoved 前不抢跑）。
/// </summary>
public readonly record struct V2TruthStillnessCheck(
    float SnapAtSec,
    float ScheduledEndSec,
    float StatusRemovedAtSec,
    string Label);

/// <summary>
/// v2 凝视 / Return 定身前朝向滞后真值校验条目（核验服务端滞后朝向与提前锁向余量）。
/// </summary>
public readonly record struct V2TruthFacingCheck(
    float SnapAtSec,
    float StunAtSec,
    float RequiredPreLockSec,
    ForbiddenFacingArc ForbiddenArc,
    string Label);

/// <summary>
/// v2 Return 回返锚点真值事件（记录放置落点并在回返时刻强制传送回传）。
/// </summary>
public readonly record struct V2ReturnAnchorTruthEvent(
    float PlaceAtSec,
    float ReturnAtSec,
    Vector2 ExpectedSafeAnchorXZ,
    float MaxAllowedErrorYalms = 0.50f);

/// <summary>
/// v2 击退 + 强制移动复合位移真值事件（按玩家实际朝向与真实防击退免疫状态施加服务端物理位移）。
/// </summary>
public readonly record struct V2CompoundDisplacementTruthEvent(
    float TriggerAtSec,
    KnockbackPreImage Knockback,
    ForcedMarchSpec ForcedMarch,
    bool RespectAntiKnockbackImmunity = true);

/// <summary>
/// v2 绝本编排单帧遥测记录（用于 100% 比特级确定性比对与护栏耗时/分配门禁）。
/// </summary>
public readonly record struct V2FrameTelemetry(
    int FrameIndex,
    long TimeMs,
    Vector3 Position3D,
    float FacingRad,
    long ActivePlanGeneration,
    RealtimeGuardReason GuardReason,
    long GuardMicroseconds,
    long GuardAllocatedBytes,
    bool SprintTriggeredThisFrame,
    bool ReboundThisFrame,
    int SelfSlotIndex,
    bool UsedContinuousBandReprojection);

/// <summary>
/// v2 绝本编排仿真汇总报告（覆盖滞后真值受击、静止/朝向违例、职业状态保护、63s 预留、重绑定与护栏性能）。
/// </summary>
public sealed record V2UltimateSimulationReport(
    AvoidanceSimulationReport BaseReport,
    int LaggedTruthHitCount,
    IReadOnlyList<AvoidanceHitRecord> LaggedTruthHits,
    int StillnessViolationCount,
    int FacingViolationCount,
    int NonPonrJobDisruptionCount,
    int SprintReservationViolationCount,
    int SprintTriggerCount,
    IReadOnlyList<int> SprintTriggerFrames,
    int MaxRebindsInSingleStage,
    int TotalRebinds,
    int ContinuousBandReprojectionCount,
    double AverageGuardMicroseconds,
    long MaxGuardMicroseconds,
    long SteadyStateMaxGuardAllocatedBytes,
    int TotalPositionPacketsSent,
    int Periodic10HzPackets,
    int StopFlushPackets,
    int SharpTurnFlushPackets,
    float MaxObservedPositionLagYalms,
    long CompletedAsyncSolves,
    long PreemptedAsyncSolves,
    Vector2? RecordedReturnAnchorXZ,
    float? ReturnLandingErrorYalms,
    IReadOnlyList<V2FrameTelemetry> V2Frames);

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

    private sealed class TrackedV2TruthHazard
    {
        public V2TruthHazardSpec Spec;
        public long EffectiveServerStartMs;
        public long EffectiveServerEndMs;
        public bool SnapshotEvaluated;
        public bool ConfirmedByActionEffect;
        public float ActionEffectConfirmedAtSec = float.NaN;
    }

    private sealed class TrackedV2Tether
    {
        public V2TruthTetherCheck Check;
        public bool Evaluated;
    }

    private sealed class TrackedV2Crystal
    {
        public V2TruthCrystalCheck Check;
        public bool Evaluated;
    }

    private sealed class TrackedV2Stillness
    {
        public V2TruthStillnessCheck Check;
        public bool SnapEvaluated;
        public bool ReleaseChecked;
        public int ActionCountAtSnapStart;
        public Vector2 PositionAtSnap;
    }

    private sealed class TrackedV2Facing
    {
        public V2TruthFacingCheck Check;
        public bool Evaluated;
        public float FirstSafeLockObservedSec = float.NaN;
    }

    private sealed class TrackedV2ReturnEvent
    {
        public V2ReturnAnchorTruthEvent Spec;
        public bool Placed;
        public bool Returned;
        public Vector2 RecordedAnchorXZ;
    }

    private sealed class TrackedV2CompoundEvent
    {
        public V2CompoundDisplacementTruthEvent Spec;
        public bool Triggered;
    }

    private sealed class ScheduledActionEffectConfirmation
    {
        public uint RuleId;
        public byte WaveIndex;
        public float ServerResolvedAtSec;
        public long ClientVisibleAtMs;
        public bool Delivered;
    }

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

    // ==================== v2 绝本编排与 10Hz/150ms 滞后真值仿真字段 ====================
    private bool _useV2UltimatePipeline;
    private DeterministicDelayedTacticalExecutor? _v2Executor;
    private ClientPositionPacketQuantizer? _packetQuantizer;
    private SyncRealtimeGuard? _realtimeGuard;
    private ChoreographySubmissionBuffer? _choreographyBuffer;
    private ChoreographyGraphBuilder? _graphBuilder;
    private ChoreographyGraph? _activeGraph;
    private CombinatorialSlotSolver? _slotSolver;
    private TacticalPipelineKernel? _pipelineKernel;
    private TimelineSprintReservationAdvisor? _sprintReservationAdvisor;
    private StrategyProfile? _activeStrategyProfile;
    private ITrustChoreographyScript? _choreographyScript;

    // v2 预分配工作缓冲（稳态零 GC）。
    private readonly MultiStagePlanProblem _v2Problem = new();
    private readonly TacticalAllyPose[] _v2PartyPosesBuffer = new TacticalAllyPose[TacticalInputSlot.MaxAllies];
    private readonly SlotMemberState[] _v2SlotMembersBuffer = new SlotMemberState[CombinatorialSlotSolver.MaxSize];
    private readonly HazardPrimitive[] _v2VisibleHazardsBuffer = new HazardPrimitive[MultiStagePlanProblem.MaxHazards];
    private readonly ForbiddenFacingArc[] _v2ForbiddenArcsBuffer = new ForbiddenFacingArc[MultiStagePlanProblem.MaxForbiddenArcs];
    private readonly SprintWindowHint[] _v2SprintHintsBuffer = new SprintWindowHint[ChoreographyGraph.MaxSprintWindows];
    private readonly List<V2PartyMemberMeta> _v2PartyMeta = new(8);
    private readonly List<TrackedV2TruthHazard> _v2TruthHazards = [];
    private readonly List<TrackedV2Tether> _v2TetherChecks = [];
    private readonly List<TrackedV2Crystal> _v2CrystalChecks = [];
    private readonly List<TrackedV2Stillness> _v2StillnessChecks = [];
    private readonly List<TrackedV2Facing> _v2FacingChecks = [];
    private readonly List<TrackedV2ReturnEvent> _v2ReturnEvents = [];
    private readonly List<TrackedV2CompoundEvent> _v2CompoundEvents = [];
    private readonly List<ScheduledActionEffectConfirmation> _v2ActionEffectConfirmations = [];
    private readonly List<AvoidanceHitRecord> _v2LaggedHits = [];
    private readonly List<int> _v2SprintTriggerFrames = [];
    private readonly List<V2FrameTelemetry> _v2Frames = [];
    private readonly Dictionary<uint, int> _v2RebindsByRule = [];

    private long _v2LastSubmitMs = long.MinValue;
    private int _v2PrevSprintUseCount;
    private int _v2StillnessViolations;
    private int _v2FacingViolations;
    private int _v2NonPonrJobDisruptions;
    private int _v2SprintReservationViolations;
    private int _v2TotalRebinds;
    private int _v2ContinuousReprojectionCount;
    private long _v2LastGuardUs;
    private long _v2LastGuardAllocBytes;
    private RealtimeGuardReason _v2LastGuardReason;
    private long _v2LastActivePlanGen;
    private bool _v2LastFrameRebound;
    private int _v2LastSelfSlotIndex = -1;
    private bool _v2LastUsedContinuousReproj;
    private SprintReservationState _v2LastReservationState;
    private SprintScheduleRequest? _v2LastScheduledSprintReq;
    private bool _v2LastHadDisruptiveStatus;
    private Vector2? _v2RecordedReturnAnchor;
    private float? _v2ReturnLandingError;
    private Vector2 _v2PrevPlayerXZ;
    private bool _v2HasPrevPlayerXZ;
    private Vector2 _v2CurrentPlayerVelXZ;
    private uint _v2ContinuousRunStageMask;
    private long _v2PeriodicSubmitIntervalMs = 50L;
    private int _v2ServerJitterSeed = 1;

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

    /// <summary>是否已启用 v2 绝本编排与 10Hz/150ms 真值仿真管线。</summary>
    public bool UseV2UltimatePipeline => _useV2UltimatePipeline;

    /// <summary>v2 确定性虚拟延迟战术求解执行器（启用 v2 模式后非空）。</summary>
    public DeterministicDelayedTacticalExecutor? V2Executor => _v2Executor;

    /// <summary>v2 10Hz 位置包量化与双向 150ms 真值模型（启用 v2 模式后非空）。</summary>
    public ClientPositionPacketQuantizer? PacketQuantizer => _packetQuantizer;

    /// <summary>v2 主线程同步实时护栏（启用 v2 模式后非空）。</summary>
    public SyncRealtimeGuard? RealtimeGuard => _realtimeGuard;

    /// <summary>v2 Layer 1 剧本原语提交缓冲。</summary>
    public ChoreographySubmissionBuffer? ChoreographyBuffer => _choreographyBuffer;

    /// <summary>v2 Layer 1 因果剧本图构建器。</summary>
    public ChoreographyGraphBuilder? GraphBuilder => _graphBuilder;

    /// <summary>v2 Layer 1 最近一帧展开的多阶段因果剧本图。</summary>
    public ChoreographyGraph? ActiveGraph => _activeGraph;

    /// <summary>v2 Layer 2 8 人组合槽位与防震荡重绑定求解器。</summary>
    public CombinatorialSlotSolver? SlotSolver => _slotSolver;

    /// <summary>v2 Layer 3/4 确定性高精度求解内核。</summary>
    public TacticalPipelineKernel? PipelineKernel => _pipelineKernel;

    /// <summary>v2 63.0s 跨阶段疾跑预留顾问。</summary>
    public TimelineSprintReservationAdvisor? SprintReservationAdvisor => _sprintReservationAdvisor;

    /// <summary>v2 当前生效的声明式攻略流派配置。</summary>
    public StrategyProfile? ActiveStrategyProfile
    {
        get => _activeStrategyProfile;
        set => _activeStrategyProfile = value;
    }

    /// <summary>v2 当前绑定的极薄绝本剧本原语发射器。</summary>
    public ITrustChoreographyScript? ChoreographyScript
    {
        get => _choreographyScript;
        set => _choreographyScript = value;
    }

    /// <summary>v2 当前时间轴阶段 ID（传给脚本与预留顾问）。</summary>
    public string ActivePhaseId { get; set; } = "p1";

    /// <summary>v2 可选副本时间轴表（含 PhaseGraph，用于跨阶段 63s 疾跑预留）。</summary>
    public TimelineSchedule? TimelineSchedule { get; set; }

    /// <summary>v2 当前时间轴阶段运行时状态（未显式设置时按当前仿真时刻自动同步 PhaseElapsedMs）。</summary>
    public TimelinePhaseState? TimelinePhaseStateOverride { get; set; }

    /// <summary>v2 150ms 紧致延迟预算模型。</summary>
    public LatencyBudgetModel LatencyBudget { get; set; } = LatencyBudgetModel.FromMeasuredRttP95(150f);

    /// <summary>v2 周期性向虚拟延迟执行器投递求解的间隔（毫秒，默认 50ms = 20Hz，严守 ≤150ms 陈旧预算）。</summary>
    public long V2PeriodicSubmitIntervalMs
    {
        get => _v2PeriodicSubmitIntervalMs;
        set => _v2PeriodicSubmitIntervalMs = Math.Max(20L, value);
    }

    /// <summary>v2 标记哪些阶段为连续跑动不急停阶段（bit s 置位表示阶段 s 清除 StopAtStageAnchor，启用 267ms 10Hz 切边裕度）。</summary>
    public uint V2ContinuousRunStageMask
    {
        get => _v2ContinuousRunStageMask;
        set => _v2ContinuousRunStageMask = value;
    }

    /// <summary>v2 可选每帧显式软疾跑请求钩子（用于压测 63s 预留封锁与软窗职业护栏）。</summary>
    public Func<float, SprintScheduleRequest?>? V2SoftSprintAttemptProvider { get; set; }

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

        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var auras = CombatRoutineServiceStubs.Aura();
        var plugins = CombatRoutineServiceStubs.PluginInterface();
        CombatService = new CombatRoutineService(
            World,
            auras,
            CombatRoutineServiceStubs.Client(),
            World,
            config,
            plugins,
            new EncounterTimelineLoader(),
            null,
            new WorldProbe(config, World, auras),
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

    /// <summary>
    /// 启用 v2 绝本编排与 10Hz/150ms 双向延迟真值仿真模式：
    /// 集成 <see cref="DeterministicDelayedTacticalExecutor"/>、<see cref="ClientPositionPacketQuantizer"/>、
    /// <see cref="SyncRealtimeGuard"/>、<see cref="ChoreographyGraphBuilder"/>、<see cref="CombinatorialSlotSolver"/>、
    /// <see cref="TacticalPipelineKernel"/>、<see cref="TimelineSprintReservationAdvisor"/> 与真实
    /// <see cref="CombatRoutineService.RequestSprintScheduled"/>。
    /// </summary>
    public void EnableV2UltimateMode(
        StrategyProfile strategyProfile,
        ITrustChoreographyScript choreographyScript,
        NetworkSimulationProfile? networkProfile = null,
        long simulatedComputeLatencyMs = DeterministicDelayedTacticalExecutor.DefaultSimulatedComputeLatencyMs,
        IReadOnlyList<long>? scriptedComputeLatenciesMs = null,
        int serverJitterSeed = 1)
    {
        ArgumentNullException.ThrowIfNull(strategyProfile);
        ArgumentNullException.ThrowIfNull(choreographyScript);

        _activeStrategyProfile = strategyProfile.Normalize();
        _choreographyScript = choreographyScript;
        _packetQuantizer = new ClientPositionPacketQuantizer(networkProfile ?? NetworkSimulationProfile.Standard150Ms);
        _pipelineKernel = new TacticalPipelineKernel(_computeClock);
        _v2Executor = new DeterministicDelayedTacticalExecutor(
            () => World.MonotonicTimeMs,
            _pipelineKernel,
            simulatedComputeLatencyMs,
            scriptedComputeLatenciesMs);
        _realtimeGuard = new SyncRealtimeGuard();
        _choreographyBuffer = new ChoreographySubmissionBuffer();
        _graphBuilder = new ChoreographyGraphBuilder();
        _activeGraph = new ChoreographyGraph();
        _slotSolver = new CombinatorialSlotSolver();
        _sprintReservationAdvisor = new TimelineSprintReservationAdvisor();

        _v2ServerJitterSeed = serverJitterSeed;
        _v2LastSubmitMs = long.MinValue;
        _v2PrevSprintUseCount = World.UsedActionCount(SharedCombatFacts.SprintActionId);
        _v2StillnessViolations = 0;
        _v2FacingViolations = 0;
        _v2NonPonrJobDisruptions = 0;
        _v2SprintReservationViolations = 0;
        _v2TotalRebinds = 0;
        _v2ContinuousReprojectionCount = 0;
        _v2RecordedReturnAnchor = null;
        _v2ReturnLandingError = null;
        _v2HasPrevPlayerXZ = false;
        _v2CurrentPlayerVelXZ = Vector2.Zero;
        _v2TruthHazards.Clear();
        _v2TetherChecks.Clear();
        _v2CrystalChecks.Clear();
        _v2StillnessChecks.Clear();
        _v2FacingChecks.Clear();
        _v2ReturnEvents.Clear();
        _v2CompoundEvents.Clear();
        _v2ActionEffectConfirmations.Clear();
        _v2LaggedHits.Clear();
        _v2SprintTriggerFrames.Clear();
        _v2Frames.Clear();
        _v2RebindsByRule.Clear();

        _useV2UltimatePipeline = true;
    }

    /// <summary>设置或更新 v2 8 人小队成员编排元数据（职能位、符号、搭档、存活状态等）。</summary>
    public void SetV2PartyMetadata(ReadOnlySpan<V2PartyMemberMeta> members)
    {
        _v2PartyMeta.Clear();
        for (var i = 0; i < members.Length; i++)
            _v2PartyMeta.Add(members[i]);
    }

    /// <summary>向 v2 真值环境登记一条服务端滞后真值危险原语（自动按 Downlink 延迟与可选 0~80ms 服务端 tick 抖动建账）。</summary>
    public void AddV2TruthHazard(V2TruthHazardSpec spec)
    {
        var quantizer = _packetQuantizer ?? throw new InvalidOperationException("Call EnableV2UltimateMode before adding v2 truth hazards.");
        var nominalStartMs = (long)MathF.Round(spec.TruthPrimitive.StartSec * 1000f);
        var nominalEndMs = (long)MathF.Round(spec.TruthPrimitive.EndSec * 1000f);
        var jitterMs = spec.ApplyServerTickJitter && !spec.ConfirmedByActionEffect
            ? quantizer.ComputeJitteredServerSnapMs(nominalStartMs, spec.TruthPrimitive.Id, _v2ServerJitterSeed) - nominalStartMs
            : 0L;

        _v2TruthHazards.Add(new TrackedV2TruthHazard
        {
            Spec = spec,
            EffectiveServerStartMs = nominalStartMs + jitterMs,
            EffectiveServerEndMs = nominalEndMs + jitterMs,
            SnapshotEvaluated = false,
            ConfirmedByActionEffect = spec.ConfirmedByActionEffect,
            ActionEffectConfirmedAtSec = spec.ConfirmedByActionEffect ? spec.TruthPrimitive.EndSec : float.NaN
        });
    }

    /// <summary>排程一条穿尾波次实测 <c>ActionEffect</c> 到达事件（经 Downlink 延迟后在主线程即时 0ms 穿尾解封）。</summary>
    public void ScheduleV2TrailingWaveActionEffect(uint ruleId, byte waveIndex, float serverResolvedAtSec)
    {
        var quantizer = _packetQuantizer ?? throw new InvalidOperationException("Call EnableV2UltimateMode first.");
        var srvMs = (long)MathF.Round(serverResolvedAtSec * 1000f);
        _v2ActionEffectConfirmations.Add(new ScheduledActionEffectConfirmation
        {
            RuleId = ruleId,
            WaveIndex = waveIndex,
            ServerResolvedAtSec = serverResolvedAtSec,
            ClientVisibleAtMs = quantizer.ComputeClientVisibleAtMs(srvMs),
            Delivered = false
        });
    }

    /// <summary>登记一条双边连线距离带滞后真值校验。</summary>
    public void AddV2TruthTetherCheck(V2TruthTetherCheck check) =>
        _v2TetherChecks.Add(new TrackedV2Tether { Check = check });

    /// <summary>登记一条友方水晶禁区滞后真值校验。</summary>
    public void AddV2TruthCrystalCheck(V2TruthCrystalCheck check) =>
        _v2CrystalChecks.Add(new TrackedV2Crystal { Check = check });

    /// <summary>登记一条静止 / 热病滞后真值校验。</summary>
    public void AddV2TruthStillnessCheck(V2TruthStillnessCheck check) =>
        _v2StillnessChecks.Add(new TrackedV2Stillness { Check = check });

    /// <summary>登记一条凝视 / Return 定身前朝向滞后真值校验。</summary>
    public void AddV2TruthFacingCheck(V2TruthFacingCheck check) =>
        _v2FacingChecks.Add(new TrackedV2Facing { Check = check });

    /// <summary>登记一条 Return 回返锚点放置与回传真值事件。</summary>
    public void AddV2ReturnAnchorEvent(V2ReturnAnchorTruthEvent evt) =>
        _v2ReturnEvents.Add(new TrackedV2ReturnEvent { Spec = evt });

    /// <summary>登记一条击退 + 强制移动复合位移真值事件。</summary>
    public void AddV2CompoundDisplacementEvent(V2CompoundDisplacementTruthEvent evt) =>
        _v2CompoundEvents.Add(new TrackedV2CompoundEvent { Spec = evt });

    /// <summary>
    /// 预热 v2 核心热路径（<see cref="SyncRealtimeGuard"/>、<see cref="TacticalPipelineKernel"/>、
    /// <see cref="ChoreographyGraphBuilder"/>、<see cref="CombinatorialSlotSolver"/>）以完成 Tier 1 JIT 编译，
    /// 确保稳态主线程护栏测量严格 0 B 堆分配且 &lt; 0.15ms。
    /// </summary>
    public void WarmupV2HotPath(int iterations = 48)
    {
        var warmGuard = new SyncRealtimeGuard();
        var warmPlan = new CommittedTrajectoryPlan
        {
            Epoch = 1,
            Generation = 1,
            InputSampledAtMs = 0,
            SolvedAtSec = 0f,
            CommitAtSec = 0f,
            IsValid = true,
            SegmentCount = 1
        };
        warmPlan.Segments[0] = new TrajectorySegment
        {
            StartXZ = Vector2.Zero,
            EndXZ = new Vector2(4f, 0f),
            ArriveAtSec = 1.0f,
            DepartAtSec = 2.0f,
            MoveMode = TrajectoryMoveMode.Run,
            StageIndex = 0
        };
        warmGuard.StageCandidatePlan(warmPlan, currentEpoch: 1);

        var arena = FixedArena ?? ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        var domain = WalkableDomain.FromArena(arena);
        var budget = LatencyBudgetModel.FromMeasuredRttP95(150f);
        ReadOnlySpan<HazardPrimitive> warmHazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(8f, 0f), 3.0f, 1.5f, 3.0f, id: 9001)
        ];
        ReadOnlySpan<ForbiddenFacingArc> warmArcs =
        [
            ForbiddenFacingArc.FromGazeSource(Vector2.Zero, new Vector2(0f, -10f), MathF.PI / 4f, 0.5f, 2.0f)
        ];

        for (var i = 0; i < iterations; i++)
        {
            var tSec = (i % 10) * 0.01f;
            var gIn = new RealtimeGuardInput
            {
                CurrentEpoch = 1,
                SampledAtMs = (long)(tSec * 1000f),
                NowSec = tSec,
                SelfPositionXZ = new Vector2(tSec * 4f, 0f),
                SelfFacingRad = 0f,
                MoveSpeedYalmsPerSec = 6.0f,
                LatencyBudget = budget,
                WalkableDomain = domain,
                Goal = GoalSpec.None()
            };
            _ = warmGuard.Evaluate(in gIn, warmHazards, warmArcs, null, _computeClock);
        }
    }

    /// <summary>按固定步长推进一整段 v2 绝本仿真时长并返回扩展真值汇总报告。</summary>
    public V2UltimateSimulationReport RunForV2(
        long totalMs,
        long stepMs = 25,
        Action<MechanicAvoidanceDriver, float>? onBeforeStep = null,
        int? steadyStateStartFrame = null)
    {
        if (!_useV2UltimatePipeline)
            throw new InvalidOperationException("Call EnableV2UltimateMode before RunForV2.");

        _ = RunFor(totalMs, stepMs, onBeforeStep, steadyStateStartFrame);
        return BuildV2Report(steadyStateStartFrame);
    }

    /// <summary>构建 v2 绝本编排完整真值与性能汇总报告。</summary>
    public V2UltimateSimulationReport BuildV2Report(int? steadyStateStartFrame = null)
    {
        var baseReport = BuildReport(steadyStateStartFrame);
        var warmup = Math.Clamp(WarmupFramesForPerfStats, 0, _v2Frames.Count);
        var steadyStart = steadyStateStartFrame is { } explicitStart
            ? Math.Clamp(explicitStart, 0, _v2Frames.Count)
            : Math.Min(_v2Frames.Count, Math.Max(warmup, _v2Frames.Count / 2));

        long totalGuardUs = 0;
        var guardSamples = 0;
        long maxGuardUs = 0;
        long steadyMaxGuardAlloc = 0;

        for (var i = 0; i < _v2Frames.Count; i++)
        {
            var f = _v2Frames[i];
            if (i >= warmup)
            {
                totalGuardUs += f.GuardMicroseconds;
                guardSamples++;
                if (f.GuardMicroseconds > maxGuardUs)
                    maxGuardUs = f.GuardMicroseconds;
            }

            if (i >= steadyStart && f.GuardAllocatedBytes > steadyMaxGuardAlloc)
                steadyMaxGuardAlloc = f.GuardAllocatedBytes;
        }

        var maxRebindsInStage = 0;
        foreach (var kv in _v2RebindsByRule)
        {
            if (kv.Value > maxRebindsInStage)
                maxRebindsInStage = kv.Value;
        }

        var quantizer = _packetQuantizer;
        var executor = _v2Executor;
        return new V2UltimateSimulationReport(
            BaseReport: baseReport,
            LaggedTruthHitCount: _v2LaggedHits.Count,
            LaggedTruthHits: _v2LaggedHits.ToArray(),
            StillnessViolationCount: _v2StillnessViolations,
            FacingViolationCount: _v2FacingViolations,
            NonPonrJobDisruptionCount: _v2NonPonrJobDisruptions,
            SprintReservationViolationCount: _v2SprintReservationViolations,
            SprintTriggerCount: _v2SprintTriggerFrames.Count,
            SprintTriggerFrames: _v2SprintTriggerFrames.ToArray(),
            MaxRebindsInSingleStage: maxRebindsInStage,
            TotalRebinds: _v2TotalRebinds,
            ContinuousBandReprojectionCount: _v2ContinuousReprojectionCount,
            AverageGuardMicroseconds: guardSamples > 0 ? (double)totalGuardUs / guardSamples : 0d,
            MaxGuardMicroseconds: maxGuardUs,
            SteadyStateMaxGuardAllocatedBytes: steadyMaxGuardAlloc,
            TotalPositionPacketsSent: quantizer?.TotalPacketsSent ?? 0,
            Periodic10HzPackets: quantizer?.Periodic10HzPacketCount ?? 0,
            StopFlushPackets: quantizer?.StopFlushPacketCount ?? 0,
            SharpTurnFlushPackets: quantizer?.SharpTurnFlushPacketCount ?? 0,
            MaxObservedPositionLagYalms: quantizer?.MaxObservedPositionLagYalms ?? 0f,
            CompletedAsyncSolves: executor?.CompletedSolveCount ?? 0L,
            PreemptedAsyncSolves: executor?.PreemptedSolveCount ?? 0L,
            RecordedReturnAnchorXZ: _v2RecordedReturnAnchor,
            ReturnLandingErrorYalms: _v2ReturnLandingError,
            V2Frames: _v2Frames.ToArray());
    }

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
        var frameIdxBefore = _frames.Count;
        var queriesBefore = Navigation.SpatialQueryCount;

        // v2 模式：首帧记录初始 10Hz 位置包，使滞后真值查询在 t=0 起有有效基线。
        if (_useV2UltimatePipeline && _packetQuantizer is not null && _packetQuantizer.TotalPacketsSent == 0)
        {
            var initPos = World.Player.PositionYalms;
            _packetQuantizer.RecordClientSample(
                World.MonotonicTimeMs,
                new Vector2(initPos.X, initPos.Z),
                World.Player.FacingRadians,
                World.Player.IsMoving);
        }

        // 1. 驱动真实 CombatRoutineService 单帧（同步触发 ITrustCombatFrameConsumer.OnCombatFrame）。
        CombatService.ProcessFrame(_hotkeys, _timeline, _dispatcher);

        var v2SprintTriggeredThisFrame = false;
        if (_useV2UltimatePipeline)
        {
            var curSprintUses = World.UsedActionCount(SharedCombatFacts.SprintActionId);
            if (curSprintUses > _v2PrevSprintUseCount)
            {
                v2SprintTriggeredThisFrame = true;
                _v2PrevSprintUseCount = curSprintUses;
                _v2SprintTriggerFrames.Add(frameIdxBefore);
                ValidateV2SprintExecution(World.MonotonicTimeMs);
            }
        }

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
        if (!_useV2UltimatePipeline && _frames.Count == 0)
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

        if (_useV2UltimatePipeline)
        {
            _v2Frames.Add(new V2FrameTelemetry(
                FrameIndex: frameIdxBefore,
                TimeMs: World.MonotonicTimeMs,
                Position3D: currentPos,
                FacingRad: World.Player.FacingRadians,
                ActivePlanGeneration: _v2LastActivePlanGen,
                GuardReason: _v2LastGuardReason,
                GuardMicroseconds: _v2LastGuardUs,
                GuardAllocatedBytes: _v2LastGuardAllocBytes,
                SprintTriggeredThisFrame: v2SprintTriggeredThisFrame,
                ReboundThisFrame: _v2LastFrameRebound,
                SelfSlotIndex: _v2LastSelfSlotIndex,
                UsedContinuousBandReprojection: _v2LastUsedContinuousReproj));
        }

        // 5. 推进模拟世界（驱动 MockMemApiMovement.Step 积分、玩家与 NPC 读条推进）。
        var prevMsForAdvance = World.MonotonicTimeMs;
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
        var afterAdvanceMs = World.MonotonicTimeMs;
        var afterAdvanceSec = NowSec;
        if (_useV2UltimatePipeline)
        {
            ProcessV2ServerTruthPhysics(prevSecForAdvance, afterAdvanceSec);
        }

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
        if (_useV2UltimatePipeline)
        {
            _packetQuantizer!.RecordClientSample(
                afterAdvanceMs,
                afterPosXZ,
                World.Player.FacingRadians,
                World.Player.IsMoving);
            EvaluateV2LaggedTruthChecks(prevMsForAdvance, afterAdvanceMs, prevSecForAdvance, afterAdvanceSec);
        }
        else
        {
            EvaluateSettledHostileCasts(afterAdvanceSec, afterPosXZ);
            EvaluateScheduledHazardHits(prevSecForAdvance, afterAdvanceSec, afterPosXZ);
        }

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
            ForceCancelCastCalls: World.CancelledCastCount,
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
        if (_useV2UltimatePipeline)
        {
            OnCombatFrameV2(in frame, isCombatPaused, isCombatStopped);
            return;
        }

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
        var totalRawCount = AppendScheduledHazards(sensedCount, nowSec);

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
            // 若等待点位于前方格（i >= 1），使用求解器已对 Ambiguous 格安全投影的 NextWaypoint。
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
        _v2Executor?.Dispose();
        _installedRotation.Dispose();
        CombatService.Dispose();
    }

    // ==================== v2 绝本编排仿真帧管线与滞后真值校验 ====================

    private void OnCombatFrameV2(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped)
    {
        _ = isCombatPaused;
        _ = isCombatStopped;

        var nowMs = frame.Header.SampledAtMs;
        var nowSec = nowMs / 1000f;
        var playerPos3D = frame.Player.PositionYalms ?? World.Player.PositionYalms;
        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var playerFacing = frame.Player.FacingRadians ?? World.Player.FacingRadians;
        var moveSpeed = Movement.GetMovementSpeed() ?? SolverConfig.DefaultPlayerSpeedYalmsPerSec;

        if (_v2HasPrevPlayerXZ)
        {
            var dt = nowSec - _prevTimeSec;
            _v2CurrentPlayerVelXZ = dt > 1e-4f ? (playerXZ - _v2PrevPlayerXZ) / dt : Vector2.Zero;
        }
        else
        {
            _v2HasPrevPlayerXZ = true;
            _v2CurrentPlayerVelXZ = Vector2.Zero;
        }

        _v2PrevPlayerXZ = playerXZ;

        var arena = FixedArena ?? ArenaBounds.CreateCircle(BossOrigin, 20f);
        var domain = WalkableDomain.FromArena(arena);

        // 1. 提取队友运动学与 8 人编排成员快照。
        var allyCount = ExtractAllies(in frame, _allyBuffer);
        var alliesSpan = _allyBuffer.AsSpan(0, allyCount);
        Kinematics.Update(alliesSpan, BossOrigin, nowSec);
        _lastPartyMode = PartyPlayMode.HumanPartyMode;

        var poseCount = BuildV2PartyPosesAndMembers(in frame, playerXZ, playerFacing, moveSpeed);

        // 2. 极薄剧本原语发射 + Downlink 延迟后的 ActionEffect 即时穿尾解封。
        var choreoBuf = _choreographyBuffer!;
        choreoBuf.Clear();
        _choreographyScript!.EmitChoreography(in frame, ActivePhaseId, choreoBuf);
        var newActionEffectDelivered = DeliverDueV2ActionEffects(nowMs, choreoBuf);

        // 3. Layer 1 因果剧本图展开。
        var strategy = _activeStrategyProfile!;
        var graph = _activeGraph!;
        _graphBuilder!.Build(
            choreoBuf,
            strategy,
            _v2PartyPosesBuffer.AsSpan(0, poseCount),
            LatencyBudget,
            nowSec,
            BossOrigin,
            graph);

        // 4. Layer 2 8 人组合槽位求解与防震荡重绑定。
        _v2LastFrameRebound = false;
        _v2LastUsedContinuousReproj = false;
        var hasSlotResult = false;
        SlotSolveResult slotResult = default;
        var solvedSlotRuleStageIndex = -1;
        uint solvedSlotRuleId = 0u;

        var activeSlotRuleIdx = FindActiveSlotRuleIndex(graph, nowSec);
        if (activeSlotRuleIdx >= 0)
        {
            ref readonly var rule = ref graph.SlotRules[activeSlotRuleIdx];
            var exitMargin = LatencyBudget.ComputeExitMarginSec((_v2ContinuousRunStageMask & (1u << rule.StageIndex)) == 0);
            slotResult = _slotSolver!.Solve(
                in rule,
                strategy,
                _v2SlotMembersBuffer.AsSpan(0, poseCount),
                nowSec,
                exitMargin,
                graph.CoupledConstraints.AsSpan(0, graph.CoupledConstraintCount));
            hasSlotResult = slotResult.AssignmentCount > 0 && slotResult.SelfSlotIndex >= 0;
            solvedSlotRuleStageIndex = rule.StageIndex;
            solvedSlotRuleId = rule.RuleId;
            _v2LastSelfSlotIndex = slotResult.SelfSlotIndex;

            if (slotResult.DidRebindSelf && slotResult.RebindReason != SlotRebindReason.InitialAssignment)
            {
                _v2LastFrameRebound = true;
                _v2TotalRebinds++;
                _v2RebindsByRule[solvedSlotRuleId] = slotResult.TotalSelfRebindsInRule;
            }

            if (slotResult.UsedContinuousBandReprojection)
            {
                _v2LastUsedContinuousReproj = true;
                _v2ContinuousReprojectionCount++;
            }
        }
        else
        {
            _v2LastSelfSlotIndex = -1;
        }

        // 5. 63.0s 跨阶段时间轴疾跑预留评估。
        var sprintCdMs = World.GetCooldownMs(SharedCombatFacts.SprintActionId);
        var sprintBuffRemSec = ReadStatusRemainingSec(in frame, frame.Player.ObjectId, SharedCombatFacts.SprintStatusId);
        var hasAntiKb = ReadAntiKnockbackStatus(in frame, out var antiKbRemSec);
        var hintCount = CollectV2SprintWindowHints(graph, strategy, nowSec);
        var phaseState = TimelinePhaseStateOverride ?? new TimelinePhaseState(ActivePhaseId, nowMs, 0);
        IReadOnlyList<SprintWindowHint>? hintsArg = hintCount > 0 ? new ArraySegment<SprintWindowHint>(_v2SprintHintsBuffer, 0, hintCount) : (IReadOnlyList<SprintWindowHint>?)null;
        _v2LastReservationState = _sprintReservationAdvisor!.Evaluate(
            TimelineSchedule,
            phaseState,
            nowMs,
            sprintCdMs,
            hintsArg);

        // 6. 收集客户端可见危险原语（严格执行 Downlink 75ms 延迟）与禁止朝向弧/静止窗。
        var visibleHazardCount = CollectV2VisibleHazards(graph, nowMs, nowSec);
        var forbiddenArcCount = CollectV2ForbiddenArcs(graph, playerXZ, nowSec);
        var activeStillness = ResolveV2StillnessWindow(graph, nowSec);

        // 7. 构造多阶段问题规约并按 P0 / 20Hz 节拍提交至确定性虚拟延迟执行器。
        var isCasting = frame.Player.IsCasting == true && frame.Player.CastActionId is > 0;
        var castRemSec = isCasting && frame.Player.CastRemainingMs is > 0 and var cRem ? cRem / 1000f : 0f;
        var gcdRemSec = World.GetRemainingGCDMs() * 0.001f;
        var animLockRemSec = World.AnimationLock;

        var shouldSubmit = _v2LastSubmitMs == long.MinValue
            || _v2LastFrameRebound
            || newActionEffectDelivered
            || (nowMs - _v2LastSubmitMs) >= _v2PeriodicSubmitIntervalMs;

        if (shouldSubmit)
        {
            var priority = (_v2LastFrameRebound || newActionEffectDelivered)
                ? ComputeTriggerPriority.P0Critical
                : ComputeTriggerPriority.P2Periodic;

            PopulateV2MultiStageProblem(
                graph,
                arena,
                playerXZ,
                playerFacing,
                moveSpeed,
                isCasting,
                castRemSec,
                gcdRemSec,
                animLockRemSec,
                sprintCdMs * 0.001f,
                sprintBuffRemSec,
                hasAntiKb,
                antiKbRemSec,
                activeStillness,
                visibleHazardCount,
                forbiddenArcCount,
                hasSlotResult,
                in slotResult,
                solvedSlotRuleStageIndex,
                nowSec,
                frame.Player.ObjectId);

            _v2Executor!.SubmitMultiStage(_v2Problem, priority, nowMs, nowSec);
            _v2LastSubmitMs = nowMs;
        }

        // 8. 消费已到达虚拟交付时刻的最新方案并执行主线程同步实时护栏（严格测量 0 B 分配与微秒耗时）。
        var hasDeliveredPlan = _v2Executor!.TryConsumeLatestPlan(out var newlyDeliveredPlan);

        var guardInput = new RealtimeGuardInput
        {
            CurrentEpoch = _v2Executor.CurrentEpoch,
            SampledAtMs = nowMs,
            NowSec = nowSec,
            SelfPositionXZ = playerXZ,
            SelfFacingRad = playerFacing,
            MoveSpeedYalmsPerSec = moveSpeed,
            IsCasting = isCasting,
            RemainingCastSec = castRemSec,
            SlidecastWindowActive = isCasting && castRemSec <= (SimulatedCombatWorld.SlidecastWindowMs / 1000f),
            HasObservedAntiKnockbackImmunity = hasAntiKb,
            AntiKnockbackImmunityRemainingSec = antiKbRemSec,
            StillnessWindow = activeStillness,
            LatencyBudget = LatencyBudget,
            WalkableDomain = domain,
            Goal = hasSlotResult ? GoalSpec.CreatePointAnchor(slotResult.EffectiveTargetXZ, 2.5f) : GoalSpec.None()
        };

        var guardAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        var guardDecision = _realtimeGuard!.Evaluate(
            in guardInput,
            _v2VisibleHazardsBuffer.AsSpan(0, visibleHazardCount),
            _v2ForbiddenArcsBuffer.AsSpan(0, forbiddenArcCount),
            hasDeliveredPlan ? newlyDeliveredPlan : null,
            _computeClock);
        var guardAllocBytes = GC.GetAllocatedBytesForCurrentThread() - guardAllocBefore;

        _v2LastGuardAllocBytes = guardAllocBytes;
        _v2LastGuardUs = guardDecision.ElapsedMicroseconds;
        _v2LastGuardReason = guardDecision.Reason;
        _v2LastActivePlanGen = guardDecision.ActivePlanGeneration;
        _lastHotPathAllocatedBytes = guardAllocBytes;

        // 若护栏触发回退或请求重排，立即下发一次 P0 抢占提交（不阻塞当前帧护栏输出）。
        if (guardDecision.RequestReplan && nowMs > _v2LastSubmitMs)
        {
            PopulateV2MultiStageProblem(
                graph,
                arena,
                playerXZ,
                playerFacing,
                moveSpeed,
                isCasting,
                castRemSec,
                gcdRemSec,
                animLockRemSec,
                sprintCdMs * 0.001f,
                sprintBuffRemSec,
                hasAntiKb,
                antiKbRemSec,
                activeStillness,
                visibleHazardCount,
                forbiddenArcCount,
                hasSlotResult,
                in slotResult,
                solvedSlotRuleStageIndex,
                nowSec,
                frame.Player.ObjectId);
            _v2Executor.SubmitMultiStage(_v2Problem, guardDecision.ReplanPriority, nowMs, nowSec);
            _v2LastSubmitMs = nowMs;
        }

        // 9. 应用朝向锁定（凝视背对 / Return 定身前锁向 / 强制移动锁向）。
        if (guardDecision.HasFacingLock)
        {
            var desiredFacing = SyncRealtimeGuard.WrapAngleRad(guardDecision.LockedFacingRad);
            if (MathF.Abs(SyncRealtimeGuard.WrapAngleRad(desiredFacing - World.Player.FacingRadians)) > 1e-3f)
            {
                World.SetPlayer(World.Player with { FacingRadians = desiredFacing });
            }
        }

        // 10. 发布 WorldHints（透传 SuppressActions / SuppressTargetFacingActions / HoldCasts / ForceCancelCast）。
        var syntheticSolveResult = new SolverResult
        {
            Tier = guardDecision.GuardFallbackActive ? SolveTier.L0Analytic : SolveTier.L1CoarseSipp,
            NeedsMove = guardDecision.NeedsMove,
            TargetPoint = guardDecision.TargetPointXZ,
            NextWaypoint = guardDecision.TargetPointXZ,
            HasSippWait = guardDecision.IsWaiting,
            MustInterruptCast = guardDecision.ForceCancelCast,
            WantSprint = guardDecision.WantSprint,
            WantAntiKnockback = guardDecision.WantAntiKnockback,
            TimeUntilMandatoryMoveSec = guardDecision.NeedsMove ? 0f : float.PositiveInfinity,
            ElapsedMicroseconds = guardDecision.ElapsedMicroseconds
        };
        var hintsCtx = new TrustSolverHintsContext
        {
            SampledAtMs = nowMs,
            IsMovingToSafety = guardDecision.NeedsMove && !guardDecision.IsWaiting,
            KnockbackLeadMs = 3_000,
            RaidwideLeadMs = 5_000,
            TankBusterLeadMs = 5_000,
            SuppressActions = guardDecision.SuppressActions,
            SuppressTargetFacingActions = guardDecision.SuppressTargetFacingActions,
            ImminentSpecialMode = guardDecision.ImminentSpecialMode,
            ForbiddenDirectionsActive = guardDecision.ForbiddenDirectionsActive,
            HasActiveModule = true
        };
        var hintsOutput = TrustSolverHintsAdapter.Convert(in syntheticSolveResult, in hintsCtx);
        HintsChannel.Publish(in hintsOutput, nowMs);

        // 11. 驱动单一运动主权仲裁器（静止急停立即断输入触发 StopFlush）。
        MicroMovementRequest microReq;
        if (guardDecision.Reason == RealtimeGuardReason.StillnessEmergencyStop || guardDecision.IsWaiting || !guardDecision.NeedsMove)
        {
            if (Movement.IsOverrideActive)
                Movement.Stop();
            microReq = MicroMovementRequest.None;
        }
        else
        {
            var moveTargetXZ = guardDecision.TargetPointXZ;
            var distToTarget = Vector2.Distance(playerXZ, moveTargetXZ);
            if (distToTarget <= Arbiter.ArrivalDeadbandYalms && guardDecision.DesiredVelocityXZ.LengthSquared() > 1e-4f)
            {
                var velDir = Vector2.Normalize(guardDecision.DesiredVelocityXZ);
                moveTargetXZ = playerXZ + (velDir * (Arbiter.ArrivalDeadbandYalms + 0.35f));
                if (!arena.IsUnbounded)
                    moveTargetXZ = arena.ClampInside(moveTargetXZ, applyPlayerInset: true);
            }

            microReq = new MicroMovementRequest(
                IsActive: true,
                HasActiveHazard: visibleHazardCount > 0 || graph.ActiveStageCount > 0,
                TargetPoint3D: new Vector3(moveTargetXZ.X, playerPos3D.Y, moveTargetXZ.Y));
        }

        var arbiterDecision = Arbiter.Update(playerPos3D, in microReq, MacroMovementRequest.None, nowSec);

        // 12. 真实走 CombatRoutineService.RequestSprintScheduled（遵守 63s 预留与 RDM 1249 / NIN 496 职业护栏）。
        _v2LastHadDisruptiveStatus = SprintJobGuardrails.HasDisruptiveStatus(in frame);
        if (guardDecision.Reason != RealtimeGuardReason.StillnessEmergencyStop && !guardDecision.SuppressActions)
        {
            TrySubmitV2ScheduledSprint(nowMs, nowSec, sprintCdMs, sprintBuffRemSec, in guardDecision);
        }

        _lastSolverResult = syntheticSolveResult;
        _lastArbiterDecision = arbiterDecision;
        _lastHintsOutput = hintsOutput;
        if (guardDecision.IsWaiting)
            _sawSippWait = true;
    }

    private int BuildV2PartyPosesAndMembers(in CombatFrame frame, Vector2 playerXZ, float playerFacing, float playerSpeed)
    {
        var count = 0;
        var playerId = frame.Player.ObjectId;
        var selfMeta = FindPartyMeta(playerId);

        _v2PartyPosesBuffer[count] = new TacticalAllyPose
        {
            EntityId = playerId,
            PositionXZ = playerXZ,
            VelocityXZ = _v2CurrentPlayerVelXZ,
            FacingRad = playerFacing,
            PartyPosition = selfMeta?.PartyPosition ?? PartyPosition.D1,
            Role = selfMeta?.Role ?? World.Player.Role ?? JobRole.MeleeDps,
            IsAlive = frame.Player.IsDead != true,
            IsIncapacitated = false,
            IsCasting = frame.Player.IsCasting == true,
            IsNpcBuddy = false
        };
        _v2SlotMembersBuffer[count] = new SlotMemberState
        {
            EntityId = playerId,
            PartyPosition = selfMeta?.PartyPosition ?? PartyPosition.D1,
            Role = selfMeta?.Role ?? World.Player.Role ?? JobRole.MeleeDps,
            PositionXZ = playerXZ,
            VelocityXZ = _v2CurrentPlayerVelXZ,
            IsAlive = frame.Player.IsDead != true,
            IsIncapacitated = false,
            MoveSpeedYalmsPerSec = playerSpeed,
            Symbol = selfMeta?.Symbol ?? PairSymbol.None,
            GroupTag = selfMeta?.GroupTag ?? SlotGroupTag.None,
            DynamicRank = selfMeta?.DynamicRank ?? 0,
            PartnerEntityId = selfMeta?.PartnerEntityId ?? 0UL,
            IsSelf = true
        };
        count++;

        var party = frame.Party.Span;
        for (var i = 0; i < party.Length && count < TacticalInputSlot.MaxAllies; i++)
        {
            ref readonly var m = ref party[i];
            if (m.ObjectId == 0 || m.ObjectId == playerId || m.PositionYalms is not { } pos3)
                continue;

            var posXZ = new Vector2(pos3.X, pos3.Z);
            var velXZ = Kinematics.TryGetKinematics(m.ObjectId, out var kin) ? kin.Velocity : Vector2.Zero;
            var meta = FindPartyMeta(m.ObjectId);
            var isAlive = m.IsDead != true && (meta?.IsAlive ?? true);

            _v2PartyPosesBuffer[count] = new TacticalAllyPose
            {
                EntityId = m.ObjectId,
                PositionXZ = posXZ,
                VelocityXZ = velXZ,
                FacingRad = meta?.FacingRad ?? 0f,
                PartyPosition = meta?.PartyPosition ?? PartyPosition.None,
                Role = meta?.Role ?? m.Role ?? JobRole.MeleeDps,
                IsAlive = isAlive,
                IsIncapacitated = meta?.IsIncapacitated ?? false,
                IsCasting = false,
                IsNpcBuddy = m.IsNpcBuddy
            };
            _v2SlotMembersBuffer[count] = new SlotMemberState
            {
                EntityId = m.ObjectId,
                PartyPosition = meta?.PartyPosition ?? PartyPosition.None,
                Role = meta?.Role ?? m.Role ?? JobRole.MeleeDps,
                PositionXZ = posXZ,
                VelocityXZ = velXZ,
                IsAlive = isAlive,
                IsIncapacitated = meta?.IsIncapacitated ?? false,
                MoveSpeedYalmsPerSec = meta?.MoveSpeedYalmsPerSec ?? 6.0f,
                Symbol = meta?.Symbol ?? PairSymbol.None,
                GroupTag = meta?.GroupTag ?? SlotGroupTag.None,
                DynamicRank = meta?.DynamicRank ?? 0,
                PartnerEntityId = meta?.PartnerEntityId ?? 0UL,
                IsSelf = false
            };
            count++;
        }

        return count;
    }

    private V2PartyMemberMeta? FindPartyMeta(ulong entityId)
    {
        for (var i = 0; i < _v2PartyMeta.Count; i++)
        {
            if (_v2PartyMeta[i].EntityId == entityId)
                return _v2PartyMeta[i];
        }

        return null;
    }

    private bool DeliverDueV2ActionEffects(long nowMs, ChoreographySubmissionBuffer buffer)
    {
        var anyNew = false;
        for (var i = 0; i < _v2ActionEffectConfirmations.Count; i++)
        {
            var item = _v2ActionEffectConfirmations[i];
            if (nowMs < item.ClientVisibleAtMs)
                continue;

            if (!item.Delivered)
            {
                item.Delivered = true;
                anyNew = true;
            }

            buffer.ConfirmTrailingWaveActionEffect(item.RuleId, item.WaveIndex, item.ServerResolvedAtSec);
            for (var h = 0; h < _v2TruthHazards.Count; h++)
            {
                var th = _v2TruthHazards[h];
                if (th.Spec.TrailingRuleId == item.RuleId && th.Spec.TrailingWaveIndex == item.WaveIndex)
                {
                    th.ConfirmedByActionEffect = true;
                    th.ActionEffectConfirmedAtSec = item.ServerResolvedAtSec;
                }
            }
        }

        return anyNew;
    }

    private static int FindActiveSlotRuleIndex(ChoreographyGraph graph, float nowSec)
    {
        var bestIdx = -1;
        var bestResolve = float.PositiveInfinity;
        for (var i = 0; i < graph.SlotRuleCount; i++)
        {
            ref readonly var rule = ref graph.SlotRules[i];
            if (rule.ResolveAtSec < nowSec - 0.05f)
                continue;
            if (rule.ActivateAtSec <= nowSec + 0.50f && rule.ResolveAtSec < bestResolve)
            {
                bestResolve = rule.ResolveAtSec;
                bestIdx = i;
            }
        }

        if (bestIdx < 0)
        {
            for (var i = 0; i < graph.SlotRuleCount; i++)
            {
                ref readonly var rule = ref graph.SlotRules[i];
                if (rule.ResolveAtSec >= nowSec - 0.05f && rule.ResolveAtSec < bestResolve)
                {
                    bestResolve = rule.ResolveAtSec;
                    bestIdx = i;
                }
            }
        }

        return bestIdx;
    }

    private int CollectV2SprintWindowHints(ChoreographyGraph graph, StrategyProfile strategy, float nowSec)
    {
        var count = 0;
        for (var i = 0; i < graph.SprintWindowCount && count < _v2SprintHintsBuffer.Length; i++)
        {
            ref readonly var sw = ref graph.SprintWindows[i];
            if (sw.WindowEndSec < nowSec)
                continue;
            if (!sw.IsMandatory && sw.Priority != SprintDirectivePriority.MandatoryHard)
                continue;

            _v2SprintHintsBuffer[count++] = sw.ToSprintWindowHint();
        }

        if (strategy.SprintWindows is { Count: > 0 })
        {
            for (var i = 0; i < strategy.SprintWindows.Count && count < _v2SprintHintsBuffer.Length; i++)
            {
                var dto = strategy.SprintWindows[i];
                if (dto is null || !dto.IsMandatory || dto.WindowEndSec < nowSec)
                    continue;
                _v2SprintHintsBuffer[count++] = dto.ToSprintWindowHint();
            }
        }

        return count;
    }

    private int CollectV2VisibleHazards(ChoreographyGraph graph, long nowMs, float nowSec)
    {
        var count = 0;
        var quantizer = _packetQuantizer!;

        // 1. 先纳入剧本图展开的有效原语（已由 ActionEffect 确认解封且到时的穿尾波立即剔除）。
        for (var i = 0; i < graph.PrimitiveCount && count < _v2VisibleHazardsBuffer.Length; i++)
        {
            ref readonly var item = ref graph.Primitives[i];
            if (item.IsReleasedByActionEffect && nowSec >= item.SafeReentryAtSec)
                continue;
            if (item.Hazard.EndSec <= nowSec && (!item.IsTrailingWave || nowSec >= item.SafeReentryAtSec))
                continue;

            _v2VisibleHazardsBuffer[count++] = item.Hazard;
        }

        // 2. 纳入经 Downlink 75ms 延迟后对客户端可见的外置真值危险原语（按 ID 去重）。
        for (var i = 0; i < _v2TruthHazards.Count && count < _v2VisibleHazardsBuffer.Length; i++)
        {
            var th = _v2TruthHazards[i];
            var clientVisibleMs = quantizer.ComputeClientVisibleAtMs(th.Spec.ServerAnnouncedAtMs);
            if (nowMs < clientVisibleMs)
                continue;

            if (th.ConfirmedByActionEffect && float.IsFinite(th.ActionEffectConfirmedAtSec) && nowSec >= th.ActionEffectConfirmedAtSec)
                continue;

            var h = th.Spec.TruthPrimitive;
            if (h.EndSec <= nowSec && !th.Spec.ApplyServerTickJitter)
                continue;
            if (nowMs > th.EffectiveServerEndMs + 150L)
                continue;

            if (!ContainsHazardId(_v2VisibleHazardsBuffer.AsSpan(0, count), h.Id))
                _v2VisibleHazardsBuffer[count++] = h;
        }

        return count;
    }

    private static bool ContainsHazardId(ReadOnlySpan<HazardPrimitive> hazards, uint id)
    {
        if (id == 0)
            return false;
        for (var i = 0; i < hazards.Length; i++)
        {
            if (hazards[i].Id == id)
                return true;
        }

        return false;
    }

    private int CollectV2ForbiddenArcs(ChoreographyGraph graph, Vector2 playerXZ, float nowSec)
    {
        var count = 0;
        for (var i = 0; i < graph.TemporalAnchorCount && count < _v2ForbiddenArcsBuffer.Length; i++)
        {
            ref readonly var ta = ref graph.TemporalAnchors[i];
            if (!ta.HasGazeForbiddenArc || ta.GazeForbiddenArc.ExpireAtSec < nowSec)
                continue;
            _v2ForbiddenArcsBuffer[count++] = ta.GazeForbiddenArc;
        }

        for (var i = 0; i < graph.KinematicsOverrideCount && count < _v2ForbiddenArcsBuffer.Length; i++)
        {
            ref readonly var ko = ref graph.KinematicsOverrides[i];
            if (ko.Spec.Kind != KinematicsOverrideKind.GazeAway || ko.Spec.EndSec < nowSec)
                continue;
            var halfAngle = ko.Spec.GazeHalfAngleRad > 1e-3f ? ko.Spec.GazeHalfAngleRad : MathF.PI / 4f;
            _v2ForbiddenArcsBuffer[count++] = ForbiddenFacingArc.FromGazeSource(
                playerXZ,
                ko.Spec.SourceOriginXZ,
                halfAngle,
                ko.Spec.StartSec,
                ko.Spec.EndSec,
                isReturnStun: false);
        }

        return count;
    }

    private static StillnessWindowSpec ResolveV2StillnessWindow(ChoreographyGraph graph, float nowSec)
    {
        StillnessWindowSpec chosen = default;
        var earliestStart = float.PositiveInfinity;

        for (var i = 0; i < graph.KinematicsOverrideCount; i++)
        {
            ref readonly var ko = ref graph.KinematicsOverrides[i];
            if (ko.Spec.Kind is not (KinematicsOverrideKind.Stillness or KinematicsOverrideKind.Pyretic or KinematicsOverrideKind.DeepFreeze))
                continue;
            if (ko.Spec.StatusRemovedOrResolved && nowSec >= ko.Spec.StartSec)
                continue;
            if (nowSec > ko.FallbackReleaseSec + 0.10f)
                continue;

            if (ko.Spec.StartSec < earliestStart)
            {
                earliestStart = ko.Spec.StartSec;
                var mode = ko.Spec.Kind switch
                {
                    KinematicsOverrideKind.Pyretic => WorldSpecialMode.Pyretic,
                    KinematicsOverrideKind.DeepFreeze => WorldSpecialMode.Freezing,
                    _ => WorldSpecialMode.NoMovement
                };
                chosen = new StillnessWindowSpec
                {
                    IsActive = true,
                    Mode = mode,
                    StartSec = ko.Spec.StartSec,
                    ScheduledEndSec = ko.Spec.EndSec,
                    StatusRemovedOrResolved = ko.Spec.StatusRemovedOrResolved
                };
            }
        }

        return chosen;
    }

    private void PopulateV2MultiStageProblem(
        ChoreographyGraph graph,
        ArenaBounds arena,
        Vector2 playerXZ,
        float playerFacing,
        float moveSpeed,
        bool isCasting,
        float castRemSec,
        float gcdRemSec,
        float animLockRemSec,
        float sprintCdRemSec,
        float sprintBuffRemSec,
        bool hasAntiKb,
        float antiKbRemSec,
        StillnessWindowSpec activeStillness,
        int visibleHazardCount,
        int forbiddenArcCount,
        bool hasSlotResult,
        in SlotSolveResult slotResult,
        int solvedSlotRuleStageIndex,
        float nowSec,
        ulong selfEntityId)
    {
        _v2Problem.Clear();
        _v2Problem.NowSec = nowSec;

        // 前向预测起算原点 t_commit = t_0 + T_hat_solve：优先从当前已承诺轨迹精确外推。
        var estSec = _v2Executor!.EstimatedSolveLatencySec;
        var originTimeSec = nowSec + estSec;
        var originPosXZ = playerXZ;
        if (_v2Executor.TryGetActivePlan(out var activePlan)
            && activePlan.EvaluateAt(originTimeSec, out var originSample)
            && Vector2.Distance(originSample.PositionXZ, playerXZ) <= 0.60f
            && !(isCasting && castRemSec > (SimulatedCombatWorld.SlidecastWindowMs / 1000f)))
        {
            originPosXZ = originSample.PositionXZ;
        }
        else if (!isCasting || castRemSec <= (SimulatedCombatWorld.SlidecastWindowMs / 1000f))
        {
            var ext = playerXZ + (_v2CurrentPlayerVelXZ * estSec);
            originPosXZ = arena.IsUnbounded ? ext : arena.ClampInside(ext, applyPlayerInset: true);
        }

        _v2Problem.SolveOriginTimeSec = originTimeSec;
        _v2Problem.StartPositionXZ = originPosXZ;
        _v2Problem.StartVelocityXZ = _v2CurrentPlayerVelXZ;
        _v2Problem.StartFacingRad = playerFacing;
        _v2Problem.NormalMoveSpeedYalmsPerSec = 6.0f;
        _v2Problem.SprintMoveSpeedYalmsPerSec = 7.8f;
        _v2Problem.IsCasting = isCasting;
        _v2Problem.RemainingCastSec = castRemSec;
        _v2Problem.SlidecastWindowActive = isCasting && castRemSec <= (SimulatedCombatWorld.SlidecastWindowMs / 1000f);
        _v2Problem.GcdRemainingSec = gcdRemSec;
        _v2Problem.AnimationLockRemainingSec = animLockRemSec;
        _v2Problem.SprintCooldownRemainingSec = sprintCdRemSec;
        _v2Problem.SprintBuffRemainingSec = sprintBuffRemSec;
        _v2Problem.SprintDurationSec = 10.0f;
        _v2Problem.SprintReservedByTimeline = _v2LastReservationState.IsReservedForUpcomingMechanic;
        _v2Problem.NextMandatorySprintInSec = _v2LastReservationState.NextMandatoryWindowInMs is { } nextMs
            ? nextMs / 1000f
            : float.PositiveInfinity;
        _v2Problem.IsDegradePlanRequired = _v2LastReservationState.IsDegradePlanRequired;
        _v2Problem.HasObservedAntiKnockbackImmunity = hasAntiKb;
        _v2Problem.AntiKnockbackImmunityRemainingSec = antiKbRemSec;
        _v2Problem.Arena = arena;
        _v2Problem.LatencyBudget = LatencyBudget;
        _v2Problem.SolverConfig = SolverConfig;
        _v2Problem.GlobalStillnessWindow = activeStillness;

        // 填充可见危险原语并标记已实测 ActionEffect 解封的位图。
        var hc = Math.Min(visibleHazardCount, MultiStagePlanProblem.MaxHazards);
        ulong confirmedMask = 0UL;
        for (var i = 0; i < hc; i++)
        {
            var h = _v2VisibleHazardsBuffer[i];
            _v2Problem.Hazards[i] = h;
            if (IsHazardConfirmedByActionEffect(graph, h.Id))
                confirmedMask |= 1UL << i;
        }

        _v2Problem.HazardCount = hc;
        _v2Problem.ActionEffectConfirmedHazardMask = confirmedMask;

        // 填充全局凝视禁止弧。
        var ac = Math.Min(forbiddenArcCount, MultiStagePlanProblem.MaxForbiddenArcs);
        for (var i = 0; i < ac; i++)
            _v2Problem.ForbiddenArcs[i] = _v2ForbiddenArcsBuffer[i];
        _v2Problem.ForbiddenArcCount = ac;

        // 填充动态连线距离带约束。
        var tc = 0;
        for (var i = 0; i < graph.CoupledConstraintCount && tc < MultiStagePlanProblem.MaxTethers; i++)
        {
            ref readonly var cc = ref graph.CoupledConstraints[i];
            if (cc.Kind is not (CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MinDistanceOnly or CoupledConstraintKind.MaxDistanceOnly))
                continue;
            if (cc.EntityAId != 0 && cc.EntityAId != selfEntityId)
                continue;
            if (cc.ResolveAtSec < nowSec - 0.05f)
                continue;

            var partnerPos = cc.StaticAnchorXZ;
            var partnerVel = Vector2.Zero;
            if (cc.EntityBId != 0 && TryFindPartyPose(cc.EntityBId, out var partnerPose))
            {
                partnerPos = partnerPose.PositionXZ;
                partnerVel = partnerPose.VelocityXZ;
            }

            _v2Problem.Tethers[tc++] = new CoupledTetherSpec
            {
                TetherId = cc.RuleId,
                PartnerEntityId = cc.EntityBId,
                PartnerStartXZ = partnerPos,
                PartnerVelocityXZ = partnerVel,
                RefTimeSec = nowSec,
                StartSec = cc.ActivateAtSec,
                EndSec = cc.ResolveAtSec,
                MinDistanceYalms = cc.MinDistanceYalms,
                MaxDistanceYalms = cc.MaxDistanceYalms > 0f ? cc.MaxDistanceYalms : float.PositiveInfinity,
                JitterMarginYalms = CoupledTetherSpec.DefaultJitterMarginYalms
            };
        }

        _v2Problem.TetherCount = tc;

        // 映射 Layer 1 活跃未过期的阶段到 MultiStagePlanProblem.Stages[0..m-1]。
        Span<int> origToCompact = stackalloc int[ChoreographyGraph.MaxStages];
        origToCompact.Fill(-1);
        Span<int> compactToOrig = stackalloc int[MultiStagePlanProblem.MaxStages];
        var stageCount = 0;

        for (var s = 0; s < ChoreographyGraph.MaxStages && stageCount < MultiStagePlanProblem.MaxStages; s++)
        {
            ref readonly var node = ref graph.Stages[s];
            if (!node.IsActive)
                continue;
            if (float.IsFinite(node.ResolveSec) && node.ResolveSec < nowSec - 0.05f)
                continue;

            origToCompact[s] = stageCount;
            compactToOrig[stageCount] = s;
            stageCount++;
        }

        // 若无剧本图阶段（但存在可见危险原语），自动降级构造单阶段。
        if (stageCount == 0)
        {
            var latestEnd = nowSec + 1.0f;
            ulong mask = 0UL;
            for (var i = 0; i < hc; i++)
            {
                mask |= 1UL << i;
                if (_v2Problem.Hazards[i].EndSec > latestEnd)
                    latestEnd = _v2Problem.Hazards[i].EndSec;
            }

            var flags = (_v2ContinuousRunStageMask & 1u) == 0 ? StageFlags.StopAtStageAnchor : StageFlags.None;
            if (activeStillness.IsActive)
                flags |= StageFlags.HasStillnessWindow;

            _v2Problem.Stages[0] = new StageSpec
            {
                StageIndex = 0,
                StageId = 1u,
                SnapSec = MathF.Max(originTimeSec + 0.5f, latestEnd - 0.25f),
                ClearSec = MathF.Max(originTimeSec + 0.8f, latestEnd),
                ActiveHazardMask = mask,
                ActionEffectConfirmedMask = confirmedMask,
                HasSlotAnchor = hasSlotResult,
                SlotAnchorXZ = hasSlotResult ? slotResult.EffectiveTargetXZ : playerXZ,
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 3.0f,
                ReturnAnchorStageIndex = -1,
                StillnessWindow = activeStillness,
                Flags = flags,
                MinDwellSec = 0.35f
            };
            _v2Problem.StageCount = 1;
            return;
        }

        for (var c = 0; c < stageCount; c++)
        {
            var origStage = compactToOrig[c];
            ref readonly var node = ref graph.Stages[origStage];
            var snapSec = float.IsFinite(node.ResolveSec) ? MathF.Max(originTimeSec + 0.15f, node.ResolveSec) : originTimeSec + 1.0f;
            var clearSec = snapSec + 0.30f;

            var flags = (_v2ContinuousRunStageMask & (1u << origStage)) == 0
                ? StageFlags.StopAtStageAnchor
                : StageFlags.None;

            var hasAnchor = false;
            var anchorXZ = Vector2.Zero;
            var anchorRadius = 0.5f;
            var anchorWeight = 3.5f;
            sbyte returnAnchorStageIdx = -1;
            KnockbackPreImage kb = default;
            ForcedMarchSpec fm = default;
            StillnessWindowSpec stStillness = default;
            ForbiddenFacingArc stArc = default;
            CrystalProtectionZone crystal = default;

            if (hasSlotResult && origStage == solvedSlotRuleStageIndex)
            {
                hasAnchor = true;
                anchorXZ = slotResult.EffectiveTargetXZ;
                anchorWeight = 4.5f;
            }

            // 检查分身锚点映射。
            for (var b = 0; b < graph.CloneBindingCount; b++)
            {
                ref readonly var cb = ref graph.CloneBindings[b];
                if (cb.PlayerEntityId == selfEntityId && cb.StageIndex == origStage && cb.ProjectedKind == CloneProjectedMechanicKind.AnchorPosition && !hasAnchor)
                {
                    hasAnchor = true;
                    anchorXZ = cb.ProjectedAnchorXZ;
                    anchorWeight = 3.5f;
                }
            }

            // 检查友方水晶保护禁区。
            for (var ci = 0; ci < graph.CoupledConstraintCount; ci++)
            {
                ref readonly var cc = ref graph.CoupledConstraints[ci];
                if (cc.Kind == CoupledConstraintKind.FriendlyExclusionMinkowski && cc.StageIndex == origStage)
                {
                    crystal = new CrystalProtectionZone
                    {
                        IsActive = true,
                        CenterXZ = cc.StaticAnchorXZ,
                        CrystalRadiusYalms = cc.ProtectedRadiusYalms,
                        PlayerAoeRadiusYalms = cc.PlayerAoeRadiusYalms
                    };
                    flags |= StageFlags.HasAllyCrystalZone;
                    break;
                }
            }

            // 检查 Return 回返锚点约束。
            for (var ti = 0; ti < graph.TemporalAnchorCount; ti++)
            {
                ref readonly var ta = ref graph.TemporalAnchors[ti];
                if (ta.OwnerEntityId != 0 && ta.OwnerEntityId != selfEntityId)
                    continue;

                if (ta.PlacementStageIndex == origStage)
                {
                    flags |= StageFlags.HasReturnPlacement;
                    if (!hasAnchor)
                    {
                        hasAnchor = true;
                        anchorXZ = ta.EffectiveAnchorXZ;
                        anchorRadius = ta.ToleranceYalms;
                        anchorWeight = 2.5f;
                    }
                }

                if (ta.ReturnStageIndex == origStage)
                {
                    flags |= StageFlags.HasReturnTrigger;
                    var mappedPlace = ta.PlacementStageIndex < origToCompact.Length ? origToCompact[ta.PlacementStageIndex] : -1;
                    if (mappedPlace >= 0 && mappedPlace < c)
                    {
                        returnAnchorStageIdx = (sbyte)mappedPlace;
                    }
                    else if (_v2RecordedReturnAnchor is { } recorded)
                    {
                        hasAnchor = true;
                        anchorXZ = recorded;
                        anchorWeight = 6.0f;
                    }

                    if (ta.HasGazeForbiddenArc)
                    {
                        stArc = ta.GazeForbiddenArc;
                        flags |= StageFlags.HasForbiddenArc;
                    }
                }
            }

            // 检查运动学覆写（静止、凝视、击退、强移）。
            for (var ki = 0; ki < graph.KinematicsOverrideCount; ki++)
            {
                ref readonly var ko = ref graph.KinematicsOverrides[ki];
                if (ko.Spec.StageIndex != origStage)
                    continue;
                if (ko.Spec.TargetEntityId != 0 && ko.Spec.TargetEntityId != selfEntityId)
                    continue;

                switch (ko.Spec.Kind)
                {
                    case KinematicsOverrideKind.Stillness:
                    case KinematicsOverrideKind.Pyretic:
                    case KinematicsOverrideKind.DeepFreeze:
                        stStillness = new StillnessWindowSpec
                        {
                            IsActive = true,
                            Mode = ko.Spec.Kind == KinematicsOverrideKind.Pyretic ? WorldSpecialMode.Pyretic : WorldSpecialMode.NoMovement,
                            StartSec = ko.Spec.StartSec,
                            ScheduledEndSec = ko.Spec.EndSec,
                            StatusRemovedOrResolved = ko.Spec.StatusRemovedOrResolved
                        };
                        flags |= StageFlags.HasStillnessWindow;
                        break;

                    case KinematicsOverrideKind.GazeAway:
                        stArc = ForbiddenFacingArc.FromGazeSource(
                            playerXZ,
                            ko.Spec.SourceOriginXZ,
                            ko.Spec.GazeHalfAngleRad > 1e-3f ? ko.Spec.GazeHalfAngleRad : MathF.PI / 4f,
                            ko.Spec.StartSec,
                            ko.Spec.EndSec,
                            isReturnStun: false);
                        flags |= StageFlags.HasForbiddenArc;
                        break;

                    case KinematicsOverrideKind.Knockback:
                    case KinematicsOverrideKind.KnockbackThenForcedMarch:
                        kb = ko.Spec.IsDirectionalKnockback
                            ? KnockbackPreImage.CreateDirectional(
                                ko.Spec.KnockbackDirectionXZ,
                                ko.Spec.KnockbackDistanceYalms,
                                ko.Spec.StartSec,
                                MathF.Max(0.25f, ko.Spec.EndSec - ko.Spec.StartSec),
                                canBePreventedByAntiKnockback: !ko.Spec.IgnoresAntiKnockback)
                            : KnockbackPreImage.CreateRadial(
                                ko.Spec.SourceOriginXZ,
                                ko.Spec.KnockbackDistanceYalms,
                                ko.Spec.StartSec,
                                MathF.Max(0.25f, ko.Spec.EndSec - ko.Spec.StartSec),
                                canBePreventedByAntiKnockback: !ko.Spec.IgnoresAntiKnockback);
                        flags |= StageFlags.HasKnockback;

                        if (ko.Spec.Kind == KinematicsOverrideKind.KnockbackThenForcedMarch && ko.Spec.ForcedMarchDistanceYalms > 0f)
                        {
                            fm = CreateForcedMarchSpec(ko.Spec);
                            flags |= StageFlags.HasForcedMarch;
                        }

                        break;

                    case KinematicsOverrideKind.ForcedMarch:
                        if (ko.Spec.ForcedMarchDistanceYalms > 0f)
                        {
                            fm = CreateForcedMarchSpec(ko.Spec);
                            flags |= StageFlags.HasForcedMarch;
                        }

                        break;
                }
            }

            // 检查本阶段是否声明硬性疾跑窗口（仅当前时刻已进入窗口启动段才置位 RequiresSprintHard，避免跨阶段过早预支）。
            for (var si = 0; si < graph.SprintWindowCount; si++)
            {
                ref readonly var sw = ref graph.SprintWindows[si];
                if (sw.StageIndex == origStage
                    && (sw.IsMandatory || sw.Priority == SprintDirectivePriority.MandatoryHard)
                    && nowSec >= sw.WindowStartSec
                    && nowSec <= sw.WindowEndSec)
                {
                    flags |= StageFlags.RequiresSprintHard;
                    break;
                }
            }

            // 关联属于该阶段时间窗内的危险原语位图（若存在穿尾多波或当前阶段跨多波则留 0 交由精确时间窗自动关联）。
            ulong stageHazardMask = 0UL;
            var stageHasTrailingWave = false;
            for (var pi = 0; pi < graph.PrimitiveCount; pi++)
            {
                if (graph.Primitives[pi].StageIndex == origStage && graph.Primitives[pi].IsTrailingWave)
                {
                    stageHasTrailingWave = true;
                    break;
                }
            }

            if (!stageHasTrailingWave)
            {
                for (var hi = 0; hi < hc; hi++)
                {
                    ref readonly var h = ref _v2Problem.Hazards[hi];
                    if (h.StartSec <= snapSec + 0.50f && h.EndSec >= snapSec - 0.50f)
                        stageHazardMask |= 1UL << hi;
                }
            }

            _v2Problem.Stages[c] = new StageSpec
            {
                StageIndex = (byte)c,
                StageId = (uint)(origStage + 1),
                SnapSec = snapSec,
                ClearSec = clearSec,
                ActiveHazardMask = stageHazardMask,
                ActionEffectConfirmedMask = confirmedMask,
                HasSlotAnchor = hasAnchor,
                SlotAnchorXZ = anchorXZ,
                SlotAnchorRadiusYalms = anchorRadius,
                SlotAnchorWeight = anchorWeight,
                StageGoal = hasAnchor ? GoalSpec.CreatePointAnchor(anchorXZ, anchorWeight) : GoalSpec.None(),
                ReturnAnchorStageIndex = returnAnchorStageIdx,
                Knockback = kb,
                ForcedMarch = fm,
                StillnessWindow = stStillness,
                ForbiddenArc = stArc,
                AllyCrystalZone = crystal,
                Flags = flags,
                MinDwellSec = (flags & StageFlags.StopAtStageAnchor) != 0 ? 0.30f : 0.05f
            };
        }

        _v2Problem.StageCount = stageCount;
    }

    private static ForcedMarchSpec CreateForcedMarchSpec(in KinematicsOverrideSpec spec)
    {
        var angleOffset = SyncRealtimeGuard.WrapAngleRad(spec.ForcedMarchAngleOffsetRad);
        ForcedMarchDirectionKind kind;
        if (MathF.Abs(angleOffset) < 0.25f)
            kind = ForcedMarchDirectionKind.Forward;
        else if (MathF.Abs(MathF.Abs(angleOffset) - MathF.PI) < 0.25f)
            kind = ForcedMarchDirectionKind.Backward;
        else if (angleOffset > 0f)
            kind = ForcedMarchDirectionKind.Right;
        else
            kind = ForcedMarchDirectionKind.Left;

        return new ForcedMarchSpec
        {
            IsActive = true,
            DirectionKind = kind,
            DistanceYalms = spec.ForcedMarchDistanceYalms,
            TriggerSec = spec.StartSec + 0.35f,
            DurationSec = MathF.Max(0.35f, spec.ForcedMarchDurationSec)
        };
    }

    private bool IsHazardConfirmedByActionEffect(ChoreographyGraph graph, uint hazardId)
    {
        if (hazardId == 0)
            return false;

        for (var i = 0; i < graph.PrimitiveCount; i++)
        {
            ref readonly var p = ref graph.Primitives[i];
            if (p.Hazard.Id == hazardId && p.IsReleasedByActionEffect)
                return true;
        }

        for (var i = 0; i < _v2TruthHazards.Count; i++)
        {
            if (_v2TruthHazards[i].Spec.TruthPrimitive.Id == hazardId && _v2TruthHazards[i].ConfirmedByActionEffect)
                return true;
        }

        return false;
    }

    private bool TryFindPartyPose(ulong entityId, out TacticalAllyPose pose)
    {
        for (var i = 0; i < _v2PartyPosesBuffer.Length; i++)
        {
            if (_v2PartyPosesBuffer[i].EntityId == entityId)
            {
                pose = _v2PartyPosesBuffer[i];
                return true;
            }
        }

        pose = default;
        return false;
    }

    private void TrySubmitV2ScheduledSprint(
        long nowMs,
        float nowSec,
        float sprintCdMs,
        float sprintBuffRemSec,
        in RealtimeGuardDecision guardDecision)
    {
        if (sprintBuffRemSec > 0.05f || sprintCdMs > 50f)
            return;

        // 1. 若有测试显式注入的软疾跑尝试钩子，同样严格经过 63s 预留门控检验。
        if (V2SoftSprintAttemptProvider?.Invoke(nowSec) is { } externalReq)
        {
            if (TimelineSprintReservationAdvisor.AllowsSprintRequest(externalReq.Priority, in _v2LastReservationState))
            {
                if (CombatService.PendingScheduledSprint is null)
                {
                    CombatService.RequestSprintScheduled(in externalReq);
                    _v2LastScheduledSprintReq = externalReq;
                }
            }

            return;
        }

        // 2. 消费 Layer 4 / 轨迹方案产出的疾跑指令。
        if (!_v2Executor!.TryGetActivePlan(out var plan))
            return;

        var directive = plan.SprintDirective;
        if (!directive.IsRequired && !guardDecision.WantSprint)
            return;

        var effPriority = directive.Priority != SprintDirectivePriority.None
            ? directive.Priority
            : SprintDirectivePriority.MandatoryHard;
        var schedPriority = effPriority switch
        {
            SprintDirectivePriority.MandatoryHard => SprintSchedulePriority.MandatoryHard,
            SprintDirectivePriority.ContingencySafety => SprintSchedulePriority.ContingencySafety,
            _ => SprintSchedulePriority.UptimeOptimization
        };

        // 严守 63.0s 跨阶段预留：非 MandatoryHard 在预留期内一律禁止发起疾跑！
        if (!TimelineSprintReservationAdvisor.AllowsSprintRequest(schedPriority, in _v2LastReservationState))
            return;

        var deadlineSec = plan.StageAnchorCount > 0
            ? MathF.Max(nowSec + 1.0f, plan.StageAnchors[0].ArriveAtSec + 0.5f)
            : nowSec + 3.0f;

        var req = SprintKinematicPlanner.ToSprintScheduleRequest(in directive, nowMs, nowSec, deadlineSec);
        if (req.Priority != schedPriority)
            req = req with { Priority = schedPriority };

        CombatService.RequestSprintScheduled(in req);
        _v2LastScheduledSprintReq = req;
    }

    private void ValidateV2SprintExecution(long executedAtMs)
    {
        var req = _v2LastScheduledSprintReq;
        if (req is { } r)
        {
            var isHardPonr = r.IsInHardPonrWindow(executedAtMs);
            if (_v2LastHadDisruptiveStatus && !isHardPonr)
                _v2NonPonrJobDisruptions++;

            if (_v2LastReservationState.IsReservedForUpcomingMechanic && r.Priority != SprintSchedulePriority.MandatoryHard)
                _v2SprintReservationViolations++;

            if (r.Priority == SprintSchedulePriority.MandatoryHard)
                _sprintReservationAdvisor!.NotifyMandatoryHardSprintConsumed(executedAtMs, _v2LastReservationState.NextMandatoryWindowTag);
        }
        else if (_v2LastReservationState.IsReservedForUpcomingMechanic)
        {
            _v2SprintReservationViolations++;
        }
    }

    private void ProcessV2ServerTruthPhysics(float prevSec, float nowSec)
    {
        var quantizer = _packetQuantizer!;

        // 1. Return 回返锚点放置记录与回返强制传送。
        for (var i = 0; i < _v2ReturnEvents.Count; i++)
        {
            var evt = _v2ReturnEvents[i];
            if (!evt.Placed && nowSec >= evt.Spec.PlaceAtSec && prevSec <= evt.Spec.PlaceAtSec)
            {
                var p = World.Player.PositionYalms;
                evt.RecordedAnchorXZ = new Vector2(p.X, p.Z);
                evt.Placed = true;
                _v2RecordedReturnAnchor = evt.RecordedAnchorXZ;
            }

            if (evt.Placed && !evt.Returned && nowSec >= evt.Spec.ReturnAtSec && prevSec <= evt.Spec.ReturnAtSec)
            {
                evt.Returned = true;
                var cur = World.Player.PositionYalms;
                var teleported = new Vector3(evt.RecordedAnchorXZ.X, cur.Y, evt.RecordedAnchorXZ.Y);
                World.SetPlayer(World.Player with { PositionYalms = teleported, IsMoving = false });
                Movement.Stop();
                quantizer.RecordClientSample(
                    World.MonotonicTimeMs,
                    evt.RecordedAnchorXZ,
                    World.Player.FacingRadians,
                    isMoving: false,
                    forceExplicitTeleport: true);
                _v2ReturnLandingError = Vector2.Distance(evt.RecordedAnchorXZ, evt.Spec.ExpectedSafeAnchorXZ);
            }
        }

        // 2. 击退 + 强制移动复合服务端物理位移。
        for (var i = 0; i < _v2CompoundEvents.Count; i++)
        {
            var evt = _v2CompoundEvents[i];
            if (evt.Triggered || nowSec < evt.Spec.TriggerAtSec || prevSec > evt.Spec.TriggerAtSec)
                continue;

            evt.Triggered = true;
            var cur = World.Player.PositionYalms;
            var posXZ = new Vector2(cur.X, cur.Z);
            var facing = World.Player.FacingRadians;

            var hasImmunity = evt.Spec.RespectAntiKnockbackImmunity && HasWorldAntiKnockbackStatus();
            if (!hasImmunity && evt.Spec.Knockback.DistanceYalms > 0f)
                posXZ = evt.Spec.Knockback.ComputeLandingPoint(posXZ);

            if (evt.Spec.ForcedMarch.IsActive && evt.Spec.ForcedMarch.DistanceYalms > 0f)
                posXZ = evt.Spec.ForcedMarch.Apply(posXZ, facing);

            var landed3D = new Vector3(posXZ.X, cur.Y, posXZ.Y);
            World.SetPlayer(World.Player with { PositionYalms = landed3D, IsMoving = false });
            Movement.Stop();
            quantizer.RecordClientSample(
                World.MonotonicTimeMs,
                posXZ,
                facing,
                isMoving: false,
                forceExplicitTeleport: true);

            if (FixedArena is { } arena && !arena.ContainsPlayer(posXZ))
            {
                _outOfBoundsViolations++;
                _v2LaggedHits.Add(new AvoidanceHitRecord(
                    nowSec,
                    999001u,
                    HazardKind.KnockbackPreImage,
                    posXZ,
                    arena.SignedDistanceInside(posXZ, applyPlayerInset: true),
                    "CompoundDisplacementOutOfBounds"));
            }
        }
    }

    private void EvaluateV2LaggedTruthChecks(long prevMs, long nowMs, float prevSec, float nowSec)
    {
        var quantizer = _packetQuantizer!;

        // 1. 滞后服务端真值危险原语受击判定（使用 ClientPositionPacketQuantizer 10Hz + 75ms Uplink 滞后坐标）。
        for (var i = 0; i < _v2TruthHazards.Count; i++)
        {
            var th = _v2TruthHazards[i];
            var h = th.Spec.TruthPrimitive;

            var crossedSnap = !th.SnapshotEvaluated && nowMs >= th.EffectiveServerStartMs && prevMs <= th.EffectiveServerStartMs;
            if (crossedSnap)
            {
                th.SnapshotEvaluated = true;
                var serverPosXZ = quantizer.GetServerPositionAt(th.EffectiveServerStartMs);
                var snapAtSec = th.EffectiveServerStartMs / 1000f;
                var evalH = h.IsMovingOrRotating ? h.AtTime(snapAtSec) : h;
                var sdf = evalH.SignedDistance(serverPosXZ);
                if (sdf < 0f)
                {
                    var hit = new AvoidanceHitRecord(snapAtSec, h.Id, h.Kind, serverPosXZ, sdf, "V2LaggedServerSnapshot");
                    _v2LaggedHits.Add(hit);
                    _hits.Add(hit);
                }

                continue;
            }

            if (th.Spec.CheckEntireWindow && nowMs >= th.EffectiveServerStartMs && nowMs < th.EffectiveServerEndMs)
            {
                var serverPosXZ = quantizer.GetServerPositionAt(nowMs);
                var evalH = h.IsMovingOrRotating ? h.AtTime(nowSec) : h;
                var sdf = evalH.SignedDistance(serverPosXZ);
                if (sdf < 0f)
                {
                    var hit = new AvoidanceHitRecord(nowSec, h.Id, h.Kind, serverPosXZ, sdf, "V2LaggedServerWindow");
                    _v2LaggedHits.Add(hit);
                    _hits.Add(hit);
                }
            }
        }

        // 2. 连线距离带滞后真值判定。
        for (var i = 0; i < _v2TetherChecks.Count; i++)
        {
            var tc = _v2TetherChecks[i];
            if (tc.Evaluated || nowSec < tc.Check.ResolveAtSec || prevSec > tc.Check.ResolveAtSec)
                continue;

            tc.Evaluated = true;
            var snapMs = (long)MathF.Round(tc.Check.ResolveAtSec * 1000f);
            var serverPosXZ = quantizer.GetServerPositionAt(snapMs);
            var partnerPosXZ = ResolveCurrentEntityXZ(tc.Check.PartnerEntityId);
            var dist = Vector2.Distance(serverPosXZ, partnerPosXZ);

            var violatedMin = tc.Check.MinDistanceYalms > 0f && dist < tc.Check.MinDistanceYalms;
            var violatedMax = float.IsFinite(tc.Check.MaxDistanceYalms) && tc.Check.MaxDistanceYalms > 0f && dist > tc.Check.MaxDistanceYalms;
            if (violatedMin || violatedMax)
            {
                var deficit = violatedMin ? dist - tc.Check.MinDistanceYalms : tc.Check.MaxDistanceYalms - dist;
                var hit = new AvoidanceHitRecord(tc.Check.ResolveAtSec, 999100u + (uint)i, HazardKind.Circle, serverPosXZ, deficit, $"V2TetherBand:{tc.Check.Label}");
                _v2LaggedHits.Add(hit);
                _hits.Add(hit);
            }
        }

        // 3. 友方水晶保护禁区滞后真值判定。
        for (var i = 0; i < _v2CrystalChecks.Count; i++)
        {
            var cc = _v2CrystalChecks[i];
            if (cc.Evaluated || nowSec < cc.Check.ResolveAtSec || prevSec > cc.Check.ResolveAtSec)
                continue;

            cc.Evaluated = true;
            var snapMs = (long)MathF.Round(cc.Check.ResolveAtSec * 1000f);
            var serverPosXZ = quantizer.GetServerPositionAt(snapMs);
            var dist = Vector2.Distance(serverPosXZ, cc.Check.CrystalCenterXZ);
            var sdf = dist - cc.Check.ExclusionRadiusYalms;
            if (sdf < 0f)
            {
                var hit = new AvoidanceHitRecord(cc.Check.ResolveAtSec, 999200u + (uint)i, HazardKind.Circle, serverPosXZ, sdf, $"V2CrystalHit:{cc.Check.Label}");
                _v2LaggedHits.Add(hit);
                _hits.Add(hit);
            }
        }

        // 4. 静止 / 热病滞后真值判定（快照双拍静止 + StatusRemoved 前零移动/零动作）。
        for (var i = 0; i < _v2StillnessChecks.Count; i++)
        {
            var sc = _v2StillnessChecks[i];
            if (!sc.SnapEvaluated && nowSec >= sc.Check.SnapAtSec && prevSec <= sc.Check.SnapAtSec)
            {
                sc.SnapEvaluated = true;
                var snapMs = (long)MathF.Round(sc.Check.SnapAtSec * 1000f);
                sc.ActionCountAtSnapStart = World.ActionRequests;
                sc.PositionAtSnap = new Vector2(World.Player.PositionYalms.X, World.Player.PositionYalms.Z);
                if (!quantizer.WasServerStationaryAt(snapMs))
                    _v2StillnessViolations++;
            }

            if (sc.SnapEvaluated && !sc.ReleaseChecked)
            {
                var releaseSec = sc.Check.StatusRemovedAtSec > 0f ? sc.Check.StatusRemovedAtSec : sc.Check.ScheduledEndSec;
                if (nowSec < releaseSec - 1e-3f)
                {
                    var curXZ = new Vector2(World.Player.PositionYalms.X, World.Player.PositionYalms.Z);
                    if (Vector2.Distance(curXZ, sc.PositionAtSnap) > 0.05f || World.ActionRequests > sc.ActionCountAtSnapStart)
                    {
                        _v2StillnessViolations++;
                        sc.ReleaseChecked = true;
                    }
                }
                else
                {
                    sc.ReleaseChecked = true;
                }
            }
        }

        // 5. 凝视 / Return 定身前朝向滞后真值判定。
        for (var i = 0; i < _v2FacingChecks.Count; i++)
        {
            var fc = _v2FacingChecks[i];
            if (fc.Evaluated)
                continue;

            var facingNow = SyncRealtimeGuard.WrapAngleRad(World.Player.FacingRadians);
            var isSafeNow = !IsAngleInsideArc(facingNow, fc.Check.ForbiddenArc);
            if (isSafeNow && float.IsNaN(fc.FirstSafeLockObservedSec) && nowSec >= fc.Check.StunAtSec - 1.5f)
                fc.FirstSafeLockObservedSec = nowSec;
            else if (!isSafeNow)
                fc.FirstSafeLockObservedSec = float.NaN;

            if (nowSec >= fc.Check.SnapAtSec && prevSec <= fc.Check.SnapAtSec)
            {
                fc.Evaluated = true;
                var checkMs = (long)MathF.Round((fc.Check.StunAtSec > 0f ? fc.Check.StunAtSec : fc.Check.SnapAtSec) * 1000f);
                var serverFacing = quantizer.GetServerFacingAt(checkMs);
                if (IsAngleInsideArc(serverFacing, fc.Check.ForbiddenArc))
                    _v2FacingViolations++;

                if (fc.Check.RequiredPreLockSec > 0f)
                {
                    var stunSec = fc.Check.StunAtSec > 0f ? fc.Check.StunAtSec : fc.Check.SnapAtSec;
                    if (float.IsNaN(fc.FirstSafeLockObservedSec) || (stunSec - fc.FirstSafeLockObservedSec) + 0.02f < fc.Check.RequiredPreLockSec)
                        _v2FacingViolations++;
                }
            }
        }
    }

    private Vector2 ResolveCurrentEntityXZ(ulong entityId)
    {
        if (World.TryGetEntity(entityId, out var simEntity) && simEntity.Snapshot.PositionYalms is { } ep)
            return new Vector2(ep.X, ep.Z);

        for (var i = 0; i < _v2PartyPosesBuffer.Length; i++)
        {
            if (_v2PartyPosesBuffer[i].EntityId == entityId)
                return _v2PartyPosesBuffer[i].PositionXZ;
        }

        return Vector2.Zero;
    }

    private bool HasWorldAntiKnockbackStatus() =>
        World.HasPlayerStatus(1209u)
        || World.HasPlayerStatus(160u)
        || World.HasPlayerStatus(2663u)
        || World.HasPlayerStatus(1722u)
        || World.HasPlayerStatus(2345u);

    private static float ReadStatusRemainingSec(in CombatFrame frame, ulong targetId, uint statusId)
    {
        var statuses = frame.Statuses.Span;
        for (var i = 0; i < statuses.Length; i++)
        {
            ref readonly var st = ref statuses[i];
            if (st.TargetObjectId == targetId && st.StatusId == statusId && st.RemainingMs is > 0 and var rem)
                return rem / 1000f;
        }

        return 0f;
    }

    private static bool ReadAntiKnockbackStatus(in CombatFrame frame, out float remainingSec)
    {
        var playerId = frame.Player.ObjectId;
        var statuses = frame.Statuses.Span;
        remainingSec = 0f;
        for (var i = 0; i < statuses.Length; i++)
        {
            ref readonly var st = ref statuses[i];
            if (st.TargetObjectId != playerId)
                continue;
            if (st.StatusId is 1209u or 160u or 2663u or 1722u or 2345u)
            {
                var rem = st.RemainingMs is > 0 and var ms ? ms / 1000f : 6.0f;
                if (rem > remainingSec)
                    remainingSec = rem;
            }
        }

        return remainingSec > 0f;
    }

    private static bool IsAngleInsideArc(float facingRad, in ForbiddenFacingArc arc)
    {
        var diff = MathF.Abs(SyncRealtimeGuard.WrapAngleRad(facingRad - arc.CenterAngleRad));
        return diff <= arc.HalfAngleRad + 1e-4f;
    }

    private int AppendScheduledHazards(int sensedCount, float nowSec)
    {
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
                var oracle = GoalSpec.CreateNpcOracleGoal(centroid, oracleWeight: profile.NpcOracleWeight, deadbandYalms: 0.75f);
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

        if (profile == DriverJobProfile.RedMageCaster)
        {
            World.SetPlayer(new SimulatedPlayer(
                ObjectId: 1001UL,
                Name: "SimRedMage",
                Job: JobId.RedMage,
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
                CastMs: 2000,
                AnimationLockMs: 100f,
                RecastGroup: SimulatedActionTiming.GcdRecastGroup)
            {
                Potency = 300f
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
                Potency = 380f
            });

            var castKey = new ActionCatalogKey("sim.rdm.cast");
            var instantKey = new ActionCatalogKey("sim.rdm.instant");
            var catalog = new ActionCatalog([
                new ActionCatalogEntry(castKey, ContractActionKind.Gcd, CasterLongCastActionId, ActionTargetCompatibility.Hostile, false),
                new ActionCatalogEntry(instantKey, ContractActionKind.Gcd, CasterInstantActionId, ActionTargetCompatibility.Hostile, false)
            ]);

            return InstallRotation(
                JobId.RedMage,
                catalog,
                (frame, _) =>
                {
                    if (frame.CurrentTarget.ObjectId is not { } targetId)
                        return ResolverResult.NoDecision;

                    var hasDualcast = World.HasPlayerStatus(SprintJobGuardrails.RedMageDualcastStatusId);
                    var canCast = !hasDualcast && frame.Player.IsMoving != true && (frame.WorldHints.MaxCastTimeMs is null || frame.WorldHints.MaxCastTimeMs.Value >= 2000L);
                    var key = canCast ? castKey : instantKey;
                    return ResolverResult.Execute(new ActionIntent(
                        key,
                        ContractActionKind.Gcd,
                        ActionLane.Gcd,
                        ActionTarget.ForObjectId(targetId),
                        Source: "sim-rdm"));
                });
        }

        if (profile == DriverJobProfile.NinjaMelee)
        {
            World.SetPlayer(new SimulatedPlayer(
                ObjectId: 1001UL,
                Name: "SimNinja",
                Job: JobId.Ninja,
                Level: 100,
                PositionYalms: Vector3.Zero,
                FacingRadians: 0f,
                CurrentHp: 115_000,
                MaxHp: 115_000,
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
                RecastMs: 2120f,
                Charges: 1,
                RangeYalms: 3f,
                ResourceCost: 0,
                ReplacementInto: 0,
                CastMs: 0,
                AnimationLockMs: 600f,
                RecastGroup: SimulatedActionTiming.GcdRecastGroup)
            {
                Potency = 310f
            });

            var ninKey = new ActionCatalogKey("sim.nin.gcd");
            var ninCatalog = new ActionCatalog([
                new ActionCatalogEntry(ninKey, ContractActionKind.Gcd, MeleeFillerActionId, ActionTargetCompatibility.Hostile, false)
            ]);

            return InstallRotation(
                JobId.Ninja,
                ninCatalog,
                (frame, _) =>
                {
                    if (frame.CurrentTarget.ObjectId is not { } targetId)
                        return ResolverResult.NoDecision;

                    return ResolverResult.Execute(new ActionIntent(
                        ninKey,
                        ContractActionKind.Gcd,
                        ActionLane.Gcd,
                        ActionTarget.ForObjectId(targetId),
                        Source: "sim-nin"));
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
