using System.Numerics;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>
/// 三级混合几何避险求解器（L0 解析直解 + L1 粗栅格 SIPP 时空走廊 + L2 局部解析精修与切线拉直）。
/// 严格单线程同步执行、热路径零 GC 堆分配，满足单帧 &lt; 0.5ms 预算与 FFXIV 0y AOE 质点精度。
/// </summary>
public sealed class HybridAvoidanceSolver
{
    private const byte EscapeIntervalId = 255;

    private static readonly int[] NeighborDx = [1, -1, 0, 0, 1, 1, -1, -1];
    private static readonly int[] NeighborDz = [0, 0, 1, -1, 1, -1, 1, -1];
    private static readonly float[] NeighborDistFactor = [1f, 1f, 1f, 1f, 1.41421356f, 1.41421356f, 1.41421356f, 1.41421356f];

    /// <summary>
    /// 执行单帧避险与目标站位求解。全部中间数据复用 <paramref name="workspace"/>，不产生堆分配。
    /// </summary>
    public SolverResult Solve(
        SolverWorkspace workspace,
        in WalkableDomain domain,
        ReadOnlySpan<HazardPrimitive> hazards,
        in GoalSpec goal,
        in SolverPlayerState player,
        float nowSec,
        in SolverConfig config,
        IComputeClock? computeClock = null)
    {
        var startUs = computeClock?.ElapsedMicroseconds ?? 0L;
        workspace.BeginFrame();

        var speed = player.MoveSpeedYalmsPerSec > 0.1f
            ? player.MoveSpeedYalmsPerSec
            : (config.DefaultPlayerSpeedYalmsPerSec > 0.1f ? config.DefaultPlayerSpeedYalmsPerSec : 6.0f);
        var sprintSpeed = config.SprintSpeedYalmsPerSec > speed ? config.SprintSpeedYalmsPerSec : 7.8f;

        // 1. 预处理并装填活跃危险原语，识别动态/多波次与防击退状态。
        var wantAntiKnockback = false;
        var hasDynamicOrMultiWave = false;
        var minStart = float.PositiveInfinity;
        var maxStart = float.NegativeInfinity;
        var minEnd = float.PositiveInfinity;
        var count = 0;

        for (var i = 0; i < hazards.Length && count < SolverWorkspace.MaxHazards; i++)
        {
            ref readonly var h = ref hazards[i];
            if (h.EndSec <= nowSec || h.DangerWeight <= 0f)
                continue;

            if (h.Kind == HazardKind.KnockbackPreImage)
            {
                var timeUntilKb = MathF.Max(0f, h.StartSec - nowSec);
                // 仅当真实观测到防击退免疫 Buff 上身且覆盖击退时刻才彻底豁免位移！
                if (player.HasObservedAntiKnockbackImmunity
                    && player.AntiKnockbackImmunityRemainingSec >= timeUntilKb)
                {
                    continue;
                }

                wantAntiKnockback = true;
            }

            workspace.Hazards[count++] = h;
            if (h.IsMovingOrRotating)
                hasDynamicOrMultiWave = true;
            if (h.StartSec < minStart) minStart = h.StartSec;
            if (h.StartSec > maxStart) maxStart = h.StartSec;
            if (h.EndSec < minEnd) minEnd = h.EndSec;
        }

        workspace.ActiveHazardCount = count;

        // 存在错开波次（如 Exaflare 连续推进或多波先后爆发）时强制走 L1 SIPP，防止 L0 近视走入死胡同。
        if (count >= 2 && ((maxStart - minStart) > 0.35f || maxStart >= minEnd - 0.05f))
            hasDynamicOrMultiWave = true;

        // 计算当前位置距必须移动的宽裕时间，供读条打断与滑步决策使用。
        var currentMandatoryMoveSec = ComputeMandatoryMoveTime(workspace, player.Position, nowSec, speed, config, out var immediateEscapeDir);

        // 2. L0 原地驻留 Horizon-Safe 闸门：当前位置在未来 >= 6s 内全波次安全且满足目标。
        var currentWalkable = domain.ContainsWalkable(player.Position, nowSec);
        if (currentWalkable)
        {
            var stayMinSdf = EvaluateMinSdfOverWindow(
                workspace,
                player.Position,
                nowSec,
                nowSec + config.L0HorizonSafeSec,
                config.SnapshotCushionSec);

            if (stayMinSdf >= config.SafetyMarginYalms - 1e-4f && goal.IsSatisfiedAt(player.Position))
            {
                workspace.Waypoints[0] = player.Position;
                workspace.WaypointCount = 1;
                return BuildResult(
                    needsMove: false,
                    targetPoint: player.Position,
                    nextWaypoint: player.Position,
                    waypointCount: 1,
                    hasSippWait: false,
                    waitPoint: Vector2.Zero,
                    waitDurationSec: 0f,
                    timeUntilMandatoryMoveSec: currentMandatoryMoveSec,
                    preferredSlidecastDir: Vector2.Zero,
                    mustInterruptCast: false,
                    wantAntiKnockback: wantAntiKnockback,
                    wantSprint: false,
                    tier: SolveTier.L0Stay,
                    targetMinHazardSdf: stayMinSdf,
                    evaluatedCandidates: 1,
                    expandedSippNodes: 0,
                    narrowGapRetries: 0,
                    startUs: startUs,
                    computeClock: computeClock);
            }
        }

        var evaluatedCandidates = 0;

        // 3. L0 解析直解 Fast Path（仅在无移动/旋转/多波次时启用，且必须满足到达后 >= 1.5s 安全驻留）。
        if (!hasDynamicOrMultiWave
            && TrySolveL0Analytic(
                workspace,
                domain,
                goal,
                player,
                nowSec,
                speed,
                config,
                out var l0Target,
                out var l0MinSdf,
                ref evaluatedCandidates))
        {
            var dist = Vector2.Distance(player.Position, l0Target);
            var needsMove = dist > config.ArrivalDeadbandYalms || !currentWalkable;
            var slideDir = dist > 1e-4f ? (l0Target - player.Position) / dist : Vector2.Zero;
            EvaluateCastAndSprintSignals(
                player,
                dist,
                speed,
                sprintSpeed,
                currentMandatoryMoveSec,
                needsMove,
                out var mustInterrupt,
                out var wantSprint);

            workspace.Waypoints[0] = l0Target;
            workspace.WaypointCount = 1;

            return BuildResult(
                needsMove: needsMove,
                targetPoint: l0Target,
                nextWaypoint: l0Target,
                waypointCount: 1,
                hasSippWait: false,
                waitPoint: Vector2.Zero,
                waitDurationSec: 0f,
                timeUntilMandatoryMoveSec: currentMandatoryMoveSec,
                preferredSlidecastDir: needsMove ? slideDir : Vector2.Zero,
                mustInterruptCast: mustInterrupt,
                wantAntiKnockback: wantAntiKnockback,
                wantSprint: wantSprint,
                tier: SolveTier.L0Analytic,
                targetMinHazardSdf: l0MinSdf,
                evaluatedCandidates: evaluatedCandidates,
                expandedSippNodes: 0,
                narrowGapRetries: 0,
                startUs: startUs,
                computeClock: computeClock);
        }

        // 4. L1 粗栅格 SIPP + L2 局部解析精修与切线拉直（含最多 MaxNarrowGapRetries 次窄缝封边重搜）。
        BuildCoarseGrid(workspace, domain, player.Position, nowSec, config);

        var dtStep = config.TimeStepSec > 0.05f ? config.TimeStepSec : 0.25f;
        var horizonLimitSec = nowSec + (64f * dtStep);
        var maxHazardEndSec = nowSec;
        for (var i = 0; i < workspace.ActiveHazardCount; i++)
        {
            if (workspace.Hazards[i].EndSec > maxHazardEndSec)
                maxHazardEndSec = workspace.Hazards[i].EndSec;
        }

        var ultimateHorizonEndSec = MathF.Min(horizonLimitSec, maxHazardEndSec);

        var totalExpanded = 0;
        var retries = 0;
        var maxRetries = Math.Max(0, config.MaxNarrowGapRetries);

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            var foundL1 = RunSippSearch(
                workspace,
                domain,
                goal,
                player.Position,
                nowSec,
                speed,
                ultimateHorizonEndSec,
                config,
                out var targetCell,
                out var coarseTargetPoint,
                out var arrivalAtTargetSec,
                out var targetIsUltimateSafe,
                out var hasWait,
                out var waitPoint,
                out var waitDurationSec,
                out var expandedThisRun);

            totalExpanded += expandedThisRun;

            if (!foundL1)
                break;

            // L2 阶段一：在目标粗格及 3×3 邻域做解析边界投影/交点枚举 + 投影梯度精修（精度 <= 0.01y）。
            var l2DwellEnd = targetIsUltimateSafe
                ? MathF.Max(arrivalAtTargetSec + config.TerminalDwellSec, ultimateHorizonEndSec)
                : arrivalAtTargetSec + config.TerminalDwellSec;

            if (!RefineEndpointAnalytically(
                    workspace,
                    domain,
                    goal,
                    player.Position,
                    targetCell,
                    coarseTargetPoint,
                    arrivalAtTargetSec,
                    l2DwellEnd,
                    nowSec,
                    config,
                    out var refinedTarget,
                    out var refinedMinSdf,
                    ref evaluatedCandidates))
            {
                // 证实该 Ambiguous 目标粗格真实安全缝宽度 < 2ε，封禁该格并重搜！
                workspace.AddBlockedEdge(-1, targetCell);
                retries++;
                continue;
            }

            // L2 阶段二：走廊切线拉直（String-Pulling + 解析圆切点/外扩顶点绕障）+ 窄缝通行闭环校验。
            if (!BuildRefinedPolyline(
                    workspace,
                    domain,
                    player.Position,
                    refinedTarget,
                    nowSec,
                    speed,
                    config,
                    out var failedFromCell,
                    out var failedToCell))
            {
                if (failedFromCell >= 0 && failedToCell >= 0 && attempt < maxRetries)
                {
                    workspace.AddBlockedEdge(failedFromCell, failedToCell);
                    retries++;
                    continue;
                }

                // 即使拉直受限，仍保留已验证安全的走廊折线与精修终点。
                BuildFallbackCorridorWaypoints(workspace, in domain, nowSec, in config, refinedTarget);
            }

            var nextWp = workspace.WaypointCount > 0 ? workspace.Waypoints[0] : refinedTarget;
            var distToNext = Vector2.Distance(player.Position, nextWp);
            var distToTarget = Vector2.Distance(player.Position, refinedTarget);
            var needsMove = distToTarget > config.ArrivalDeadbandYalms || hasWait || !currentWalkable;
            var slideDir = distToNext > 1e-4f
                ? (nextWp - player.Position) / distToNext
                : (distToTarget > 1e-4f ? (refinedTarget - player.Position) / distToTarget : immediateEscapeDir);

            EvaluateCastAndSprintSignals(
                player,
                distToTarget,
                speed,
                sprintSpeed,
                currentMandatoryMoveSec,
                needsMove,
                out var mustInterrupt,
                out var wantSprint);

            return BuildResult(
                needsMove: needsMove,
                targetPoint: refinedTarget,
                nextWaypoint: nextWp,
                waypointCount: workspace.WaypointCount,
                hasSippWait: hasWait,
                waitPoint: waitPoint,
                waitDurationSec: waitDurationSec,
                timeUntilMandatoryMoveSec: currentMandatoryMoveSec,
                preferredSlidecastDir: needsMove ? slideDir : Vector2.Zero,
                mustInterruptCast: mustInterrupt,
                wantAntiKnockback: wantAntiKnockback,
                wantSprint: wantSprint,
                tier: SolveTier.L2AnalyticRefined,
                targetMinHazardSdf: refinedMinSdf,
                evaluatedCandidates: evaluatedCandidates,
                expandedSippNodes: totalExpanded,
                narrowGapRetries: retries,
                startUs: startUs,
                computeClock: computeClock);
        }

        // 无可行步行逃生解：回落为不可避状态（不产生误导性抽搐打断，返回最近合法点）。
        var fallbackPoint = domain.ClampWalkable(player.Position, nowSec);
        workspace.Waypoints[0] = fallbackPoint;
        workspace.WaypointCount = 1;

        return BuildResult(
            needsMove: false,
            targetPoint: fallbackPoint,
            nextWaypoint: fallbackPoint,
            waypointCount: 1,
            hasSippWait: false,
            waitPoint: Vector2.Zero,
            waitDurationSec: 0f,
            timeUntilMandatoryMoveSec: currentMandatoryMoveSec,
            preferredSlidecastDir: immediateEscapeDir,
            mustInterruptCast: false,
            wantAntiKnockback: wantAntiKnockback,
            wantSprint: currentMandatoryMoveSec <= 0f,
            tier: SolveTier.Unavoidable,
            targetMinHazardSdf: EvaluateMinSdfAt(workspace, fallbackPoint, nowSec, config.SnapshotCushionSec),
            evaluatedCandidates: evaluatedCandidates,
            expandedSippNodes: totalExpanded,
            narrowGapRetries: retries,
            startUs: startUs,
            computeClock: computeClock);
    }

    // ==================== L0 解析直解 ====================

    private static bool TrySolveL0Analytic(
        SolverWorkspace ws,
        in WalkableDomain domain,
        in GoalSpec goal,
        in SolverPlayerState player,
        float nowSec,
        float speed,
        in SolverConfig config,
        out Vector2 bestPoint,
        out float bestMinSdf,
        ref int evaluatedCandidates)
    {
        bestPoint = player.Position;
        bestMinSdf = float.NegativeInfinity;

        Span<Vector2> candidates = stackalloc Vector2[112];
        var candCount = 0;

        // 1. 当前位置与目标理想点。
        AddUniqueCandidate(candidates, ref candCount, player.Position);
        Span<Vector2> smallBuf = stackalloc Vector2[10];
        var goalCandCount = goal.EmitGoalCandidates(player.Position, smallBuf);
        for (var i = 0; i < goalCandCount; i++)
            AddUniqueCandidate(candidates, ref candCount, smallBuf[i]);

        var margin = config.SafetyMarginYalms;
        var softMargin = MathF.Max(margin + 0.1f, config.SoftMarginYalms);

        // 2. 各原语外推法向投影点 + 解析特征点（月环内圈/十字内角/击退逆像）。
        for (var i = 0; i < ws.ActiveHazardCount; i++)
        {
            ref readonly var h = ref ws.Hazards[i];

            var projCount = h.EmitEscapeProjections(player.Position, margin + 0.01f, smallBuf);
            for (var p = 0; p < projCount; p++)
                AddUniqueCandidate(candidates, ref candCount, smallBuf[p]);

            var softCount = h.EmitEscapeProjections(player.Position, softMargin, smallBuf);
            for (var p = 0; p < softCount; p++)
                AddUniqueCandidate(candidates, ref candCount, smallBuf[p]);

            var featCount = h.EmitAnalyticalFeaturePoints(player.Position, margin + 0.01f, smallBuf);
            for (var f = 0; f < featCount; f++)
                AddUniqueCandidate(candidates, ref candCount, smallBuf[f]);

            // 与目标射程环的交点（如近战攻击圈与 Boss 周围圆/月环的交点）。
            if (goal.Kind is GoalKind.MeleeTargetRing or GoalKind.RangedCircle or GoalKind.PositionalSector or GoalKind.SoakDisk
                && goal.MaxRangeYalms > 0.1f
                && h.Kind is HazardKind.Circle or HazardKind.Donut)
            {
                var ringR = MathF.Max(0.1f, goal.MaxRangeYalms - 0.1f);
                var hR = h.Param1 + margin + 0.01f;
                if (TryIntersectCircles(goal.TargetPosition, ringR, h.Origin, hR, out var ix1, out var ix2))
                {
                    AddUniqueCandidate(candidates, ref candCount, ix1);
                    AddUniqueCandidate(candidates, ref candCount, ix2);
                }

                if (h.Kind == HazardKind.Donut && h.Param2 > margin + 0.1f
                    && TryIntersectCircles(goal.TargetPosition, ringR, h.Origin, h.Param2 - margin - 0.01f, out var dx1, out var dx2))
                {
                    AddUniqueCandidate(candidates, ref candCount, dx1);
                    AddUniqueCandidate(candidates, ref candCount, dx2);
                }
            }
        }

        // 3. 原语两两精确边界交点 + 近邻双原语解析中轴播种（Analytical Feature Seeding）。
        var pairSeedThreshold = 2f * config.CoarseResolutionYalms;
        for (var i = 0; i < ws.ActiveHazardCount; i++)
        {
            ref readonly var h1 = ref ws.Hazards[i];
            for (var j = i + 1; j < ws.ActiveHazardCount; j++)
            {
                ref readonly var h2 = ref ws.Hazards[j];
                SeedPairwiseAnalyticalCandidates(in h1, in h2, player.Position, margin, pairSeedThreshold, candidates, ref candCount);
            }
        }

        // 4. 对落在场地外的候选补一份边界投影副本（保留贴边解）。
        var rawCount = candCount;
        for (var i = 0; i < rawCount && candCount < candidates.Length; i++)
        {
            var c = candidates[i];
            if (!domain.ContainsWalkable(c, nowSec))
                AddUniqueCandidate(candidates, ref candCount, domain.ClampWalkable(c, nowSec));
        }

        // 5. 逐一做精确 SDF + 驻留期 + 直线段时空扫掠验证，选 J(c) 最小者。
        var bestCost = float.PositiveInfinity;
        var found = false;
        var horizonEnd = nowSec + config.L0HorizonSafeSec;

        for (var i = 0; i < candCount; i++)
        {
            evaluatedCandidates++;
            var c = candidates[i];

            if (!domain.ContainsWalkable(c, nowSec))
                continue;
            if (domain.IsBlockedBySoftObstacle(player.Position, c, nowSec))
                continue;

            var travelDist = Vector2.Distance(player.Position, c);
            var tArr = nowSec + (travelDist / speed);
            var checkEnd = MathF.Max(tArr + config.L0MinDwellSec, horizonEnd);

            var minSdf = EvaluateMinSdfOverWindow(ws, c, tArr, checkEnd, config.SnapshotCushionSec);
            if (minSdf < margin - 1e-3f)
                continue;

            // 先检查是否比当前最优更优，再做较重的直线段扫掠测试。
            var cost = goal.EvaluateCost(c, player.Position, minSdf);
            if (found && cost >= bestCost)
                continue;

            if (!IsSegmentSpatiotemporallySafe(ws, domain, player.Position, c, nowSec, speed, config, out _))
                continue;

            bestCost = cost;
            bestPoint = c;
            bestMinSdf = minSdf;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// 原语对解析边界交点与中轴播种（Analytical Feature Seeding）：
    /// 覆盖双圆窄安全缝（如 0.8y 夹缝）、圆-圆交点、圆-矩形交点、矩形-矩形交点与中轴安全袋。
    /// </summary>
    private static void SeedPairwiseAnalyticalCandidates(
        in HazardPrimitive h1,
        in HazardPrimitive h2,
        Vector2 referencePos,
        float margin,
        float proximityBand,
        Span<Vector2> dest,
        ref int count)
    {
        var c1 = h1.GetNominalCenter();
        var c2 = h2.GetNominalCenter();
        var r1 = h1.GetBoundingRadius();
        var r2 = h2.GetBoundingRadius();
        var centerDist = Vector2.Distance(c1, c2);
        if (centerDist > r1 + r2 + proximityBand)
            return;

        // 双圆/月环外圈：精确交点 + 解析中轴缝隙点。
        if (h1.Kind is HazardKind.Circle or HazardKind.Donut && h2.Kind is HazardKind.Circle or HazardKind.Donut)
        {
            var rad1 = h1.Param1 + margin + 0.01f;
            var rad2 = h2.Param1 + margin + 0.01f;

            if (TryIntersectCircles(h1.Origin, rad1, h2.Origin, rad2, out var p1, out var p2))
            {
                AddUniqueCandidate(dest, ref count, p1);
                AddUniqueCandidate(dest, ref count, p2);
            }

            // 窄安全缝解析中轴播种：两圆不重叠但间距极窄（如 0.6y~1.5y），直接播种两圆外边界连线的中点！
            if (centerDist > 1e-4f)
            {
                var u = (h2.Origin - h1.Origin) / centerDist;
                var gapInner = h1.Param1;
                var gapOuter = centerDist - h2.Param1;
                if (gapOuter > gapInner)
                {
                    var midDist = (gapInner + gapOuter) * 0.5f;
                    var midPt = h1.Origin + (u * midDist);
                    AddUniqueCandidate(dest, ref count, midPt);

                    var perp = new Vector2(-u.Y, u.X);
                    AddUniqueCandidate(dest, ref count, midPt + (perp * 0.5f));
                    AddUniqueCandidate(dest, ref count, midPt - (perp * 0.5f));
                }
            }

            // 若任一为月环，同时求另一圆与月环内圈的交点（月环内侧夹缝）。
            if (h1.Kind == HazardKind.Donut && h1.Param2 > margin + 0.05f
                && TryIntersectCircles(h1.Origin, h1.Param2 - margin - 0.01f, h2.Origin, rad2, out var d1, out var d2))
            {
                AddUniqueCandidate(dest, ref count, d1);
                AddUniqueCandidate(dest, ref count, d2);
            }

            if (h2.Kind == HazardKind.Donut && h2.Param2 > margin + 0.05f
                && TryIntersectCircles(h2.Origin, h2.Param2 - margin - 0.01f, h1.Origin, rad1, out var e1, out var e2))
            {
                AddUniqueCandidate(dest, ref count, e1);
                AddUniqueCandidate(dest, ref count, e2);
            }

            return;
        }

        // 通用近邻原语对：交替解析投影 + 中轴平均点（处理双矩形窄缝、圆-矩形切缝、扇形夹缝等）。
        var p1Out = h1.ProjectOutside(referencePos, margin + 0.01f);
        var p12 = h2.ProjectOutside(p1Out, margin + 0.01f);
        AddUniqueCandidate(dest, ref count, p12);

        var p2Out = h2.ProjectOutside(referencePos, margin + 0.01f);
        var p21 = h1.ProjectOutside(p2Out, margin + 0.01f);
        AddUniqueCandidate(dest, ref count, p21);

        // 对两原语中心连线取双向边界投影的中点，精准命中非圆原语间的平行窄通道！
        var b1 = h1.ProjectOutside(c2, 0f);
        var b2 = h2.ProjectOutside(c1, 0f);
        var medial = (b1 + b2) * 0.5f;
        AddUniqueCandidate(dest, ref count, medial);
    }

    // ==================== L1 粗栅格光栅化与 SIPP 搜索 ====================

    private static void BuildCoarseGrid(
        SolverWorkspace ws,
        in WalkableDomain domain,
        Vector2 playerPos,
        float nowSec,
        in SolverConfig config)
    {
        domain.GetSearchAabb(playerPos, 24f, out var min, out var max);
        // 留出 1 格缓冲并确保包含玩家。
        min = Vector2.Min(min, playerPos) - new Vector2(1.5f, 1.5f);
        max = Vector2.Max(max, playerPos) + new Vector2(1.5f, 1.5f);

        var spanX = MathF.Max(3f, max.X - min.X);
        var spanZ = MathF.Max(3f, max.Y - min.Y);
        var res = MathF.Max(1.0f, config.CoarseResolutionYalms);

        // 大场地（> 32y）自动在 [1.5y, 2.0y] 粗格步长内平滑自适应，与 50y 场地 ~625 格预算对齐。
        if (MathF.Max(spanX, spanZ) > 32f && res < 2.0f)
            res = 2.0f;

        var cols = (int)MathF.Ceiling(spanX / res);
        var rows = (int)MathF.Ceiling(spanZ / res);

        // 若场地过大导致格数超出 MaxCells (2048)，平滑放大粗格分辨率。
        if (cols * rows > SolverWorkspace.MaxCells)
        {
            var area = spanX * spanZ;
            res = MathF.Max(res, MathF.Sqrt(area / (SolverWorkspace.MaxCells - 64)) + 0.05f);
            cols = Math.Clamp((int)MathF.Ceiling(spanX / res), 1, SolverWorkspace.MaxCells);
            rows = Math.Clamp((int)MathF.Ceiling(spanZ / res), 1, SolverWorkspace.MaxCells / cols);
        }

        ws.GridOrigin = min;
        ws.GridResolution = res;
        ws.GridCols = cols;
        ws.GridRows = rows;

        var cellRadius = 0.70710678f * res;
        var margin = config.SafetyMarginYalms;
        var gen = ws.CellGeneration;

        // 增量坐标初始化本帧格状态（避免内层除法/取模）。
        var halfRes = res * 0.5f;
        var idx = 0;
        for (var gz = 0; gz < rows; gz++)
        {
            var cz = min.Y + (gz * res) + halfRes;
            for (var gx = 0; gx < cols; gx++)
            {
                var cx = min.X + (gx * res) + halfRes;
                ws.Cells[idx++] = new CoarseCell
                {
                    Generation = gen,
                    HazardMask = 0UL,
                    SafeTimeMask = ulong.MaxValue,
                    IsWalkable = domain.CellIntersectsWalkable(new Vector2(cx, cz), cellRadius, nowSec),
                    IsAmbiguous = false,
                    IntervalCount = 0,
                    IntervalsBuilt = false
                };
            }
        }

        // 按原语 AABB 增量更新相交粗格（非全图扫描！）。
        var dt = config.TimeStepSec > 0.05f ? config.TimeStepSec : 0.25f;
        var invDt = 1f / dt;
        var cushion = config.SnapshotCushionSec;
        var killThreshold = -(cellRadius + margin);
        var touchThreshold = cellRadius + margin;

        for (var k = 0; k < ws.ActiveHazardCount; k++)
        {
            ref readonly var h = ref ws.Hazards[k];
            var hazardBit = 1UL << k;

            var dangerStart = MathF.Max(nowSec, h.StartSec - cushion);
            var dangerEnd = h.EndSec;
            if (dangerEnd <= nowSec)
                continue;

            var bitStart = Math.Clamp((int)MathF.Floor((dangerStart - nowSec) * invDt), 0, 63);
            var bitEnd = Math.Clamp((int)MathF.Ceiling((dangerEnd - nowSec) * invDt) - 1, bitStart, 63);
            var staticDangerMask = BuildBitRangeMask(bitStart, bitEnd);

            h.ComputeAabb(out var hMin, out var hMax, touchThreshold);
            var gx0 = Math.Clamp((int)MathF.Floor((hMin.X - min.X) / res), 0, cols - 1);
            var gx1 = Math.Clamp((int)MathF.Floor((hMax.X - min.X) / res), 0, cols - 1);
            var gz0 = Math.Clamp((int)MathF.Floor((hMin.Y - min.Y) / res), 0, rows - 1);
            var gz1 = Math.Clamp((int)MathF.Floor((hMax.Y - min.Y) / res), 0, rows - 1);

            // 预计算静态原语宽相圆/半平面剔除参数，跳过 AABB 角落、月环内洞与扇形背侧无效格；圆与月环内层直判避免多余开方。
            var useRadialCull = !h.IsMovingOrRotating && h.Kind is HazardKind.Circle or HazardKind.Donut or HazardKind.Cone or HazardKind.DonutSector;
            var outerCullSq = useRadialCull ? (h.Param1 + touchThreshold) * (h.Param1 + touchThreshold) : 0f;
            var innerSafeR = (!h.IsMovingOrRotating && h.Kind is HazardKind.Donut or HazardKind.DonutSector)
                ? MathF.Max(0f, h.Param2 - touchThreshold)
                : 0f;
            var innerSafeSq = innerSafeR * innerSafeR;
            var circleKillR = (!h.IsMovingOrRotating && h.Kind == HazardKind.Circle)
                ? MathF.Max(0f, h.Param1 - touchThreshold)
                : -1f;
            var circleKillSq = circleKillR >= 0f ? circleKillR * circleKillR : -1f;
            var donutKillInR = (!h.IsMovingOrRotating && h.Kind == HazardKind.Donut) ? h.Param2 + touchThreshold : 0f;
            var donutKillOutR = (!h.IsMovingOrRotating && h.Kind == HazardKind.Donut) ? h.Param1 - touchThreshold : -1f;
            var useDonutDirectKill = donutKillOutR >= donutKillInR;
            var donutKillInSq = useDonutDirectKill ? donutKillInR * donutKillInR : 0f;
            var donutKillOutSq = useDonutDirectKill ? donutKillOutR * donutKillOutR : 0f;
            var useConeBackCull = !h.IsMovingOrRotating && h.Kind is HazardKind.Cone or HazardKind.DonutSector
                                  && (h.Kind == HazardKind.Cone ? h.Param2 : h.Param3) < (MathF.PI * 0.48f);
            var coneFwd = useConeBackCull ? HazardPrimitive.DirectionFromFacing(h.FacingRadians) : Vector2.Zero;

            for (var gz = gz0; gz <= gz1; gz++)
            {
                var rowOffset = gz * cols;
                var cz = min.Y + (gz * res) + halfRes;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    ref var cell = ref ws.Cells[rowOffset + gx];
                    if (!cell.IsWalkable)
                        continue;

                    var center = new Vector2(min.X + (gx * res) + halfRes, cz);

                    if (!h.IsMovingOrRotating)
                    {
                        if (useRadialCull)
                        {
                            var delta = center - h.Origin;
                            var dSq = delta.LengthSquared();
                            if (dSq > outerCullSq || (innerSafeSq > 0f && dSq < innerSafeSq))
                                continue;
                            if (circleKillSq >= 0f)
                            {
                                if (dSq <= circleKillSq)
                                {
                                    cell.SafeTimeMask &= ~staticDangerMask;
                                    cell.HazardMask |= hazardBit;
                                }
                                else
                                {
                                    cell.HazardMask |= hazardBit;
                                    cell.IsAmbiguous = true;
                                }

                                continue;
                            }

                            if (h.Kind == HazardKind.Donut)
                            {
                                if (useDonutDirectKill && dSq >= donutKillInSq && dSq <= donutKillOutSq)
                                {
                                    cell.SafeTimeMask &= ~staticDangerMask;
                                    cell.HazardMask |= hazardBit;
                                }
                                else
                                {
                                    cell.HazardMask |= hazardBit;
                                    cell.IsAmbiguous = true;
                                }

                                continue;
                            }

                            if (useConeBackCull && Vector2.Dot(delta, coneFwd) < -touchThreshold)
                                continue;
                        }

                        var sdf = h.SignedDistance(center);
                        // 严格 1-Lipschitz 单原语判据：仅当单个原语完全吞没整个粗格+裕度才清 SafeTimeMask！
                        if (sdf <= killThreshold)
                        {
                            cell.SafeTimeMask &= ~staticDangerMask;
                            cell.HazardMask |= hazardBit;
                        }
                        else if (sdf < touchThreshold)
                        {
                            // 多原语联合覆盖或部分切格：仅标 Ambiguous，保留乐观可通，绝不吞窄缝！
                            cell.HazardMask |= hazardBit;
                            cell.IsAmbiguous = true;
                        }
                    }
                    else
                    {
                        // 移动/旋转原语：先做轨道包围快速剔除，再按单 bit 中心采样并以 [b-1, b+1]（±0.25s）时间包络保守膨胀防混叠。
                        if (h.Kind == HazardKind.Circle && MathF.Abs(h.AngularVelocityRadPerSec) < 1e-5f)
                        {
                            var p0 = h.Origin + (h.LinearVelocity * (dangerStart - h.MotionRefSec));
                            var p1 = h.Origin + (h.LinearVelocity * (dangerEnd - h.MotionRefSec));
                            var seg = p1 - p0;
                            var segLenSq = seg.LengthSquared();
                            var u = segLenSq > 1e-6f ? Math.Clamp(Vector2.Dot(center - p0, seg) / segLenSq, 0f, 1f) : 0f;
                            var closest = p0 + (seg * u);
                            var maxDist = h.Param1 + touchThreshold;
                            if (Vector2.DistanceSquared(center, closest) > maxDist * maxDist)
                                continue;
                        }

                        var touched = false;
                        ulong movingKillMask = 0UL;

                        for (var b = bitStart; b <= bitEnd; b++)
                        {
                            var tMid = nowSec + ((b + 0.5f) * dt);
                            var sdfMid = h.SignedDistanceAt(center, tMid);

                            if (sdfMid <= killThreshold)
                            {
                                touched = true;
                                var loBit = Math.Max(0, b - 1);
                                var hiBit = Math.Min(63, b + 1);
                                movingKillMask |= BuildBitRangeMask(loBit, hiBit);
                            }
                            else if (sdfMid < touchThreshold)
                            {
                                touched = true;
                                cell.IsAmbiguous = true;
                            }
                        }

                        if (touched)
                        {
                            cell.HazardMask |= hazardBit;
                            if (movingKillMask != 0UL)
                                cell.SafeTimeMask &= ~movingKillMask;
                        }
                    }
                }
            }
        }
    }

    private static bool RunSippSearch(
        SolverWorkspace ws,
        in WalkableDomain domain,
        in GoalSpec goal,
        Vector2 playerPos,
        float nowSec,
        float speed,
        float ultimateHorizonEndSec,
        in SolverConfig config,
        out int bestTargetCell,
        out Vector2 bestTargetPoint,
        out float bestArrivalSec,
        out bool bestTargetIsUltimateSafe,
        out bool hasSippWait,
        out Vector2 waitPoint,
        out float waitDurationSec,
        out int expandedNodes)
    {
        ws.BeginSippSearch();

        bestTargetCell = -1;
        bestTargetPoint = playerPos;
        bestArrivalSec = nowSec;
        bestTargetIsUltimateSafe = false;
        hasSippWait = false;
        waitPoint = Vector2.Zero;
        waitDurationSec = 0f;
        expandedNodes = 0;

        var startCell = WorldToClampedCellIndex(ws, playerPos);
        if (!ws.Cells[startCell].IsWalkable)
        {
            startCell = FindNearestWalkableCell(ws, playerPos);
            if (startCell < 0)
                return false;
        }

        EnsureCellIntervals(ws, startCell, nowSec, config.TimeStepSec);

        // 寻找覆盖当前时刻的安全区间；若起点当前已处于活跃险境则创建紧急脱困节点。
        var startIntervalId = FindIntervalContaining(ws, startCell, nowSec);
        var startNodeIdx = AllocateSippNode(
            ws,
            startCell,
            startIntervalId >= 0 ? (byte)startIntervalId : EscapeIntervalId,
            arrivalTimeSec: nowSec,
            departFromParentSec: nowSec,
            gCost: 0f,
            fCost: 0f,
            parentNodeIndex: -1);

        if (startNodeIdx < 0)
            return false;

        ws.HeapPush(startNodeIdx, 0f);

        var cols = ws.GridCols;
        var rows = ws.GridRows;
        var res = ws.GridResolution;
        var dtStep = config.TimeStepSec > 0.05f ? config.TimeStepSec : 0.25f;
        var horizonLimitSec = nowSec + (64f * dtStep);
        var dwellReq = config.TerminalDwellSec;

        var bestTerminalNode = -1;
        var bestTerminalCost = float.PositiveInfinity;

        while (ws.OpenHeapCount > 0 && expandedNodes < config.MaxSippExpandedNodes)
        {
            var entry = ws.HeapPop();
            var nodeIdx = entry.NodeIndex;
            ref var node = ref ws.SippNodes[nodeIdx];
            if (node.Closed)
                continue;

            // 全局最优剪枝：仅在已找到全周期安全终态（或超过非终态巨大惩罚）后截断。
            if (bestTerminalNode >= 0 && entry.FCost > bestTerminalCost + 1.0f)
                break;

            node.Closed = true;
            expandedNodes++;

            var cellIdx = node.CellIndex;
            var gx = cellIdx % cols;
            var gz = cellIdx / cols;
            var cellCenter = GetCellCenter(ws, gx, gz);

            // 检查是否可作为合法终点：优先全周期安全（UltimatelySafe），其次才接受仅满足 TerminalDwell 的临时安全格。
            if (node.IntervalId != EscapeIntervalId && !ws.IsEdgeBlocked(-1, cellIdx))
            {
                var interval = ws.CellIntervals[(cellIdx * SolverWorkspace.MaxIntervalsPerCell) + node.IntervalId];
                var isUltimateSafe = interval.EndSec >= ultimateHorizonEndSec - 0.05f
                                     || interval.EndSec >= horizonLimitSec - 0.5f;
                var hasSufficientDwell = isUltimateSafe
                                         || (interval.EndSec - node.ArrivalTimeSec) >= dwellReq - 0.05f;

                if (hasSufficientDwell)
                {
                    var nonUltimatePenalty = isUltimateSafe ? 0f : 1000f;
                    // 快速代价下界剪枝（位移 + 射程惩罚下界）：若下界已劣于最佳终态直接跳过重探针！
                    var cellSlack = res * 0.75f;
                    var optimisticDist = MathF.Max(0f, Vector2.Distance(cellCenter, playerPos) - cellSlack);
                    var optimisticRangePen = goal.Kind == GoalKind.None
                        ? 0f
                        : MathF.Max(0f, goal.ComputeRangePenalty(cellCenter) - cellSlack) * goal.UptimeWeight;
                    var lowerBound = (optimisticDist * goal.DistanceWeight) + optimisticRangePen + nonUltimatePenalty;
                    if (bestTerminalNode < 0 || lowerBound < bestTerminalCost)
                    {
                        var probeEndSec = isUltimateSafe
                            ? MathF.Max(node.ArrivalTimeSec + dwellReq, ultimateHorizonEndSec)
                            : MathF.Min(interval.EndSec, node.ArrivalTimeSec + dwellReq);

                        if (TryProbeSafePointInCell(
                                ws,
                                domain,
                                cellIdx,
                                cellCenter,
                                playerPos,
                                goal,
                                node.ArrivalTimeSec,
                                probeEndSec,
                                nowSec,
                                config,
                                out var candidatePt,
                                out var candidateMinSdf))
                        {
                            var waitOverhead = MathF.Max(0f, (node.ArrivalTimeSec - nowSec) - (Vector2.Distance(playerPos, candidatePt) / speed));
                            var termCost = goal.EvaluateCost(candidatePt, playerPos, candidateMinSdf, extraPenalty: (waitOverhead * 1.5f) + nonUltimatePenalty);
                            if (termCost < bestTerminalCost)
                            {
                                bestTerminalCost = termCost;
                                bestTerminalNode = nodeIdx;
                                bestTargetCell = cellIdx;
                                bestTargetPoint = candidatePt;
                                bestArrivalSec = node.ArrivalTimeSec;
                                bestTargetIsUltimateSafe = isUltimateSafe;
                            }
                        }
                    }
                }
            }

            // 展开 8 邻域 SIPP 状态转移。
            var departMaxSec = node.IntervalId == EscapeIntervalId
                ? nowSec + 0.01f
                : ws.CellIntervals[(cellIdx * SolverWorkspace.MaxIntervalsPerCell) + node.IntervalId].EndSec;

            for (var dir = 0; dir < 8; dir++)
            {
                var nx = gx + NeighborDx[dir];
                var nz = gz + NeighborDz[dir];
                if ((uint)nx >= (uint)cols || (uint)nz >= (uint)rows)
                    continue;

                var neighborCell = (nz * cols) + nx;
                if (!ws.Cells[neighborCell].IsWalkable)
                    continue;

                if (ws.IsEdgeBlocked(cellIdx, neighborCell))
                    continue;

                // 对角移动禁止贴墙切角。
                if (dir >= 4)
                {
                    var orth1 = (gz * cols) + nx;
                    var orth2 = (nz * cols) + gx;
                    if (!ws.Cells[orth1].IsWalkable || !ws.Cells[orth2].IsWalkable)
                        continue;
                }

                var neighborCenter = GetCellCenter(ws, nx, nz);
                if (domain.IsBlockedBySoftObstacle(cellCenter, neighborCenter, nowSec))
                    continue;

                EnsureCellIntervals(ws, neighborCell, nowSec, dtStep);
                var nIntCount = ws.Cells[neighborCell].IntervalCount;
                if (nIntCount == 0)
                    continue;

                var stepDist = res * NeighborDistFactor[dir];
                var travelTime = stepDist / speed;

                var baseOffset = neighborCell * SolverWorkspace.MaxIntervalsPerCell;
                for (byte nInt = 0; nInt < nIntCount; nInt++)
                {
                    var targetInterval = ws.CellIntervals[baseOffset + nInt];
                    // SIPP 安全进入约束：目标格存在尚未结束的危险（interval.Start > arrival）时，
                    // 须在前驱安全格等待至目标格安全区间真正开启再启程，防止提前跨越格边界踩入未消散波次。
                    var tDepart = MathF.Max(node.ArrivalTimeSec, targetInterval.StartSec);
                    var tEnter = tDepart + travelTime;
                    if (tEnter > targetInterval.EndSec - 0.02f)
                        continue;

                    // 必须保证等待离开期间前驱格本身依然安全！
                    if (tDepart > departMaxSec + 1e-4f)
                        continue;

                    var waitPenalty = (tDepart - node.ArrivalTimeSec) * speed * 0.35f;
                    var newG = node.GCost + (stepDist * MathF.Max(0.25f, goal.DistanceWeight)) + waitPenalty;
                    var hCost = ComputeAdmissibleHeuristic(neighborCenter, goal);
                    var newF = newG + hCost;

                    var slot = baseOffset + nInt;
                    if (ws.CellIntervalNodeGen[slot] == ws.SearchGeneration)
                    {
                        var existingIdx = ws.CellIntervalNodeIndex[slot];
                        ref var existing = ref ws.SippNodes[existingIdx];
                        if (existing.Closed || newG >= existing.GCost - 1e-4f)
                            continue;

                        existing.ArrivalTimeSec = tEnter;
                        existing.DepartFromParentSec = tDepart;
                        existing.GCost = newG;
                        existing.FCost = newF;
                        existing.ParentNodeIndex = nodeIdx;
                        ws.HeapPush(existingIdx, newF);
                    }
                    else
                    {
                        var createdIdx = AllocateSippNode(ws, neighborCell, nInt, tEnter, tDepart, newG, newF, nodeIdx);
                        if (createdIdx < 0)
                            continue;
                        ws.CellIntervalNodeGen[slot] = ws.SearchGeneration;
                        ws.CellIntervalNodeIndex[slot] = createdIdx;
                        ws.HeapPush(createdIdx, newF);
                    }
                }
            }
        }

        if (bestTerminalNode < 0)
            return false;

        // 回溯走廊并提取 SIPP 原地等待点。
        ReconstructCorridor(ws, in domain, bestTerminalNode, playerPos, nowSec, in config, out hasSippWait, out waitPoint, out waitDurationSec);
        return true;
    }

    private static void ReconstructCorridor(
        SolverWorkspace ws,
        in WalkableDomain domain,
        int terminalNodeIdx,
        Vector2 playerPos,
        float nowSec,
        in SolverConfig config,
        out bool hasSippWait,
        out Vector2 waitPoint,
        out float waitDurationSec)
    {
        hasSippWait = false;
        waitPoint = Vector2.Zero;
        waitDurationSec = 0f;

        var len = 0;
        var cur = terminalNodeIdx;
        while (cur >= 0 && len < SolverWorkspace.MaxCorridorLength)
        {
            ref readonly var n = ref ws.SippNodes[cur];
            ws.CorridorCells[len] = n.CellIndex;
            ws.CorridorArrivalTimes[len] = n.ArrivalTimeSec;
            ws.CorridorDepartTimes[len] = n.DepartFromParentSec;
            len++;
            cur = n.ParentNodeIndex;
        }

        // 反转成 起点 -> 终点 顺序。
        for (var i = 0; i < len / 2; i++)
        {
            var j = len - 1 - i;
            (ws.CorridorCells[i], ws.CorridorCells[j]) = (ws.CorridorCells[j], ws.CorridorCells[i]);
            (ws.CorridorArrivalTimes[i], ws.CorridorArrivalTimes[j]) = (ws.CorridorArrivalTimes[j], ws.CorridorArrivalTimes[i]);
            (ws.CorridorDepartTimes[i], ws.CorridorDepartTimes[j]) = (ws.CorridorDepartTimes[j], ws.CorridorDepartTimes[i]);
        }

        ws.CorridorLength = len;

        // 检查首次显著等待（离开下一跳的时间晚于到达本格的时间 > 0.05s）。
        for (var i = 0; i < len - 1; i++)
        {
            var waitSec = ws.CorridorDepartTimes[i + 1] - ws.CorridorArrivalTimes[i];
            if (waitSec > 0.05f)
            {
                hasSippWait = true;
                var cell = ws.CorridorCells[i];
                if (i == 0)
                {
                    waitPoint = playerPos;
                }
                else
                {
                    var center = GetCellCenter(ws, cell % ws.GridCols, cell / ws.GridCols);
                    waitPoint = ProjectAmbiguousCellPoint(
                        ws,
                        in domain,
                        cell,
                        center,
                        ws.CorridorArrivalTimes[i],
                        ws.CorridorDepartTimes[i + 1],
                        nowSec,
                        in config);
                }
                waitDurationSec = waitSec;
                break;
            }
        }
    }

    // ==================== L2 局部解析精修与切线拉直 ====================

    private static bool RefineEndpointAnalytically(
        SolverWorkspace ws,
        in WalkableDomain domain,
        in GoalSpec goal,
        Vector2 playerPos,
        int targetCell,
        Vector2 seedPoint,
        float arrivalSec,
        float dwellEnd,
        float nowSec,
        in SolverConfig config,
        out Vector2 refinedPoint,
        out float refinedMinSdf,
        ref int evaluatedCandidates)
    {
        refinedPoint = seedPoint;
        refinedMinSdf = float.NegativeInfinity;

        var gx = targetCell % ws.GridCols;
        var gz = targetCell / ws.GridCols;
        var cellCenter = GetCellCenter(ws, gx, gz);

        // 合并目标格 3×3 邻域的 HazardMask，O(1) 宽相剔除无关原语！
        ulong localMask = 0UL;
        for (var dz = -1; dz <= 1; dz++)
        {
            var nz = gz + dz;
            if ((uint)nz >= (uint)ws.GridRows) continue;
            for (var dx = -1; dx <= 1; dx++)
            {
                var nx = gx + dx;
                if ((uint)nx >= (uint)ws.GridCols) continue;
                localMask |= ws.Cells[(nz * ws.GridCols) + nx].HazardMask;
            }
        }

        Span<int> localIndices = stackalloc int[SolverWorkspace.MaxHazards];
        var localCount = ExtractMaskIndices(localMask, ws.ActiveHazardCount, localIndices);

        var margin = config.SafetyMarginYalms;

        // 枚举局部解析候选点（含原语投影、两两交点、解析中轴播种与目标理想点）。
        Span<Vector2> candidates = stackalloc Vector2[64];
        var candCount = 0;
        AddUniqueCandidate(candidates, ref candCount, seedPoint);
        AddUniqueCandidate(candidates, ref candCount, cellCenter);

        Span<Vector2> smallBuf = stackalloc Vector2[10];
        var goalCands = goal.EmitGoalCandidates(playerPos, smallBuf);
        var maxNeighborOffset = ws.GridResolution * 1.5f;
        for (var i = 0; i < goalCands; i++)
        {
            // 把目标理想点钳位到 3×3 邻域内参与精修。
            var delta = smallBuf[i] - cellCenter;
            var dLen = delta.Length();
            var clamped = dLen > maxNeighborOffset ? cellCenter + (delta * (maxNeighborOffset / dLen)) : smallBuf[i];
            AddUniqueCandidate(candidates, ref candCount, clamped);
        }

        for (var li = 0; li < localCount; li++)
        {
            ref readonly var h = ref ws.Hazards[localIndices[li]];
            if (!IsHazardActiveInWindow(in h, arrivalSec, dwellEnd, config.SnapshotCushionSec))
                continue;

            var snap = h.IsMovingOrRotating ? h.AtTime(arrivalSec) : h;
            var p1 = snap.EmitEscapeProjections(seedPoint, margin + 0.01f, smallBuf);
            for (var p = 0; p < p1; p++)
                AddUniqueCandidate(candidates, ref candCount, smallBuf[p]);

            var f1 = snap.EmitAnalyticalFeaturePoints(seedPoint, margin + 0.01f, smallBuf);
            for (var f = 0; f < f1; f++)
                AddUniqueCandidate(candidates, ref candCount, smallBuf[f]);

            for (var lj = li + 1; lj < localCount; lj++)
            {
                ref readonly var h2 = ref ws.Hazards[localIndices[lj]];
                if (!IsHazardActiveInWindow(in h2, arrivalSec, dwellEnd, config.SnapshotCushionSec))
                    continue;
                var snap2 = h2.IsMovingOrRotating ? h2.AtTime(arrivalSec) : h2;
                SeedPairwiseAnalyticalCandidates(in snap, in snap2, seedPoint, margin, ws.GridResolution * 2f, candidates, ref candCount);
            }
        }

        var found = false;
        var bestCost = float.PositiveInfinity;
        var bestPt = seedPoint;
        var bestSdf = float.NegativeInfinity;

        for (var i = 0; i < candCount; i++)
        {
            evaluatedCandidates++;
            var c = domain.ClampWalkable(candidates[i], nowSec);
            if (!domain.ContainsWalkable(c, nowSec))
                continue;

            // 限制在目标 3×3 邻域内，不跳离 L1 拓扑走廊。
            if (Vector2.Distance(c, cellCenter) > maxNeighborOffset + 0.5f)
                continue;

            var sdf = EvaluateMinSdfOverWindowMasked(ws, localMask, c, arrivalSec, dwellEnd, config.SnapshotCushionSec);
            if (sdf < margin - 1e-3f)
                continue;

            var cost = goal.EvaluateCost(c, playerPos, sdf);
            if (!found || cost < bestCost)
            {
                found = true;
                bestCost = cost;
                bestPt = c;
                bestSdf = sdf;
            }
        }

        if (!found)
            return false;

        // 2~3 步投影梯度精修（精确收敛至 0.01y）。
        Span<float> stepSizes = stackalloc float[3];
        stepSizes[0] = 0.35f;
        stepSizes[1] = 0.12f;
        stepSizes[2] = 0.03f;
        var current = bestPt;
        var currentCost = bestCost;
        var currentSdf = bestSdf;

        for (var iter = 0; iter < stepSizes.Length; iter++)
        {
            var grad = goal.ComputeGradient(current, playerPos);
            var gradLen = grad.Length();
            if (gradLen < 1e-4f)
                break;

            var trial = current - ((grad / gradLen) * stepSizes[iter]);
            trial = domain.ClampWalkable(trial, nowSec);

            // 解析外推投影回所有活跃局部原语的安全边界（保证精确贴边 ε = 0.25y）。
            for (var li = 0; li < localCount; li++)
            {
                ref readonly var h = ref ws.Hazards[localIndices[li]];
                if (!IsHazardActiveInWindow(in h, arrivalSec, dwellEnd, config.SnapshotCushionSec))
                    continue;
                var snap = h.IsMovingOrRotating ? h.AtTime(arrivalSec) : h;
                if (snap.SignedDistance(trial) < margin)
                    trial = snap.ProjectOutside(trial, margin + 0.005f);
            }

            trial = domain.ClampWalkable(trial, nowSec);
            if (!domain.ContainsWalkable(trial, nowSec))
                continue;

            var trialSdf = EvaluateMinSdfOverWindowMasked(ws, localMask, trial, arrivalSec, dwellEnd, config.SnapshotCushionSec);
            if (trialSdf < margin - 1e-3f)
                continue;

            var trialCost = goal.EvaluateCost(trial, playerPos, trialSdf);
            if (trialCost < currentCost - 1e-4f)
            {
                current = trial;
                currentCost = trialCost;
                currentSdf = trialSdf;
            }
        }

        refinedPoint = current;
        refinedMinSdf = currentSdf;
        return true;
    }

    private static bool BuildRefinedPolyline(
        SolverWorkspace ws,
        in WalkableDomain domain,
        Vector2 startPos,
        Vector2 endPos,
        float nowSec,
        float speed,
        in SolverConfig config,
        out int failedFromCell,
        out int failedToCell)
    {
        failedFromCell = -1;
        failedToCell = -1;

        var corridorLen = ws.CorridorLength;
        if (corridorLen <= 0)
        {
            ws.Waypoints[0] = endPos;
            ws.WaypointCount = 1;
            return true;
        }

        // 收集走廊关键点（保留全部 SIPP 等待点为必经锚点）。
        Span<Vector2> rawPoints = stackalloc Vector2[Math.Min(corridorLen + 1, SolverWorkspace.MaxCorridorLength)];
        Span<float> rawTimes = stackalloc float[rawPoints.Length];
        Span<bool> isWaitAnchor = stackalloc bool[rawPoints.Length];

        var rawCount = 0;
        rawPoints[rawCount] = startPos;
        rawTimes[rawCount] = nowSec;
        isWaitAnchor[rawCount] = false;
        rawCount++;

        for (var i = 1; i < corridorLen - 1 && rawCount < rawPoints.Length - 1; i++)
        {
            var cell = ws.CorridorCells[i];
            var tAt = ws.CorridorArrivalTimes[i];
            var tEnterStart = MathF.Min(tAt, ws.CorridorDepartTimes[i]);
            var tDepart = MathF.Max(tAt, ws.CorridorDepartTimes[i + 1]);
            // 对 Ambiguous 中间格中心做解析边界外推投影（覆盖启程进入至离开的全窗口），消除格心擦边并避免误触发整图重搜。
            var pt = ProjectAmbiguousCellPoint(
                ws,
                in domain,
                cell,
                GetCellCenter(ws, cell % ws.GridCols, cell / ws.GridCols),
                tEnterStart,
                tDepart,
                nowSec,
                in config);

            rawPoints[rawCount] = pt;
            rawTimes[rawCount] = tAt;
            var waitSec = ws.CorridorDepartTimes[i + 1] - ws.CorridorArrivalTimes[i];
            isWaitAnchor[rawCount] = waitSec > 0.05f;
            rawCount++;
        }

        // 若起点本身就是一个等待点，标为等待锚点。
        if (corridorLen >= 2 && (ws.CorridorDepartTimes[1] - ws.CorridorArrivalTimes[0]) > 0.05f)
            isWaitAnchor[0] = true;

        rawPoints[rawCount] = endPos;
        rawTimes[rawCount] = ws.CorridorArrivalTimes[corridorLen - 1];
        isWaitAnchor[rawCount] = true;
        rawCount++;

        // 分段执行 String-Pulling + 解析切线绕障。
        var wpCount = 0;
        var segStart = 0;
        var curTime = nowSec;

        while (segStart < rawCount - 1)
        {
            // 找到下一个强制等待锚点或终点。
            var segEnd = segStart + 1;
            while (segEnd < rawCount - 1 && !isWaitAnchor[segEnd])
                segEnd++;

            // 若当前起点有等待，推进起跑时间。
            if (segStart == 0 && corridorLen >= 2)
            {
                var startWait = ws.CorridorDepartTimes[1] - ws.CorridorArrivalTimes[0];
                if (startWait > 0.05f)
                    curTime += startWait;
            }
            else if (segStart > 0 && segStart < corridorLen - 1)
            {
                var midWait = ws.CorridorDepartTimes[segStart + 1] - ws.CorridorArrivalTimes[segStart];
                if (midWait > 0.05f)
                    curTime += midWait;
            }

            var cursor = segStart;
            while (cursor < segEnd)
            {
                var fromPos = rawPoints[cursor];
                var jumped = false;

                // 贪心拉直：优先直连最远点。
                for (var target = segEnd; target > cursor; target--)
                {
                    var toPos = rawPoints[target];
                    if (IsSegmentSpatiotemporallySafe(ws, domain, fromPos, toPos, curTime, speed, config, out var blockingHazard))
                    {
                        AddWaypoint(ws, ref wpCount, toPos);
                        curTime += Vector2.Distance(fromPos, toPos) / speed;
                        cursor = target;
                        jumped = true;
                        break;
                    }

                    // 若直连终段仅被单一原语阻挡，尝试解析圆切点/外扩顶点构造最短切线绕行！
                    if (target == segEnd
                        && blockingHazard >= 0
                        && TryFindAnalyticTangentDetour(
                            ws,
                            domain,
                            fromPos,
                            toPos,
                            blockingHazard,
                            curTime,
                            speed,
                            config,
                            out var tangentPt))
                    {
                        AddWaypoint(ws, ref wpCount, tangentPt);
                        AddWaypoint(ws, ref wpCount, toPos);
                        curTime += (Vector2.Distance(fromPos, tangentPt) + Vector2.Distance(tangentPt, toPos)) / speed;
                        cursor = segEnd;
                        jumped = true;
                        break;
                    }
                }

                if (!jumped)
                {
                    // 相邻一步亦不安全：若涉及 Ambiguous 粗格，通知外层封边重搜！
                    var next = cursor + 1;
                    var cellA = cursor < corridorLen ? ws.CorridorCells[cursor] : -1;
                    var cellB = next < corridorLen ? ws.CorridorCells[next] : -1;
                    if (cellA >= 0 && cellB >= 0 && (ws.Cells[cellA].IsAmbiguous || ws.Cells[cellB].IsAmbiguous))
                    {
                        failedFromCell = cellA;
                        failedToCell = cellB;
                        return false;
                    }

                    AddWaypoint(ws, ref wpCount, rawPoints[next]);
                    curTime += Vector2.Distance(fromPos, rawPoints[next]) / speed;
                    cursor = next;
                }
            }

            segStart = segEnd;
        }

        if (wpCount == 0)
            AddWaypoint(ws, ref wpCount, endPos);

        ws.WaypointCount = wpCount;
        return true;
    }

    private static bool TryFindAnalyticTangentDetour(
        SolverWorkspace ws,
        in WalkableDomain domain,
        Vector2 from,
        Vector2 to,
        int hazardIndex,
        float startTimeSec,
        float speed,
        in SolverConfig config,
        out Vector2 bestTangent)
    {
        bestTangent = Vector2.Zero;
        if ((uint)hazardIndex >= (uint)ws.ActiveHazardCount)
            return false;

        ref readonly var rawH = ref ws.Hazards[hazardIndex];
        var midTime = startTimeSec + (Vector2.Distance(from, to) * 0.5f / speed);
        var h = rawH.IsMovingOrRotating ? rawH.AtTime(midTime) : rawH;
        var margin = config.SafetyMarginYalms + 0.08f;

        Span<Vector2> detourCandidates = stackalloc Vector2[10];
        var candCount = 0;

        switch (h.Kind)
        {
            case HazardKind.Circle:
            case HazardKind.Donut:
            {
                var r = h.Param1 + margin;
                // 精确解析圆切点（来自 from 与 to 的外部切点 + 垂直侧翼外扩点）。
                EmitCircleTangentWaypoints(from, to, h.Origin, r, detourCandidates, ref candCount);
                break;
            }
            case HazardKind.Rect:
            {
                var fwd = HazardPrimitive.DirectionFromFacing(h.FacingRadians);
                var side = new Vector2(fwd.Y, -fwd.X);
                var fl = h.Param1 + margin;
                var bl = h.Param3 + margin;
                var hw = h.Param2 + margin;
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin + (fwd * fl) + (side * hw));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin + (fwd * fl) - (side * hw));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin - (fwd * bl) + (side * hw));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin - (fwd * bl) - (side * hw));
                break;
            }
            case HazardKind.Cross:
            {
                var fwd = HazardPrimitive.DirectionFromFacing(h.FacingRadians);
                var side = new Vector2(fwd.Y, -fwd.X);
                var c = h.Param2 + margin;
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin + (fwd * c) + (side * c));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin + (fwd * c) - (side * c));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin - (fwd * c) + (side * c));
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin - (fwd * c) - (side * c));
                break;
            }
            case HazardKind.Capsule:
            {
                var r = h.Param1 + margin;
                EmitCircleTangentWaypoints(from, to, h.Origin, r, detourCandidates, ref candCount);
                EmitCircleTangentWaypoints(from, to, h.SecondaryPoint, r, detourCandidates, ref candCount);
                break;
            }
            case HazardKind.Cone:
            case HazardKind.DonutSector:
            {
                var fwd = HazardPrimitive.DirectionFromFacing(h.FacingRadians);
                AddUniqueCandidate(detourCandidates, ref candCount, h.Origin - (fwd * (margin + 0.3f)));
                var r = h.Param1 + margin;
                EmitCircleTangentWaypoints(from, to, h.Origin, r, detourCandidates, ref candCount);
                break;
            }
        }

        var bestLen = float.PositiveInfinity;
        var found = false;

        for (var i = 0; i < candCount; i++)
        {
            var tPt = detourCandidates[i];
            if (!domain.ContainsWalkable(tPt, startTimeSec))
                continue;

            var leg1Dist = Vector2.Distance(from, tPt);
            var leg2Dist = Vector2.Distance(tPt, to);
            var totalLen = leg1Dist + leg2Dist;
            if (found && totalLen >= bestLen)
                continue;

            if (!IsSegmentSpatiotemporallySafe(ws, domain, from, tPt, startTimeSec, speed, config, out _))
                continue;

            var midT = startTimeSec + (leg1Dist / speed);
            if (!IsSegmentSpatiotemporallySafe(ws, domain, tPt, to, midT, speed, config, out _))
                continue;

            found = true;
            bestLen = totalLen;
            bestTangent = tPt;
        }

        return found;
    }

    private static void EmitCircleTangentWaypoints(
        Vector2 from,
        Vector2 to,
        Vector2 center,
        float radius,
        Span<Vector2> dest,
        ref int count)
    {
        var chord = to - from;
        var chordLen = chord.Length();
        if (chordLen > 1e-4f)
        {
            var u = chord / chordLen;
            var perp = new Vector2(-u.Y, u.X);
            // 障碍两侧垂直切线顶点（绕圆外扩顶点）。
            AddUniqueCandidate(dest, ref count, center + (perp * (radius * 1.15f)));
            AddUniqueCandidate(dest, ref count, center - (perp * (radius * 1.15f)));
        }

        // 从 from 到圆的精确外部切点沿切线外推，保证与圆弧零相交。
        var toCenter = center - from;
        var d = toCenter.Length();
        if (d > radius + 0.05f)
        {
            var baseAngle = MathF.Atan2(toCenter.Y, toCenter.X);
            var tangentAngle = MathF.Asin(Math.Clamp(radius / d, -1f, 1f));
            var tangentLen = MathF.Sqrt((d * d) - (radius * radius));
            var extraPush = 1.05f;
            for (var sign = -1; sign <= 1; sign += 2)
            {
                var a = baseAngle + (sign * tangentAngle);
                var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                // 切点沿圆心外法向再推出微小余量，消除切线与圆擦边。
                var tangentPt = from + (dir * tangentLen);
                var radialOut = tangentPt - center;
                var rLen = radialOut.Length();
                if (rLen > 1e-4f)
                    AddUniqueCandidate(dest, ref count, center + ((radialOut / rLen) * (radius * extraPush)));
            }
        }
    }

    private static void BuildFallbackCorridorWaypoints(
        SolverWorkspace ws,
        in WalkableDomain domain,
        float nowSec,
        in SolverConfig config,
        Vector2 refinedTarget)
    {
        var wp = 0;
        for (var i = 1; i < ws.CorridorLength - 1 && wp < SolverWorkspace.MaxWaypoints - 1; i++)
        {
            var cell = ws.CorridorCells[i];
            var tArrive = ws.CorridorArrivalTimes[i];
            var tEnterStart = MathF.Min(tArrive, ws.CorridorDepartTimes[i]);
            var tDepart = MathF.Max(tArrive, ws.CorridorDepartTimes[i + 1]);
            var pt = ProjectAmbiguousCellPoint(
                ws,
                in domain,
                cell,
                GetCellCenter(ws, cell % ws.GridCols, cell / ws.GridCols),
                tEnterStart,
                tDepart,
                nowSec,
                in config);
            AddWaypoint(ws, ref wp, pt);
        }

        AddWaypoint(ws, ref wp, refinedTarget);
        ws.WaypointCount = wp;
    }

    /// <summary>
    /// 若 Ambiguous 粗格中心落入对应停留窗口或当前活跃的危险原语内，执行解析边界外推投影并钳位至可行走域。
    /// </summary>
    private static Vector2 ProjectAmbiguousCellPoint(
        SolverWorkspace ws,
        in WalkableDomain domain,
        int cellIdx,
        Vector2 candidate,
        float windowStartSec,
        float windowEndSec,
        float nowSec,
        in SolverConfig config)
    {
        var cellMask = ws.Cells[cellIdx].HazardMask;
        if (!ws.Cells[cellIdx].IsAmbiguous || cellMask == 0UL)
            return candidate;

        var pt = candidate;
        var margin = config.SafetyMarginYalms;
        var pushMargin = margin + 0.02f;
        var evalStart = MathF.Max(nowSec, windowStartSec);
        var evalEnd = MathF.Max(evalStart, windowEndSec);

        // 两轮轻量局部投影：处理相邻两原语交角处单次外推后仍轻微擦边的情况，全程零分配。
        for (var pass = 0; pass < 2; pass++)
        {
            var moved = false;
            var m = cellMask;
            while (m != 0UL)
            {
                var k = BitOperations.TrailingZeroCount(m);
                m &= m - 1UL;
                if (k >= ws.ActiveHazardCount)
                    break;

                ref readonly var h = ref ws.Hazards[k];
                var activeInWindow = IsHazardActiveInWindow(in h, evalStart, evalEnd, config.SnapshotCushionSec);
                var activeRightNow = evalStart <= nowSec + 0.05f && nowSec >= h.StartSec && nowSec < h.EndSec;
                if (!activeInWindow && !activeRightNow)
                    continue;

                var evalTime = h.IsMovingOrRotating ? Math.Clamp(evalStart, h.StartSec, h.EndSec) : evalStart;
                var snap = h.IsMovingOrRotating ? h.AtTime(evalTime) : h;
                if (snap.SignedDistance(pt) < margin)
                {
                    pt = domain.ClampWalkable(snap.ProjectOutside(pt, pushMargin), evalStart);
                    moved = true;
                }
            }

            if (!moved)
                break;
        }

        return pt;
    }

    // ==================== 公共几何与时空校验内核 ====================

    private static bool TryProbeSafePointInCell(
        SolverWorkspace ws,
        in WalkableDomain domain,
        int cellIdx,
        Vector2 cellCenter,
        Vector2 playerPos,
        in GoalSpec goal,
        float arrivalSec,
        float dwellEnd,
        float nowSec,
        in SolverConfig config,
        out Vector2 safePoint,
        out float minSdf)
    {
        safePoint = cellCenter;
        var margin = config.SafetyMarginYalms;
        ref readonly var cell = ref ws.Cells[cellIdx];
        var cellMask = cell.HazardMask;

        // 1. 先检查格心（利用 cell.HazardMask O(1) 宽相剔除无关原语！）。
        if (domain.ContainsWalkable(cellCenter, nowSec))
        {
            var cSdf = cellMask == 0UL
                ? float.PositiveInfinity
                : EvaluateMinSdfOverWindowMasked(ws, cellMask, cellCenter, arrivalSec, dwellEnd, config.SnapshotCushionSec);
            if (cSdf >= margin - 1e-3f)
            {
                minSdf = cSdf;
                return true;
            }
        }

        // 2. 非 Ambiguous 格且格心已不安全则直接淘汰；Ambiguous 格则快速枚举局部解析点（防止误杀窄安全缝！）。
        if (!cell.IsAmbiguous && domain.ContainsWalkable(cellCenter, nowSec))
        {
            minSdf = float.NegativeInfinity;
            return false;
        }

        Span<int> localIdx = stackalloc int[SolverWorkspace.MaxHazards];
        var localCount = ExtractMaskIndices(cellMask, ws.ActiveHazardCount, localIdx);

        Span<Vector2> probes = stackalloc Vector2[20];
        var probeCount = 0;

        // 四角小探针 + 局部原语解析中轴点。
        var q = ws.GridResolution * 0.35f;
        AddUniqueCandidate(probes, ref probeCount, cellCenter + new Vector2(q, q));
        AddUniqueCandidate(probes, ref probeCount, cellCenter + new Vector2(q, -q));
        AddUniqueCandidate(probes, ref probeCount, cellCenter + new Vector2(-q, q));
        AddUniqueCandidate(probes, ref probeCount, cellCenter + new Vector2(-q, -q));

        Span<Vector2> smallBuf = stackalloc Vector2[8];
        for (var i = 0; i < localCount; i++)
        {
            ref readonly var h = ref ws.Hazards[localIdx[i]];
            if (!IsHazardActiveInWindow(in h, arrivalSec, dwellEnd, config.SnapshotCushionSec))
                continue;
            var snap = h.IsMovingOrRotating ? h.AtTime(arrivalSec) : h;
            var pCount = snap.EmitEscapeProjections(cellCenter, margin + 0.01f, smallBuf);
            for (var p = 0; p < pCount; p++)
                AddUniqueCandidate(probes, ref probeCount, smallBuf[p]);

            var fCount = snap.EmitAnalyticalFeaturePoints(cellCenter, margin + 0.01f, smallBuf);
            for (var f = 0; f < fCount; f++)
                AddUniqueCandidate(probes, ref probeCount, smallBuf[f]);

            for (var j = i + 1; j < localCount; j++)
            {
                ref readonly var h2 = ref ws.Hazards[localIdx[j]];
                if (!IsHazardActiveInWindow(in h2, arrivalSec, dwellEnd, config.SnapshotCushionSec))
                    continue;
                var snap2 = h2.IsMovingOrRotating ? h2.AtTime(arrivalSec) : h2;
                SeedPairwiseAnalyticalCandidates(in snap, in snap2, cellCenter, margin, ws.GridResolution * 2f, probes, ref probeCount);
            }
        }

        var maxDist = ws.GridResolution * 0.85f;
        var found = false;
        var bestCost = float.PositiveInfinity;
        var bestSdf = float.NegativeInfinity;

        for (var i = 0; i < probeCount; i++)
        {
            var pt = domain.ClampWalkable(probes[i], nowSec);
            if (!domain.ContainsWalkable(pt, nowSec))
                continue;
            if (Vector2.Distance(pt, cellCenter) > maxDist)
                continue;

            var sdf = EvaluateMinSdfOverWindowMasked(ws, cellMask, pt, arrivalSec, dwellEnd, config.SnapshotCushionSec);
            if (sdf < margin - 1e-3f)
                continue;

            var cost = goal.EvaluateCost(pt, playerPos, sdf);
            if (!found || cost < bestCost)
            {
                found = true;
                bestCost = cost;
                safePoint = pt;
                bestSdf = sdf;
            }
        }

        minSdf = bestSdf;
        return found;
    }

    private static bool IsSegmentSpatiotemporallySafe(
        SolverWorkspace ws,
        in WalkableDomain domain,
        Vector2 from,
        Vector2 to,
        float startTimeSec,
        float speed,
        in SolverConfig config,
        out int blockingHazardIndex)
    {
        blockingHazardIndex = -1;
        var dist = Vector2.Distance(from, to);
        if (dist < 1e-4f)
            return domain.ContainsWalkable(to, startTimeSec);

        if (domain.IsBlockedBySoftObstacle(from, to, startTimeSec))
            return false;

        var margin = config.SafetyMarginYalms;
        var cushion = config.SnapshotCushionSec;
        var invSpeed = 1f / speed;
        var travelTime = dist * invSpeed;
        var endTimeSec = startTimeSec + travelTime;
        var dir = (to - from) / dist;

        // 预筛在整段行程 [startTimeSec, endTimeSec] 内可能激活的原语，并记录起点已身处其中的逃逸原语。
        ulong relevantMask = 0UL;
        ulong escapingMask = 0UL;
        var hasMovingRelevant = false;
        for (var k = 0; k < ws.ActiveHazardCount; k++)
        {
            ref readonly var h = ref ws.Hazards[k];
            if (!IsHazardActiveInWindow(in h, startTimeSec, endTimeSec, cushion))
                continue;
            var bit = 1UL << k;
            relevantMask |= bit;
            if (h.IsMovingOrRotating)
                hasMovingRelevant = true;
            if (IsHazardActiveAt(in h, startTimeSec, cushion) && h.SignedDistanceAt(from, startTimeSec) < margin)
                escapingMask |= bit;
        }

        // 1-Lipschitz 自适应球面步进（开阔空间大步跳过，贴边自动加密到 <= 0.35y）。
        var sDist = 0f;
        var iter = 0;
        const int MaxSteps = 64;
        while (sDist < dist && iter++ < MaxSteps)
        {
            var prevDist = sDist;
            sDist = MathF.Min(dist, sDist + 0.35f);
            var isEndpoint = sDist >= dist - 1e-4f;
            var pt = isEndpoint ? to : from + (dir * sDist);
            var t = startTimeSec + (sDist * invSpeed);

            if (!domain.ContainsWalkable(pt, t))
                return false;

            var minClearance = float.PositiveInfinity;
            var mask = relevantMask;
            while (mask != 0UL)
            {
                var k = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1UL;
                ref readonly var h = ref ws.Hazards[k];
                if (!IsHazardActiveAt(in h, t, cushion))
                    continue;

                var sdf = h.SignedDistanceAt(pt, t);
                if (sdf < minClearance)
                    minClearance = sdf;

                if (sdf >= margin - 1e-3f)
                    continue;

                // 若起点就已在该原语内部，允许前段单调向外逃离，但终点必须彻底安全！
                if ((escapingMask & (1UL << k)) != 0UL && !isEndpoint)
                {
                    var prevPt = from + (dir * prevDist);
                    var prevT = startTimeSec + (prevDist * invSpeed);
                    var prevSdf = h.SignedDistanceAt(prevPt, prevT);
                    if (sdf > prevSdf + 1e-4f)
                        continue;
                }

                blockingHazardIndex = k;
                return false;
            }

            // 若远离所有静态危险原语且无走廊补丁，按 1-Lipschitz 下界安全大步跃进。
            if (!hasMovingRelevant && domain.CorridorPatch is null && float.IsFinite(minClearance) && minClearance > margin + 0.7f)
                sDist = MathF.Min(dist, sDist + MathF.Min(2.5f, minClearance - margin - 0.35f));
        }

        return true;
    }

    private static float EvaluateMinSdfAt(SolverWorkspace ws, Vector2 point, float timeSec, float cushionSec)
    {
        var minSdf = float.PositiveInfinity;
        for (var k = 0; k < ws.ActiveHazardCount; k++)
        {
            ref readonly var h = ref ws.Hazards[k];
            if (!IsHazardActiveAt(in h, timeSec, cushionSec))
                continue;
            var sdf = h.SignedDistanceAt(point, timeSec);
            if (sdf < minSdf)
                minSdf = sdf;
        }

        return minSdf;
    }

    private static float EvaluateMinSdfOverWindow(
        SolverWorkspace ws,
        Vector2 point,
        float windowStartSec,
        float windowEndSec,
        float cushionSec)
    {
        var fullMask = ws.ActiveHazardCount >= 64 ? ulong.MaxValue : ((1UL << ws.ActiveHazardCount) - 1UL);
        return EvaluateMinSdfOverWindowMasked(ws, fullMask, point, windowStartSec, windowEndSec, cushionSec);
    }

    private static float EvaluateMinSdfOverWindowMasked(
        SolverWorkspace ws,
        ulong hazardMask,
        Vector2 point,
        float windowStartSec,
        float windowEndSec,
        float cushionSec)
    {
        var minSdf = float.PositiveInfinity;
        var mask = hazardMask;

        while (mask != 0UL)
        {
            var k = BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1UL;
            if (k >= ws.ActiveHazardCount)
                break;

            ref readonly var h = ref ws.Hazards[k];
            if (!IsHazardActiveInWindow(in h, windowStartSec, windowEndSec, cushionSec))
                continue;

            if (!h.IsMovingOrRotating)
            {
                var sdf = h.SignedDistance(point);
                if (sdf < minSdf)
                    minSdf = sdf;
            }
            else
            {
                var overlapStart = MathF.Max(windowStartSec, h.StartSec - cushionSec);
                var overlapEnd = MathF.Min(windowEndSec, h.EndSec);
                var span = MathF.Max(0f, overlapEnd - overlapStart);
                var samples = Math.Clamp((int)MathF.Ceiling(span / 0.35f) + 1, 2, 12);
                for (var s = 0; s < samples; s++)
                {
                    var t = overlapStart + (span * s / (samples - 1));
                    var sdf = h.SignedDistanceAt(point, t);
                    if (sdf < minSdf)
                        minSdf = sdf;
                }
            }
        }

        return minSdf;
    }

    private static float ComputeMandatoryMoveTime(
        SolverWorkspace ws,
        Vector2 playerPos,
        float nowSec,
        float speed,
        in SolverConfig config,
        out Vector2 immediateEscapeDir)
    {
        immediateEscapeDir = Vector2.Zero;
        var earliestMandatory = float.PositiveInfinity;
        var margin = config.SafetyMarginYalms;

        for (var k = 0; k < ws.ActiveHazardCount; k++)
        {
            ref readonly var h = ref ws.Hazards[k];
            var evalTime = MathF.Max(nowSec, h.StartSec);
            var snap = h.IsMovingOrRotating ? h.AtTime(evalTime) : h;
            var sdf = snap.SignedDistance(playerPos);
            if (sdf >= margin)
                continue;

            var exitPt = snap.ProjectOutside(playerPos, margin);
            var exitDist = Vector2.Distance(playerPos, exitPt);
            var escapeTime = (exitDist / speed) + config.SnapshotCushionSec;
            var mandatoryIn = (h.StartSec - nowSec) - escapeTime;

            if (mandatoryIn < earliestMandatory)
            {
                earliestMandatory = mandatoryIn;
                if (exitDist > 1e-4f)
                    immediateEscapeDir = (exitPt - playerPos) / exitDist;
            }
        }

        return earliestMandatory;
    }

    private static void EvaluateCastAndSprintSignals(
        in SolverPlayerState player,
        float moveDistance,
        float speed,
        float sprintSpeed,
        float mandatoryMoveInSec,
        bool needsMove,
        out bool mustInterruptCast,
        out bool wantSprint)
    {
        mustInterruptCast = false;
        wantSprint = false;

        if (!needsMove)
            return;

        if (player.IsCasting && !player.SlidecastWindowActive && float.IsFinite(mandatoryMoveInSec))
        {
            // 剩余宽裕时间不足以读完当前条且非滑步窗时，才允许强制打断读条。
            if (mandatoryMoveInSec < player.RemainingCastSec - 0.1f)
                mustInterruptCast = true;
        }

        if (float.IsFinite(mandatoryMoveInSec) && mandatoryMoveInSec < 0.25f && moveDistance > 2.0f)
        {
            // 常规移速吃紧而疾跑能争取显著时间时，建议宿主拉疾跑。
            var savedSec = (moveDistance / speed) - (moveDistance / sprintSpeed);
            if (savedSec > 0.12f)
                wantSprint = true;
        }
    }

    private static bool IsHazardActiveAt(in HazardPrimitive h, float timeSec, float cushionSec) =>
        timeSec >= (h.StartSec - cushionSec) && timeSec <= h.EndSec;

    private static bool IsHazardActiveInWindow(in HazardPrimitive h, float winStartSec, float winEndSec, float cushionSec) =>
        h.EndSec >= winStartSec && (h.StartSec - cushionSec) <= winEndSec;

    private static void EnsureCellIntervals(SolverWorkspace ws, int cellIdx, float nowSec, float dtStep)
    {
        ref var cell = ref ws.Cells[cellIdx];
        if (cell.IntervalsBuilt)
            return;

        cell.IntervalsBuilt = true;
        var mask = cell.SafeTimeMask;
        var baseOffset = cellIdx * SolverWorkspace.MaxIntervalsPerCell;
        byte count = 0;

        var bit = 0;
        while (bit < 64 && count < SolverWorkspace.MaxIntervalsPerCell)
        {
            while (bit < 64 && ((mask >> bit) & 1UL) == 0UL)
                bit++;
            if (bit >= 64)
                break;

            var startBit = bit;
            while (bit < 64 && ((mask >> bit) & 1UL) != 0UL)
                bit++;
            var endBit = bit;

            ws.CellIntervals[baseOffset + count] = new SafeInterval(
                nowSec + (startBit * dtStep),
                nowSec + (endBit * dtStep));
            count++;
        }

        cell.IntervalCount = count;
    }

    private static int FindIntervalContaining(SolverWorkspace ws, int cellIdx, float timeSec)
    {
        var count = ws.Cells[cellIdx].IntervalCount;
        var baseOffset = cellIdx * SolverWorkspace.MaxIntervalsPerCell;
        for (var i = 0; i < count; i++)
        {
            var iv = ws.CellIntervals[baseOffset + i];
            if (timeSec >= iv.StartSec - 1e-4f && timeSec <= iv.EndSec + 1e-4f)
                return i;
        }

        return -1;
    }

    private static int AllocateSippNode(
        SolverWorkspace ws,
        int cellIndex,
        byte intervalId,
        float arrivalTimeSec,
        float departFromParentSec,
        float gCost,
        float fCost,
        int parentNodeIndex)
    {
        if (ws.SippNodeCount >= SolverWorkspace.MaxSippNodes)
            return -1;

        var idx = ws.SippNodeCount++;
        ws.SippNodes[idx] = new SippNode
        {
            SearchGeneration = ws.SearchGeneration,
            CellIndex = cellIndex,
            IntervalId = intervalId,
            ArrivalTimeSec = arrivalTimeSec,
            DepartFromParentSec = departFromParentSec,
            GCost = gCost,
            FCost = fCost,
            ParentNodeIndex = parentNodeIndex,
            Closed = false
        };
        return idx;
    }

    private static float ComputeAdmissibleHeuristic(Vector2 cellCenter, in GoalSpec goal)
    {
        if (goal.Kind is GoalKind.PointAnchor or GoalKind.SoakDisk or GoalKind.MeleeTargetRing or GoalKind.RangedCircle or GoalKind.PositionalSector)
        {
            var dist = MathF.Max(0f, Vector2.Distance(cellCenter, goal.TargetPosition) - goal.MaxRangeYalms);
            return dist * MathF.Min(goal.DistanceWeight, MathF.Max(0.1f, goal.UptimeWeight)) * 0.5f;
        }

        return 0f;
    }

    private static int WorldToClampedCellIndex(SolverWorkspace ws, Vector2 pos)
    {
        var gx = Math.Clamp((int)MathF.Floor((pos.X - ws.GridOrigin.X) / ws.GridResolution), 0, ws.GridCols - 1);
        var gz = Math.Clamp((int)MathF.Floor((pos.Y - ws.GridOrigin.Y) / ws.GridResolution), 0, ws.GridRows - 1);
        return (gz * ws.GridCols) + gx;
    }

    private static int FindNearestWalkableCell(SolverWorkspace ws, Vector2 pos)
    {
        var total = ws.GridCols * ws.GridRows;
        var bestIdx = -1;
        var bestDistSq = float.PositiveInfinity;
        for (var i = 0; i < total; i++)
        {
            if (!ws.Cells[i].IsWalkable)
                continue;
            var c = GetCellCenter(ws, i % ws.GridCols, i / ws.GridCols);
            var dSq = Vector2.DistanceSquared(pos, c);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private static Vector2 GetCellCenter(SolverWorkspace ws, int gx, int gz) =>
        new(ws.GridOrigin.X + ((gx + 0.5f) * ws.GridResolution), ws.GridOrigin.Y + ((gz + 0.5f) * ws.GridResolution));

    private static ulong BuildBitRangeMask(int bitStart, int bitEnd)
    {
        var len = bitEnd - bitStart + 1;
        if (len <= 0) return 0UL;
        if (len >= 64) return ulong.MaxValue;
        return ((1UL << len) - 1UL) << bitStart;
    }

    private static int ExtractMaskIndices(ulong mask, int maxCount, Span<int> dest)
    {
        var count = 0;
        var m = mask;
        while (m != 0UL && count < dest.Length)
        {
            var bit = BitOperations.TrailingZeroCount(m);
            if (bit < maxCount)
                dest[count++] = bit;
            m &= m - 1UL;
        }

        return count;
    }

    private static bool TryIntersectCircles(
        Vector2 c0,
        float r0,
        Vector2 c1,
        float r1,
        out Vector2 p1,
        out Vector2 p2)
    {
        p1 = Vector2.Zero;
        p2 = Vector2.Zero;

        var delta = c1 - c0;
        var d = delta.Length();
        if (d < 1e-5f || d > r0 + r1 || d < MathF.Abs(r0 - r1))
            return false;

        var a = ((r0 * r0) - (r1 * r1) + (d * d)) / (2f * d);
        var hSq = (r0 * r0) - (a * a);
        if (hSq < 0f)
            return false;

        var h = MathF.Sqrt(hSq);
        var u = delta / d;
        var mid = c0 + (u * a);
        var perp = new Vector2(-u.Y, u.X) * h;
        p1 = mid + perp;
        p2 = mid - perp;
        return true;
    }

    private static void AddUniqueCandidate(Span<Vector2> dest, ref int count, Vector2 pt)
    {
        if (count >= dest.Length || !float.IsFinite(pt.X) || !float.IsFinite(pt.Y))
            return;

        for (var i = 0; i < count; i++)
        {
            if (Vector2.DistanceSquared(dest[i], pt) < 0.0025f)
                return;
        }

        dest[count++] = pt;
    }

    private static void AddWaypoint(SolverWorkspace ws, ref int wpCount, Vector2 pt)
    {
        if (wpCount >= SolverWorkspace.MaxWaypoints)
            return;
        if (wpCount > 0 && Vector2.DistanceSquared(ws.Waypoints[wpCount - 1], pt) < 0.01f)
            return;
        ws.Waypoints[wpCount++] = pt;
    }

    private static SolverResult BuildResult(
        bool needsMove,
        Vector2 targetPoint,
        Vector2 nextWaypoint,
        int waypointCount,
        bool hasSippWait,
        Vector2 waitPoint,
        float waitDurationSec,
        float timeUntilMandatoryMoveSec,
        Vector2 preferredSlidecastDir,
        bool mustInterruptCast,
        bool wantAntiKnockback,
        bool wantSprint,
        SolveTier tier,
        float targetMinHazardSdf,
        int evaluatedCandidates,
        int expandedSippNodes,
        int narrowGapRetries,
        long startUs,
        IComputeClock? computeClock) =>
        new()
        {
            NeedsMove = needsMove,
            TargetPoint = targetPoint,
            NextWaypoint = nextWaypoint,
            WaypointCount = waypointCount,
            HasSippWait = hasSippWait,
            WaitPoint = waitPoint,
            WaitDurationSec = waitDurationSec,
            TimeUntilMandatoryMoveSec = timeUntilMandatoryMoveSec,
            PreferredSlidecastDir = preferredSlidecastDir,
            MustInterruptCast = mustInterruptCast,
            WantAntiKnockback = wantAntiKnockback,
            WantSprint = wantSprint,
            Tier = tier,
            TargetMinHazardSdf = targetMinHazardSdf,
            EvaluatedCandidates = evaluatedCandidates,
            ExpandedSippNodes = expandedSippNodes,
            NarrowGapRetries = narrowGapRetries,
            ElapsedMicroseconds = computeClock is not null ? Math.Max(0L, computeClock.ElapsedMicroseconds - startUs) : 0L
        };
}
