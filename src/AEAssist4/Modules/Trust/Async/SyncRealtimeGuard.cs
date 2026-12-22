using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>
/// 主线程同步实时护栏的决策触发来源。
/// </summary>
public enum RealtimeGuardReason : byte
{
    /// <summary>正常跟踪已承诺时间参数化轨迹。</summary>
    TrackingCommittedPlan = 0,

    /// <summary>无有效方案且当前安全，保持原位。</summary>
    IdleSafe = 1,

    /// <summary>热病 / 静止 / 冻结急停截断（零移动 + 停手停读条）。</summary>
    StillnessEmergencyStop = 2,

    /// <summary>异步方案陈旧超过 150ms，触发 L0 Reflex 接管与重排。</summary>
    PlanStaleFallback = 3,

    /// <summary>轨迹追踪偏差超过 0.60y，触发 L0 Reflex 接管与重排。</summary>
    TrackingDeviationFallback = 4,

    /// <summary>未来 0.30s 内突发原语 SDF 侵入，触发 L0 Reflex 应急推离与重排。</summary>
    ImminentHazardReflexFallback = 5,

    /// <summary>轻超时提交拼接误差大于 0.25y，丢弃新方案并触发重排。</summary>
    LateCommitMismatch = 6,

    /// <summary>纪元切换或无可用承诺方案时的 L0 Reflex 兜底。</summary>
    NoValidPlanFallback = 7
}

/// <summary>
/// 同步实时护栏每帧输入（纯值类型，零堆分配）。
/// </summary>
public readonly struct RealtimeGuardInput
{
    /// <summary>当前战斗/阶段纪元号。</summary>
    public ulong CurrentEpoch { get; init; }

    /// <summary>当前帧主线程单调采样时间戳（毫秒）。</summary>
    public long SampledAtMs { get; init; }

    /// <summary>当前逻辑时间（秒）。</summary>
    public float NowSec { get; init; }

    /// <summary>玩家当前世界坐标（X, Z）。</summary>
    public Vector2 SelfPositionXZ { get; init; }

    /// <summary>玩家当前朝向弧度（游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float SelfFacingRad { get; init; }

    /// <summary>玩家当前有效移速（yalms/s）。</summary>
    public float MoveSpeedYalmsPerSec { get; init; }

    /// <summary>玩家当前是否正在读条。</summary>
    public bool IsCasting { get; init; }

    /// <summary>玩家剩余读条时长（秒）。</summary>
    public float RemainingCastSec { get; init; }

    /// <summary>玩家当前是否处于滑步窗口。</summary>
    public bool SlidecastWindowActive { get; init; }

    /// <summary>是否已真实观测到防击退免疫 Buff 上身。</summary>
    public bool HasObservedAntiKnockbackImmunity { get; init; }

    /// <summary>防击退免疫 Buff 剩余时长（秒）。</summary>
    public float AntiKnockbackImmunityRemainingSec { get; init; }

    /// <summary>当前静止 / 热病 / 冻结时间窗规约。</summary>
    public StillnessWindowSpec StillnessWindow { get; init; }

    /// <summary>150ms 紧致延迟预算模型。</summary>
    public LatencyBudgetModel LatencyBudget { get; init; }

    /// <summary>当前可行走域（用于 L0 Reflex 应急推离钳位）。</summary>
    public WalkableDomain WalkableDomain { get; init; }

    /// <summary>当前求解目标规约（用于 L0 Reflex 回退）。</summary>
    public GoalSpec Goal { get; init; }
}

/// <summary>
/// 同步实时护栏单帧决策输出（纯值类型，零堆分配）。
/// </summary>
public readonly struct RealtimeGuardDecision
{
    /// <summary>本帧主导决策来源。</summary>
    public RealtimeGuardReason Reason { get; init; }

    /// <summary>是否需要下发移动指令。</summary>
    public bool NeedsMove { get; init; }

    /// <summary>期望移动目标点（X, Z）。</summary>
    public Vector2 TargetPointXZ { get; init; }

    /// <summary>期望速度向量（yalms/s；急停与等待时为零向量）。</summary>
    public Vector2 DesiredVelocityXZ { get; init; }

    /// <summary>当前是否处于轨迹原地等待区间。</summary>
    public bool IsWaiting { get; init; }

    /// <summary>是否要求锁定角色朝向（多凝视背对或强制移动/回返锁向）。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>锁定的目标朝向弧度（游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float LockedFacingRad { get; init; }

    /// <summary>是否要求抑制全部普通动作（热病 / 静止 / 冻结急停）。</summary>
    public bool SuppressActions { get; init; }

    /// <summary>是否要求抑制会自动面向目标的技能（凝视 / 强移锁向）。</summary>
    public bool SuppressTargetFacingActions { get; init; }

    /// <summary>是否要求暂停新读条。</summary>
    public bool HoldCasts { get; init; }

    /// <summary>是否要求立即强断当前读条。</summary>
    public bool ForceCancelCast { get; init; }

    /// <summary>是否要求停止自动攻击（平 A）。</summary>
    public bool StopAutoAttack { get; init; }

    /// <summary>当前是否存在生效中的禁止朝向（供 <c>WorldHints</c> 透传）。</summary>
    public bool ForbiddenDirectionsActive { get; init; }

    /// <summary>当前生效的特殊机制模式。</summary>
    public WorldSpecialMode ImminentSpecialMode { get; init; }

    /// <summary>是否已触发 L0 Reflex 同步回退接管。</summary>
    public bool GuardFallbackActive { get; init; }

    /// <summary>是否建议立即触发后台重排。</summary>
    public bool RequestReplan { get; init; }

    /// <summary>建议触发的重排优先级。</summary>
    public ComputeTriggerPriority ReplanPriority { get; init; }

    /// <summary>本帧是否发生了 C0 新旧轨迹原子切换。</summary>
    public bool HandoverOccurred { get; init; }

    /// <summary>发生切换时的实际拼接位置误差（yalms）。</summary>
    public float HandoverSpliceErrorYalms { get; init; }

    /// <summary>当前采用方案的代际号（回退态或无方案时为 0）。</summary>
    public long ActivePlanGeneration { get; init; }

    /// <summary>当前采用方案的输入陈旧度（毫秒）。</summary>
    public long PlanStalenessMs { get; init; }

    /// <summary>本帧护栏追踪误差（yalms）。</summary>
    public float TrackingErrorYalms { get; init; }

    /// <summary>本帧是否建议开启疾跑。</summary>
    public bool WantSprint { get; init; }

    /// <summary>本帧是否建议开启防击退。</summary>
    public bool WantAntiKnockback { get; init; }

    /// <summary>同步护栏本帧执行耗时（微秒；提供 <see cref="IComputeClock"/> 时填充）。</summary>
    public long ElapsedMicroseconds { get; init; }
}

/// <summary>
/// Trust v2 主线程硬实时同步护栏（预算 &lt; 0.15ms，热路径严格 0 B 堆分配，纯单线程）：
/// ① 热病/静止/冻结急停截断；
/// ② 多凝视禁止弧并集补集最小转角 + 强制移动/回返锁向；
/// ③ 已承诺时间参数化轨迹 O(1) 跟踪 + <c>t_commit</c> 处 C0 原子切换（轻超时且误差 ≤ 0.25y 平滑切入）；
/// ④ 纪元拦截、偏差熔断（&gt; 0.60y）、陈旧拦截（&gt; 150ms）与未来 0.30s 突发原语 SDF 校验，触发即回退 v1 <see cref="HybridAvoidanceSolver"/> L0 Reflex 应急推离并通知重排。
/// </summary>
public sealed class SyncRealtimeGuard
{
    /// <summary>轨迹追踪偏差熔断阈值（yalms）。</summary>
    public const float MaxTrackingDeviationYalms = 0.60f;

    /// <summary>异步方案允许的最大输入陈旧度（毫秒）。</summary>
    public const long MaxAllowedStalenessMs = 150L;

    /// <summary>轻超时切入新轨迹的最大允许拼接误差（yalms）。</summary>
    public const float MaxLateCommitSpliceErrorYalms = 0.25f;

    /// <summary>突发危险原语同步防呆前瞻窗口（秒）。</summary>
    public const float ImminentHazardHorizonSec = 0.30f;

    /// <summary>轨迹跟随 Pure Pursuit 前瞻时长（秒）。</summary>
    public const float TrajectoryLookaheadSec = 0.15f;

    /// <summary>到达终点死区半径（yalms，沿用 v1 0.25y 下界防微抖）。</summary>
    public const float ArrivalDeadbandYalms = 0.25f;

    private const float FacingSafetyMarginRad = 0.02f;
    private const float TwoPi = MathF.PI * 2f;
    private const int MaxSplitIntervals = 32;

    private readonly HybridAvoidanceSolver _reflexSolver = new();
    private readonly SolverWorkspace _reflexWorkspace = new();

    // 主线程独占的两份预分配方案槽，通过引用互换实现 C0 原子切换（0 B 堆分配）。
    private CommittedTrajectoryPlan _activePlan = new();
    private CommittedTrajectoryPlan _pendingPlan = new();
    private bool _hasActivePlan;
    private bool _hasPendingPlan;

    /// <summary>当前是否存在处于生效跟踪中的承诺方案。</summary>
    public bool HasActivePlan => _hasActivePlan;

    /// <summary>当前是否存在等待 <c>t_commit</c> 切换的候选方案。</summary>
    public bool HasPendingPlan => _hasPendingPlan;

    /// <summary>当前生效方案的代际号（无方案时为 0）。</summary>
    public long ActivePlanGeneration => _hasActivePlan ? _activePlan.Generation : 0L;

    /// <summary>清空当前与待切换轨迹状态（切阶段 / 重置时调用，不释放预分配内存）。</summary>
    public void Reset()
    {
        _activePlan.Clear();
        _pendingPlan.Clear();
        _hasActivePlan = false;
        _hasPendingPlan = false;
    }

    /// <summary>
    /// 将后台新发布的方案登记为待切换候选方案（原地拷贝 0 B 分配；旧代际或跨纪元自动忽略）。
    /// </summary>
    public bool StageCandidatePlan(CommittedTrajectoryPlan candidate, ulong currentEpoch)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!candidate.IsValid || candidate.WasPreempted || candidate.Epoch != currentEpoch)
            return false;

        if (_hasActivePlan && _activePlan.Epoch == currentEpoch && candidate.Generation <= _activePlan.Generation)
            return false;

        if (_hasPendingPlan && _pendingPlan.Epoch == currentEpoch && candidate.Generation <= _pendingPlan.Generation)
            return false;

        _pendingPlan.CopyFrom(candidate);
        _hasPendingPlan = true;
        return true;
    }

    /// <summary>
    /// 执行单帧主线程同步实时护栏判定（预算 &lt; 0.15ms，0 B 堆分配）。
    /// </summary>
    public RealtimeGuardDecision Evaluate(
        in RealtimeGuardInput input,
        ReadOnlySpan<HazardPrimitive> frameHazards,
        ReadOnlySpan<ForbiddenFacingArc> frameForbiddenArcs,
        CommittedTrajectoryPlan? newlyPublishedPlan = null,
        IComputeClock? computeClock = null)
    {
        var startUs = computeClock?.ElapsedMicroseconds ?? 0L;

        // 0. 纪元隔离：跨纪元旧方案立即废弃。
        if (_hasActivePlan && _activePlan.Epoch != input.CurrentEpoch)
        {
            _activePlan.Clear();
            _hasActivePlan = false;
        }

        if (_hasPendingPlan && _pendingPlan.Epoch != input.CurrentEpoch)
        {
            _pendingPlan.Clear();
            _hasPendingPlan = false;
        }

        if (newlyPublishedPlan is not null)
            StageCandidatePlan(newlyPublishedPlan, input.CurrentEpoch);

        // 计算多凝视禁止弧并集补集最小转角（贯穿全部后续分支，确保静止/跟踪/回退均遵守面向红线）。
        var gazeActive = TrySolveMinimumSafeFacing(
            input.SelfFacingRad,
            input.NowSec,
            input.LatencyBudget,
            frameForbiddenArcs,
            _hasActivePlan ? _activePlan.ForbiddenArcs.AsSpan(0, _activePlan.ForbiddenArcCount) : ReadOnlySpan<ForbiddenFacingArc>.Empty,
            out var gazeSafeFacingRad);

        // ① 最高优护栏：热病 / 静止 / 冻结急停（严格遵循提前截断与解禁红线）。
        var stillness = ResolveEffectiveStillness(input.StillnessWindow);
        if (IsStillnessEmergencyActive(stillness, input.NowSec, input.LatencyBudget))
        {
            var mode = stillness.Mode != WorldSpecialMode.None ? stillness.Mode : WorldSpecialMode.Pyretic;
            return new RealtimeGuardDecision
            {
                Reason = RealtimeGuardReason.StillnessEmergencyStop,
                NeedsMove = false,
                TargetPointXZ = input.SelfPositionXZ,
                DesiredVelocityXZ = Vector2.Zero,
                IsWaiting = true,
                HasFacingLock = gazeActive,
                LockedFacingRad = gazeActive ? gazeSafeFacingRad : input.SelfFacingRad,
                SuppressActions = true,
                SuppressTargetFacingActions = gazeActive,
                HoldCasts = true,
                ForceCancelCast = input.IsCasting,
                StopAutoAttack = true,
                ForbiddenDirectionsActive = gazeActive,
                ImminentSpecialMode = mode,
                GuardFallbackActive = false,
                RequestReplan = false,
                ReplanPriority = ComputeTriggerPriority.P2Periodic,
                ActivePlanGeneration = ActivePlanGeneration,
                PlanStalenessMs = _hasActivePlan ? Math.Max(0L, input.SampledAtMs - _activePlan.InputSampledAtMs) : 0L,
                ElapsedMicroseconds = ComputeElapsedUs(startUs, computeClock)
            };
        }

        // ③ 尝试在 t_commit 执行 C0 原子切换（或轻超时 ≤ 0.25y 平滑切入；> 0.25y 判失效重排）。
        var handoverOccurred = false;
        var handoverSpliceErr = 0f;
        var lateCommitMismatch = false;

        if (_hasPendingPlan)
        {
            if (input.NowSec + 1e-4f >= _pendingPlan.CommitAtSec)
            {
                if (_pendingPlan.EvaluateAt(input.NowSec, out var pendingSample))
                {
                    var spliceErr = Vector2.Distance(input.SelfPositionXZ, pendingSample.PositionXZ);
                    if (spliceErr <= MaxLateCommitSpliceErrorYalms)
                    {
                        (_activePlan, _pendingPlan) = (_pendingPlan, _activePlan);
                        _hasActivePlan = true;
                        _pendingPlan.Clear();
                        _hasPendingPlan = false;
                        handoverOccurred = true;
                        handoverSpliceErr = spliceErr;
                    }
                    else
                    {
                        _pendingPlan.Clear();
                        _hasPendingPlan = false;
                        lateCommitMismatch = true;
                    }
                }
                else
                {
                    _pendingPlan.Clear();
                    _hasPendingPlan = false;
                    lateCommitMismatch = true;
                }
            }
            else if (!_hasActivePlan)
            {
                // 冷启动尚无旧轨迹时，若当前已位于新轨迹起点 0.25y 内则立即启用，避免白白空等。
                if (_pendingPlan.EvaluateAt(input.NowSec, out var coldSample)
                    && Vector2.Distance(input.SelfPositionXZ, coldSample.PositionXZ) <= MaxLateCommitSpliceErrorYalms)
                {
                    (_activePlan, _pendingPlan) = (_pendingPlan, _activePlan);
                    _hasActivePlan = true;
                    _pendingPlan.Clear();
                    _hasPendingPlan = false;
                    handoverOccurred = true;
                    handoverSpliceErr = Vector2.Distance(input.SelfPositionXZ, coldSample.PositionXZ);
                }
            }
        }

        // 检查未来 0.30s 突发原语 SDF（先验于当前位置）。
        var selfImminentUnsafe = HasImminentHazardViolation(
            frameHazards,
            input.SelfPositionXZ,
            input.NowSec,
            input.LatencyBudget);

        // ④ 若无有效承诺方案，进入安全空态或 L0 Reflex 应急回退。
        if (!_hasActivePlan || !_activePlan.EvaluateAt(input.NowSec, out var activeSample))
        {
            if (selfImminentUnsafe || lateCommitMismatch)
            {
                return BuildReflexFallbackDecision(
                    in input,
                    frameHazards,
                    lateCommitMismatch ? RealtimeGuardReason.LateCommitMismatch : RealtimeGuardReason.ImminentHazardReflexFallback,
                    gazeActive,
                    gazeSafeFacingRad,
                    stalenessMs: 0L,
                    trackingErr: 0f,
                    startUs,
                    computeClock);
            }

            return new RealtimeGuardDecision
            {
                Reason = RealtimeGuardReason.IdleSafe,
                NeedsMove = false,
                TargetPointXZ = input.SelfPositionXZ,
                DesiredVelocityXZ = Vector2.Zero,
                IsWaiting = false,
                HasFacingLock = gazeActive,
                LockedFacingRad = gazeActive ? gazeSafeFacingRad : input.SelfFacingRad,
                SuppressActions = false,
                SuppressTargetFacingActions = gazeActive,
                HoldCasts = false,
                ForceCancelCast = false,
                StopAutoAttack = gazeActive,
                ForbiddenDirectionsActive = gazeActive,
                ImminentSpecialMode = WorldSpecialMode.None,
                GuardFallbackActive = false,
                RequestReplan = false,
                ReplanPriority = ComputeTriggerPriority.P2Periodic,
                ActivePlanGeneration = 0L,
                PlanStalenessMs = 0L,
                ElapsedMicroseconds = ComputeElapsedUs(startUs, computeClock)
            };
        }

        var stalenessMs = Math.Max(0L, input.SampledAtMs - _activePlan.InputSampledAtMs);
        var trackingErr = Vector2.Distance(input.SelfPositionXZ, activeSample.PositionXZ);

        // 检查陈旧熔断（> 150ms）。
        if (stalenessMs > MaxAllowedStalenessMs)
        {
            return BuildReflexFallbackDecision(
                in input,
                frameHazards,
                RealtimeGuardReason.PlanStaleFallback,
                gazeActive,
                gazeSafeFacingRad,
                stalenessMs,
                trackingErr,
                startUs,
                computeClock);
        }

        // 检查轨迹追踪偏差熔断（> 0.60y）。
        if (trackingErr > MaxTrackingDeviationYalms)
        {
            return BuildReflexFallbackDecision(
                in input,
                frameHazards,
                RealtimeGuardReason.TrackingDeviationFallback,
                gazeActive,
                gazeSafeFacingRad,
                stalenessMs,
                trackingErr,
                startUs,
                computeClock);
        }

        // 计算 Pure Pursuit 前瞻目标点并检验未来 0.30s 突发原语 SDF。
        var lookaheadTarget = activeSample.PositionXZ;
        if (!activeSample.IsWaiting && !activeSample.IsCompleted
            && _activePlan.EvaluateAt(input.NowSec + TrajectoryLookaheadSec, out var lookaheadSample))
        {
            lookaheadTarget = lookaheadSample.PositionXZ;
        }

        var plannedPointImminentUnsafe = HasImminentHazardViolation(
            frameHazards,
            lookaheadTarget,
            input.NowSec,
            input.LatencyBudget);

        if (selfImminentUnsafe || plannedPointImminentUnsafe)
        {
            return BuildReflexFallbackDecision(
                in input,
                frameHazards,
                RealtimeGuardReason.ImminentHazardReflexFallback,
                gazeActive,
                gazeSafeFacingRad,
                stalenessMs,
                trackingErr,
                startUs,
                computeClock);
        }

        // ② 合并凝视最小转角与轨迹显式锁向（如强制移动 / Return 预锁向）。
        var planHasFacingLock = activeSample.HasFacingLock
            || (_activePlan.SpecialModeFlags & (TacticalSpecialModeFlags.ForcedMarchFacingLock | TacticalSpecialModeFlags.ReturnPreFacingLock)) != 0;
        var hasFacingLock = gazeActive || planHasFacingLock;
        var lockedFacingRad = gazeActive
            ? gazeSafeFacingRad
            : (activeSample.HasFacingLock ? activeSample.LockedFacingRad : input.SelfFacingRad);
        var suppressTargetFacing = gazeActive
            || planHasFacingLock
            || (_activePlan.SpecialModeFlags & TacticalSpecialModeFlags.SuppressTargetFacingActions) != 0;
        var stopAutoAttack = gazeActive
            || planHasFacingLock
            || (_activePlan.SpecialModeFlags & TacticalSpecialModeFlags.StopAutoAttack) != 0;

        var distToTarget = Vector2.Distance(input.SelfPositionXZ, lookaheadTarget);
        var needsMove = !activeSample.IsWaiting
            && (distToTarget > ArrivalDeadbandYalms || activeSample.VelocityXZ.LengthSquared() > 1e-4f);
        var desiredVelocity = needsMove ? activeSample.VelocityXZ : Vector2.Zero;
        if (needsMove && desiredVelocity.LengthSquared() <= 1e-4f && distToTarget > 1e-4f)
        {
            var speed = input.MoveSpeedYalmsPerSec > 0.1f ? input.MoveSpeedYalmsPerSec : 6.0f;
            desiredVelocity = ((lookaheadTarget - input.SelfPositionXZ) / distToTarget) * speed;
        }

        var wantSprint = activeSample.RequiresSprint
            || (_activePlan.SprintDirective.IsRequired
                && input.NowSec >= _activePlan.SprintDirective.EarliestTriggerSec
                && input.NowSec <= _activePlan.SprintDirective.PonrSec);

        return new RealtimeGuardDecision
        {
            Reason = lateCommitMismatch ? RealtimeGuardReason.LateCommitMismatch : RealtimeGuardReason.TrackingCommittedPlan,
            NeedsMove = needsMove,
            TargetPointXZ = needsMove ? lookaheadTarget : input.SelfPositionXZ,
            DesiredVelocityXZ = desiredVelocity,
            IsWaiting = activeSample.IsWaiting,
            HasFacingLock = hasFacingLock,
            LockedFacingRad = lockedFacingRad,
            SuppressActions = (_activePlan.SpecialModeFlags & TacticalSpecialModeFlags.SuppressActions) != 0,
            SuppressTargetFacingActions = suppressTargetFacing,
            HoldCasts = needsMove || _activePlan.MustInterruptCast || (_activePlan.SpecialModeFlags & TacticalSpecialModeFlags.HoldCasts) != 0,
            ForceCancelCast = _activePlan.MustInterruptCast,
            StopAutoAttack = stopAutoAttack,
            ForbiddenDirectionsActive = gazeActive,
            ImminentSpecialMode = WorldSpecialMode.None,
            GuardFallbackActive = false,
            RequestReplan = lateCommitMismatch,
            ReplanPriority = lateCommitMismatch ? ComputeTriggerPriority.P0Critical : ComputeTriggerPriority.P2Periodic,
            HandoverOccurred = handoverOccurred,
            HandoverSpliceErrorYalms = handoverSpliceErr,
            ActivePlanGeneration = _activePlan.Generation,
            PlanStalenessMs = stalenessMs,
            TrackingErrorYalms = trackingErr,
            WantSprint = wantSprint,
            WantAntiKnockback = _activePlan.WantAntiKnockback,
            ElapsedMicroseconds = ComputeElapsedUs(startUs, computeClock)
        };
    }

    /// <summary>
    /// 静态纯函数：求解多凝视禁止弧并集补集下的最小转角安全朝向（全栈上运算，0 B 堆分配）。
    /// </summary>
    public static bool TrySolveMinimumSafeFacing(
        float currentFacingRad,
        float nowSec,
        in LatencyBudgetModel latencyBudget,
        ReadOnlySpan<ForbiddenFacingArc> primaryArcs,
        ReadOnlySpan<ForbiddenFacingArc> secondaryArcs,
        out float safeFacingRad)
    {
        Span<AngleInterval> raw = stackalloc AngleInterval[MaxSplitIntervals];
        var rawCount = 0;

        AppendActiveArcs(primaryArcs, nowSec, latencyBudget, raw, ref rawCount);
        AppendActiveArcs(secondaryArcs, nowSec, latencyBudget, raw, ref rawCount);

        if (rawCount == 0)
        {
            safeFacingRad = WrapAngleRad(currentFacingRad);
            return false;
        }

        // 按起始角插入排序（rawCount <= 32）。
        for (var i = 1; i < rawCount; i++)
        {
            var key = raw[i];
            var j = i - 1;
            while (j >= 0 && raw[j].Start > key.Start)
            {
                raw[j + 1] = raw[j];
                j--;
            }

            raw[j + 1] = key;
        }

        // 合并重叠禁止弧区间。
        Span<AngleInterval> merged = stackalloc AngleInterval[MaxSplitIntervals];
        var mergedCount = 0;
        var cur = raw[0];
        for (var i = 1; i < rawCount; i++)
        {
            if (raw[i].Start <= cur.End + 1e-5f)
            {
                if (raw[i].End > cur.End)
                    cur = new AngleInterval(cur.Start, raw[i].End);
            }
            else
            {
                merged[mergedCount++] = cur;
                cur = raw[i];
            }
        }

        merged[mergedCount++] = cur;

        var normCurrent = WrapAngleRad(currentFacingRad);
        var currentForbidden = false;
        for (var i = 0; i < mergedCount; i++)
        {
            if (normCurrent >= merged[i].Start - 1e-5f && normCurrent <= merged[i].End + 1e-5f)
            {
                currentForbidden = true;
                break;
            }
        }

        if (!currentForbidden)
        {
            safeFacingRad = normCurrent;
            return true;
        }

        // 枚举所有补集安全区间的起止边界点，寻找与 currentFacingRad 最小角距的合法朝向。
        var bestAngle = normCurrent;
        var bestTurn = float.PositiveInfinity;

        for (var i = 0; i < mergedCount; i++)
        {
            var gapStart = merged[i].End;
            var gapEnd = i + 1 < mergedCount ? merged[i + 1].Start : merged[0].Start + TwoPi;
            if (gapEnd - gapStart <= 1e-4f)
                continue;

            var margin = MathF.Min(FacingSafetyMarginRad, (gapEnd - gapStart) * 0.25f);
            var candA = WrapAngleRad(gapStart + margin);
            var candB = WrapAngleRad(gapEnd - margin);

            var turnA = MathF.Abs(WrapAngleRad(candA - normCurrent));
            if (turnA < bestTurn)
            {
                bestTurn = turnA;
                bestAngle = candA;
            }

            var turnB = MathF.Abs(WrapAngleRad(candB - normCurrent));
            if (turnB < bestTurn)
            {
                bestTurn = turnB;
                bestAngle = candB;
            }
        }

        safeFacingRad = float.IsFinite(bestTurn)
            ? bestAngle
            : WrapAngleRad(normCurrent + MathF.PI);
        return true;
    }

    /// <summary>将任意弧度规范化至 <c>[-π, π)</c>。</summary>
    public static float WrapAngleRad(float angleRad)
    {
        var wrapped = (angleRad + MathF.PI) % TwoPi;
        if (wrapped < 0f)
            wrapped += TwoPi;
        return wrapped - MathF.PI;
    }

    private StillnessWindowSpec ResolveEffectiveStillness(in StillnessWindowSpec frameStillness)
    {
        if (frameStillness.IsActive)
            return frameStillness;

        if (_hasActivePlan && _activePlan.StillnessWindow.IsActive)
            return _activePlan.StillnessWindow;

        return default;
    }

    private static bool IsStillnessEmergencyActive(
        in StillnessWindowSpec stillness,
        float nowSec,
        in LatencyBudgetModel latencyBudget)
    {
        if (!stillness.IsActive)
            return false;

        var preCutSec = latencyBudget.ComputeStillnessPreCutSec();
        if (nowSec < stillness.StartSec - preCutSec)
            return false;

        return !latencyBudget.ShouldReleaseStillness(
            stillness.StatusRemovedOrResolved,
            nowSec,
            stillness.ScheduledEndSec);
    }

    private static bool HasImminentHazardViolation(
        ReadOnlySpan<HazardPrimitive> hazards,
        Vector2 positionXZ,
        float nowSec,
        in LatencyBudgetModel latencyBudget)
    {
        var horizonEndSec = nowSec + ImminentHazardHorizonSec;
        var requiredSdf = latencyBudget.SpatialMarginYalms;

        for (var i = 0; i < hazards.Length; i++)
        {
            ref readonly var h = ref hazards[i];
            if (h.DangerWeight <= 0f || h.EndSec <= nowSec || h.StartSec > horizonEndSec)
                continue;

            var evalSec = MathF.Max(nowSec, MathF.Min(h.StartSec, horizonEndSec));
            if (h.SignedDistanceAt(positionXZ, evalSec) < requiredSdf)
                return true;
        }

        return false;
    }

    private RealtimeGuardDecision BuildReflexFallbackDecision(
        in RealtimeGuardInput input,
        ReadOnlySpan<HazardPrimitive> frameHazards,
        RealtimeGuardReason reason,
        bool gazeActive,
        float gazeSafeFacingRad,
        long stalenessMs,
        float trackingErr,
        long startUs,
        IComputeClock? computeClock)
    {
        var playerState = new SolverPlayerState
        {
            Position = input.SelfPositionXZ,
            MoveSpeedYalmsPerSec = input.MoveSpeedYalmsPerSec > 0.1f ? input.MoveSpeedYalmsPerSec : 6.0f,
            IsCasting = input.IsCasting,
            RemainingCastSec = input.RemainingCastSec,
            SlidecastWindowActive = input.SlidecastWindowActive,
            HasObservedAntiKnockbackImmunity = input.HasObservedAntiKnockbackImmunity,
            AntiKnockbackImmunityRemainingSec = input.AntiKnockbackImmunityRemainingSec
        };

        // L0 Reflex 复用 v1 HybridAvoidanceSolver，采用 150ms 紧致模型的 0.20y 空间裕度与急停退出余量。
        var reflexConfig = SolverConfig.Default with
        {
            SafetyMarginYalms = input.LatencyBudget.SpatialMarginYalms,
            SnapshotCushionSec = input.LatencyBudget.ComputeExitMarginSec(willStopAtGoal: true),
            MaxSippExpandedNodes = 256,
            MaxNarrowGapRetries = 1
        };

        var domain = input.WalkableDomain;
        var goal = input.Goal;
        var result = _reflexSolver.Solve(
            _reflexWorkspace,
            in domain,
            frameHazards,
            in goal,
            in playerState,
            input.NowSec,
            in reflexConfig,
            computeClock);

        var target = result.NeedsMove ? result.NextWaypoint : input.SelfPositionXZ;
        var delta = target - input.SelfPositionXZ;
        var len = delta.Length();
        var speed = playerState.MoveSpeedYalmsPerSec;
        var vel = result.NeedsMove && len > 1e-4f ? (delta / len) * speed : Vector2.Zero;

        return new RealtimeGuardDecision
        {
            Reason = reason,
            NeedsMove = result.NeedsMove,
            TargetPointXZ = target,
            DesiredVelocityXZ = vel,
            IsWaiting = result.HasSippWait && !result.NeedsMove,
            HasFacingLock = gazeActive,
            LockedFacingRad = gazeActive ? gazeSafeFacingRad : input.SelfFacingRad,
            SuppressActions = false,
            SuppressTargetFacingActions = gazeActive,
            HoldCasts = result.NeedsMove || result.MustInterruptCast,
            ForceCancelCast = result.MustInterruptCast,
            StopAutoAttack = gazeActive,
            ForbiddenDirectionsActive = gazeActive,
            ImminentSpecialMode = WorldSpecialMode.None,
            GuardFallbackActive = true,
            RequestReplan = true,
            ReplanPriority = ComputeTriggerPriority.P0Critical,
            HandoverOccurred = false,
            HandoverSpliceErrorYalms = 0f,
            ActivePlanGeneration = ActivePlanGeneration,
            PlanStalenessMs = stalenessMs,
            TrackingErrorYalms = trackingErr,
            WantSprint = result.WantSprint,
            WantAntiKnockback = result.WantAntiKnockback,
            ElapsedMicroseconds = ComputeElapsedUs(startUs, computeClock)
        };
    }

    private static void AppendActiveArcs(
        ReadOnlySpan<ForbiddenFacingArc> arcs,
        float nowSec,
        in LatencyBudgetModel latencyBudget,
        Span<AngleInterval> dest,
        ref int count)
    {
        for (var i = 0; i < arcs.Length; i++)
        {
            ref readonly var arc = ref arcs[i];
            if (arc.HalfAngleRad <= 1e-5f)
                continue;

            var preLockSec = latencyBudget.ComputeFacingPreLockSec(arc.IsReturnStun);
            if (nowSec < arc.ActivateAtSec - preLockSec || nowSec > arc.ExpireAtSec)
                continue;

            var half = Math.Clamp(arc.HalfAngleRad, 0f, MathF.PI);
            if (half >= MathF.PI - 1e-4f)
            {
                if (count < dest.Length)
                    dest[count++] = new AngleInterval(-MathF.PI, MathF.PI);
                continue;
            }

            var center = WrapAngleRad(arc.CenterAngleRad);
            var start = center - half;
            var end = center + half;

            if (start < -MathF.PI)
            {
                if (count < dest.Length) dest[count++] = new AngleInterval(start + TwoPi, MathF.PI);
                if (count < dest.Length) dest[count++] = new AngleInterval(-MathF.PI, end);
            }
            else if (end > MathF.PI)
            {
                if (count < dest.Length) dest[count++] = new AngleInterval(start, MathF.PI);
                if (count < dest.Length) dest[count++] = new AngleInterval(-MathF.PI, end - TwoPi);
            }
            else
            {
                if (count < dest.Length) dest[count++] = new AngleInterval(start, end);
            }
        }
    }

    private static long ComputeElapsedUs(long startUs, IComputeClock? clock) =>
        clock is null ? 0L : Math.Max(0L, clock.ElapsedMicroseconds - startUs);

    private readonly record struct AngleInterval(float Start, float End);
}
