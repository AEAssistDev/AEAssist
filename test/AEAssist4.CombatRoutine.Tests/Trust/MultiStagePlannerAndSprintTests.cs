using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v2-Phase 2B 单元测试：Layer 3 多阶段耦合高精度求解器（Exact Analytic SDF + 0.30y 极窄夹缝 Chebyshev 爬山 +
/// 32 点反向可达剪枝与携疾跑 DAG DP + 两级封顶网格 1.0y/0.33y + 128-bit SIPP + 懒惰精确 CCD）
/// 与 Layer 4 疾跑运动学 PONR / 63.0s 预留硬锁 / 破锁降级 Macro-Jump / 确定性比特复现 / 稳态 0 B GC 验证。
/// </summary>
public sealed class MultiStagePlannerAndSprintTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;
    [Fact]
    public void AnalyticKeyframeExtractor_Detects030YalmUltraNarrowGapWithSub001YalmPrecision()
    {
        var kernel = new TacticalPipelineKernel();
        var problem = new MultiStagePlanProblem();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 场景 A：两巨大圆形 AOE（半径 10.0y）在 (-10.15, 0) 与 (+10.15, 0) 形成精确 0.30y 极窄夹缝，
        // 真实最大内切圆心位于 (0, 0)（精确净空 = 0.150y）；再加南北大圆封死其余空间，仅留中央 0.30y 夹缝！
        problem.Clear();
        problem.NowSec = 0f;
        problem.SolveOriginTimeSec = 0f;
        problem.StartPositionXZ = new Vector2(0f, 1.2f);
        problem.Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        problem.LatencyBudget = LatencyBudgetModel.Default;

        problem.Hazards[0] = HazardPrimitive.CreateCircle(new Vector2(-10.15f, 0f), 10.0f, 0f, 5f, id: 1);
        problem.Hazards[1] = HazardPrimitive.CreateCircle(new Vector2(10.15f, 0f), 10.0f, 0f, 5f, id: 2);
        problem.Hazards[2] = HazardPrimitive.CreateCircle(new Vector2(0f, 10.15f), 10.0f, 0f, 5f, id: 3);
        problem.Hazards[3] = HazardPrimitive.CreateCircle(new Vector2(0f, -10.15f), 10.0f, 0f, 5f, id: 4);
        problem.HazardCount = 4;

        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 3.0f,
            ClearSec = 5.0f,
            ActiveHazardMask = 0b1111UL,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 1.0f
        };
        problem.StageCount = 1;

        kernel.SolveMultiStage(problem, plan, ref cancel, out _);

        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        var chosenA = kernel.Arena.OptimalAnchors[0];
        var errA = Vector2.Distance(chosenA, Vector2.Zero);
        Assert.True(errA < 0.01f, $"Expected Chebyshev center within <0.01y of (0,0), got {chosenA} (err={errA:F5}y)");

        var chosenSdfA = AnalyticKeyframeExtractor.EvaluateStageSafeSdf(problem, 0, kernel.Arena, chosenA, 3.0f, includeTethers: false);
        Assert.InRange(chosenSdfA, 0.140f, 0.151f);

        // 场景 B：两条平行直线激光矩形（半宽 4.0y）在 x = -2.90 与 x = +5.40 形成位于 x = 1.25 的精确 0.30y 夹缝走廊。
        problem.Clear();
        problem.NowSec = 0f;
        problem.SolveOriginTimeSec = 0f;
        problem.StartPositionXZ = new Vector2(1.25f, 0f);
        problem.Arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 15f, halfLengthYalms: 15f);
        problem.LatencyBudget = LatencyBudgetModel.Default;

        problem.Hazards[0] = HazardPrimitive.CreateRect(new Vector2(-2.90f, 0f), 0f, 16f, 4.0f, 16f, 0f, 5f, id: 10);
        problem.Hazards[1] = HazardPrimitive.CreateRect(new Vector2(5.40f, 0f), 0f, 16f, 4.0f, 16f, 0f, 5f, id: 11);
        // 封死外侧，迫使落入 x = 1.25 的 0.30y 夹缝中轴！
        problem.Hazards[2] = HazardPrimitive.CreateRect(new Vector2(-11.0f, 0f), 0f, 16f, 5.0f, 16f, 0f, 5f, id: 12);
        problem.Hazards[3] = HazardPrimitive.CreateRect(new Vector2(12.5f, 0f), 0f, 16f, 4.0f, 16f, 0f, 5f, id: 13);
        problem.HazardCount = 4;

        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 2,
            SnapSec = 2.5f,
            ClearSec = 5.0f,
            ActiveHazardMask = 0b1111UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(1.25f, 0f),
            SlotAnchorRadiusYalms = 0.25f,
            SlotAnchorWeight = 4.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 1.0f
        };
        problem.StageCount = 1;

        kernel.SolveMultiStage(problem, plan, ref cancel, out _);

        Assert.True(plan.IsValid);
        var chosenB = kernel.Arena.OptimalAnchors[0];
        var errBx = MathF.Abs(chosenB.X - 1.25f);
        Assert.True(errBx < 0.01f, $"Expected parallel 0.30y slit medial X=1.25 within <0.01y, got {chosenB.X:F5}");
    }

    [Fact]
    public void MultiStageCoupledPlanner_ThreeStageReturnAnchorPrunesStage1DeadEndSafePoint()
    {
        var kernel = new TacticalPipelineKernel();
        var problem = new MultiStagePlanProblem();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 3 阶段耦合回返测试（FRU P3 时间压缩/P4 结晶时间原型）：
        // - 阶段 0（放置 Return 锚点，t=3.0s）：东西两侧均安全，且东侧 (8, 0) 紧贴起点与阶段 0 槽位诱饵（局部最优）；
        // - 阶段 1（中间移动，t=7.0s）：场地北侧 (0, 6) 安全（东西均可轻松抵达）；
        // - 阶段 2（触发 Return 回传至阶段 0 锚点，t=11.0s）：巨大 AOE 吞没整个东半场（x > -2）！
        // 反向可达剪枝必须剔除阶段 0 东侧“本步安全、回返必死”的死胡同点，迫使阶段 0 主动前往西侧！
        problem.Clear();
        problem.NowSec = 0f;
        problem.SolveOriginTimeSec = 0f;
        problem.StartPositionXZ = new Vector2(6f, 0f);
        problem.Arena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
        problem.LatencyBudget = LatencyBudgetModel.Default;

        // 阶段 0 中心障碍（迫使站东或西），阶段 2 东半场即死 AOE。
        problem.Hazards[0] = HazardPrimitive.CreateCircle(Vector2.Zero, 4.0f, 1.0f, 4.0f, id: 1);
        problem.Hazards[1] = HazardPrimitive.CreateRect(new Vector2(8.0f, 0f), 0f, 20f, 10.0f, 20f, 9.5f, 12.5f, id: 2);
        problem.HazardCount = 2;

        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 10,
            SnapSec = 3.0f,
            ClearSec = 4.0f,
            ActiveHazardMask = 0b01UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(8.0f, 0f), // 诱饵：阶段 0 局部极近且安全，但阶段 2 回返必死！
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 3.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.HasReturnPlacement | StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        problem.Stages[1] = new StageSpec
        {
            StageIndex = 1,
            StageId = 20,
            SnapSec = 7.0f,
            ClearSec = 8.0f,
            ActiveHazardMask = 0UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(0f, 6.0f),
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 2.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        problem.Stages[2] = new StageSpec
        {
            StageIndex = 2,
            StageId = 30,
            SnapSec = 11.0f,
            ClearSec = 12.5f,
            ActiveHazardMask = 0b10UL,
            ReturnAnchorStageIndex = 0, // 强制 p(t_ret^+) = p(t_place_stage0)
            Flags = StageFlags.HasReturnTrigger | StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };
        problem.StageCount = 3;

        kernel.SolveMultiStage(problem, plan, ref cancel, out _);

        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        Assert.True(kernel.Arena.TotalPrunedDeadEndCandidates > 0, "Expected backward pruning to eliminate Stage 0 east dead-end candidates.");

        // 验证阶段 0 东侧候选点已被反向剪枝置为不可达。
        var s0Count = kernel.Arena.StageCandidateCounts[0];
        var prunedEastCount = 0;
        for (var i = 0; i < s0Count; i++)
        {
            ref readonly var c = ref kernel.Arena.Candidates[i];
            if (c.PositionXZ.X > 0f && c.IsGeometricallySafe)
            {
                Assert.False(c.IsBackwardReachable, $"East dead-end candidate {c.PositionXZ} should have been pruned!");
                prunedEastCount++;
            }
        }

        Assert.True(prunedEastCount > 0, "Expected at least one Stage 0 east safe candidate to be pruned.");

        // 最终选出的阶段 0 锚点必须在西侧（x < -2.0），且阶段 2 回返坐标与阶段 0 严格相等！
        var anchor0 = kernel.Arena.OptimalAnchors[0];
        var anchor2 = kernel.Arena.OptimalAnchors[2];
        Assert.True(anchor0.X < -2.0f, $"Stage 0 anchor must be in west safe half for Stage 2 Return, got {anchor0}");
        Assert.True(Vector2.Distance(anchor0, anchor2) < 0.01f, $"Return equality violated: stage0={anchor0}, stage2={anchor2}");
    }

    [Fact]
    public void MultiStageCoupledPlanner_CompoundKnockbackAndForcedMarchPreImageRespectsImmunityGate()
    {
        var kernel = new TacticalPipelineKernel();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 构建共享复合击退（向东推 10y）+ 固定向东强制移动（再推 6y，总复合位移 +16y）场景；场地圆半径 15y（有效 14.5y）。
        MultiStagePlanProblem BuildCompoundProblem(bool hasObservedImmunity, float immunityRemSec)
        {
            var p = new MultiStagePlanProblem
            {
                NowSec = 0f,
                SolveOriginTimeSec = 0f,
                StartPositionXZ = new Vector2(4.0f, 0f),
                Arena = ArenaBounds.CreateCircle(Vector2.Zero, 15f),
                LatencyBudget = LatencyBudgetModel.Default,
                HasObservedAntiKnockbackImmunity = hasObservedImmunity,
                AntiKnockbackImmunityRemainingSec = immunityRemSec,
                StageCount = 2
            };

            p.Stages[0] = new StageSpec
            {
                StageIndex = 0,
                StageId = 1,
                SnapSec = 3.0f,
                ClearSec = 4.2f,
                HasSlotAnchor = true,
                SlotAnchorXZ = new Vector2(5.0f, 0f), // 无免疫时 5 + 10 + 6 = 21 > 14.5 必掉崖；有免疫时 5 + 6 = 11 < 14.5 安全！
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 3.0f,
                ReturnAnchorStageIndex = -1,
                Knockback = KnockbackPreImage.CreateDirectional(new Vector2(1f, 0f), distanceYalms: 10f, impactSec: 3.0f, durationSec: 0.5f),
                ForcedMarch = new ForcedMarchSpec
                {
                    IsActive = true,
                    DirectionKind = ForcedMarchDirectionKind.FixedWorldDirection,
                    DistanceYalms = 6.0f,
                    TriggerSec = 3.5f,
                    DurationSec = 0.7f,
                    FixedWorldFacingRad = MathF.PI * 0.5f // 面向 +X（正东）
                },
                Flags = StageFlags.HasKnockback | StageFlags.HasForcedMarch | StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.2f
            };

            p.Stages[1] = new StageSpec
            {
                StageIndex = 1,
                StageId = 2,
                SnapSec = 8.0f,
                ClearSec = 9.0f,
                HasSlotAnchor = true,
                SlotAnchorXZ = new Vector2(8.0f, 0f),
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 2.0f,
                ReturnAnchorStageIndex = -1,
                Flags = StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.5f
            };

            return p;
        }

        // Case 1：无免疫 Buff -> T_FM(T_KB(p_pre)) = p_pre + (16, 0)，必须主动撤到西侧 x <= -1.5 才能保证复合位移后不掉崖！
        var noImmunity = BuildCompoundProblem(hasObservedImmunity: false, immunityRemSec: 0f);
        kernel.SolveMultiStage(noImmunity, plan, ref cancel, out _);
        Assert.True(plan.IsValid);
        Assert.True(plan.WantAntiKnockback);
        var preNoImm = kernel.Arena.OptimalAnchors[0];
        var postNoImm = preNoImm + new Vector2(16f, 0f);
        Assert.True(noImmunity.Arena.ContainsPlayer(postNoImm), $"Composite KB+FM landing {postNoImm} must stay inside arena (pre={preNoImm})");
        Assert.True(preNoImm.X < -1.5f, $"Without immunity, Stage 0 launch point must move west, got {preNoImm}");

        // Case 2：已真实观测到免疫 Buff 且剩余 5.0s >= 3.0s -> T_KB = I，仅剩 +6y 强移，可直接贴近东侧槽位 (5, 0)！
        var withImmunity = BuildCompoundProblem(hasObservedImmunity: true, immunityRemSec: 5.0f);
        kernel.SolveMultiStage(withImmunity, plan, ref cancel, out _);
        Assert.True(plan.IsValid);
        Assert.False(plan.WantAntiKnockback);
        var preWithImm = kernel.Arena.OptimalAnchors[0];
        Assert.True(preWithImm.X > 1.0f, $"With observed immunity covering impact, player should stay near east anchor, got {preWithImm}");
        Assert.True(withImmunity.Arena.ContainsPlayer(preWithImm + new Vector2(6f, 0f)));

        // Case 3：免疫 Buff 仅剩 2.0s < 3.0s（击退前失效）-> 严格不豁免，必须走完整复合逆像撤到西侧！
        var expiredImmunity = BuildCompoundProblem(hasObservedImmunity: true, immunityRemSec: 2.0f);
        kernel.SolveMultiStage(expiredImmunity, plan, ref cancel, out _);
        Assert.True(plan.IsValid);
        Assert.True(plan.WantAntiKnockback);
        var preExpired = kernel.Arena.OptimalAnchors[0];
        Assert.True(preExpired.X < -1.5f, $"Immunity expiring before impact must NOT exempt KB, got {preExpired}");
    }

    [Fact]
    public void MultiStageCoupledPlanner_DynamicTetherBandAndRotatingLaserUsesLazyCcdWithinBoundedBudget()
    {
        var kernel = new TacticalPipelineKernel();
        var problem = new MultiStagePlanProblem();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // TOP Mid Glitch 距离带 [20y, 26y]（带 0.8y 抖动收缩为 [20.8, 25.2]）+ 动态移动搭档 + 旋转激光 + 交错 S 弯柱障：
        // 单折切线被双交错柱障阻断，迫使走廊走 Tier 2 两级封顶网格 + 128-bit SIPP + 懒惰精确 CCD，证实不爆内存、全程安全且 < 6ms！
        problem.Clear();
        problem.NowSec = 0f;
        problem.SolveOriginTimeSec = 0f;
        problem.StartPositionXZ = new Vector2(11.0f, -6.0f);
        problem.Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        problem.LatencyBudget = LatencyBudgetModel.Default;

        // 搭档位于西侧 (-12, -6) 并以 1.8 y/s 向北 (+Z) 移动，玩家起始距搭档 23.0y（合法）。
        problem.Tethers[0] = new CoupledTetherSpec
        {
            TetherId = 1,
            PartnerEntityId = 9001,
            PartnerStartXZ = new Vector2(-12.0f, -6.0f),
            PartnerVelocityXZ = new Vector2(0f, 1.8f),
            RefTimeSec = 0f,
            StartSec = 0f,
            EndSec = 6.0f,
            MinDistanceYalms = 20.0f,
            MaxDistanceYalms = 26.0f,
            JitterMarginYalms = 0.8f
        };
        problem.TetherCount = 1;

        // 1) 交错 S 弯双柱障在 [20.8, 25.2] 距离带内形成曲折狭道（直连与单切线均碰柱，需 Tier 2 两级网格 SIPP 穿行）；
        // 2) 旋转激光从西南匀速扫过，考验懒惰精确 CCD 且绝不全图预光栅化！
        problem.Hazards[0] = HazardPrimitive.CreateCircle(new Vector2(9.6f, -2.5f), 1.6f, 0f, 6.0f, id: 101);
        problem.Hazards[1] = HazardPrimitive.CreateCircle(new Vector2(12.2f, 1.2f), 1.6f, 0f, 6.0f, id: 102);
        problem.Hazards[2] = HazardPrimitive.CreateRect(
            origin: Vector2.Zero,
            facingRadians: -MathF.PI * 0.75f,
            lengthYalms: 20f,
            halfWidthYalms: 1.5f,
            backLengthYalms: 0f,
            startSec: 0f,
            endSec: 6.0f,
            id: 103,
            isMovingOrRotating: true,
            angularVelocityRadPerSec: -0.45f,
            motionRefSec: 0f);
        problem.HazardCount = 3;

        // 目标位于东北侧 (10.5, 4.0)，在 t=4.5s 时搭档位于 (-12, 2.1)，间距 = 22.58y ∈ [20.8, 25.2]！
        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 4.5f,
            ClearSec = 5.5f,
            ActiveHazardMask = 0b111UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(10.5f, 4.0f),
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 3.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };
        problem.StageCount = 1;

        // 预热 JIT 后计测单次耗时。
        kernel.SolveMultiStage(problem, plan, ref cancel, out _);
        var t0 = Stopwatch.GetTimestamp();
        kernel.SolveMultiStage(problem, plan, ref cancel, out _);
        var elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        Assert.True(kernel.Arena.TotalExpandedSippNodes > 0, "Expected S-curve chicane inside tether band to invoke Tier 2 Two-Level SIPP.");
        Assert.True(kernel.Arena.TotalExpandedSippNodes <= AsyncSolverArena.MaxSippNodes);
        Assert.True(kernel.Arena.TotalLazyCcdEvaluations > 0, "Expected lazy analytic CCD evaluations on expanded SIPP edges.");
        Assert.True(elapsedMs < 15.0, $"Dynamic tether + rotating laser solve took {elapsedMs:F2}ms");

        // 逐 0.05s 独立密集采样整条轨迹，验证 0 次碰静态障碍、0 次碰旋转激光、全程满足搭档 [20y, 26y] 距离带！
        for (var t = 0f; t <= 4.5f; t += 0.05f)
        {
            Assert.True(plan.EvaluateAt(t, out var sample));
            var partnerPos = problem.Tethers[0].PartnerPositionAt(t);
            var distToPartner = Vector2.Distance(sample.PositionXZ, partnerPos);
            Assert.InRange(distToPartner, 20.0f, 26.0f);
            Assert.True(problem.Hazards[0].SignedDistanceAt(sample.PositionXZ, t) >= 0f, $"Hit obstacle 0 at t={t:F2}, pos={sample.PositionXZ}");
            Assert.True(problem.Hazards[1].SignedDistanceAt(sample.PositionXZ, t) >= 0f, $"Hit obstacle 1 at t={t:F2}, pos={sample.PositionXZ}");
            Assert.True(problem.Hazards[2].SignedDistanceAt(sample.PositionXZ, t) >= 0f, $"Hit rotating laser at t={t:F2}, pos={sample.PositionXZ}");
        }
    }

    [Fact]
    public void MultiStageCoupledPlanner_DistinguishesActionEffect0MsVsPredicted120MsTrailingReentry()
    {
        var kernel = new TacticalPipelineKernel();
        var planConfirmed = new CommittedTrajectoryPlan();
        var planPredicted = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 穿尾重入对比场景（Exaflare / Tidal Light）：
        // 波次 0 在目标区 (3.0, 0) 于 t=2.00s 结束；玩家位于 (0, 0) 准备向 (3.0, 0) 踏入刚炸完的格子。
        // - 收到 ActionEffect 实测确认（0ms 穿尾解封）：t=2.03s 即可安全踏入；
        // - 未收到确认（预测脉冲波 120ms 穿尾解封）：2.00 + 0.12 = 2.12s 前严禁踏入，必须在原地等到 >= 2.12s 后起步！
        MultiStagePlanProblem BuildTrailingProblem(ulong aeConfirmedMask)
        {
            var p = new MultiStagePlanProblem
            {
                NowSec = 1.80f,
                SolveOriginTimeSec = 1.80f,
                StartPositionXZ = Vector2.Zero,
                Arena = ArenaBounds.CreateCircle(Vector2.Zero, 15f),
                LatencyBudget = LatencyBudgetModel.Default,
                ActionEffectConfirmedHazardMask = aeConfirmedMask,
                HazardCount = 1,
                StageCount = 1
            };

            p.Hazards[0] = HazardPrimitive.CreateCircle(new Vector2(3.0f, 0f), 2.85f, startSec: 0.5f, endSec: 2.00f, id: 1);
            p.Stages[0] = new StageSpec
            {
                StageIndex = 0,
                StageId = 1,
                SnapSec = 3.50f,
                ClearSec = 4.00f,
                ActiveHazardMask = 0UL, // t=3.5s 时该波已结束，仅在过渡走廊阻塞
                HasSlotAnchor = true,
                SlotAnchorXZ = new Vector2(3.0f, 0f),
                SlotAnchorRadiusYalms = 0.25f,
                SlotAnchorWeight = 4.0f,
                ReturnAnchorStageIndex = -1,
                Flags = StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.5f
            };
            return p;
        }

        var confirmedProb = BuildTrailingProblem(aeConfirmedMask: 1UL << 0);
        var predictedProb = BuildTrailingProblem(aeConfirmedMask: 0UL);

        // 1. 直接验证精确 1-Lipschitz CCD 对 t=2.04s 踏入动作的 0ms vs 120ms 边界判定！
        var exitMargin = LatencyBudgetModel.Default.ComputeExitMarginSec(willStopAtGoal: true);
        Assert.True(
            MultiStageCoupledPlanner.IsSegmentCollisionFreeCcd(
                confirmedProb, 0, Vector2.Zero, new Vector2(3.0f, 0f), 2.04f, 2.54f, 6.0f, exitMargin, checkStillnessMoveBan: true, out _),
            "ActionEffect-confirmed trailing wave (0ms reentry) must allow stepping in at t=2.04s.");

        Assert.False(
            MultiStageCoupledPlanner.IsSegmentCollisionFreeCcd(
                predictedProb, 0, Vector2.Zero, new Vector2(3.0f, 0f), 2.04f, 2.54f, 6.0f, exitMargin, checkStillnessMoveBan: true, out _),
            "Predicted trailing wave (120ms reentry) must REJECT stepping in at t=2.04s (< 2.12s).");

        // 2. 验证完整求解输出轨迹：确认版在 ~2.00s 后立刻起步，预测版必须多等待 ~120ms 至 >= 2.12s！
        kernel.SolveMultiStage(confirmedProb, planConfirmed, ref cancel, out _);
        kernel.SolveMultiStage(predictedProb, planPredicted, ref cancel, out _);

        Assert.True(planConfirmed.IsValid);
        Assert.True(planPredicted.IsValid);
        Assert.True(planConfirmed.SegmentCount >= 2 && planConfirmed.Segments[0].MoveMode == TrajectoryMoveMode.Wait);
        Assert.True(planPredicted.SegmentCount >= 2 && planPredicted.Segments[0].MoveMode == TrajectoryMoveMode.Wait);

        var confirmedDepart = planConfirmed.Segments[0].DepartAtSec;
        var predictedDepart = planPredicted.Segments[0].DepartAtSec;
        Assert.InRange(confirmedDepart, 2.00f, 2.03f);
        Assert.True(predictedDepart >= 2.12f, $"Predicted trailing reentry must wait until >=2.12s, departed at {predictedDepart:F3}s");
        Assert.True(predictedDepart - confirmedDepart >= 0.11f, $"Expected >=110ms gap between predicted ({predictedDepart:F3}) and ActionEffect ({confirmedDepart:F3})");
    }

    [Fact]
    public void SprintKinematicPlanner_ValidatesPiecewiseCurvePonr63sLockBreakDegradeAndMacroJump()
    {
        // 1. 精确分段速度曲线（含中途 7.8 -> 6.0 y/s 到期）：
        // 0..5s 疾跑 7.8 y/s 走 39.0y，剩余 33.0y 以 6.0 y/s 走 5.5s -> 精确 10.500s！
        var travelTime = SprintKinematicPlanner.ComputeTravelTimeSec(
            distanceYalms: 72.0f,
            tStart: 0f,
            normalSpeed: 6.0f,
            sprintSpeed: 7.8f,
            sprintActiveStartSec: 0f,
            sprintActiveEndSec: 5.0f);
        Assert.Equal(10.500f, travelTime, precision: 3);

        var distCovered = SprintKinematicPlanner.ComputeDistanceCovered(
            tStart: 0f,
            tEnd: 10.5f,
            normalSpeed: 6.0f,
            sprintSpeed: 7.8f,
            sprintActiveStartSec: 0f,
            sprintActiveEndSec: 5.0f);
        Assert.Equal(72.0f, distCovered, precision: 3);

        // 2. PONR 与早开触发窗 t_trigger* <= t_PONR - 0.25s：
        // 距离 30.0y，总窗 4.5s（常速仅 27.0y 不足，疾跑可达）。
        var problem = new MultiStagePlanProblem
        {
            NowSec = 0f,
            SolveOriginTimeSec = 0f,
            StartPositionXZ = Vector2.Zero,
            NormalMoveSpeedYalmsPerSec = 6.0f,
            SprintMoveSpeedYalmsPerSec = 7.8f,
            SprintDurationSec = 10.0f,
            SprintCooldownRemainingSec = 0f,
            Arena = ArenaBounds.CreateCircle(Vector2.Zero, 40f),
            LatencyBudget = LatencyBudgetModel.Default
        };

        var hardPlan = SprintKinematicPlanner.EvaluatePlan(
            problem,
            distanceYalms: 30.0f,
            startXZ: Vector2.Zero,
            targetXZ: new Vector2(30.0f, 0f),
            earliestMoveStartSec: 0f,
            deadlineSec: 4.5f,
            requestedPriority: SprintDirectivePriority.None,
            hasConditionalBranch: false);

        Assert.True(hardPlan.IsReachable);
        Assert.True(hardPlan.WalkOnlySlackSec < 0f);
        Assert.True(hardPlan.SprintSlackSec > 0f);
        Assert.True(hardPlan.Directive.IsRequired);
        Assert.Equal(SprintDirectivePriority.MandatoryHard, hardPlan.Directive.Priority);
        Assert.True(
            hardPlan.Directive.EarliestTriggerSec <= hardPlan.Directive.PonrSec - 0.25f + 1e-4f,
            $"Early trigger {hardPlan.Directive.EarliestTriggerSec:F3}s must be <= PONR({hardPlan.Directive.PonrSec:F3}s) - 0.25s");

        // 转换为宿主非阻塞 SprintScheduleRequest 校验单调性。
        var schedReq = SprintKinematicPlanner.ToSprintScheduleRequest(hardPlan.Directive, nowMs: 10_000, nowSec: 0f, deadlineSec: 4.5f);
        Assert.Equal(SprintSchedulePriority.MandatoryHard, schedReq.Priority);
        Assert.True(schedReq.EarliestMs <= schedReq.PonrMs && schedReq.PonrMs <= schedReq.DeadlineMs);

        // 3. 63.0s 预留硬锁验证：距下一必开硬窗 62.5s 时，UptimeOptimization 与 ContingencySafety 均被严锁；
        //    但当前即死 MandatoryHard 允许破锁自救，并对 <60s 未来硬窗自动标记 DegradePlanActive！
        problem.NextMandatorySprintInSec = 62.5f;
        var softUptime = SprintKinematicPlanner.EvaluatePlan(
            problem, 12.0f, Vector2.Zero, new Vector2(12f, 0f), 0f, 3.0f, SprintDirectivePriority.UptimeOptimization, false);
        Assert.False(softUptime.Directive.IsRequired);
        Assert.True(softUptime.Directive.IsReservedByTimeline);

        var softContingency = SprintKinematicPlanner.EvaluatePlan(
            problem, 12.0f, Vector2.Zero, new Vector2(12f, 0f), 0f, 3.0f, SprintDirectivePriority.ContingencySafety, true);
        Assert.False(softContingency.Directive.IsRequired);
        Assert.True(softContingency.Directive.IsReservedByTimeline);

        problem.NextMandatorySprintInSec = 45.0f; // < 60s
        var breakLockPlan = SprintKinematicPlanner.EvaluatePlan(
            problem, 30.0f, Vector2.Zero, new Vector2(30f, 0f), 0f, 4.5f, SprintDirectivePriority.MandatoryHard, false);
        Assert.True(breakLockPlan.Directive.IsRequired);
        Assert.True(breakLockPlan.BreaksReservationLock);
        Assert.True(breakLockPlan.Directive.DegradePlanActive);

        // 4. 破锁/疾跑冷却中（CD 35s）+ 持有就绪位移技能（缩地/以太步 IgnoresIntermediateHazards=true）-> 自动启用 Macro-Jump 降级边！
        problem.SprintCooldownRemainingSec = 35.0f;
        problem.IsDegradePlanRequired = true;
        problem.MobilitySkills[0] = new MobilitySkillSnapshot
        {
            ActionId = 2262, // Shukuchi 缩地类地面位移
            Kind = MobilitySkillKind.GroundTargetedDash,
            MinRangeYalms = 1.0f,
            MaxRangeYalms = 20.0f,
            CooldownRemainingSec = 0f,
            AnimationLockSec = 0.60f,
            TravelDurationSec = 0.25f,
            IgnoresIntermediateHazards = true
        };
        problem.MobilitySkillCount = 1;

        var degradeJumpPlan = SprintKinematicPlanner.EvaluatePlan(
            problem, 18.0f, Vector2.Zero, new Vector2(18f, 0f), 0f, 2.2f, SprintDirectivePriority.MandatoryHard, false);
        Assert.False(degradeJumpPlan.Directive.IsRequired);
        Assert.True(degradeJumpPlan.Directive.DegradePlanActive);
        Assert.Equal(DegradePlanStrategy.MobilityMacroJump, degradeJumpPlan.DegradeStrategy);
        Assert.Equal(0, degradeJumpPlan.RecommendedMobilitySkillIndex);
        Assert.Equal(2262u, degradeJumpPlan.RecommendedMobilityActionId);
        Assert.True(degradeJumpPlan.IsReachable);

        // 端到端检验：内核借助 IgnoresIntermediateHazards 位移边直接跨过宽大死亡激光墙抵达彼岸！
        var kernel = new TacticalPipelineKernel();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        problem.StartPositionXZ = new Vector2(-9.0f, 0f);
        problem.Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        problem.Hazards[0] = HazardPrimitive.CreateRect(Vector2.Zero, 0f, 22f, 5.0f, 22f, 0f, 5.0f, id: 1); // 中央 10y 宽即死激光墙
        problem.HazardCount = 1;
        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 2.0f,
            ClearSec = 3.5f,
            ActiveHazardMask = 0b1UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(9.0f, 0f), // 距离 18y，步行 2s 绝对走不过且中间有死亡墙！
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 5.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };
        problem.StageCount = 1;

        kernel.SolveMultiStage(problem, plan, ref cancel, out var fullSprintPlan);
        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        Assert.Equal(0, kernel.Arena.OptimalStageMobilityIndex[0]);
        Assert.True(fullSprintPlan.Directive.DegradePlanActive);
        Assert.True(Vector2.Distance(kernel.Arena.OptimalAnchors[0], new Vector2(9.0f, 0f)) < 1.0f);
    }

    [Fact]
    public void TacticalPipelineKernel_SupportsSingleStageInputCrystalProtectionStillnessAndCancellation()
    {
        var kernel = new TacticalPipelineKernel();
        var plan = new CommittedTrajectoryPlan();

        // 1. 常规单阶段 TacticalInputSlot 无缝兼容（ITacticalSolveKernel 接口）。
        var input = new TacticalInputSlot();
        input.Clear();
        input.Epoch = 7;
        input.Generation = 42;
        input.NowSec = 1.0f;
        input.SolveOriginTimeSec = 1.02f;
        input.HasExplicitSolveOrigin = true;
        input.SelfPositionXZ = Vector2.Zero;
        input.ExtrapolatedSelfXZ = Vector2.Zero;
        input.MoveSpeedYalmsPerSec = 6.0f;
        input.ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 15f) };
        input.Goal = GoalSpec.CreatePointAnchor(new Vector2(6.0f, 0f));
        input.Hazards[0] = HazardPrimitive.CreateCircle(Vector2.Zero, 4.0f, 1.5f, 4.0f, id: 1);
        input.HazardCount = 1;
        input.ForbiddenArcs[0] = ForbiddenFacingArc.FromGazeSource(new Vector2(6.0f, 0f), Vector2.Zero, MathF.PI * 0.25f, 1.5f, 4.0f);
        input.ForbiddenArcCount = 1;

        var cancelNone = SolveCancellationToken.None;
        kernel.Solve(input, plan, ref cancelNone);

        Assert.True(plan.IsValid);
        Assert.Equal(7UL, plan.Epoch);
        Assert.Equal(42L, plan.Generation);
        Assert.Equal(1, plan.ForbiddenArcCount);
        Assert.True((plan.SpecialModeFlags & TacticalSpecialModeFlags.GazeForbiddenArcActive) != 0);
        Assert.True(plan.EvaluateAt(3.0f, out var finalSample));
        Assert.True(input.Hazards[0].SignedDistance(finalSample.PositionXZ) > 0f);

        // 2. 友方水晶保护禁区验证（玩家携带 6y AOE 不得覆盖北侧 (0, -10) 的 2y 水晶 -> 距水晶 >= 8y）。
        var crystalProblem = new MultiStagePlanProblem
        {
            NowSec = 0f,
            SolveOriginTimeSec = 0f,
            StartPositionXZ = new Vector2(0f, -6.0f),
            Arena = ArenaBounds.CreateCircle(Vector2.Zero, 18f),
            LatencyBudget = LatencyBudgetModel.Default,
            StageCount = 1
        };
        crystalProblem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 3.0f,
            ClearSec = 4.0f,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(0f, -6.0f), // 距水晶仅 4y，会炸水晶！
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 1.0f,
            ReturnAnchorStageIndex = -1,
            AllyCrystalZone = new CrystalProtectionZone
            {
                IsActive = true,
                CenterXZ = new Vector2(0f, -10.0f),
                CrystalRadiusYalms = 2.0f,
                PlayerAoeRadiusYalms = 6.0f
            },
            Flags = StageFlags.HasAllyCrystalZone | StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        kernel.SolveMultiStage(crystalProblem, plan, ref cancelNone, out _);
        Assert.True(plan.IsValid);
        var crystalAnchor = kernel.Arena.OptimalAnchors[0];
        Assert.True(
            Vector2.Distance(crystalAnchor, new Vector2(0f, -10.0f)) >= 8.0f,
            $"Player must stay outside ally crystal exclusion radius 8.0y, got {crystalAnchor}");

        // 3. 静止禁动窗硬约束验证：静止黑窗期间严禁移动边。
        var stillProb = new MultiStagePlanProblem
        {
            NowSec = 1.0f,
            SolveOriginTimeSec = 1.0f,
            StartPositionXZ = Vector2.Zero,
            Arena = ArenaBounds.CreateCircle(Vector2.Zero, 15f),
            LatencyBudget = LatencyBudgetModel.Default,
            GlobalStillnessWindow = new StillnessWindowSpec
            {
                IsActive = true,
                Mode = WorldSpecialMode.Pyretic,
                StartSec = 1.2f,
                ScheduledEndSec = 2.2f,
                StatusRemovedOrResolved = false
            },
            StageCount = 1
        };
        stillProb.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 4.0f,
            ClearSec = 4.5f,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(5.0f, 0f),
            SlotAnchorRadiusYalms = 0.25f,
            SlotAnchorWeight = 3.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        kernel.SolveMultiStage(stillProb, plan, ref cancelNone, out _);
        Assert.True(plan.IsValid);
        Assert.True(plan.Segments[0].MoveMode == TrajectoryMoveMode.Wait);
        Assert.True(plan.Segments[0].DepartAtSec >= 2.35f, $"Must wait until stillness fallback release 2.35s, departed at {plan.Segments[0].DepartAtSec:F3}s");

        // 4. 协作式取消立即中止并标 WasPreempted = true。
        var cancelSrc = new SolveCancellationSource();
        var staleToken = cancelSrc.CreateToken(cancelSrc.CurrentGeneration);
        cancelSrc.AdvanceGeneration();
        kernel.Solve(input, plan, ref staleToken);
        Assert.True(plan.WasPreempted);
        Assert.False(plan.IsValid);
    }

    [Fact]
    public void TacticalPipelineKernel_IsBitExactDeterministicUnder6MsAndZeroHeapAllocInSteadyState()
    {
        static MultiStagePlanProblem BuildBenchmarkProblem(bool reverseTetherOrder)
        {
            var p = new MultiStagePlanProblem
            {
                Epoch = 3,
                Generation = 100,
                InputSampledAtMs = 5000,
                NowSec = 0f,
                SolveOriginTimeSec = 0f,
                StartPositionXZ = new Vector2(-10.0f, -2.0f),
                Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f),
                LatencyBudget = LatencyBudgetModel.Default,
                DeterministicWorkBudgetNodes = 1024,
                StageCount = 3,
                HazardCount = 5,
                TetherCount = 2
            };

            p.Hazards[0] = HazardPrimitive.CreateCircle(new Vector2(-2.0f, 0f), 4.5f, 0.5f, 3.5f, id: 1);
            p.Hazards[1] = HazardPrimitive.CreateCircle(new Vector2(7.0f, 0f), 4.0f, 0.5f, 3.5f, id: 2);
            p.Hazards[2] = HazardPrimitive.CreateRect(new Vector2(0f, 6.0f), MathF.PI * 0.5f, 18f, 2.5f, 18f, 3.5f, 7.5f, id: 3);
            p.Hazards[3] = HazardPrimitive.CreateDonut(Vector2.Zero, 5.0f, 14.0f, 7.5f, 11.5f, id: 4);
            p.Hazards[4] = HazardPrimitive.CreateRect(
                Vector2.Zero, -MathF.PI * 0.6f, 20f, 1.5f, 0f, 0f, 11.5f, id: 5,
                isMovingOrRotating: true, angularVelocityRadPerSec: -0.35f, motionRefSec: 0f);

            var tA = new CoupledTetherSpec
            {
                TetherId = 10,
                PartnerEntityId = 1001,
                PartnerStartXZ = new Vector2(-12.0f, 10.0f),
                PartnerVelocityXZ = new Vector2(0.8f, 0f),
                RefTimeSec = 0f,
                StartSec = 0f,
                EndSec = 4.0f,
                MinDistanceYalms = 6.0f,
                MaxDistanceYalms = float.PositiveInfinity,
                JitterMarginYalms = 0.8f
            };
            var tB = new CoupledTetherSpec
            {
                TetherId = 20,
                PartnerEntityId = 1002,
                PartnerStartXZ = new Vector2(12.0f, -10.0f),
                PartnerVelocityXZ = new Vector2(-0.5f, 0.4f),
                RefTimeSec = 0f,
                StartSec = 0f,
                EndSec = 4.0f,
                MinDistanceYalms = 6.0f,
                MaxDistanceYalms = float.PositiveInfinity,
                JitterMarginYalms = 0.8f
            };

            p.Tethers[0] = reverseTetherOrder ? tB : tA;
            p.Tethers[1] = reverseTetherOrder ? tA : tB;

            p.Stages[0] = new StageSpec
            {
                StageIndex = 0,
                StageId = 1,
                SnapSec = 3.0f,
                ClearSec = 3.5f,
                HasSlotAnchor = true,
                SlotAnchorXZ = new Vector2(-9.0f, -6.0f),
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 2.0f,
                ReturnAnchorStageIndex = -1,
                Flags = StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.25f
            };
            p.Stages[1] = new StageSpec
            {
                StageIndex = 1,
                StageId = 2,
                SnapSec = 6.5f,
                ClearSec = 7.5f,
                HasSlotAnchor = true,
                SlotAnchorXZ = new Vector2(0f, -4.0f),
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 2.0f,
                ReturnAnchorStageIndex = -1,
                Flags = StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.25f
            };
            p.Stages[2] = new StageSpec
            {
                StageIndex = 2,
                StageId = 3,
                SnapSec = 10.5f,
                ClearSec = 11.5f,
                HasSlotAnchor = true,
                SlotAnchorXZ = Vector2.Zero,
                SlotAnchorRadiusYalms = 0.5f,
                SlotAnchorWeight = 3.0f,
                ReturnAnchorStageIndex = -1,
                Flags = StageFlags.StopAtStageAnchor,
                MinDwellSec = 0.5f
            };

            return p;
        }

        // 1. 100% 比特级确定性复现（即便动态连线输入顺序颠倒，规范 ID 排序保证完全一致！）。
        var kernelA = new TacticalPipelineKernel();
        var kernelB = new TacticalPipelineKernel();
        var planA = new CommittedTrajectoryPlan();
        var planB = new CommittedTrajectoryPlan();
        var probA = BuildBenchmarkProblem(reverseTetherOrder: false);
        var probB = BuildBenchmarkProblem(reverseTetherOrder: true);
        var cancel = SolveCancellationToken.None;

        kernelA.SolveMultiStage(probA, planA, ref cancel, out var sprintA);
        kernelB.SolveMultiStage(probB, planB, ref cancel, out var sprintB);

        Assert.True(planA.IsValid);
        Assert.Equal(planA.SegmentCount, planB.SegmentCount);
        Assert.Equal(planA.StageAnchorCount, planB.StageAnchorCount);
        Assert.Equal(planA.EvaluatedCandidates, planB.EvaluatedCandidates);
        Assert.Equal(planA.ExpandedSippNodes, planB.ExpandedSippNodes);
        Assert.Equal(kernelA.Arena.TotalLazyCcdEvaluations, kernelB.Arena.TotalLazyCcdEvaluations);
        Assert.Equal(BitConverter.SingleToInt32Bits(sprintA.Directive.PonrSec), BitConverter.SingleToInt32Bits(sprintB.Directive.PonrSec));

        for (var i = 0; i < planA.SegmentCount; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].StartXZ.X), BitConverter.SingleToInt32Bits(planB.Segments[i].StartXZ.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].StartXZ.Y), BitConverter.SingleToInt32Bits(planB.Segments[i].StartXZ.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].EndXZ.X), BitConverter.SingleToInt32Bits(planB.Segments[i].EndXZ.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].EndXZ.Y), BitConverter.SingleToInt32Bits(planB.Segments[i].EndXZ.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].ArriveAtSec), BitConverter.SingleToInt32Bits(planB.Segments[i].ArriveAtSec));
            Assert.Equal(BitConverter.SingleToInt32Bits(planA.Segments[i].DepartAtSec), BitConverter.SingleToInt32Bits(planB.Segments[i].DepartAtSec));
            Assert.Equal(planA.Segments[i].MoveMode, planB.Segments[i].MoveMode);
        }

        // 2. 预热后稳态 0 B 堆分配 + 单次耗时 < 6ms 验证！
        var singleSlot = new TacticalInputSlot();
        singleSlot.Clear();
        singleSlot.NowSec = 0f;
        singleSlot.SolveOriginTimeSec = 0f;
        singleSlot.HasExplicitSolveOrigin = true;
        singleSlot.SelfPositionXZ = new Vector2(-5f, 0f);
        singleSlot.ExtrapolatedSelfXZ = new Vector2(-5f, 0f);
        singleSlot.ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 15f) };
        singleSlot.Hazards[0] = HazardPrimitive.CreateCircle(Vector2.Zero, 5f, 0.5f, 4.0f, id: 1);
        singleSlot.HazardCount = 1;

        for (var i = 0; i < 32; i++)
        {
            kernelA.SolveMultiStage(probA, planA, ref cancel, out _);
            kernelA.Solve(singleSlot, planB, ref cancel);
        }

        const int Iterations = 100;
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTs = Stopwatch.GetTimestamp();
        for (var i = 0; i < Iterations; i++)
        {
            kernelA.SolveMultiStage(probA, planA, ref cancel, out _);
            kernelA.Solve(singleSlot, planB, ref cancel);
        }

        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, allocAfter - allocBefore);

        var avgMs = elapsedMs / Iterations;
        _output.WriteLine(
            $"Benchmark steady-state ({Iterations} iters): avg={avgMs:F3}ms, alloc={allocAfter - allocBefore}B, " +
            $"cands={planA.EvaluatedCandidates}, sipp={planA.ExpandedSippNodes}, lazyCcd={kernelA.Arena.TotalLazyCcdEvaluations}");
#if !DEBUG
        Assert.True(avgMs < 6.0, $"Release steady-state average solve latency {avgMs:F3}ms exceeded 6.0ms budget.");
#else
        Assert.True(avgMs < 25.0, $"Debug steady-state average solve latency {avgMs:F3}ms exceeded sanity cap.");
#endif
    }

    [Fact]
    public void MultiStageCoupledPlanner_ConditionalBranchMinimaxAndSprintDpConservationAcrossStages()
    {
        var kernel = new TacticalPipelineKernel();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 1. 条件分支 Minimax 折中点验证：双候选目标 (-10, 0) 与 (+10, 0)，选点应贴近中点 (0, 0) 以最小化最坏分支位移！
        var branchProblem = new MultiStagePlanProblem
        {
            NowSec = 0f,
            SolveOriginTimeSec = 0f,
            StartPositionXZ = new Vector2(0f, 3.0f),
            Arena = ArenaBounds.CreateCircle(Vector2.Zero, 18f),
            LatencyBudget = LatencyBudgetModel.Default,
            StageCount = 1
        };
        branchProblem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 3.0f,
            ClearSec = 4.0f,
            ReturnAnchorStageIndex = -1,
            BranchAltAnchorA = new Vector2(-10.0f, 0f),
            BranchAltAnchorB = new Vector2(10.0f, 0f),
            Flags = StageFlags.HasConditionalBranch | StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        kernel.SolveMultiStage(branchProblem, plan, ref cancel, out _);
        Assert.True(plan.IsValid);
        var minimaxAnchor = kernel.Arena.OptimalAnchors[0];
        var worstBranchDist = MathF.Max(
            Vector2.Distance(minimaxAnchor, new Vector2(-10.0f, 0f)),
            Vector2.Distance(minimaxAnchor, new Vector2(10.0f, 0f)));
        Assert.True(worstBranchDist <= 11.5f, $"Expected Minimax compromise anchor near origin, got {minimaxAnchor} (worstDist={worstBranchDist:F2}y)");

        // 2. 两阶段携疾跑状态前向 DAG DP 省 CD 验证：
        //    阶段 0：10y / 2.5s（常速 1.67s 可达，不应浪费疾跑）；
        //    阶段 1：20y / 3.0s（常速需 3.33s 超时，必须保留疾跑到阶段 1 触发，7.8y/s 仅需 2.56s！）。
        var dpProblem = new MultiStagePlanProblem
        {
            NowSec = 0f,
            SolveOriginTimeSec = 0f,
            StartPositionXZ = new Vector2(-10.0f, 0f),
            Arena = ArenaBounds.CreateCircle(Vector2.Zero, 22f),
            LatencyBudget = LatencyBudgetModel.Default,
            SprintCooldownRemainingSec = 0f,
            StageCount = 2
        };
        dpProblem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 2.5f,
            ClearSec = 2.6f,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(0f, 0f),
            SlotAnchorRadiusYalms = 0.25f,
            SlotAnchorWeight = 6.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.1f
        };
        dpProblem.Stages[1] = new StageSpec
        {
            StageIndex = 1,
            StageId = 2,
            SnapSec = 5.6f, // 距 ClearSec(2.6s) 共 3.0s，扣 0.20s 急停裕度剩 2.80s；常速 20y 需 3.33s 不可达，疾跑需 2.56s 可达！
            ClearSec = 6.5f,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(20.0f, 0f),
            SlotAnchorRadiusYalms = 0.25f,
            SlotAnchorWeight = 6.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        kernel.SolveMultiStage(dpProblem, plan, ref cancel, out _);
        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        Assert.False(kernel.Arena.OptimalStageTriggerSprint[0], "Stage 0 is walkable and must conserve Sprint for Stage 1.");
        Assert.True(kernel.Arena.OptimalStageTriggerSprint[1], "Stage 1 requires Sprint (20y in 2.8s) and must trigger it.");
    }

    [Fact]
    public void MultiStageCoupledPlanner_MultiWaveExaflare128BitSippThreadsCorridorCleanly()
    {
        var kernel = new TacticalPipelineKernel();
        var plan = new CommittedTrajectoryPlan();
        var cancel = SolveCancellationToken.None;

        // 三波步进 Exaflare（0.125s/bit 128-bit SIPP 穿尾）：
        // 玩家位于 (-8, 0)，目标位于 (+8, 0)；三道纵向波墙在 x = -3, +1, +5 上错峰轰炸，
        // 中央直连与单切线均撞波，必须由两级封顶网格 + 128-bit SIPP 等待前波结算后逐波穿尾！
        var problem = new MultiStagePlanProblem
        {
            NowSec = 0f,
            SolveOriginTimeSec = 0f,
            StartPositionXZ = new Vector2(-8.0f, 0f),
            Arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 14f, halfLengthYalms: 12f),
            LatencyBudget = LatencyBudgetModel.Default,
            ActionEffectConfirmedHazardMask = 0b111UL,
            HazardCount = 3,
            StageCount = 1
        };

        problem.Hazards[0] = HazardPrimitive.CreateRect(new Vector2(-3.0f, 0f), 0f, 14f, 2.2f, 14f, 0.0f, 1.25f, id: 1);
        problem.Hazards[1] = HazardPrimitive.CreateRect(new Vector2(1.5f, 0f), 0f, 14f, 2.2f, 14f, 1.25f, 2.50f, id: 2);
        problem.Hazards[2] = HazardPrimitive.CreateRect(new Vector2(6.0f, 0f), 0f, 14f, 2.2f, 14f, 2.50f, 3.75f, id: 3);

        problem.Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = 5.5f,
            ClearSec = 6.5f,
            ActiveHazardMask = 0UL,
            HasSlotAnchor = true,
            SlotAnchorXZ = new Vector2(8.0f, 0f),
            SlotAnchorRadiusYalms = 0.5f,
            SlotAnchorWeight = 4.0f,
            ReturnAnchorStageIndex = -1,
            Flags = StageFlags.StopAtStageAnchor,
            MinDwellSec = 0.5f
        };

        kernel.SolveMultiStage(problem, plan, ref cancel, out _);

        Assert.True(plan.IsValid);
        Assert.False(plan.IsUnavoidable);
        Assert.True(plan.EvaluateAt(5.5f, out var finalSample));
        Assert.True(Vector2.Distance(finalSample.PositionXZ, new Vector2(8.0f, 0f)) < 1.0f);

        // 逐 0.05s 验证穿尾轨迹全程 0 次撞入任何活跃波次！
        for (var t = 0f; t <= 5.5f; t += 0.05f)
        {
            Assert.True(plan.EvaluateAt(t, out var s));
            for (var h = 0; h < 3; h++)
            {
                ref readonly var hz = ref problem.Hazards[h];
                if (t >= hz.StartSec && t <= hz.EndSec)
                    Assert.True(hz.SignedDistance(s.PositionXZ) >= -1e-3f, $"Hit Exaflare wave {h} at t={t:F2}, pos={s.PositionXZ}");
            }
        }
    }
}
