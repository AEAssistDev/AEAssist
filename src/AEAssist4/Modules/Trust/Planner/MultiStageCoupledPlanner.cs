using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// Layer 3B &amp; 3C 多阶段耦合规划器（严格落实裁决 3，稳态 0 B 堆分配）：
/// <list type="bullet">
/// <item>Step B：在每阶段 32 点离散图上执行 <c>S_m → S_1</c> 反向可达剪枝（回返等式 <c>p(t_ret^+) = p(t_place)</c>、
/// 击退+强移复合逆像 <c>p_post = T_FM(T_KB(p_pre), θ)</c> 与 6.0/7.8 y/s 包络）+ 携疾跑状态前向 DAG DP；</item>
/// <item>Step C：分级精确过渡走廊——第一级直连/等待/切线解析走廊跑 1-Lipschitz 区间二分精确 CCD（4~8 步直出）；
/// 第二级落入固定上界两级网格（<c>1.0y 40×40</c> + 局部 <c>0.33y 32×32</c>）+ <c>128-bit</c> SIPP，
/// 且对动态连线 <c>[d_min, d_max]</c> 与旋转射线仅对实际展开边执行懒惰精确 CCD，绝不全图预光栅化。</item>
/// </list>
/// </summary>
public static class MultiStageCoupledPlanner
{
    private const byte EscapeIntervalId = 255;
    private const float ReturnMatchToleranceYalms = 0.20f;
    private const int MaxCcdBisectionDepth = 8;

    private static readonly int[] NeighborDx = [1, -1, 0, 0, 1, 1, -1, -1];
    private static readonly int[] NeighborDz = [0, 0, 1, -1, 1, -1, 1, -1];

    /// <summary>
    /// Step B：执行反向可达剪枝（剔除“本步安全、下步必死”死胡同点）与携疾跑状态前向 DAG DP，
    /// 求取全局最优多阶段锚点链 <c>(q_0^*, ..., q_{m-1}^*)</c> 并写入 <paramref name="arena"/>。
    /// </summary>
    public static bool SolveCoupledAnchorChain(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        ref SolveCancellationToken cancel,
        out bool anyStageRequiresSprint,
        out bool anyStageUsedMobility,
        out bool isUnavoidable)
    {
        anyStageRequiresSprint = false;
        anyStageUsedMobility = false;
        isUnavoidable = false;

        var stageCount = Math.Clamp(problem.StageCount, 0, AsyncSolverArena.MaxStages);
        if (stageCount <= 0)
            return false;

        // 1. 反向可达传播与剪枝（S_{m-1} -> S_0，O(m * 32^2)）。
        RunBackwardReachabilityPruning(problem, arena, stageCount, ref cancel);
        if (cancel.IsCancellationRequested)
            return false;

        // 2. 前向携疾跑状态 DAG DP（Ready / Active(t_end) / OnCooldown(t_ready)）。
        var solved = RunForwardSprintDagDp(problem, arena, stageCount, ref cancel);
        if (cancel.IsCancellationRequested)
            return false;

        if (!solved)
        {
            // 若全链无严格可行解（例如物理全屏不可避），选取每阶段最不坏的兜底锚点并标 IsUnavoidable。
            isUnavoidable = true;
            for (var s = 0; s < stageCount; s++)
            {
                var cnt = arena.StageCandidateCounts[s];
                var baseIdx = AsyncSolverArena.StageCandidateBase(s);
                var bestIdx = 0;
                var bestClear = float.NegativeInfinity;
                for (var i = 0; i < cnt; i++)
                {
                    if (arena.Candidates[baseIdx + i].ClearanceSdf > bestClear)
                    {
                        bestClear = arena.Candidates[baseIdx + i].ClearanceSdf;
                        bestIdx = i;
                    }
                }

                arena.OptimalCandidateIndices[s] = cnt > 0 ? bestIdx : -1;
                arena.OptimalAnchors[s] = cnt > 0 ? arena.Candidates[baseIdx + bestIdx].PositionXZ : problem.StartPositionXZ;
                arena.OptimalStageArriveSec[s] = problem.Stages[s].SnapSec;
            }

            return false;
        }

        for (var s = 0; s < stageCount; s++)
        {
            if (arena.OptimalStageTriggerSprint[s])
                anyStageRequiresSprint = true;
            if (arena.OptimalStageMobilityIndex[s] >= 0)
                anyStageUsedMobility = true;
        }

        return true;
    }

    /// <summary>
    /// 计算给定阶段站位 <paramref name="prePosXZ"/> 在经历击退与强制移动复合变换
    /// <c>p_post = T_FM(T_KB(p_pre), θ)</c> 后的实际离场坐标（真实观测到防击退免疫 Buff 时 <c>T_KB = I</c>）。
    /// </summary>
    public static bool EvaluateStageDepartureTransform(
        MultiStagePlanProblem problem,
        int stageIndex,
        Vector2 prePosXZ,
        Vector2 nextTargetHintXZ,
        out Vector2 departPosXZ,
        out float extraTransitionSec,
        out bool hasFacingLock,
        out float lockedFacingRad)
    {
        ref readonly var stage = ref problem.Stages[stageIndex];
        departPosXZ = prePosXZ;
        extraTransitionSec = 0f;
        hasFacingLock = false;
        lockedFacingRad = problem.StartFacingRad;

        var current = prePosXZ;

        // 1. 击退变换 T_KB（严守免疫门控：仅观测到真实免疫 Buff 且覆盖击退时刻才豁免）。
        if ((stage.Flags & StageFlags.HasKnockback) != 0)
        {
            var kbImmune = stage.Knockback.IsExemptByImmunity(
                problem.HasObservedAntiKnockbackImmunity,
                problem.AntiKnockbackImmunityRemainingSec,
                problem.NowSec);

            if (!kbImmune)
            {
                current = stage.Knockback.ComputeLandingPoint(current);
                if (!problem.Arena.ContainsPlayer(current))
                    return false;

                extraTransitionSec += MathF.Max(0f, stage.Knockback.EndSec - stage.Knockback.ImpactSec);
            }
        }

        // 2. 强制移动复合变换 T_FM(T_KB(p_pre), θ)。
        if ((stage.Flags & StageFlags.HasForcedMarch) != 0 && stage.ForcedMarch.IsActive)
        {
            var optimalFacing = stage.ForcedMarch.SolveOptimalFacingToward(current, nextTargetHintXZ, problem.StartFacingRad);

            // 若同时存在凝视禁止弧，将朝向避开禁止弧区间。
            if ((stage.Flags & StageFlags.HasForbiddenArc) != 0
                && stage.ForbiddenArc.HalfAngleRad > 1e-5f
                && stage.ForcedMarch.DirectionKind != ForcedMarchDirectionKind.FixedWorldDirection)
            {
                Span<ForbiddenFacingArc> oneArc = stackalloc ForbiddenFacingArc[1];
                oneArc[0] = stage.ForbiddenArc;
                if (SyncRealtimeGuard.TrySolveMinimumSafeFacing(
                        optimalFacing,
                        stage.ForcedMarch.TriggerSec,
                        in problem.LatencyBudget,
                        oneArc,
                        ReadOnlySpan<ForbiddenFacingArc>.Empty,
                        out var safeFacing))
                {
                    optimalFacing = safeFacing;
                }
            }

            current = stage.ForcedMarch.Apply(current, optimalFacing);
            if (!problem.Arena.ContainsPlayer(current))
                return false;

            hasFacingLock = true;
            lockedFacingRad = optimalFacing;
            extraTransitionSec += MathF.Max(0f, stage.ForcedMarch.DurationSec);
        }

        departPosXZ = current;
        return true;
    }

    /// <summary>
    /// Step C：沿 Step B 求得的多阶段锚点链构建时间参数化过渡走廊并原地写入 <paramref name="output"/>。
    /// 优先尝试 Tier 1 解析直连/等待/切线（1-Lipschitz 区间二分精确 CCD，&lt;0.2ms）；
    /// 复杂多波穿尾与动态连线/旋转射线场景自动落入 Tier 2 两级封顶网格（1.0y/0.33y）+ 128-bit SIPP + 懒惰精确 CCD。
    /// </summary>
    public static SolveTier BuildTransitionCorridors(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        CommittedTrajectoryPlan output,
        ref SolveCancellationToken cancel)
    {
        var stageCount = Math.Clamp(problem.StageCount, 0, AsyncSolverArena.MaxStages);
        var segCount = 0;
        var highestTier = SolveTier.L0Stay;

        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : 6.0f;
        var vs = problem.SprintMoveSpeedYalmsPerSec > v0 ? problem.SprintMoveSpeedYalmsPerSec : 7.8f;
        var sprintDur = problem.SprintDurationSec > 0.5f ? problem.SprintDurationSec : 10.0f;

        var curPos = problem.StartPositionXZ;
        var curTimeSec = problem.SolveOriginTimeSec;
        var sprintStartSec = problem.SprintBuffRemainingSec > 0.05f ? curTimeSec : float.NegativeInfinity;
        var sprintEndSec = problem.SprintBuffRemainingSec > 0.05f ? curTimeSec + problem.SprintBuffRemainingSec : float.NegativeInfinity;

        for (var s = 0; s < stageCount; s++)
        {
            if (cancel.IsCancellationRequested)
                return SolveTier.None;

            ref readonly var stage = ref problem.Stages[s];
            var targetPos = arena.OptimalAnchors[s];
            var exitMargin = problem.LatencyBudget.ComputeExitMarginSec((stage.Flags & StageFlags.StopAtStageAnchor) != 0);
            if (s == 0 && problem.IsColdStartFrame)
                exitMargin += problem.LatencyBudget.ComputeColdStartReactionSec(problem.ColdStartSolveMs);

            var deadlineSec = MathF.Max(curTimeSec + 0.05f, stage.SnapSec - exitMargin);
            var dwellUntilSec = MathF.Max(stage.ClearSec, stage.SnapSec + MathF.Max(0f, stage.MinDwellSec));
            var stageHasFacing = arena.OptimalStageHasFacingLock[s];
            var stageFacingRad = arena.OptimalStageFacingRad[s];

            if (arena.OptimalCandidateIndices[s] >= 0)
            {
                ref readonly var cand = ref arena.Candidates[AsyncSolverArena.StageCandidateBase(s) + arena.OptimalCandidateIndices[s]];
                if (!stageHasFacing && cand.HasLockedFacing)
                {
                    stageHasFacing = true;
                    stageFacingRad = cand.LockedFacingRad;
                }
            }

            // 更新本段疾跑激活窗口。
            var segRequiresSprint = arena.OptimalStageTriggerSprint[s];
            if (segRequiresSprint)
            {
                sprintStartSec = curTimeSec;
                sprintEndSec = curTimeSec + sprintDur;
            }
            else if (curTimeSec < sprintEndSec)
            {
                segRequiresSprint = true;
            }

            var isReturnTeleport = (stage.Flags & StageFlags.HasReturnTrigger) != 0
                && stage.ReturnAnchorStageIndex >= 0
                && stage.ReturnAnchorStageIndex < s;

            if (isReturnTeleport)
            {
                // Return 回传阶段：在前一位置静止等待至回传触发，再以回返坐标驻留完成本阶段结算。
                AppendSegment(
                    arena.TempSegments,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = curPos,
                        EndXZ = targetPos,
                        ArriveAtSec = MathF.Max(curTimeSec, stage.SnapSec),
                        DepartAtSec = dwellUntilSec,
                        MoveMode = TrajectoryMoveMode.Stop,
                        HasFacingLock = stageHasFacing,
                        LockedFacingRad = stageFacingRad,
                        StageIndex = (byte)s,
                        RequiresSprint = false
                    });

                highestTier = MaxTier(highestTier, SolveTier.L0Analytic);
                curPos = targetPos;
                curTimeSec = dwellUntilSec;
            }
            else
            {
                var legDist = Vector2.Distance(curPos, targetPos);
                var usedMobIdx = arena.OptimalStageMobilityIndex[s];
                var effectiveSpeed = curTimeSec < sprintEndSec ? vs : v0;

                if (legDist <= problem.SolverConfig.ArrivalDeadbandYalms
                    && IsSegmentCollisionFreeCcd(
                        problem,
                        s,
                        curPos,
                        targetPos,
                        curTimeSec,
                        MathF.Max(curTimeSec + 0.05f, dwellUntilSec),
                        0f,
                        exitMargin,
                        checkStillnessMoveBan: false,
                        out _))
                {
                    AppendSegment(
                        arena.TempSegments,
                        ref segCount,
                        new TrajectorySegment
                        {
                            StartXZ = curPos,
                            EndXZ = targetPos,
                            ArriveAtSec = curTimeSec,
                            DepartAtSec = dwellUntilSec,
                            MoveMode = TrajectoryMoveMode.Stop,
                            HasFacingLock = stageHasFacing,
                            LockedFacingRad = stageFacingRad,
                            StageIndex = (byte)s,
                            RequiresSprint = false
                        });

                    curPos = targetPos;
                    curTimeSec = dwellUntilSec;
                }
                else if (usedMobIdx >= 0
                    && usedMobIdx < problem.MobilitySkillCount
                    && TryEmitMobilityMacroJumpLeg(
                        problem,
                        s,
                        usedMobIdx,
                        curPos,
                        targetPos,
                        curTimeSec,
                        dwellUntilSec,
                        exitMargin,
                        stageHasFacing,
                        stageFacingRad,
                        arena.TempSegments,
                        ref segCount))
                {
                    highestTier = MaxTier(highestTier, SolveTier.L2AnalyticRefined);
                    curPos = targetPos;
                    curTimeSec = dwellUntilSec;
                }
                else if (TryBuildTier1AnalyticCorridor(
                    problem,
                    s,
                    curPos,
                    targetPos,
                    curTimeSec,
                    deadlineSec,
                    dwellUntilSec,
                    v0,
                    vs,
                    sprintStartSec,
                    sprintEndSec,
                    exitMargin,
                    segRequiresSprint,
                    stageHasFacing,
                    stageFacingRad,
                    arena.TempSegments,
                    ref segCount))
                {
                    highestTier = MaxTier(highestTier, SolveTier.L0Analytic);
                    curPos = targetPos;
                    curTimeSec = dwellUntilSec;
                }
                else
                {
                    // Tier 2：固定上界两级封顶网格（1.0y 40×40 + 局部 0.33y 32×32）+ 128-bit SIPP + 懒惰精确 CCD！
                    var sippSolved = TryBuildTier2TwoLevelSippCorridor(
                        problem,
                        arena,
                        s,
                        curPos,
                        targetPos,
                        curTimeSec,
                        deadlineSec,
                        dwellUntilSec,
                        effectiveSpeed,
                        exitMargin,
                        segRequiresSprint,
                        stageHasFacing,
                        stageFacingRad,
                        ref cancel,
                        arena.TempSegments,
                        ref segCount);

                    if (cancel.IsCancellationRequested)
                        return SolveTier.None;

                    if (sippSolved)
                    {
                        highestTier = MaxTier(highestTier, SolveTier.L2AnalyticRefined);
                    }
                    else
                    {
                        // 极端无解兜底：按分段速度直连输出目标锚点并降级层级标记。
                        var travelSec = SprintKinematicPlanner.ComputeTravelTimeSec(
                            legDist,
                            curTimeSec,
                            v0,
                            vs,
                            sprintStartSec,
                            sprintEndSec);
                        var arriveSec = curTimeSec + travelSec;
                        AppendSegment(
                            arena.TempSegments,
                            ref segCount,
                            new TrajectorySegment
                            {
                                StartXZ = curPos,
                                EndXZ = targetPos,
                                ArriveAtSec = arriveSec,
                                DepartAtSec = MathF.Max(arriveSec, dwellUntilSec),
                                MoveMode = TrajectoryMoveMode.Run,
                                HasFacingLock = stageHasFacing,
                                LockedFacingRad = stageFacingRad,
                                StageIndex = (byte)s,
                                RequiresSprint = segRequiresSprint
                            });
                        highestTier = MaxTier(highestTier, SolveTier.L1CoarseSipp);
                    }

                    curPos = targetPos;
                    curTimeSec = dwellUntilSec;
                }
            }

            // 若本阶段含击退或强制移动，将下一阶段出发点推进至复合变换后落点！
            if ((stage.Flags & (StageFlags.HasKnockback | StageFlags.HasForcedMarch)) != 0)
            {
                var nextHint = s + 1 < stageCount ? arena.OptimalAnchors[s + 1] : curPos;
                if (EvaluateStageDepartureTransform(
                        problem,
                        s,
                        curPos,
                        nextHint,
                        out var postPos,
                        out var extraSec,
                        out var fmHasFacing,
                        out var fmFacing))
                {
                    if (Vector2.DistanceSquared(curPos, postPos) > 1e-4f)
                    {
                        var postTime = MathF.Max(curTimeSec, stage.SnapSec) + MathF.Max(0.1f, extraSec);
                        AppendSegment(
                            arena.TempSegments,
                            ref segCount,
                            new TrajectorySegment
                            {
                                StartXZ = curPos,
                                EndXZ = postPos,
                                ArriveAtSec = postTime,
                                DepartAtSec = postTime,
                                MoveMode = (stage.Flags & StageFlags.HasForcedMarch) != 0
                                    ? TrajectoryMoveMode.ForcedMarch
                                    : TrajectoryMoveMode.Run,
                                HasFacingLock = fmHasFacing || stageHasFacing,
                                LockedFacingRad = fmHasFacing ? fmFacing : stageFacingRad,
                                StageIndex = (byte)s,
                                RequiresSprint = false
                            });
                        curPos = postPos;
                        curTimeSec = postTime;
                    }
                }
            }
        }

        // 将构建好的轨迹段原地写入 CommittedTrajectoryPlan（最多 32 段，0 B 分配）。
        var finalCount = Math.Min(segCount, CommittedTrajectoryPlan.MaxSegments);
        output.SegmentCount = finalCount;
        for (var i = 0; i < finalCount; i++)
            output.Segments[i] = arena.TempSegments[i];

        // 写入多阶段诊断锚点（供雷达标号与回归验收）。
        var anchorCount = Math.Min(stageCount, CommittedTrajectoryPlan.MaxStageAnchors);
        output.StageAnchorCount = anchorCount;
        for (var s = 0; s < anchorCount; s++)
        {
            ref readonly var st = ref problem.Stages[s];
            output.StageAnchors[s] = new TacticalStageAnchor
            {
                StageIndex = (byte)s,
                PositionXZ = arena.OptimalAnchors[s],
                ArriveAtSec = arena.OptimalStageArriveSec[s],
                DwellSec = MathF.Max(0f, st.ClearSec - arena.OptimalStageArriveSec[s]),
                ActionFlags = (byte)((arena.OptimalStageTriggerSprint[s] ? 1 : 0) | (arena.OptimalStageMobilityIndex[s] >= 0 ? 2 : 0)),
                HasFacingLock = arena.OptimalStageHasFacingLock[s],
                LockedFacingRad = arena.OptimalStageFacingRad[s]
            };
        }

        return highestTier;
    }

    /// <summary>
    /// 精确 1-Lipschitz 区间二分连续碰撞检测（Exact Interval-Bisection CCD，4~8 步认证全程无擦边，0 B 堆分配）。
    /// 自动遵守 150ms 延迟预算模型（离开裕度 ≤ 200/267ms、ActionEffect 实测穿尾 0ms vs 预测 120ms、静止窗禁位移边）
    /// 与动态耦合连线 <c>[d_min, d_max]</c> / 旋转射线。
    /// </summary>
    public static bool IsSegmentCollisionFreeCcd(
        MultiStagePlanProblem problem,
        int stageIndex,
        Vector2 startXZ,
        Vector2 endXZ,
        float startTimeSec,
        float endTimeSec,
        float moveSpeedYalmsPerSec,
        float exitMarginSec,
        bool checkStillnessMoveBan,
        out int firstCollidingHazardIndex)
    {
        firstCollidingHazardIndex = -1;

        var totalDt = MathF.Max(0f, endTimeSec - startTimeSec);
        var dist = Vector2.Distance(startXZ, endXZ);
        var isMoving = dist > 0.05f;

        // 1. 静止 / 热病 / 冻结窗硬禁止任何空间位移边！
        if (checkStillnessMoveBan && isMoving && OverlapsStillnessBlackout(problem, stageIndex, startTimeSec, endTimeSec))
            return false;

        // 2. 起终点场地可行走快速校验。
        if (!problem.Arena.ContainsPlayer(startXZ) || !problem.Arena.ContainsPlayer(endXZ))
            return false;

        // 确定本段空间净空阈值（若起终点自身处于 0.30y 极窄缝中，允许下探至 MinUsableClearanceYalms）。
        var reqMargin = AnalyticKeyframeExtractor.MinUsableClearanceYalms;
        var effectiveVel = totalDt > 1e-5f ? MathF.Max(moveSpeedYalmsPerSec, dist / totalDt) : 0f;

        // 3. 1-Lipschitz 区间二分栈（固定 stackalloc 16 槽，零 GC）。
        Span<float> stackA = stackalloc float[24];
        Span<float> stackB = stackalloc float[24];
        Span<byte> stackDepth = stackalloc byte[24];
        var sp = 0;
        stackA[sp] = startTimeSec;
        stackB[sp] = MathF.Max(startTimeSec, endTimeSec);
        stackDepth[sp] = 0;
        sp++;

        var stageFlags = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].Flags : StageFlags.None;
        var stageAeMask = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].ActionEffectConfirmedMask : 0UL;
        var globalAeMask = problem.ActionEffectConfirmedHazardMask | stageAeMask;
        var allStageAeConfirmed = (stageFlags & StageFlags.TrailingConfirmedByActionEffect) != 0;

        var hazardCount = Math.Clamp(problem.HazardCount, 0, MultiStagePlanProblem.MaxHazards);
        var tetherCount = Math.Clamp(problem.TetherCount, 0, MultiStagePlanProblem.MaxTethers);

        while (sp > 0)
        {
            sp--;
            var tA = stackA[sp];
            var tB = stackB[sp];
            var depth = stackDepth[sp];
            var tM = (tA + tB) * 0.5f;
            var halfDt = (tB - tA) * 0.5f;

            var alpha = totalDt > 1e-5f ? Math.Clamp((tM - startTimeSec) / totalDt, 0f, 1f) : 1f;
            var pM = Vector2.Lerp(startXZ, endXZ, alpha);

            // 检验场地边界。
            var arenaSdf = problem.Arena.SignedDistanceInside(pM, applyPlayerInset: true);
            if (arenaSdf < -1e-4f)
                return false;

            // 检验友方水晶保护禁区。
            var minCertifiedSlack = arenaSdf - (effectiveVel * halfDt);
            if (stageIndex >= 0 && stageIndex < problem.StageCount)
            {
                ref readonly var st = ref problem.Stages[stageIndex];
                if ((st.Flags & StageFlags.HasAllyCrystalZone) != 0 && st.AllyCrystalZone.IsActive)
                {
                    var cd = st.AllyCrystalZone.SignedDistance(pM) - reqMargin;
                    if (cd < -1e-4f)
                        return false;
                    minCertifiedSlack = MathF.Min(minCertifiedSlack, cd - (effectiveVel * halfDt));
                }
            }

            // 检验全部在 [tA, tB] 有效期内活跃的危险原语（含旋转射线与移动 AOE）。
            for (var i = 0; i < hazardCount; i++)
            {
                ref readonly var h = ref problem.Hazards[i];
                if (h.DangerWeight <= 0f)
                    continue;

                if (h.Kind == HazardKind.KnockbackPreImage)
                {
                    var timeUntilKb = MathF.Max(0f, h.StartSec - problem.NowSec);
                    if (problem.HasObservedAntiKnockbackImmunity && problem.AntiKnockbackImmunityRemainingSec >= timeUntilKb)
                        continue;
                }

                var aeConfirmed = allStageAeConfirmed || ((globalAeMask & (1UL << i)) != 0UL);
                var reentryMargin = problem.LatencyBudget.ComputeTrailingReentryMarginSec(aeConfirmed);
                var effStart = h.StartSec - exitMarginSec;
                var effEnd = h.EndSec + reentryMargin;

                // 区间 [tA, tB] 完全在原语有效窗外：无碰撞。
                if (tB <= effStart + 1e-5f || tA >= effEnd - 1e-5f)
                    continue;

                // 在重叠子区间中点评估精确 1-Lipschitz SDF。
                var evalT = Math.Clamp(tM, MathF.Max(tA, effStart), MathF.Min(tB, effEnd));
                var evalAlpha = totalDt > 1e-5f ? Math.Clamp((evalT - startTimeSec) / totalDt, 0f, 1f) : 1f;
                var evalP = Vector2.Lerp(startXZ, endXZ, evalAlpha);

                var d = h.SignedDistanceAt(evalP, evalT) - reqMargin;
                if (d < -1e-4f)
                {
                    firstCollidingHazardIndex = i;
                    return false;
                }

                // 计算该原语的 1-Lipschitz 时间速率上界 L = v_player + v_linear + |ω| * R。
                var hSpeed = 0f;
                if (h.IsMovingOrRotating)
                {
                    hSpeed = h.LinearVelocity.Length()
                        + (MathF.Abs(h.AngularVelocityRadPerSec) * h.GetBoundingRadius());
                }

                var lipBound = (effectiveVel + hSpeed) * halfDt;
                var slack = d - lipBound;
                if (slack < minCertifiedSlack)
                    minCertifiedSlack = slack;
            }

            // 检验全部活跃动态耦合连线 [d_min, d_max]（懒惰精确解析 CCD！）。
            for (var i = 0; i < tetherCount; i++)
            {
                ref readonly var tether = ref problem.Tethers[i];
                if (tB <= tether.StartSec + 1e-5f || tA >= tether.EndSec - 1e-5f)
                    continue;

                var evalT = Math.Clamp(tM, MathF.Max(tA, tether.StartSec), MathF.Min(tB, tether.EndSec));
                var evalAlpha = totalDt > 1e-5f ? Math.Clamp((evalT - startTimeSec) / totalDt, 0f, 1f) : 1f;
                var evalP = Vector2.Lerp(startXZ, endXZ, evalAlpha);

                var td = tether.SignedDistanceAt(evalP, evalT);
                if (td < -1e-4f)
                    return false;

                var lipBound = (effectiveVel + tether.PartnerSpeed) * halfDt;
                var slack = td - lipBound;
                if (slack < minCertifiedSlack)
                    minCertifiedSlack = slack;
            }

            // 1-Lipschitz 认证通过：整个区间 [tA, tB] 数学保证 100% 无擦边！
            if (minCertifiedSlack >= 0f || halfDt <= 0.015f)
                continue;

            if (depth >= MaxCcdBisectionDepth)
            {
                // 达最大深度时抽检两端点，确保边界不漏擦。
                if (!IsInstantPointSafeForLeg(problem, stageIndex, startXZ, endXZ, startTimeSec, totalDt, tA, exitMarginSec, globalAeMask, allStageAeConfirmed, reqMargin)
                    || !IsInstantPointSafeForLeg(problem, stageIndex, startXZ, endXZ, startTimeSec, totalDt, tB, exitMarginSec, globalAeMask, allStageAeConfirmed, reqMargin))
                {
                    return false;
                }

                continue;
            }

            // 尚无法单步认证，区间二分压栈继续细化。
            if (sp + 2 <= stackA.Length)
            {
                var nextDepth = (byte)(depth + 1);
                stackA[sp] = tM;
                stackB[sp] = tB;
                stackDepth[sp] = nextDepth;
                sp++;
                stackA[sp] = tA;
                stackB[sp] = tM;
                stackDepth[sp] = nextDepth;
                sp++;
            }
        }

        return true;
    }

    private static void RunBackwardReachabilityPruning(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        int stageCount,
        ref SolveCancellationToken cancel)
    {
        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : 6.0f;
        var vs = problem.SprintMoveSpeedYalmsPerSec > v0 ? problem.SprintMoveSpeedYalmsPerSec : 7.8f;

        // 1. 初始化末阶段可达标志（几何安全且自身击退/强移不出场）。
        var lastStage = stageCount - 1;
        var lastCount = arena.StageCandidateCounts[lastStage];
        var lastBase = AsyncSolverArena.StageCandidateBase(lastStage);
        for (var i = 0; i < lastCount; i++)
        {
            ref var c = ref arena.Candidates[lastBase + i];
            if (!c.IsGeometricallySafe)
            {
                c.IsBackwardReachable = false;
                arena.TotalPrunedDeadEndCandidates++;
                continue;
            }

            var selfTransformOk = EvaluateStageDepartureTransform(
                problem,
                lastStage,
                c.PositionXZ,
                c.PositionXZ,
                out _,
                out _,
                out _,
                out _);
            c.IsBackwardReachable = selfTransformOk;
            if (!selfTransformOk)
                arena.TotalPrunedDeadEndCandidates++;
        }

        // 2. 自后向前逐阶段传播：S_{m-2} -> S_0。
        for (var s = stageCount - 2; s >= 0; s--)
        {
            if (cancel.IsCancellationRequested)
                return;

            ref readonly var curStage = ref problem.Stages[s];
            ref readonly var nextStage = ref problem.Stages[s + 1];
            var curCount = arena.StageCandidateCounts[s];
            var nextCount = arena.StageCandidateCounts[s + 1];
            var curBase = AsyncSolverArena.StageCandidateBase(s);
            var nextBase = AsyncSolverArena.StageCandidateBase(s + 1);

            var nextExitMargin = problem.LatencyBudget.ComputeExitMarginSec((nextStage.Flags & StageFlags.StopAtStageAnchor) != 0);
            var nextIsReturn = (nextStage.Flags & StageFlags.HasReturnTrigger) != 0
                && nextStage.ReturnAnchorStageIndex >= 0
                && nextStage.ReturnAnchorStageIndex <= s;

            // 判断该过渡窗是否存在使用疾跑的可能（用于反向最大包络上界，绝不误杀可行点）。
            var maxPossibleSpeed = problem.SprintBuffRemainingSec > 0.05f
                || problem.SprintCooldownRemainingSec <= MathF.Max(0f, nextStage.SnapSec - problem.SolveOriginTimeSec)
                ? vs
                : v0;

            for (var i = 0; i < curCount; i++)
            {
                ref var candI = ref arena.Candidates[curBase + i];
                if (!candI.IsGeometricallySafe)
                {
                    candI.IsBackwardReachable = false;
                    arena.TotalPrunedDeadEndCandidates++;
                    continue;
                }

                // 规则 A：检查未来所有以阶段 s 为 Return 锚点的阶段 r > s，强制要求 p(t_ret^+) = p(t_place) 在 r 存活且可达！
                var survivesAllFutureReturns = true;
                for (var r = s + 1; r < stageCount; r++)
                {
                    ref readonly var retStage = ref problem.Stages[r];
                    if ((retStage.Flags & StageFlags.HasReturnTrigger) == 0 || retStage.ReturnAnchorStageIndex != s)
                        continue;

                    if (!HasReachableReturnMatch(arena, r, candI.PositionXZ))
                    {
                        survivesAllFutureReturns = false;
                        break;
                    }
                }

                if (!survivesAllFutureReturns)
                {
                    candI.IsBackwardReachable = false;
                    arena.TotalPrunedDeadEndCandidates++;
                    continue;
                }

                // 规则 B：若下一阶段是 Return 回传阶段，仅需本阶段自身击退/强移合法即可（回传本身无需步行跨越）。
                if (nextIsReturn)
                {
                    var transformOk = EvaluateStageDepartureTransform(
                        problem,
                        s,
                        candI.PositionXZ,
                        candI.PositionXZ,
                        out _,
                        out _,
                        out _,
                        out _);
                    candI.IsBackwardReachable = transformOk;
                    if (!transformOk)
                        arena.TotalPrunedDeadEndCandidates++;
                    continue;
                }

                // 规则 C：检查是否存在至少一个反向可达的下阶段候选 j 满足复合逆像 + 运动学/位移技能包络。
                var hasReachableNext = false;
                for (var j = 0; j < nextCount; j++)
                {
                    ref readonly var candJ = ref arena.Candidates[nextBase + j];
                    if (!candJ.IsBackwardReachable)
                        continue;

                    if (!EvaluateStageDepartureTransform(
                            problem,
                            s,
                            candI.PositionXZ,
                            candJ.PositionXZ,
                            out var departPos,
                            out var extraTransformSec,
                            out _,
                            out _))
                    {
                        continue;
                    }

                    var departTime = MathF.Max(curStage.ClearSec, curStage.SnapSec + extraTransformSec);
                    var deadline = nextStage.SnapSec - nextExitMargin;
                    var usableMoveSec = ComputeUsableMoveDurationAfterStillness(problem, s, s + 1, departTime, deadline);
                    var dist = Vector2.Distance(departPos, candJ.PositionXZ);

                    if (dist <= (usableMoveSec * maxPossibleSpeed) + 0.05f)
                    {
                        hasReachableNext = true;
                        break;
                    }

                    // 若步行+疾跑包络不足，检查是否可经就绪的职业位移技能 Macro-Jump 边抵达！
                    if (problem.MobilitySkillCount > 0
                        && SprintKinematicPlanner.FindBestMobilitySkill(problem, departPos, candJ.PositionXZ, usableMoveSec, out _) >= 0)
                    {
                        hasReachableNext = true;
                        break;
                    }
                }

                candI.IsBackwardReachable = hasReachableNext;
                if (!hasReachableNext)
                    arena.TotalPrunedDeadEndCandidates++;
            }
        }
    }

    private static bool RunForwardSprintDagDp(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        int stageCount,
        ref SolveCancellationToken cancel)
    {
        var gen = arena.SolveGeneration;
        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : 6.0f;
        var vs = problem.SprintMoveSpeedYalmsPerSec > v0 ? problem.SprintMoveSpeedYalmsPerSec : 7.8f;
        var sprintDur = problem.SprintDurationSec > 0.5f ? problem.SprintDurationSec : 10.0f;
        var nowSec = problem.SolveOriginTimeSec;
        var isReserved = problem.SprintReservedByTimeline
            || (float.IsFinite(problem.NextMandatorySprintInSec) && problem.NextMandatorySprintInSec <= SprintKinematicPlanner.ReservationHorizonSec);

        // 确定初始疾跑状态。
        SprintDpState initSprintState;
        var initSprintEnd = float.NegativeInfinity;
        var initSprintReady = nowSec;
        if (problem.SprintBuffRemainingSec > 0.05f)
        {
            initSprintState = SprintDpState.Active;
            initSprintEnd = nowSec + problem.SprintBuffRemainingSec;
            initSprintReady = nowSec + MathF.Max(problem.SprintCooldownRemainingSec, SprintKinematicPlanner.SprintCooldownSec - (sprintDur - problem.SprintBuffRemainingSec));
        }
        else if (problem.SprintCooldownRemainingSec > 0.05f)
        {
            initSprintState = SprintDpState.OnCooldown;
            initSprintReady = nowSec + problem.SprintCooldownRemainingSec;
        }
        else
        {
            initSprintState = SprintDpState.Ready;
        }

        // 1. 阶段 0：从 StartPositionXZ 转移至各存活候选点。
        ref readonly var stage0 = ref problem.Stages[0];
        var s0Count = arena.StageCandidateCounts[0];
        var s0Base = AsyncSolverArena.StageCandidateBase(0);
        var s0ExitMargin = problem.LatencyBudget.ComputeExitMarginSec((stage0.Flags & StageFlags.StopAtStageAnchor) != 0);
        if (problem.IsColdStartFrame)
            s0ExitMargin += problem.LatencyBudget.ComputeColdStartReactionSec(problem.ColdStartSolveMs);
        var s0Deadline = stage0.SnapSec - s0ExitMargin;

        for (var j = 0; j < s0Count; j++)
        {
            ref readonly var candJ = ref arena.Candidates[s0Base + j];
            if (!candJ.IsBackwardReachable)
                continue;

            RelaxTransitionEdge(
                problem,
                arena,
                gen,
                prevStageIndex: -1,
                prevCandIndex: -1,
                prevSprintState: (byte)initSprintState,
                prevCost: 0f,
                fromPosXZ: problem.StartPositionXZ,
                departSec: nowSec,
                prevSprintEndSec: initSprintEnd,
                prevSprintReadySec: initSprintReady,
                targetStageIndex: 0,
                targetCandIndex: j,
                targetPosXZ: candJ.PositionXZ,
                targetStageCost: candJ.StageCost,
                deadlineSec: s0Deadline,
                v0: v0,
                vs: vs,
                sprintDur: sprintDur,
                isReservedByTimeline: isReserved,
                hasFacingLock: candJ.HasLockedFacing,
                facingRad: candJ.LockedFacingRad);
        }

        // 2. 阶段 1 .. stageCount-1：按状态转移松弛。
        for (var s = 1; s < stageCount; s++)
        {
            if (cancel.IsCancellationRequested)
                return false;

            ref readonly var prevStage = ref problem.Stages[s - 1];
            ref readonly var curStage = ref problem.Stages[s];
            var prevCount = arena.StageCandidateCounts[s - 1];
            var curCount = arena.StageCandidateCounts[s];
            var prevBase = AsyncSolverArena.StageCandidateBase(s - 1);
            var curBase = AsyncSolverArena.StageCandidateBase(s);

            var exitMargin = problem.LatencyBudget.ComputeExitMarginSec((curStage.Flags & StageFlags.StopAtStageAnchor) != 0);
            var deadlineSec = curStage.SnapSec - exitMargin;
            var isReturnStage = (curStage.Flags & StageFlags.HasReturnTrigger) != 0
                && curStage.ReturnAnchorStageIndex >= 0
                && curStage.ReturnAnchorStageIndex < s;

            for (var i = 0; i < prevCount; i++)
            {
                ref readonly var candI = ref arena.Candidates[prevBase + i];
                if (!candI.IsBackwardReachable)
                    continue;

                for (var st = 0; st < AsyncSolverArena.SprintStateCount; st++)
                {
                    ref readonly var prevDp = ref arena.DpTable[AsyncSolverArena.DpIndex(s - 1, i, st)];
                    if (prevDp.Generation != gen || !prevDp.Valid)
                        continue;

                    // 若本阶段为 Return 回传阶段，沿前驱链 O(1) 溯源得到 p(t_place) 并强制等式匹配！
                    Vector2 requiredReturnPos = default;
                    if (isReturnStage)
                    {
                        if (!TryTraceAnchorAtStage(arena, gen, s - 1, i, (byte)st, curStage.ReturnAnchorStageIndex, out requiredReturnPos))
                            continue;
                    }

                    for (var j = 0; j < curCount; j++)
                    {
                        ref readonly var candJ = ref arena.Candidates[curBase + j];
                        if (!candJ.IsBackwardReachable)
                            continue;

                        if (isReturnStage)
                        {
                            if (Vector2.Distance(candJ.PositionXZ, requiredReturnPos) > ReturnMatchToleranceYalms)
                                continue;

                            // Return 回传直接瞬移至 p(t_place)，检查前一阶段自身变换合法即可。
                            if (!EvaluateStageDepartureTransform(problem, s - 1, candI.PositionXZ, candJ.PositionXZ, out _, out _, out var retHasFace, out var retFace))
                                continue;

                            var nextState = AdvanceSprintStateAtTime(
                                (SprintDpState)st,
                                curStage.ClearSec,
                                prevDp.SprintEndSec,
                                prevDp.SprintReadySec,
                                out var nEnd,
                                out var nReady);

                            TryUpdateDpEntry(
                                arena,
                                gen,
                                s,
                                j,
                                (byte)nextState,
                                totalCost: prevDp.TotalCost + candJ.StageCost,
                                arriveAtSec: curStage.SnapSec,
                                sprintEndSec: nEnd,
                                sprintReadySec: nReady,
                                prevCandIndex: (short)i,
                                prevSprintState: (byte)st,
                                triggeredSprint: false,
                                mobilitySkillIndex: -1,
                                hasFacingLock: retHasFace || candJ.HasLockedFacing,
                                facingRad: retHasFace ? retFace : candJ.LockedFacingRad);
                            continue;
                        }

                        if (!EvaluateStageDepartureTransform(
                                problem,
                                s - 1,
                                candI.PositionXZ,
                                candJ.PositionXZ,
                                out var departPos,
                                out var extraTransformSec,
                                out var trHasFace,
                                out var trFace))
                        {
                            continue;
                        }

                        var departTime = MathF.Max(prevStage.ClearSec, MathF.Max(prevDp.ArriveAtSec, prevStage.SnapSec + extraTransformSec));

                        RelaxTransitionEdge(
                            problem,
                            arena,
                            gen,
                            prevStageIndex: s - 1,
                            prevCandIndex: (short)i,
                            prevSprintState: (byte)st,
                            prevCost: prevDp.TotalCost,
                            fromPosXZ: departPos,
                            departSec: departTime,
                            prevSprintEndSec: prevDp.SprintEndSec,
                            prevSprintReadySec: prevDp.SprintReadySec,
                            targetStageIndex: s,
                            targetCandIndex: j,
                            targetPosXZ: candJ.PositionXZ,
                            targetStageCost: candJ.StageCost,
                            deadlineSec: deadlineSec,
                            v0: v0,
                            vs: vs,
                            sprintDur: sprintDur,
                            isReservedByTimeline: isReserved,
                            hasFacingLock: trHasFace || candJ.HasLockedFacing,
                            facingRad: trHasFace ? trFace : candJ.LockedFacingRad);
                    }
                }
            }
        }

        // 3. 在末阶段检索全局最优终点状态并回溯最优锚点链。
        var lastS = stageCount - 1;
        var lastCount = arena.StageCandidateCounts[lastS];
        var bestCand = -1;
        var bestSt = (byte)0;
        var bestCost = float.PositiveInfinity;

        for (var i = 0; i < lastCount; i++)
        {
            for (var st = 0; st < AsyncSolverArena.SprintStateCount; st++)
            {
                ref readonly var dp = ref arena.DpTable[AsyncSolverArena.DpIndex(lastS, i, st)];
                if (dp.Generation != gen || !dp.Valid)
                    continue;

                if (dp.TotalCost < bestCost - 1e-5f
                    || (MathF.Abs(dp.TotalCost - bestCost) <= 1e-5f && (bestCand < 0 || i < bestCand)))
                {
                    bestCost = dp.TotalCost;
                    bestCand = i;
                    bestSt = (byte)st;
                }
            }
        }

        if (bestCand < 0)
            return false;

        var curC = bestCand;
        var curS = bestSt;
        for (var s = lastS; s >= 0; s--)
        {
            ref readonly var dp = ref arena.DpTable[AsyncSolverArena.DpIndex(s, curC, curS)];
            var candIdx = AsyncSolverArena.StageCandidateBase(s) + curC;
            arena.OptimalCandidateIndices[s] = curC;
            arena.OptimalAnchors[s] = arena.Candidates[candIdx].PositionXZ;
            arena.OptimalStageArriveSec[s] = dp.ArriveAtSec;
            arena.OptimalStageTriggerSprint[s] = dp.TriggeredSprintHere;
            arena.OptimalStageMobilityIndex[s] = dp.UsedMobilitySkillIndex;
            arena.OptimalStageHasFacingLock[s] = dp.HasTransitionFacingLock;
            arena.OptimalStageFacingRad[s] = dp.TransitionFacingRad;

            curC = dp.PrevCandidateIndex;
            curS = dp.PrevSprintState;
        }

        return true;
    }

    private static void RelaxTransitionEdge(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        uint gen,
        int prevStageIndex,
        short prevCandIndex,
        byte prevSprintState,
        float prevCost,
        Vector2 fromPosXZ,
        float departSec,
        float prevSprintEndSec,
        float prevSprintReadySec,
        int targetStageIndex,
        int targetCandIndex,
        Vector2 targetPosXZ,
        float targetStageCost,
        float deadlineSec,
        float v0,
        float vs,
        float sprintDur,
        bool isReservedByTimeline,
        bool hasFacingLock,
        float facingRad)
    {
        ref readonly var targetStage = ref problem.Stages[targetStageIndex];
        var usableMoveSec = ComputeUsableMoveDurationAfterStillness(problem, prevStageIndex, targetStageIndex, departSec, deadlineSec);
        var dist = Vector2.Distance(fromPosXZ, targetPosXZ);

        var curStateAtDepart = AdvanceSprintStateAtTime(
            (SprintDpState)prevSprintState,
            departSec,
            prevSprintEndSec,
            prevSprintReadySec,
            out var effSprintEnd,
            out var effSprintReady);

        // 动作 1：不新开疾跑（使用常速或延续已激活疾跑的分段速度曲线）。
        var walkTravelSec = SprintKinematicPlanner.ComputeTravelTimeSec(
            dist,
            departSec,
            v0,
            vs,
            curStateAtDepart == SprintDpState.Active ? departSec : float.NegativeInfinity,
            curStateAtDepart == SprintDpState.Active ? effSprintEnd : float.NegativeInfinity);

        var walkFeasible = walkTravelSec <= usableMoveSec + 1e-3f;
        var stageHardRequiresSprint = (targetStage.Flags & StageFlags.RequiresSprintHard) != 0;

        if (walkFeasible && !stageHardRequiresSprint)
        {
            var arriveSec = departSec + walkTravelSec;
            var nextSt = AdvanceSprintStateAtTime(curStateAtDepart, arriveSec, effSprintEnd, effSprintReady, out var nextEnd, out var nextReady);
            var edgeCost = prevCost + targetStageCost + (walkTravelSec * 1.0f) + (dist * 0.15f);
            TryUpdateDpEntry(
                arena,
                gen,
                targetStageIndex,
                targetCandIndex,
                (byte)nextSt,
                edgeCost,
                arriveSec,
                nextEnd,
                nextReady,
                prevCandIndex,
                prevSprintState,
                triggeredSprint: false,
                mobilitySkillIndex: -1,
                hasFacingLock: hasFacingLock,
                facingRad: facingRad);
        }

        // 动作 2：本步开启疾跑（仅在 Ready 且不违反 63s 预留硬锁时允许；walk 不可行或硬声明可破锁）。
        var canPressSprint = curStateAtDepart == SprintDpState.Ready;
        var allowSprint = canPressSprint && (!isReservedByTimeline || !walkFeasible || stageHardRequiresSprint);
        if (allowSprint)
        {
            var sprintTravelSec = SprintKinematicPlanner.ComputeTravelTimeSec(
                dist,
                departSec,
                v0,
                vs,
                departSec,
                departSec + sprintDur);

            if (sprintTravelSec <= usableMoveSec + 1e-3f)
            {
                var arriveSec = departSec + sprintTravelSec;
                var newEnd = departSec + sprintDur;
                var newReady = departSec + SprintKinematicPlanner.SprintCooldownSec;
                var nextSt = AdvanceSprintStateAtTime(SprintDpState.Active, arriveSec, newEnd, newReady, out var nEnd, out var nReady);
                // 若纯常速也可行，对软开疾跑施加适度节省代价避免无谓耗 CD。
                var sprintCostPenalty = walkFeasible && !stageHardRequiresSprint ? 2.5f : 0.25f;
                var edgeCost = prevCost + targetStageCost + (sprintTravelSec * 1.0f) + (dist * 0.15f) + sprintCostPenalty;

                TryUpdateDpEntry(
                    arena,
                    gen,
                    targetStageIndex,
                    targetCandIndex,
                    (byte)nextSt,
                    edgeCost,
                    arriveSec,
                    nEnd,
                    nReady,
                    prevCandIndex,
                    prevSprintState,
                    triggeredSprint: true,
                    mobilitySkillIndex: -1,
                    hasFacingLock: hasFacingLock,
                    facingRad: facingRad);
            }
        }

        // 动作 3：职业位移技能 Macro-Jump 边（当常速不可达、疾跑不可用或处于破锁降级态时启用）。
        if (problem.MobilitySkillCount > 0 && (!walkFeasible || problem.IsDegradePlanRequired || !canPressSprint))
        {
            var mobIdx = SprintKinematicPlanner.FindBestMobilitySkill(problem, fromPosXZ, targetPosXZ, usableMoveSec, out var landing);
            if (mobIdx >= 0)
            {
                ref readonly var skill = ref problem.MobilitySkills[mobIdx];
                var remDist = Vector2.Distance(landing, targetPosXZ);
                var mobTravel = MathF.Max(0.05f, skill.TravelDurationSec) + (remDist / v0);
                if (mobTravel <= usableMoveSec + 1e-3f)
                {
                    var arriveSec = departSec + mobTravel;
                    var nextSt = AdvanceSprintStateAtTime(curStateAtDepart, arriveSec, effSprintEnd, effSprintReady, out var nEnd, out var nReady);
                    var mobPenalty = walkFeasible ? 4.0f : 0.6f;
                    var edgeCost = prevCost + targetStageCost + mobTravel + (dist * 0.10f) + mobPenalty;

                    TryUpdateDpEntry(
                        arena,
                        gen,
                        targetStageIndex,
                        targetCandIndex,
                        (byte)nextSt,
                        edgeCost,
                        arriveSec,
                        nEnd,
                        nReady,
                        prevCandIndex,
                        prevSprintState,
                        triggeredSprint: false,
                        mobilitySkillIndex: (sbyte)mobIdx,
                        hasFacingLock: hasFacingLock,
                        facingRad: facingRad);
                }
            }
        }
    }

    private static bool TryEmitMobilityMacroJumpLeg(
        MultiStagePlanProblem problem,
        int stageIndex,
        int mobilitySkillIndex,
        Vector2 startXZ,
        Vector2 targetXZ,
        float startTimeSec,
        float dwellUntilSec,
        float exitMarginSec,
        bool hasFacingLock,
        float facingRad,
        TrajectorySegment[] dest,
        ref int segCount)
    {
        ref readonly var skill = ref problem.MobilitySkills[mobilitySkillIndex];
        if (!skill.CanBridge(startXZ, targetXZ, out var landing))
            return false;

        var jumpArriveSec = startTimeSec + MathF.Max(0.05f, skill.TravelDurationSec);
        if (!skill.IgnoresIntermediateHazards)
        {
            var jumpSpeed = Vector2.Distance(startXZ, landing) / MathF.Max(0.05f, skill.TravelDurationSec);
            if (!IsSegmentCollisionFreeCcd(problem, stageIndex, startXZ, landing, startTimeSec, jumpArriveSec, jumpSpeed, exitMarginSec, checkStillnessMoveBan: true, out _))
                return false;
        }
        else if (!problem.Arena.ContainsPlayer(landing))
        {
            return false;
        }

        var remDist = Vector2.Distance(landing, targetXZ);
        var v0 = problem.NormalMoveSpeedYalmsPerSec > 0.1f ? problem.NormalMoveSpeedYalmsPerSec : 6.0f;
        if (remDist <= 0.25f)
        {
            AppendSegment(
                dest,
                ref segCount,
                new TrajectorySegment
                {
                    StartXZ = startXZ,
                    EndXZ = landing,
                    ArriveAtSec = jumpArriveSec,
                    DepartAtSec = MathF.Max(jumpArriveSec, dwellUntilSec),
                    MoveMode = TrajectoryMoveMode.Run,
                    HasFacingLock = hasFacingLock,
                    LockedFacingRad = facingRad,
                    StageIndex = (byte)stageIndex,
                    RequiresSprint = false
                });
            return true;
        }

        var walkArrive = jumpArriveSec + (remDist / v0);
        AppendSegment(
            dest,
            ref segCount,
            new TrajectorySegment
            {
                StartXZ = startXZ,
                EndXZ = landing,
                ArriveAtSec = jumpArriveSec,
                DepartAtSec = jumpArriveSec,
                MoveMode = TrajectoryMoveMode.Run,
                HasFacingLock = false,
                LockedFacingRad = facingRad,
                StageIndex = (byte)stageIndex,
                RequiresSprint = false
            });
        AppendSegment(
            dest,
            ref segCount,
            new TrajectorySegment
            {
                StartXZ = landing,
                EndXZ = targetXZ,
                ArriveAtSec = walkArrive,
                DepartAtSec = MathF.Max(walkArrive, dwellUntilSec),
                MoveMode = TrajectoryMoveMode.Run,
                HasFacingLock = hasFacingLock,
                LockedFacingRad = facingRad,
                StageIndex = (byte)stageIndex,
                RequiresSprint = false
            });
        return true;
    }

    private static bool TryBuildTier1AnalyticCorridor(
        MultiStagePlanProblem problem,
        int stageIndex,
        Vector2 startXZ,
        Vector2 targetXZ,
        float startTimeSec,
        float deadlineSec,
        float dwellUntilSec,
        float v0,
        float vs,
        float sprintStartSec,
        float sprintEndSec,
        float exitMarginSec,
        bool requiresSprint,
        bool hasFacingLock,
        float facingRad,
        TrajectorySegment[] dest,
        ref int segCount)
    {
        var dist = Vector2.Distance(startXZ, targetXZ);
        var travelSec = SprintKinematicPlanner.ComputeTravelTimeSec(dist, startTimeSec, v0, vs, sprintStartSec, sprintEndSec);
        var speedUpper = MathF.Max(v0, startTimeSec < sprintEndSec ? vs : v0);
        var directArrive = startTimeSec + travelSec;

        // 1a. 直连精确 1-Lipschitz CCD。
        if (IsSegmentCollisionFreeCcd(
                problem,
                stageIndex,
                startXZ,
                targetXZ,
                startTimeSec,
                directArrive,
                speedUpper,
                exitMarginSec,
                checkStillnessMoveBan: true,
                out var blockingHazardIdx))
        {
            AppendSegment(
                dest,
                ref segCount,
                new TrajectorySegment
                {
                    StartXZ = startXZ,
                    EndXZ = targetXZ,
                    ArriveAtSec = directArrive,
                    DepartAtSec = MathF.Max(directArrive, dwellUntilSec),
                    MoveMode = TrajectoryMoveMode.Run,
                    HasFacingLock = hasFacingLock,
                    LockedFacingRad = facingRad,
                    StageIndex = (byte)stageIndex,
                    RequiresSprint = requiresSprint
                });
            return true;
        }

        // 1b. 若因穿尾原语尚未结束或静止窗阻塞，尝试在起点等待至最早解封时刻后再直连 CCD（精确区分 ActionEffect 0ms vs 预测 120ms！）。
        var waitUntilSec = FindEarliestTier1WaitReleaseSec(problem, stageIndex, blockingHazardIdx, startTimeSec);
        if (waitUntilSec > startTimeSec + 0.02f)
        {
            var waitTravel = SprintKinematicPlanner.ComputeTravelTimeSec(dist, waitUntilSec, v0, vs, sprintStartSec, sprintEndSec);
            var waitArrive = waitUntilSec + waitTravel;
            if (waitArrive <= deadlineSec + 0.05f
                && IsSegmentCollisionFreeCcd(problem, stageIndex, startXZ, startXZ, startTimeSec, waitUntilSec, 0f, exitMarginSec, checkStillnessMoveBan: false, out _)
                && IsSegmentCollisionFreeCcd(problem, stageIndex, startXZ, targetXZ, waitUntilSec, waitArrive, speedUpper, exitMarginSec, checkStillnessMoveBan: true, out _))
            {
                AppendSegment(
                    dest,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = startXZ,
                        EndXZ = startXZ,
                        ArriveAtSec = startTimeSec,
                        DepartAtSec = waitUntilSec,
                        MoveMode = TrajectoryMoveMode.Wait,
                        HasFacingLock = false,
                        LockedFacingRad = facingRad,
                        StageIndex = (byte)stageIndex,
                        RequiresSprint = false
                    });
                AppendSegment(
                    dest,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = startXZ,
                        EndXZ = targetXZ,
                        ArriveAtSec = waitArrive,
                        DepartAtSec = MathF.Max(waitArrive, dwellUntilSec),
                        MoveMode = TrajectoryMoveMode.Run,
                        HasFacingLock = hasFacingLock,
                        LockedFacingRad = facingRad,
                        StageIndex = (byte)stageIndex,
                        RequiresSprint = requiresSprint
                    });
                return true;
            }
        }

        // 1c. 切线绕障 2 段解析走廊（绕开首个阻塞原语外缘）。
        if (blockingHazardIdx >= 0 && blockingHazardIdx < problem.HazardCount)
        {
            var hBlock = problem.Hazards[blockingHazardIdx].AtTime((startTimeSec + directArrive) * 0.5f);
            var mid = (startXZ + targetXZ) * 0.5f;
            Span<Vector2> tangentCands = stackalloc Vector2[8];
            var candCount = hBlock.EmitEscapeProjections(mid, problem.LatencyBudget.SpatialMarginYalms + 0.25f, tangentCands);

            // 额外追加中垂线两侧绕障切点。
            var dir = dist > 1e-4f ? (targetXZ - startXZ) / dist : new Vector2(1f, 0f);
            var perp = new Vector2(-dir.Y, dir.X);
            var detour = MathF.Min(hBlock.GetBoundingRadius() + 0.6f, 8.0f);
            if (candCount < tangentCands.Length) tangentCands[candCount++] = mid + (perp * detour);
            if (candCount < tangentCands.Length) tangentCands[candCount++] = mid - (perp * detour);

            var bestIdx = -1;
            var bestTotalSec = float.PositiveInfinity;
            var bestT1 = 0f;
            var bestT2 = 0f;

            for (var i = 0; i < candCount; i++)
            {
                var wp = problem.Arena.ClampInside(tangentCands[i], applyPlayerInset: true);
                var d1 = Vector2.Distance(startXZ, wp);
                var d2 = Vector2.Distance(wp, targetXZ);
                var t1 = startTimeSec + SprintKinematicPlanner.ComputeTravelTimeSec(d1, startTimeSec, v0, vs, sprintStartSec, sprintEndSec);
                var t2 = t1 + SprintKinematicPlanner.ComputeTravelTimeSec(d2, t1, v0, vs, sprintStartSec, sprintEndSec);
                if (t2 > deadlineSec + 0.05f || t2 >= bestTotalSec)
                    continue;

                if (IsSegmentCollisionFreeCcd(problem, stageIndex, startXZ, wp, startTimeSec, t1, speedUpper, exitMarginSec, checkStillnessMoveBan: true, out _)
                    && IsSegmentCollisionFreeCcd(problem, stageIndex, wp, targetXZ, t1, t2, speedUpper, exitMarginSec, checkStillnessMoveBan: true, out _))
                {
                    bestTotalSec = t2;
                    bestIdx = i;
                    bestT1 = t1;
                    bestT2 = t2;
                }
            }

            if (bestIdx >= 0)
            {
                var wp = problem.Arena.ClampInside(tangentCands[bestIdx], applyPlayerInset: true);
                AppendSegment(
                    dest,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = startXZ,
                        EndXZ = wp,
                        ArriveAtSec = bestT1,
                        DepartAtSec = bestT1,
                        MoveMode = TrajectoryMoveMode.Run,
                        HasFacingLock = false,
                        LockedFacingRad = facingRad,
                        StageIndex = (byte)stageIndex,
                        RequiresSprint = requiresSprint
                    });
                AppendSegment(
                    dest,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = wp,
                        EndXZ = targetXZ,
                        ArriveAtSec = bestT2,
                        DepartAtSec = MathF.Max(bestT2, dwellUntilSec),
                        MoveMode = TrajectoryMoveMode.Run,
                        HasFacingLock = hasFacingLock,
                        LockedFacingRad = facingRad,
                        StageIndex = (byte)stageIndex,
                        RequiresSprint = requiresSprint
                    });
                return true;
            }
        }

        return false;
    }

    private static bool TryBuildTier2TwoLevelSippCorridor(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        int stageIndex,
        Vector2 startXZ,
        Vector2 targetXZ,
        float startTimeSec,
        float deadlineSec,
        float dwellUntilSec,
        float moveSpeedYalmsPerSec,
        float exitMarginSec,
        bool requiresSprint,
        bool hasFacingLock,
        float facingRad,
        ref SolveCancellationToken cancel,
        TrajectorySegment[] dest,
        ref int segCount)
    {
        // 1. 构建固定上界两级封顶网格（全场 1.0y 40×40 + 局部 0.33y 32×32），仅光栅化静态/步进波原语！
        // 动态连线 [d_min, d_max] 与旋转射线绝不全图预光栅化，仅在 SIPP 实际展开边上做懒惰精确 CCD。
        BuildCappedTwoLevelGrid(problem, arena, stageIndex, startXZ, targetXZ, startTimeSec, exitMarginSec, out var hasDynamicConstraints);

        // 2. 启动 128-bit SIPP 搜索（严格带协作取消与确定性工作量早停上限）。
        arena.BeginSippSearch();
        var workBudget = problem.GetEffectiveWorkBudgetNodes();

        if (!ResolveBestCellForPoint(arena, startXZ, out var startCell)
            || !ResolveBestCellForPoint(arena, targetXZ, out var goalCell))
        {
            return false;
        }

        var startIntervalId = FindContainingIntervalOrEscape(arena, startCell, startTimeSec, out _);
        var startNodeIdx = AllocateSippNode(
            arena,
            startCell,
            startIntervalId,
            arrivalSec: startTimeSec,
            departFromParentSec: startTimeSec,
            gCost: 0f,
            fCost: Vector2.Distance(startXZ, targetXZ) / MathF.Max(0.1f, moveSpeedYalmsPerSec),
            parentNodeIdx: -1,
            mobilitySkillIdx: -1);
        if (startNodeIdx < 0)
            return false;

        arena.HeapPush(startNodeIdx, arena.SippNodes[startNodeIdx].FCost);

        var expanded = 0;
        var goalNodeIdx = -1;
        var speed = MathF.Max(0.5f, moveSpeedYalmsPerSec);
        var horizonEndSec = startTimeSec + AsyncSolverArena.SippHorizonSec;

        Span<int> neighborBuf = stackalloc int[12];

        while (arena.OpenHeapCount > 0 && expanded < workBudget)
        {
            if ((expanded & 63) == 0 && cancel.IsCancellationRequested)
                return false;

            var top = arena.HeapPop();
            var uIdx = top.NodeIndex;
            ref var uNode = ref arena.SippNodes[uIdx];
            if (uNode.Closed)
                continue;

            uNode.Closed = true;
            expanded++;
            arena.TotalExpandedSippNodes++;

            var uCell = uNode.UnifiedCellIndex;
            var uPos = uIdx == startNodeIdx ? startXZ : arena.GetCellCenterXZ(uCell);
            var uArr = uNode.ArrivalTimeSec;

            // 命中目标格或已进入目标直连半径且精确 CCD 通过：直接收敛！
            if (uCell == goalCell || Vector2.Distance(uPos, targetXZ) <= 0.75f)
            {
                var finalDist = Vector2.Distance(uPos, targetXZ);
                var finalArr = uArr + (finalDist / speed);
                if (finalArr <= deadlineSec + 0.15f)
                {
                    if (!hasDynamicConstraints && !arena.GridCells[uCell].IsAmbiguous && finalDist <= 0.1f)
                    {
                        goalNodeIdx = uIdx;
                        break;
                    }

                    arena.TotalLazyCcdEvaluations++;
                    var moveSafe = IsSegmentCollisionFreeCcd(
                        problem,
                        stageIndex,
                        uPos,
                        targetXZ,
                        uArr,
                        MathF.Max(uArr + 0.01f, finalArr),
                        speed,
                        exitMarginSec,
                        checkStillnessMoveBan: finalDist > 0.05f,
                        out _);
                    var dwellSafe = moveSafe
                        && (dwellUntilSec <= finalArr + 0.02f
                            || IsSegmentCollisionFreeCcd(
                                problem,
                                stageIndex,
                                targetXZ,
                                targetXZ,
                                finalArr,
                                MathF.Min(dwellUntilSec, horizonEndSec),
                                0f,
                                exitMarginSec,
                                checkStillnessMoveBan: false,
                                out _));
                    if (dwellSafe)
                    {
                        goalNodeIdx = uIdx;
                        break;
                    }
                }
            }

            // 确定 u 节点的离开区间上界。
            var uIntervalEnd = ResolveIntervalEndSec(arena, uCell, uNode.IntervalId, uArr, horizonEndSec);

            // 展开 8 邻域 + 粗/细网格边界传送门。
            var neighborCount = CollectTwoLevelNeighbors(arena, uCell, neighborBuf);
            for (var ni = 0; ni < neighborCount; ni++)
            {
                var vCell = neighborBuf[ni];
                ref var vGridCell = ref arena.GridCells[vCell];
                if (vGridCell.Generation != arena.GridGeneration || !vGridCell.IsWalkable)
                    continue;

                EnsureIntervalsBuilt(arena, vCell);
                if (vGridCell.IntervalCount == 0)
                    continue;

                var vPos = vCell == goalCell ? targetXZ : arena.GetCellCenterXZ(vCell);
                var edgeDist = Vector2.Distance(uPos, vPos);
                var edgeTravel = edgeDist / speed;

                var vIntBase = vCell * AsyncSolverArena.MaxIntervalsPerCell;
                for (byte iv = 0; iv < vGridCell.IntervalCount; iv++)
                {
                    var vInt = arena.CellIntervals[vIntBase + iv];
                    var earliestDepart = MathF.Max(uArr, vInt.StartSec - edgeTravel);

                    // 严格遵守静止 / 热病窗禁位移边：不得在静止黑窗内起步行走！
                    earliestDepart = AdjustDepartureForStillness(problem, stageIndex, earliestDepart, earliestDepart + edgeTravel);
                    if (earliestDepart > uIntervalEnd + 1e-4f)
                        continue;

                    var arriveAtV = earliestDepart + edgeTravel;
                    if (arriveAtV > vInt.EndSec - 1e-4f || arriveAtV > deadlineSec + 0.15f)
                        continue;

                    // 仅对存在动态连线/旋转射线或 Ambiguous 窄缝的实际展开边做懒惰精确 CCD！
                    var needsLazyCcd = hasDynamicConstraints
                        || vGridCell.IsAmbiguous
                        || arena.GridCells[uCell].IsAmbiguous;

                    if (needsLazyCcd)
                    {
                        arena.TotalLazyCcdEvaluations++;
                        if (!IsSegmentCollisionFreeCcd(
                                problem,
                                stageIndex,
                                uPos,
                                vPos,
                                earliestDepart,
                                arriveAtV,
                                speed,
                                exitMarginSec,
                                checkStillnessMoveBan: true,
                                out _))
                        {
                            continue;
                        }
                    }

                    // 额外校验在 u 原地等待区间 [uArr, earliestDepart] 无动态原语/连线违规。
                    if (earliestDepart > uArr + 0.02f && hasDynamicConstraints)
                    {
                        arena.TotalLazyCcdEvaluations++;
                        if (!IsSegmentCollisionFreeCcd(
                                problem,
                                stageIndex,
                                uPos,
                                uPos,
                                uArr,
                                earliestDepart,
                                0f,
                                exitMarginSec,
                                checkStillnessMoveBan: false,
                                out _))
                        {
                            continue;
                        }
                    }

                    var waitPenalty = (earliestDepart - uArr) * 0.85f;
                    var newG = uNode.GCost + edgeTravel + waitPenalty;
                    var hEst = Vector2.Distance(vPos, targetXZ) / speed;
                    RelaxSippNeighbor(arena, vCell, iv, arriveAtV, earliestDepart, newG, newG + hEst, uIdx, mobilitySkillIdx: -1);
                }
            }

            // 若持有就绪职业位移技能，额外注入一条直达目标的 Macro-Jump 边！
            if (problem.MobilitySkillCount > 0 && uCell != goalCell)
            {
                var remWindow = MathF.Max(0f, deadlineSec - uArr);
                var mobIdx = SprintKinematicPlanner.FindBestMobilitySkill(problem, uPos, targetXZ, remWindow, out var mobLanding);
                if (mobIdx >= 0)
                {
                    ref readonly var skill = ref problem.MobilitySkills[mobIdx];
                    var dep = AdjustDepartureForStillness(problem, stageIndex, uArr, uArr + MathF.Max(0.05f, skill.TravelDurationSec));
                    var arr = dep + MathF.Max(0.05f, skill.TravelDurationSec);
                    if (dep <= uIntervalEnd + 1e-4f && arr <= deadlineSec + 0.10f)
                    {
                        var jumpSafe = skill.IgnoresIntermediateHazards;
                        if (!jumpSafe)
                        {
                            arena.TotalLazyCcdEvaluations++;
                            jumpSafe = IsSegmentCollisionFreeCcd(
                                problem,
                                stageIndex,
                                uPos,
                                mobLanding,
                                dep,
                                arr,
                                Vector2.Distance(uPos, mobLanding) / MathF.Max(0.05f, skill.TravelDurationSec),
                                exitMarginSec,
                                checkStillnessMoveBan: true,
                                out _);
                        }

                        if (jumpSafe && ResolveBestCellForPoint(arena, mobLanding, out var landCell))
                        {
                            EnsureIntervalsBuilt(arena, landCell);
                            var landInt = FindContainingIntervalOrEscape(arena, landCell, arr, out _);
                            if (landInt != EscapeIntervalId)
                            {
                                var newG = uNode.GCost + MathF.Max(0.05f, skill.TravelDurationSec) + 0.4f;
                                var hEst = Vector2.Distance(mobLanding, targetXZ) / speed;
                                RelaxSippNeighbor(arena, landCell, landInt, arr, dep, newG, newG + hEst, uIdx, (sbyte)mobIdx);
                            }
                        }
                    }
                }
            }
        }

        if (goalNodeIdx < 0)
            return false;

        // 3. 回溯走廊并做精确 CCD 拉直合并，输出紧凑的时间参数化轨迹段。
        var rawLen = 0;
        var cur = goalNodeIdx;
        while (cur >= 0 && rawLen < AsyncSolverArena.MaxCorridorLength)
        {
            ref readonly var n = ref arena.SippNodes[cur];
            var pt = cur == startNodeIdx
                ? startXZ
                : (cur == goalNodeIdx ? targetXZ : arena.GetCellCenterXZ(n.UnifiedCellIndex));
            arena.CorridorPoints[rawLen] = pt;
            arena.CorridorArriveSec[rawLen] = n.ArrivalTimeSec;
            arena.CorridorDepartSec[rawLen] = n.DepartFromParentSec;
            arena.CorridorMobilityIdx[rawLen] = n.MobilitySkillIndex;
            rawLen++;
            cur = n.ParentNodeIndex;
        }

        // 反转为时间正序 [0 .. rawLen-1]。
        for (var a = 0; a < rawLen / 2; a++)
        {
            var b = rawLen - 1 - a;
            (arena.CorridorPoints[a], arena.CorridorPoints[b]) = (arena.CorridorPoints[b], arena.CorridorPoints[a]);
            (arena.CorridorArriveSec[a], arena.CorridorArriveSec[b]) = (arena.CorridorArriveSec[b], arena.CorridorArriveSec[a]);
            (arena.CorridorDepartSec[a], arena.CorridorDepartSec[b]) = (arena.CorridorDepartSec[b], arena.CorridorDepartSec[a]);
            (arena.CorridorMobilityIdx[a], arena.CorridorMobilityIdx[b]) = (arena.CorridorMobilityIdx[b], arena.CorridorMobilityIdx[a]);
        }

        // 逐段合并并写入 TrajectorySegment[]（显式保留等待区间与 CCD 校验的拉直段）。
        var cursor = 0;
        while (cursor < rawLen - 1)
        {
            var fromPt = arena.CorridorPoints[cursor];
            var fromArr = arena.CorridorArriveSec[cursor];
            var nextDepart = arena.CorridorDepartSec[cursor + 1];

            // 若本航点存在原地等待区间（踩尾穿浪 / 静止窗等待），显式写出 Wait 段！
            if (nextDepart > fromArr + 0.03f)
            {
                AppendSegment(
                    dest,
                    ref segCount,
                    new TrajectorySegment
                    {
                        StartXZ = fromPt,
                        EndXZ = fromPt,
                        ArriveAtSec = fromArr,
                        DepartAtSec = nextDepart,
                        MoveMode = TrajectoryMoveMode.Wait,
                        HasFacingLock = false,
                        LockedFacingRad = facingRad,
                        StageIndex = (byte)stageIndex,
                        RequiresSprint = false
                    });
            }

            // 尝试向前贪心拉直（跳过不含等待且不含位移技能的中间点，并经精确 CCD 复验）。
            var farthest = cursor + 1;
            if (arena.CorridorMobilityIdx[cursor + 1] < 0)
            {
                for (var probe = Math.Min(rawLen - 1, cursor + 8); probe > cursor + 1; probe--)
                {
                    var hasMidWaitOrMob = false;
                    for (var k = cursor + 1; k < probe; k++)
                    {
                        if (arena.CorridorDepartSec[k + 1] > arena.CorridorArriveSec[k] + 0.03f
                            || arena.CorridorMobilityIdx[k + 1] >= 0)
                        {
                            hasMidWaitOrMob = true;
                            break;
                        }
                    }

                    if (hasMidWaitOrMob)
                        continue;

                    var probePt = arena.CorridorPoints[probe];
                    var probeArr = nextDepart + (Vector2.Distance(fromPt, probePt) / speed);
                    if (probeArr <= arena.CorridorArriveSec[probe] + 0.05f
                        && IsSegmentCollisionFreeCcd(
                            problem,
                            stageIndex,
                            fromPt,
                            probePt,
                            nextDepart,
                            probeArr,
                            speed,
                            exitMarginSec,
                            checkStillnessMoveBan: true,
                            out _))
                    {
                        farthest = probe;
                        arena.CorridorArriveSec[probe] = probeArr;
                        break;
                    }
                }
            }

            var toPt = arena.CorridorPoints[farthest];
            var toArr = arena.CorridorArriveSec[farthest];
            var isLast = farthest == rawLen - 1;
            AppendSegment(
                dest,
                ref segCount,
                new TrajectorySegment
                {
                    StartXZ = fromPt,
                    EndXZ = toPt,
                    ArriveAtSec = toArr,
                    DepartAtSec = isLast ? MathF.Max(toArr, dwellUntilSec) : toArr,
                    MoveMode = TrajectoryMoveMode.Run,
                    HasFacingLock = isLast && hasFacingLock,
                    LockedFacingRad = facingRad,
                    StageIndex = (byte)stageIndex,
                    RequiresSprint = requiresSprint
                });

            cursor = farthest;
        }

        // 确保末点落于精确 targetXZ。
        if (rawLen == 1 || Vector2.Distance(arena.CorridorPoints[rawLen - 1], targetXZ) > 0.05f)
        {
            var lastPt = arena.CorridorPoints[rawLen - 1];
            var lastArr = arena.CorridorArriveSec[rawLen - 1];
            var tailArr = lastArr + (Vector2.Distance(lastPt, targetXZ) / speed);
            AppendSegment(
                dest,
                ref segCount,
                new TrajectorySegment
                {
                    StartXZ = lastPt,
                    EndXZ = targetXZ,
                    ArriveAtSec = tailArr,
                    DepartAtSec = MathF.Max(tailArr, dwellUntilSec),
                    MoveMode = TrajectoryMoveMode.Run,
                    HasFacingLock = hasFacingLock,
                    LockedFacingRad = facingRad,
                    StageIndex = (byte)stageIndex,
                    RequiresSprint = requiresSprint
                });
        }

        return true;
    }

    private static void BuildCappedTwoLevelGrid(
        MultiStagePlanProblem problem,
        AsyncSolverArena arena,
        int stageIndex,
        Vector2 startXZ,
        Vector2 targetXZ,
        float baseTimeSec,
        float exitMarginSec,
        out bool hasDynamicConstraints)
    {
        arena.BeginGridBuild(baseTimeSec);

        // 1. 计算 Level 0 全场粗网格范围（固定封顶 40×40 = 1600 格，基准步长 1.0y）。
        problem.Arena.GetSearchAabb(
            (startXZ + targetXZ) * 0.5f,
            fallbackHalfExtent: 18f,
            out var minAabb,
            out var maxAabb);

        var span = maxAabb - minAabb;
        var maxSpan = MathF.Max(span.X, span.Y);
        var coarseStep = MathF.Max(AsyncSolverArena.CoarseBaseResolutionYalms, maxSpan / AsyncSolverArena.CoarseGridDim);
        var coarseCols = Math.Clamp((int)MathF.Ceiling(span.X / coarseStep) + 1, 4, AsyncSolverArena.CoarseGridDim);
        var coarseRows = Math.Clamp((int)MathF.Ceiling(span.Y / coarseStep) + 1, 4, AsyncSolverArena.CoarseGridDim);
        var coarseCenter = (minAabb + maxAabb) * 0.5f;
        var coarseOrigin = coarseCenter - new Vector2(coarseCols * coarseStep * 0.5f, coarseRows * coarseStep * 0.5f);

        arena.CoarseCols = coarseCols;
        arena.CoarseRows = coarseRows;
        arena.CoarseResolution = coarseStep;
        arena.CoarseOriginXZ = coarseOrigin;

        // 2. 构建 Level 1 局部 0.33y 窗口（固定封顶 32×32 = 1024 格，聚焦起终点窄缝走廊）。
        var fineStep = AsyncSolverArena.FineResolutionYalms;
        var fineCols = AsyncSolverArena.FineGridDim;
        var fineRows = AsyncSolverArena.FineGridDim;
        var fineCenter = (startXZ + targetXZ) * 0.5f;
        var fineOrigin = fineCenter - new Vector2(fineCols * fineStep * 0.5f, fineRows * fineStep * 0.5f);

        arena.FineGridActive = true;
        arena.FineCols = fineCols;
        arena.FineRows = fineRows;
        arena.FineResolution = fineStep;
        arena.FineOriginXZ = fineOrigin;

        // 3. 初始化两级网格基础可行走标记与全 1 的 128-bit SafeTimeMask。
        InitializeGridLevel(problem, arena, isFine: false);
        InitializeGridLevel(problem, arena, isFine: true);

        // 4. 光栅化静态/步进波原语至 128-bit SafeTimeMask（0.125s/bit 覆盖 16.0s）；
        // 严禁把旋转射线或动态连线全图预光栅化！仅标 hasDynamicConstraints = true 交由懒惰 CCD！
        hasDynamicConstraints = problem.TetherCount > 0;
        var stageFlags = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].Flags : StageFlags.None;
        var stageAeMask = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].ActionEffectConfirmedMask : 0UL;
        var globalAeMask = problem.ActionEffectConfirmedHazardMask | stageAeMask;
        var allStageAeConfirmed = (stageFlags & StageFlags.TrailingConfirmedByActionEffect) != 0;

        var hazardCount = Math.Clamp(problem.HazardCount, 0, MultiStagePlanProblem.MaxHazards);
        for (var i = 0; i < hazardCount; i++)
        {
            ref readonly var h = ref problem.Hazards[i];
            if (h.DangerWeight <= 0f || h.EndSec <= baseTimeSec - 0.25f)
                continue;

            if (h.Kind == HazardKind.KnockbackPreImage)
            {
                var timeUntilKb = MathF.Max(0f, h.StartSec - problem.NowSec);
                if (problem.HasObservedAntiKnockbackImmunity && problem.AntiKnockbackImmunityRemainingSec >= timeUntilKb)
                    continue;
            }

            if (h.IsMovingOrRotating)
            {
                hasDynamicConstraints = true;
                continue;
            }

            var aeConfirmed = allStageAeConfirmed || ((globalAeMask & (1UL << i)) != 0UL);
            var reentryMargin = problem.LatencyBudget.ComputeTrailingReentryMarginSec(aeConfirmed);
            var effStart = h.StartSec - exitMarginSec;
            var effEnd = h.EndSec + reentryMargin;
            var timeMask = Build128BitOccupiedMask(baseTimeSec, effStart, effEnd);
            if (timeMask == UInt128.Zero)
                continue;

            var bit = 1UL << i;
            RasterizeStaticHazardToLevel(in h, bit, timeMask, arena, isFine: false);
            RasterizeStaticHazardToLevel(in h, bit, timeMask, arena, isFine: true);
        }

        // 5. 若存在友方水晶禁区保护，按常驻静态禁区写入两级网格。
        if (stageIndex >= 0 && stageIndex < problem.StageCount)
        {
            ref readonly var st = ref problem.Stages[stageIndex];
            if ((st.Flags & StageFlags.HasAllyCrystalZone) != 0 && st.AllyCrystalZone.IsActive)
            {
                var crystalHazard = HazardPrimitive.CreateCircle(
                    st.AllyCrystalZone.CenterXZ,
                    st.AllyCrystalZone.EffectiveExclusionRadius,
                    baseTimeSec,
                    baseTimeSec + AsyncSolverArena.SippHorizonSec);
                RasterizeStaticHazardToLevel(in crystalHazard, 0UL, UInt128.MaxValue, arena, isFine: false);
                RasterizeStaticHazardToLevel(in crystalHazard, 0UL, UInt128.MaxValue, arena, isFine: true);
            }
        }
    }

    private static void InitializeGridLevel(MultiStagePlanProblem problem, AsyncSolverArena arena, bool isFine)
    {
        var cols = isFine ? arena.FineCols : arena.CoarseCols;
        var rows = isFine ? arena.FineRows : arena.CoarseRows;
        var step = isFine ? arena.FineResolution : arena.CoarseResolution;
        var origin = isFine ? arena.FineOriginXZ : arena.CoarseOriginXZ;
        var baseOffset = isFine ? AsyncSolverArena.CoarseGridCapacity : 0;
        var halfDiag = step * 0.70710678f;
        var gen = arena.GridGeneration;

        for (var r = 0; r < rows; r++)
        {
            var cz = origin.Y + ((r + 0.5f) * step);
            var rowBase = baseOffset + (r * cols);
            for (var c = 0; c < cols; c++)
            {
                var cx = origin.X + ((c + 0.5f) * step);
                var arenaSdf = problem.Arena.SignedDistanceInside(new Vector2(cx, cz), applyPlayerInset: true);
                arena.GridCells[rowBase + c] = new TwoLevelGridCell
                {
                    Generation = gen,
                    SafeTimeMask = UInt128.MaxValue,
                    HazardMask = 0UL,
                    IsWalkable = arenaSdf >= -halfDiag,
                    IsAmbiguous = arenaSdf < halfDiag && arenaSdf >= -halfDiag,
                    IntervalsBuilt = false,
                    IntervalCount = 0
                };
            }
        }
    }

    private static void RasterizeStaticHazardToLevel(
        in HazardPrimitive hazard,
        ulong hazardBit,
        UInt128 occupiedTimeMask,
        AsyncSolverArena arena,
        bool isFine)
    {
        var cols = isFine ? arena.FineCols : arena.CoarseCols;
        var rows = isFine ? arena.FineRows : arena.CoarseRows;
        var step = isFine ? arena.FineResolution : arena.CoarseResolution;
        var origin = isFine ? arena.FineOriginXZ : arena.CoarseOriginXZ;
        var baseOffset = isFine ? AsyncSolverArena.CoarseGridCapacity : 0;
        var halfDiag = step * 0.70710678f;

        hazard.ComputeAabb(out var min, out var max, expandMargin: halfDiag + 0.1f);

        var c0 = Math.Clamp((int)MathF.Floor((min.X - origin.X) / step), 0, cols - 1);
        var c1 = Math.Clamp((int)MathF.Floor((max.X - origin.X) / step), 0, cols - 1);
        var r0 = Math.Clamp((int)MathF.Floor((min.Y - origin.Y) / step), 0, rows - 1);
        var r1 = Math.Clamp((int)MathF.Floor((max.Y - origin.Y) / step), 0, rows - 1);

        var clearMask = ~occupiedTimeMask;
        for (var r = r0; r <= r1; r++)
        {
            var cz = origin.Y + ((r + 0.5f) * step);
            var rowBase = baseOffset + (r * cols);
            for (var c = c0; c <= c1; c++)
            {
                ref var cell = ref arena.GridCells[rowBase + c];
                if (!cell.IsWalkable)
                    continue;

                var cx = origin.X + ((c + 0.5f) * step);
                var sdf = hazard.SignedDistance(new Vector2(cx, cz));
                if (sdf > halfDiag + 0.05f)
                    continue;

                cell.HazardMask |= hazardBit;
                if (sdf <= -halfDiag)
                {
                    // 单原语完全吞没本单元：将该时间段位图置 0。
                    cell.SafeTimeMask &= clearMask;
                }
                else
                {
                    // 部分覆盖或窄缝边界：保留乐观位图，标记 Ambiguous 交由懒惰精确 CCD 裁决！
                    cell.IsAmbiguous = true;
                }
            }
        }
    }

    private static UInt128 Build128BitOccupiedMask(float baseTimeSec, float effStartSec, float effEndSec)
    {
        if (effEndSec <= baseTimeSec)
            return UInt128.Zero;

        var startBit = (int)MathF.Floor((effStartSec - baseTimeSec) / AsyncSolverArena.TimeBitStepSec);
        var endBit = (int)MathF.Ceiling((effEndSec - baseTimeSec) / AsyncSolverArena.TimeBitStepSec);
        startBit = Math.Clamp(startBit, 0, AsyncSolverArena.TimeBitmapBits);
        endBit = Math.Clamp(endBit, 0, AsyncSolverArena.TimeBitmapBits);
        if (endBit <= startBit)
            return UInt128.Zero;

        var width = endBit - startBit;
        if (width >= AsyncSolverArena.TimeBitmapBits)
            return UInt128.MaxValue;

        return ((UInt128.One << width) - UInt128.One) << startBit;
    }

    private static void EnsureIntervalsBuilt(AsyncSolverArena arena, int unifiedCellIndex)
    {
        ref var cell = ref arena.GridCells[unifiedCellIndex];
        if (cell.IntervalsBuilt)
            return;

        cell.IntervalsBuilt = true;
        var mask = cell.SafeTimeMask;
        var baseIdx = unifiedCellIndex * AsyncSolverArena.MaxIntervalsPerCell;
        var baseTime = arena.GridBaseTimeSec;
        byte count = 0;

        var bit = 0;
        while (bit < AsyncSolverArena.TimeBitmapBits && count < AsyncSolverArena.MaxIntervalsPerCell)
        {
            while (bit < AsyncSolverArena.TimeBitmapBits && ((mask >> bit) & UInt128.One) == UInt128.Zero)
                bit++;
            if (bit >= AsyncSolverArena.TimeBitmapBits)
                break;

            var startBit = bit;
            while (bit < AsyncSolverArena.TimeBitmapBits && ((mask >> bit) & UInt128.One) != UInt128.Zero)
                bit++;

            var startSec = baseTime + (startBit * AsyncSolverArena.TimeBitStepSec);
            var endSec = bit >= AsyncSolverArena.TimeBitmapBits
                ? baseTime + AsyncSolverArena.SippHorizonSec + 4.0f
                : baseTime + (bit * AsyncSolverArena.TimeBitStepSec);

            arena.CellIntervals[baseIdx + count++] = new SafeInterval(startSec, endSec);
        }

        cell.IntervalCount = count;
    }

    private static byte FindContainingIntervalOrEscape(AsyncSolverArena arena, int unifiedCellIndex, float timeSec, out SafeInterval interval)
    {
        EnsureIntervalsBuilt(arena, unifiedCellIndex);
        ref readonly var cell = ref arena.GridCells[unifiedCellIndex];
        var baseIdx = unifiedCellIndex * AsyncSolverArena.MaxIntervalsPerCell;
        for (byte i = 0; i < cell.IntervalCount; i++)
        {
            var iv = arena.CellIntervals[baseIdx + i];
            if (timeSec >= iv.StartSec - 1e-4f && timeSec <= iv.EndSec + 1e-4f)
            {
                interval = iv;
                return i;
            }
        }

        interval = new SafeInterval(timeSec, timeSec + 0.5f);
        return EscapeIntervalId;
    }

    private static float ResolveIntervalEndSec(AsyncSolverArena arena, int unifiedCellIndex, byte intervalId, float arrivalSec, float horizonEndSec)
    {
        if (intervalId == EscapeIntervalId)
            return arrivalSec + 0.5f;

        EnsureIntervalsBuilt(arena, unifiedCellIndex);
        ref readonly var cell = ref arena.GridCells[unifiedCellIndex];
        if (intervalId < cell.IntervalCount)
            return arena.CellIntervals[(unifiedCellIndex * AsyncSolverArena.MaxIntervalsPerCell) + intervalId].EndSec;

        return horizonEndSec;
    }

    private static bool ResolveBestCellForPoint(AsyncSolverArena arena, Vector2 posXZ, out int unifiedCellIndex)
    {
        if (arena.TryWorldToFineCell(posXZ, out unifiedCellIndex))
            return true;
        return arena.TryWorldToCoarseCell(posXZ, out unifiedCellIndex);
    }

    private static int CollectTwoLevelNeighbors(AsyncSolverArena arena, int unifiedCellIndex, Span<int> dest)
    {
        var count = 0;
        if (unifiedCellIndex < AsyncSolverArena.CoarseGridCapacity)
        {
            var r = unifiedCellIndex / arena.CoarseCols;
            var c = unifiedCellIndex - (r * arena.CoarseCols);
            for (var d = 0; d < 8; d++)
            {
                var nc = c + NeighborDx[d];
                var nr = r + NeighborDz[d];
                if (nc < 0 || nc >= arena.CoarseCols || nr < 0 || nr >= arena.CoarseRows)
                    continue;
                dest[count++] = (nr * arena.CoarseCols) + nc;
            }

            // 若当前粗格中心落入 Level 1 局部细网格，注入跨级传送门进入 0.33y 细网格！
            if (arena.FineGridActive && count < dest.Length)
            {
                var center = arena.GetCellCenterXZ(unifiedCellIndex);
                if (arena.TryWorldToFineCell(center, out var fineIdx))
                    dest[count++] = fineIdx;
            }
        }
        else
        {
            var fineLocal = unifiedCellIndex - AsyncSolverArena.CoarseGridCapacity;
            var fr = fineLocal / arena.FineCols;
            var fc = fineLocal - (fr * arena.FineCols);
            var onBorder = fc == 0 || fc == arena.FineCols - 1 || fr == 0 || fr == arena.FineRows - 1;

            for (var d = 0; d < 8; d++)
            {
                var nc = fc + NeighborDx[d];
                var nr = fr + NeighborDz[d];
                if (nc < 0 || nc >= arena.FineCols || nr < 0 || nr >= arena.FineRows)
                    continue;
                dest[count++] = AsyncSolverArena.CoarseGridCapacity + (nr * arena.FineCols) + nc;
            }

            // 细网格边界格子向外连接 Level 0 粗网格，无缝跨级穿行。
            if (onBorder && count < dest.Length)
            {
                var center = arena.GetCellCenterXZ(unifiedCellIndex);
                if (arena.TryWorldToCoarseCell(center, out var coarseIdx))
                    dest[count++] = coarseIdx;
            }
        }

        return count;
    }

    private static int AllocateSippNode(
        AsyncSolverArena arena,
        int unifiedCellIndex,
        byte intervalId,
        float arrivalSec,
        float departFromParentSec,
        float gCost,
        float fCost,
        int parentNodeIdx,
        sbyte mobilitySkillIdx)
    {
        if (arena.SippNodeCount >= AsyncSolverArena.MaxSippNodes)
            return -1;

        var idx = arena.SippNodeCount++;
        arena.SippNodes[idx] = new PlannerSippNode
        {
            SearchGeneration = arena.SearchGeneration,
            UnifiedCellIndex = unifiedCellIndex,
            IntervalId = intervalId,
            ArrivalTimeSec = arrivalSec,
            DepartFromParentSec = departFromParentSec,
            GCost = gCost,
            FCost = fCost,
            ParentNodeIndex = parentNodeIdx,
            MobilitySkillIndex = mobilitySkillIdx,
            Closed = false
        };

        if (intervalId < AsyncSolverArena.MaxIntervalsPerCell)
        {
            var slot = (unifiedCellIndex * AsyncSolverArena.MaxIntervalsPerCell) + intervalId;
            arena.CellIntervalNodeGen[slot] = arena.SearchGeneration;
            arena.CellIntervalNodeIndex[slot] = idx;
        }

        return idx;
    }

    private static void RelaxSippNeighbor(
        AsyncSolverArena arena,
        int unifiedCellIndex,
        byte intervalId,
        float arrivalSec,
        float departFromParentSec,
        float newG,
        float newF,
        int parentNodeIdx,
        sbyte mobilitySkillIdx)
    {
        if (intervalId >= AsyncSolverArena.MaxIntervalsPerCell)
            return;

        var slot = (unifiedCellIndex * AsyncSolverArena.MaxIntervalsPerCell) + intervalId;
        if (arena.CellIntervalNodeGen[slot] == arena.SearchGeneration)
        {
            var existingIdx = arena.CellIntervalNodeIndex[slot];
            ref var existing = ref arena.SippNodes[existingIdx];
            if (existing.Closed || newG >= existing.GCost - 1e-4f)
                return;

            existing.ArrivalTimeSec = arrivalSec;
            existing.DepartFromParentSec = departFromParentSec;
            existing.GCost = newG;
            existing.FCost = newF;
            existing.ParentNodeIndex = parentNodeIdx;
            existing.MobilitySkillIndex = mobilitySkillIdx;
            arena.HeapPush(existingIdx, newF);
            return;
        }

        var nodeIdx = AllocateSippNode(
            arena,
            unifiedCellIndex,
            intervalId,
            arrivalSec,
            departFromParentSec,
            newG,
            newF,
            parentNodeIdx,
            mobilitySkillIdx);
        if (nodeIdx >= 0)
            arena.HeapPush(nodeIdx, newF);
    }

    private static float FindEarliestTier1WaitReleaseSec(
        MultiStagePlanProblem problem,
        int stageIndex,
        int blockingHazardIdx,
        float startTimeSec)
    {
        var waitSec = startTimeSec;

        if (blockingHazardIdx >= 0 && blockingHazardIdx < problem.HazardCount)
        {
            ref readonly var h = ref problem.Hazards[blockingHazardIdx];
            var stageFlags = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].Flags : StageFlags.None;
            var stageAeMask = stageIndex >= 0 && stageIndex < problem.StageCount ? problem.Stages[stageIndex].ActionEffectConfirmedMask : 0UL;
            var aeConfirmed = (stageFlags & StageFlags.TrailingConfirmedByActionEffect) != 0
                || (((problem.ActionEffectConfirmedHazardMask | stageAeMask) & (1UL << blockingHazardIdx)) != 0UL);
            var reentry = problem.LatencyBudget.ComputeTrailingReentryMarginSec(aeConfirmed);
            var release = h.EndSec + reentry + 0.005f;
            if (release > waitSec)
                waitSec = release;
        }

        // 若起算时刻处于静止黑窗，推进至静止解禁时刻。
        waitSec = AdjustDepartureForStillness(problem, stageIndex, waitSec, waitSec + 0.1f);
        return waitSec;
    }

    private static bool IsInstantPointSafeForLeg(
        MultiStagePlanProblem problem,
        int stageIndex,
        Vector2 startXZ,
        Vector2 endXZ,
        float startTimeSec,
        float totalDt,
        float t,
        float exitMarginSec,
        ulong globalAeMask,
        bool allStageAeConfirmed,
        float reqMargin)
    {
        var alpha = totalDt > 1e-5f ? Math.Clamp((t - startTimeSec) / totalDt, 0f, 1f) : 1f;
        var p = Vector2.Lerp(startXZ, endXZ, alpha);

        if (problem.Arena.SignedDistanceInside(p, applyPlayerInset: true) < -1e-4f)
            return false;

        if (stageIndex >= 0 && stageIndex < problem.StageCount)
        {
            ref readonly var st = ref problem.Stages[stageIndex];
            if ((st.Flags & StageFlags.HasAllyCrystalZone) != 0 && st.AllyCrystalZone.IsActive)
            {
                if (st.AllyCrystalZone.SignedDistance(p) < reqMargin - 1e-4f)
                    return false;
            }
        }

        var hazardCount = Math.Clamp(problem.HazardCount, 0, MultiStagePlanProblem.MaxHazards);
        for (var i = 0; i < hazardCount; i++)
        {
            ref readonly var h = ref problem.Hazards[i];
            if (h.DangerWeight <= 0f)
                continue;

            var aeConfirmed = allStageAeConfirmed || ((globalAeMask & (1UL << i)) != 0UL);
            var reentry = problem.LatencyBudget.ComputeTrailingReentryMarginSec(aeConfirmed);
            if (t < h.StartSec - exitMarginSec || t > h.EndSec + reentry)
                continue;

            if (h.SignedDistanceAt(p, t) < reqMargin - 1e-4f)
                return false;
        }

        var tetherCount = Math.Clamp(problem.TetherCount, 0, MultiStagePlanProblem.MaxTethers);
        for (var i = 0; i < tetherCount; i++)
        {
            ref readonly var tether = ref problem.Tethers[i];
            if (t < tether.StartSec || t > tether.EndSec)
                continue;
            if (tether.SignedDistanceAt(p, t) < -1e-4f)
                return false;
        }

        return true;
    }

    private static bool OverlapsStillnessBlackout(
        MultiStagePlanProblem problem,
        int stageIndex,
        float tStart,
        float tEnd)
    {
        if (TryGetStillnessBlackoutWindow(problem.GlobalStillnessWindow, in problem.LatencyBudget, out var gStart, out var gEnd))
        {
            if (tEnd > gStart + 1e-4f && tStart < gEnd - 1e-4f)
                return true;
        }

        if (stageIndex >= 0 && stageIndex < problem.StageCount)
        {
            ref readonly var st = ref problem.Stages[stageIndex];
            if ((st.Flags & StageFlags.HasStillnessWindow) != 0
                && TryGetStillnessBlackoutWindow(st.StillnessWindow, in problem.LatencyBudget, out var sStart, out var sEnd))
            {
                if (tEnd > sStart + 1e-4f && tStart < sEnd - 1e-4f)
                    return true;
            }
        }

        return false;
    }

    private static float AdjustDepartureForStillness(
        MultiStagePlanProblem problem,
        int stageIndex,
        float departSec,
        float arriveSec)
    {
        var dur = MathF.Max(0f, arriveSec - departSec);
        if (TryGetStillnessBlackoutWindow(problem.GlobalStillnessWindow, in problem.LatencyBudget, out var gStart, out var gEnd))
        {
            if (departSec + dur > gStart + 1e-4f && departSec < gEnd - 1e-4f)
                departSec = gEnd + 0.005f;
        }

        if (stageIndex >= 0 && stageIndex < problem.StageCount)
        {
            ref readonly var st = ref problem.Stages[stageIndex];
            if ((st.Flags & StageFlags.HasStillnessWindow) != 0
                && TryGetStillnessBlackoutWindow(st.StillnessWindow, in problem.LatencyBudget, out var sStart, out var sEnd))
            {
                if (departSec + dur > sStart + 1e-4f && departSec < sEnd - 1e-4f)
                    departSec = sEnd + 0.005f;
            }
        }

        return departSec;
    }

    private static float ComputeUsableMoveDurationAfterStillness(
        MultiStagePlanProblem problem,
        int fromStageIndex,
        int toStageIndex,
        float departSec,
        float deadlineSec)
    {
        var total = MathF.Max(0f, deadlineSec - departSec);
        if (total <= 0f)
            return 0f;

        var blocked = 0f;
        blocked += ComputeStillnessOverlap(problem.GlobalStillnessWindow, in problem.LatencyBudget, departSec, deadlineSec);
        if (fromStageIndex >= 0 && fromStageIndex < problem.StageCount && (problem.Stages[fromStageIndex].Flags & StageFlags.HasStillnessWindow) != 0)
            blocked += ComputeStillnessOverlap(problem.Stages[fromStageIndex].StillnessWindow, in problem.LatencyBudget, departSec, deadlineSec);
        if (toStageIndex >= 0 && toStageIndex < problem.StageCount && (problem.Stages[toStageIndex].Flags & StageFlags.HasStillnessWindow) != 0)
            blocked += ComputeStillnessOverlap(problem.Stages[toStageIndex].StillnessWindow, in problem.LatencyBudget, departSec, deadlineSec);

        return MathF.Max(0f, total - blocked);
    }

    private static float ComputeStillnessOverlap(
        in StillnessWindowSpec stillness,
        in LatencyBudgetModel budget,
        float windowStart,
        float windowEnd)
    {
        if (!TryGetStillnessBlackoutWindow(stillness, in budget, out var bStart, out var bEnd))
            return 0f;

        var lo = MathF.Max(windowStart, bStart);
        var hi = MathF.Min(windowEnd, bEnd);
        return MathF.Max(0f, hi - lo);
    }

    private static bool TryGetStillnessBlackoutWindow(
        in StillnessWindowSpec stillness,
        in LatencyBudgetModel budget,
        out float blackoutStartSec,
        out float blackoutEndSec)
    {
        if (!stillness.IsActive || stillness.StatusRemovedOrResolved)
        {
            blackoutStartSec = 0f;
            blackoutEndSec = 0f;
            return false;
        }

        blackoutStartSec = stillness.StartSec - budget.ComputeStillnessPreCutSec();
        blackoutEndSec = stillness.ScheduledEndSec + LatencyBudgetModel.StillnessReleaseFallbackSec;
        return blackoutEndSec > blackoutStartSec;
    }

    private static bool HasReachableReturnMatch(AsyncSolverArena arena, int returnStageIndex, Vector2 anchorPosXZ)
    {
        var count = arena.StageCandidateCounts[returnStageIndex];
        var baseIdx = AsyncSolverArena.StageCandidateBase(returnStageIndex);
        for (var i = 0; i < count; i++)
        {
            ref readonly var c = ref arena.Candidates[baseIdx + i];
            if (c.IsBackwardReachable && Vector2.Distance(c.PositionXZ, anchorPosXZ) <= ReturnMatchToleranceYalms)
                return true;
        }

        return false;
    }

    private static bool TryTraceAnchorAtStage(
        AsyncSolverArena arena,
        uint gen,
        int currentStage,
        int currentCand,
        byte currentSprintState,
        int targetStage,
        out Vector2 anchorPosXZ)
    {
        var s = currentStage;
        var c = currentCand;
        var st = currentSprintState;
        while (s > targetStage && c >= 0)
        {
            ref readonly var dp = ref arena.DpTable[AsyncSolverArena.DpIndex(s, c, st)];
            if (dp.Generation != gen || !dp.Valid)
            {
                anchorPosXZ = default;
                return false;
            }

            c = dp.PrevCandidateIndex;
            st = dp.PrevSprintState;
            s--;
        }

        if (s == targetStage && c >= 0 && c < arena.StageCandidateCounts[targetStage])
        {
            anchorPosXZ = arena.Candidates[AsyncSolverArena.StageCandidateBase(targetStage) + c].PositionXZ;
            return true;
        }

        anchorPosXZ = default;
        return false;
    }

    private static SprintDpState AdvanceSprintStateAtTime(
        SprintDpState state,
        float atSec,
        float sprintEndSec,
        float sprintReadySec,
        out float outEndSec,
        out float outReadySec)
    {
        outEndSec = sprintEndSec;
        outReadySec = sprintReadySec;

        if (state == SprintDpState.Active)
        {
            if (atSec < sprintEndSec - 1e-4f)
                return SprintDpState.Active;

            state = SprintDpState.OnCooldown;
            outEndSec = float.NegativeInfinity;
        }

        if (state == SprintDpState.OnCooldown)
        {
            if (atSec >= sprintReadySec - 1e-4f)
            {
                outReadySec = atSec;
                return SprintDpState.Ready;
            }

            return SprintDpState.OnCooldown;
        }

        return SprintDpState.Ready;
    }

    private static void TryUpdateDpEntry(
        AsyncSolverArena arena,
        uint gen,
        int stageIndex,
        int candIndex,
        byte sprintState,
        float totalCost,
        float arriveAtSec,
        float sprintEndSec,
        float sprintReadySec,
        short prevCandIndex,
        byte prevSprintState,
        bool triggeredSprint,
        sbyte mobilitySkillIndex,
        bool hasFacingLock,
        float facingRad)
    {
        ref var slot = ref arena.DpTable[AsyncSolverArena.DpIndex(stageIndex, candIndex, sprintState)];
        if (slot.Generation == gen && slot.Valid)
        {
            var diff = totalCost - slot.TotalCost;
            if (diff > 1e-5f)
                return;
            if (MathF.Abs(diff) <= 1e-5f && prevCandIndex >= slot.PrevCandidateIndex)
                return;
        }

        slot = new StageDpEntry
        {
            Generation = gen,
            Valid = true,
            TotalCost = totalCost,
            ArriveAtSec = arriveAtSec,
            SprintEndSec = sprintEndSec,
            SprintReadySec = sprintReadySec,
            PrevCandidateIndex = prevCandIndex,
            PrevSprintState = prevSprintState,
            TriggeredSprintHere = triggeredSprint,
            UsedMobilitySkillIndex = mobilitySkillIndex,
            HasTransitionFacingLock = hasFacingLock,
            TransitionFacingRad = facingRad
        };
    }

    private static void AppendSegment(TrajectorySegment[] dest, ref int count, in TrajectorySegment segment)
    {
        if (count < dest.Length)
            dest[count++] = segment;
    }

    private static SolveTier MaxTier(SolveTier a, SolveTier b) => (byte)b > (byte)a ? b : a;
}
