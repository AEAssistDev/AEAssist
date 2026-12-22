using System.Numerics;
using AEAssist4.CombatRoutine;

namespace AEAssist4.Trust;

/// <summary>
/// 疾跑冷却中或破锁不可用时激活的降级替代策略类别（<c>SprintUnavailable_DegradePlan</c>）。
/// </summary>
public enum DegradePlanStrategy : byte
{
    /// <summary>无需降级（常规步行或正常可用疾跑满足要求）。</summary>
    None = 0,

    /// <summary>提前起跑并强断读条，用前置时间换取常速抵达安全区。</summary>
    EarlyDepartureInterruptCast = 1,

    /// <summary>预站条件分支的 Minimax 折中边以缩短最坏分支位移距离。</summary>
    MinimaxMidpointStance = 2,

    /// <summary>启用职业位移技能 <see cref="MobilitySkillSnapshot"/> Macro-Jump 边弥补移速缺口。</summary>
    MobilityMacroJump = 3,

    /// <summary>联合启用提前起跑与职业位移技能 Macro-Jump 边。</summary>
    CombinedEarlyAndJump = 4
}

/// <summary>
/// Layer 4 疾跑运动学与降级规划综合结果（纯值类型，零堆分配）。
/// </summary>
public readonly struct SprintKinematicPlan
{
    /// <summary>输出给轨迹方案与同步护栏的疾跑调度指令。</summary>
    public SprintPlanDirective Directive { get; init; }

    /// <summary>破锁或疾跑不可用时的降级替代策略。</summary>
    public DegradePlanStrategy DegradeStrategy { get; init; }

    /// <summary>降级提前起跑时间裕量（秒，典型 1.5s）。</summary>
    public float EarlyDepartureAdvanceSec { get; init; }

    /// <summary>若当前等待读条结束，最晚必须动身起步的 PONR 时刻（秒）。</summary>
    public float MoveStartPonrSec { get; init; }

    /// <summary>完成本次位移所需的疾跑覆盖时长（秒；0 表示纯常速可达）。</summary>
    public float RequiredSprintOverlapSec { get; init; }

    /// <summary>纯常速步行的宽裕时间（秒；负值表示常速物理不可达）。</summary>
    public float WalkOnlySlackSec { get; init; }

    /// <summary>启用疾跑后的宽裕时间（秒；负值表示仅靠疾跑亦物理不可达）。</summary>
    public float SprintSlackSec { get; init; }

    /// <summary>本次疾跑请求是否破除了未来 63.0s 时间轴预留硬锁。</summary>
    public bool BreaksReservationLock { get; init; }

    /// <summary>是否临近 PONR 必须立即打断读条。</summary>
    public bool MustInterruptCast { get; init; }

    /// <summary>推荐使用的职业位移技能在 <see cref="MultiStagePlanProblem.MobilitySkills"/> 中的下标（-1 表示不使用）。</summary>
    public int RecommendedMobilitySkillIndex { get; init; }

    /// <summary>推荐使用的职业位移技能 ActionId（0 表示无）。</summary>
    public uint RecommendedMobilityActionId { get; init; }

    /// <summary>推荐位移技能落点坐标（X, Z）。</summary>
    public Vector2 RecommendedMobilityLandingXZ { get; init; }

    /// <summary>本次位移在当前可用手段下是否物理可达。</summary>
    public bool IsReachable { get; init; }
}

/// <summary>
/// Layer 4 运动学疾跑 PONR / 63.0s 预留硬锁 / 破锁降级与位移边规划器（纯函数无状态，稳态 0 B 堆分配）。
/// 精确建模疾跑中途到期从 <c>7.8 → 6.0 y/s</c> 的分段速度曲线、oGCD 织入延迟 <c>τ_weave</c>、
/// 最晚开启不归点 <c>t_PONR</c>、早开触发窗 <c>t_trigger^* ≤ t_PONR - 0.25s</c>、
/// 三级优先级（<c>MandatoryHard &gt; ContingencySafety &gt; UptimeOptimization</c>）及破锁自动降级。
/// </summary>
public static class SprintKinematicPlanner
{
    /// <summary>默认常规战斗移动速度（yalms/s）。</summary>
    public const float DefaultNormalSpeedYalmsPerSec = 6.0f;

    /// <summary>默认疾跑移动速度（yalms/s）。</summary>
    public const float DefaultSprintSpeedYalmsPerSec = 7.8f;

    /// <summary>战内疾跑标准持续时长（秒）。</summary>
    public const float DefaultSprintDurationSec = 10.0f;

    /// <summary>疾跑标准复唱冷却时长（秒）。</summary>
    public const float SprintCooldownSec = 60.0f;

    /// <summary>63.0s 跨阶段时间轴疾跑预留硬锁前瞻窗口（秒，与 <see cref="TimelineSprintReservationAdvisor.ReservationHorizonMs"/> 对齐）。</summary>
    public const float ReservationHorizonSec = 63.0f;

    /// <summary>早开触发窗相对 <c>t_PONR</c> 的强制提前量（秒：<c>t_trigger^* ≤ t_PONR - 0.25s</c>）。</summary>
    public const float EarlyTriggerLeadBeforePonrSec = 0.25f;

    /// <summary>Hard PONR 抢救窗强断读条提前量（秒，与 <see cref="SprintScheduleRequest.HardPonrLeadMs"/> 对齐）。</summary>
    public const float HardPonrCancelLeadSec = 0.35f;

    /// <summary>常规自然 oGCD 织入延迟估算（秒）。</summary>
    public const float DefaultWeaveDelaySec = 0.15f;

    /// <summary>破锁降级方案默认提前起跑/断条抢跑余量（秒）。</summary>
    public const float DefaultDegradeEarlyAdvanceSec = 1.50f;

    /// <summary>
    /// 精确分段速度曲线正向积分：计算在时间区间 <c>[tStart, tEnd]</c> 内、疾跑 Buff 覆盖区间
    /// <c>[sprintActiveStartSec, sprintActiveEndSec]</c> 下的最大可行进距离（自动处理中途 <c>7.8 → 6.0 y/s</c> 到期掉速）。
    /// </summary>
    public static float ComputeDistanceCovered(
        float tStart,
        float tEnd,
        float normalSpeed,
        float sprintSpeed,
        float sprintActiveStartSec,
        float sprintActiveEndSec)
    {
        if (tEnd <= tStart)
            return 0f;

        var v0 = normalSpeed > 0.1f ? normalSpeed : DefaultNormalSpeedYalmsPerSec;
        var vs = sprintSpeed > v0 ? sprintSpeed : MathF.Max(v0, DefaultSprintSpeedYalmsPerSec);
        var totalDur = tEnd - tStart;

        if (sprintActiveEndSec <= sprintActiveStartSec)
            return totalDur * v0;

        var overlapStart = MathF.Max(tStart, sprintActiveStartSec);
        var overlapEnd = MathF.Min(tEnd, sprintActiveEndSec);
        var sprintDur = MathF.Max(0f, overlapEnd - overlapStart);
        var normalDur = MathF.Max(0f, totalDur - sprintDur);
        return (sprintDur * vs) + (normalDur * v0);
    }

    /// <summary>
    /// 精确分段速度曲线逆向解析：给定起跑时刻 <paramref name="tStart"/> 与总位移距离 <paramref name="distanceYalms"/>，
    /// 闭式求取耗时（自动精确处理疾跑中途从 <c>7.8 → 6.0 y/s</c> 到期与启动前常速前缀）。
    /// </summary>
    public static float ComputeTravelTimeSec(
        float distanceYalms,
        float tStart,
        float normalSpeed,
        float sprintSpeed,
        float sprintActiveStartSec,
        float sprintActiveEndSec)
    {
        if (distanceYalms <= 1e-5f)
            return 0f;

        var v0 = normalSpeed > 0.1f ? normalSpeed : DefaultNormalSpeedYalmsPerSec;
        var vs = sprintSpeed > v0 ? sprintSpeed : MathF.Max(v0, DefaultSprintSpeedYalmsPerSec);

        if (sprintActiveEndSec <= tStart || sprintActiveEndSec <= sprintActiveStartSec)
            return distanceYalms / v0;

        var effectiveSprintStart = MathF.Max(tStart, sprintActiveStartSec);
        var preNormalDur = MathF.Max(0f, effectiveSprintStart - tStart);
        var preNormalDist = preNormalDur * v0;
        if (distanceYalms <= preNormalDist)
            return distanceYalms / v0;

        var remAfterPre = distanceYalms - preNormalDist;
        var sprintDur = MathF.Max(0f, sprintActiveEndSec - effectiveSprintStart);
        var sprintDist = sprintDur * vs;
        if (remAfterPre <= sprintDist)
            return preNormalDur + (remAfterPre / vs);

        // 疾跑中途到期，剩余路程以常速 6.0 y/s 完成。
        var remAfterSprint = remAfterPre - sprintDist;
        return preNormalDur + sprintDur + (remAfterSprint / v0);
    }

    /// <summary>
    /// 计算有效 oGCD 织入延迟 <c>τ_weave</c>（考虑当前动画锁、自然 oGCD 窗口与未打断读条残余）。
    /// </summary>
    public static float ComputeEffectiveWeaveDelaySec(
        float animationLockRemainingSec,
        float gcdRemainingSec,
        bool isCasting,
        float remainingCastSec,
        bool allowInterruptCast)
    {
        var animLock = MathF.Max(0f, animationLockRemainingSec);
        var castWait = isCasting && !allowInterruptCast ? MathF.Max(0f, remainingCastSec) : 0f;
        var naturalWindow = MathF.Max(animLock, castWait);
        if (naturalWindow > 0.01f)
            return naturalWindow + 0.05f;

        // 无硬锁时取最小织入延迟（考虑 GCD 刚起手时的极短前摇余量）。
        _ = gcdRemainingSec;
        return DefaultWeaveDelaySec;
    }

    /// <summary>
    /// 闭式计算单段或累计位移的疾跑最晚开启点 <c>t_PONR</c>、最晚动身点 <c>t_move_PONR</c> 与推荐早开触发时刻 <c>t_trigger^*</c>。
    /// 严格满足 <c>t_trigger^* ≤ t_PONR - 0.25s</c>（若当前已越过该提前窗则立即在 <paramref name="nowSec"/> 触发）。
    /// </summary>
    public static void ComputePonrAndTriggerWindow(
        float distanceYalms,
        float nowSec,
        float earliestMoveStartSec,
        float deadlineSec,
        float normalSpeed,
        float sprintSpeed,
        float sprintDurationSec,
        float weaveDelaySec,
        out float requiredSprintOverlapSec,
        out float ponrSec,
        out float moveStartPonrSec,
        out float earliestTriggerSec,
        out bool reachableWithSprint)
    {
        var v0 = normalSpeed > 0.1f ? normalSpeed : DefaultNormalSpeedYalmsPerSec;
        var vs = sprintSpeed > v0 ? sprintSpeed : MathF.Max(v0, DefaultSprintSpeedYalmsPerSec);
        var dv = vs - v0;
        var dur = sprintDurationSec > 0.5f ? sprintDurationSec : DefaultSprintDurationSec;
        var tau = MathF.Max(0f, weaveDelaySec);
        var tMove = MathF.Max(nowSec, earliestMoveStartSec);
        var totalWindow = MathF.Max(0f, deadlineSec - tMove);

        var walkOnlyDist = totalWindow * v0;
        if (distanceYalms <= walkOnlyDist + 1e-4f)
        {
            requiredSprintOverlapSec = 0f;
            var walkTime = distanceYalms / v0;
            moveStartPonrSec = deadlineSec - walkTime;
            ponrSec = MathF.Max(nowSec, moveStartPonrSec - tau);
            var rawEarly = MathF.Max(tMove - tau, deadlineSec - dur - tau);
            earliestTriggerSec = MathF.Max(nowSec, MathF.Min(rawEarly, ponrSec - EarlyTriggerLeadBeforePonrSec));
            reachableWithSprint = true;
            return;
        }

        // 计算覆盖缺口所需的最短疾跑加速重叠时长（秒）。
        var maxSprintOverlap = MathF.Min(dur, MathF.Max(0f, totalWindow - MathF.Max(0f, (nowSec + tau) - tMove)));
        var maxSprintDist = walkOnlyDist + (dv * maxSprintOverlap);
        if (dv <= 1e-4f || distanceYalms > maxSprintDist + 1e-4f)
        {
            requiredSprintOverlapSec = dv > 1e-4f ? (distanceYalms - walkOnlyDist) / dv : float.PositiveInfinity;
            ponrSec = nowSec;
            moveStartPonrSec = nowSec;
            earliestTriggerSec = nowSec;
            reachableWithSprint = false;
            return;
        }

        requiredSprintOverlapSec = (distanceYalms - walkOnlyDist) / dv;
        reachableWithSprint = true;

        // 条件 1：假设 tMove 准时动身，疾跑 Buff 最晚必须在 deadlineSec - requiredSprintOverlapSec 生效。
        var pressPonrWhileMoving = deadlineSec - requiredSprintOverlapSec - tau;

        // 条件 2：若直到开疾跑才动身（例如读条等待），求最短总窗口 W_min 使 v0*tau + vs*min(W-tau, D_s) + v0*max(0, W-tau-D_s) >= D。
        float minWindowFromRest;
        var distDuringTau = v0 * tau;
        var distDuringFullSprint = distDuringTau + (vs * dur);
        if (distanceYalms <= distDuringTau)
            minWindowFromRest = distanceYalms / v0;
        else if (distanceYalms <= distDuringFullSprint)
            minWindowFromRest = tau + ((distanceYalms - distDuringTau) / vs);
        else
            minWindowFromRest = tau + dur + ((distanceYalms - distDuringFullSprint) / v0);

        moveStartPonrSec = deadlineSec - minWindowFromRest;

        // 取严格更紧的开启截止时间，保证即使中途到期掉速也 100% 准时抵达。
        ponrSec = pressPonrWhileMoving;

        // 早开触发窗公式：t_trigger* = max(t_move_start - tau, t_ddl - D_s - tau)，强制 <= t_PONR - 0.25s。
        var idealEarlyTrigger = MathF.Max(tMove - tau, deadlineSec - dur - tau);
        var cappedTrigger = MathF.Min(idealEarlyTrigger, ponrSec - EarlyTriggerLeadBeforePonrSec);
        earliestTriggerSec = MathF.Max(nowSec, cappedTrigger);
    }

    /// <summary>
    /// 综合评估疾跑运动学方案、63.0s 预留硬锁、破锁判定与 <c>SprintUnavailable_DegradePlan</c> 降级替代策略（0 B 堆分配）。
    /// </summary>
    public static SprintKinematicPlan EvaluatePlan(
        MultiStagePlanProblem problem,
        float distanceYalms,
        Vector2 startXZ,
        Vector2 targetXZ,
        float earliestMoveStartSec,
        float deadlineSec,
        SprintDirectivePriority requestedPriority,
        bool hasConditionalBranch)
    {
        ArgumentNullException.ThrowIfNull(problem);

        var nowSec = problem.SolveOriginTimeSec;
        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : DefaultNormalSpeedYalmsPerSec;
        var vs = problem.SprintMoveSpeedYalmsPerSec > v0 ? problem.SprintMoveSpeedYalmsPerSec : DefaultSprintSpeedYalmsPerSec;
        var sprintDur = problem.SprintDurationSec > 0.5f ? problem.SprintDurationSec : DefaultSprintDurationSec;
        var tMove = MathF.Max(nowSec, earliestMoveStartSec);
        var availWindow = MathF.Max(0f, deadlineSec - tMove);

        // 1. 计入已经真实上身的疾跑 Buff（包括中途 7.8 -> 6.0 y/s 到期）。
        var buffEndSec = problem.SprintBuffRemainingSec > 0.05f ? nowSec + problem.SprintBuffRemainingSec : nowSec;
        var currentCurveTime = ComputeTravelTimeSec(distanceYalms, tMove, v0, vs, nowSec, buffEndSec);
        var walkOnlyTime = distanceYalms / v0;
        var walkOnlySlack = availWindow - walkOnlyTime;
        var currentCurveSlack = availWindow - currentCurveTime;

        // 2. 判定 63.0s 跨阶段时间轴预留硬锁是否生效。
        var isReservedByTimeline = problem.SprintReservedByTimeline
            || (float.IsFinite(problem.NextMandatorySprintInSec) && problem.NextMandatorySprintInSec <= ReservationHorizonSec);

        // 3. 判定当前是否物理需要新开启疾跑（已上身疾跑足够覆盖则无需重按）。
        var physicallyNeedsSprint = currentCurveSlack < -1e-4f;
        var effectivePriority = requestedPriority;
        if (physicallyNeedsSprint)
            effectivePriority = SprintDirectivePriority.MandatoryHard;

        var tauWeave = ComputeEffectiveWeaveDelaySec(
            problem.AnimationLockRemainingSec,
            problem.GcdRemainingSec,
            problem.IsCasting,
            problem.RemainingCastSec,
            allowInterruptCast: effectivePriority == SprintDirectivePriority.MandatoryHard);

        ComputePonrAndTriggerWindow(
            distanceYalms,
            nowSec,
            tMove,
            deadlineSec,
            v0,
            vs,
            sprintDur,
            tauWeave,
            out var reqOverlap,
            out var ponrSec,
            out var moveStartPonrSec,
            out var earliestTriggerSec,
            out var reachableWithNewSprint);

        var sprintAvailable = problem.SprintBuffRemainingSec <= 0.05f && problem.SprintCooldownRemainingSec <= 0.05f;
        var sprintReadyBeforePonr = problem.SprintBuffRemainingSec <= 0.05f
            && (nowSec + problem.SprintCooldownRemainingSec) <= ponrSec + 1e-4f;
        var canUseNewSprint = sprintAvailable || sprintReadyBeforePonr;
        if (sprintReadyBeforePonr && !sprintAvailable)
            earliestTriggerSec = MathF.Max(earliestTriggerSec, nowSec + problem.SprintCooldownRemainingSec);

        // 4. 计算开启疾跑后的真实松弛时间。
        var sprintStartAt = MathF.Max(nowSec, earliestTriggerSec) + tauWeave;
        var travelWithNewSprint = canUseNewSprint
            ? ComputeTravelTimeSec(distanceYalms, tMove, v0, vs, sprintStartAt, sprintStartAt + sprintDur)
            : currentCurveTime;
        var sprintSlack = availWindow - travelWithNewSprint;

        // 5. 无需开启疾跑（已有疾跑或纯常速够用且无软请求）。
        if (!physicallyNeedsSprint && effectivePriority == SprintDirectivePriority.None)
        {
            var degradePassive = problem.IsDegradePlanRequired;
            return new SprintKinematicPlan
            {
                Directive = new SprintPlanDirective
                {
                    IsRequired = false,
                    Priority = SprintDirectivePriority.None,
                    EarliestTriggerSec = nowSec,
                    PonrSec = moveStartPonrSec,
                    TriggerPointXZ = startXZ,
                    IsReservedByTimeline = isReservedByTimeline,
                    DegradePlanActive = degradePassive
                },
                DegradeStrategy = degradePassive && hasConditionalBranch
                    ? DegradePlanStrategy.MinimaxMidpointStance
                    : DegradePlanStrategy.None,
                EarlyDepartureAdvanceSec = 0f,
                MoveStartPonrSec = moveStartPonrSec,
                RequiredSprintOverlapSec = 0f,
                WalkOnlySlackSec = walkOnlySlack,
                SprintSlackSec = MathF.Max(currentCurveSlack, sprintSlack),
                BreaksReservationLock = false,
                MustInterruptCast = problem.IsCasting && (nowSec + problem.RemainingCastSec > moveStartPonrSec),
                RecommendedMobilitySkillIndex = -1,
                RecommendedMobilityActionId = 0,
                RecommendedMobilityLandingXZ = targetXZ,
                IsReachable = true
            };
        }

        // 6. 校验三级优先级与 63.0s 预留硬锁（UptimeOptimization / ContingencySafety 严禁破锁）。
        var blockedByReservation = isReservedByTimeline && effectivePriority != SprintDirectivePriority.MandatoryHard;
        if (blockedByReservation)
        {
            return new SprintKinematicPlan
            {
                Directive = new SprintPlanDirective
                {
                    IsRequired = false,
                    Priority = effectivePriority,
                    EarliestTriggerSec = earliestTriggerSec,
                    PonrSec = ponrSec,
                    TriggerPointXZ = startXZ,
                    IsReservedByTimeline = true,
                    DegradePlanActive = problem.IsDegradePlanRequired
                },
                DegradeStrategy = problem.IsDegradePlanRequired && hasConditionalBranch
                    ? DegradePlanStrategy.MinimaxMidpointStance
                    : DegradePlanStrategy.None,
                EarlyDepartureAdvanceSec = 0f,
                MoveStartPonrSec = moveStartPonrSec,
                RequiredSprintOverlapSec = reqOverlap,
                WalkOnlySlackSec = walkOnlySlack,
                SprintSlackSec = sprintSlack,
                BreaksReservationLock = false,
                MustInterruptCast = false,
                RecommendedMobilitySkillIndex = -1,
                RecommendedMobilityActionId = 0,
                RecommendedMobilityLandingXZ = targetXZ,
                IsReachable = walkOnlySlack >= -1e-4f || currentCurveSlack >= -1e-4f
            };
        }

        // 7. 若疾跑可用且足以完成位移：正常签发疾跑指令（若 MandatoryHard 破锁且后续 <60s 另有硬窗，则标记降级预警）。
        if (canUseNewSprint && reachableWithNewSprint && sprintSlack >= -1e-4f)
        {
            var breaksLock = isReservedByTimeline && effectivePriority == SprintDirectivePriority.MandatoryHard;
            var triggersFutureDegrade = problem.IsDegradePlanRequired
                || (breaksLock && float.IsFinite(problem.NextMandatorySprintInSec) && problem.NextMandatorySprintInSec < SprintCooldownSec);
            var mustInterrupt = effectivePriority == SprintDirectivePriority.MandatoryHard
                && problem.IsCasting
                && (nowSec >= ponrSec - HardPonrCancelLeadSec || nowSec + problem.RemainingCastSec > moveStartPonrSec);

            return new SprintKinematicPlan
            {
                Directive = new SprintPlanDirective
                {
                    IsRequired = true,
                    Priority = effectivePriority,
                    EarliestTriggerSec = earliestTriggerSec,
                    PonrSec = ponrSec,
                    TriggerPointXZ = startXZ,
                    IsReservedByTimeline = isReservedByTimeline,
                    DegradePlanActive = triggersFutureDegrade
                },
                DegradeStrategy = triggersFutureDegrade && hasConditionalBranch
                    ? DegradePlanStrategy.MinimaxMidpointStance
                    : DegradePlanStrategy.None,
                EarlyDepartureAdvanceSec = 0f,
                MoveStartPonrSec = moveStartPonrSec,
                RequiredSprintOverlapSec = reqOverlap,
                WalkOnlySlackSec = walkOnlySlack,
                SprintSlackSec = sprintSlack,
                BreaksReservationLock = breaksLock,
                MustInterruptCast = mustInterrupt,
                RecommendedMobilitySkillIndex = -1,
                RecommendedMobilityActionId = 0,
                RecommendedMobilityLandingXZ = targetXZ,
                IsReachable = true
            };
        }

        // 8. 疾跑不可用（CD 中 / 已破锁消耗）或纯疾跑亦不可达 → 自动激活 SprintUnavailable_DegradePlan！
        var mobilityIdx = FindBestMobilitySkill(problem, startXZ, targetXZ, availWindow, out var mobilityLanding);
        var hasMobilityJump = mobilityIdx >= 0;
        var canRescueByEarlyStart = (availWindow + DefaultDegradeEarlyAdvanceSec) * v0 >= distanceYalms - 1e-3f;

        DegradePlanStrategy strategy;
        float earlyAdvance = 0f;
        if (hasMobilityJump && problem.IsCasting)
        {
            strategy = DegradePlanStrategy.CombinedEarlyAndJump;
            earlyAdvance = DefaultDegradeEarlyAdvanceSec;
        }
        else if (hasMobilityJump)
        {
            strategy = DegradePlanStrategy.MobilityMacroJump;
        }
        else if (hasConditionalBranch)
        {
            strategy = DegradePlanStrategy.MinimaxMidpointStance;
            earlyAdvance = canRescueByEarlyStart ? DefaultDegradeEarlyAdvanceSec : 0f;
        }
        else
        {
            strategy = DegradePlanStrategy.EarlyDepartureInterruptCast;
            earlyAdvance = DefaultDegradeEarlyAdvanceSec;
        }

        var degradeReachable = hasMobilityJump || currentCurveSlack >= -1e-4f || canRescueByEarlyStart;
        var degradeInterruptCast = problem.IsCasting && (physicallyNeedsSprint || !hasMobilityJump);

        return new SprintKinematicPlan
        {
            Directive = new SprintPlanDirective
            {
                IsRequired = false,
                Priority = effectivePriority,
                EarliestTriggerSec = nowSec,
                PonrSec = ponrSec,
                TriggerPointXZ = startXZ,
                IsReservedByTimeline = isReservedByTimeline,
                DegradePlanActive = true
            },
            DegradeStrategy = strategy,
            EarlyDepartureAdvanceSec = earlyAdvance,
            MoveStartPonrSec = moveStartPonrSec,
            RequiredSprintOverlapSec = reqOverlap,
            WalkOnlySlackSec = walkOnlySlack,
            SprintSlackSec = sprintSlack,
            BreaksReservationLock = false,
            MustInterruptCast = degradeInterruptCast,
            RecommendedMobilitySkillIndex = mobilityIdx,
            RecommendedMobilityActionId = hasMobilityJump ? problem.MobilitySkills[mobilityIdx].ActionId : 0u,
            RecommendedMobilityLandingXZ = hasMobilityJump ? mobilityLanding : targetXZ,
            IsReachable = degradeReachable
        };
    }

    /// <summary>
    /// 在就绪的 <see cref="MobilitySkillSnapshot"/> 中按确定性优先顺序筛选最佳 Macro-Jump 位移技能。
    /// </summary>
    public static int FindBestMobilitySkill(
        MultiStagePlanProblem problem,
        Vector2 startXZ,
        Vector2 targetXZ,
        float availableWindowSec,
        out Vector2 resolvedLandingXZ)
    {
        resolvedLandingXZ = targetXZ;
        var bestIdx = -1;
        var bestCost = float.PositiveInfinity;
        var bestLanding = targetXZ;
        var count = Math.Clamp(problem.MobilitySkillCount, 0, MultiStagePlanProblem.MaxMobilitySkills);
        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : DefaultNormalSpeedYalmsPerSec;

        for (var i = 0; i < count; i++)
        {
            ref readonly var skill = ref problem.MobilitySkills[i];
            if (!skill.CanBridge(startXZ, targetXZ, out var landing))
                continue;

            if (!problem.Arena.ContainsPlayer(landing))
                continue;

            var remDist = Vector2.Distance(landing, targetXZ);
            var totalTime = MathF.Max(0.05f, skill.TravelDurationSec) + (remDist / v0);
            if (totalTime > availableWindowSec + 1e-4f)
                continue;

            // 优先选可忽略中间 AOE、落点更近、耗时更短的技能，ActionId 作为规范破对称键。
            var cost = totalTime + (remDist * 0.5f) + (skill.IgnoresIntermediateHazards ? 0f : 0.25f);
            if (cost < bestCost - 1e-5f
                || (MathF.Abs(cost - bestCost) <= 1e-5f && bestIdx >= 0 && skill.ActionId < problem.MobilitySkills[bestIdx].ActionId))
            {
                bestCost = cost;
                bestIdx = i;
                bestLanding = landing;
            }
        }

        if (bestIdx >= 0)
            resolvedLandingXZ = bestLanding;
        return bestIdx;
    }

    /// <summary>
    /// 将 Layer 4 产出的 <see cref="SprintPlanDirective"/> 转换为宿主调度器可消费的非阻塞 <see cref="SprintScheduleRequest"/>。
    /// </summary>
    public static SprintScheduleRequest ToSprintScheduleRequest(
        in SprintPlanDirective directive,
        long nowMs,
        float nowSec,
        float deadlineSec)
    {
        var earliestOffsetMs = (long)MathF.Round(MathF.Max(0f, directive.EarliestTriggerSec - nowSec) * 1000f);
        var ponrOffsetMs = (long)MathF.Round(MathF.Max(0f, directive.PonrSec - nowSec) * 1000f);
        var deadlineOffsetMs = (long)MathF.Round(MathF.Max(0f, deadlineSec - nowSec) * 1000f);

        var schedPriority = directive.Priority switch
        {
            SprintDirectivePriority.MandatoryHard => SprintSchedulePriority.MandatoryHard,
            SprintDirectivePriority.ContingencySafety => SprintSchedulePriority.ContingencySafety,
            _ => SprintSchedulePriority.UptimeOptimization
        };

        var earliestMs = nowMs + earliestOffsetMs;
        var ponrMs = Math.Max(earliestMs, nowMs + ponrOffsetMs);
        var deadlineMs = Math.Max(ponrMs, nowMs + deadlineOffsetMs);

        return new SprintScheduleRequest(
            EarliestMs: earliestMs,
            PonrMs: ponrMs,
            DeadlineMs: deadlineMs,
            Priority: schedPriority,
            Source: "trust-v2-planner");
    }
}
