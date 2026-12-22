using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Controls;

namespace AEAssist4.Trust;

/// <summary>
/// 战内 Priority 5 同步帧协调器：
/// 同时实现 <see cref="ITrustCombatFrameConsumer"/> 与 <see cref="ITrustRadarStateSource"/>（经 DI 转发为同一单例实例）。
/// 在 <c>CombatRoutineService.RunFrame</c> 发布当帧 <see cref="CombatFrame"/> 后同步执行：
/// 空闲采样抑制 → 小队模式判定（<c>NpcTrustMode</c> vs <c>HumanPartyMode</c>）→ <see cref="AutoHazardSensor"/> →
/// <see cref="CooperativeHazardResolver"/> → <see cref="HybridAvoidanceSolver"/> →
/// 推送 <see cref="TrustWorldHintsChannel"/> → 仅雷达开启时零分配填充 <see cref="RadarSnapshotDoubleBuffer"/> →
/// 缓存最新 <see cref="MicroMovementRequest"/> 供 Priority 10 的 <see cref="TrustFrameUpdater"/> 驱动 <see cref="MovementArbiter"/> 消费。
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

    private readonly SolverWorkspace _workspace = new();
    private readonly HazardPrimitive[] _rawHazards = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly HazardPrimitive[] _resolvedHazards = new HazardPrimitive[SolverWorkspace.MaxHazards];
    private readonly CooperativeHazardVisual[] _coopVisuals = new CooperativeHazardVisual[SolverWorkspace.MaxHazards];
    private readonly AllySnapshot[] _alliesScratch = new AllySnapshot[RadarRenderSnapshot.MaxAllies];
    private readonly Vector2[] _fallbackEntitiesScratch = new Vector2[FallbackEntityCapacity];
    private readonly Func<Vector3, bool> _positionSafeProbe;
    private readonly Func<Vector3, Vector3, bool> _dashSafeProbe;

    private ArenaBounds _activeFlowArenaBounds = ArenaBounds.CreateUnbounded();
    private DungeonManifest? _activeFlowManifest;
    private DungeonManifest? _boundManifest;
    private uint _lastTerritoryId;

    private WalkableDomain _lastActiveDomain = WalkableDomain.FromArena(ArenaBounds.CreateUnbounded());
    private float _lastNowSec;
    private float _lastSafetyMarginYalms = 0.25f;
    private int _lastRawHazardCount;
    private int _lastResolvedHazardCount;
    private int _lastFallbackEntityCount;
    private bool _lastHasActiveHazards;
    private bool _lastHasNearbyHostiles;
    private float _lastMaxPartySpreadYalms;
    private ConsumableBuffSnapshot _lastConsumables;
    private PartyPlayMode _lastPartyMode = PartyPlayMode.HumanPartyMode;
    private SolverResult _lastSolverResult;
    private CooperativeResolveOutput _lastCoopOutput;
    private MicroMovementRequest _latestMicroRequest = MicroMovementRequest.None;
    private bool _pendingSprintRequest;
    private RadarPositionalSector _desiredPositional = RadarPositionalSector.None;
    private long _processedFrameCount;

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
        IComputeClock? computeClock = null)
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

    /// <summary>当前期望近战身位扇区（由 <see cref="TrustFrameUpdater"/> 从调度服务同步，避免 DI 环依赖）。</summary>
    public RadarPositionalSector DesiredPositional
    {
        get => _desiredPositional;
        set => _desiredPositional = value;
    }

    /// <summary>由 <see cref="TrustFrameUpdater"/> 同步当前单局流程的 Boss 场地边界与副本清单。</summary>
    public void SetActiveFlowContext(in ArenaBounds activeArenaBounds, DungeonManifest? activeManifest)
    {
        _activeFlowArenaBounds = activeArenaBounds;
        _activeFlowManifest = activeManifest;

        if (activeManifest is not null && !ReferenceEquals(_boundManifest, activeManifest))
        {
            _boundManifest = activeManifest;
            _hazardSensor.BindManifest(activeManifest);
        }
    }

    /// <summary>读取并消费一次求解器发出的冲刺请求标记。</summary>
    public bool ConsumeSprintRequest()
    {
        if (!_pendingSprintRequest)
            return false;

        _pendingSprintRequest = false;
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
            ResetRuntimeOutputs(clearRadar: true);
            return;
        }

        // 2. 切图或切换副本清单时重置瞬态事件与运动学缓存。
        SyncTerritoryAndManifest(frame.Header.TerritoryId);

        var nowSec = frame.Header.SampledAtMs / 1000f;
        var playerPos3D = frame.Player.PositionYalms ?? Vector3.Zero;
        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var playerFacing = frame.Player.FacingRadians ?? 0f;
        var moveSpeed = ResolveMoveSpeed();

        // 3. 零分配提取小队队友、主目标 Boss、周边实体统计与玩家 Buff 快照。
        var allyCount = CopyAllies(in frame, playerXZ, out var maxPartySpread, out var npcOraclePos);
        var bossEntry = FindPrimaryBoss(in frame, playerXZ, out var hasNearbyHostiles, out var fallbackCount);
        ReadPlayerStatusFacts(in frame, out var hasAntiKb, out var antiKbRemSec, out var consumables);

        _lastHasNearbyHostiles = hasNearbyHostiles;
        _lastMaxPartySpreadYalms = maxPartySpread;
        _lastConsumables = consumables;
        _lastFallbackEntityCount = fallbackCount;

        // 4. 自动判定小队运行模式（NpcTrustMode vs HumanPartyMode）并叠加密钥/SRD 参数。
        var isHighEnd = frame.Encounter.IsHighEndDuty == true;
        var baseProfile = PartyModeProfile.Resolve(isHighEnd, _alliesScratch.AsSpan(0, allyCount));
        var profile = trust.Coop.ApplyToProfile(in baseProfile);
        _lastPartyMode = profile.Mode;

        // 5. 更新 8 人小队队友运动学追踪器（用于计算 ClearingRate 与反向逼近修正）。
        var bossOrigin = bossEntry.HasBoss ? bossEntry.Position : playerXZ;
        _kinematicsTracker.Update(_alliesScratch.AsSpan(0, allyCount), bossOrigin, nowSec);

        // 6. 采集本帧全部危险原语（Lumina 读条几何 + 黑白名单 + 覆写规则 + OnlineDataCenter + 事件）。
        var entryMode = ResolveActiveEntryMode(trust);
        var rawCount = _hazardSensor.SenseHazards(
            in frame,
            _rawHazards,
            nowSec,
            profile.Mode,
            entryMode,
            _onlineData?.AoeActions);
        _lastRawHazardCount = rawCount;

        // 7. 协同三态状态机裁决（TrustOwner / AlertPrepare / FallbackEvade）。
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
        _lastHasActiveHazards = coopOut.ResolvedHazardCount > 0;
        _lastNowSec = nowSec;
        _lastSafetyMarginYalms = solverConfig.SafetyMarginYalms;

        // 8. 确定可行走域（Boss 场地优先，其次走廊滚动可行走位图）与软目标规约。
        var domain = ResolveWalkableDomain(in frame, playerXZ);
        _lastActiveDomain = domain;

        var goal = BuildGoalSpec(in profile, in solverConfig, npcOraclePos);

        // 9. 运行 L0/L1-SIPP/L2 混合几何避险求解器。
        var isCasting = frame.Player.IsCasting == true;
        var remCastSec = frame.Player.CastRemainingMs is { } castRemMs && castRemMs > 0
            ? castRemMs / 1000f
            : 0f;
        var solverPlayer = new SolverPlayerState
        {
            Position = playerXZ,
            MoveSpeedYalmsPerSec = moveSpeed,
            IsCasting = isCasting,
            RemainingCastSec = remCastSec,
            SlidecastWindowActive = isCasting && remCastSec <= SlidecastWindowSec,
            HasObservedAntiKnockbackImmunity = hasAntiKb,
            AntiKnockbackImmunityRemainingSec = antiKbRemSec
        };

        var result = _solver.Solve(
            _workspace,
            in domain,
            _resolvedHazards.AsSpan(0, coopOut.ResolvedHazardCount),
            in goal,
            in solverPlayer,
            nowSec,
            in solverConfig,
            _computeClock);
        _lastSolverResult = result;
        _processedFrameCount++;

        // 10. Trust 主通道激活时推送 WorldHintsChannel（零侵入喂给 23 职业 ACR）并缓存微观移动请求；
        //     仅开独立雷达时停用提示槽与移动指令，不干扰既有 BMR 或手动操作。
        if (trustEnabled)
        {
            var nextKnockbackSec = FindEarliestKnockbackSec(_resolvedHazards.AsSpan(0, coopOut.ResolvedHazardCount), nowSec);
            var hintsContext = new TrustSolverHintsContext
            {
                SampledAtMs = frame.Header.SampledAtMs,
                IsMovingToSafety = result.NeedsMove,
                NextKnockbackInSec = nextKnockbackSec,
                KnockbackLeadMs = _configuration.CombatRoutine.EffectiveBossModKnockbackLeadMs,
                RaidwideLeadMs = _configuration.CombatRoutine.EffectiveBossModRaidwideLeadMs,
                TankBusterLeadMs = _configuration.CombatRoutine.EffectiveBossModTankbusterLeadMs,
                HasActiveModule = true
            };

            _hintsChannel.PublishFromSolver(in result, in hintsContext);
            _hintsChannel.SetGeometrySafetyProbes(_positionSafeProbe, _dashSafeProbe);

            _latestMicroRequest = MicroMovementRequest.FromSolverResult(
                in result,
                playerPos3D.Y,
                hasActiveHazard: coopOut.ResolvedHazardCount > 0);
            if (result.WantSprint)
                _pendingSprintRequest = true;
        }
        else
        {
            _hintsChannel.Deactivate();
            _latestMicroRequest = MicroMovementRequest.None;
            _pendingSprintRequest = false;
        }

        // 11. 仅当 2D 战术雷达开启时零分配填充双缓冲快照。
        if (radarEnabled)
        {
            var slot = _radarBuffer.BeginWrite();
            slot.SetTiming(frame.Header.SampledAtMs, nowSec);
            slot.SetWalkableDomain(in domain);
            slot.SetSelf(playerXZ, playerPos3D.Y, playerFacing, cameraAzimuthRadians: 0f);
            slot.SetBoss(in bossEntry);
            slot.CopyHazards(_rawHazards.AsSpan(0, rawCount), nowSec, _coopVisuals.AsSpan(0, coopOut.VisualCount));
            slot.CopyAllies(_alliesScratch.AsSpan(0, allyCount), _coopVisuals.AsSpan(0, coopOut.VisualCount));
            slot.SetPlanFromSolver(
                in result,
                _workspace.RefinedWaypoints,
                playerPos3D.Y,
                _desiredPositional,
                isUrgentEvade: coopOut.AnyFallbackEvade,
                overrideSlidecastDir: coopOut.AnyAlertPrepare ? coopOut.PreferredSlidecastDir : null);
            slot.SetStatsFromSolver(in result, profile.Mode);
            _radarBuffer.CommitWrite();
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
        ResetRuntimeOutputs(clearRadar: true);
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
        _pendingSprintRequest = false;

        if (clearRadar && _radarBuffer.HasSnapshot)
            _radarBuffer.Reset();
    }

    private void SyncTerritoryAndManifest(uint territoryId)
    {
        if (territoryId != _lastTerritoryId)
        {
            _lastTerritoryId = territoryId;
            _hazardSensor.ResetTransientEvents();
            _kinematicsTracker.Reset();
            _coopResolver.Reset();

            DungeonManifest? resolved = _activeFlowManifest;
            if (resolved is null && territoryId != 0 && _catalog.TryGetByTerritory(territoryId, out var fromCatalog))
                resolved = fromCatalog;

            _boundManifest = resolved;
            _hazardSensor.BindManifest(resolved);
            return;
        }

        if (_activeFlowManifest is not null && !ReferenceEquals(_boundManifest, _activeFlowManifest))
        {
            _boundManifest = _activeFlowManifest;
            _hazardSensor.BindManifest(_activeFlowManifest);
        }
    }

    private float ResolveMoveSpeed()
    {
        var speed = _movement?.GetMovementSpeed();
        return speed is { } s && float.IsFinite(s) && s > 0.1f
            ? s
            : DefaultPlayerMoveSpeedYalmsPerSec;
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
        out Vector2? npcOraclePos)
    {
        var selfId = frame.Player.ObjectId;
        var party = frame.Party.Span;
        var count = 0;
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

            if (!isDead && member.PositionYalms.HasValue)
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

        maxPartySpread = spreadMax;
        npcOraclePos = bestNpcPos;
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
        out ConsumableBuffSnapshot consumables)
    {
        var playerId = frame.Player.ObjectId;
        var statuses = frame.Statuses.Span;

        var antiKb = false;
        var antiKbMaxSec = 0f;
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
            if (id is ArmsLengthStatusId or SurecastStatusId or InnerStrengthStatusId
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
        consumables = new ConsumableBuffSnapshot(hasFood, foodRemSec, hasSpiritbond, hasCompanyExp);
    }

    private WalkableDomain ResolveWalkableDomain(in CombatFrame frame, Vector2 playerXZ)
    {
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

    private static GoalSpec BuildGoalSpec(
        in PartyModeProfile profile,
        in SolverConfig solverConfig,
        Vector2? npcOraclePos)
    {
        if (profile.EnableNpcOracleGoal && profile.NpcOracleWeight > 0f && npcOraclePos is { } npcPos)
        {
            var oracle = GoalSpec.CreateNpcOracleGoal(npcPos, profile.NpcOracleWeight);
            return profile.GateGoal(in oracle);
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
}
