using System.Numerics;
using AEAssist4.Framework.Services;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 混合几何避险求解器（L0 解析直解 + L1 粗栅格 SIPP + L2 解析精修与切线拉直）核心行为与性能回归测试。
/// </summary>
public sealed class HybridAvoidanceSolverTests
{
    [Fact]
    public void L0StayReturnsNoMoveWhenSafeOverFullHorizonAndGoalSatisfied()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var player = SolverPlayerState.Standing(new Vector2(0f, 5f));

        // 危险位于远端，不会覆盖玩家。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(0f, -10f), 4f, startSec: 2f, endSec: 2.5f)
        ];

        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, SolverConfig.Default);

        Assert.Equal(SolveTier.L0Stay, result.Tier);
        Assert.False(result.NeedsMove);
        Assert.Equal(player.Position, result.TargetPoint);
        Assert.True(float.IsPositiveInfinity(result.TimeUntilMandatoryMoveSec));
        Assert.False(result.MustInterruptCast);
    }

    [Fact]
    public void L0AnalyticDirectSolveEscapesCircleWithExactMarginAndMinimalDisplacement()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var player = SolverPlayerState.Standing(new Vector2(2f, 0f));

        // 半径 5y 圆覆盖玩家（圆心在原点），玩家最短出圈方向沿 +X 到 (5.25, 0)。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(Vector2.Zero, 5f, startSec: 2.0f, endSec: 2.5f)
        ];

        var goal = GoalSpec.CreateMeleeTargetRing(Vector2.Zero, minRangeYalms: 1.5f, maxRangeYalms: 6.0f);
        var result = solver.Solve(ws, in domain, hazards, in goal, in player, nowSec: 0f, SolverConfig.Default);

        Assert.Equal(SolveTier.L0Analytic, result.Tier);
        Assert.True(result.NeedsMove);
        Assert.True(result.TargetMinHazardSdf >= SolverConfig.Default.SafetyMarginYalms - 1e-3f);
        Assert.True(domain.Arena.ContainsPlayer(result.TargetPoint));
        // 贴近射程环内（距离原点 <= 6.0y），保持近战 GCD Uptime。
        Assert.True(result.TargetPoint.Length() <= 6.05f, $"Expected target within melee ring 6.0y, got {result.TargetPoint.Length():F3}");
        Assert.True(result.TargetPoint.X > 5.0f);
    }

    [Fact]
    public void NarrowSafeGapBetweenTwoCirclesIsNeverSwallowedInL0OrL1L2()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        // 矩形走廊场地迫使玩家只能从两个半径 5y 的大圆之间 0.8y 窄缝求生（外侧空间被墙壁封死）。
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 6.5f, halfLengthYalms: 4.0f, rotationRadians: 0f);
        var domain = WalkableDomain.FromArena(arena);

        // 两圆心 (-5.4, 0) 与 (+5.4, 0)，半径 5.0y -> 中间精确缝宽 = 10.8 - 10.0 = 0.8y（中线 x=0 处 SDF = +0.4y >= 0.25y）。
        // 额外附加一处错开时间的远端波次以强制触发 L1 粗栅格 SIPP + L2 精修，证实粗栅格绝不吞缝！
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(-5.4f, 0f), 5.0f, startSec: 2.0f, endSec: 4.0f, id: 1),
            HazardPrimitive.CreateCircle(new Vector2(5.4f, 0f), 5.0f, startSec: 2.0f, endSec: 4.0f, id: 2),
            // 上下两道横条将南北封住，并在 t=[4.5, 5.5] 错峰激活，迫使进入 L1+L2 求解。
            HazardPrimitive.CreateRect(new Vector2(0f, 3.0f), facingRadians: 0f, lengthYalms: 3.0f, halfWidthYalms: 7.0f, backLengthYalms: 1.5f, startSec: 2.0f, endSec: 4.0f, id: 3),
            HazardPrimitive.CreateRect(new Vector2(0f, -3.0f), facingRadians: MathF.PI, lengthYalms: 3.0f, halfWidthYalms: 7.0f, backLengthYalms: 1.5f, startSec: 4.5f, endSec: 5.5f, id: 4)
        ];

        var player = SolverPlayerState.Standing(new Vector2(0.8f, 0f));
        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, SolverConfig.Default);

        Assert.Equal(SolveTier.L2AnalyticRefined, result.Tier);
        Assert.True(result.NeedsMove);
        // 必须精准落入两圆之间的窄安全缝（|x| <= 0.16y），且对两圆均满足 >= 0.25y 裕度。
        Assert.True(MathF.Abs(result.TargetPoint.X) <= 0.16f, $"Expected target inside 0.8y narrow gap near x=0, got {result.TargetPoint}");
        Assert.True(hazards[0].SignedDistance(result.TargetPoint) >= 0.24f);
        Assert.True(hazards[1].SignedDistance(result.TargetPoint) >= 0.24f);
    }

    [Fact]
    public void ThinDonutInnerSafePocketIsDiscoveredByAnalyticalFeatureSeeding()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 15f));

        // 内径 1.2y、外径 14y 的极窄月环：外圈紧贴死墙无处可去，只有中心半径 1.2y 洞可活！
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateDonut(Vector2.Zero, innerRadiusYalms: 1.2f, outerRadiusYalms: 14.2f, startSec: 2.5f, endSec: 3.0f)
        ];

        var player = SolverPlayerState.Standing(new Vector2(2.5f, 0f));
        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, SolverConfig.Default);

        Assert.True(result.Tier is SolveTier.L0Analytic or SolveTier.L2AnalyticRefined);
        Assert.True(result.NeedsMove);
        // 必须精准落入月环内圈安全洞（距圆心 <= 1.2 - 0.25 = 0.95y）。
        Assert.True(result.TargetPoint.Length() <= 0.96f, $"Expected target inside donut inner hole (<=0.95y), got dist={result.TargetPoint.Length():F3}");
        Assert.True(hazards[0].SignedDistance(result.TargetPoint) >= 0.24f);
    }

    [Fact]
    public void ExaflareMultiWaveTriggersSippWaitAndTailStepsIntoClearedWave1()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        // 狭窄通道场地，仅允许在南侧（Wave 1）与北侧（Wave 2）两块区域之间躲避。
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 4.5f, halfLengthYalms: 7.0f);
        var domain = WalkableDomain.FromArena(arena);

        // Wave 1 覆盖南半场 z ∈ [-7, 0]，生效 [0.0, 1.5]（先爆，1.5s 后立刻变安全！）；
        // Wave 2 覆盖北半场 z ∈ [0, +7]，生效 [2.5, 4.0]（后爆，玩家当前正站在北半场 (0, 2.5)）。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateRect(new Vector2(0f, -3.5f), facingRadians: 0f, lengthYalms: 3.5f, halfWidthYalms: 5.0f, backLengthYalms: 4.0f, startSec: 0.0f, endSec: 1.5f, id: 10),
            HazardPrimitive.CreateRect(new Vector2(0f, 3.5f), facingRadians: 0f, lengthYalms: 4.0f, halfWidthYalms: 5.0f, backLengthYalms: 3.5f, startSec: 2.5f, endSec: 4.0f, id: 11)
        ];

        var player = SolverPlayerState.Standing(new Vector2(0f, 2.5f));
        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, SolverConfig.Default);

        // 必须由 L1 SIPP + L2 求解，并在原地等待 Wave 1 消失后再踩尾穿入南半场！
        Assert.Equal(SolveTier.L2AnalyticRefined, result.Tier);
        Assert.True(result.NeedsMove);
        Assert.True(result.HasSippWait, "Expected SIPP to emit a wait before tail-stepping into cleared Wave 1.");
        Assert.True(result.WaitDurationSec >= 0.3f, $"Expected meaningful SIPP wait duration, got {result.WaitDurationSec:F3}s");
        // 最终目标点必须位于 Wave 1 刚清空的南半场（z <= -0.25y，避开 Wave 2）。
        Assert.True(result.TargetPoint.Y <= -0.24f, $"Expected target in cleared Wave 1 zone (z <= -0.25), got {result.TargetPoint}");
        Assert.True(hazards[1].SignedDistance(result.TargetPoint) >= 0.24f);
    }

    [Fact]
    public void MazeObstacleTriggersL2TangentStringPullingWithShortSmoothDetour()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 12f, halfLengthYalms: 8f));

        // 玩家在 (-8, 0)，目标在 (+8, 0)，中央 (0, 0) 有一个半径 3.0y 的持久圆障碍阻断直线。
        // 附加一处错峰远端波次以强制走 L1 粗格走廊 + L2 切线拉直。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(Vector2.Zero, 3.0f, startSec: 0f, endSec: 12f, id: 20),
            HazardPrimitive.CreateCircle(new Vector2(0f, 7.5f), 1.0f, startSec: 6.0f, endSec: 7.0f, id: 21)
        ];

        var player = SolverPlayerState.Standing(new Vector2(-8f, 0f));
        var goal = GoalSpec.CreatePointAnchor(new Vector2(8f, 0f), deadbandYalms: 0.3f, anchorWeight: 6.0f);

        var result = solver.Solve(ws, in domain, hazards, in goal, in player, nowSec: 0f, SolverConfig.Default);

        Assert.Equal(SolveTier.L2AnalyticRefined, result.Tier);
        Assert.True(result.NeedsMove);
        Assert.True(Vector2.Distance(result.TargetPoint, new Vector2(8f, 0f)) <= 0.6f, $"Expected target near (8,0), got {result.TargetPoint}");
        // 切线拉直后航点数应高度精简（非锯齿栅格十余点）。
        Assert.InRange(result.WaypointCount, 2, 4);

        // 验证整条拉直折线不穿越中央障碍圆（全段采样 SDF >= 0.24y）。
        var waypoints = ws.RefinedWaypoints;
        var prev = player.Position;
        var totalPathLen = 0f;
        for (var i = 0; i < waypoints.Length; i++)
        {
            var next = waypoints[i];
            totalPathLen += Vector2.Distance(prev, next);
            for (var s = 1; s <= 16; s++)
            {
                var pt = Vector2.Lerp(prev, next, s / 16f);
                Assert.True(
                    hazards[0].SignedDistance(pt) >= 0.24f,
                    $"Refined path segment {prev}->{next} clipped obstacle at {pt}, SDF={hazards[0].SignedDistance(pt):F3}");
            }

            prev = next;
        }

        // 绕半径 3.25y 圆的理论最短切线折线长约 2 * sqrt(8^2 + 3.25^2) ≈ 17.27y，验证显著短于粗糙绕行。
        Assert.True(totalPathLen < 19.5f, $"Expected smooth tangent detour < 19.5y, got {totalPathLen:F2}y");
    }

    [Fact]
    public void TooNarrowAmbiguousGapIsRejectedAndReroutedAround()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 10f, halfLengthYalms: 8f));

        // 两堵平行矩形墙分别占 x ∈ [-8.1, -0.1] 与 x ∈ [+0.1, +8.1]、z ∈ [-4.0, +4.0] -> 中间平直缝宽仅 0.2y (< 2 * 0.25y = 0.5y)，真实不可站立！
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateRect(new Vector2(-4.1f, 0f), facingRadians: 0f, lengthYalms: 4.0f, halfWidthYalms: 4.0f, backLengthYalms: 4.0f, startSec: 1.5f, endSec: 4.5f, id: 30),
            HazardPrimitive.CreateRect(new Vector2(4.1f, 0f), facingRadians: 0f, lengthYalms: 4.0f, halfWidthYalms: 4.0f, backLengthYalms: 4.0f, startSec: 1.5f, endSec: 4.5f, id: 31),
            HazardPrimitive.CreateCircle(new Vector2(0f, -7.5f), 1.0f, startSec: 5.5f, endSec: 6.5f, id: 32)
        ];

        var player = SolverPlayerState.Standing(new Vector2(0f, 0f));
        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, SolverConfig.Default);

        Assert.True(result.NeedsMove);
        Assert.True(result.TargetMinHazardSdf >= SolverConfig.Default.SafetyMarginYalms - 1e-3f);
        // 绝不可停留在虚假 0.2y 缝隙内，必须绕出 |z| >= 4.24y 之外的真正安全区！
        Assert.True(MathF.Abs(result.TargetPoint.Y) >= 4.24f, $"Solver must reject 0.2y sub-margin slit, got {result.TargetPoint}");
    }

    [Fact]
    public void HotPathHasZeroHeapAllocationsAndSubHalfMillisecondLatency()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var clock = new Clock();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var player = SolverPlayerState.Standing(new Vector2(-6f, 2f));
        var goal = GoalSpec.CreateMeleeTargetRing(Vector2.Zero, 2.0f, 5.5f);

        // 构造 8 个错峰/动态混合危险原语，迫使每次求解都走完整的 L1 粗栅格 SIPP + L2 解析精修与拉直。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(-5f, 2f), 4.0f, startSec: 1.5f, endSec: 3.0f, id: 101),
            HazardPrimitive.CreateCircle(new Vector2(2f, 4f), 3.5f, startSec: 2.0f, endSec: 4.0f, id: 102),
            HazardPrimitive.CreateDonut(Vector2.Zero, 6.0f, 12.0f, startSec: 3.0f, endSec: 5.0f, id: 103),
            HazardPrimitive.CreateCone(Vector2.Zero, facingRadians: 0.4f, radiusYalms: 14f, halfAngleRadians: 0.4f, startSec: 1.5f, endSec: 3.5f, id: 104),
            HazardPrimitive.CreateRect(new Vector2(-10f, -4f), facingRadians: MathF.PI * 0.5f, lengthYalms: 20f, halfWidthYalms: 2.5f, backLengthYalms: 0f, startSec: 2.5f, endSec: 4.5f, id: 105),
            HazardPrimitive.CreateCross(new Vector2(6f, -6f), facingRadians: 0.2f, armLengthYalms: 8f, halfWidthYalms: 1.5f, startSec: 4.0f, endSec: 6.0f, id: 106),
            HazardPrimitive.CreateCircle(new Vector2(-2f, -8f), 3.0f, startSec: 1.0f, endSec: 4.0f, id: 107, isMoving: true, linearVelocity: new Vector2(2.0f, 0f), motionRefSec: 0f),
            HazardPrimitive.CreateCapsule(new Vector2(-8f, 8f), new Vector2(8f, 8f), 2.0f, startSec: 2.0f, endSec: 5.0f, id: 108)
        ];

        // 充分预热以完成 Tier 1 JIT 编译（>30 次调用）。
        for (var i = 0; i < 40; i++)
            _ = solver.Solve(ws, in domain, hazards, in goal, in player, nowSec: 0f, SolverConfig.Default, clock);

        const int Iterations = 40;
        long totalUs = 0;
        var allValid = true;
        SolverResult lastResult = default;
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Iterations; i++)
        {
            lastResult = solver.Solve(ws, in domain, hazards, in goal, in player, nowSec: 0f, SolverConfig.Default, clock);
            totalUs += lastResult.ElapsedMicroseconds;
            allValid &= lastResult.Tier != SolveTier.None;
        }

        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        var allocatedBytes = allocAfter - allocBefore;
        var avgUs = (double)totalUs / Iterations;

        Assert.True(allValid);
        Assert.Equal(0L, allocatedBytes);
        // Release 严格门禁 < 500 us（0.5ms）；Debug 无 JIT 内联按 4x 放宽避免假红。
#if DEBUG
        const double maxAvgUs = 2000.0;
#else
        const double maxAvgUs = 500.0;
#endif
        Assert.True(
            avgUs < maxAvgUs,
            $"Expected average single-frame L1+L2 solve < {maxAvgUs:F0} us, actual {avgUs:F1} us (tier={lastResult.Tier}, expanded={lastResult.ExpandedSippNodes}, retries={lastResult.NarrowGapRetries}, cands={lastResult.EvaluatedCandidates}).");

        // 同步验证 L0 解析直解热路径（常规帧 ~75-85%）：零分配且 < 50 us（Release）/ < 250 us（Debug）。
        ReadOnlySpan<HazardPrimitive> l0Hazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(-5f, 2f), 4.0f, startSec: 2.0f, endSec: 2.5f, id: 201),
            HazardPrimitive.CreateCircle(new Vector2(2f, 4f), 3.5f, startSec: 2.0f, endSec: 2.5f, id: 202)
        ];
        for (var i = 0; i < 40; i++)
            _ = solver.Solve(ws, in domain, l0Hazards, in goal, in player, nowSec: 0f, SolverConfig.Default, clock);

        long l0TotalUs = 0;
        var l0AllAnalytic = true;
        var l0AllocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Iterations; i++)
        {
            var r0 = solver.Solve(ws, in domain, l0Hazards, in goal, in player, nowSec: 0f, SolverConfig.Default, clock);
            l0TotalUs += r0.ElapsedMicroseconds;
            l0AllAnalytic &= r0.Tier == SolveTier.L0Analytic;
        }

        var l0Allocated = GC.GetAllocatedBytesForCurrentThread() - l0AllocBefore;
        var l0AvgUs = (double)l0TotalUs / Iterations;

        Assert.True(l0AllAnalytic);
        Assert.Equal(0L, l0Allocated);
#if DEBUG
        const double maxL0AvgUs = 250.0;
#else
        const double maxL0AvgUs = 50.0;
#endif
        Assert.True(l0AvgUs < maxL0AvgUs, $"Expected L0 analytic solve < {maxL0AvgUs:F0} us, actual {l0AvgUs:F1} us.");
    }

    [Fact]
    public void AmbiguousWaitPointAndCorridorWaypointsProjectOutsideActiveHazards()
    {
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 6.5f, halfLengthYalms: 7.5f, rotationRadians: 0f);
        var domain = WalkableDomain.FromArena(arena);
        var player = SolverPlayerState.Standing(new Vector2(0.5f, 3.8f));

        // 波次 1 覆盖南半场 z ∈ [-7.5, 0.0]（t ∈ [0.0, 1.5]），边界穿过 z=0 的 Ambiguous 粗格；
        // 波次 2 覆盖北端 z ∈ [1.8, 7.5]（t ∈ [0.8, 4.5]），迫使玩家从 (0.5, 3.8) 先向南走到靠近 z=0 的 Ambiguous 前方格等待，
        // 波次 3 覆盖 z ∈ [-0.5, 7.5]（t ∈ [2.2, 4.5]），迫使玩家等波次 1 结束后踩尾穿入南半场。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateRect(new Vector2(0f, -3.75f), 0f, 3.75f, 7.0f, 3.75f, startSec: 0.0f, endSec: 1.5f, id: 701),
            HazardPrimitive.CreateRect(new Vector2(0f, 4.65f), 0f, 2.85f, 7.0f, 2.85f, startSec: 0.8f, endSec: 4.5f, id: 702),
            HazardPrimitive.CreateRect(new Vector2(0f, 3.5f), 0f, 4.0f, 7.0f, 4.0f, startSec: 2.2f, endSec: 4.5f, id: 703)
        ];

        var result = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0.0f, SolverConfig.Default);

        Assert.NotEqual(SolveTier.None, result.Tier);
        Assert.NotEqual(SolveTier.Unavoidable, result.Tier);
        Assert.True(result.HasSippWait, "Expected SIPP wait at forward boundary cell before Wave 1 clears.");
        Assert.True(domain.ContainsWalkable(result.TargetPoint, 0.0f));
        Assert.True(domain.ContainsWalkable(result.WaitPoint, 0.0f));
        Assert.True(
            hazards[0].SignedDistance(result.WaitPoint) >= 0f,
            $"Ambiguous wait point {result.WaitPoint} must not penetrate active Wave 1 (sdf={hazards[0].SignedDistance(result.WaitPoint):F3}).");
        Assert.True(
            hazards[0].SignedDistance(result.NextWaypoint) >= 0f,
            $"Next waypoint {result.NextWaypoint} before wait must not penetrate active Wave 1 (sdf={hazards[0].SignedDistance(result.NextWaypoint):F3}).");
    }
}
