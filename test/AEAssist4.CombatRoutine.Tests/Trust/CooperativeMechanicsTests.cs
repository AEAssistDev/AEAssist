using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 高难队友协同引擎（Intent + Ownership + SRD、双模态切换、分散防撞、分摊死区、踩塔锁、击退解析逆像与免疫门控）行为测试。
/// </summary>
public sealed class CooperativeMechanicsTests
{
    private const ulong MtId = 1001;
    private const ulong SelfId = 1002;
    private const ulong Ally2Id = 1003;

    [Fact]
    public void TankBaitedConeMovingAwayStaysTrustOwnerWithZeroMovement()
    {
        var tracker = new AllyKinematicsTracker(0.4f);
        var resolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var profile = PartyModeProfile.HumanPartyPreset;
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));

        // 玩家在正南 (0, 6) 读条；Boss 在 (0, 0)；MT 正在顺时针绕 Boss 往东撤离（初始位置仍使扇形覆盖玩家）。
        var selfPos = new Vector2(0f, 6f);
        var bossOrigin = Vector2.Zero;

        // 连续 4 帧（0.0s -> 0.3s）喂入 MT 绕 Boss 东移轨迹（速率 ~6y/s）。
        for (var step = 0; step < 4; step++)
        {
            var t = step * 0.1f;
            var angle = 0.0f + (step * 0.15f); // 朝 +X 旋转
            var mtPos = new Vector2(MathF.Sin(angle) * 4f, MathF.Cos(angle) * 4f);
            ReadOnlySpan<AllySnapshot> frameAllies =
            [
                new AllySnapshot { EntityId = MtId, Position = mtPos, Role = JobRole.Tank }
            ];
            tracker.Update(frameAllies, bossOrigin, t);
        }

        // t=0.3s 时 MT 位于角度 0.45 rad，半角 0.55 rad 的扇形仍覆盖正南玩家（0 rad），
        // 但按当前角速度外推到 t_act=4.0s 时早已完全转离玩家！
        var cleave = HazardPrimitive.CreateCone(
            bossOrigin,
            facingRadians: 0.45f,
            radiusYalms: 15f,
            halfAngleRadians: 0.55f,
            startSec: 4.0f,
            endSec: 4.5f,
            certainty: HazardCertainty.AllyOwnedDynamic,
            ownerEntityId: MtId,
            id: 501);

        ReadOnlySpan<HazardPrimitive> raw = [cleave];
        Span<HazardPrimitive> resolved = stackalloc HazardPrimitive[8];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[8];

        var coop = resolver.Resolve(raw, tracker, in profile, selfPos, 6.0f, nowSec: 0.3f, 0.25f, resolved, visuals);

        Assert.Equal(0, coop.ResolvedHazardCount);
        Assert.Equal(1, coop.VisualCount);
        Assert.Equal(CooperativeHazardState.TrustOwner, visuals[0].State);
        Assert.True(visuals[0].ClearingRateYalmsPerSec > 0.5f, $"Expected positive clearing rate, got {visuals[0].ClearingRateYalmsPerSec:F2}");
        Assert.True(visuals[0].PredictedClear);

        // 喂给求解器：零多余位移、零打断读条！
        var player = new SolverPlayerState { Position = selfPos, MoveSpeedYalmsPerSec = 6.0f, IsCasting = true, RemainingCastSec = 1.5f };
        var solveRes = solver.Solve(ws, in domain, resolved[..coop.ResolvedHazardCount], GoalSpec.None(), in player, 0.3f, SolverConfig.Default);
        Assert.Equal(SolveTier.L0Stay, solveRes.Tier);
        Assert.False(solveRes.NeedsMove);
        Assert.False(solveRes.MustInterruptCast);
    }

    [Fact]
    public void TankBaitedConeAfkTransitionsTrustToAlertPrepareToFallbackWithHysteresis()
    {
        var tracker = new AllyKinematicsTracker(0.4f);
        var resolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var profile = PartyModeProfile.HumanPartyPreset;
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));

        var bossOrigin = Vector2.Zero;
        var selfPos = new Vector2(0f, 6f);
        var mtPos = new Vector2(0f, 4f); // MT 发呆原地不动

        // 扇形正对 +Z，半角 0.5 rad；玩家在 (0, 6)，贴射线切出距离 d_exit = 6 * sin(0.5) + 0.25 ≈ 3.13y。
        // T_escape = 3.13 / 6.0 + 0.45 ≈ 0.97s -> t_act = 5.0s 时 t_SRD ≈ 4.03s，AlertPrepare 窗口 ≈ [3.03s, 4.03s]。
        var cleave = HazardPrimitive.CreateCone(
            bossOrigin,
            facingRadians: 0f,
            radiusYalms: 15f,
            halfAngleRadians: 0.5f,
            startSec: 5.0f,
            endSec: 5.5f,
            certainty: HazardCertainty.AllyOwnedDynamic,
            ownerEntityId: MtId,
            id: 502);

        ReadOnlySpan<AllySnapshot> mtStatic = [new AllySnapshot { EntityId = MtId, Position = mtPos, Role = JobRole.Tank }];
        ReadOnlySpan<HazardPrimitive> raw = [cleave];
        Span<HazardPrimitive> resolved = stackalloc HazardPrimitive[8];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[8];

        // 阶段 1：t = 1.0s（远早于 t_SRD - 1.0s）-> TrustOwner，豁免禁区。
        tracker.Update(mtStatic, bossOrigin, 0.7f);
        tracker.Update(mtStatic, bossOrigin, 1.0f);
        var r1 = resolver.Resolve(raw, tracker, in profile, selfPos, 6.0f, nowSec: 1.0f, 0.25f, resolved, visuals);
        Assert.Equal(CooperativeHazardState.TrustOwner, visuals[0].State);
        Assert.Equal(0, r1.ResolvedHazardCount);

        // 阶段 2：t = 3.4s（落入 [t_SRD - 1.0s, t_SRD]）-> AlertPrepare，不升级硬禁区，给出横向滑步逃离方向！
        tracker.Update(mtStatic, bossOrigin, 3.1f);
        tracker.Update(mtStatic, bossOrigin, 3.4f);
        var r2 = resolver.Resolve(raw, tracker, in profile, selfPos, 6.0f, nowSec: 3.4f, 0.25f, resolved, visuals);
        Assert.Equal(CooperativeHazardState.AlertPrepare, visuals[0].State);
        Assert.Equal(0, r2.ResolvedHazardCount);
        Assert.True(r2.AnyAlertPrepare);
        Assert.True(MathF.Abs(r2.PreferredSlidecastDir.X) > 0.7f, $"Expected lateral slidecast dir out of cone, got {r2.PreferredSlidecastDir}");

        // 阶段 3：t = 4.15s（>= t_SRD）-> FallbackEvade，升级为 DeterministicStatic 硬禁区，求解器贴射线切出！
        tracker.Update(mtStatic, bossOrigin, 3.85f);
        tracker.Update(mtStatic, bossOrigin, 4.15f);
        var r3 = resolver.Resolve(raw, tracker, in profile, selfPos, 6.0f, nowSec: 4.15f, 0.25f, resolved, visuals);
        Assert.Equal(CooperativeHazardState.FallbackEvade, visuals[0].State);
        Assert.Equal(1, r3.ResolvedHazardCount);
        Assert.Equal(HazardCertainty.DeterministicStatic, resolved[0].Certainty);

        var player = SolverPlayerState.Standing(selfPos);
        var solveRes = solver.Solve(ws, in domain, resolved[..r3.ResolvedHazardCount], GoalSpec.None(), in player, 4.15f, SolverConfig.Default);
        Assert.True(solveRes.NeedsMove);
        Assert.True(cleave.SignedDistance(solveRes.TargetPoint) >= 0.24f);

        // 阶段 4：t = 4.35s（刚撤出扇形边界，但在 0.4s 迟滞锁 [4.15, 4.55] 内）-> 仍锁在 FallbackEvade 防止抖回！
        var r4 = resolver.Resolve(raw, tracker, in profile, solveRes.TargetPoint, 6.0f, nowSec: 4.35f, 0.25f, resolved, visuals);
        Assert.Equal(CooperativeHazardState.FallbackEvade, visuals[0].State);
        Assert.Equal(1, r4.ResolvedHazardCount);
    }

    [Fact]
    public void ReverseApproachTriggersFallbackEarlierThanStationaryOwner()
    {
        var trackerStationary = new AllyKinematicsTracker(0.4f);
        var trackerRushing = new AllyKinematicsTracker(0.4f);
        var resolverStationary = new CooperativeHazardResolver();
        var resolverRushing = new CooperativeHazardResolver();
        var profile = PartyModeProfile.HumanPartyPreset;

        // 玩家在 (0, 6)；分散圈以队友为圆心，半径 5y，结算在 t = 3.2s。
        var selfPos = new Vector2(0f, 6f);
        var bossOrigin = Vector2.Zero;

        // 静止队友在 (0, 3.5)：d_exit = 2.75y, v_eff = 6.0 -> T_escape = 0.908s -> t_SRD = 2.29s。
        ReadOnlySpan<AllySnapshot> stationary = [new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(0f, 3.5f), Role = JobRole.MeleeDps }];
        trackerStationary.Update(stationary, bossOrigin, 1.5f);
        trackerStationary.Update(stationary, bossOrigin, 1.8f);

        // 反冲队友以 5y/s 正朝玩家（+Z）冲来，t=1.8s 到达 (0, 3.5)：r_clear ≈ -5y/s -> v_eff = max(1.5, 6-5) = 1.5y/s -> T_escape ≈ 2.28s -> t_SRD ≈ 0.92s！
        trackerRushing.Update([new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(0f, 2.0f), Role = JobRole.MeleeDps }], bossOrigin, 1.5f);
        trackerRushing.Update([new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(0f, 3.5f), Role = JobRole.MeleeDps }], bossOrigin, 1.8f);

        var spread = HazardPrimitive.CreateCircle(
            new Vector2(0f, 3.5f),
            5.0f,
            startSec: 3.2f,
            endSec: 3.6f,
            certainty: HazardCertainty.AllyOwnedDynamic,
            ownerEntityId: Ally2Id,
            id: 503);

        ReadOnlySpan<HazardPrimitive> raw = [spread];
        Span<HazardPrimitive> resA = stackalloc HazardPrimitive[4];
        Span<HazardPrimitive> resB = stackalloc HazardPrimitive[4];
        Span<CooperativeHazardVisual> visA = stackalloc CooperativeHazardVisual[4];
        Span<CooperativeHazardVisual> visB = stackalloc CooperativeHazardVisual[4];

        _ = resolverStationary.Resolve(raw, trackerStationary, in profile, selfPos, 6.0f, nowSec: 1.8f, 0.25f, resA, visA);
        var rushOut = resolverRushing.Resolve(raw, trackerRushing, in profile, selfPos, 6.0f, nowSec: 1.8f, 0.25f, resB, visB);

        Assert.NotEqual(CooperativeHazardState.FallbackEvade, visA[0].State);
        Assert.True(visB[0].ClearingRateYalmsPerSec < -3.0f);
        Assert.Equal(CooperativeHazardState.FallbackEvade, visB[0].State);
        Assert.True(rushOut.AnyFallbackEvade);
        Assert.True(visB[0].EscapeTimeSec > visA[0].EscapeTimeSec + 0.5f);
    }

    [Fact]
    public void UnavoidableByWalkingSuppressesFutileHardInterruptEscalation()
    {
        var tracker = new AllyKinematicsTracker(0.4f);
        var resolver = new CooperativeHazardResolver();
        var profile = PartyModeProfile.HumanPartyPreset;

        // 玩家位于半径 12y 巨型点名圆心，距离结算仅剩 0.8s，步行逃出至少需 12.25/6 + 0.45 = 2.49s（物理不可步行逃脱）。
        var huge = HazardPrimitive.CreateCircle(
            Vector2.Zero,
            12.0f,
            startSec: 1.8f,
            endSec: 2.2f,
            certainty: HazardCertainty.AllyOwnedDynamic,
            ownerEntityId: MtId,
            id: 504);

        ReadOnlySpan<HazardPrimitive> raw = [huge];
        Span<HazardPrimitive> resolved = stackalloc HazardPrimitive[4];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[4];

        var output = resolver.Resolve(raw, tracker, in profile, Vector2.Zero, 6.0f, nowSec: 1.0f, 0.25f, resolved, visuals);

        Assert.True(output.AnyUnavoidableByWalking);
        Assert.True(visuals[0].UnavoidableByWalking);
        Assert.False(output.AnyFallbackEvade);
        Assert.Equal(0, output.ResolvedHazardCount);
    }

    [Fact]
    public void PartyModeProfileAutomaticallySwitchesBetweenNpcTrustAndHumanParty()
    {
        var npcAlly = new AllySnapshot { EntityId = 1, Role = JobRole.Tank, IsNpcBuddy = true };
        var humanAlly = new AllySnapshot { EntityId = 2, Role = JobRole.Tank, IsNpcBuddy = false };

        var trustMode = PartyModeProfile.Resolve(isHighEndDuty: false, [npcAlly]);
        var highEndWithNpc = PartyModeProfile.Resolve(isHighEndDuty: true, [npcAlly]);
        var humanNormal = PartyModeProfile.Resolve(isHighEndDuty: false, [humanAlly]);

        Assert.Equal(PartyPlayMode.NpcTrustMode, trustMode.Mode);
        Assert.True(trustMode.EnableNpcOracleGoal);
        Assert.True(trustMode.NpcOracleWeight > 0f);

        Assert.Equal(PartyPlayMode.HumanPartyMode, highEndWithNpc.Mode);
        Assert.False(highEndWithNpc.EnableNpcOracleGoal);
        Assert.Equal(0f, highEndWithNpc.NpcOracleWeight);

        Assert.Equal(PartyPlayMode.HumanPartyMode, humanNormal.Mode);
        Assert.False(humanNormal.EnableNpcOracleGoal);

        // HumanPartyMode 必须强制剥离 NpcOracleGoal，而 NpcTrustMode 保留软势场。
        var oracleGoal = GoalSpec.CreateNpcOracleGoal(new Vector2(5f, 5f));
        Assert.Equal(GoalKind.NpcOracleGoal, trustMode.GateGoal(in oracleGoal).Kind);
        Assert.Equal(GoalKind.None, highEndWithNpc.GateGoal(in oracleGoal).Kind);
    }

    [Fact]
    public void RoleAnchorPriorityPreventsSymmetryDeadlockForBothRankedAndEqualPairs()
    {
        // 1. 读条法系 vs 远敏：法系获锚点权，远敏让位。
        var caster = new AllySnapshot { EntityId = SelfId, Position = new Vector2(0f, 0f), Role = JobRole.MagicDps, IsCasting = true };
        var ranged = new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(1.0f, 0f), Role = JobRole.RangedDps, IsCasting = false };

        var casterRes = RoleAnchorPriority.ResolvePair(in caster, in ranged, requiredSeparationYalms: 5.0f, Vector2.Zero);
        var rangedRes = RoleAnchorPriority.ResolvePair(in ranged, in caster, requiredSeparationYalms: 5.0f, Vector2.Zero);

        Assert.True(casterRes.SelfIsAnchor);
        Assert.False(casterRes.NeedsYield);
        Assert.False(rangedRes.SelfIsAnchor);
        Assert.True(rangedRes.NeedsYield);
        Assert.True(Vector2.Distance(casterRes.RecommendedPosition, rangedRes.RecommendedPosition) >= 5.2f);

        // 2. 同级同点重合（极端对称撞车场景）：Voronoi 半平面严格分向相反两侧！
        var meleeA = new AllySnapshot { EntityId = 2001, Position = new Vector2(3f, 0f), Role = JobRole.MeleeDps };
        var meleeB = new AllySnapshot { EntityId = 2002, Position = new Vector2(3f, 0f), Role = JobRole.MeleeDps };

        var resA = RoleAnchorPriority.ResolvePair(in meleeA, in meleeB, requiredSeparationYalms: 6.0f, Vector2.Zero);
        var resB = RoleAnchorPriority.ResolvePair(in meleeB, in meleeA, requiredSeparationYalms: 6.0f, Vector2.Zero);

        Assert.True(resA.UsedVoronoiSplit);
        Assert.True(resB.UsedVoronoiSplit);
        Assert.True(Vector2.Dot(resA.SafeHalfPlaneNormal, resB.SafeHalfPlaneNormal) < -0.99f);
        Assert.True(Vector2.Distance(resA.RecommendedPosition, resB.RecommendedPosition) >= 6.2f);
    }

    [Fact]
    public void StackAnchorGoalDeadbandEliminatesJitterMovementInsideEffectiveRadius()
    {
        var anchor = new Vector2(0f, 4f);
        var selfPos = new Vector2(0f, 0.5f); // 距锚点 3.5y；分摊半径 5.0y 扣除 0.8y 死区 = 4.2y -> 已在死区内！
        ReadOnlySpan<Vector2> group = [selfPos, new Vector2(0.5f, 4.4f), new Vector2(-0.6f, 3.8f)];

        // 点名携带者在锚点附近小幅抖动。
        var decision1 = StackAnchorGoal.Evaluate(selfPos, stackRadiusYalms: 5.0f, group, designatedAnchor: anchor, markerCarrierPosition: new Vector2(0.6f, 4.3f));
        var decision2 = StackAnchorGoal.Evaluate(selfPos, stackRadiusYalms: 5.0f, group, designatedAnchor: anchor, markerCarrierPosition: new Vector2(-0.5f, 3.7f));

        Assert.True(decision1.IsInsideDeadband);
        Assert.True(decision2.IsInsideDeadband);
        Assert.Equal(4.2f, decision1.EffectiveDeadbandRadiusYalms, precision: 2);
        Assert.True(decision1.Goal.IsSatisfiedAt(selfPos));
        Assert.True(decision2.Goal.IsSatisfiedAt(selfPos));

        // 传入求解器：零多余位移，彻底消除读条打断循环。
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var player = new SolverPlayerState { Position = selfPos, MoveSpeedYalmsPerSec = 6.0f, IsCasting = true, RemainingCastSec = 1.8f };
        var solveRes = solver.Solve(ws, in domain, ReadOnlySpan<HazardPrimitive>.Empty, decision1.Goal, in player, 0f, SolverConfig.Default);
        Assert.Equal(SolveTier.L0Stay, solveRes.Tier);
        Assert.False(solveRes.NeedsMove);
    }

    [Fact]
    public void TowerOccupancyTrackerLocksStationaryOccupantAfterDwellAndBackfillsRemainingTower()
    {
        var kinematics = new AllyKinematicsTracker(0.4f);
        var tracker = new TowerOccupancyTracker();

        ReadOnlySpan<TowerSpec> towers =
        [
            new TowerSpec { TowerId = 1, Center = new Vector2(-6f, 0f), RadiusYalms = 2.0f, RequiredCount = 1 },
            new TowerSpec { TowerId = 2, Center = new Vector2(6f, 0f), RadiusYalms = 2.0f, RequiredCount = 1 }
        ];

        ReadOnlySpan<TowerRoleSlot> slots = [TowerRoleSlot.Mt, TowerRoleSlot.D4];

        // 1. 初始时刻：无人锁定，静态优先级 MT(SelfId) -> 1 号塔，D4(Ally2Id) -> 2 号塔。
        ReadOnlySpan<AllySnapshot> membersT0 =
        [
            new AllySnapshot { EntityId = SelfId, Position = new Vector2(0f, 0f), Role = JobRole.Tank },
            new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(-6f, 0f), Role = JobRole.MagicDps }
        ];
        kinematics.Update(membersT0, Vector2.Zero, 0.0f);
        var a0 = tracker.UpdateAndAssign(towers, membersT0, slots, kinematics, SelfId, nowSec: 0.0f);
        Assert.True(a0.HasAssignment);
        Assert.Equal(1u, a0.AssignedTowerId);

        // 2. D4 在 1 号塔内静止停留 0.5s (> 0.4s 且速度 < 0.5y/s) -> 锁定 1 号塔，MT 自动补位 2 号塔！
        kinematics.Update(membersT0, Vector2.Zero, 0.25f);
        _ = tracker.UpdateAndAssign(towers, membersT0, slots, kinematics, SelfId, nowSec: 0.25f);
        kinematics.Update(membersT0, Vector2.Zero, 0.50f);
        var a1 = tracker.UpdateAndAssign(towers, membersT0, slots, kinematics, SelfId, nowSec: 0.50f);

        Assert.True(tracker.IsLockedBy(1u, Ally2Id, nowSec: 0.50f));
        Assert.True(a1.HasAssignment);
        Assert.Equal(2u, a1.AssignedTowerId);

        // 3. 若 D4 仅高速跑过 1 号塔（速度 6y/s > 0.5y/s），不会触发占用锁。
        var freshKin = new AllyKinematicsTracker(0.4f);
        var freshTowers = new TowerOccupancyTracker();
        freshKin.Update([new AllySnapshot { EntityId = SelfId, Position = Vector2.Zero }, new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(-7.8f, 0f) }], Vector2.Zero, 0.0f);
        _ = freshTowers.UpdateAndAssign(towers, [new AllySnapshot { EntityId = SelfId, Position = Vector2.Zero }, new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(-7.8f, 0f) }], slots, freshKin, SelfId, 0.0f);
        freshKin.Update([new AllySnapshot { EntityId = SelfId, Position = Vector2.Zero }, new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(-4.8f, 0f) }], Vector2.Zero, 0.5f);
        var aFast = freshTowers.UpdateAndAssign(towers, [new AllySnapshot { EntityId = SelfId, Position = Vector2.Zero }, new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(-4.8f, 0f) }], slots, freshKin, SelfId, 0.5f);

        Assert.False(freshTowers.IsLockedBy(1u, Ally2Id, nowSec: 0.5f));
        Assert.Equal(1u, aFast.AssignedTowerId);
    }

    [Fact]
    public void KnockbackPreImageComputesExactClosedFormBoundsAndGatesStrictlyOnObservedImmunityBuff()
    {
        var arena = ArenaBounds.CreateCircle(Vector2.Zero, radiusYalms: 20f, playerEdgeInsetYalms: 0.5f);
        // 中心 12y 径向击退：精确合法起跳半径 = 20.0 - 0.5 - 12.0 = 7.5y！
        var kb = KnockbackPreImage.CreateRadial(Vector2.Zero, distanceYalms: 12f, impactSec: 3.0f);

        Assert.Equal(0.5f, kb.SignedDistanceToSafePreImage(new Vector2(7.0f, 0f), in arena), precision: 3);
        Assert.Equal(-0.5f, kb.SignedDistanceToSafePreImage(new Vector2(8.0f, 0f), in arena), precision: 3);

        var projected = kb.ProjectToSafeLaunchPoint(new Vector2(12.0f, 0f), in arena, safetyMarginYalms: 0.25f);
        Assert.Equal(7.25f, projected.Length(), precision: 2);
        Assert.True(arena.ContainsPlayer(kb.ComputeLandingPoint(projected)));

        // 严格防击退免疫门控：仅声明计划开启但未观测到 Buff -> 不得豁免！
        Assert.False(kb.IsExemptByImmunity(hasObservedImmunityBuff: false, observedImmunityRemainingSec: 0f, nowSec: 1.0f, acrCommittedNotYetApplied: true));
        // Buff 剩余时长不足以覆盖结算时刻（剩 1.5s < 2.0s）-> 不得豁免！
        Assert.False(kb.IsExemptByImmunity(hasObservedImmunityBuff: true, observedImmunityRemainingSec: 1.5f, nowSec: 1.0f));
        // 观测到沉稳咏唱（StatusId 160）且剩余 4.0s >= 2.0s -> 彻底豁免！
        ReadOnlySpan<uint> statuses = [KnockbackPreImage.SurecastStatusId];
        ReadOnlySpan<float> remaining = [4.0f];
        Assert.True(kb.IsExemptByObservedStatuses(statuses, remaining, nowSec: 1.0f));

        // 接入混合求解器联立验证：无免疫时必须跑进 7.25y 逆像安全圆内并请求防击退；有免疫 Buff 时原地站桩！
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var domain = WalkableDomain.FromArena(arena);
        ReadOnlySpan<HazardPrimitive> hazards = [kb.ToHazardPrimitive(in arena, id: 701)];

        var noBuffPlayer = SolverPlayerState.Standing(new Vector2(11.0f, 0f));
        var noBuffRes = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in noBuffPlayer, nowSec: 1.0f, SolverConfig.Default);
        Assert.True(noBuffRes.NeedsMove);
        Assert.True(noBuffRes.WantAntiKnockback);
        Assert.True(noBuffRes.TargetPoint.Length() <= 7.26f, $"Expected solver to move into knockback pre-image (<=7.25y), got {noBuffRes.TargetPoint.Length():F3}");

        var withBuffPlayer = new SolverPlayerState
        {
            Position = new Vector2(11.0f, 0f),
            MoveSpeedYalmsPerSec = 6.0f,
            HasObservedAntiKnockbackImmunity = true,
            AntiKnockbackImmunityRemainingSec = 4.0f
        };
        var withBuffRes = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in withBuffPlayer, nowSec: 1.0f, SolverConfig.Default);
        Assert.Equal(SolveTier.L0Stay, withBuffRes.Tier);
        Assert.False(withBuffRes.NeedsMove);
        Assert.False(withBuffRes.WantAntiKnockback);
    }

    [Fact]
    public void CooperativeEngineHotPathAllocatesZeroBytes()
    {
        var tracker = new AllyKinematicsTracker(0.4f);
        var resolver = new CooperativeHazardResolver();
        var towers = new TowerOccupancyTracker();
        var profile = PartyModeProfile.HumanPartyPreset;

        ReadOnlySpan<AllySnapshot> party =
        [
            new AllySnapshot { EntityId = SelfId, Position = new Vector2(0f, 6f), Role = JobRole.MagicDps, IsCasting = true },
            new AllySnapshot { EntityId = MtId, Position = new Vector2(0f, 4f), Role = JobRole.Tank },
            new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(3f, 5f), Role = JobRole.RangedDps }
        ];
        ReadOnlySpan<TowerSpec> towerSpecs =
        [
            new TowerSpec { TowerId = 1, Center = new Vector2(-5f, 0f), RadiusYalms = 2f, RequiredCount = 1 },
            new TowerSpec { TowerId = 2, Center = new Vector2(5f, 0f), RadiusYalms = 2f, RequiredCount = 1 }
        ];
        ReadOnlySpan<TowerRoleSlot> towerSlots = [TowerRoleSlot.D4, TowerRoleSlot.Mt, TowerRoleSlot.D3];
        ReadOnlySpan<Vector2> stackGroup = [new Vector2(0f, 6f), new Vector2(1f, 5f), new Vector2(-1f, 5f)];
        ReadOnlySpan<HazardPrimitive> raw =
        [
            HazardPrimitive.CreateCone(Vector2.Zero, 0f, 15f, 0.5f, 4.0f, 4.5f, HazardCertainty.AllyOwnedDynamic, MtId, id: 801)
        ];

        Span<HazardPrimitive> resolved = stackalloc HazardPrimitive[8];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[8];
        Span<HazardPrimitive> spreadHazards = stackalloc HazardPrimitive[8];

        // 预热。
        for (var i = 0; i < 20; i++)
        {
            var t = i * 0.05f;
            tracker.Update(party, Vector2.Zero, t);
            _ = resolver.Resolve(raw, tracker, in profile, new Vector2(0f, 6f), 6.0f, t, 0.25f, resolved, visuals);
            _ = RoleAnchorPriority.ResolvePair(in party[0], in party[2], 5.0f, Vector2.Zero);
            _ = RoleAnchorPriority.BuildSpreadHazards(in party[0], party, 5.0f, t + 2f, t + 2.5f, spreadHazards);
            _ = StackAnchorGoal.Evaluate(new Vector2(0f, 6f), 5.0f, stackGroup, new Vector2(0f, 5f));
            _ = towers.UpdateAndAssign(towerSpecs, party, towerSlots, tracker, SelfId, t);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 20; i < 70; i++)
        {
            var t = i * 0.05f;
            tracker.Update(party, Vector2.Zero, t);
            _ = resolver.Resolve(raw, tracker, in profile, new Vector2(0f, 6f), 6.0f, t, 0.25f, resolved, visuals);
            _ = RoleAnchorPriority.ResolvePair(in party[0], in party[2], 5.0f, Vector2.Zero);
            _ = RoleAnchorPriority.BuildSpreadHazards(in party[0], party, 5.0f, t + 2f, t + 2.5f, spreadHazards);
            _ = StackAnchorGoal.Evaluate(new Vector2(0f, 6f), 5.0f, stackGroup, new Vector2(0f, 5f));
            _ = towers.UpdateAndAssign(towerSpecs, party, towerSlots, tracker, SelfId, t);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void OngoingTelegraphWindowAllyOwnedHazardAlignsSrdToEndSec()
    {
        var tracker = new AllyKinematicsTracker(0.4f);
        var resolver = new CooperativeHazardResolver();
        var profile = PartyModeProfile.HumanPartyPreset;

        // 外部以 [nowSec=1.0, endSec=5.0] 形式传入进行中的队友引导扇形（StartSec <= nowSec，实际结算在 EndSec=5.0s）。
        var ongoingCleave = HazardPrimitive.CreateCone(
            Vector2.Zero,
            facingRadians: 0f,
            radiusYalms: 15f,
            halfAngleRadians: 0.5f,
            startSec: 1.0f,
            endSec: 5.0f,
            certainty: HazardCertainty.AllyOwnedDynamic,
            ownerEntityId: MtId,
            id: 509);

        ReadOnlySpan<AllySnapshot> mtStatic = [new AllySnapshot { EntityId = MtId, Position = new Vector2(0f, 4f), Role = JobRole.Tank }];
        tracker.Update(mtStatic, Vector2.Zero, 0.7f);
        tracker.Update(mtStatic, Vector2.Zero, 1.0f);

        ReadOnlySpan<HazardPrimitive> raw = [ongoingCleave];
        Span<HazardPrimitive> resolved = stackalloc HazardPrimitive[4];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[4];

        // t=1.0s 时距 EndSec=5.0s 还有 4.0s，应按 EndSec 计算 SRD（t_SRD ≈ 4.03s）并停留在 TrustOwner，而非误判已超时强行兜底。
        var early = resolver.Resolve(raw, tracker, in profile, new Vector2(0f, 6f), 6.0f, nowSec: 1.0f, 0.25f, resolved, visuals);
        Assert.Equal(CooperativeHazardState.TrustOwner, visuals[0].State);
        Assert.Equal(0, early.ResolvedHazardCount);
        Assert.InRange(visuals[0].TimeUntilSrdSec, 2.8f, 3.2f);

        // 验证 NpcOracleGoal 默认位移权重低于吸引权重，在安全区内产生朝 NPC 靠近的净吸引梯度。
        var npcPos = new Vector2(8f, 0f);
        var selfPos = Vector2.Zero;
        var oracle = GoalSpec.CreateNpcOracleGoal(npcPos);
        Assert.True(oracle.DistanceWeight < oracle.UptimeWeight);
        Assert.True(
            oracle.EvaluateCost(new Vector2(3f, 0f), selfPos, float.PositiveInfinity)
            < oracle.EvaluateCost(selfPos, selfPos, float.PositiveInfinity));
    }
}
