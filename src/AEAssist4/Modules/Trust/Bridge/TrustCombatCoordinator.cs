using System.Globalization;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Jobs;

namespace AEAssist4.Trust;

/// <summary>
/// 战内 Priority 5 双轨帧协调器：
/// 同时实现 <see cref="ITrustCombatFrameConsumer"/> 与 <see cref="ITrustRadarStateSource"/>（经 DI 转发为同一单例实例）。
/// 在 <c>CombatRoutineService.RunFrame</c> 发布当帧 <see cref="CombatFrame"/> 后：
/// 主线程仅执行确定性事件感知（<see cref="AutoHazardSensor"/> + <see cref="TrustTimelineScriptBridge"/> +
/// <see cref="TimelineSprintReservationAdvisor"/> 63s 预留）与 <see cref="SyncRealtimeGuard"/>（&lt;0.15ms、0 B GC），
/// 将快照零分配打包投递 <see cref="ITacticalComputeExecutor"/>（后台运行 Layer 1–4）并无锁消费最新 <see cref="CommittedTrajectoryPlan"/>；
/// 完整接线 <see cref="TrustSolverHintsAdapter"/>、非阻塞冲刺预约与 2D 战术雷达 v2 遥测快照。
/// 全热路径单线程、零 GC 堆分配。
/// </summary>
public sealed class TrustCombatCoordinator : ITrustCombatFrameConsumer, ITrustRadarStateSource
{
    private const uint ArmsLengthStatusId = 1209u;
    private const uint SurecastStatusId = 160u;
    private const uint InnerStrengthStatusId = 2663u;
    private const uint DiamondbackStatusId = 1722u;
    private const uint LostManawallStatusId = 2345u;
    private const uint WellFedStatusId = 48u;
    private const uint SpiritbondPotionStatusId = 49u;
    private const uint CompanyExpStatusId = 1078u;
    private const uint SquadronExpStatusId = 41u;
    private const float DefaultPlayerMoveSpeedYalmsPerSec = 6.0f;
    private const float SlidecastWindowSec = 0.5f;
    private const float NearbyHostileRangeSq = 35f * 35f;
    private const int FallbackEntityCapacity = 32;
    private const long PeriodicSubmitIntervalMs = 50L;
    private const float MaxVelocitySampleDeltaSec = 1.0f;
    private const float TeleportJumpResetDistanceSq = 144f;
    private static readonly StrategyProfile FallbackStrategyProfile = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);

    private readonly Configuration _configuration;
    private readonly TrustWorldHintsChannel _hintsChannel;
    private readonly AutoHazardSensor _hazardSensor;
    private readonly AllyKinematicsTracker _kinematicsTracker;
    private readonly CooperativeHazardResolver _coopResolver;
    private readonly HybridAvoidanceSolver _solver;
    private readonly BuiltInDungeonCatalog _catalog;
    private readonly RollingWalkablePatch _corridorPatch;
    private readonly RadarSnapshotDoubleBuffer _radarBuffer;
    private readonly MemApiCombatFrameSnapshotSource? _nativeSource;
    private readonly IMemApiMovement? _movement;
    private readonly OnlineDataCenter? _onlineData;
    private readonly IComputeClock? _computeClock;

    // v2 异步求解、编排、8 人 CSP、63s 预留与脚本桥接可选依赖（保持与旧测试构造签名完全兼容）。
    private readonly IMemApiAction? _actionApi;
    private readonly CombatTimelineService? _timelineService;
    private readonly TimelineSprintReservationAdvisor? _sprintReservationAdvisor;
    private readonly StrategyProfileCatalog? _strategyCatalog;
    private readonly ChoreographyGraphBuilder? _choreographyBuilder;
    private readonly CombinatorialSlotSolver? _slotSolver;
    private readonly TrustTimelineScriptBridge? _scriptBridge;
    private readonly ITacticalComputeExecutor? _computeExecutor;
    private readonly SyncRealtimeGuard? _realtimeGuard;
    private readonly TrustEncounterHost? _encounterHost;
    private readonly RunBlackboardService? _runBlackboardService;
    private readonly PartyPositionResolver _partyPositionResolver;

    // 预分配零 GC 热路径工作区与 scratch 缓冲。
    private readonly SolverWorkspace _workspace = new();
    private readonly HazardPrimitive[] _rawHazards = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly HazardPrimitive[] _resolvedHazards = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly HazardPrimitive[] _guardHazards = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly CooperativeHazardVisual[] _coopVisuals = new CooperativeHazardVisual[SolverWorkspace.MaxHazards];
    private readonly AllySnapshot[] _alliesScratch = new AllySnapshot[RadarRenderSnapshot.MaxAllies];
    private readonly TacticalAllyPose[] _allyPosesScratch = new TacticalAllyPose[TacticalInputSlot.MaxAllies];
    private readonly SlotMemberState[] _slotMembersScratch = new SlotMemberState[CombinatorialSlotSolver.MaxSize];
    private readonly SlotSolveResult[] _stageSlotResults = new SlotSolveResult[ChoreographyGraph.MaxStages];
    private readonly bool[] _stageHasSlotResult = new bool[ChoreographyGraph.MaxStages];
    private readonly TacticalSlotAssignment[] _latestSlotAssignments = new TacticalSlotAssignment[CommittedTrajectoryPlan.MaxSlotAssignments];
    private readonly ForbiddenFacingArc[] _frameForbiddenArcs = new ForbiddenFacingArc[TacticalInputSlot.MaxForbiddenArcs];
    private readonly RadarTetherLink[] _radarTethersScratch = new RadarTetherLink[RadarRenderSnapshot.MaxTetherLinks];
    private readonly Vector2[] _planPathScratch = new Vector2[RadarRenderSnapshot.MaxPathPoints];
    private readonly Vector2[] _fallbackEntitiesScratch = new Vector2[FallbackEntityCapacity];
    private readonly List<SprintWindowHint> _sprintHintScratch = new(ChoreographyGraph.MaxSprintWindows);
    private readonly ChoreographyGraph _choreographyGraph = new();
    private readonly ChoreographySubmissionBuffer _combinedChoreographyBuffer = new();
    private readonly CommittedTrajectoryPlan _cachedCommittedPlan = new();
    private readonly Func<Vector3, bool> _positionSafeProbe;
    private readonly Func<Vector3, Vector3, bool> _dashSafeProbe;

    // 由 TrustFrameUpdater 在构造期安全挂接，彻底规避 CombatRoutineService ↔ TrustCombatCoordinator DI 环。
    private ICombatRoutineService? _boundCombatRoutine;

    private ArenaBounds _activeFlowArenaBounds = ArenaBounds.CreateUnbounded();
    private DungeonManifest? _activeFlowManifest;
    private DungeonManifest? _boundManifest;
    private string? _activeFlowNodeId;
    private string? _activeFlowBossModuleKey;
    private uint _activeFlowBossPrimaryDataId;
    private float _activeFlowNpcOracleWeight;
    private bool _lastEncounterHostActive;
    private ulong _lastEncounterPriorityTargetId;
    private int _lastEncounterCombatHintCount;
    private uint _lastTerritoryId;
    private ulong _lastRuntimeSessionId;
    private string? _lastTimelinePhaseId;
    private string? _lastSyncedStrategyId;
    private int _lastStrategyVersion;
    private bool _wasActive;
    private bool _hasPrevPlayerPos;
    private Vector2 _prevPlayerXZ;
    private float _prevPlayerPosSec;

    private WalkableDomain _lastActiveDomain = WalkableDomain.FromArena(ArenaBounds.CreateUnbounded());
    private float _lastNowSec;
    private float _lastSafetyMarginYalms = 0.25f;
    private int _lastRawHazardCount;
    private int _lastResolvedHazardCount;
    private int _lastFallbackEntityCount;
    private int _lastSlotAssignmentCount;
    private int _lastTetherLinkCount;
    private bool _lastHasActiveHazards;
    private bool _lastHasNearbyHostiles;
    private float _lastMaxPartySpreadYalms;
    private ConsumableBuffSnapshot _lastConsumables;
    private PartyPlayMode _lastPartyMode = PartyPlayMode.HumanPartyMode;
    private SolverResult _lastSolverResult;
    private CooperativeResolveOutput _lastCoopOutput;
    private RealtimeGuardDecision _lastGuardDecision;
    private SprintReservationState _lastSprintReservation;
    private MicroMovementRequest _latestMicroRequest = MicroMovementRequest.None;
    private bool _pendingSprintRequest;
    private bool _hasPendingScheduledSprint;
    private SprintScheduleRequest _pendingScheduledSprint;
    private bool _pendingSprintActionsSuppressed;
    private bool _pendingSprintImminentBlocksAction;
    private bool _pendingSprintPausedOrStopped;
    private RadarPositionalSector _desiredPositional = RadarPositionalSector.None;
    private long _processedFrameCount;
    private long _lastSubmitAtMs = long.MinValue;
    private int _lastSubmittedHazardCount;
    private uint _lastSubmittedFirstHazardId;
    private int _lastAliveAllyCount;
    private bool _lastHadChoreography;
    private bool _lastAsyncEngineActive;
    private long _lastAsyncComputeUs;
    private long _lastCommittedGeneration;
    private long _lastSnapshotStalenessMs;
    private float _lastEffectiveLatencyMs = LatencyBudgetModel.DefaultNetworkRttMs;
    private float _lastSprintCooldownSec;
    private float _lastSprintBuffRemainingSec;
    private PartyRosterSnapshot _lastPartyRoster;
    private int _lastEncounterStrategyRevision;
    private uint _lastLoggedSlotRuleId;
    private int _lastLoggedPlayerSlot = -1;
    private bool _lastLoggedMoveActive;
    private Vector2 _lastLoggedMoveTargetXZ;
    private SolveTier _lastLoggedMoveTier;
    private bool _lastLoggedGuardFallback;
    private bool _lastLoggedSprintScheduled;
    private SprintSchedulePriority _lastLoggedSprintPriority;
    private ulong _lastUnplannedHitSequence;
    private uint _lastUnplannedHitActionId;

    /// <summary>构造战内双轨协调器。</summary>
    public TrustCombatCoordinator(
        Configuration configuration,
        TrustWorldHintsChannel hintsChannel,
        AutoHazardSensor hazardSensor,
        AllyKinematicsTracker kinematicsTracker,
        CooperativeHazardResolver coopResolver,
        HybridAvoidanceSolver solver,
        BuiltInDungeonCatalog catalog,
        RollingWalkablePatch corridorPatch,
        RadarSnapshotDoubleBuffer radarBuffer,
        ICombatFrameSnapshotSource? snapshotSource = null,
        IMemApiMovement? movement = null,
        OnlineDataCenter? onlineData = null,
        IComputeClock? computeClock = null,
        IMemApiAction? actionApi = null,
        CombatTimelineService? timelineService = null,
        TimelineSprintReservationAdvisor? sprintReservationAdvisor = null,
        StrategyProfileCatalog? strategyCatalog = null,
        ChoreographyGraphBuilder? choreographyBuilder = null,
        CombinatorialSlotSolver? slotSolver = null,
        TrustTimelineScriptBridge? scriptBridge = null,
        ITacticalComputeExecutor? computeExecutor = null,
        SyncRealtimeGuard? realtimeGuard = null,
        TrustEncounterHost? encounterHost = null,
        RunBlackboardService? runBlackboardService = null,
        PartyPositionResolver? partyPositionResolver = null)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _hintsChannel = hintsChannel ?? throw new ArgumentNullException(nameof(hintsChannel));
        _hazardSensor = hazardSensor ?? throw new ArgumentNullException(nameof(hazardSensor));
        _kinematicsTracker = kinematicsTracker ?? throw new ArgumentNullException(nameof(kinematicsTracker));
        _coopResolver = coopResolver ?? throw new ArgumentNullException(nameof(coopResolver));
        _solver = solver ?? throw new ArgumentNullException(nameof(solver));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _corridorPatch = corridorPatch ?? throw new ArgumentNullException(nameof(corridorPatch));
        _radarBuffer = radarBuffer ?? throw new ArgumentNullException(nameof(radarBuffer));
        _nativeSource = snapshotSource as MemApiCombatFrameSnapshotSource;
        _movement = movement;
        _onlineData = onlineData;
        _computeClock = computeClock;
        _actionApi = actionApi;
        _timelineService = timelineService;
        _sprintReservationAdvisor = sprintReservationAdvisor;
        _strategyCatalog = strategyCatalog;
        _choreographyBuilder = choreographyBuilder;
        _slotSolver = slotSolver;
        _scriptBridge = scriptBridge;
        _computeExecutor = computeExecutor;
        _realtimeGuard = realtimeGuard;
        _encounterHost = encounterHost;
        _runBlackboardService = runBlackboardService;
        _partyPositionResolver = partyPositionResolver ?? new PartyPositionResolver();

        _encounterHost?.BindRunBlackboardService(runBlackboardService);
        _encounterHost?.BindConfiguration(_configuration);
        _lastEncounterStrategyRevision = _encounterHost?.StrategyAppliedRevision ?? 0;

        _positionSafeProbe = EvaluatePositionSafeProbe;
        _dashSafeProbe = EvaluateDashSafeProbe;
    }

    /// <inheritdoc />
    public bool RequiresFullFrameSampling => _configuration.Trust.Enabled || _configuration.Trust.Radar.Enabled;

    /// <inheritdoc />
    public bool IsRadarVisible => _configuration.Trust.Radar.Enabled;

    /// <inheritdoc />
    public bool Is3DProjectionEnabled => _configuration.Trust.Radar.ShowWorld3DOverlay;

    /// <inheritdoc />
    public RadarOrientationMode OrientationMode => _configuration.Trust.Radar.Orientation;

    /// <inheritdoc />
    public float ZoomScale => _configuration.Trust.Radar.ZoomScale;

    /// <summary>最近一帧求解产出的微观移动请求（供 <see cref="TrustFrameUpdater"/> 喂给 <see cref="MovementArbiter"/>）。</summary>
    public MicroMovementRequest LatestMicroRequest => _latestMicroRequest;

    /// <summary>最近一帧的混合求解器结果快照（供 UI 监控与测试断言）。</summary>
    public SolverResult LastSolverResult => _lastSolverResult;

    /// <summary>最近一帧的协同三态汇总输出。</summary>
    public CooperativeResolveOutput LastCoopOutput => _lastCoopOutput;

    /// <summary>最近一帧主线程同步实时护栏输出。</summary>
    public RealtimeGuardDecision LastGuardDecision => _lastGuardDecision;

    /// <summary>最近一帧时间轴 63s 跨阶段冲刺预留评估状态。</summary>
    public SprintReservationState LastSprintReservation => _lastSprintReservation;

    /// <summary>最近一帧自动判定的小队运行模式（<c>NpcTrustMode</c> vs <c>HumanPartyMode</c>）。</summary>
    public PartyPlayMode LastPartyMode => _lastPartyMode;

    /// <summary>最近一帧原始感知到的活跃危险数。</summary>
    public int LastRawHazardCount => _lastRawHazardCount;

    /// <summary>最近一帧经协同裁决后喂给求解器的有效危险数。</summary>
    public int LastResolvedHazardCount => _lastResolvedHazardCount;

    /// <summary>最近一帧是否存在活跃危险原语。</summary>
    public bool LastHasActiveHazards => _lastHasActiveHazards;

    /// <summary>最近一帧附近是否存在存活敌对单位（供宏观流程机零额外扫描复用）。</summary>
    public bool LastHasNearbyHostiles => _lastHasNearbyHostiles;

    /// <summary>最近一帧小队成员距玩家的最大水平距离（供宏观流程等待队友汇合复用）。</summary>
    public float LastMaxPartySpreadYalms => _lastMaxPartySpreadYalms;

    /// <summary>最近一帧玩家消耗品 Buff 状态快照。</summary>
    public ConsumableBuffSnapshot LastConsumables => _lastConsumables;

    /// <summary>累计执行的同步求解帧数。</summary>
    public long ProcessedFrameCount => _processedFrameCount;

    /// <summary>v2 后台双轨异步求解引擎当前是否激活。</summary>
    public bool IsAsyncEngineActive => _lastAsyncEngineActive;

    /// <summary>最近一次后台高精度求解耗时（微秒）。</summary>
    public long LastAsyncComputeMicroseconds => _lastAsyncComputeUs;

    /// <summary>当前生效承诺轨迹代际序号。</summary>
    public long LastCommittedGeneration => _lastCommittedGeneration;

    /// <summary>当前生效承诺轨迹输入快照陈旧度（毫秒）。</summary>
    public long LastSnapshotStalenessMs => _lastSnapshotStalenessMs;

    /// <summary>当前生效网络延迟预算上限（毫秒，硬钳制 ≤ 150ms）。</summary>
    public float LastEffectiveLatencyMs => _lastEffectiveLatencyMs;

    /// <summary>最近一帧冲刺剩余冷却时长（秒）。</summary>
    public float LastSprintCooldownSec => _lastSprintCooldownSec;

    /// <summary>最近一帧冲刺 Buff 剩余持续时长（秒）。</summary>
    public float LastSprintBuffRemainingSec => _lastSprintBuffRemainingSec;

    /// <summary>当前后台异步执行器纪元号（无执行器时为 0）。</summary>
    public ulong CurrentAsyncEpoch => _computeExecutor?.CurrentEpoch ?? 0UL;

    /// <summary>v3 副本机制宿主当前帧是否活跃并输出了机制信号。</summary>
    public bool IsEncounterHostActive => _lastEncounterHostActive;

    /// <summary>v3 副本机制模块当前帧提交的最高优先级转火/打断目标实体 ID（0 表示无覆写）。</summary>
    public ulong LastEncounterPriorityTargetId => _lastEncounterPriorityTargetId;

    /// <summary>v3 副本机制模块当前帧提交的战斗协同提示条数。</summary>
    public int LastEncounterCombatHintCount => _lastEncounterCombatHintCount;

    /// <summary>当前活跃 Boss 机制模块键名。</summary>
    public string? ActiveEncounterModuleKey => _encounterHost?.ActiveModuleKey;

    /// <summary>当前活跃 Boss 机制状态机阶段 ID。</summary>
    public string? ActiveEncounterPhaseId => _encounterHost?.ActivePhaseId;

    /// <summary>当前活跃 Boss 机制状态机状态名。</summary>
    public string? ActiveEncounterStateName => _encounterHost?.ActiveStateName;

    /// <summary>当前期望近战身位扇区（由 <see cref="TrustFrameUpdater"/> 从调度服务同步，避免 DI 环依赖）。</summary>
    public RadarPositionalSector DesiredPositional
    {
        get => _desiredPositional;
        set => _desiredPositional = value;
    }

    /// <summary>由 <see cref="TrustFrameUpdater"/> 挂接宿主战斗调度服务以支持同帧非阻塞冲刺预约（零 DI 环）。</summary>
    internal void BindCombatRoutineService(ICombatRoutineService? combatRoutine) =>
        _boundCombatRoutine = combatRoutine;

    /// <summary>立即递增后台计算纪元并抢占废弃全部旧解（切图 / 重开 / 阶段跳变 / 切流派 / 关闭 Trust 时调用）。</summary>
    public void InvalidateAsyncEpoch()
    {
        _computeExecutor?.InvalidateEpoch();
        _realtimeGuard?.Reset();
        _slotSolver?.ResetState();
        _sprintReservationAdvisor?.Reset();
        _cachedCommittedPlan.Clear();
        _choreographyGraph.Clear();
        _lastSlotAssignmentCount = 0;
        _lastTetherLinkCount = 0;
        _lastSubmitAtMs = long.MinValue;
        _lastSubmittedHazardCount = 0;
        _lastSubmittedFirstHazardId = 0;
        _lastHadChoreography = false;
        _lastCommittedGeneration = 0;
        _lastSnapshotStalenessMs = 0;
        _hasPendingScheduledSprint = false;
        _pendingSprintRequest = false;
    }

    /// <summary>由 <see cref="TrustFrameUpdater"/> 同步当前单局流程的 Boss 场地边界、副本清单与 v3 节点元数据。</summary>
    public void SetActiveFlowContext(
        in ArenaBounds activeArenaBounds,
        DungeonManifest? activeManifest,
        string? flowNodeId = null,
        string? flowBossModuleKey = null,
        uint flowBossPrimaryDataId = 0u,
        float flowFollowNpcOracleWeight = 0f)
    {
        _activeFlowArenaBounds = activeArenaBounds;
        _activeFlowManifest = activeManifest;
        _activeFlowNodeId = string.IsNullOrEmpty(flowNodeId) ? null : flowNodeId;
        _activeFlowBossModuleKey = string.IsNullOrEmpty(flowBossModuleKey) ? null : flowBossModuleKey;
        _activeFlowBossPrimaryDataId = flowBossPrimaryDataId;
        _activeFlowNpcOracleWeight = flowFollowNpcOracleWeight;

        if (activeManifest is not null && !ReferenceEquals(_boundManifest, activeManifest))
        {
            _boundManifest = activeManifest;
            _hazardSensor.BindManifest(activeManifest);
        }
    }

    /// <summary>读取并消费一次求解器发出的冲刺请求标记（保留 v1 兼容入口）。</summary>
    public bool ConsumeSprintRequest()
    {
        if (!_pendingSprintRequest)
            return false;

        _pendingSprintRequest = false;
        return true;
    }

    /// <summary>读取并消费一次 v2 非阻塞冲刺预约请求及安全直通门控上下文。</summary>
    public bool ConsumeScheduledSprintRequest(
        out SprintScheduleRequest request,
        out bool actionsSuppressed,
        out bool imminentSpecialBlocksAction,
        out bool isCombatPausedOrStopped)
    {
        if (!_hasPendingScheduledSprint)
        {
            request = default;
            actionsSuppressed = false;
            imminentSpecialBlocksAction = false;
            isCombatPausedOrStopped = false;
            return false;
        }

        _hasPendingScheduledSprint = false;
        request = _pendingScheduledSprint;
        actionsSuppressed = _pendingSprintActionsSuppressed;
        imminentSpecialBlocksAction = _pendingSprintImminentBlocksAction;
        isCombatPausedOrStopped = _pendingSprintPausedOrStopped;
        return true;
    }

    /// <summary>获取最近一帧收集到的队友/怪物水平坐标切片（供无 Navex 降级凸包使用，零分配）。</summary>
    public ReadOnlySpan<Vector2> GetFallbackEntitiesXZ() =>
        _fallbackEntitiesScratch.AsSpan(0, _lastFallbackEntityCount);

    /// <summary>向底层快照源显式同步空闲采样抑制状态。</summary>
    public void SyncActiveSamplingSuppression() =>
        _nativeSource?.SetTrustActiveSampling(RequiresFullFrameSampling);

    /// <inheritdoc />
    public bool TryGetSnapshot(out RadarRenderSnapshot snapshot) =>
        _radarBuffer.TryGetReadable(out snapshot);

    /// <inheritdoc />
    public void OnCombatFrame(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped)
    {
        var trust = _configuration.Trust;
        var pvpDisabled = frame.Encounter.IsPvp == true && _configuration.DisableInPvp;
        var trustEnabled = !pvpDisabled && trust.Enabled;
        var radarEnabled = !pvpDisabled && trust.Radar.Enabled;
        var wantsActive = trustEnabled || radarEnabled;

        // 1. 同步抑制脱战空闲降频采样：任一通道启用即保持实体/小队连续采样，停用或进 PvP 立即恢复节能。
        _nativeSource?.SetTrustActiveSampling(wantsActive);

        if (!wantsActive)
        {
            if (_wasActive)
            {
                _wasActive = false;
                InvalidateAsyncEpoch();
            }

            ResetRuntimeOutputs(clearRadar: true);
            return;
        }

        _wasActive = true;

        // 2. 切图 / 会话重开 / 时间轴阶段跳变 / 流派热切换时立即抢占废弃旧后台解。
        var activePhaseId = _timelineService?.PhaseState.PhaseId;
        SyncTerritorySessionPhaseAndStrategy(frame.Header.TerritoryId, frame.Header.RuntimeSessionId, activePhaseId, trust);

        var sampledAtMs = frame.Header.SampledAtMs;
        var nowSec = sampledAtMs / 1000f;
        var playerPos3D = frame.Player.PositionYalms ?? Vector3.Zero;
        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var playerFacing = frame.Player.FacingRadians ?? 0f;
        var playerVelocityXZ = UpdatePlayerVelocity(playerXZ, nowSec);
        var moveSpeed = ResolveMoveSpeed();

        // 3. 零分配提取小队队友、主目标 Boss、周边实体统计与玩家 Buff/冲刺/冷却事实。
        var allyCount = CopyAllies(in frame, playerXZ, out var maxPartySpread, out var npcOraclePos, out var aliveAllyCount);
        var bossEntry = FindPrimaryBoss(in frame, playerXZ, out var hasNearbyHostiles, out var fallbackCount);
        ReadPlayerStatusFacts(
            in frame,
            out var hasAntiKb,
            out var antiKbRemSec,
            out var sprintBuffRemSec,
            out var consumables);

        var sprintCdRemSec = ReadSprintCooldownSec();
        var animLockRemSec = ReadAnimationLockSec();
        var gcdRemSec = ReadGcdRemainingSec();
        var latencyCapMs = float.IsFinite(trust.NetworkLatencyCapMs)
            ? Math.Clamp(trust.NetworkLatencyCapMs, 0f, LatencyBudgetModel.MaxNetworkRttMs)
            : LatencyBudgetModel.DefaultNetworkRttMs;
        var latencyBudget = LatencyBudgetModel.FromMeasuredRttP95(latencyCapMs);

        _lastHasNearbyHostiles = hasNearbyHostiles;
        _lastMaxPartySpreadYalms = maxPartySpread;
        _lastConsumables = consumables;
        _lastFallbackEntityCount = fallbackCount;
        _lastSprintCooldownSec = sprintCdRemSec;
        _lastSprintBuffRemainingSec = sprintBuffRemSec;
        _lastEffectiveLatencyMs = latencyBudget.EffectiveRttMs;

        // 4. 自动判定小队运行模式（NpcTrustMode vs HumanPartyMode）并叠加 SRD 参数。
        var isHighEnd = frame.Encounter.IsHighEndDuty == true;
        var baseProfile = PartyModeProfile.Resolve(isHighEnd, _alliesScratch.AsSpan(0, allyCount));
        var profile = trust.Coop.ApplyToProfile(in baseProfile);
        _lastPartyMode = profile.Mode;

        // 5. 更新 8 人小队队友运动学追踪器（用于计算 ClearingRate 与反向逼近修正）。
        var bossOrigin = bossEntry.HasBoss ? bossEntry.Position : playerXZ;
        _kinematicsTracker.Update(_alliesScratch.AsSpan(0, allyCount), bossOrigin, nowSec);

        // 6. 主线程确定性事件感知：基础危险原语 + v3 副本机制宿主 + 协同三态 + 副本脚本 ITrustChoreographySink。
        var entryMode = ResolveActiveEntryMode(trust);
        var rawCount = _hazardSensor.SenseHazards(
            in frame,
            _rawHazards,
            nowSec,
            profile.Mode,
            entryMode,
            _onlineData?.AoeActions);

        var encounterHostActive = _encounterHost is not null
            && _encounterHost.UpdateFrame(in frame, _activeFlowBossModuleKey, _activeFlowBossPrimaryDataId);
        _lastEncounterHostActive = encounterHostActive;

        if (_encounterHost is not null && _encounterHost.StrategyAppliedRevision != _lastEncounterStrategyRevision)
        {
            _lastEncounterStrategyRevision = _encounterHost.StrategyAppliedRevision;
            InvalidateAsyncEpoch();
        }

        _lastPartyRoster = encounterHostActive && _encounterHost!.LastPartyRoster.Count > 0
            ? _encounterHost.LastPartyRoster
            : _partyPositionResolver.Resolve(in frame);

        if (encounterHostActive)
        {
            var encSink = _encounterHost!.Sink;
            var encHazards = encSink.Hazards;
            for (var i = 0; i < encHazards.Length && rawCount < _rawHazards.Length; i++)
                _rawHazards[rawCount++] = encHazards[i];
            _lastEncounterPriorityTargetId = encSink.PriorityTargetEntityId;
            _lastEncounterCombatHintCount = encSink.CombatHintCount;
        }
        else
        {
            _lastEncounterPriorityTargetId = 0UL;
            _lastEncounterCombatHintCount = 0;
        }

        _lastRawHazardCount = rawCount;

        var solverConfig = trust.Coop.ToSolverConfig();
        var coopOut = _coopResolver.Resolve(
            _rawHazards.AsSpan(0, rawCount),
            _kinematicsTracker,
            in profile,
            playerXZ,
            moveSpeed,
            nowSec,
            solverConfig.SafetyMarginYalms,
            _resolvedHazards,
            _coopVisuals);

        _lastCoopOutput = coopOut;
        _lastResolvedHazardCount = coopOut.ResolvedHazardCount;
        _lastNowSec = nowSec;
        _lastSafetyMarginYalms = solverConfig.SafetyMarginYalms;

        // 7. 确定可行走域（优先采用 v3 机制模块动态 ArenaBounds）与副本扩展脚本。
        var domain = ResolveWalkableDomain(in frame, playerXZ, encounterHostActive);
        _lastActiveDomain = domain;

        var phaseLabel = string.IsNullOrEmpty(activePhaseId) ? "global" : activePhaseId;
        if (_scriptBridge is { IsScriptActive: true })
            _scriptBridge.UpdateFrame(in frame, phaseLabel);

        // 8. 评估时间轴 63s 跨阶段冲刺预留（合并脚本桥接与 v3 机制宿主疾跑窗，0 B 分配）。
        var activeChoreographyBuffer = SelectActiveChoreographyBuffer(encounterHostActive);
        var reservation = EvaluateSprintReservation(trust, sampledAtMs, sprintCdRemSec, activeChoreographyBuffer);
        _lastSprintReservation = reservation;

        // 9. 构建 Layer 1 剧本图 + Layer 2 8 人组合槽位（支持 v3 TrustEncounterHost 8 类原语直通，0 B 分配）。
        var allyPoseCount = BuildAllyPoses(in frame, allyCount);
        var hasChoreography = EvaluateChoreographyLayers(
            in frame,
            activeChoreographyBuffer,
            playerXZ,
            playerVelocityXZ,
            moveSpeed,
            nowSec,
            allyPoseCount,
            in domain,
            in latencyBudget,
            out var frameStillness,
            out var frameForbiddenArcCount,
            out var hasReturnAnchor,
            out var returnAnchorXZ);
        EmitSlotAssignmentEdgeLogs(frame.Player.ObjectId);

        var goal = BuildGoalSpec(in profile, in solverConfig, npcOraclePos, encounterHostActive, frame.Player.ObjectId);

        var guardHazardCount = MergeGuardHazards(coopOut.ResolvedHazardCount, nowSec, hasChoreography);
        _lastHasActiveHazards = guardHazardCount > 0;

        var isCasting = frame.Player.IsCasting == true;
        var remCastSec = frame.Player.CastRemainingMs is { } castRemMs && castRemMs > 0
            ? castRemMs / 1000f
            : 0f;
        var slidecastActive = isCasting && remCastSec <= SlidecastWindowSec;
        var solverPlayer = new SolverPlayerState
        {
            Position = playerXZ,
            MoveSpeedYalmsPerSec = moveSpeed,
            IsCasting = isCasting,
            RemainingCastSec = remCastSec,
            SlidecastWindowActive = slidecastActive,
            HasObservedAntiKnockbackImmunity = hasAntiKb,
            AntiKnockbackImmunityRemainingSec = antiKbRemSec
        };

        var useAsyncEngine = trust.AsyncSolverEnabled && _computeExecutor is not null && _realtimeGuard is not null;
        _lastAsyncEngineActive = useAsyncEngine;

        SolverResult result;
        RealtimeGuardDecision guardDecision;
        ReadOnlySpan<Vector2> radarWaypoints;

        if (useAsyncEngine)
        {
            result = RunAsyncDualTrackFrame(
                in frame,
                sampledAtMs,
                nowSec,
                playerXZ,
                playerVelocityXZ,
                playerFacing,
                in solverPlayer,
                sprintCdRemSec,
                sprintBuffRemSec,
                animLockRemSec,
                gcdRemSec,
                allyPoseCount,
                aliveAllyCount,
                guardHazardCount,
                in coopOut,
                in domain,
                in goal,
                in solverConfig,
                in latencyBudget,
                in reservation,
                in frameStillness,
                frameForbiddenArcCount,
                hasChoreography,
                out guardDecision,
                out var pathWaypointCount,
                out var useWorkspaceWaypoints);
            radarWaypoints = useWorkspaceWaypoints
                ? _workspace.RefinedWaypoints
                : _planPathScratch.AsSpan(0, pathWaypointCount);
        }
        else
        {
            result = _solver.Solve(
                _workspace,
                in domain,
                _guardHazards.AsSpan(0, guardHazardCount),
                in goal,
                in solverPlayer,
                nowSec,
                in solverConfig,
                _computeClock);
            guardDecision = BuildSyncFallbackGuardDecision(in result, in frameStillness, frameForbiddenArcCount, nowSec, in latencyBudget);
            _lastGuardDecision = guardDecision;
            _lastAsyncComputeUs = 0L;
            _lastCommittedGeneration = 0L;
            _lastSnapshotStalenessMs = 0L;
            radarWaypoints = _workspace.RefinedWaypoints;
        }

        _lastSolverResult = result;
        _processedFrameCount++;

        EmitGuardAndMovePlanEdgeLogs(playerXZ, in result, in guardDecision);
        CaptureUnplannedHits(in frame, playerXZ, guardHazardCount, in result, activePhaseId);

        // 10. Trust 主通道激活时推送 WorldHintsChannel（完整接入 v2 四项特殊机制护栏）、微观移动请求与非阻塞冲刺预约。
        if (trustEnabled)
        {
            var nextKnockbackSec = FindEarliestKnockbackSec(_guardHazards.AsSpan(0, guardHazardCount), nowSec);
            var hintsContext = new TrustSolverHintsContext
            {
                SampledAtMs = sampledAtMs,
                IsMovingToSafety = result.NeedsMove || guardDecision.HoldCasts,
                NextKnockbackInSec = nextKnockbackSec,
                KnockbackLeadMs = _configuration.CombatRoutine.EffectiveBossModKnockbackLeadMs,
                RaidwideLeadMs = _configuration.CombatRoutine.EffectiveBossModRaidwideLeadMs,
                TankBusterLeadMs = _configuration.CombatRoutine.EffectiveBossModTankbusterLeadMs,
                SuppressActions = guardDecision.SuppressActions,
                SuppressTargetFacingActions = guardDecision.SuppressTargetFacingActions,
                ImminentSpecialMode = guardDecision.ImminentSpecialMode,
                ForbiddenDirectionsActive = guardDecision.ForbiddenDirectionsActive,
                HasActiveModule = true
            };

            _hintsChannel.PublishFromSolver(in result, in hintsContext);
            _hintsChannel.SetGeometrySafetyProbes(_positionSafeProbe, _dashSafeProbe);

            if (guardDecision.StopAutoAttack && !isCombatPaused && !isCombatStopped)
                _actionApi?.SuppressAutoAttack(frame.Player.ObjectId);

            _latestMicroRequest = MicroMovementRequest.FromSolverResult(
                in result,
                playerPos3D.Y,
                hasActiveHazard: guardHazardCount > 0);

            ScheduleSprintIfNeeded(
                trust,
                sampledAtMs,
                nowSec,
                in result,
                in guardDecision,
                in reservation,
                sprintCdRemSec,
                sprintBuffRemSec,
                isCombatPaused,
                isCombatStopped);
        }
        else
        {
            _hintsChannel.Deactivate();
            _latestMicroRequest = MicroMovementRequest.None;
            _pendingSprintRequest = false;
            _hasPendingScheduledSprint = false;
        }

        // 11. 仅当 2D 战术雷达开启时零分配填充双缓冲快照（含多阶段、连线距离带、槽位归位、持久地标、阶段遥测与 150ms 遥测）。
        if (radarEnabled)
        {
            FillRadarSnapshot(
                sampledAtMs,
                nowSec,
                playerXZ,
                playerPos3D.Y,
                playerFacing,
                in domain,
                in bossEntry,
                rawCount,
                allyCount,
                in coopOut,
                in profile,
                in result,
                in guardDecision,
                in reservation,
                radarWaypoints,
                sprintCdRemSec,
                sprintBuffRemSec,
                hasReturnAnchor,
                returnAnchorXZ,
                encounterHostActive);
        }
        else if (_radarBuffer.HasSnapshot)
        {
            _radarBuffer.Reset();
        }
    }

    /// <inheritdoc />
    public void OnFrameUnavailable()
    {
        _nativeSource?.SetTrustActiveSampling(RequiresFullFrameSampling);
        if (_wasActive)
        {
            _wasActive = false;
            InvalidateAsyncEpoch();
        }

        ResetRuntimeOutputs(clearRadar: true);
    }

    private SolverResult RunAsyncDualTrackFrame(
        in CombatFrame frame,
        long sampledAtMs,
        float nowSec,
        Vector2 playerXZ,
        Vector2 playerVelocityXZ,
        float playerFacing,
        in SolverPlayerState solverPlayer,
        float sprintCdRemSec,
        float sprintBuffRemSec,
        float animLockRemSec,
        float gcdRemSec,
        int allyPoseCount,
        int aliveAllyCount,
        int guardHazardCount,
        in CooperativeResolveOutput coopOut,
        in WalkableDomain domain,
        in GoalSpec goal,
        in SolverConfig solverConfig,
        in LatencyBudgetModel latencyBudget,
        in SprintReservationState reservation,
        in StillnessWindowSpec frameStillness,
        int frameForbiddenArcCount,
        bool hasChoreography,
        out RealtimeGuardDecision guardDecision,
        out int radarWaypointCount,
        out bool useWorkspaceWaypoints)
    {
        radarWaypointCount = 0;
        useWorkspaceWaypoints = false;
        var executor = _computeExecutor!;
        var guard = _realtimeGuard!;
        var currentEpoch = executor.CurrentEpoch;

        // 1. 判定触发优先级（P0 立即抢占 / P1 协同合并 / P2 20Hz 周期保鲜）并投递输入快照。
        var firstHazardId = guardHazardCount > 0 ? _guardHazards[0].Id : 0u;
        var isP0 = !guard.HasActivePlan
            || guardHazardCount != _lastSubmittedHazardCount
            || firstHazardId != _lastSubmittedFirstHazardId
            || aliveAllyCount < _lastAliveAllyCount
            || hasChoreography != _lastHadChoreography
            || _lastGuardDecision.RequestReplan;
        var isP1 = !isP0 && (coopOut.AnyAlertPrepare || coopOut.AnyFallbackEvade || hasChoreography);
        var shouldSubmit = isP0
            || isP1
            || _lastSubmitAtMs == long.MinValue
            || sampledAtMs - _lastSubmitAtMs >= PeriodicSubmitIntervalMs;

        var priority = isP0
            ? ComputeTriggerPriority.P0Critical
            : isP1
                ? ComputeTriggerPriority.P1Cooperative
                : ComputeTriggerPriority.P2Periodic;

        if (shouldSubmit)
        {
            SubmitTacticalInput(
                executor,
                priority,
                sampledAtMs,
                nowSec,
                frame.Player.ObjectId,
                playerXZ,
                playerVelocityXZ,
                playerFacing,
                in solverPlayer,
                sprintCdRemSec,
                sprintBuffRemSec,
                animLockRemSec,
                gcdRemSec,
                allyPoseCount,
                guardHazardCount,
                in domain,
                in goal,
                in solverConfig,
                in latencyBudget,
                in reservation,
                in frameStillness,
                frameForbiddenArcCount,
                hasChoreography);

            _lastSubmitAtMs = sampledAtMs;
            _lastSubmittedHazardCount = guardHazardCount;
            _lastSubmittedFirstHazardId = firstHazardId;
            _lastAliveAllyCount = aliveAllyCount;
            _lastHadChoreography = hasChoreography;
        }

        // 2. 无锁消费后台最新发布轨迹方案，原地缓存至 _cachedCommittedPlan 供雷达与冲刺读取（0 B 分配）。
        CommittedTrajectoryPlan? newlyPublished = null;
        if (executor.TryConsumeLatestPlan(out var consumed))
        {
            newlyPublished = consumed;
            _cachedCommittedPlan.CopyFrom(consumed);
        }
        else if (_cachedCommittedPlan.IsValid && _cachedCommittedPlan.Epoch != currentEpoch)
        {
            _cachedCommittedPlan.Clear();
        }

        // 3. 主线程同步实时护栏评估（<0.15ms，0 B GC：热病急停、多凝视背对、C0 轨迹切换、偏差/陈旧/突发 L0 Reflex）。
        var guardInput = new RealtimeGuardInput
        {
            CurrentEpoch = currentEpoch,
            SampledAtMs = sampledAtMs,
            NowSec = nowSec,
            SelfPositionXZ = playerXZ,
            SelfFacingRad = playerFacing,
            MoveSpeedYalmsPerSec = solverPlayer.MoveSpeedYalmsPerSec,
            IsCasting = solverPlayer.IsCasting,
            RemainingCastSec = solverPlayer.RemainingCastSec,
            SlidecastWindowActive = solverPlayer.SlidecastWindowActive,
            HasObservedAntiKnockbackImmunity = solverPlayer.HasObservedAntiKnockbackImmunity,
            AntiKnockbackImmunityRemainingSec = solverPlayer.AntiKnockbackImmunityRemainingSec,
            StillnessWindow = frameStillness,
            LatencyBudget = latencyBudget,
            WalkableDomain = domain,
            Goal = goal
        };

        var guardHazardsSpan = _guardHazards.AsSpan(0, guardHazardCount);
        var arcsSpan = _frameForbiddenArcs.AsSpan(0, frameForbiddenArcCount);
        guardDecision = guard.Evaluate(in guardInput, guardHazardsSpan, arcsSpan, newlyPublished, _computeClock);
        _lastGuardDecision = guardDecision;

        // 护栏判定需要立即重排且本帧尚未发 P0 时立刻补发 P0 抢占。
        if (guardDecision.RequestReplan && (!shouldSubmit || priority != ComputeTriggerPriority.P0Critical))
        {
            SubmitTacticalInput(
                executor,
                ComputeTriggerPriority.P0Critical,
                sampledAtMs,
                nowSec,
                frame.Player.ObjectId,
                playerXZ,
                playerVelocityXZ,
                playerFacing,
                in solverPlayer,
                sprintCdRemSec,
                sprintBuffRemSec,
                animLockRemSec,
                gcdRemSec,
                allyPoseCount,
                guardHazardCount,
                in domain,
                in goal,
                in solverConfig,
                in latencyBudget,
                in reservation,
                in frameStillness,
                frameForbiddenArcCount,
                hasChoreography);
            _lastSubmitAtMs = sampledAtMs;
        }

        _lastAsyncComputeUs = _cachedCommittedPlan.IsValid
            ? _cachedCommittedPlan.SolveDurationMicroseconds
            : executor.LastSolveDurationMicroseconds;
        _lastCommittedGeneration = guardDecision.ActivePlanGeneration > 0
            ? guardDecision.ActivePlanGeneration
            : (_cachedCommittedPlan.IsValid ? _cachedCommittedPlan.Generation : 0L);
        _lastSnapshotStalenessMs = guardDecision.PlanStalenessMs;

        // 4. 冷启动首帧尚未收到任何后台解但存在活跃危险时，单帧同步回退避免空窗；一旦后台解到达即全程走护栏。
        if (!guard.HasActivePlan
            && guardDecision.Reason == RealtimeGuardReason.IdleSafe
            && guardHazardCount > 0)
        {
            var coldResult = _solver.Solve(
                _workspace,
                in domain,
                guardHazardsSpan,
                in goal,
                in solverPlayer,
                nowSec,
                in solverConfig,
                _computeClock);
            useWorkspaceWaypoints = true;
            return coldResult;
        }

        // 5. 由护栏与已承诺方案零分配合成 SolverResult 与路径折线。
        var hasCommitted = _cachedCommittedPlan.IsValid && _cachedCommittedPlan.Epoch == currentEpoch && !guardDecision.GuardFallbackActive;
        var tier = ResolveEffectiveSolveTier(in guardDecision, hasCommitted);
        var pathCount = BuildPlanPathWaypoints(playerXZ, in guardDecision, hasCommitted);
        radarWaypointCount = pathCount;

        var finalTarget = pathCount > 0 ? _planPathScratch[pathCount - 1] : guardDecision.TargetPointXZ;
        var hasSippWait = guardDecision.IsWaiting && guardDecision.Reason == RealtimeGuardReason.TrackingCommittedPlan;

        return new SolverResult
        {
            NeedsMove = guardDecision.NeedsMove,
            TargetPoint = finalTarget,
            NextWaypoint = guardDecision.TargetPointXZ,
            WaypointCount = pathCount,
            HasSippWait = hasSippWait,
            WaitPoint = hasSippWait ? guardDecision.TargetPointXZ : Vector2.Zero,
            WaitDurationSec = hasSippWait ? 0.5f : 0f,
            TimeUntilMandatoryMoveSec = hasCommitted
                ? _cachedCommittedPlan.TimeUntilMandatoryMoveSec
                : (guardDecision.NeedsMove ? 0f : float.PositiveInfinity),
            PreferredSlidecastDir = coopOut.AnyAlertPrepare ? coopOut.PreferredSlidecastDir : Vector2.Zero,
            MustInterruptCast = guardDecision.ForceCancelCast,
            WantAntiKnockback = guardDecision.WantAntiKnockback,
            WantSprint = guardDecision.WantSprint,
            Tier = tier,
            TargetMinHazardSdf = 0f,
            EvaluatedCandidates = hasCommitted ? _cachedCommittedPlan.EvaluatedCandidates : 0,
            ExpandedSippNodes = hasCommitted ? _cachedCommittedPlan.ExpandedSippNodes : 0,
            NarrowGapRetries = 0,
            ElapsedMicroseconds = guardDecision.ElapsedMicroseconds
        };
    }

    private void SubmitTacticalInput(
        ITacticalComputeExecutor executor,
        ComputeTriggerPriority priority,
        long sampledAtMs,
        float nowSec,
        ulong selfEntityId,
        Vector2 playerXZ,
        Vector2 playerVelocityXZ,
        float playerFacing,
        in SolverPlayerState solverPlayer,
        float sprintCdRemSec,
        float sprintBuffRemSec,
        float animLockRemSec,
        float gcdRemSec,
        int allyPoseCount,
        int guardHazardCount,
        in WalkableDomain domain,
        in GoalSpec goal,
        in SolverConfig solverConfig,
        in LatencyBudgetModel latencyBudget,
        in SprintReservationState reservation,
        in StillnessWindowSpec frameStillness,
        int frameForbiddenArcCount,
        bool hasChoreography)
    {
        var slot = executor.BeginSubmit();
        slot.SelfPositionXZ = playerXZ;
        slot.SelfVelocityXZ = playerVelocityXZ;
        slot.SelfFacingRad = playerFacing;
        slot.MoveSpeedYalmsPerSec = solverPlayer.MoveSpeedYalmsPerSec;
        slot.IsCasting = solverPlayer.IsCasting;
        slot.RemainingCastSec = solverPlayer.RemainingCastSec;
        slot.SlidecastWindowActive = solverPlayer.SlidecastWindowActive;
        slot.SprintCooldownRemainingSec = sprintCdRemSec;
        slot.SprintBuffRemainingSec = sprintBuffRemSec;
        slot.AnimationLockRemainingSec = animLockRemSec;
        slot.GcdRemainingSec = gcdRemSec;
        slot.HasObservedAntiKnockbackImmunity = solverPlayer.HasObservedAntiKnockbackImmunity;
        slot.AntiKnockbackImmunityRemainingSec = solverPlayer.AntiKnockbackImmunityRemainingSec;
        slot.SprintReservedByTimeline = reservation.IsReservedForUpcomingMechanic;
        slot.SelfPartyPosition = _lastPartyRoster.SelfPosition != PartyPosition.None
            ? _lastPartyRoster.SelfPosition
            : (_boundCombatRoutine?.PartyPosition ?? PartyPosition.None);
        slot.Goal = goal;
        slot.LatencyBudget = latencyBudget;
        slot.SolverConfig = solverConfig;
        slot.StillnessWindow = frameStillness;
        slot.ArenaSummary = new TacticalArenaSummary
        {
            Arena = domain.Arena,
            HasCorridorPatch = domain.CorridorPatch is { HasAnchor: true },
            CorridorCenterXZ = domain.CorridorPatch is { HasAnchor: true } patch
                ? patch.OriginMin + new Vector2(RollingWalkablePatch.PatchExtentYalms * 0.5f, RollingWalkablePatch.PatchExtentYalms * 0.5f)
                : Vector2.Zero,
            CorridorHalfExtentYalms = RollingWalkablePatch.PatchExtentYalms * 0.5f,
            WalkableCellCount = 0
        };

        var copyAllies = Math.Min(allyPoseCount, TacticalInputSlot.MaxAllies);
        slot.AllyCount = copyAllies;
        if (copyAllies > 0)
            Array.Copy(_allyPosesScratch, slot.Allies, copyAllies);

        var copyHazards = Math.Min(guardHazardCount, TacticalInputSlot.MaxHazards);
        slot.HazardCount = copyHazards;
        if (copyHazards > 0)
            Array.Copy(_guardHazards, slot.Hazards, copyHazards);

        var copyArcs = Math.Min(frameForbiddenArcCount, TacticalInputSlot.MaxForbiddenArcs);
        slot.ForbiddenArcCount = copyArcs;
        if (copyArcs > 0)
            Array.Copy(_frameForbiddenArcs, slot.ForbiddenArcs, copyArcs);

        var copySlots = Math.Min(_lastSlotAssignmentCount, TacticalInputSlot.MaxAllies);
        slot.SlotAssignmentCount = copySlots;
        if (copySlots > 0)
            Array.Copy(_latestSlotAssignments, slot.SlotAssignments, copySlots);

        if (hasChoreography && _choreographyGraph.ActiveStageCount > 0)
        {
            slot.NowSec = nowSec;
            slot.HasMultiStageChoreography = ChoreographyToPlannerAdapter.PopulateProblem(
                slot,
                _choreographyGraph,
                _stageSlotResults,
                _stageHasSlotResult,
                slot.ChoreographyProblem,
                in reservation,
                selfEntityId);
        }
        else
        {
            slot.HasMultiStageChoreography = false;
        }

        executor.CommitSubmit(priority, sampledAtMs, nowSec);
    }

    private void ScheduleSprintIfNeeded(
        TrustSettings trust,
        long sampledAtMs,
        float nowSec,
        in SolverResult result,
        in RealtimeGuardDecision guardDecision,
        in SprintReservationState reservation,
        float sprintCdRemSec,
        float sprintBuffRemSec,
        bool isCombatPaused,
        bool isCombatStopped)
    {
        if (!trust.AutoSprintEnabled || sprintBuffRemSec > 0.25f || sprintCdRemSec > 0.05f)
        {
            _hasPendingScheduledSprint = false;
            _pendingSprintRequest = false;
            _lastLoggedSprintScheduled = false;
            return;
        }

        var actionsSuppressed = guardDecision.SuppressActions;
        var imminentBlocks = guardDecision.ImminentSpecialMode is WorldSpecialMode.Pyretic or WorldSpecialMode.Freezing;
        if (actionsSuppressed || imminentBlocks)
        {
            _hasPendingScheduledSprint = false;
            _pendingSprintRequest = false;
            _lastLoggedSprintScheduled = false;
            return;
        }

        var hasDirective = _cachedCommittedPlan.IsValid
            && _cachedCommittedPlan.Epoch == CurrentAsyncEpoch
            && _cachedCommittedPlan.SprintDirective.IsRequired;

        SprintScheduleRequest sprintReq;
        if (hasDirective)
        {
            var dir = _cachedCommittedPlan.SprintDirective;
            var deadlineSec = MathF.Max(dir.PonrSec + 0.5f, nowSec + 1.0f);
            sprintReq = SprintKinematicPlanner.ToSprintScheduleRequest(in dir, sampledAtMs, nowSec, deadlineSec);
        }
        else if (guardDecision.WantSprint || result.WantSprint)
        {
            var priority = result.MustInterruptCast || result.Tier == SolveTier.Unavoidable
                ? SprintSchedulePriority.MandatoryHard
                : SprintSchedulePriority.ContingencySafety;
            sprintReq = new SprintScheduleRequest(
                EarliestMs: sampledAtMs,
                PonrMs: sampledAtMs + 600L,
                DeadlineMs: sampledAtMs + 2_500L,
                Priority: priority,
                Source: "trust-v2-planner");
        }
        else
        {
            _lastLoggedSprintScheduled = false;
            return;
        }

        // 遵循 63s 时间轴预留硬锁（仅 MandatoryHard 可破锁自救）。
        if (trust.SprintReservationEnabled
            && !TimelineSprintReservationAdvisor.AllowsSprintRequest(sprintReq.Priority, in reservation))
        {
            _lastLoggedSprintScheduled = false;
            return;
        }

        if (sprintReq.Priority == SprintSchedulePriority.MandatoryHard && reservation.IsReservedForUpcomingMechanic)
            _sprintReservationAdvisor?.NotifyMandatoryHardSprintConsumed(sampledAtMs, reservation.NextMandatoryWindowTag);

        if (CombatLog.IsActive && (!_lastLoggedSprintScheduled || _lastLoggedSprintPriority != sprintReq.Priority))
        {
            _lastLoggedSprintScheduled = true;
            _lastLoggedSprintPriority = sprintReq.Priority;
            var ttiSec = float.IsFinite(result.TimeUntilMandatoryMoveSec) ? (double)result.TimeUntilMandatoryMoveSec : 0.0;
            var dist = Vector2.Distance(_prevPlayerXZ, result.TargetPoint);
            CombatLog.TrustSprintPlan(
                decision: sprintReq.Priority == SprintSchedulePriority.MandatoryHard ? "mandatory_hard" : "schedule",
                distanceYalms: dist,
                timeToImpactSec: ttiSec,
                hasSprintReady: sprintCdRemSec <= 0.05f,
                reason: sprintReq.Source,
                src: nameof(TrustCombatCoordinator));
        }

        _pendingSprintRequest = true;
        _pendingScheduledSprint = sprintReq;
        _pendingSprintActionsSuppressed = actionsSuppressed;
        _pendingSprintImminentBlocksAction = imminentBlocks;
        _pendingSprintPausedOrStopped = isCombatPaused || isCombatStopped;
        _hasPendingScheduledSprint = true;

        // 活跃战斗循环态在 Priority 5 同帧立即投递非阻塞疾跑预约，让 CombatRoutineService 同帧 Hard PONR 断条生效。
        if (!isCombatPaused && !isCombatStopped && _boundCombatRoutine is { IsPaused: false, IsStopped: false } activeRoutine)
            activeRoutine.RequestSprintScheduled(in sprintReq);
    }

    private ChoreographySubmissionBuffer? SelectActiveChoreographyBuffer(bool encounterHostActive)
    {
        var encBuf = encounterHostActive ? _encounterHost!.Sink.ChoreographyBuffer : null;
        var hasEnc = encBuf is not null && HasAnySubmittedChoreography(encBuf);

        var bridgeBuf = _scriptBridge?.ChoreographyBuffer;
        var hasBridge = bridgeBuf is not null && HasAnySubmittedChoreography(bridgeBuf);

        if (hasEnc && !hasBridge)
            return encBuf;
        if (hasBridge && !hasEnc)
            return bridgeBuf;
        if (!hasEnc && !hasBridge)
            return null;

        _combinedChoreographyBuffer.Clear();
        CopyChoreographyBuffer(bridgeBuf!, _combinedChoreographyBuffer);
        CopyChoreographyBuffer(encBuf!, _combinedChoreographyBuffer);
        return _combinedChoreographyBuffer;
    }

    private static void CopyChoreographyBuffer(ChoreographySubmissionBuffer src, ChoreographySubmissionBuffer dst)
    {
        for (var i = 0; i < src.SlotRuleCount; i++)
            dst.SubmitSlotAssignment(in src.SlotRules[i]);
        for (var i = 0; i < src.CloneRuleCount; i++)
            dst.SubmitCloneProjection(in src.CloneRules[i]);
        for (var i = 0; i < src.DebuffRuleCount; i++)
            dst.SubmitDebuffWave(in src.DebuffRules[i]);
        for (var i = 0; i < src.CoupledConstraintCount; i++)
            dst.SubmitCoupledBand(in src.CoupledConstraints[i]);
        for (var i = 0; i < src.TemporalAnchorCount; i++)
            dst.SubmitTemporalAnchor(in src.TemporalAnchors[i]);
        for (var i = 0; i < src.TrailingWaveCount; i++)
            dst.SubmitTrailingWave(in src.TrailingWaves[i]);
        for (var i = 0; i < src.KinematicsOverrideCount; i++)
            dst.SubmitKinematicsOverride(in src.KinematicsOverrides[i]);
        for (var i = 0; i < src.SprintWindowCount; i++)
            dst.SubmitSprintWindow(in src.SprintWindows[i]);
        if (src.ActiveBranchMask != 0 || src.ResolvedBranchId != 0)
            dst.SetBranchState((byte)(dst.ActiveBranchMask | src.ActiveBranchMask), src.ResolvedBranchId != 0 ? src.ResolvedBranchId : dst.ResolvedBranchId);
    }

    private SprintReservationState EvaluateSprintReservation(
        TrustSettings trust,
        long sampledAtMs,
        float sprintCdRemSec,
        ChoreographySubmissionBuffer? activeBuffer)
    {
        if (!trust.SprintReservationEnabled || _sprintReservationAdvisor is null)
            return default;

        IReadOnlyList<SprintWindowHint>? hints = null;
        if (activeBuffer is not null && activeBuffer.SprintWindowCount > 0)
        {
            _sprintHintScratch.Clear();
            for (var i = 0; i < activeBuffer.SprintWindowCount; i++)
                _sprintHintScratch.Add(activeBuffer.SprintWindows[i].ToSprintWindowHint());
            hints = _sprintHintScratch;
        }

        return _sprintReservationAdvisor.Evaluate(sampledAtMs, sprintCdRemSec * 1000f, hints);
    }

    private bool EvaluateChoreographyLayers(
        in CombatFrame frame,
        ChoreographySubmissionBuffer? buf,
        Vector2 playerXZ,
        Vector2 playerVelocityXZ,
        float moveSpeed,
        float nowSec,
        int allyPoseCount,
        in WalkableDomain domain,
        in LatencyBudgetModel latencyBudget,
        out StillnessWindowSpec frameStillness,
        out int frameForbiddenArcCount,
        out bool hasReturnAnchor,
        out Vector2 returnAnchorXZ)
    {
        frameStillness = default;
        frameForbiddenArcCount = 0;
        hasReturnAnchor = false;
        returnAnchorXZ = Vector2.Zero;
        _lastTetherLinkCount = 0;
        _lastSlotAssignmentCount = 0;

        if (buf is null || _choreographyBuilder is null)
        {
            _choreographyGraph.Clear();
            return false;
        }

        if (!HasAnySubmittedChoreography(buf))
        {
            _choreographyGraph.Clear();
            return false;
        }

        var strategy = _strategyCatalog?.ActiveProfile ?? FallbackStrategyProfile;
        var arenaCenter = domain.Arena.IsUnbounded ? playerXZ : domain.Arena.Center;
        _choreographyBuilder.Build(
            buf,
            strategy,
            _allyPosesScratch.AsSpan(0, allyPoseCount),
            latencyBudget,
            nowSec,
            arenaCenter,
            _choreographyGraph);

        if (_choreographyGraph.ActiveStageCount <= 0)
            return false;

        // 1. 运行 Layer 2 8 人组合槽位求解（保持跨帧防震荡驻留与 Tabu 锁状态）。
        Array.Clear(_stageHasSlotResult);
        if (_slotSolver is not null && _choreographyGraph.SlotRuleCount > 0)
        {
            var memberCount = BuildSlotMembers(in frame, playerXZ, playerVelocityXZ, moveSpeed, allyPoseCount);
            var exitMargin = latencyBudget.ComputeExitMarginSec(willStopAtGoal: true);
            var coupledSpan = _choreographyGraph.CoupledConstraints.AsSpan(0, _choreographyGraph.CoupledConstraintCount);

            for (var s = 0; s < ChoreographyGraph.MaxStages; s++)
            {
                ref readonly var node = ref _choreographyGraph.Stages[s];
                if (!node.IsActive || !node.HasSlotRule || node.SlotRuleIndex < 0 || node.SlotRuleIndex >= _choreographyGraph.SlotRuleCount)
                    continue;

                ref readonly var rule = ref _choreographyGraph.SlotRules[node.SlotRuleIndex];
                var slotRes = _slotSolver.Solve(
                    in rule,
                    strategy,
                    _slotMembersScratch.AsSpan(0, memberCount),
                    nowSec,
                    exitMargin,
                    coupledSpan);
                _stageSlotResults[s] = slotRes;
                _stageHasSlotResult[s] = slotRes.AssignmentCount > 0;

                if (_lastSlotAssignmentCount == 0 && slotRes.AssignmentCount > 0)
                    _lastSlotAssignmentCount = slotRes.CopyAssignmentsTo(_latestSlotAssignments);
            }
        }

        // 2. 提取主线程实时护栏所需的静止/热病窗、凝视禁止弧与回返锚点。
        var selfId = frame.Player.ObjectId;
        for (var i = 0; i < _choreographyGraph.KinematicsOverrideCount; i++)
        {
            ref readonly var ko = ref _choreographyGraph.KinematicsOverrides[i];
            if (selfId != 0 && ko.Spec.TargetEntityId != 0 && ko.Spec.TargetEntityId != selfId)
                continue;

            if (ko.Spec.Kind is KinematicsOverrideKind.Stillness or KinematicsOverrideKind.Pyretic or KinematicsOverrideKind.DeepFreeze)
            {
                var mode = ko.Spec.Kind switch
                {
                    KinematicsOverrideKind.DeepFreeze => WorldSpecialMode.Freezing,
                    KinematicsOverrideKind.Stillness => WorldSpecialMode.NoMovement,
                    _ => WorldSpecialMode.Pyretic
                };
                var candidate = new StillnessWindowSpec
                {
                    IsActive = true,
                    Mode = mode,
                    StartSec = ko.Spec.StartSec,
                    ScheduledEndSec = ko.Spec.EndSec,
                    StatusRemovedOrResolved = ko.Spec.StatusRemovedOrResolved
                };
                if (!frameStillness.IsActive || candidate.StartSec < frameStillness.StartSec)
                    frameStillness = candidate;
            }
            else if (ko.Spec.Kind == KinematicsOverrideKind.GazeAway
                && frameForbiddenArcCount < _frameForbiddenArcs.Length)
            {
                var halfAngle = ko.Spec.GazeHalfAngleRad > 1e-4f ? ko.Spec.GazeHalfAngleRad : MathF.PI * 0.25f;
                _frameForbiddenArcs[frameForbiddenArcCount++] = ForbiddenFacingArc.FromGazeSource(
                    playerXZ,
                    ko.Spec.SourceOriginXZ,
                    halfAngle,
                    ko.Spec.StartSec,
                    ko.Spec.EndSec,
                    isReturnStun: false);
            }
        }

        for (var i = 0; i < _choreographyGraph.TemporalAnchorCount; i++)
        {
            ref readonly var anchor = ref _choreographyGraph.TemporalAnchors[i];
            if (selfId != 0 && anchor.OwnerEntityId != 0 && anchor.OwnerEntityId != selfId)
                continue;

            if (!hasReturnAnchor && (anchor.HasRecordedAnchor || anchor.EffectiveAnchorXZ.LengthSquared() > 1e-6f))
            {
                hasReturnAnchor = true;
                returnAnchorXZ = anchor.EffectiveAnchorXZ;
            }

            if (anchor.HasGazeForbiddenArc
                && anchor.GazeForbiddenArc.HalfAngleRad > 1e-5f
                && frameForbiddenArcCount < _frameForbiddenArcs.Length)
            {
                _frameForbiddenArcs[frameForbiddenArcCount++] = anchor.GazeForbiddenArc;
            }
        }

        // 3. 提取 2D 战术雷达 Channel 2 所需的连线距离带快照（红/绿/琥珀着色）。
        for (var i = 0; i < _choreographyGraph.CoupledConstraintCount && _lastTetherLinkCount < _radarTethersScratch.Length; i++)
        {
            ref readonly var c = ref _choreographyGraph.CoupledConstraints[i];
            if (c.Kind is not (CoupledConstraintKind.DistanceBand
                or CoupledConstraintKind.MinDistanceOnly
                or CoupledConstraintKind.MaxDistanceOnly))
            {
                continue;
            }

            if (c.ResolveAtSec <= nowSec)
                continue;

            var srcXZ = ResolveEntityPosition(c.EntityAId, selfId, playerXZ, allyPoseCount, c.StaticAnchorXZ);
            var dstXZ = ResolveEntityPosition(c.EntityBId, selfId, playerXZ, allyPoseCount, c.StaticAnchorXZ);
            var dist = Vector2.Distance(srcXZ, dstXZ);
            var minD = c.Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MinDistanceOnly ? c.MinDistanceYalms : 0f;
            var maxD = c.Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MaxDistanceOnly && c.MaxDistanceYalms > 0f
                ? c.MaxDistanceYalms
                : float.PositiveInfinity;

            _radarTethersScratch[_lastTetherLinkCount++] = new RadarTetherLink
            {
                SourceXZ = srcXZ,
                TargetXZ = dstXZ,
                CurrentDist = dist,
                MinDist = minD,
                MaxDist = maxD,
                BandStatus = RadarTetherLink.ClassifyBandStatus(dist, minD, maxD)
            };
        }

        return true;
    }

    private int MergeGuardHazards(int resolvedCount, float nowSec, bool hasChoreography)
    {
        var count = Math.Clamp(resolvedCount, 0, _guardHazards.Length);
        if (count > 0)
            Array.Copy(_resolvedHazards, _guardHazards, count);

        if (!hasChoreography)
            return count;

        var resolvedBranch = _choreographyGraph.ResolvedBranchId;
        for (var i = 0; i < _choreographyGraph.PrimitiveCount && count < _guardHazards.Length; i++)
        {
            ref readonly var prim = ref _choreographyGraph.Primitives[i];
            if (resolvedBranch > 0 && prim.BranchId != 0 && prim.BranchId != resolvedBranch)
                continue;
            if (prim.IsReleasedByActionEffect && nowSec >= prim.SafeReentryAtSec)
                continue;
            if (prim.Hazard.EndSec <= nowSec || prim.Hazard.DangerWeight <= 0f)
                continue;

            _guardHazards[count++] = prim.Hazard;
        }

        return count;
    }

    private void FillRadarSnapshot(
        long sampledAtMs,
        float nowSec,
        Vector2 playerXZ,
        float playerY,
        float playerFacing,
        in WalkableDomain domain,
        in RadarBossEntry bossEntry,
        int rawCount,
        int allyCount,
        in CooperativeResolveOutput coopOut,
        in PartyModeProfile profile,
        in SolverResult result,
        in RealtimeGuardDecision guardDecision,
        in SprintReservationState reservation,
        ReadOnlySpan<Vector2> radarWaypoints,
        float sprintCdRemSec,
        float sprintBuffRemSec,
        bool hasReturnAnchor,
        Vector2 returnAnchorXZ,
        bool encounterHostActive)
    {
        var slot = _radarBuffer.BeginWrite();
        slot.SetTiming(sampledAtMs, nowSec);
        slot.SetWalkableDomain(in domain);
        slot.SetSelf(playerXZ, playerY, playerFacing, cameraAzimuthRadians: 0f);
        slot.SetBoss(in bossEntry);
        slot.CopyHazards(_rawHazards.AsSpan(0, rawCount), nowSec, _coopVisuals.AsSpan(0, coopOut.VisualCount));

        if (encounterHostActive && _encounterHost!.Sink.RadarMarkerCount > 0)
            slot.CopyLandmarks(_encounterHost.Sink.RadarMarkers);

        slot.SetEncounterTelemetry(
            encounterHostActive ? _encounterHost!.ActiveModuleKey : null,
            encounterHostActive ? _encounterHost!.ActivePhaseId : null,
            encounterHostActive ? _encounterHost!.ActiveStateName : null,
            _activeFlowNodeId);

        var assignmentsSpan = _lastSlotAssignmentCount > 0
            ? _latestSlotAssignments.AsSpan(0, _lastSlotAssignmentCount)
            : (_cachedCommittedPlan.IsValid && _cachedCommittedPlan.SlotAssignmentCount > 0
                ? _cachedCommittedPlan.SlotAssignments.AsSpan(0, _cachedCommittedPlan.SlotAssignmentCount)
                : ReadOnlySpan<TacticalSlotAssignment>.Empty);

        slot.CopyAllies(_alliesScratch.AsSpan(0, allyCount), _coopVisuals.AsSpan(0, coopOut.VisualCount), assignmentsSpan);
        slot.CopyTetherLinks(_radarTethersScratch.AsSpan(0, _lastTetherLinkCount));

        var hasPlanAnchors = _cachedCommittedPlan.IsValid
            && _cachedCommittedPlan.Epoch == CurrentAsyncEpoch
            && _cachedCommittedPlan.StageAnchorCount > 0;
        if (hasPlanAnchors)
        {
            slot.CopyStageWaypointsFromAnchors(
                _cachedCommittedPlan.StageAnchors.AsSpan(0, _cachedCommittedPlan.StageAnchorCount),
                hasReturnAnchor,
                returnAnchorXZ);
        }

        var sprintDir = _cachedCommittedPlan.IsValid && _cachedCommittedPlan.Epoch == CurrentAsyncEpoch
            ? _cachedCommittedPlan.SprintDirective
            : default;
        var hasSprintTrigger = sprintDir.IsRequired;
        var slidecast = coopOut.AnyAlertPrepare ? coopOut.PreferredSlidecastDir : result.PreferredSlidecastDir;

        var planSnapshot = new RadarPlanSnapshot
        {
            NeedsMove = result.NeedsMove,
            HasTargetPoint = result.Tier != SolveTier.None,
            TargetPoint = result.TargetPoint,
            TargetPointY = playerY,
            IsUrgentEvade = coopOut.AnyFallbackEvade
                || result.MustInterruptCast
                || guardDecision.GuardFallbackActive
                || (result.NeedsMove && result.TimeUntilMandatoryMoveSec <= 1.0f),
            HasSippWait = result.HasSippWait,
            SippWaitPoint = result.WaitPoint,
            SippWaitDurationSec = result.WaitDurationSec,
            SlidecastDirection = slidecast,
            DesiredPositional = _desiredPositional,
            TimeUntilMandatoryMoveSec = result.TimeUntilMandatoryMoveSec,
            HasSprintTrigger = hasSprintTrigger,
            SprintTriggerPoint = hasSprintTrigger ? sprintDir.TriggerPointXZ : Vector2.Zero,
            SprintTriggerInSec = hasSprintTrigger ? MathF.Max(0f, sprintDir.EarliestTriggerSec - nowSec) : 0f,
            SprintReservedByTimeline = reservation.IsReservedForUpcomingMechanic || sprintDir.IsReservedByTimeline,
            SprintCooldownSec = sprintCdRemSec,
            SprintBuffRemainingSec = sprintBuffRemSec,
            HasReturnAnchor = hasReturnAnchor,
            ReturnAnchorPoint = returnAnchorXZ
        };
        slot.SetPlan(in planSnapshot, radarWaypoints);

        slot.SetStats(new RadarSolveStats
        {
            Tier = result.Tier,
            ElapsedMicroseconds = result.ElapsedMicroseconds,
            PartyMode = profile.Mode,
            EvaluatedCandidates = result.EvaluatedCandidates,
            ExpandedSippNodes = result.ExpandedSippNodes,
            NarrowGapRetries = result.NarrowGapRetries,
            AsyncSolverActive = _lastAsyncEngineActive,
            AsyncComputeMicroseconds = _lastAsyncComputeUs,
            SnapshotStalenessMs = _lastSnapshotStalenessMs,
            EffectiveLatencyMs = _lastEffectiveLatencyMs,
            CommittedGeneration = _lastCommittedGeneration,
            GuardFallbackActive = guardDecision.GuardFallbackActive
        });
        _radarBuffer.CommitWrite();
    }

    private int BuildPlanPathWaypoints(Vector2 playerXZ, in RealtimeGuardDecision guardDecision, bool hasCommitted)
    {
        var count = 0;
        _planPathScratch[count++] = playerXZ;

        if (hasCommitted && _cachedCommittedPlan.SegmentCount > 0)
        {
            var segCount = Math.Min(_cachedCommittedPlan.SegmentCount, CommittedTrajectoryPlan.MaxSegments);
            for (var i = 0; i < segCount && count < _planPathScratch.Length; i++)
            {
                var pt = _cachedCommittedPlan.Segments[i].EndXZ;
                if (Vector2.DistanceSquared(_planPathScratch[count - 1], pt) > 1e-4f)
                    _planPathScratch[count++] = pt;
            }
        }
        else if (guardDecision.NeedsMove && Vector2.DistanceSquared(playerXZ, guardDecision.TargetPointXZ) > 1e-4f)
        {
            _planPathScratch[count++] = guardDecision.TargetPointXZ;
        }

        return count;
    }

    private SolveTier ResolveEffectiveSolveTier(in RealtimeGuardDecision guardDecision, bool hasCommitted)
    {
        if (hasCommitted && _cachedCommittedPlan.Tier != SolveTier.None)
            return _cachedCommittedPlan.Tier;

        return guardDecision.Reason switch
        {
            RealtimeGuardReason.IdleSafe => SolveTier.L0Stay,
            RealtimeGuardReason.StillnessEmergencyStop => SolveTier.L0Stay,
            RealtimeGuardReason.TrackingCommittedPlan => SolveTier.L2AnalyticRefined,
            _ => guardDecision.NeedsMove ? SolveTier.L0Analytic : SolveTier.L0Stay
        };
    }

    private static RealtimeGuardDecision BuildSyncFallbackGuardDecision(
        in SolverResult result,
        in StillnessWindowSpec frameStillness,
        int frameForbiddenArcCount,
        float nowSec,
        in LatencyBudgetModel latencyBudget)
    {
        var stillnessActive = frameStillness.IsActive
            && !latencyBudget.ShouldReleaseStillness(frameStillness.StatusRemovedOrResolved, nowSec, frameStillness.ScheduledEndSec)
            && nowSec >= frameStillness.StartSec - latencyBudget.ComputeStillnessPreCutSec();
        var mode = stillnessActive
            ? (frameStillness.Mode != WorldSpecialMode.None ? frameStillness.Mode : WorldSpecialMode.Pyretic)
            : WorldSpecialMode.None;
        var gazeActive = frameForbiddenArcCount > 0;

        return new RealtimeGuardDecision
        {
            Reason = stillnessActive ? RealtimeGuardReason.StillnessEmergencyStop : RealtimeGuardReason.IdleSafe,
            NeedsMove = !stillnessActive && result.NeedsMove,
            TargetPointXZ = result.NextWaypoint,
            SuppressActions = stillnessActive,
            SuppressTargetFacingActions = gazeActive,
            HoldCasts = stillnessActive || result.MustInterruptCast,
            ForceCancelCast = result.MustInterruptCast,
            StopAutoAttack = stillnessActive || gazeActive,
            ForbiddenDirectionsActive = gazeActive,
            ImminentSpecialMode = mode,
            GuardFallbackActive = false,
            WantSprint = !stillnessActive && result.WantSprint,
            WantAntiKnockback = result.WantAntiKnockback,
            ElapsedMicroseconds = result.ElapsedMicroseconds
        };
    }

    private void ResetRuntimeOutputs(bool clearRadar)
    {
        _hintsChannel.Deactivate();
        _latestMicroRequest = MicroMovementRequest.None;
        _lastHasActiveHazards = false;
        _lastRawHazardCount = 0;
        _lastResolvedHazardCount = 0;
        _lastSolverResult = default;
        _lastCoopOutput = default;
        _lastGuardDecision = default;
        _lastSprintReservation = default;
        _pendingSprintRequest = false;
        _hasPendingScheduledSprint = false;
        _lastAsyncEngineActive = false;
        _lastEncounterHostActive = false;
        _lastEncounterPriorityTargetId = 0UL;
        _lastEncounterCombatHintCount = 0;

        if (clearRadar && _radarBuffer.HasSnapshot)
            _radarBuffer.Reset();
    }

    private void SyncTerritorySessionPhaseAndStrategy(
        uint territoryId,
        ulong runtimeSessionId,
        string? activePhaseId,
        TrustSettings trust)
    {
        var invalidateEpoch = false;

        if (territoryId != _lastTerritoryId)
        {
            _lastTerritoryId = territoryId;
            _hazardSensor.ResetTransientEvents();
            _kinematicsTracker.Reset();
            _coopResolver.Reset();
            _hasPrevPlayerPos = false;
            invalidateEpoch = true;

            DungeonManifest? resolved = _activeFlowManifest;
            if (resolved is null && territoryId != 0 && _catalog.TryGetByTerritory(territoryId, out var fromCatalog))
                resolved = fromCatalog;

            _boundManifest = resolved;
            _hazardSensor.BindManifest(resolved);
        }
        else if (_activeFlowManifest is not null && !ReferenceEquals(_boundManifest, _activeFlowManifest))
        {
            _boundManifest = _activeFlowManifest;
            _hazardSensor.BindManifest(_activeFlowManifest);
        }

        if (runtimeSessionId != _lastRuntimeSessionId)
        {
            _lastRuntimeSessionId = runtimeSessionId;
            _hasPrevPlayerPos = false;
            invalidateEpoch = true;
        }

        if (!string.Equals(activePhaseId, _lastTimelinePhaseId, StringComparison.Ordinal))
        {
            _lastTimelinePhaseId = activePhaseId;
            invalidateEpoch = true;
        }

        if (_strategyCatalog is not null)
        {
            var desiredId = trust.ActiveStrategyProfileId;
            if (!string.Equals(desiredId, _lastSyncedStrategyId, StringComparison.OrdinalIgnoreCase))
            {
                _lastSyncedStrategyId = desiredId;
                if (TrustSettings.TryParseBuiltInPreset(desiredId, out var preset))
                    _strategyCatalog.SelectPreset(preset);
                else
                    _strategyCatalog.TrySelectById(desiredId);
            }

            if (_strategyCatalog.ProfileVersion != _lastStrategyVersion)
            {
                _lastStrategyVersion = _strategyCatalog.ProfileVersion;
                invalidateEpoch = true;
            }
        }

        if (invalidateEpoch)
            InvalidateAsyncEpoch();
    }

    private Vector2 UpdatePlayerVelocity(Vector2 playerXZ, float nowSec)
    {
        if (!_hasPrevPlayerPos)
        {
            _hasPrevPlayerPos = true;
            _prevPlayerXZ = playerXZ;
            _prevPlayerPosSec = nowSec;
            return Vector2.Zero;
        }

        var dt = nowSec - _prevPlayerPosSec;
        var delta = playerXZ - _prevPlayerXZ;
        _prevPlayerXZ = playerXZ;
        _prevPlayerPosSec = nowSec;

        if (dt <= 1e-4f || dt > MaxVelocitySampleDeltaSec || delta.LengthSquared() > TeleportJumpResetDistanceSq)
            return Vector2.Zero;

        return delta / dt;
    }

    private int BuildAllyPoses(in CombatFrame frame, int allyCount)
    {
        var party = frame.Party.Span;
        var count = Math.Min(allyCount, _allyPosesScratch.Length);
        for (var i = 0; i < count; i++)
        {
            ref readonly var ally = ref _alliesScratch[i];
            var vel = _kinematicsTracker.TryGetKinematics(ally.EntityId, out var kin)
                ? kin.Velocity
                : Vector2.Zero;
            var partyPos = _lastPartyRoster.GetPosition(ally.EntityId);
            if (partyPos == PartyPosition.None)
                partyPos = ResolvePartyPositionForEntity(party, ally.EntityId, ally.Role, i);

            _allyPosesScratch[i] = new TacticalAllyPose
            {
                EntityId = ally.EntityId,
                PositionXZ = ally.Position,
                VelocityXZ = vel,
                FacingRad = ally.FacingRadians,
                PartyPosition = partyPos,
                Role = ally.Role,
                IsAlive = (ally.StatusFlags & AllyStatusFlags.Dead) == 0,
                IsIncapacitated = (ally.StatusFlags & AllyStatusFlags.Incapacitated) != 0,
                IsCasting = ally.IsCasting,
                IsNpcBuddy = ally.IsNpcBuddy
            };
        }

        return count;
    }

    private int BuildSlotMembers(
        in CombatFrame frame,
        Vector2 playerXZ,
        Vector2 playerVelocityXZ,
        float moveSpeed,
        int allyPoseCount)
    {
        var count = 0;
        var selfPartyPos = ResolveSelfPartyPosition(in frame);
        _slotMembersScratch[count++] = new SlotMemberState
        {
            EntityId = frame.Player.ObjectId,
            PartyPosition = selfPartyPos,
            Role = frame.Player.Role ?? default,
            PositionXZ = playerXZ,
            VelocityXZ = playerVelocityXZ,
            IsAlive = frame.Player.IsDead != true,
            IsIncapacitated = frame.Player.IsDead == true,
            MoveSpeedYalmsPerSec = moveSpeed,
            IsSelf = true
        };

        for (var i = 0; i < allyPoseCount && count < _slotMembersScratch.Length; i++)
        {
            ref readonly var pose = ref _allyPosesScratch[i];
            _slotMembersScratch[count++] = new SlotMemberState
            {
                EntityId = pose.EntityId,
                PartyPosition = pose.PartyPosition,
                Role = pose.Role,
                PositionXZ = pose.PositionXZ,
                VelocityXZ = pose.VelocityXZ,
                IsAlive = pose.IsAlive,
                IsIncapacitated = pose.IsIncapacitated,
                MoveSpeedYalmsPerSec = DefaultPlayerMoveSpeedYalmsPerSec,
                IsSelf = false
            };
        }

        return count;
    }

    private Vector2 ResolveEntityPosition(
        ulong entityId,
        ulong selfId,
        Vector2 playerXZ,
        int allyPoseCount,
        Vector2 fallbackXZ)
    {
        if (entityId == 0)
            return fallbackXZ;
        if (entityId == selfId)
            return playerXZ;

        for (var i = 0; i < allyPoseCount; i++)
        {
            if (_allyPosesScratch[i].EntityId == entityId)
                return _allyPosesScratch[i].PositionXZ;
        }

        return fallbackXZ;
    }

    private static PartyPosition ResolvePartyPositionForEntity(
        ReadOnlySpan<PartyMemberSnapshot> party,
        ulong entityId,
        JobRole role,
        int fallbackIdx)
    {
        for (var i = 0; i < party.Length; i++)
        {
            if (party[i].ObjectId == entityId)
                break;
        }

        return role switch
        {
            JobRole.Tank => (fallbackIdx & 1) == 0 ? PartyPosition.MT : PartyPosition.ST,
            JobRole.Healer => (fallbackIdx & 1) == 0 ? PartyPosition.H1 : PartyPosition.H2,
            JobRole.MeleeDps => (fallbackIdx & 1) == 0 ? PartyPosition.D1 : PartyPosition.D2,
            JobRole.RangedDps => PartyPosition.D3,
            JobRole.MagicDps => PartyPosition.D4,
            _ => PartyPosition.None
        };
    }

    private static bool HasAnySubmittedChoreography(ChoreographySubmissionBuffer buf) =>
        buf.SlotRuleCount > 0
        || buf.CloneRuleCount > 0
        || buf.DebuffRuleCount > 0
        || buf.CoupledConstraintCount > 0
        || buf.TemporalAnchorCount > 0
        || buf.TrailingWaveCount > 0
        || buf.KinematicsOverrideCount > 0
        || buf.SprintWindowCount > 0;

    private float ResolveMoveSpeed()
    {
        var speed = _movement?.GetMovementSpeed();
        return speed is { } s && float.IsFinite(s) && s > 0.1f
            ? s
            : DefaultPlayerMoveSpeedYalmsPerSec;
    }

    private float ReadSprintCooldownSec()
    {
        if (_actionApi is null)
            return 0f;

        var ms = _actionApi.GetCooldownMs(SharedCombatFacts.SprintActionId);
        return float.IsFinite(ms) && ms > 0f ? ms * 0.001f : 0f;
    }

    private float ReadAnimationLockSec()
    {
        if (_actionApi is null)
            return 0f;

        var ms = _actionApi.AnimationLock;
        return float.IsFinite(ms) && ms > 0f ? ms * 0.001f : 0f;
    }

    private float ReadGcdRemainingSec()
    {
        if (_actionApi is null)
            return 0f;

        var ms = _actionApi.GetRemainingGCDMs();
        return float.IsFinite(ms) && ms > 0f ? ms * 0.001f : 0f;
    }

    private static DutyEntryMode ResolveActiveEntryMode(TrustSettings trust)
    {
        var plans = trust.RunPlans;
        if (plans is null || plans.Count == 0)
            return DutyEntryMode.DutySupport;

        var activeId = trust.ActiveRunPlanId;
        for (var i = 0; i < plans.Count; i++)
        {
            var plan = plans[i];
            if (plan is not null && string.Equals(plan.PlanId, activeId, StringComparison.Ordinal))
                return plan.EntryMode;
        }

        return plans[0]?.EntryMode ?? DutyEntryMode.DutySupport;
    }

    private int CopyAllies(
        in CombatFrame frame,
        Vector2 playerXZ,
        out float maxPartySpread,
        out Vector2? npcOraclePos,
        out int aliveAllyCount)
    {
        var selfId = frame.Player.ObjectId;
        var party = frame.Party.Span;
        var count = 0;
        var alive = 0;
        var spreadMax = 0f;
        Vector2? bestNpcPos = null;
        var bestNpcDistSq = float.PositiveInfinity;

        for (var i = 0; i < party.Length && count < _alliesScratch.Length; i++)
        {
            ref readonly var member = ref party[i];
            if (member.ObjectId == 0 || member.ObjectId == selfId)
                continue;

            var pos3 = member.PositionYalms ?? Vector3.Zero;
            var pos2 = new Vector2(pos3.X, pos3.Z);
            var isDead = member.IsDead == true;
            var flags = isDead ? AllyStatusFlags.Dead : AllyStatusFlags.None;

            _alliesScratch[count++] = new AllySnapshot
            {
                EntityId = member.ObjectId,
                Position = pos2,
                FacingRadians = member.FacingRadians ?? 0f,
                Role = member.Role ?? default,
                IsNpcBuddy = member.IsNpcBuddy,
                IsCasting = member.IsCasting == true,
                StatusFlags = flags
            };

            if (!isDead)
            {
                alive++;
                if (member.PositionYalms.HasValue)
                {
                    var distSq = Vector2.DistanceSquared(playerXZ, pos2);
                    var dist = MathF.Sqrt(distSq);
                    if (dist > spreadMax)
                        spreadMax = dist;

                    if (member.IsNpcBuddy && distSq < bestNpcDistSq)
                    {
                        bestNpcDistSq = distSq;
                        bestNpcPos = pos2;
                    }
                }
            }
        }

        maxPartySpread = spreadMax;
        npcOraclePos = bestNpcPos;
        aliveAllyCount = alive;
        return count;
    }

    private RadarBossEntry FindPrimaryBoss(
        in CombatFrame frame,
        Vector2 playerXZ,
        out bool hasNearbyHostiles,
        out int fallbackEntityCount)
    {
        var entities = frame.Entities.Span;
        var targetId = frame.CurrentTarget.ObjectId ?? frame.Player.CurrentTargetObjectId ?? 0UL;
        var foundNearbyHostile = false;
        var fallbackCount = 0;

        RadarBossEntry bestBoss = default;
        var foundExplicitBoss = false;

        // 先将小队存活成员写入降级凸包缓冲。
        var party = frame.Party.Span;
        for (var i = 0; i < party.Length && fallbackCount < _fallbackEntitiesScratch.Length; i++)
        {
            ref readonly var member = ref party[i];
            if (member.IsDead != true && member.PositionYalms is { } pPos)
                _fallbackEntitiesScratch[fallbackCount++] = new Vector2(pPos.X, pPos.Z);
        }

        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.Category != CombatEntityCategory.Hostile || entity.IsDead == true)
                continue;

            if (entity.PositionYalms is not { } pos3)
                continue;

            var pos2 = new Vector2(pos3.X, pos3.Z);
            var distSq = Vector2.DistanceSquared(playerXZ, pos2);
            if (distSq <= NearbyHostileRangeSq && entity.IsTargetable != false)
                foundNearbyHostile = true;

            if (fallbackCount < _fallbackEntitiesScratch.Length)
                _fallbackEntitiesScratch[fallbackCount++] = pos2;

            var isBoss = entity.IsBoss == true;
            var isCurrentTarget = targetId != 0 && entity.ObjectId == targetId;
            if (isBoss || (!foundExplicitBoss && isCurrentTarget))
            {
                bestBoss = new RadarBossEntry
                {
                    HasBoss = true,
                    EntityId = entity.ObjectId,
                    Position = pos2,
                    FacingRadians = entity.FacingRadians ?? 0f,
                    HitboxRadiusYalms = entity.HitboxRadiusYalms ?? 1.5f,
                    IsOmnidirectional = false
                };
                if (isBoss)
                    foundExplicitBoss = true;
            }
        }

        hasNearbyHostiles = foundNearbyHostile;
        fallbackEntityCount = fallbackCount;
        return bestBoss;
    }

    private static void ReadPlayerStatusFacts(
        in CombatFrame frame,
        out bool hasAntiKbImmunity,
        out float antiKbRemainingSec,
        out float sprintBuffRemainingSec,
        out ConsumableBuffSnapshot consumables)
    {
        var playerId = frame.Player.ObjectId;
        var statuses = frame.Statuses.Span;

        var antiKb = false;
        var antiKbMaxSec = 0f;
        var sprintBuffSec = 0f;
        var hasFood = false;
        var foodRemSec = 0f;
        var hasSpiritbond = false;
        var hasCompanyExp = false;

        for (var i = 0; i < statuses.Length; i++)
        {
            ref readonly var status = ref statuses[i];
            if (status.TargetObjectId != playerId)
                continue;

            var id = status.StatusId;
            if (id == SharedCombatFacts.SprintStatusId)
            {
                var sec = status.RemainingMs is { } ms ? MathF.Max(0f, ms / 1000f) : 10f;
                if (sec > sprintBuffSec)
                    sprintBuffSec = sec;
            }
            else if (id is ArmsLengthStatusId or SurecastStatusId or InnerStrengthStatusId
                or DiamondbackStatusId or LostManawallStatusId)
            {
                antiKb = true;
                var sec = status.RemainingMs is { } ms ? MathF.Max(0f, ms / 1000f) : 10f;
                if (sec > antiKbMaxSec)
                    antiKbMaxSec = sec;
            }
            else if (id == WellFedStatusId)
            {
                hasFood = true;
                var sec = status.RemainingMs is { } ms ? MathF.Max(0f, ms / 1000f) : 1800f;
                if (sec > foodRemSec)
                    foodRemSec = sec;
            }
            else if (id == SpiritbondPotionStatusId)
            {
                hasSpiritbond = true;
            }
            else if (id is CompanyExpStatusId or SquadronExpStatusId)
            {
                hasCompanyExp = true;
            }
        }

        hasAntiKbImmunity = antiKb;
        antiKbRemainingSec = antiKbMaxSec;
        sprintBuffRemainingSec = sprintBuffSec;
        consumables = new ConsumableBuffSnapshot(hasFood, foodRemSec, hasSpiritbond, hasCompanyExp);
    }

    private WalkableDomain ResolveWalkableDomain(in CombatFrame frame, Vector2 playerXZ, bool encounterHostActive)
    {
        if (encounterHostActive && _encounterHost!.Sink.HasArenaBounds && !_encounterHost.Sink.ArenaBounds.IsUnbounded)
            return WalkableDomain.FromArena(_encounterHost.Sink.ArenaBounds);

        if (!_activeFlowArenaBounds.IsUnbounded)
            return WalkableDomain.FromArena(_activeFlowArenaBounds);

        // 若单局流程未显式推送场地边界，但在 Boss 战中且当前副本清单包含匹配 BossArena，则自动采用该边界。
        if (frame.Encounter.InBossBattle == true && _boundManifest is { Checkpoints.Count: > 0 } manifest)
        {
            for (var i = 0; i < manifest.Checkpoints.Count; i++)
            {
                var cp = manifest.Checkpoints[i];
                if (cp.Kind != DungeonCheckpointKind.BossArena || cp.ArenaBounds is null)
                    continue;

                var candidate = cp.ArenaBounds.ToArenaBounds();
                if (!candidate.IsUnbounded && candidate.ContainsPlayer(playerXZ, extraMargin: -4f))
                    return WalkableDomain.FromArena(candidate);
            }
        }

        if (_corridorPatch.HasAnchor)
            return WalkableDomain.FromCorridor(_corridorPatch);

        return WalkableDomain.FromArena(ArenaBounds.CreateUnbounded());
    }

    private GoalSpec BuildGoalSpec(
        in PartyModeProfile profile,
        in SolverConfig solverConfig,
        Vector2? npcOraclePos,
        bool encounterHostActive,
        ulong selfEntityId)
    {
        if (encounterHostActive && _encounterHost!.Sink.HasGoal)
            return _encounterHost.Sink.BestGoal;

        if (_lastSlotAssignmentCount > 0 && selfEntityId != 0UL)
        {
            for (var i = 0; i < _lastSlotAssignmentCount; i++)
            {
                if (_latestSlotAssignments[i].EntityId == selfEntityId)
                    return GoalSpec.CreateSoakDisk(_latestSlotAssignments[i].AssignedAnchorXZ, 1.5f, soakWeight: 12.0f);
            }
        }

        if (profile.EnableNpcOracleGoal && npcOraclePos is { } npcPos)
        {
            var weight = _activeFlowNpcOracleWeight > 0f ? _activeFlowNpcOracleWeight : profile.NpcOracleWeight;
            if (weight > 0f)
            {
                var oracle = GoalSpec.CreateNpcOracleGoal(npcPos, weight);
                return profile.GateGoal(in oracle);
            }
        }

        return GoalSpec.None(solverConfig.SoftMarginYalms);
    }

    private static float? FindEarliestKnockbackSec(ReadOnlySpan<HazardPrimitive> hazards, float nowSec)
    {
        var earliest = float.PositiveInfinity;
        for (var i = 0; i < hazards.Length; i++)
        {
            ref readonly var h = ref hazards[i];
            if (h.Kind != HazardKind.KnockbackPreImage || h.EndSec <= nowSec)
                continue;

            var rem = MathF.Max(0f, h.StartSec - nowSec);
            if (rem < earliest)
                earliest = rem;
        }

        return float.IsFinite(earliest) ? earliest : null;
    }

    private bool EvaluatePositionSafeProbe(Vector3 destination)
    {
        var pt = new Vector2(destination.X, destination.Z);
        if (!_lastActiveDomain.ContainsWalkable(pt, _lastNowSec))
            return false;

        var hazards = _resolvedHazards.AsSpan(0, _lastResolvedHazardCount);
        for (var i = 0; i < hazards.Length; i++)
        {
            ref readonly var h = ref hazards[i];
            if (h.EndSec <= _lastNowSec || h.DangerWeight <= 0f)
                continue;

            var snap = h.IsMovingOrRotating ? h.AtTime(_lastNowSec) : h;
            if (snap.SignedDistance(pt) < _lastSafetyMarginYalms)
                return false;
        }

        return true;
    }

    private bool EvaluateDashSafeProbe(Vector3 from, Vector3 to)
    {
        if (!EvaluatePositionSafeProbe(to))
            return false;

        var mid = (from + to) * 0.5f;
        return EvaluatePositionSafeProbe(mid);
    }

    private PartyPosition ResolveSelfPartyPosition(in CombatFrame frame)
    {
        if (_lastPartyRoster.SelfPosition != PartyPosition.None)
            return _lastPartyRoster.SelfPosition;
        if (frame.Player.PartyPosition != PartyPosition.None)
            return frame.Player.PartyPosition;
        return _boundCombatRoutine?.PartyPosition ?? PartyPosition.None;
    }

    private void EmitSlotAssignmentEdgeLogs(ulong selfEntityId)
    {
        if (!CombatLog.IsActive)
            return;

        if (_lastSlotAssignmentCount <= 0 || selfEntityId == 0UL || _choreographyGraph.SlotRuleCount <= 0)
        {
            _lastLoggedSlotRuleId = 0u;
            _lastLoggedPlayerSlot = -1;
            return;
        }

        var ruleId = _choreographyGraph.SlotRules[0].RuleId;
        var assignedSlot = -1;
        var assignedPos = PartyPosition.None;
        ulong partyMaskBits = 0UL;

        for (var i = 0; i < _lastSlotAssignmentCount; i++)
        {
            ref readonly var a = ref _latestSlotAssignments[i];
            var slotIdx = (int)a.AssignedSlot;
            if (slotIdx > 0 && slotIdx < 64)
                partyMaskBits |= 1UL << (slotIdx - 1);
            if (a.EntityId == selfEntityId)
            {
                assignedSlot = slotIdx;
                assignedPos = a.AssignedSlot;
            }
        }

        if (assignedSlot < 0)
            return;

        if (_lastLoggedSlotRuleId != ruleId || _lastLoggedPlayerSlot < 0)
        {
            _lastLoggedSlotRuleId = ruleId;
            _lastLoggedPlayerSlot = assignedSlot;
            CombatLog.TrustSlotAssign(
                mechanicKey: string.Create(CultureInfo.InvariantCulture, $"rule_{ruleId}"),
                playerSlot: assignedSlot,
                roleOrSpot: assignedPos != PartyPosition.None ? assignedPos.ToString() : null,
                partyMaskBits: partyMaskBits,
                reason: "csp_assign",
                src: nameof(TrustCombatCoordinator));
        }
        else if (_lastLoggedPlayerSlot != assignedSlot)
        {
            var oldSlot = _lastLoggedPlayerSlot;
            _lastLoggedPlayerSlot = assignedSlot;
            CombatLog.TrustSlotRebind(
                mechanicKey: string.Create(CultureInfo.InvariantCulture, $"rule_{ruleId}"),
                oldSlot: oldSlot,
                newSlot: assignedSlot,
                reason: "dynamic_rebind",
                roleOrSpot: assignedPos != PartyPosition.None ? assignedPos.ToString() : null,
                src: nameof(TrustCombatCoordinator));
        }
    }

    private void EmitGuardAndMovePlanEdgeLogs(
        Vector2 playerXZ,
        in SolverResult result,
        in RealtimeGuardDecision guardDecision)
    {
        if (!CombatLog.IsActive)
            return;

        if (guardDecision.GuardFallbackActive && !_lastLoggedGuardFallback)
        {
            _lastLoggedGuardFallback = true;
            CombatLog.TrustGuardFallback(
                reason: guardDecision.Reason.ToString(),
                elapsedMs: guardDecision.ElapsedMicroseconds * 0.001,
                budgetMs: 0.15,
                consecutiveBreaches: 1,
                fallbackLevel: "L0",
                src: nameof(SyncRealtimeGuard));
        }
        else if (!guardDecision.GuardFallbackActive)
        {
            _lastLoggedGuardFallback = false;
        }

        if (result.NeedsMove)
        {
            var movedSignificantly = !_lastLoggedMoveActive
                || _lastLoggedMoveTier != result.Tier
                || Vector2.DistanceSquared(result.TargetPoint, _lastLoggedMoveTargetXZ) > 1.0f;
            if (movedSignificantly)
            {
                _lastLoggedMoveActive = true;
                _lastLoggedMoveTargetXZ = result.TargetPoint;
                _lastLoggedMoveTier = result.Tier;
                var dist = Vector2.Distance(playerXZ, result.TargetPoint);
                var urgency = float.IsFinite(result.TimeUntilMandatoryMoveSec) && result.TimeUntilMandatoryMoveSec > 0.05f
                    ? Math.Clamp(1.0 / result.TimeUntilMandatoryMoveSec, 0.0, 10.0)
                    : (result.MustInterruptCast ? 10.0 : 1.0);
                CombatLog.TrustMovePlan(
                    planKind: result.Tier.ToString(),
                    targetX: result.TargetPoint.X,
                    targetZ: result.TargetPoint.Y,
                    distanceYalms: dist,
                    urgency: urgency,
                    reason: _encounterHost?.ActiveModuleKey,
                    src: nameof(TrustCombatCoordinator));
            }
        }
        else
        {
            _lastLoggedMoveActive = false;
        }
    }

    private void CaptureUnplannedHits(
        in CombatFrame frame,
        Vector2 playerXZ,
        int activeHazardCount,
        in SolverResult result,
        string? timelinePhaseId)
    {
        // 非活跃战斗日志或当前已处于无解保底态（Unavoidable）时严格 0 B 堆分配短路。
        if (!CombatLog.IsActive || result.Tier == SolveTier.Unavoidable)
            return;

        var events = frame.Events.Events.Span;
        if (events.Length == 0)
            return;

        var selfId = frame.Player.ObjectId;
        var entities = frame.Entities.Span;
        var party = frame.Party.Span;

        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.Kind != CombatEventKind.ActionEffect
                || !ev.TargetsLocalPlayer
                || ev.ActionId == 0u
                || IsStandardAutoAttack(ev.ActionId))
            {
                continue;
            }

            if (ev.ActorObjectId == 0UL || ev.ActorObjectId == selfId)
                continue;

            if (ev.SourceSequence != 0UL
                && ev.SourceSequence == _lastUnplannedHitSequence
                && ev.ActionId == _lastUnplannedHitActionId)
            {
                continue;
            }

            if (!TryResolveHostileCaster(ev.ActorObjectId, entities, party, out var casterDataId))
                continue;

            _lastUnplannedHitSequence = ev.SourceSequence;
            _lastUnplannedHitActionId = ev.ActionId;

            var activePhase = !string.IsNullOrEmpty(_encounterHost?.ActivePhaseId)
                ? _encounterHost.ActivePhaseId
                : (!string.IsNullOrEmpty(timelinePhaseId) ? timelinePhaseId : "none");
            var mechanicHint = string.Create(
                CultureInfo.InvariantCulture,
                $"hazards={activeHazardCount},tier={result.Tier},phase={activePhase}");

            CombatLog.TrustHitUnplanned(
                actionId: ev.ActionId,
                actionName: null,
                sourceEntityId: ev.ActorObjectId,
                sourceDataId: casterDataId,
                damage: ev.AuxiliaryValue,
                mechanicHint: mechanicHint,
                playerX: playerXZ.X,
                playerZ: playerXZ.Y,
                src: nameof(TrustCombatCoordinator));
        }
    }

    private static bool IsStandardAutoAttack(uint actionId) =>
        actionId is 7u or 8u or 870u or 871u or 872u;

    private static bool TryResolveHostileCaster(
        ulong casterObjectId,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        out uint casterDataId)
    {
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var e = ref entities[i];
            if (e.ObjectId != casterObjectId)
                continue;

            if (e.Category != CombatEntityCategory.Hostile || e.IsHostile == false)
            {
                casterDataId = 0u;
                return false;
            }

            casterDataId = e.DataId;
            return true;
        }

        for (var i = 0; i < party.Length; i++)
        {
            if (party[i].ObjectId == casterObjectId)
            {
                casterDataId = 0u;
                return false;
            }
        }

        // 未出现在可见 Entities 且非队友的敌方辅助实体（如环境/Boss Helper）仍允许抓拍。
        casterDataId = 0u;
        return true;
    }
}
