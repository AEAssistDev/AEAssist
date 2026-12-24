using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;

namespace AEAssist4.Mechanics;

/// <summary>Execution mode used to produce the latest <see cref="SolverResult"/>.</summary>
public enum MechanicsSolveMode : byte
{
    /// <summary>Solver has not run yet or is released.</summary>
    Idle = 0,
    /// <summary>Synchronous single-frame solve (<c>AsyncSolverEnabled == false</c>).</summary>
    SyncDirect = 1,
    /// <summary>Consumed a committed trajectory from <see cref="AsyncTacticalComputeHost"/>.</summary>
    AsyncCommitted = 2,
    /// <summary>Async thread is running, but fell back to synchronous solve for bootstrap or guard breach.</summary>
    AsyncBootstrapFallback = 3
}

/// <summary>Read-only diagnostic snapshot of <see cref="MechanicsSolveDispatcher"/>.</summary>
public readonly record struct SolveDispatchStats(
    bool IsWorkspaceAllocated,
    bool IsAsyncThreadRunning,
    MechanicsSolveMode SolveMode,
    ulong Epoch,
    long LatestGeneration,
    long CompletedSolveCount,
    long PreemptedSolveCount,
    long FailedSolveCount,
    bool IsP0InFlight,
    long LastSolveDurationUs,
    float EstimatedSolveLatencyMs,
    RealtimeGuardReason LastGuardReason,
    int GuardFallbackCount,
    SolverResult LastResult);

/// <summary>
/// Manages lazy initialization and shutdown of the tactical solver workspace,
/// <see cref="HybridAvoidanceSolver"/>, <see cref="SyncRealtimeGuard"/>, and optional
/// background <see cref="AsyncTacticalComputeHost"/> thread.
/// Zero background threads and zero large workspace allocations exist while disabled.
/// </summary>
public sealed class MechanicsSolveDispatcher : IDisposable
{
    private readonly Configuration _configuration;
    private readonly IComputeClock _computeClock;
    private readonly Vector2[] _lastWaypoints = new Vector2[SolverWorkspace.MaxWaypoints];
    private readonly Vector2[] _lastCorridorCenters = new Vector2[CommittedTrajectoryPlan.MaxCorridorCenters];
    private readonly TrajectorySegment[] _lastSegments = new TrajectorySegment[CommittedTrajectoryPlan.MaxSegments];

    private SyncRealtimeGuard? _guard;
    private TacticalPipelineKernel? _syncKernel;
    private TacticalInputSlot? _syncInputSlot;
    private CommittedTrajectoryPlan? _syncPlan;
    private TacticalPipelineKernel? _kernel;
    private AsyncTacticalComputeHost? _asyncHost;
    private ulong _lastEdgeHash;
    private bool _wasInGuardFallback;
    private int _guardFallbackCount;
    private int _lastWaypointCount;
    private int _lastCorridorCenterCount;
    private int _lastSegmentCount;
    private long _lastSolveDurationUs;
    private bool _disposed;

    /// <summary>Constructs the lazy solve dispatcher.</summary>
    public MechanicsSolveDispatcher(Configuration configuration, IComputeClock computeClock)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _computeClock = computeClock ?? throw new ArgumentNullException(nameof(computeClock));
    }

    /// <summary>Whether the background tactical compute thread is currently running.</summary>
    public bool IsAsyncThreadRunning => _asyncHost?.IsRunning == true;

    /// <summary>Whether the solver workspace has been lazily allocated.</summary>
    public bool IsWorkspaceAllocated => _syncKernel is not null;

    /// <summary>Execution mode of the most recent solve.</summary>
    public MechanicsSolveMode LastSolveMode { get; private set; } = MechanicsSolveMode.Idle;

    /// <summary>Most recent realtime guard decision reason.</summary>
    public RealtimeGuardReason LastGuardReason { get; private set; } = RealtimeGuardReason.IdleSafe;

    /// <summary>Most recent realtime guard decision snapshot.</summary>
    public RealtimeGuardDecision LastGuardDecision { get; private set; }

    /// <summary>Most recent solver output.</summary>
    public SolverResult LastResult { get; private set; }

    /// <summary>Total realtime guard fallback events recorded since startup or reset.</summary>
    public int GuardFallbackCount => _guardFallbackCount;

    /// <summary>Refined waypoints produced on the last solve (zero allocation).</summary>
    public ReadOnlySpan<Vector2> LastWaypoints => _lastWaypoints.AsSpan(0, _lastWaypointCount);

    /// <summary>L1 SIPP corridor cell centers captured on the last solve (zero allocation).</summary>
    public ReadOnlySpan<Vector2> LastCorridorCenters => _lastCorridorCenters.AsSpan(0, _lastCorridorCenterCount);

    /// <summary>最近一次求解产出的完整时间参数化轨迹段（含 Stage 0 与后续虚线前瞻，零堆分配）。</summary>
    public ReadOnlySpan<TrajectorySegment> LastSegments => _lastSegments.AsSpan(0, _lastSegmentCount);

    /// <summary>最近一次求解产出的轨迹段数量。</summary>
    public int LastSegmentCount => _lastSegmentCount;

    /// <summary>最近一次求解的 Stage 0 是否包含活跃非平面过渡动作。</summary>
    public bool LastHasActiveTransitionAction { get; private set; }

    /// <summary>最近一次求解的 Stage 0 首个非平面过渡动作段。</summary>
    public TrajectorySegment LastActiveTransitionSegment { get; private set; }

    /// <summary>Returns a lightweight read-only diagnostic snapshot.</summary>
    public SolveDispatchStats GetStats() => new(
        IsWorkspaceAllocated: _syncKernel is not null,
        IsAsyncThreadRunning: _asyncHost?.IsRunning == true,
        SolveMode: LastSolveMode,
        Epoch: _asyncHost?.CurrentEpoch ?? 0UL,
        LatestGeneration: _asyncHost?.LatestGeneration ?? 0L,
        CompletedSolveCount: _asyncHost?.CompletedSolveCount ?? 0L,
        PreemptedSolveCount: _asyncHost?.PreemptedSolveCount ?? 0L,
        FailedSolveCount: _asyncHost?.FailedSolveCount ?? 0L,
        IsP0InFlight: _asyncHost?.IsP0InFlight == true,
        LastSolveDurationUs: _lastSolveDurationUs,
        EstimatedSolveLatencyMs: _asyncHost?.EstimatedSolveLatencyMs ?? 0f,
        LastGuardReason: LastGuardReason,
        GuardFallbackCount: _guardFallbackCount,
        LastResult: LastResult);

    /// <summary>Ensures solver primitives are allocated and starts the background thread only if enabled.</summary>
    public void EnsureStarted()
    {
        if (_disposed)
            return;

        _guard ??= new SyncRealtimeGuard();
        _syncKernel ??= new TacticalPipelineKernel(_computeClock);
        _syncInputSlot ??= new TacticalInputSlot();
        _syncPlan ??= new CommittedTrajectoryPlan();

        if (_configuration.Mechanics.AsyncSolverEnabled)
        {
            _kernel ??= new TacticalPipelineKernel(_computeClock);
            _asyncHost ??= new AsyncTacticalComputeHost(_kernel, _computeClock);
            _asyncHost.Start();
        }
        else if (_asyncHost is { IsRunning: true })
        {
            _asyncHost.Stop();
        }
    }

    /// <summary>Executes single-frame avoidance solving (zero allocation after lazy initialization).</summary>
    public SolverResult SolveFrame(
        in WalkableDomain domain,
        ReadOnlySpan<HazardPrimitive> hazards,
        in GoalSpec goal,
        in SolverPlayerState player,
        float nowSec)
    {
        var unbounded = ArenaBounds.CreateUnbounded();
        return SolveFrame(
            in domain,
            in unbounded,
            hazards,
            in goal,
            in player,
            nowSec,
            sampledAtMs: (long)(nowSec * 1000f),
            selfVelocityXZ: Vector2.Zero,
            selfFacingRad: 0f,
            allies: ReadOnlySpan<TacticalAllyPose>.Empty,
            playerInDangerHint: false);
    }

    /// <summary>
    /// Executes single-frame avoidance solving using the configured sync or async tactical pipeline.
    /// In async mode, submits to <see cref="AsyncTacticalComputeHost"/>, evaluates <see cref="SyncRealtimeGuard"/>,
    /// and falls back cleanly to synchronous solving on bootstrap or guard breach.
    /// </summary>
    public SolverResult SolveFrame(
        in WalkableDomain domain,
        in ArenaBounds arena,
        ReadOnlySpan<HazardPrimitive> hazards,
        in GoalSpec goal,
        in SolverPlayerState player,
        float nowSec,
        long sampledAtMs,
        Vector2 selfVelocityXZ,
        float selfFacingRad,
        ReadOnlySpan<TacticalAllyPose> allies,
        bool playerInDangerHint,
        bool turretModeEnabled = false,
        ReadOnlySpan<BranchSafeRegion> branchRegions = default,
        byte activeBranchMask = 0,
        byte resolvedBranchId = 0,
        TimelineTurretHoldMode holdPolicyMode = TimelineTurretHoldMode.Default,
        ReadOnlySpan<ForbiddenFacingArc> forbiddenArcs = default,
        float goalDeadlineSec = float.PositiveInfinity,
        ReadOnlySpan<HazardPrimitive> futureHazards = default,
        ReadOnlySpan<Vector2> nextStageSlotAnchors = default,
        ReadOnlySpan<float> nextStageSlotDeadlines = default,
        ReadOnlySpan<PlatformIslandSpec> platformIslands = default,
        ReadOnlySpan<AffordanceSpec> affordances = default)
    {
        EnsureStarted();
        var config = _configuration.Mechanics.Coop.ToSolverConfig();
        if (turretModeEnabled)
            config = config with { TurretModeEnabled = true, SlidecastWindowSec = 0.45f, MaxRatchetSteps = 4, HoldPolicyMode = holdPolicyMode };

        if (!_configuration.Mechanics.AsyncSolverEnabled || _asyncHost is null)
        {
            LastGuardDecision = default;
            return SolveSync(
                in domain,
                in arena,
                hazards,
                in goal,
                in player,
                nowSec,
                sampledAtMs,
                selfVelocityXZ,
                selfFacingRad,
                allies,
                in config,
                MechanicsSolveMode.SyncDirect,
                branchRegions,
                activeBranchMask,
                resolvedBranchId,
                forbiddenArcs,
                goalDeadlineSec,
                futureHazards,
                nextStageSlotAnchors,
                nextStageSlotDeadlines,
                platformIslands,
                affordances);
        }

        // Fast safe-idle path when there are no hazards, no future lookahead inputs, no active goal, no forbidden arcs, no unresolved stochastic branch, and no multi-island/affordance/state requirement.
        // 走廊（无界场地）下不以 1.5y 粗格中心的 CorridorPatch 探针破坏安全空转判定，避免贴墙/拐角时不断触发异步求解并抢占寻路。
        var playerWithinArena = domain.Arena.IsUnbounded || domain.Arena.ContainsPlayer(player.Position);
        if (hazards.IsEmpty
            && futureHazards.IsEmpty
            && nextStageSlotAnchors.IsEmpty
            && goal.Kind == GoalKind.None
            && !goal.HasIslandOrStateRequirement
            && affordances.IsEmpty
            && platformIslands.Length <= 1
            && activeBranchMask == 0
            && forbiddenArcs.IsEmpty
            && playerWithinArena)
        {
            _guard?.Reset();
            _lastEdgeHash = 0UL;
            _wasInGuardFallback = false;
            _lastWaypointCount = 0;
            _lastCorridorCenterCount = 0;
            _lastSegmentCount = 0;
            LastHasActiveTransitionAction = false;
            LastActiveTransitionSegment = default;
            var stay = new SolverResult
            {
                NeedsMove = false,
                PlanNeedsMove = false,
                MovePermittedNow = false,
                Regime = CasterMovementRegime.TurretHold,
                SlackToDeadlineSec = float.PositiveInfinity,
                EarliestThreatSec = float.PositiveInfinity,
                UrgencyTier = GuideUrgencyTier.None,
                Urgency01 = 0f,
                TargetPoint = player.Position,
                NextWaypoint = player.Position,
                TimeUntilMandatoryMoveSec = float.PositiveInfinity,
                Tier = SolveTier.L0Stay,
                TargetMinHazardSdf = float.PositiveInfinity
            };
            LastSolveMode = MechanicsSolveMode.AsyncCommitted;
            LastGuardReason = RealtimeGuardReason.IdleSafe;
            LastGuardDecision = default;
            LastResult = stay;
            _lastSolveDurationUs = 0L;
            return stay;
        }

        // 1. Submit snapshot into lock-free triple buffer (zero allocation).
        var budget = new LatencyBudgetModel(_configuration.Mechanics.NetworkLatencyCapMs, hasRttSample: true);
        var slot = _asyncHost.BeginSubmit();
        PopulateInputSlot(
            slot,
            in domain,
            in arena,
            hazards,
            in goal,
            in player,
            in config,
            in budget,
            selfVelocityXZ,
            selfFacingRad,
            allies,
            branchRegions,
            activeBranchMask,
            resolvedBranchId,
            forbiddenArcs,
            goalDeadlineSec,
            futureHazards,
            nextStageSlotAnchors,
            nextStageSlotDeadlines,
            platformIslands,
            affordances);

        var edgeHash = slot.ComputePreemptionEdgeHash();
        var priority = (edgeHash != _lastEdgeHash || playerInDangerHint)
            ? ComputeTriggerPriority.P0Critical
            : ComputeTriggerPriority.P2Periodic;
        _lastEdgeHash = edgeHash;
        _asyncHost.CommitSubmit(priority, sampledAtMs, nowSec);

        // 2. Consume latest completed trajectory plan (if any) and run realtime guard.
        var hasFresh = _asyncHost.TryConsumeLatestPlan(out var freshPlan);
        var guardInput = new RealtimeGuardInput
        {
            CurrentEpoch = _asyncHost.CurrentEpoch,
            SampledAtMs = sampledAtMs,
            NowSec = nowSec,
            SelfPositionXZ = player.Position,
            SelfFacingRad = selfFacingRad,
            MoveSpeedYalmsPerSec = slot.MoveSpeedYalmsPerSec,
            IsCasting = player.IsCasting,
            RemainingCastSec = player.RemainingCastSec,
            SlidecastWindowActive = player.SlidecastWindowActive,
            LatencyBudget = budget,
            WalkableDomain = domain,
            Goal = goal,
            TurretModeEnabled = turretModeEnabled,
            SolverConfig = config,
            TraversalState = player.TraversalState,
            SkipReflexSolve = true
        };
        var guardDecision = _guard!.Evaluate(
            in guardInput,
            hazards,
            forbiddenArcs,
            hasFresh ? freshPlan : null);
        LastGuardReason = guardDecision.Reason;
        LastGuardDecision = guardDecision;

        if (guardDecision.GuardFallbackActive)
        {
            if (!_wasInGuardFallback)
            {
                _wasInGuardFallback = true;
                _guardFallbackCount++;
                CombatLog.TrustGuardFallback(
                    guardDecision.Reason.ToString(),
                    _asyncHost.LastSolveDurationMicroseconds / 1000.0,
                    budget.EffectiveRttMs,
                    _guardFallbackCount,
                    fallbackLevel: "sync_bootstrap",
                    src: nameof(MechanicsSolveDispatcher));
            }

            return SolveSync(
                in domain,
                in arena,
                hazards,
                in goal,
                in player,
                nowSec,
                sampledAtMs,
                selfVelocityXZ,
                selfFacingRad,
                allies,
                in config,
                MechanicsSolveMode.AsyncBootstrapFallback,
                branchRegions,
                activeBranchMask,
                resolvedBranchId,
                forbiddenArcs,
                goalDeadlineSec,
                futureHazards,
                nextStageSlotAnchors,
                nextStageSlotDeadlines,
                platformIslands,
                affordances);
        }

        _wasInGuardFallback = false;

        if (guardDecision.Reason == RealtimeGuardReason.TrackingCommittedPlan
            && _guard!.TryGetActivePlan(out var activePlan)
            && activePlan.Epoch == _asyncHost.CurrentEpoch
            && activePlan.IsValid)
        {
            var asyncResult = BuildResultFromPlan(activePlan, in guardDecision, in player, nowSec);
            CopyPlanDiagnostics(activePlan);
            LastSolveMode = MechanicsSolveMode.AsyncCommitted;
            LastResult = asyncResult;
            _lastSolveDurationUs = activePlan.SolveDurationMicroseconds;
            return asyncResult;
        }

        // Bootstrap frame before the first async plan finishes committing.
        return SolveSync(
            in domain,
            in arena,
            hazards,
            in goal,
            in player,
            nowSec,
            sampledAtMs,
            selfVelocityXZ,
            selfFacingRad,
            allies,
            in config,
            MechanicsSolveMode.AsyncBootstrapFallback,
            branchRegions,
            activeBranchMask,
            resolvedBranchId,
            forbiddenArcs,
            goalDeadlineSec,
            futureHazards,
            nextStageSlotAnchors,
            nextStageSlotDeadlines,
            platformIslands,
            affordances);
    }

    /// <summary>Clears the guard circuit-breaker and invalidates any in-flight async epoch (called on wipe/zone change/strategy switch).</summary>
    public void ResetTransientAndInvalidateEpoch()
    {
        _guard?.Reset();
        _asyncHost?.InvalidateEpoch();
        _lastEdgeHash = 0UL;
        _wasInGuardFallback = false;
        _lastWaypointCount = 0;
        _lastCorridorCenterCount = 0;
        _lastSegmentCount = 0;
        LastHasActiveTransitionAction = false;
        LastActiveTransitionSegment = default;
        LastGuardReason = RealtimeGuardReason.IdleSafe;
        LastGuardDecision = default;
    }

    /// <summary>Stops background compute thread and drops allocated solver workspace when disabled.</summary>
    public void StopAndRelease()
    {
        _guard?.Reset();
        if (_asyncHost is not null)
        {
            _asyncHost.Stop();
            _asyncHost.Dispose();
            _asyncHost = null;
        }

        _kernel = null;
        _syncKernel = null;
        _syncInputSlot = null;
        _syncPlan = null;
        _guard = null;
        _lastEdgeHash = 0UL;
        _wasInGuardFallback = false;
        _guardFallbackCount = 0;
        _lastWaypointCount = 0;
        _lastCorridorCenterCount = 0;
        _lastSegmentCount = 0;
        LastHasActiveTransitionAction = false;
        LastActiveTransitionSegment = default;
        _lastSolveDurationUs = 0L;
        LastSolveMode = MechanicsSolveMode.Idle;
        LastGuardReason = RealtimeGuardReason.IdleSafe;
        LastResult = default;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopAndRelease();
    }

    private static void PopulateInputSlot(
        TacticalInputSlot slot,
        in WalkableDomain domain,
        in ArenaBounds arena,
        ReadOnlySpan<HazardPrimitive> hazards,
        in GoalSpec goal,
        in SolverPlayerState player,
        in SolverConfig config,
        in LatencyBudgetModel budget,
        Vector2 selfVelocityXZ,
        float selfFacingRad,
        ReadOnlySpan<TacticalAllyPose> allies,
        ReadOnlySpan<BranchSafeRegion> branchRegions,
        byte activeBranchMask,
        byte resolvedBranchId,
        ReadOnlySpan<ForbiddenFacingArc> forbiddenArcs,
        float goalDeadlineSec,
        ReadOnlySpan<HazardPrimitive> futureHazards,
        ReadOnlySpan<Vector2> nextStageSlotAnchors,
        ReadOnlySpan<float> nextStageSlotDeadlines,
        ReadOnlySpan<PlatformIslandSpec> platformIslands,
        ReadOnlySpan<AffordanceSpec> affordances)
    {
        var hasCorridorPatch = domain.CorridorPatch is { HasAnchor: true };
        slot.ArenaSummary = new TacticalArenaSummary { Arena = arena, HasCorridorPatch = hasCorridorPatch };
        if (hasCorridorPatch)
            slot.CorridorPatch.CopyFrom(domain.CorridorPatch!);
        else
            slot.CorridorPatch.Reset();

        slot.Goal = goal;
        slot.GoalDeadlineSec = goalDeadlineSec;
        slot.SolverConfig = config;
        slot.LatencyBudget = budget;
        slot.SelfPositionXZ = player.Position;
        slot.SelfVelocityXZ = selfVelocityXZ;
        slot.SelfFacingRad = selfFacingRad;
        slot.MoveSpeedYalmsPerSec = player.MoveSpeedYalmsPerSec > 0.1f ? player.MoveSpeedYalmsPerSec : config.DefaultPlayerSpeedYalmsPerSec;
        slot.IsCasting = player.IsCasting;
        slot.RemainingCastSec = player.RemainingCastSec;
        slot.SlidecastWindowActive = player.SlidecastWindowActive;
        slot.HasObservedAntiKnockbackImmunity = player.HasObservedAntiKnockbackImmunity;
        slot.AntiKnockbackImmunityRemainingSec = player.AntiKnockbackImmunityRemainingSec;
        slot.EffectiveGcdSec = player.EffectiveGcdSec > 0.1f ? player.EffectiveGcdSec : 2.5f;
        slot.HasActiveLeyLines = player.HasActiveLeyLines;
        slot.ActiveLeyLinesCenterXZ = player.ActiveLeyLinesCenterXZ;
        slot.CurrentCastTotalSec = player.CurrentCastTotalSec;
        slot.NextCastDurationSec = player.NextCastDurationSec;
        slot.StopFlushMarginSec = player.StopFlushMarginSec;
        slot.TraversalState = player.TraversalState;

        var ic = Math.Min(platformIslands.Length, TacticalInputSlot.MaxPlatformIslands);
        for (var i = 0; i < ic; i++)
            slot.PlatformIslands[i] = platformIslands[i];
        slot.PlatformIslandCount = ic;

        var afc = Math.Min(affordances.Length, TacticalInputSlot.MaxAffordances);
        for (var i = 0; i < afc; i++)
            slot.Affordances[i] = affordances[i];
        slot.AffordanceCount = afc;

        var hc = Math.Min(hazards.Length, TacticalInputSlot.MaxHazards);
        for (var i = 0; i < hc; i++)
            slot.Hazards[i] = hazards[i];
        slot.HazardCount = hc;

        var fhc = Math.Min(futureHazards.Length, TacticalInputSlot.MaxFutureHazards);
        for (var i = 0; i < fhc; i++)
            slot.FutureHazards[i] = futureHazards[i];
        slot.FutureHazardCount = fhc;

        var nsc = Math.Min(Math.Min(nextStageSlotAnchors.Length, nextStageSlotDeadlines.Length), TacticalInputSlot.MaxNextStageSlots);
        for (var i = 0; i < nsc; i++)
        {
            slot.NextStageSlotAnchors[i] = nextStageSlotAnchors[i];
            slot.NextStageSlotDeadlines[i] = nextStageSlotDeadlines[i];
        }
        slot.NextStageSlotCount = nsc;

        var ac = Math.Min(allies.Length, TacticalInputSlot.MaxAllies);
        for (var i = 0; i < ac; i++)
            slot.Allies[i] = allies[i];
        slot.AllyCount = ac;

        var bc = Math.Min(branchRegions.Length, TacticalInputSlot.MaxBranches);
        for (var i = 0; i < bc; i++)
            slot.BranchRegions[i] = branchRegions[i];
        slot.ActiveBranchMask = activeBranchMask;
        slot.ResolvedBranchId = resolvedBranchId;

        var fc = Math.Min(forbiddenArcs.Length, TacticalInputSlot.MaxForbiddenArcs);
        for (var i = 0; i < fc; i++)
            slot.ForbiddenArcs[i] = forbiddenArcs[i];
        slot.ForbiddenArcCount = fc;
    }

    private SolverResult SolveSync(
        in WalkableDomain domain,
        in ArenaBounds arena,
        ReadOnlySpan<HazardPrimitive> hazards,
        in GoalSpec goal,
        in SolverPlayerState player,
        float nowSec,
        long sampledAtMs,
        Vector2 selfVelocityXZ,
        float selfFacingRad,
        ReadOnlySpan<TacticalAllyPose> allies,
        in SolverConfig config,
        MechanicsSolveMode mode,
        ReadOnlySpan<BranchSafeRegion> branchRegions,
        byte activeBranchMask,
        byte resolvedBranchId,
        ReadOnlySpan<ForbiddenFacingArc> forbiddenArcs,
        float goalDeadlineSec,
        ReadOnlySpan<HazardPrimitive> futureHazards,
        ReadOnlySpan<Vector2> nextStageSlotAnchors,
        ReadOnlySpan<float> nextStageSlotDeadlines,
        ReadOnlySpan<PlatformIslandSpec> platformIslands,
        ReadOnlySpan<AffordanceSpec> affordances)
    {
        var budget = new LatencyBudgetModel(_configuration.Mechanics.NetworkLatencyCapMs, hasRttSample: true);
        var slot = _syncInputSlot!;
        slot.Clear();
        PopulateInputSlot(
            slot,
            in domain,
            in arena,
            hazards,
            in goal,
            in player,
            in config,
            in budget,
            selfVelocityXZ,
            selfFacingRad,
            allies,
            branchRegions,
            activeBranchMask,
            resolvedBranchId,
            forbiddenArcs,
            goalDeadlineSec,
            futureHazards,
            nextStageSlotAnchors,
            nextStageSlotDeadlines,
            platformIslands,
            affordances);
        slot.NowSec = nowSec;
        slot.InputSampledAtMs = sampledAtMs;
        slot.SolveOriginTimeSec = nowSec;
        slot.ExtrapolatedSelfXZ = player.Position;
        slot.HasExplicitSolveOrigin = true;

        var plan = _syncPlan!;
        plan.Clear();
        var startUs = _computeClock.ElapsedMicroseconds;
        var cancel = SolveCancellationToken.None;
        _syncKernel!.Solve(slot, plan, ref cancel);
        var elapsedUs = Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs);
        plan.SolveDurationMicroseconds = elapsedUs;

        CopyPlanDiagnostics(plan);
        var res = BuildResultFromSyncPlan(plan, _lastWaypointCount);
        _lastSolveDurationUs = elapsedUs;
        LastSolveMode = mode;
        LastResult = res;
        return res;
    }

    private static SolverResult BuildResultFromSyncPlan(CommittedTrajectoryPlan plan, int stage0WaypointCount) => new()
    {
        NeedsMove = plan.NeedsMove,
        PlanNeedsMove = plan.PlanNeedsMove,
        MovePermittedNow = plan.MovePermittedNow,
        Regime = plan.Regime,
        SlidecastStepsPlanned = plan.SlidecastStepsPlanned,
        SlackToDeadlineSec = plan.SlackToDeadlineSec,
        EarliestThreatSec = plan.EarliestThreatSec,
        PathLengthYalms = plan.PathLengthYalms,
        EstimatedTravelSec = plan.EstimatedTravelSec,
        UrgencyTier = plan.UrgencyTier,
        Urgency01 = plan.Urgency01,
        RequiredMoveDistanceYalms = plan.RequiredMoveDistanceYalms,
        PreferredSlidecastDir = plan.PreferredSlidecastDir,
        StayedInLeyLines = plan.StayedInLeyLines,
        HasStochasticPrior = plan.HasStochasticPrior,
        StochasticMoveProb = plan.StochasticMoveProb,
        StochasticMoveDistanceP95Yalms = plan.StochasticMoveDistanceP95Yalms,
        StochasticMoveDemandCvarGcds = plan.StochasticMoveDemandCvarGcds,
        StochasticLeyLinesDwellProb = plan.StochasticLeyLinesDwellProb,
        ExpectedInstantDemandMeanGcds = plan.ExpectedInstantDemandMeanGcds,
        TargetPoint = plan.TargetPointXZ,
        NextWaypoint = plan.NextWaypointXZ,
        WaypointCount = plan.NeedsMove ? stage0WaypointCount : 0,
        HasSippWait = plan.HasSippWait,
        WaitPoint = plan.WaitPointXZ,
        WaitDurationSec = plan.WaitDurationSec,
        TimeUntilMandatoryMoveSec = plan.TimeUntilMandatoryMoveSec,
        MustInterruptCast = plan.MustInterruptCast,
        WantAntiKnockback = plan.WantAntiKnockback,
        WantSprint = plan.WantSprint,
        Tier = plan.Tier,
        TargetMinHazardSdf = plan.TargetMinHazardSdf,
        EvaluatedCandidates = plan.EvaluatedCandidates,
        ExpandedSippNodes = plan.ExpandedSippNodes,
        NarrowGapRetries = plan.NarrowGapRetries,
        ElapsedMicroseconds = plan.SolveDurationMicroseconds
    };

    internal static SolverResult BuildResultFromPlan(
        CommittedTrajectoryPlan plan,
        in RealtimeGuardDecision guard,
        in SolverPlayerState player,
        float nowSec)
    {
        var stage0Count = plan.GetStage0SegmentCount();
        var planNeedsMove = guard.NeedsMove || plan.PlanNeedsMove;
        var target = stage0Count > 0 && planNeedsMove
            ? plan.Segments[stage0Count - 1].EndXZ
            : plan.TargetPointXZ;
        var nextWp = guard.NeedsMove
            ? guard.TargetPointXZ
            : (stage0Count > 0 ? plan.Segments[0].EndXZ : plan.NextWaypointXZ);
        var elapsedSec = MathF.Max(0f, nowSec - plan.SolvedAtSec);
        var timeUntilMandatory = guard.ForceCancelCast
            ? 0f
            : (float.IsFinite(plan.TimeUntilMandatoryMoveSec)
                ? MathF.Max(0f, plan.TimeUntilMandatoryMoveSec - elapsedSec)
                : (guard.NeedsMove ? 0f : float.PositiveInfinity));
        var slackSec = float.IsFinite(plan.SlackToDeadlineSec)
            ? plan.SlackToDeadlineSec - elapsedSec
            : float.PositiveInfinity;
        var regime = guard.ForceCancelCast ? CasterMovementRegime.EmergencyBreak : plan.Regime;
        var emergencyAllowed = guard.ForceCancelCast || regime == CasterMovementRegime.EmergencyBreak;
        var castBlocksMove = player.IsCasting && !player.SlidecastWindowActive && !emergencyAllowed;
        var movePermittedNow = (guard.ForceCancelCast || guard.NeedsMove || plan.MovePermittedNow) && !castBlocksMove;
        var needsMove = (guard.NeedsMove || plan.NeedsMove) && !castBlocksMove;
        if (!planNeedsMove)
            target = player.Position;

        var urgencyTier = plan.UrgencyTier;
        var urgency01 = plan.Urgency01;
        if (!planNeedsMove)
        {
            urgencyTier = GuideUrgencyTier.None;
            urgency01 = 0f;
        }
        else if (!needsMove)
        {
            urgencyTier = GuideUrgencyTier.PreviewHold;
        }
        else if (guard.ForceCancelCast && urgencyTier < GuideUrgencyTier.Critical)
        {
            urgencyTier = GuideUrgencyTier.Critical;
            urgency01 = MathF.Max(urgency01, 0.9f);
        }

        return new SolverResult
        {
            NeedsMove = needsMove,
            PlanNeedsMove = planNeedsMove,
            MovePermittedNow = movePermittedNow,
            Regime = regime,
            SlidecastStepsPlanned = plan.SlidecastStepsPlanned,
            SlackToDeadlineSec = slackSec,
            EarliestThreatSec = plan.EarliestThreatSec,
            PathLengthYalms = plan.PathLengthYalms,
            EstimatedTravelSec = plan.EstimatedTravelSec,
            UrgencyTier = urgencyTier,
            Urgency01 = urgency01,
            RequiredMoveDistanceYalms = plan.RequiredMoveDistanceYalms,
            PreferredSlidecastDir = plan.PreferredSlidecastDir,
            StayedInLeyLines = plan.StayedInLeyLines,
            HasStochasticPrior = plan.HasStochasticPrior,
            StochasticMoveProb = plan.StochasticMoveProb,
            StochasticMoveDistanceP95Yalms = plan.StochasticMoveDistanceP95Yalms,
            StochasticMoveDemandCvarGcds = plan.StochasticMoveDemandCvarGcds,
            StochasticLeyLinesDwellProb = plan.StochasticLeyLinesDwellProb,
            ExpectedInstantDemandMeanGcds = plan.ExpectedInstantDemandMeanGcds,
            TargetPoint = target,
            NextWaypoint = needsMove ? nextWp : player.Position,
            WaypointCount = needsMove ? stage0Count : 0,
            HasSippWait = plan.HasSippWait,
            WaitPoint = plan.WaitPointXZ,
            WaitDurationSec = plan.WaitDurationSec,
            TimeUntilMandatoryMoveSec = timeUntilMandatory,
            MustInterruptCast = guard.ForceCancelCast || plan.MustInterruptCast,
            WantAntiKnockback = guard.WantAntiKnockback || plan.WantAntiKnockback,
            WantSprint = guard.WantSprint || plan.WantSprint,
            Tier = plan.Tier,
            TargetMinHazardSdf = plan.TargetMinHazardSdf,
            EvaluatedCandidates = plan.EvaluatedCandidates,
            ExpandedSippNodes = plan.ExpandedSippNodes,
            NarrowGapRetries = plan.NarrowGapRetries,
            ElapsedMicroseconds = plan.SolveDurationMicroseconds
        };
    }

    private void CopyPlanDiagnostics(CommittedTrajectoryPlan plan)
    {
        var sc = Math.Min(plan.SegmentCount, _lastSegments.Length);
        if (sc > 0)
            Array.Copy(plan.Segments, _lastSegments, sc);
        _lastSegmentCount = sc;
        LastHasActiveTransitionAction = plan.HasActiveTransitionAction;
        LastActiveTransitionSegment = plan.HasActiveTransitionAction ? plan.ActiveTransitionSegment : default;

        // 保持 LastWaypoints 仅包含 Stage 0 航点，避免后续虚线前瞻污染旧调用方。
        var stage0Count = plan.GetStage0SegmentCount();
        var wc = 0;
        if (plan.PlanNeedsMove)
        {
            for (var i = 0; i < stage0Count && wc < _lastWaypoints.Length; i++)
            {
                ref readonly var seg = ref plan.Segments[i];
                if (seg.MoveMode == TrajectoryMoveMode.Stop)
                    continue;
                if (seg.MoveMode == TrajectoryMoveMode.Wait && wc > 0 && Vector2.DistanceSquared(_lastWaypoints[wc - 1], seg.EndXZ) <= 1e-6f)
                    continue;
                _lastWaypoints[wc++] = seg.EndXZ;
            }
        }
        _lastWaypointCount = wc;

        var cc = Math.Min(plan.CorridorCenterCount, _lastCorridorCenters.Length);
        if (cc > 0)
            Array.Copy(plan.CorridorCenters, _lastCorridorCenters, cc);
        _lastCorridorCenterCount = cc;
    }
}
