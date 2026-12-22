using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 纯零分配桥接转换器：将 Layer 1 <see cref="ChoreographyGraph"/> + Layer 2 <see cref="CombinatorialSlotSolver"/> 输出
/// 与主线程快照 <see cref="TacticalInputSlot"/> 原地填充至 Layer 3 <see cref="MultiStagePlanProblem"/>。
/// 当不存在有效多阶段剧本（<see cref="ChoreographyGraph.ActiveStageCount"/> == 0）时自动退回单阶段精确求解，
/// 存在多阶段剧本时自动启用最多 8 阶段耦合联合规划（含回返等式、连线距离带、友方水晶禁区、凝视与静止窗）。
/// </summary>
public static class ChoreographyToPlannerAdapter
{
    private const float DefaultSlotAnchorWeight = 4.0f;
    private const float MinStageHorizonSec = 0.5f;

    /// <summary>
    /// 将 Layer 1 剧本图、Layer 2 各阶段槽位求解结果与 <paramref name="input"/> 原地桥接至 <paramref name="destination"/>（0 B 堆分配）。
    /// 返回 <c>true</c> 表示启用了多阶段联合规划；返回 <c>false</c> 表示无活跃剧本已自动退回单阶段精确求解。
    /// </summary>
    public static bool PopulateProblem(
        TacticalInputSlot input,
        ChoreographyGraph? graph,
        ReadOnlySpan<SlotSolveResult> stageSlotResults,
        ReadOnlySpan<bool> stageHasSlotResult,
        MultiStagePlanProblem destination,
        in SprintReservationState reservation = default,
        ulong selfEntityId = 0UL)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(destination);

        if (graph is null || graph.ActiveStageCount <= 0)
        {
            destination.PopulateFromTacticalInput(input);
            ApplySprintReservation(destination, in reservation);
            return false;
        }

        destination.Clear();
        CopyCommonInputFields(input, destination, in reservation);

        // 1. 收集活跃阶段并建立 原始阶段下标 -> 压缩密集下标 映射，保证回返锚点阶段索引精确对齐。
        Span<byte> activeStages = stackalloc byte[MultiStagePlanProblem.MaxStages];
        Span<sbyte> origToDense = stackalloc sbyte[ChoreographyGraph.MaxStages];
        origToDense.Fill(-1);

        var denseCount = 0;
        for (var s = 0; s < ChoreographyGraph.MaxStages && denseCount < MultiStagePlanProblem.MaxStages; s++)
        {
            if (!graph.Stages[s].IsActive)
                continue;

            origToDense[s] = (sbyte)denseCount;
            activeStages[denseCount++] = (byte)s;
        }

        if (denseCount == 0)
        {
            destination.PopulateFromTacticalInput(input);
            ApplySprintReservation(destination, in reservation);
            return false;
        }

        // 按阶段结算时刻（次序优先 StartSec）做稳定插入排序，确保 Stages[0..denseCount-1] 单调递增。
        for (var i = 1; i < denseCount; i++)
        {
            var keyStage = activeStages[i];
            var keySnap = ResolveStageSnapSec(in graph.Stages[keyStage], destination.SolveOriginTimeSec, i);
            var j = i - 1;
            while (j >= 0)
            {
                var prevStage = activeStages[j];
                var prevSnap = ResolveStageSnapSec(in graph.Stages[prevStage], destination.SolveOriginTimeSec, j);
                if (prevSnap <= keySnap + 1e-4f)
                    break;

                activeStages[j + 1] = activeStages[j];
                j--;
            }

            activeStages[j + 1] = keyStage;
        }

        origToDense.Fill(-1);
        for (var d = 0; d < denseCount; d++)
            origToDense[activeStages[d]] = (sbyte)d;

        // 2. 合并 Layer 1 展开危险原语与主线程常规传感器原语（上限 64，同时维护 ActionEffect 实测解封位图）。
        Span<ulong> stageHazardMasks = stackalloc ulong[MultiStagePlanProblem.MaxStages];
        Span<ulong> stageConfirmedMasks = stackalloc ulong[MultiStagePlanProblem.MaxStages];
        stageHazardMasks.Clear();
        stageConfirmedMasks.Clear();

        var hazardCount = 0;
        var globalConfirmedMask = 0UL;
        var resolvedBranch = graph.ResolvedBranchId;

        for (var i = 0; i < graph.PrimitiveCount && hazardCount < MultiStagePlanProblem.MaxHazards; i++)
        {
            ref readonly var prim = ref graph.Primitives[i];
            if (resolvedBranch > 0 && prim.BranchId != 0 && prim.BranchId != resolvedBranch)
                continue;
            if (prim.IsReleasedByActionEffect && input.NowSec >= prim.SafeReentryAtSec)
                continue;
            if (prim.Hazard.EndSec <= destination.SolveOriginTimeSec || prim.Hazard.DangerWeight <= 0f)
                continue;

            var bit = 1UL << hazardCount;
            destination.Hazards[hazardCount++] = prim.Hazard;

            var origStage = prim.StageIndex;
            if (origStage < ChoreographyGraph.MaxStages && origToDense[origStage] >= 0)
            {
                var d = origToDense[origStage];
                stageHazardMasks[d] |= bit;
                if (prim.IsReleasedByActionEffect)
                {
                    stageConfirmedMasks[d] |= bit;
                    globalConfirmedMask |= bit;
                }
            }
            else
            {
                // 兜底挂到首阶段，确保不被遗漏。
                stageHazardMasks[0] |= bit;
                if (prim.IsReleasedByActionEffect)
                {
                    stageConfirmedMasks[0] |= bit;
                    globalConfirmedMask |= bit;
                }
            }
        }

        var sensorCount = Math.Clamp(input.HazardCount, 0, TacticalInputSlot.MaxHazards);
        for (var i = 0; i < sensorCount && hazardCount < MultiStagePlanProblem.MaxHazards; i++)
        {
            ref readonly var h = ref input.Hazards[i];
            if (h.EndSec <= destination.SolveOriginTimeSec || h.DangerWeight <= 0f)
                continue;

            var bit = 1UL << hazardCount;
            destination.Hazards[hazardCount++] = h;
            stageHazardMasks[0] |= bit;
        }

        destination.HazardCount = hazardCount;
        destination.ActionEffectConfirmedHazardMask = globalConfirmedMask;

        // 3. 复制全局凝视禁止弧（来自主线程与剧本图）。
        var arcCount = Math.Clamp(input.ForbiddenArcCount, 0, MultiStagePlanProblem.MaxForbiddenArcs);
        if (arcCount > 0)
            Array.Copy(input.ForbiddenArcs, destination.ForbiddenArcs, arcCount);

        // 4. 构建每阶段 StageSpec 及其耦合约束、回返锚点、运动学覆写、疾跑硬窗与条件分支。
        var hasUnresolvedBranches = !graph.IsBranchResolved && BitOperations.PopCount(graph.ActiveBranchMask) >= 2;
        var globalStillness = input.StillnessWindow;

        for (var d = 0; d < denseCount; d++)
        {
            var origStage = activeStages[d];
            ref readonly var node = ref graph.Stages[origStage];

            var snapSec = ResolveStageSnapSec(in node, destination.SolveOriginTimeSec, d);
            var clearSec = float.IsFinite(node.ResolveSec) && node.ResolveSec > snapSec
                ? node.ResolveSec
                : snapSec + 0.5f;

            var flags = StageFlags.StopAtStageAnchor;
            if (stageConfirmedMasks[d] != 0UL)
                flags |= StageFlags.TrailingConfirmedByActionEffect;

            var hasSlotAnchor = false;
            var slotAnchorXZ = Vector2.Zero;
            var slotRadius = 0.50f;
            var slotWeight = DefaultSlotAnchorWeight;

            // Layer 2 8 人 CSP 槽位结果优先提供本机目标锚点。
            if (origStage < stageHasSlotResult.Length
                && origStage < stageSlotResults.Length
                && stageHasSlotResult[origStage]
                && stageSlotResults[origStage].SelfSlotIndex >= 0)
            {
                var slotRes = stageSlotResults[origStage];
                hasSlotAnchor = true;
                slotAnchorXZ = slotRes.EffectiveTargetXZ;
                if (node.SlotRuleIndex >= 0 && node.SlotRuleIndex < graph.SlotRuleCount)
                {
                    var slotCand = graph.SlotRules[node.SlotRuleIndex].GetSlot(slotRes.SelfSlotIndex);
                    slotRadius = MathF.Max(0.25f, slotCand.EffectiveCoreRadiusYalms);
                }
            }
            else if (d == 0 && input.Goal.Kind is GoalKind.PointAnchor or GoalKind.SoakDisk)
            {
                hasSlotAnchor = true;
                slotAnchorXZ = input.Goal.TargetPosition;
                slotRadius = MathF.Max(0.25f, input.Goal.MaxRangeYalms);
                slotWeight = input.Goal.UptimeWeight > 0f ? input.Goal.UptimeWeight : 2.5f;
            }

            sbyte returnAnchorDenseIdx = -1;
            KnockbackPreImage kbSpec = default;
            ForcedMarchSpec fmSpec = default;
            StillnessWindowSpec stageStillness = default;
            ForbiddenFacingArc stageArc = default;
            CrystalProtectionZone crystalZone = default;

            // 4a. 回返时空锚点与定身前锁向。
            for (var t = 0; t < graph.TemporalAnchorCount; t++)
            {
                ref readonly var anchor = ref graph.TemporalAnchors[t];
                if (selfEntityId != 0 && anchor.OwnerEntityId != 0 && anchor.OwnerEntityId != selfEntityId)
                    continue;

                if (anchor.PlacementStageIndex == origStage)
                {
                    flags |= StageFlags.HasReturnPlacement;
                    if (!hasSlotAnchor && (anchor.HasRecordedAnchor || anchor.EffectiveAnchorXZ.LengthSquared() > 1e-6f))
                    {
                        hasSlotAnchor = true;
                        slotAnchorXZ = anchor.EffectiveAnchorXZ;
                        slotRadius = MathF.Max(0.25f, anchor.ToleranceYalms);
                    }
                }

                if (anchor.ReturnStageIndex == origStage)
                {
                    flags |= StageFlags.HasReturnTrigger;
                    if (anchor.PlacementStageIndex < ChoreographyGraph.MaxStages
                        && origToDense[anchor.PlacementStageIndex] >= 0)
                    {
                        returnAnchorDenseIdx = origToDense[anchor.PlacementStageIndex];
                    }

                    if (anchor.HasGazeForbiddenArc && anchor.GazeForbiddenArc.HalfAngleRad > 1e-5f)
                    {
                        flags |= StageFlags.HasForbiddenArc;
                        stageArc = anchor.GazeForbiddenArc;
                        if (arcCount < MultiStagePlanProblem.MaxForbiddenArcs)
                            destination.ForbiddenArcs[arcCount++] = anchor.GazeForbiddenArc;
                    }
                }
            }

            // 4b. 运动学覆写（静止/热病/冻结、凝视、击退、强制移动）。
            for (var k = 0; k < graph.KinematicsOverrideCount; k++)
            {
                ref readonly var ko = ref graph.KinematicsOverrides[k];
                if (ko.Spec.StageIndex != origStage)
                    continue;
                if (selfEntityId != 0 && ko.Spec.TargetEntityId != 0 && ko.Spec.TargetEntityId != selfEntityId)
                    continue;

                switch (ko.Spec.Kind)
                {
                    case KinematicsOverrideKind.Stillness:
                    case KinematicsOverrideKind.Pyretic:
                    case KinematicsOverrideKind.DeepFreeze:
                    {
                        var mode = ko.Spec.Kind switch
                        {
                            KinematicsOverrideKind.DeepFreeze => WorldSpecialMode.Freezing,
                            KinematicsOverrideKind.Stillness => WorldSpecialMode.NoMovement,
                            _ => WorldSpecialMode.Pyretic
                        };
                        var spec = new StillnessWindowSpec
                        {
                            IsActive = true,
                            Mode = mode,
                            StartSec = ko.Spec.StartSec,
                            ScheduledEndSec = ko.Spec.EndSec,
                            StatusRemovedOrResolved = ko.Spec.StatusRemovedOrResolved
                        };
                        stageStillness = spec;
                        flags |= StageFlags.HasStillnessWindow;
                        if (!globalStillness.IsActive || spec.StartSec < globalStillness.StartSec)
                            globalStillness = spec;
                        break;
                    }
                    case KinematicsOverrideKind.GazeAway:
                    {
                        var gazeRefPos = hasSlotAnchor ? slotAnchorXZ : destination.StartPositionXZ;
                        var halfAngle = ko.Spec.GazeHalfAngleRad > 1e-4f ? ko.Spec.GazeHalfAngleRad : MathF.PI * 0.25f;
                        var gazeArc = ForbiddenFacingArc.FromGazeSource(
                            gazeRefPos,
                            ko.Spec.SourceOriginXZ,
                            halfAngle,
                            ko.Spec.StartSec,
                            ko.Spec.EndSec,
                            isReturnStun: false);
                        stageArc = gazeArc;
                        flags |= StageFlags.HasForbiddenArc;
                        if (arcCount < MultiStagePlanProblem.MaxForbiddenArcs)
                            destination.ForbiddenArcs[arcCount++] = gazeArc;
                        break;
                    }
                    case KinematicsOverrideKind.Knockback:
                    case KinematicsOverrideKind.KnockbackThenForcedMarch:
                    {
                        var koSpec = ko.Spec;
                        if (koSpec.KnockbackDistanceYalms > 0f)
                        {
                            kbSpec = koSpec.IsDirectionalKnockback
                                ? KnockbackPreImage.CreateDirectional(
                                    koSpec.KnockbackDirectionXZ,
                                    koSpec.KnockbackDistanceYalms,
                                    koSpec.StartSec,
                                    durationSec: 0.5f,
                                    canBePreventedByAntiKnockback: !koSpec.IgnoresAntiKnockback)
                                : KnockbackPreImage.CreateRadial(
                                    koSpec.SourceOriginXZ,
                                    koSpec.KnockbackDistanceYalms,
                                    koSpec.StartSec,
                                    durationSec: 0.5f,
                                    canBePreventedByAntiKnockback: !koSpec.IgnoresAntiKnockback);
                            flags |= StageFlags.HasKnockback;
                        }

                        if (koSpec.Kind == KinematicsOverrideKind.KnockbackThenForcedMarch
                            && koSpec.ForcedMarchDistanceYalms > 0f)
                        {
                            fmSpec = BuildForcedMarchSpec(in koSpec);
                            flags |= StageFlags.HasForcedMarch;
                        }
                        break;
                    }
                    case KinematicsOverrideKind.ForcedMarch:
                    {
                        var koSpec = ko.Spec;
                        if (koSpec.ForcedMarchDistanceYalms > 0f)
                        {
                            fmSpec = BuildForcedMarchSpec(in koSpec);
                            flags |= StageFlags.HasForcedMarch;
                        }
                        break;
                    }
                }
            }

            // 4c. 友方水晶保护禁区。
            for (var c = 0; c < graph.CoupledConstraintCount; c++)
            {
                ref readonly var cc = ref graph.CoupledConstraints[c];
                if (cc.StageIndex != origStage)
                    continue;
                if (cc.Kind == CoupledConstraintKind.FriendlyExclusionMinkowski)
                {
                    crystalZone = new CrystalProtectionZone
                    {
                        IsActive = true,
                        CenterXZ = cc.StaticAnchorXZ,
                        CrystalRadiusYalms = cc.ProtectedRadiusYalms,
                        PlayerAoeRadiusYalms = cc.PlayerAoeRadiusYalms
                    };
                    flags |= StageFlags.HasAllyCrystalZone;
                    break;
                }
            }

            // 4d. 硬性疾跑窗口声明。
            for (var sw = 0; sw < graph.SprintWindowCount; sw++)
            {
                ref readonly var sWin = ref graph.SprintWindows[sw];
                if (sWin.StageIndex == origStage
                    && (sWin.IsMandatory || sWin.Priority == SprintDirectivePriority.MandatoryHard))
                {
                    flags |= StageFlags.RequiresSprintHard;
                    break;
                }
            }

            // 4e. 未揭晓条件分支（若存在双分支，推导两个备选锚点以激活 Minimax 折中点）。
            var branchAltA = Vector2.Zero;
            var branchAltB = Vector2.Zero;
            if (hasUnresolvedBranches && TryDeriveBranchAnchors(graph, origStage, destination.Arena, out branchAltA, out branchAltB))
                flags |= StageFlags.HasConditionalBranch;

            destination.Stages[d] = new StageSpec
            {
                StageIndex = (byte)d,
                StageId = (uint)(origStage + 1),
                SnapSec = snapSec,
                ClearSec = clearSec,
                ActiveHazardMask = stageHazardMasks[d],
                ActionEffectConfirmedMask = stageConfirmedMasks[d],
                HasSlotAnchor = hasSlotAnchor,
                SlotAnchorXZ = slotAnchorXZ,
                SlotAnchorRadiusYalms = slotRadius,
                SlotAnchorWeight = slotWeight,
                StageGoal = d == 0 ? input.Goal : GoalSpec.None(destination.SolverConfig.SoftMarginYalms),
                ReturnAnchorStageIndex = returnAnchorDenseIdx,
                Knockback = kbSpec,
                ForcedMarch = fmSpec,
                StillnessWindow = stageStillness,
                ForbiddenArc = stageArc,
                AllyCrystalZone = crystalZone,
                BranchAltAnchorA = branchAltA,
                BranchAltAnchorB = branchAltB,
                Flags = flags,
                MinDwellSec = MathF.Max(0.35f, destination.SolverConfig.TerminalDwellSec * 0.5f)
            };
        }

        destination.StageCount = denseCount;
        destination.ForbiddenArcCount = arcCount;
        destination.GlobalStillnessWindow = globalStillness;

        // 5. 桥接动态连线距离带约束（CoupledBandConstraint -> CoupledTetherSpec）。
        PopulateTethers(input, graph, destination, selfEntityId);

        return true;
    }

    /// <summary>
    /// 一步完成 Layer 2 8 人 CSP 求解 + 桥接填充至 <paramref name="destination"/>，并可选导出首阶段 8 人槽位分配快照（0 B 堆分配）。
    /// </summary>
    public static bool PopulateProblemWithSlotSolver(
        TacticalInputSlot input,
        ChoreographyGraph? graph,
        CombinatorialSlotSolver? slotSolver,
        StrategyProfile? strategy,
        ReadOnlySpan<SlotMemberState> members,
        MultiStagePlanProblem destination,
        Span<TacticalSlotAssignment> outPrimaryAssignments,
        out int outPrimaryAssignmentCount,
        in SprintReservationState reservation = default,
        ulong selfEntityId = 0UL)
    {
        outPrimaryAssignmentCount = 0;
        if (graph is null || graph.ActiveStageCount <= 0)
            return PopulateProblem(input, graph, default, default, destination, in reservation, selfEntityId);

        Span<SlotSolveResult> stageResults = stackalloc SlotSolveResult[ChoreographyGraph.MaxStages];
        Span<bool> stageHasResult = stackalloc bool[ChoreographyGraph.MaxStages];
        stageHasResult.Clear();

        if (slotSolver is not null && strategy is not null && members.Length > 0)
        {
            var exitMargin = input.LatencyBudget.ComputeExitMarginSec(willStopAtGoal: true);
            var coupledSpan = graph.CoupledConstraints.AsSpan(0, graph.CoupledConstraintCount);

            for (var s = 0; s < ChoreographyGraph.MaxStages; s++)
            {
                ref readonly var node = ref graph.Stages[s];
                if (!node.IsActive || !node.HasSlotRule || node.SlotRuleIndex < 0 || node.SlotRuleIndex >= graph.SlotRuleCount)
                    continue;

                ref readonly var rule = ref graph.SlotRules[node.SlotRuleIndex];
                var res = slotSolver.Solve(in rule, strategy, members, input.NowSec, exitMargin, coupledSpan);
                stageResults[s] = res;
                stageHasResult[s] = res.AssignmentCount > 0;

                if (outPrimaryAssignmentCount == 0 && res.AssignmentCount > 0 && !outPrimaryAssignments.IsEmpty)
                    outPrimaryAssignmentCount = res.CopyAssignmentsTo(outPrimaryAssignments);
            }
        }

        return PopulateProblem(input, graph, stageResults, stageHasResult, destination, in reservation, selfEntityId);
    }

    private static void CopyCommonInputFields(
        TacticalInputSlot input,
        MultiStagePlanProblem destination,
        in SprintReservationState reservation)
    {
        destination.Epoch = input.Epoch;
        destination.Generation = input.Generation;
        destination.InputSampledAtMs = input.InputSampledAtMs;
        destination.NowSec = input.NowSec;
        destination.SolveOriginTimeSec = input.HasExplicitSolveOrigin ? input.SolveOriginTimeSec : input.NowSec;
        destination.StartPositionXZ = input.HasExplicitSolveOrigin ? input.ExtrapolatedSelfXZ : input.SelfPositionXZ;
        destination.StartVelocityXZ = input.SelfVelocityXZ;
        destination.StartFacingRad = input.SelfFacingRad;

        var rawSpeed = input.MoveSpeedYalmsPerSec > 0.1f ? input.MoveSpeedYalmsPerSec : 6.0f;
        var cfgNormal = input.SolverConfig.DefaultPlayerSpeedYalmsPerSec > 0.1f ? input.SolverConfig.DefaultPlayerSpeedYalmsPerSec : 6.0f;
        var cfgSprint = input.SolverConfig.SprintSpeedYalmsPerSec > cfgNormal ? input.SolverConfig.SprintSpeedYalmsPerSec : 7.8f;
        destination.NormalMoveSpeedYalmsPerSec = input.SprintBuffRemainingSec > 0.05f ? cfgNormal : MathF.Min(rawSpeed, cfgNormal);
        destination.SprintMoveSpeedYalmsPerSec = MathF.Max(cfgSprint, rawSpeed);

        destination.IsCasting = input.IsCasting;
        destination.RemainingCastSec = input.RemainingCastSec;
        destination.SlidecastWindowActive = input.SlidecastWindowActive;
        destination.GcdRemainingSec = input.GcdRemainingSec;
        destination.AnimationLockRemainingSec = input.AnimationLockRemainingSec;
        destination.SprintCooldownRemainingSec = input.SprintCooldownRemainingSec;
        destination.SprintBuffRemainingSec = input.SprintBuffRemainingSec;
        destination.SprintDurationSec = 10.0f;
        destination.SprintReservedByTimeline = input.SprintReservedByTimeline;
        destination.NextMandatorySprintInSec = input.SprintReservedByTimeline ? 30.0f : float.PositiveInfinity;
        destination.HasObservedAntiKnockbackImmunity = input.HasObservedAntiKnockbackImmunity;
        destination.AntiKnockbackImmunityRemainingSec = input.AntiKnockbackImmunityRemainingSec;

        destination.Arena = input.ArenaSummary.Arena;
        destination.LatencyBudget = input.LatencyBudget.MeasuredRttP95Ms > 0f || input.LatencyBudget.HasRttSample
            ? input.LatencyBudget
            : LatencyBudgetModel.Default;
        destination.SolverConfig = input.SolverConfig.DefaultPlayerSpeedYalmsPerSec > 0.1f ? input.SolverConfig : SolverConfig.Default;
        destination.DefaultGoal = input.Goal;
        destination.GlobalStillnessWindow = input.StillnessWindow;

        ApplySprintReservation(destination, in reservation);
    }

    private static void ApplySprintReservation(MultiStagePlanProblem destination, in SprintReservationState reservation)
    {
        if (reservation.IsReservedForUpcomingMechanic)
        {
            destination.SprintReservedByTimeline = true;
            destination.NextMandatorySprintInSec = reservation.NextMandatoryWindowInMs is { } ms && ms >= 0
                ? ms * 0.001f
                : 30.0f;
        }

        if (reservation.IsDegradePlanRequired)
            destination.IsDegradePlanRequired = true;
    }

    private static void PopulateTethers(
        TacticalInputSlot input,
        ChoreographyGraph graph,
        MultiStagePlanProblem destination,
        ulong selfEntityId)
    {
        var tetherCount = 0;
        for (var i = 0; i < graph.CoupledConstraintCount && tetherCount < MultiStagePlanProblem.MaxTethers; i++)
        {
            ref readonly var c = ref graph.CoupledConstraints[i];
            if (c.Kind is not (CoupledConstraintKind.DistanceBand
                or CoupledConstraintKind.MinDistanceOnly
                or CoupledConstraintKind.MaxDistanceOnly))
            {
                continue;
            }

            if (c.ResolveAtSec <= destination.SolveOriginTimeSec)
                continue;

            ulong partnerId;
            if (selfEntityId != 0 && c.EntityAId != 0 && c.EntityBId != 0)
            {
                if (c.EntityAId == selfEntityId)
                    partnerId = c.EntityBId;
                else if (c.EntityBId == selfEntityId)
                    partnerId = c.EntityAId;
                else
                    continue;
            }
            else
            {
                partnerId = c.EntityBId != 0 ? c.EntityBId : c.EntityAId;
            }

            var partnerPos = c.StaticAnchorXZ;
            var partnerVel = Vector2.Zero;
            if (partnerId != 0 && TryFindAllyPose(input, partnerId, out var pose))
            {
                partnerPos = pose.PositionXZ;
                partnerVel = pose.VelocityXZ;
            }

            var minDist = c.Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MinDistanceOnly
                ? MathF.Max(0f, c.MinDistanceYalms)
                : 0f;
            var maxDist = c.Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MaxDistanceOnly
                && c.MaxDistanceYalms > 0f
                ? c.MaxDistanceYalms
                : float.PositiveInfinity;

            destination.Tethers[tetherCount++] = new CoupledTetherSpec
            {
                TetherId = c.RuleId != 0 ? c.RuleId : (uint)(i + 1),
                PartnerEntityId = partnerId,
                PartnerStartXZ = partnerPos,
                PartnerVelocityXZ = partnerVel,
                RefTimeSec = input.NowSec,
                StartSec = c.ActivateAtSec,
                EndSec = c.ResolveAtSec,
                MinDistanceYalms = minDist,
                MaxDistanceYalms = maxDist,
                JitterMarginYalms = CoupledTetherSpec.DefaultJitterMarginYalms,
                UseExactBounds = false
            };
        }

        destination.TetherCount = tetherCount;
    }

    private static bool TryFindAllyPose(TacticalInputSlot input, ulong entityId, out TacticalAllyPose pose)
    {
        var count = Math.Clamp(input.AllyCount, 0, TacticalInputSlot.MaxAllies);
        for (var i = 0; i < count; i++)
        {
            if (input.Allies[i].EntityId == entityId)
            {
                pose = input.Allies[i];
                return true;
            }
        }

        pose = default;
        return false;
    }

    private static float ResolveStageSnapSec(in ChoreographyStageNode node, float originSec, int denseIndex)
    {
        var fallback = originSec + MinStageHorizonSec + (denseIndex * 1.5f);
        if (float.IsFinite(node.ResolveSec) && node.ResolveSec > originSec)
            return MathF.Max(originSec + 0.25f, node.ResolveSec);
        if (float.IsFinite(node.StartSec) && node.StartSec > originSec)
            return MathF.Max(originSec + 0.25f, node.StartSec);
        return fallback;
    }

    private static ForcedMarchSpec BuildForcedMarchSpec(in KinematicsOverrideSpec spec)
    {
        var offset = SyncRealtimeGuard.WrapAngleRad(spec.ForcedMarchAngleOffsetRad);
        var kind = MathF.Abs(offset) < 0.35f
            ? ForcedMarchDirectionKind.Forward
            : MathF.Abs(MathF.Abs(offset) - MathF.PI) < 0.35f
                ? ForcedMarchDirectionKind.Backward
                : offset > 0f
                    ? ForcedMarchDirectionKind.Right
                    : ForcedMarchDirectionKind.Left;

        return new ForcedMarchSpec
        {
            IsActive = true,
            DirectionKind = kind,
            DistanceYalms = spec.ForcedMarchDistanceYalms,
            TriggerSec = spec.StartSec,
            DurationSec = spec.ForcedMarchDurationSec > 0.05f ? spec.ForcedMarchDurationSec : 3.0f
        };
    }

    private static bool TryDeriveBranchAnchors(
        ChoreographyGraph graph,
        byte stageIndex,
        in ArenaBounds arena,
        out Vector2 altA,
        out Vector2 altB)
    {
        altA = Vector2.Zero;
        altB = Vector2.Zero;
        var hasA = false;
        var hasB = false;

        var center = arena.IsUnbounded ? Vector2.Zero : arena.Center;
        for (var i = 0; i < graph.PrimitiveCount && (!hasA || !hasB); i++)
        {
            ref readonly var prim = ref graph.Primitives[i];
            if (prim.StageIndex != stageIndex || prim.BranchId == 0)
                continue;

            // 用各分支危险区的反向偏移推导备选安全侧。
            var delta = center - prim.Hazard.Origin;
            var dir = delta.LengthSquared() > 1e-4f
                ? Vector2.Normalize(delta)
                : HazardPrimitive.DirectionFromFacing(prim.Hazard.FacingRadians + MathF.PI);
            var safeHint = center + (dir * 5.0f);
            if (!arena.IsUnbounded)
                safeHint = arena.ClampInside(safeHint, applyPlayerInset: true);

            if (prim.BranchId == 1 && !hasA)
            {
                altA = safeHint;
                hasA = true;
            }
            else if (prim.BranchId == 2 && !hasB)
            {
                altB = safeHint;
                hasB = true;
            }
        }

        return hasA && hasB;
    }
}
