using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 无头闭环机制避险端到端回归测试集（覆盖审校 #11 全部三组必跑闭环回归）：
/// 1) 窄安全缝 + Exaflare / 多波次 SIPP 穿尾闭环（含 0 吃伤、&lt; 0.5ms 单帧耗时与 0 B 核心热路径堆分配）；
/// 2) 走廊小怪战 RollingWalkablePatch + Navex 宏微观 HandoverPending 交接、IPC 限流与无 Navex 凸包降级闭环；
/// 3) NpcTrustMode vs HumanPartyMode 高难协同闭环（MT 拉走 / MT 发呆 SRD 三态与强断 / MT 反向逼近提前撤离 / 亲信软势场）。
/// </summary>
public sealed class MechanicAvoidanceEndToEndTests
{
    private const ulong PlayerId = 1001UL;
    private const ulong MtId = 1002UL;
    private const ulong AllyHealerId = 1003UL;
    private const ulong AllyDpsId = 1004UL;
    private const ulong BossId = 2001UL;
    private const ulong CorridorMobId = 2101UL;

    private const uint GroundCircleAoeActionId = 41001u;
    private const uint TankBaitedConeActionId = 41002u;

    // ==================== 回归组 1：窄安全缝 + Exaflare / 多波次 SIPP 穿尾闭环 ====================

    [Fact]
    public void NarrowSafeGapAndExaflareMultiWaveSippTailSteppingClosedLoop()
    {
        using var driver = new MechanicAvoidanceDriver(
            jobProfile: DriverJobProfile.ReaperMelee,
            arrivalDeadbandYalms: MovementArbiter.MinArrivalDeadbandYalms);

        // 狭窄矩形场地：玩家可行走区 x ∈ [-6.0, +6.0], z ∈ [-7.0, +7.0]（计入 0.5y 场地内缩）。
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 6.5f, halfLengthYalms: 7.5f, rotationRadians: 0f);
        driver.FixedArena = arena;
        driver.BossOrigin = new Vector2(0f, -2.5f);
        driver.World.SetEncounter(CreateEncounter(isHighEndDuty: true));
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0.6f, 0f, 1.5f) });
        driver.World.SetEntities([CreateHostileEntity(BossId, "ExaflareBoss", new Vector3(0f, 0f, -2.5f), hitboxRadius: 2.0f)]);
        driver.World.SetCurrentTarget(BossId);

        // 连续多波次 Exaflare + 0.8y 窄安全缝联合场景：
        // - Wave 1（南半场 z ∈ [-7.5, 0.0]）：[0.0s, 1.5s] 先爆，玩家初始在北半场 (0.6, 1.5)，必须由 L1-SIPP 原地等待至 1.5s 后踩尾穿入南半场；
        // - Wave 2（北侧与中线 z ∈ [-1.8, +7.5]）：[3.0s, 4.8s] 后爆，逼迫玩家穿尾进入 z <= -2.05；
        // - Wave 3（远南带 z ∈ [-7.5, -3.2]）：[3.0s, 5.2s] 封住南端，仅留 z ∈ [-2.95, -2.05] 通道；
        // - 左右两枚半径 5.0y 巨圆圆心在 (-5.4, -2.5) 与 (+5.4, -2.5)，[3.0s, 5.2s] 生效，
        //   两圆在 z = -2.5 处精确夹缝宽度 = 10.8 - 10.0 = 0.8y（x ∈ (-0.4, +0.4)）！
        driver.AddScheduledHazard(
            HazardPrimitive.CreateRect(
                new Vector2(0f, -3.75f),
                facingRadians: 0f,
                lengthYalms: 3.75f,
                halfWidthYalms: 7.0f,
                backLengthYalms: 3.75f,
                startSec: 0.0f,
                endSec: 1.5f,
                id: 101));
        driver.AddScheduledHazard(
            HazardPrimitive.CreateRect(
                new Vector2(0f, 2.85f),
                facingRadians: 0f,
                lengthYalms: 4.65f,
                halfWidthYalms: 7.0f,
                backLengthYalms: 4.65f,
                startSec: 3.0f,
                endSec: 4.8f,
                id: 102));
        driver.AddScheduledHazard(
            HazardPrimitive.CreateRect(
                new Vector2(0f, -5.35f),
                facingRadians: 0f,
                lengthYalms: 2.15f,
                halfWidthYalms: 7.0f,
                backLengthYalms: 2.15f,
                startSec: 3.0f,
                endSec: 5.2f,
                id: 103));
        driver.AddScheduledHazard(
            HazardPrimitive.CreateCircle(new Vector2(-5.4f, -2.5f), radiusYalms: 5.0f, startSec: 3.0f, endSec: 5.2f, id: 104));
        driver.AddScheduledHazard(
            HazardPrimitive.CreateCircle(new Vector2(5.4f, -2.5f), radiusYalms: 5.0f, startSec: 3.0f, endSec: 5.2f, id: 105));

        // 预热 Tier 1 JIT 以获得真实稳态零分配与延迟读数。
        driver.WarmupHotPath(40);
        driver.WarmupFramesForPerfStats = 2;

        // 50ms 步长（20fps）全流程推进 5.4s（108 帧）。
        var report = driver.RunFor(totalMs: 5_400, stepMs: 50, steadyStateStartFrame: 2);

        // 1. 严格 0 吃伤（0y 质点精确 SDF 全窗口校验）。
        Assert.True(
            report.HitCount == 0,
            report.HitCount == 0
                ? string.Empty
                : $"Expected 0 hits, actual={report.HitCount}. First hit: t={report.Hits[0].TimeSec:F2}s id={report.Hits[0].HazardId} kind={report.Hits[0].Kind} pos={report.Hits[0].PlayerPositionXZ} sdf={report.Hits[0].SignedDistanceYalms:F3} src={report.Hits[0].Source}. Frames0..7: {string.Join(" | ", report.Frames.Take(8).Select(f => $"t={f.TimeSec:F2} pos=({f.Position3D.X:F2},{f.Position3D.Z:F2}) tier={f.Tier} move={f.NeedsMove} wait={f.HasSippWait}({f.WaitDurationSec:F2}s) owner={f.Owner}"))}");
        Assert.Empty(report.Hits);

        // 2. 必须触发过 L1-SIPP 等待，且真实踩尾穿入 Wave 1 已炸区域并精准站入 0.8y 窄安全缝！
        Assert.True(report.SawSippWait, "Expected HybridAvoidanceSolver to plan a SIPP wait before tail-stepping into cleared Wave 1.");

        var wave1PhaseMaxSouthZ = float.PositiveInfinity;
        var wave2PhaseCheckedFrames = 0;
        for (var i = 0; i < report.Frames.Count; i++)
        {
            var f = report.Frames[i];
            if (f.TimeSec >= 0.05f && f.TimeSec < 1.45f)
            {
                if (f.Position3D.Z < wave1PhaseMaxSouthZ)
                    wave1PhaseMaxSouthZ = f.Position3D.Z;
            }
            else if (f.TimeSec >= 3.1f && f.TimeSec <= 4.7f)
            {
                wave2PhaseCheckedFrames++;
                // Wave 2 生效期必须已穿入南侧（z < -1.8）并落于两圆 0.8y 窄安全缝内（|x| < 0.40）。
                Assert.True(
                    f.Position3D.Z < -1.8f && MathF.Abs(f.Position3D.X) < 0.40f,
                    $"Expected player inside cleared Wave 1 & 0.8y narrow gap during Wave 2 at t={f.TimeSec:F2}s, got {f.Position3D}");
            }
        }

        Assert.True(wave1PhaseMaxSouthZ >= 0f, $"Player must wait north of z=0 while Wave 1 is active, got min z={wave1PhaseMaxSouthZ:F3}");
        Assert.True(wave2PhaseCheckedFrames >= 20, "Expected sustained occupancy inside narrow gap throughout Wave 2.");

        // 3. 单帧求解平均耗时：Release 严格门禁 < 0.5ms（500us），Debug 无 JIT 内联按 4x 放宽避免假红；核心热路径严格 0 B 堆分配。
#if DEBUG
        const double maxAvgSolveUs = 2000.0;
#else
        const double maxAvgSolveUs = 500.0;
#endif
        Assert.True(
            report.AverageSolveMicroseconds < maxAvgSolveUs,
            $"Expected average solve time < {maxAvgSolveUs:F0}us, actual={report.AverageSolveMicroseconds:F1}us (max={report.MaxSolveMicroseconds}us)");
        Assert.Equal(0L, report.SteadyStateMaxCoreHotPathAllocatedBytes);
    }

    // ==================== 回归组 2：走廊小怪战 RollingWalkablePatch + Navex 宏微观交接闭环 ====================

    [Fact]
    public void CorridorTrashFightRollingPatchAndNavexMacroMicroHandoverClosedLoop()
    {
        using var driver = new MechanicAvoidanceDriver(
            jobProfile: DriverJobProfile.ReaperMelee,
            maxPatchProbesPerFrame: 6,
            arrivalDeadbandYalms: 0.30f);

        // 狭长弯曲走廊（无任何 Boss ArenaBounds！完全依赖 RollingWalkablePatch）：
        // 中心折线 (0,0) -> (18,0) -> (22,4) -> (22,20)，走廊半宽 3.5y（全宽 7.0y）。
        driver.FixedArena = null;
        driver.WorldWalkableValidator = IsInsideCurvedCorridor;
        driver.NavexStopDelayFrames = 1; // 模拟 Navex 收到 MoveStop 后延迟 1 帧释放 CurrentPlanId（验证 HandoverPending）。

        driver.Navigation.WalkablePredicate = IsInsideCurvedCorridor;
        driver.Navigation.CustomPathPlanner = PlanCurvedCorridorPath;
        driver.Data.SetActionGeometry(
            GroundCircleAoeActionId,
            new ActionGeometryInfo(CastType: 7, EffectRange: 4, XAxisModifier: 0, TargetArea: true));

        driver.World.SetEncounter(CreateEncounter(isHighEndDuty: false));
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, 0f) });
        driver.World.SetEntities([CreateHostileEntity(CorridorMobId, "CorridorTrash", new Vector3(13f, 0f, 0f), hitboxRadius: 1.0f)]);
        driver.World.SetCurrentTarget(CorridorMobId);

        var macroDest = new Vector3(22f, 0f, 18f);
        Assert.True(driver.StartMacroNavigation(macroDest));

        var mobCastTriggered = false;
        var castFinishSec = float.PositiveInfinity;
        var firstMacroAfterClearSec = float.PositiveInfinity;

        // 50ms 步长推进 6.0s（120 帧）：
        // 0.0~1.5s 走廊赶路 + 局部地形采样；1.5s 遭遇小怪释放 2.5s 地面圆 AOE（4.0s 结算）；4.5s+ 脱险 0.5s 后恢复宏观导航。
        var report = driver.RunFor(
            totalMs: 6_000,
            stepMs: 50,
            onBeforeStep: (d, t) =>
            {
                if (!mobCastTriggered && t >= 1.50f)
                {
                    mobCastTriggered = true;
                    var p = d.World.Player.PositionYalms;
                    var castLoc = new Vector3(p.X + 0.5f, 0f, p.Z);
                    d.World.StartNpcCast(
                        CorridorMobId,
                        GroundCircleAoeActionId,
                        castMs: 2_500,
                        targetObjectId: null,
                        emitActionEffect: true,
                        castLocation: castLoc,
                        castRotation: 0f);
                    castFinishSec = t + 2.5f;
                }
            });

        // 1. 严格 0 吃伤 & 0 掉崖/穿墙（全程停留在走廊可行走网格内）。
        Assert.Equal(0, report.HitCount);
        Assert.Equal(0, report.OutOfBoundsViolationCount);
        Assert.Equal(0, report.DualWriteViolationCount);
        Assert.True(report.NavexMoveStopCount >= 1);

        // 2. 验证完整主权迁移链：MacroNavex -> HandoverPending -> MicroSolver -> MacroNavex。
        var transitions = report.OwnerTransitions;
        var idxMacro1 = IndexOfOwner(transitions, MovementOwner.MacroNavex, 0);
        var idxHandover = idxMacro1 >= 0 ? IndexOfOwner(transitions, MovementOwner.HandoverPending, idxMacro1 + 1) : -1;
        var idxMicro = idxHandover >= 0 ? IndexOfOwner(transitions, MovementOwner.MicroSolver, idxHandover + 1) : -1;
        var idxMacro2 = idxMicro >= 0 ? IndexOfOwner(transitions, MovementOwner.MacroNavex, idxMicro + 1) : -1;

        Assert.True(idxMacro1 >= 0, $"Expected initial MacroNavex owner, transitions=[{string.Join("->", transitions)}]");
        Assert.True(idxHandover > idxMacro1, $"Expected HandoverPending after MacroNavex, transitions=[{string.Join("->", transitions)}]");
        Assert.True(idxMicro > idxHandover, $"Expected MicroSolver after HandoverPending, transitions=[{string.Join("->", transitions)}]");
        Assert.True(idxMacro2 > idxMicro, $"Expected MacroNavex resume after MicroSolver clear hold, transitions=[{string.Join("->", transitions)}]");

        // 3. 验证 HandoverPending 期间未写本地移动，且脱险 0.5s 后才恢复 MacroNavex。
        for (var i = 0; i < report.Frames.Count; i++)
        {
            var f = report.Frames[i];
            if (f.Owner == MovementOwner.HandoverPending)
                Assert.False(f.LocalMovementActive, "Local movement must remain disabled during HandoverPending.");

            if (f.TimeSec > castFinishSec && f.Owner == MovementOwner.MacroNavex && float.IsPositiveInfinity(firstMacroAfterClearSec))
                firstMacroAfterClearSec = f.TimeSec;
        }

        Assert.True(
            firstMacroAfterClearSec >= castFinishSec + 0.45f,
            $"Expected >= 0.5s micro hold after clear at {castFinishSec:F2}s, resumed MacroNavex at {firstMacroAfterClearSec:F2}s");

        // 4. 验证 Navex 查询 IPC 限流：探针阶段每帧 <= 8 次，稳态阶段（局部格采满后的战内稳态窗口）每帧 <= 2 次。
        Assert.True(
            report.MaxNavexIpcPerFrame <= 8,
            $"Expected probe phase Navex IPC <= 8/frame, actual max={report.MaxNavexIpcPerFrame}");

        var steadyCombatFrames = 0;
        var maxSteadyCombatIpc = 0;
        for (var i = 0; i < report.Frames.Count; i++)
        {
            var f = report.Frames[i];
            // t ∈ [2.8s, 4.4s]：玩家在走廊内完成微调躲避并稳态驻留，256 格局部补丁已充分采样。
            if (f.TimeSec >= 2.8f && f.TimeSec <= 4.4f)
            {
                steadyCombatFrames++;
                if (f.NavexSpatialQueriesThisFrame > maxSteadyCombatIpc)
                    maxSteadyCombatIpc = f.NavexSpatialQueriesThisFrame;
            }
        }

        Assert.True(steadyCombatFrames >= 20);
        Assert.True(
            maxSteadyCombatIpc <= 2,
            $"Expected steady-state Navex IPC <= 2/frame during combat hold, actual max={maxSteadyCombatIpc}");
    }

    [Fact]
    public void CorridorTrashFightWithoutNavexFallsBackToConservativeConvexHullWithZeroHits()
    {
        using var driver = new MechanicAvoidanceDriver(
            jobProfile: DriverJobProfile.ReaperMelee,
            arrivalDeadbandYalms: 0.30f);

        driver.FixedArena = null;
        driver.WorldWalkableValidator = IsInsideCurvedCorridor;
        driver.Navigation.IsAvailable = false; // 彻底模拟未安装 Navex！
        driver.Data.SetActionGeometry(
            GroundCircleAoeActionId,
            new ActionGeometryInfo(CastType: 7, EffectRange: 4, XAxisModifier: 0, TargetArea: true));

        driver.World.SetEncounter(CreateEncounter(isHighEndDuty: false));
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(8f, 0f, 0f) });
        // 在走廊可行走区域内布置队友与小怪，为无 Navex 降级模式提供保守凸包顶点。
        driver.World.SetParty([
            CreatePartyMember(slot: 1, PlayerId, JobId.Reaper, JobRole.MeleeDps, new Vector3(8f, 0f, 0f), isNpcBuddy: false),
            CreatePartyMember(slot: 2, MtId, JobId.Paladin, JobRole.Tank, new Vector3(14f, 0f, 1.8f), isNpcBuddy: true),
            CreatePartyMember(slot: 3, AllyHealerId, JobId.WhiteMage, JobRole.Healer, new Vector3(2f, 0f, -1.8f), isNpcBuddy: true),
            CreatePartyMember(slot: 4, AllyDpsId, JobId.Bard, JobRole.RangedDps, new Vector3(2f, 0f, 1.8f), isNpcBuddy: true)
        ]);
        driver.World.SetEntities([CreateHostileEntity(CorridorMobId, "CorridorTrash", new Vector3(14f, 0f, -1.8f), hitboxRadius: 1.0f)]);
        driver.World.SetCurrentTarget(CorridorMobId);
        driver.AutoFollowNpcOracleInTrustMode = false; // 聚焦验证无 Navex 保守凸包硬避险。

        // 预先铺设几步历史足迹模拟玩家刚从走廊西侧走到 (8, 0)。
        driver.Patch.HasNavexSupport = false;
        driver.Patch.UpdateAnchor(new Vector2(8f, 0f), sessionEpoch: 0);
        driver.Patch.RecordFootprint(new Vector2(3f, 0f));
        driver.Patch.RecordFootprint(new Vector2(5.5f, 0f));
        driver.Patch.RecordFootprint(new Vector2(8f, 0f));

        var castTriggered = false;
        var report = driver.RunFor(
            totalMs: 3_500,
            stepMs: 50,
            onBeforeStep: (d, t) =>
            {
                if (!castTriggered && t >= 0.30f)
                {
                    castTriggered = true;
                    d.World.StartNpcCast(
                        CorridorMobId,
                        GroundCircleAoeActionId,
                        castMs: 2_200,
                        targetObjectId: null,
                        emitActionEffect: true,
                        castLocation: new Vector3(8f, 0f, 0f),
                        castRotation: 0f);
                }
            });

        Assert.False(driver.Patch.HasNavexSupport);
        Assert.Equal(0, report.TotalNavexSpatialQueries);
        Assert.Equal(0, report.HitCount);
        Assert.Equal(0, report.OutOfBoundsViolationCount);
        Assert.True(report.MaxDisplacementFromStart >= 4.0f, $"Expected player to dodge outside 4y circle, maxDisp={report.MaxDisplacementFromStart:F2}");
    }

    // ==================== 回归组 3：NpcTrustMode vs HumanPartyMode 高难协同闭环 ====================

    [Fact]
    public void HighEndCoopScenarioA_TankPullsCleaveNorthStaysTrustOwnerWithZeroMovementAndZeroInterrupts()
    {
        using var driver = CreateHighEndCasterCleaveScenario(
            mtStartPos: new Vector3(0f, 0f, 4f),
            bossCastMs: 5_000);

        // MT 以 6.0y/s 沿半径 4y 圆弧从正南 (0, 4) 顺利绕 Boss 拉往正北 (0, -4)。
        const float MtRadius = 4.0f;
        const float MtAngularSpeed = 6.0f / MtRadius; // 1.5 rad/s，~2.09s 抵达正北 π rad

        var report = driver.RunFor(
            totalMs: 5_400,
            stepMs: 50,
            onBeforeStep: (d, t) =>
            {
                var angle = MathF.Min(MathF.PI, t * MtAngularSpeed);
                var mtPos = new Vector3(MathF.Sin(angle) * MtRadius, 0f, MathF.Cos(angle) * MtRadius);
                UpdateMtAndBossCleaveFacing(d, mtPos);
            });

        Assert.Equal(PartyPlayMode.HumanPartyMode, report.DetectedPartyMode);
        Assert.Equal(0, report.HitCount);
        Assert.Equal(0f, report.MaxDisplacementFromStart);
        Assert.Equal(0, report.CastsInterrupted);
        Assert.Equal(0, report.ForceCancelCastCalls);
        Assert.True(report.CastsCompleted >= 1, $"Expected caster to complete casts uninterrupted, completed={report.CastsCompleted}");
        Assert.Null(report.FirstAlertPrepareTimeSec);
        Assert.Null(report.FirstFallbackEvadeTimeSec);

        // 确认读条期内所有协同帧均严格保持 TrustOwner。
        var trustOwnerFrames = 0;
        for (var i = 0; i < report.Frames.Count; i++)
        {
            if (report.Frames[i].PrimaryCoopState is { } st)
            {
                Assert.Equal(CooperativeHazardState.TrustOwner, st);
                trustOwnerFrames++;
            }
        }

        Assert.True(trustOwnerFrames >= 40);
    }

    [Fact]
    public void HighEndCoopScenarioB_TankAfkEscalatesAlertPrepareThenFallbackEvadeWithForceCancelAndZeroHits()
    {
        using var driver = CreateHighEndCasterCleaveScenario(
            mtStartPos: new Vector3(0f, 0f, 4f),
            bossCastMs: 5_000);

        // 玩家在 (0, 6)，扇形半角 30°（0.5236 rad），d_exit = 6 * sin(30°) + 0.25 = 3.25y；
        // T_escape = 3.25 / 6.0 + 0.45 ≈ 0.992s -> t_SRD ≈ 4.008s，AlertPrepare 窗口起于 t_SRD - 1.0s ≈ 3.008s。
        var report = driver.RunFor(totalMs: 5_400, stepMs: 50);

        Assert.Equal(PartyPlayMode.HumanPartyMode, report.DetectedPartyMode);
        Assert.Equal(0, report.HitCount);
        Assert.NotNull(report.FirstAlertPrepareTimeSec);
        Assert.NotNull(report.FirstFallbackEvadeTimeSec);

        // 验证三态迁移精确落在 t_SRD - 1.0s (~3.01s) 与 t_SRD (~4.01s) 附近。
        Assert.InRange(report.FirstAlertPrepareTimeSec!.Value, 2.85f, 3.20f);
        Assert.InRange(report.FirstFallbackEvadeTimeSec!.Value, 3.85f, 4.20f);
        Assert.True(report.FirstAlertPrepareTimeSec.Value < report.FirstFallbackEvadeTimeSec.Value - 0.7f);

        // 验证 AlertPrepare 阶段绝不强打断读条，仅在进入 FallbackEvade 后才由 CombatRoutineService 发出 ForceCancelCast。
        var sawAlertFrameWithoutCancel = false;
        var sawFallbackWithCancelHint = false;
        for (var i = 0; i < report.Frames.Count; i++)
        {
            var f = report.Frames[i];
            if (f.PrimaryCoopState == CooperativeHazardState.AlertPrepare)
            {
                Assert.False(f.ForceCancelCastHint, $"AlertPrepare at t={f.TimeSec:F2}s must not force-cancel cast.");
                sawAlertFrameWithoutCancel = true;
            }
            else if (f.PrimaryCoopState == CooperativeHazardState.FallbackEvade && f.ForceCancelCastHint)
            {
                sawFallbackWithCancelHint = true;
            }
        }

        Assert.True(sawAlertFrameWithoutCancel);
        Assert.True(sawFallbackWithCancelHint || report.ForceCancelCastCalls >= 1);
        Assert.True(report.ForceCancelCastCalls >= 1, $"Expected ForceCancelCast via CombatRoutineService, actual={report.ForceCancelCastCalls}");
        Assert.True(report.MaxDisplacementFromStart >= 3.0f, $"Expected caster to escape cone laterally, disp={report.MaxDisplacementFromStart:F2}");
    }

    [Fact]
    public void HighEndCoopScenarioC_TankReverseApproachTriggersEarlierFallbackThanStaticSrdWithZeroHits()
    {
        // 相同初始几何：MT 起手在角度 +0.41 rad（(1.59, 3.67)），半角 30°（0.5236 rad）扇形边缘已覆盖 (0, 6) 法系玩家。
        const float MtRadius = 4.0f;
        const float InitialAngle = 0.41f;
        var mtStart = new Vector3(MathF.Sin(InitialAngle) * MtRadius, 0f, MathF.Cos(InitialAngle) * MtRadius);

        // 1. 静态对照基线：MT 全程停在 InitialAngle。
        AvoidanceSimulationReport staticReport;
        using (var staticDriver = CreateHighEndCasterCleaveScenario(mtStart, bossCastMs: 5_000))
        {
            staticReport = staticDriver.RunFor(totalMs: 5_400, stepMs: 50);
        }

        // 2. 反向逼近场景：MT 从 t=2.2s 起将扇形轴线朝玩家所在正南（0 rad）持续反扫逼近（角速度 -0.95 rad/s），导致 ClearingRate < 0！
        AvoidanceSimulationReport rushReport;
        using (var rushDriver = CreateHighEndCasterCleaveScenario(mtStart, bossCastMs: 5_000))
        {
            rushReport = rushDriver.RunFor(
                totalMs: 5_400,
                stepMs: 50,
                onBeforeStep: (d, t) =>
                {
                    if (t >= 2.2f)
                    {
                        var angle = MathF.Max(-0.45f, InitialAngle - ((t - 2.2f) * 0.95f));
                        var mtPos = new Vector3(MathF.Sin(angle) * MtRadius, 0f, MathF.Cos(angle) * MtRadius);
                        UpdateMtAndBossCleaveFacing(d, mtPos);
                    }
                });
        }

        Assert.Equal(0, staticReport.HitCount);
        Assert.Equal(0, rushReport.HitCount);
        Assert.NotNull(staticReport.FirstFallbackEvadeTimeSec);
        Assert.NotNull(rushReport.FirstFallbackEvadeTimeSec);

        // 观测到显著负值 ClearingRate（队友正把顺劈朝玩家脸上推）。
        var minClearingRate = 0f;
        for (var i = 0; i < rushReport.Frames.Count; i++)
        {
            var cr = rushReport.Frames[i].PrimaryClearingRate;
            if (cr < minClearingRate)
                minClearingRate = cr;
        }

        Assert.True(minClearingRate < -2.0f, $"Expected negative ClearingRate < -2.0 y/s during reverse approach, got {minClearingRate:F2}");

        // 反向逼近修正必须显著早于静态 SRD 触发兜底撤离（至少提前 0.5s）。
        Assert.True(
            rushReport.FirstFallbackEvadeTimeSec!.Value < staticReport.FirstFallbackEvadeTimeSec!.Value - 0.5f,
            $"Expected reverse-approach fallback ({rushReport.FirstFallbackEvadeTimeSec:F2}s) to trigger significantly earlier than static SRD ({staticReport.FirstFallbackEvadeTimeSec:F2}s).");
    }

    [Fact]
    public void NpcTrustModeScenarioD_FollowsAliveNpcOracleGoalWhileStrictlyObeyingHardFloorAoe()
    {
        using var driver = new MechanicAvoidanceDriver(
            jobProfile: DriverJobProfile.BlackMageCaster,
            arrivalDeadbandYalms: 0.30f);

        var arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        driver.FixedArena = arena;
        driver.BossOrigin = Vector2.Zero;
        driver.AutoFollowNpcOracleInTrustMode = true;
        driver.Data.SetActionGeometry(
            GroundCircleAoeActionId,
            new ActionGeometryInfo(CastType: 7, EffectRange: 5, XAxisModifier: 0, TargetArea: true));

        // 非高难 4 人本 + 3 名存活亲信 NPC（IsNpcBuddy = true）聚集在 (8, 6)。
        var npcClusterCenter = new Vector2(8f, 6f);
        driver.World.SetEncounter(CreateEncounter(isHighEndDuty: false));
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, 0f) });
        driver.World.SetParty([
            CreatePartyMember(slot: 1, PlayerId, JobId.BlackMage, JobRole.MagicDps, new Vector3(0f, 0f, 0f), isNpcBuddy: false),
            CreatePartyMember(slot: 2, MtId, JobId.Paladin, JobRole.Tank, new Vector3(8.0f, 0f, 5.5f), isNpcBuddy: true),
            CreatePartyMember(slot: 3, AllyHealerId, JobId.WhiteMage, JobRole.Healer, new Vector3(8.5f, 0f, 6.2f), isNpcBuddy: true),
            CreatePartyMember(slot: 4, AllyDpsId, JobId.Dragoon, JobRole.MeleeDps, new Vector3(7.5f, 0f, 6.3f), isNpcBuddy: true)
        ]);
        driver.World.SetEntities([CreateHostileEntity(BossId, "DungeonBoss", new Vector3(0f, 0f, -2f), hitboxRadius: 2.5f)]);
        driver.World.SetCurrentTarget(BossId);

        // 0.0~2.0s：无地板 AOE，NpcOracleGoal 软势场引导玩家从 (0,0) 跟进存活亲信 NPC（(8,6)）；
        // 2.0~4.5s：Boss 直接在亲信 NPC 脚下 (8, 6) 释放 5.0y 半径地板圆 AOE，硬避险约束必须严格压过软势场让玩家撤出 5.0y 外！
        var aoeTriggered = false;
        var aoeSettlementSec = 4.5f;
        var report = driver.RunFor(
            totalMs: 5_200,
            stepMs: 50,
            onBeforeStep: (d, t) =>
            {
                if (!aoeTriggered && t >= 2.0f)
                {
                    aoeTriggered = true;
                    d.World.StartNpcCast(
                        BossId,
                        GroundCircleAoeActionId,
                        castMs: 2_500,
                        targetObjectId: null,
                        emitActionEffect: true,
                        castLocation: new Vector3(npcClusterCenter.X, 0f, npcClusterCenter.Y),
                        castRotation: 0f);
                }
            });

        Assert.Equal(PartyPlayMode.NpcTrustMode, report.DetectedPartyMode);
        Assert.Equal(0, report.HitCount);

        // 1. 阶段一（t ∈ [0, 2.0s]）：玩家受 NpcOracleGoal 软势场引导，显著接近 (8, 6) 处的存活亲信 NPC。
        var minDistBeforeAoe = float.PositiveInfinity;
        var distAtSettlement = 0f;
        for (var i = 0; i < report.Frames.Count; i++)
        {
            var f = report.Frames[i];
            var pXZ = new Vector2(f.Position3D.X, f.Position3D.Z);
            var dist = Vector2.Distance(pXZ, npcClusterCenter);

            if (f.TimeSec <= 2.0f && dist < minDistBeforeAoe)
                minDistBeforeAoe = dist;

            if (MathF.Abs(f.TimeSec - aoeSettlementSec) <= 0.06f)
                distAtSettlement = dist;
        }

        Assert.True(
            minDistBeforeAoe < 2.5f,
            $"Expected NpcOracleGoal to guide player toward alive NPC cluster (8,6) before AOE, minDist={minDistBeforeAoe:F2}y");

        // 2. 阶段二（结算时刻 t ≈ 4.5s）：面对地板 AOE 严格服从硬避险约束，离开 5.0y 圈外（0 吃伤）。
        Assert.True(
            distAtSettlement >= 5.0f,
            $"Expected hard AOE constraint to override NpcOracleGoal at settlement t=4.5s, dist={distAtSettlement:F2}y");
    }

    // ==================== 场景构造与弯曲走廊几何辅助 ====================

    private static MechanicAvoidanceDriver CreateHighEndCasterCleaveScenario(Vector3 mtStartPos, long bossCastMs)
    {
        var driver = new MechanicAvoidanceDriver(
            jobProfile: DriverJobProfile.BlackMageCaster,
            arrivalDeadbandYalms: 0.25f);

        driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        driver.BossOrigin = Vector2.Zero;
        driver.Data.SetActionGeometry(
            TankBaitedConeActionId,
            new ActionGeometryInfo(CastType: 3, EffectRange: 15, XAxisModifier: 60, TargetArea: false));

        driver.World.SetEncounter(CreateEncounter(isHighEndDuty: true));
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, 6f) });
        driver.World.SetParty([
            CreatePartyMember(slot: 1, PlayerId, JobId.BlackMage, JobRole.MagicDps, new Vector3(0f, 0f, 6f), isNpcBuddy: false),
            CreatePartyMember(slot: 2, MtId, JobId.Paladin, JobRole.Tank, mtStartPos, isNpcBuddy: false),
            CreatePartyMember(slot: 3, AllyHealerId, JobId.WhiteMage, JobRole.Healer, new Vector3(-6f, 0f, 2f), isNpcBuddy: false),
            CreatePartyMember(slot: 4, AllyDpsId, JobId.Reaper, JobRole.MeleeDps, new Vector3(6f, 0f, 2f), isNpcBuddy: false)
        ]);
        driver.World.SetEntities([CreateHostileEntity(BossId, "HighEndBoss", Vector3.Zero, hitboxRadius: 3.0f)]);
        driver.World.SetCurrentTarget(BossId);

        var initialFacing = MathF.Atan2(mtStartPos.X, mtStartPos.Z);
        driver.World.StartNpcCast(
            BossId,
            TankBaitedConeActionId,
            castMs: bossCastMs,
            targetObjectId: MtId,
            emitActionEffect: true,
            castLocation: null,
            castRotation: initialFacing);

        return driver;
    }

    private static void UpdateMtAndBossCleaveFacing(MechanicAvoidanceDriver driver, Vector3 nextMtPos)
    {
        var partySpan = driver.World.Party;
        var updatedParty = new PartyMemberSnapshot[partySpan.Length];
        for (var i = 0; i < partySpan.Length; i++)
        {
            updatedParty[i] = partySpan[i].ObjectId == MtId
                ? partySpan[i] with { PositionYalms = nextMtPos }
                : partySpan[i];
        }

        driver.World.SetParty(updatedParty);

        var nextFacing = MathF.Atan2(nextMtPos.X, nextMtPos.Z);
        driver.World.TryUpdateEntity(BossId, e => e with
        {
            Snapshot = e.Snapshot with
            {
                FacingRadians = nextFacing,
                CastRotation = e.Snapshot.IsCasting == true ? nextFacing : e.Snapshot.CastRotation
            }
        });
    }

    private static EncounterSnapshot CreateEncounter(bool isHighEndDuty) => new()
    {
        DutyState = DutyState.InProgress,
        InCombat = true,
        IsHighEndDuty = isHighEndDuty,
        IsPvp = false,
        TerritoryId = isHighEndDuty ? 1234u : 1193u
    };

    private static SimEntity CreateHostileEntity(ulong objectId, string name, Vector3 pos, float hitboxRadius) =>
        new(
            new EntitySnapshot(
                ObjectId: objectId,
                DataId: 5001u,
                Category: CombatEntityCategory.Hostile,
                PositionYalms: pos,
                HitboxRadiusYalms: hitboxRadius,
                FacingRadians: 0f,
                IsMoving: false,
                IsCasting: false,
                CastActionId: null,
                CastRemainingMs: null,
                IsTargetable: true,
                IsHostile: true,
                IsDead: false,
                InCombat: true,
                CurrentHp: 5_000_000,
                MaxHp: 5_000_000,
                CurrentMp: 0,
                MaxMp: 0,
                CurrentTargetObjectId: MtId),
            name);

    private static PartyMemberSnapshot CreatePartyMember(
        byte slot,
        ulong objectId,
        JobId job,
        JobRole role,
        Vector3 position,
        bool isNpcBuddy) =>
        new(
            Slot: slot,
            ObjectId: objectId,
            JobId: job,
            Level: 100,
            CurrentHp: 120_000,
            MaxHp: 120_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsDead: false)
        {
            Role = role,
            PositionYalms = position,
            IsNpcBuddy = isNpcBuddy,
            IsTargetable = true
        };

    // 弯曲走廊几何：中心折线 (0,0) -> (18,0) -> (22,4) -> (22,20)，半宽 3.5y（全宽 7.0y）。
    private static readonly Vector2[] CurvedCorridorSpine =
    [
        new Vector2(0f, 0f),
        new Vector2(18f, 0f),
        new Vector2(22f, 4f),
        new Vector2(22f, 20f)
    ];

    private const float CorridorHalfWidthYalms = 3.5f;

    private static bool IsInsideCurvedCorridor(Vector3 point)
    {
        var p = new Vector2(point.X, point.Z);
        var minDistSq = float.PositiveInfinity;
        for (var i = 0; i < CurvedCorridorSpine.Length - 1; i++)
        {
            var dSq = DistanceSquaredToSegment(p, CurvedCorridorSpine[i], CurvedCorridorSpine[i + 1]);
            if (dSq < minDistSq)
                minDistSq = dSq;
        }

        return minDistSq <= (CorridorHalfWidthYalms * CorridorHalfWidthYalms);
    }

    private static IReadOnlyList<Vector3>? PlanCurvedCorridorPath(Vector3 from, Vector3 to)
    {
        if (!IsInsideCurvedCorridor(from) || !IsInsideCurvedCorridor(to))
            return null;

        var waypoints = new List<Vector3>(6) { from };
        var fromXZ = new Vector2(from.X, from.Z);

        // 依序接上位于玩家前方的弯曲走廊折线拐点。
        for (var i = 1; i < CurvedCorridorSpine.Length - 1; i++)
        {
            var corner = CurvedCorridorSpine[i];
            if (fromXZ.X < corner.X - 0.5f || fromXZ.Y < corner.Y - 0.5f)
                waypoints.Add(new Vector3(corner.X, from.Y, corner.Y));
        }

        waypoints.Add(to);
        return waypoints;
    }

    private static float DistanceSquaredToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared();
        var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f) : 0f;
        var proj = a + (ab * t);
        return Vector2.DistanceSquared(p, proj);
    }

    private static int IndexOfOwner(IReadOnlyList<MovementOwner> list, MovementOwner target, int startIndex)
    {
        for (var i = startIndex; i < list.Count; i++)
        {
            if (list[i] == target)
                return i;
        }

        return -1;
    }
}
