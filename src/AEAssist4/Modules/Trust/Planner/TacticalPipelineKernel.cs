using System.Numerics;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>
/// Trust v2 确定性后台高精度战术求解内核（实现 <see cref="ITacticalSolveKernel"/>）。
/// 串联 Layer 3A（<see cref="AnalyticKeyframeExtractor"/>）+ Layer 3B/3C（<see cref="MultiStageCoupledPlanner"/>）
/// + Layer 4（<see cref="SprintKinematicPlanner"/>），独占单个预分配 <see cref="AsyncSolverArena"/>，
/// 支持无多阶段剧本时无缝兼容常规单阶段 <see cref="TacticalInputSlot"/>、规范 ID 破对称、
/// 每 64 节点协作式取消与确定性工作量早停（离线 100% 比特级复现，稳态 0 B 堆分配）。
/// </summary>
public sealed class TacticalPipelineKernel : ITacticalSolveKernel
{
    private readonly AsyncSolverArena _arena = new();
    private readonly MultiStagePlanProblem _scratchProblem = new();
    private readonly IComputeClock? _computeClock;

    /// <summary>构造后台高精度战术求解内核；可选注入 <paramref name="computeClock"/> 用于采集微秒级诊断耗时。</summary>
    public TacticalPipelineKernel(IComputeClock? computeClock = null)
    {
        _computeClock = computeClock;
    }

    /// <summary>只读访问内核独占的预分配工作区（用于单测断言节点数、懒惰 CCD 次数与剪枝统计）。</summary>
    public AsyncSolverArena Arena => _arena;

    /// <summary>最近一次求解产出的 Layer 4 完整疾跑运动学与降级规划结果。</summary>
    public SprintKinematicPlan LastSprintPlan { get; private set; }

    /// <summary>
    /// <see cref="ITacticalSolveKernel"/> 标准入口：
    /// 当 <paramref name="input"/> 携带 Layer 1/2 桥接完成的多阶段问题时直接启用 8 阶段联合规划，
    /// 无多阶段剧本时自动退回单阶段精确求解（稳态 0 B 堆分配）。
    /// </summary>
    public void Solve(TacticalInputSlot input, CommittedTrajectoryPlan output, ref SolveCancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        if (input.HasMultiStageChoreography && input.ChoreographyProblem.StageCount > 0)
        {
            // 同步宿主在 CommitSubmit 阶段补写的纪元、代际与前向预测起算坐标，避免覆盖多阶段结构。
            var problem = input.ChoreographyProblem;
            problem.Epoch = input.Epoch;
            problem.Generation = input.Generation;
            problem.InputSampledAtMs = input.InputSampledAtMs;
            problem.NowSec = input.NowSec;
            problem.SolveOriginTimeSec = input.HasExplicitSolveOrigin ? input.SolveOriginTimeSec : input.NowSec;
            problem.StartPositionXZ = input.HasExplicitSolveOrigin ? input.ExtrapolatedSelfXZ : input.SelfPositionXZ;

            SolveMultiStage(problem, output, ref cancel, out _);
        }
        else
        {
            _scratchProblem.PopulateFromTacticalInput(input);
            SolveMultiStage(_scratchProblem, output, ref cancel, out _);
        }

        // 将 Layer 2 8 人组合槽位分配快照零分配透传至已承诺方案，供 2D 雷达显示归位虚线。
        var slotCount = Math.Clamp(input.SlotAssignmentCount, 0, CommittedTrajectoryPlan.MaxSlotAssignments);
        output.SlotAssignmentCount = slotCount;
        if (slotCount > 0)
            Array.Copy(input.SlotAssignments, output.SlotAssignments, slotCount);
    }

    /// <summary>
    /// 多阶段耦合高精度求解直通入口（供 Wave v2-3 编排图桥接与离线回归测试直接调用，稳态 0 B 堆分配）。
    /// </summary>
    public void SolveMultiStage(
        MultiStagePlanProblem problem,
        CommittedTrajectoryPlan output,
        ref SolveCancellationToken cancel,
        out SprintKinematicPlan sprintPlan)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(output);

        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;
        output.Clear();
        _arena.BeginSolve();
        sprintPlan = default;

        output.Epoch = problem.Epoch;
        output.Generation = problem.Generation;
        output.InputSampledAtMs = problem.InputSampledAtMs;
        output.SolvedAtSec = problem.NowSec;
        output.CommitAtSec = problem.SolveOriginTimeSec;

        if (cancel.IsCancellationRequested)
        {
            output.WasPreempted = true;
            output.IsValid = false;
            return;
        }

        // 0. 规范排序危险原语与动态连线（按稳定 ID 与起止时间破对称，确保离线 100% 比特级复现）。
        CanonicalizeProblemOrdering(problem);

        var stageCount = Math.Clamp(problem.StageCount, 0, AsyncSolverArena.MaxStages);
        if (stageCount == 0)
        {
            EmitStayInPlaceFallback(problem, output, startUs);
            LastSprintPlan = default;
            return;
        }

        // 1. Layer 3A：Exact Analytic SDF + 0.30y 极窄夹缝中轴播种 + 5 步 Chebyshev 爬山（每阶段 24~32 结构点）。
        AnalyticKeyframeExtractor.ExtractAllStages(problem, _arena, ref cancel);
        if (cancel.IsCancellationRequested)
        {
            output.WasPreempted = true;
            output.IsValid = false;
            return;
        }

        // 2. Layer 3B：S_m -> S_1 反向可达剪枝 + 携疾跑状态前向 DAG DP。
        var chainSolved = MultiStageCoupledPlanner.SolveCoupledAnchorChain(
            problem,
            _arena,
            ref cancel,
            out var dpRequestsSprint,
            out var dpUsedMobility,
            out var isUnavoidable);

        if (cancel.IsCancellationRequested)
        {
            output.WasPreempted = true;
            output.IsValid = false;
            return;
        }

        // 3. Layer 4：精确分段疾跑运动学、PONR、早开触发窗、63.0s 预留硬锁与破锁降级方案评估。
        ref readonly var stage0 = ref problem.Stages[0];
        var firstAnchor = _arena.OptimalAnchors[0];
        var firstExitMargin = problem.LatencyBudget.ComputeExitMarginSec((stage0.Flags & StageFlags.StopAtStageAnchor) != 0);
        if (problem.IsColdStartFrame)
            firstExitMargin += problem.LatencyBudget.ComputeColdStartReactionSec(problem.ColdStartSolveMs);

        var firstDeadlineSec = MathF.Max(problem.SolveOriginTimeSec + 0.05f, stage0.SnapSec - firstExitMargin);
        var firstLegDist = Vector2.Distance(problem.StartPositionXZ, firstAnchor);
        var hasConditionalBranch = (stage0.Flags & StageFlags.HasConditionalBranch) != 0;

        var requestedPriority = SprintDirectivePriority.None;
        if ((stage0.Flags & StageFlags.RequiresSprintHard) != 0)
            requestedPriority = SprintDirectivePriority.MandatoryHard;
        else if (dpRequestsSprint)
            requestedPriority = SprintDirectivePriority.MandatoryHard;
        else if (hasConditionalBranch && firstLegDist > 12f)
            requestedPriority = SprintDirectivePriority.ContingencySafety;

        sprintPlan = SprintKinematicPlanner.EvaluatePlan(
            problem,
            firstLegDist,
            problem.StartPositionXZ,
            firstAnchor,
            earliestMoveStartSec: problem.SolveOriginTimeSec,
            deadlineSec: firstDeadlineSec,
            requestedPriority: requestedPriority,
            hasConditionalBranch: hasConditionalBranch);
        LastSprintPlan = sprintPlan;

        // 若 Layer 4 破锁降级方案推荐了 Macro-Jump 位移技能且第 0 阶段未选中，回写给 Step C 走廊构建。
        if (sprintPlan.RecommendedMobilitySkillIndex >= 0 && _arena.OptimalStageMobilityIndex[0] < 0)
            _arena.OptimalStageMobilityIndex[0] = (sbyte)sprintPlan.RecommendedMobilitySkillIndex;

        // 若 Layer 4 确认因 63s 预留硬锁封锁软疾跑，撤销非强制疾跑标志。
        if (!sprintPlan.Directive.IsRequired && _arena.OptimalStageTriggerSprint[0] && (stage0.Flags & StageFlags.RequiresSprintHard) == 0)
            _arena.OptimalStageTriggerSprint[0] = false;

        // 4. Layer 3C：分级精确过渡走廊（1-Lipschitz 区间二分 CCD → 两级封顶网格 1.0y/0.33y + 128-bit SIPP + 懒惰 CCD）。
        var tier = MultiStageCoupledPlanner.BuildTransitionCorridors(problem, _arena, output, ref cancel);
        if (cancel.IsCancellationRequested)
        {
            output.WasPreempted = true;
            output.IsValid = false;
            return;
        }

        // 5. 汇总特殊护栏标记、防击退信号、静止窗、凝视禁止弧与诊断统计。
        PopulateMetadataAndGuards(problem, output, in sprintPlan, tier, isUnavoidable || (!chainSolved && !sprintPlan.IsReachable && !dpUsedMobility), startUs);
    }

    private void PopulateMetadataAndGuards(
        MultiStagePlanProblem problem,
        CommittedTrajectoryPlan output,
        in SprintKinematicPlan sprintPlan,
        SolveTier tier,
        bool isUnavoidable,
        long startUs)
    {
        output.Tier = isUnavoidable ? SolveTier.Unavoidable : tier;
        output.IsUnavoidable = isUnavoidable;
        output.SprintDirective = sprintPlan.Directive;
        output.MustInterruptCast = sprintPlan.MustInterruptCast;
        output.TimeUntilMandatoryMoveSec = float.IsFinite(sprintPlan.MoveStartPonrSec)
            ? MathF.Max(0f, sprintPlan.MoveStartPonrSec - problem.SolveOriginTimeSec)
            : float.PositiveInfinity;

        // 聚合静止 / 热病窗（优先全局，其次首个活跃阶段）。
        var activeStillness = problem.GlobalStillnessWindow;
        var specialFlags = TacticalSpecialModeFlags.None;
        var wantAntiKnockback = false;
        var arcCount = 0;

        var globalArcCount = Math.Clamp(problem.ForbiddenArcCount, 0, MultiStagePlanProblem.MaxForbiddenArcs);
        for (var i = 0; i < globalArcCount && arcCount < CommittedTrajectoryPlan.MaxForbiddenArcs; i++)
            output.ForbiddenArcs[arcCount++] = problem.ForbiddenArcs[i];

        var stageCount = Math.Clamp(problem.StageCount, 0, AsyncSolverArena.MaxStages);
        for (var s = 0; s < stageCount; s++)
        {
            ref readonly var st = ref problem.Stages[s];
            if (!activeStillness.IsActive && (st.Flags & StageFlags.HasStillnessWindow) != 0 && st.StillnessWindow.IsActive)
                activeStillness = st.StillnessWindow;

            if ((st.Flags & StageFlags.HasForbiddenArc) != 0
                && st.ForbiddenArc.HalfAngleRad > 1e-5f
                && arcCount < CommittedTrajectoryPlan.MaxForbiddenArcs)
            {
                output.ForbiddenArcs[arcCount++] = st.ForbiddenArc;
                specialFlags |= TacticalSpecialModeFlags.GazeForbiddenArcActive
                    | TacticalSpecialModeFlags.SuppressTargetFacingActions
                    | TacticalSpecialModeFlags.StopAutoAttack;
            }

            if ((st.Flags & StageFlags.HasForcedMarch) != 0 && st.ForcedMarch.IsActive)
            {
                specialFlags |= TacticalSpecialModeFlags.ForcedMarchFacingLock
                    | TacticalSpecialModeFlags.SuppressTargetFacingActions;
            }

            if ((st.Flags & StageFlags.HasKnockback) != 0)
            {
                var kbImmune = st.Knockback.IsExemptByImmunity(
                    problem.HasObservedAntiKnockbackImmunity,
                    problem.AntiKnockbackImmunityRemainingSec,
                    problem.NowSec);
                if (!kbImmune && st.Knockback.CanBePreventedByAntiKnockback)
                    wantAntiKnockback = true;
            }
        }

        // 检查危险原语中的未免疫击退逆像。
        var hazardCount = Math.Clamp(problem.HazardCount, 0, MultiStagePlanProblem.MaxHazards);
        for (var i = 0; i < hazardCount; i++)
        {
            ref readonly var h = ref problem.Hazards[i];
            if (h.Kind != HazardKind.KnockbackPreImage || h.EndSec <= problem.SolveOriginTimeSec)
                continue;
            var timeUntil = MathF.Max(0f, h.StartSec - problem.NowSec);
            if (!problem.HasObservedAntiKnockbackImmunity || problem.AntiKnockbackImmunityRemainingSec < timeUntil)
                wantAntiKnockback = true;
        }

        if (activeStillness.IsActive)
            specialFlags |= TacticalSpecialModeFlags.Stillness | TacticalSpecialModeFlags.HoldCasts;
        if (arcCount > 0)
            specialFlags |= TacticalSpecialModeFlags.GazeForbiddenArcActive;

        output.StillnessWindow = activeStillness;
        output.ForbiddenArcCount = arcCount;
        output.SpecialModeFlags = specialFlags;
        output.WantAntiKnockback = wantAntiKnockback;
        output.EvaluatedCandidates = _arena.TotalEvaluatedCandidates;
        output.ExpandedSippNodes = _arena.TotalExpandedSippNodes;
        output.WasPreempted = false;
        output.IsValid = output.SegmentCount > 0;
        output.SolveDurationMicroseconds = _computeClock is not null
            ? Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs)
            : 0L;
    }

    private void EmitStayInPlaceFallback(MultiStagePlanProblem problem, CommittedTrajectoryPlan output, long startUs)
    {
        output.SegmentCount = 1;
        output.Segments[0] = new TrajectorySegment
        {
            StartXZ = problem.StartPositionXZ,
            EndXZ = problem.StartPositionXZ,
            ArriveAtSec = problem.SolveOriginTimeSec,
            DepartAtSec = problem.SolveOriginTimeSec + 1.0f,
            MoveMode = TrajectoryMoveMode.Stop,
            HasFacingLock = false,
            LockedFacingRad = problem.StartFacingRad,
            StageIndex = 0,
            RequiresSprint = false
        };
        output.Tier = SolveTier.L0Stay;
        output.IsValid = true;
        output.SolveDurationMicroseconds = _computeClock is not null
            ? Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs)
            : 0L;
    }

    private static void CanonicalizeProblemOrdering(MultiStagePlanProblem problem)
    {
        // 若阶段未显式绑定 ActiveHazardMask / ActionEffectConfirmedHazardMask，按规范键对原语做确定性插入排序。
        var stageCount = Math.Clamp(problem.StageCount, 0, AsyncSolverArena.MaxStages);
        var hasIndexBoundMasks = problem.ActionEffectConfirmedHazardMask != 0UL;
        for (var s = 0; s < stageCount && !hasIndexBoundMasks; s++)
        {
            if (problem.Stages[s].ActiveHazardMask != 0UL || problem.Stages[s].ActionEffectConfirmedMask != 0UL)
                hasIndexBoundMasks = true;
        }

        if (!hasIndexBoundMasks)
        {
            var hc = Math.Clamp(problem.HazardCount, 0, MultiStagePlanProblem.MaxHazards);
            for (var i = 1; i < hc; i++)
            {
                var key = problem.Hazards[i];
                var j = i - 1;
                while (j >= 0 && CompareHazardCanonical(key, problem.Hazards[j]) < 0)
                {
                    problem.Hazards[j + 1] = problem.Hazards[j];
                    j--;
                }

                problem.Hazards[j + 1] = key;
            }
        }

        // 动态连线按 TetherId -> PartnerEntityId -> StartSec 规范排序（与输入顺序无关）。
        var tc = Math.Clamp(problem.TetherCount, 0, MultiStagePlanProblem.MaxTethers);
        for (var i = 1; i < tc; i++)
        {
            var key = problem.Tethers[i];
            var j = i - 1;
            while (j >= 0 && CompareTetherCanonical(key, problem.Tethers[j]) < 0)
            {
                problem.Tethers[j + 1] = problem.Tethers[j];
                j--;
            }

            problem.Tethers[j + 1] = key;
        }
    }

    private static int CompareHazardCanonical(in HazardPrimitive a, in HazardPrimitive b)
    {
        var startCmp = a.StartSec.CompareTo(b.StartSec);
        if (startCmp != 0)
            return startCmp;
        var idCmp = a.Id.CompareTo(b.Id);
        if (idCmp != 0)
            return idCmp;
        var kindCmp = ((byte)a.Kind).CompareTo((byte)b.Kind);
        if (kindCmp != 0)
            return kindCmp;
        var xCmp = a.Origin.X.CompareTo(b.Origin.X);
        return xCmp != 0 ? xCmp : a.Origin.Y.CompareTo(b.Origin.Y);
    }

    private static int CompareTetherCanonical(in CoupledTetherSpec a, in CoupledTetherSpec b)
    {
        var idCmp = a.TetherId.CompareTo(b.TetherId);
        if (idCmp != 0)
            return idCmp;
        var partnerCmp = a.PartnerEntityId.CompareTo(b.PartnerEntityId);
        return partnerCmp != 0 ? partnerCmp : a.StartSec.CompareTo(b.StartSec);
    }
}
