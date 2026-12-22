using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v2-Phase 3B 五大绝本标杆（B1–B5）确定性离线端到端回归测试集：
/// 全程运行于 10Hz 物理位置包量化 + 双向 150ms 延迟 + 0~80ms 服务端 tick 抖动（<see cref="ClientPositionPacketQuantizer"/>）
/// 与 <see cref="DeterministicDelayedTacticalExecutor"/>（20ms 虚拟求解延迟，0 Thread.Sleep，100% 比特级确定性）；
/// 每个绝本标杆均由声明式 <see cref="StrategyProfile"/> JSON 与仅发射 8 类正交原语的极薄 <see cref="ITrustChoreographyScript"/> 驱动，
/// 严禁在脚本内手写寻路或疾跑调度逻辑。
/// </summary>
public sealed class UltimateBenchmarkTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;
    private const ulong PlayerId = 1001UL;
    private const ulong BossId = 2001UL;

    // ==================== 基础真值模型与虚拟延迟执行器回归 ====================

    [Fact]
    public void PacketQuantizerAndDelayedExecutor_Enforces10HzUplink75msDownlink75msJitterAndEpochCancel()
    {
        // 1. 验证 10Hz 量化、75ms 上下行、急停 flush、大角度转向 flush 与 0~80ms 确定性服务端 tick 抖动。
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);
        Assert.Equal(150L, quantizer.Profile.TotalRttMs);
        Assert.Equal(1075L, quantizer.ComputeClientVisibleAtMs(1000L));

        // 连续直线跑动 400ms（每 25ms 采样一次，速度 6.0 y/s）：每 100ms 发一次 10Hz 包。
        for (var ms = 0L; ms <= 400L; ms += 25L)
        {
            var x = (ms / 1000f) * 6.0f;
            quantizer.RecordClientSample(ms, new Vector2(x, 0f), clientFacingRad: MathF.PI * 0.5f, isMoving: true);
        }

        Assert.Equal(4, quantizer.Periodic10HzPacketCount);
        Assert.Equal(0, quantizer.StopFlushPacketCount);
        Assert.True(quantizer.MaxObservedPositionLagYalms >= 0.85f, $"Expected >=0.85y lag during 10Hz continuous run, actual={quantizer.MaxObservedPositionLagYalms:F3}y");

        // t=150ms 时：t=100ms 的包要到 t=175ms 才抵达服务端，故服务端仍看到 t=0ms 的坐标 (0, 0)！
        var serverPos150 = quantizer.GetServerPositionAt(150L);
        Assert.Equal(0f, serverPos150.X, precision: 3);

        // t=175ms 时：t=100ms 的包抵达，服务端坐标跳变至 (0.6, 0)。
        var serverPos175 = quantizer.GetServerPositionAt(175L);
        Assert.Equal(0.6f, serverPos175.X, precision: 3);

        // 大角度 90° 转向（+X -> +Z）在 t=425ms 触发即时 SharpTurnFlush（不必等下一个 100ms 周期）。
        Assert.True(quantizer.RecordClientSample(425L, new Vector2(2.4f, 0.15f), clientFacingRad: 0f, isMoving: true));
        Assert.Equal(1, quantizer.SharpTurnFlushPacketCount);

        // 急停在 t=450ms 触发即时 StopFlush，抵达服务端时刻为 450 + 75 = 525ms。
        Assert.True(quantizer.RecordClientSample(450L, new Vector2(2.4f, 0.15f), clientFacingRad: 0f, isMoving: false));
        Assert.Equal(1, quantizer.StopFlushPacketCount);
        Assert.Equal(new Vector2(2.4f, 0.15f), quantizer.GetServerPositionAt(525L));

        // 服务端 tick 抖动：确定性落于 [0, 80ms]。
        for (uint id = 1; id <= 16; id++)
        {
            var j1 = quantizer.ComputeJitteredServerSnapMs(5000L, id, seed: 42) - 5000L;
            var j2 = quantizer.ComputeJitteredServerSnapMs(5000L, id, seed: 42) - 5000L;
            Assert.Equal(j1, j2);
            Assert.InRange(j1, 0L, 80L);
        }

        // 2. 验证 DeterministicDelayedTacticalExecutor 虚拟时钟延迟交付、脚本化延迟序列与 InvalidateEpoch 抢占取消。
        var simMs = 1000L;
        using var exec = new DeterministicDelayedTacticalExecutor(
            () => simMs,
            defaultSimulatedComputeLatencyMs: 20L,
            scriptedLatencySequenceMs: [20L, 12L, 30L]);

        var slot1 = exec.BeginSubmit();
        slot1.SelfPositionXZ = Vector2.Zero;
        slot1.ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f) };
        var gen1 = exec.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: simMs, nowSec: 1.0f);
        Assert.Equal(1, exec.PendingDeliveryCount);

        // 未到 deliverAtMs = 1020ms 前不可消费。
        simMs = 1015L;
        Assert.False(exec.TryConsumeLatestPlan(out _));

        // 到达 1020ms 原子交付。
        simMs = 1020L;
        Assert.True(exec.TryConsumeLatestPlan(out var delivered1));
        Assert.Equal(gen1, delivered1.Generation);
        Assert.Equal(20_000L, delivered1.SolveDurationMicroseconds);

        // 提交 gen2（延迟 12ms）后立即 InvalidateEpoch()：待交付方案必须立即被取消且旧纪元被废弃。
        var slot2 = exec.BeginSubmit();
        slot2.SelfPositionXZ = new Vector2(1f, 0f);
        slot2.ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f) };
        _ = exec.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: simMs, nowSec: 1.02f);
        Assert.Equal(1, exec.PendingDeliveryCount);

        exec.InvalidateEpoch();
        Assert.Equal(0, exec.PendingDeliveryCount);
        Assert.True(exec.PreemptedSolveCount >= 1);
        simMs = 1100L;
        Assert.False(exec.TryConsumeLatestPlan(out _));
        Assert.False(exec.TryGetActivePlan(out _));
    }

    // ==================== B1：TOP P2 索尼远近线（Party Synergy） ====================

    [Theory]
    [InlineData("game8")]
    [InlineData("moogle")]
    public void B1_TopP2PartySynergy_MidGlitchAndRemoteGlitch_MultiProfileJsonZeroLaggedHitsAndZeroSwapOscillation(string profilePresetId)
    {
        // 从声明式 JSON 文本热解析攻略流派（Game8 vs Moogle），验证零代码切流派。
        var basePreset = string.Equals(profilePresetId, "moogle", StringComparison.OrdinalIgnoreCase)
            ? StrategyProfile.CreatePreset(StrategyPresetKind.Moogle)
            : StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var profileJson = StrategyProfileCatalog.SerializeToJson(basePreset);
        Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);
        Assert.NotNull(profile);

        // ---- 1A. Mid Glitch [20y, 26y] + M/F 坐标系旋转 + 搭档 2.5y 偏移连续重投影（0 换槽震荡） ----
        {
            using var driver = new MechanicAvoidanceDriver(DriverJobProfile.ReaperMelee, arrivalDeadbandYalms: 0.25f);
            driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
            driver.BossOrigin = Vector2.Zero;
            driver.World.SetEncounter(CreateUltimateEncounter());
            driver.World.SetEntities([CreateBossEntity(BossId, "OmegaMF", Vector3.Zero)]);
            driver.World.SetCurrentTarget(BossId);

            // 8 人 4 对 PlayStation 符号，玩家为 D1（○），搭档为 MT（○）。
            const ulong partnerId = 1002UL;
            var mfRotation = MathF.PI / 6f; // 30° M/F 坐标系旋转
            var script = new TopPartySynergyScript(
                isRemoteGlitch: false,
                mfRotationRad: mfRotation,
                selfId: PlayerId,
                partnerId: partnerId,
                resolveAtSec: 4.5f);

            // 按同一 M/F 30° 坐标系与流派旋转计算搭档起始槽位，使搭档在 t ∈ [1.2s, 2.7s] 朝玩家方向偏移 2.5y（距离跌破 20y 触发连续重投影，但 0 离散换槽！）。
            var partnerBase = profile!.ApplyStrategyTransform(new Vector2(-10.5f, -3.0f), Vector2.Zero, mfRotation);
            var selfSlotBase = profile.ApplyStrategyTransform(new Vector2(10.5f, -3.0f), Vector2.Zero, mfRotation);
            var driftDir = Vector2.Normalize(selfSlotBase - partnerBase);

            driver.EnableV2UltimateMode(profile, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 101);
            SetupTopPartySynergyParty(driver, partnerId, isRemoteGlitch: false, partnerStartXZ: partnerBase, selfStartXZ: selfSlotBase - (driftDir * 1.5f));
            driver.AddV2TruthTetherCheck(new V2TruthTetherCheck(
                ResolveAtSec: 4.5f,
                PartnerEntityId: partnerId,
                MinDistanceYalms: 20.0f,
                MaxDistanceYalms: 26.0f,
                Label: $"TOP-MidGlitch-{profilePresetId}"));

            var report = driver.RunForV2(
                totalMs: 4_900,
                stepMs: 25,
                onBeforeStep: (d, t) =>
                {
                    var driftAlpha = Math.Clamp((t - 1.2f) / 1.5f, 0f, 1f);
                    var partnerXZ = partnerBase + (driftDir * (2.5f * driftAlpha));
                    UpdatePartyMemberPosition(d, partnerId, partnerXZ);
                });

            Assert.Equal(0, report.LaggedTruthHitCount);
            Assert.Empty(report.LaggedTruthHits);
            Assert.Equal(0, report.MaxRebindsInSingleStage);
            Assert.Equal(0, report.TotalRebinds);
            Assert.True(report.ContinuousBandReprojectionCount >= 1, "Expected continuous band reprojection on 2.5y partner drift without discrete swap.");
        }

        // ---- 1B. Remote Glitch >= 35y 极限拉距触发疾跑 + 0 滞后真值易伤 ----
        {
            using var driver = new MechanicAvoidanceDriver(DriverJobProfile.ReaperMelee, arrivalDeadbandYalms: 0.25f);
            driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
            driver.BossOrigin = Vector2.Zero;
            driver.World.SetEncounter(CreateUltimateEncounter());
            driver.World.SetEntities([CreateBossEntity(BossId, "OmegaMF", Vector3.Zero)]);
            driver.World.SetCurrentTarget(BossId);

            const ulong partnerId = 1002UL;
            var script = new TopPartySynergyScript(
                isRemoteGlitch: true,
                mfRotationRad: 0f,
                selfId: PlayerId,
                partnerId: partnerId,
                resolveAtSec: 3.4f);

            driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 102);
            // 搭档在西侧 (-18.5, 0)，玩家初始偏向西中 (-1.5, 0) 需跨 20y 拉到东边缘 (+18.5, 0)（3.4s 内 6.0y/s 必死，必须交疾跑！）。
            SetupTopPartySynergyParty(driver, partnerId, isRemoteGlitch: true, partnerStartXZ: new Vector2(-18.5f, 0f), selfStartXZ: new Vector2(-1.5f, 0f));
            driver.AddV2TruthTetherCheck(new V2TruthTetherCheck(
                ResolveAtSec: 3.4f,
                PartnerEntityId: partnerId,
                MinDistanceYalms: 35.0f,
                MaxDistanceYalms: float.PositiveInfinity,
                Label: $"TOP-RemoteGlitch-{profilePresetId}"));

            var report = driver.RunForV2(totalMs: 3_800, stepMs: 25);

            Assert.True(report.SprintTriggerCount >= 1, $"Expected Remote Glitch extreme stretch to trigger real Sprint ({profilePresetId}).");
            Assert.Equal(0, report.LaggedTruthHitCount);
            Assert.Empty(report.LaggedTruthHits);
            Assert.Equal(0, report.MaxRebindsInSingleStage);
        }
    }

    // ==================== B2：FRU P3 时间压缩·绝（Ultimate Relativity） ====================

    [Fact]
    public void B2_FruP3UltimateRelativity_ShortMediumLongCausalChainReturnAnchorAndShadoweyePreLock()
    {
        var profileJson = StrategyProfileCatalog.SerializeToJson(StrategyProfile.CreatePreset(StrategyPresetKind.Game8));
        Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);

        using var driver = new MechanicAvoidanceDriver(DriverJobProfile.BlackMageCaster, arrivalDeadbandYalms: 0.25f);
        driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
        driver.BossOrigin = Vector2.Zero;
        driver.World.SetEncounter(CreateUltimateEncounter());
        driver.World.SetEntities([CreateBossEntity(BossId, "OracleOfDarkness", Vector3.Zero)]);
        driver.World.SetCurrentTarget(BossId);
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(4.0f, 0f, 0f), FacingRadians = 0f });

        // 完整真实 11s / 21s / 31s 短/中/长因果链 + t=18s Return 放置（东侧诱饵但 t=31s 东半场必死，反向剪枝强制西侧落点）
        // + t=30.0s Return 定身前 >= 350ms 朝外锁向防 Shadoweye 视线死宣！
        var plannedWestReturnAnchor = new Vector2(-9.0f, 0f);
        var shadoweyeArc = ForbiddenFacingArc.FromGazeSource(
            selfPosXZ: plannedWestReturnAnchor,
            sourcePosXZ: Vector2.Zero,
            halfAngleRad: MathF.PI / 3f,
            activateAtSec: 30.0f,
            expireAtSec: 32.0f,
            isReturnStun: true);

        var script = new FruUltimateRelativityScript(
            selfId: PlayerId,
            shortSnapSec: 11.0f,
            returnPlaceSec: 18.0f,
            mediumSnapSec: 21.0f,
            returnStunSec: 30.0f,
            longReturnSnapSec: 31.0f,
            safeWestAnchorXZ: plannedWestReturnAnchor);

        driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 201);
        driver.V2PeriodicSubmitIntervalMs = 100L; // 10Hz 保鲜（<= 150ms 陈旧预算），快速跑完完整 32s 绝本轴

        // 服务端真值危险：
        // 1) t=11s Short 波（中场沙漏激光），2) t=21s Medium 波（南半场火圈），3) t=31s Long/Return 东半场即死 AOE（x > -2）！
        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateCircle(Vector2.Zero, radiusYalms: 4.5f, startSec: 11.0f, endSec: 11.4f, id: 2101),
            ServerAnnouncedAtMs: 0L));
        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateRect(new Vector2(0f, 9.0f), 0f, 9.0f, 18.0f, 9.0f, startSec: 21.0f, endSec: 21.4f, id: 2102),
            ServerAnnouncedAtMs: 14_000L));
        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateRect(new Vector2(8.0f, 0f), 0f, 20.0f, 10.0f, 20.0f, startSec: 31.0f, endSec: 31.6f, id: 2103),
            ServerAnnouncedAtMs: 0L));

        driver.AddV2ReturnAnchorEvent(new V2ReturnAnchorTruthEvent(
            PlaceAtSec: 18.0f,
            ReturnAtSec: 31.0f,
            ExpectedSafeAnchorXZ: plannedWestReturnAnchor,
            MaxAllowedErrorYalms: 0.50f));
        driver.AddV2TruthFacingCheck(new V2TruthFacingCheck(
            SnapAtSec: 31.0f,
            StunAtSec: 30.0f,
            RequiredPreLockSec: 0.35f,
            ForbiddenArc: shadoweyeArc,
            Label: "FRU-P3-Shadoweye"));

        var report = driver.RunForV2(totalMs: 32_000, stepMs: 50);

        Assert.NotNull(report.RecordedReturnAnchorXZ);
        Assert.True(report.RecordedReturnAnchorXZ!.Value.X < -2.0f, $"Return anchor must prune east dead-end and place west, actual={report.RecordedReturnAnchorXZ}");
        Assert.NotNull(report.ReturnLandingErrorYalms);
        Assert.True(report.ReturnLandingErrorYalms!.Value < 0.50f, $"Expected Return landing error < 0.50y, actual={report.ReturnLandingErrorYalms:F3}y");
        Assert.Equal(0, report.FacingViolationCount);
        Assert.Equal(0, report.LaggedTruthHitCount);
        Assert.Empty(report.LaggedTruthHits);
    }

    // ==================== B3：FRU P4 结晶时间（Crystallize Time） ====================

    [Fact]
    public void B3_FruP4CrystallizeTime_ActionEffectZeroMsTrailingWaveCrystalExclusionAnd63sReservation()
    {
        var baseProfile = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        baseProfile.SprintWindows.Add(new StrategySprintWindowDto
        {
            PhaseId = "p4_ct",
            Tag = TimelineSprintReservationAdvisor.MandatorySprintTag,
            WindowStartSec = 6.2f,
            WindowEndSec = 10.0f,
            IsMandatory = true
        });
        var profileJson = StrategyProfileCatalog.SerializeToJson(baseProfile);
        Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);

        // 构造真实 FRU P4 跨阶段时间轴：p4_darklit -> p4_ct（< 55s 内存在 Crystallize Time 硬性疾跑窗口，触发 63s 跨阶段预留）。
        var ctSprintEvents = new TimelineEncounterEvent[]
        {
            new(
                "ct-sprint",
                200,
                34501u,
                "Crystallize Time",
                3000,
                3000,
                TimelineEncounterEventKind.Mechanic,
                TimelineDamageType.Magical,
                TimelineEventSeverity.Lethal,
                "p4_ct",
                tags: [TimelineSprintReservationAdvisor.MandatorySprintTag])
        };
        var fruP4Schedule = new TimelineSchedule(
            120_000,
            [],
            [],
            [],
            [],
            [],
            new TimelinePhaseGraph("p4_darklit",
            [
                new("p4_darklit", "Darklit Dragonsong", null, [], [], [
                    new("p4_ct", TimelinePhaseTrigger.Time(6_000), Priority: 1)
                ], []),
                new("p4_ct", "Crystallize Time", null, [], ctSprintEvents, [], [])
            ]));

        using var driver = new MechanicAvoidanceDriver(DriverJobProfile.ReaperMelee, arrivalDeadbandYalms: 0.25f);
        driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
        driver.BossOrigin = Vector2.Zero;
        driver.TimelineSchedule = fruP4Schedule;
        driver.ActivePhaseId = "p4_darklit";
        driver.TimelinePhaseStateOverride = new TimelinePhaseState("p4_darklit", 0, 0);
        driver.World.SetEncounter(CreateUltimateEncounter());
        driver.World.SetEntities([CreateBossEntity(BossId, "UsurperAndOracle", Vector3.Zero)]);
        driver.World.SetCurrentTarget(BossId);
        // 玩家起始于中带 (0, -2.0)，南侧有波次间隔 1.2s 的 Tidal Light 穿浪，北侧 (0, -14) 有友方水晶 Fragment of Fate（2.5 + 6.0 = 8.5y 禁区，封死 z <= -5.5）！
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, -2.0f) });

        var crystalCenter = new Vector2(0f, -14.0f);
        const uint tidalRuleId = 3100u;

        var script = new FruCrystallizeTimeScript(
            tidalRuleId: tidalRuleId,
            crystalCenterXZ: crystalCenter,
            mandatorySprintStartSec: 6.2f);

        driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 301);

        // 前置 <55s 软窗（t = 1.0s）尝试申请非致命 UptimeOptimization 疾跑 -> 必须严格服从 63s 预留封锁，绝不可预支！
        driver.V2SoftSprintAttemptProvider = t =>
        {
            if (t >= 0.8f && t <= 1.8f)
            {
                var nowMs = driver.World.MonotonicTimeMs;
                return new SprintScheduleRequest(
                    EarliestMs: nowMs,
                    PonrMs: nowMs + 1_000,
                    DeadlineMs: nowMs + 1_500,
                    Priority: SprintSchedulePriority.UptimeOptimization,
                    Source: "pre-ct-soft-attempt");
            }

            return null;
        };

        // Tidal Light 连续 3 波（步进 1.2s 间隔，与剧本 TrailingWaveSpec 严格同几何）：
        // Wave 0（z ∈ [0.25, 4.75]）在 t=2.8s 结算 -> 收到实测 ActionEffect 0ms 即时解封穿尾踏入！
        // Wave 1（z ∈ [-4.25, +0.25]）在 t=4.0s 结算（Wave 0 后 1.2s）-> 逼迫玩家趁 ActionEffect 0ms 解封穿入南侧避开 Wave 1 与北侧水晶！
        // Wave 2（z ∈ [-8.75, -4.25]）在 t=5.2s 结算。
        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateRect(new Vector2(0f, 2.5f), 0f, 2.25f, 18.0f, 2.25f, startSec: 2.8f, endSec: 2.95f, id: 3101),
            ServerAnnouncedAtMs: 0L,
            CheckEntireWindow: false,
            ApplyServerTickJitter: false,
            ConfirmedByActionEffect: false,
            TrailingRuleId: tidalRuleId,
            TrailingWaveIndex: 0));
        driver.ScheduleV2TrailingWaveActionEffect(tidalRuleId, waveIndex: 0, serverResolvedAtSec: 2.85f);

        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateRect(new Vector2(0f, -2.0f), 0f, 2.25f, 18.0f, 2.25f, startSec: 4.0f, endSec: 4.15f, id: 3102),
            ServerAnnouncedAtMs: 0L,
            CheckEntireWindow: false,
            ApplyServerTickJitter: false,
            ConfirmedByActionEffect: false,
            TrailingRuleId: tidalRuleId + 1u,
            TrailingWaveIndex: 0));
        driver.ScheduleV2TrailingWaveActionEffect(tidalRuleId + 1u, waveIndex: 0, serverResolvedAtSec: 4.05f);

        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateRect(new Vector2(0f, -6.5f), 0f, 2.25f, 18.0f, 2.25f, startSec: 5.2f, endSec: 5.35f, id: 3103),
            ServerAnnouncedAtMs: 0L,
            CheckEntireWindow: false,
            ApplyServerTickJitter: false,
            ConfirmedByActionEffect: false,
            TrailingRuleId: tidalRuleId + 2u,
            TrailingWaveIndex: 0));

        // 友方水晶 Fragment of Fate 保护真值校验（在 t=4.2s 与 t=8.5s 玩家携带 6.0y AOE 均不得波及水晶 2.5+6.0=8.5y）。
        driver.AddV2TruthCrystalCheck(new V2TruthCrystalCheck(4.2f, crystalCenter, 8.5f, "FragmentOfFate-Wave1"));
        driver.AddV2TruthCrystalCheck(new V2TruthCrystalCheck(8.5f, crystalCenter, 8.5f, "FragmentOfFate-SpiritTaker"));

        var report = driver.RunForV2(
            totalMs: 9_200,
            stepMs: 25,
            onBeforeStep: (d, t) =>
            {
                if (t >= 6.0f)
                {
                    d.ActivePhaseId = "p4_ct";
                    d.TimelinePhaseStateOverride = new TimelinePhaseState("p4_ct", (long)((t - 6.0f) * 1000f), 1);
                }
                else
                {
                    d.ActivePhaseId = "p4_darklit";
                    d.TimelinePhaseStateOverride = new TimelinePhaseState("p4_darklit", (long)(t * 1000f), 0);
                }
            });

        Assert.Equal(0, report.SprintReservationViolationCount);
        Assert.True(
            report.LaggedTruthHitCount == 0,
            report.LaggedTruthHitCount == 0
                ? string.Empty
                : $"B3 lagged hits={report.LaggedTruthHitCount}: {string.Join(" | ", report.LaggedTruthHits.Select(h => $"t={h.TimeSec:F2}s id={h.HazardId} pos={h.PlayerPositionXZ} sdf={h.SignedDistanceYalms:F3} src={h.Source}"))}");
        Assert.Empty(report.LaggedTruthHits);
        Assert.True(report.SprintTriggerCount >= 1, "Expected mandatory Crystallize Time stretch to trigger Sprint after reservation window opens.");
        // 严禁在 t < 5.5s 的前置软窗内偷跑疾跑！
        var firstSprintSec = report.V2Frames[report.SprintTriggerFrames[0]].TimeMs / 1000f;
        Assert.True(firstSprintSec >= 5.5f, $"Expected Sprint reserved until mandatory CT window (>=5.5s), fired early at {firstSprintSec:F2}s");
    }

    // ==================== B4：TOP P1 Looper → Pantokrator 连续段（含 RDM 1249 / NIN 496 护栏） ====================

    [Fact]
    public void B4_TopP1LooperToPantokrator_63sReservation10HzContinuousRunAndRdmNinGuardrails()
    {
        var profileJson = StrategyProfileCatalog.SerializeToJson(StrategyProfile.CreatePreset(StrategyPresetKind.Game8));
        Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);

        // 构造真实跨阶段 TimelineSchedule：looper -> pantokrator（pantokrator 带 "sprint_required" 标签，63s 内硬预留）。
        var pantoEvents = new TimelineEncounterEvent[]
        {
            new(
                "panto-sprint",
                500,
                31501u,
                "Pantokrator",
                3000,
                3000,
                TimelineEncounterEventKind.Mechanic,
                TimelineDamageType.Magical,
                TimelineEventSeverity.High,
                "pantokrator",
                tags: [TimelineSprintReservationAdvisor.SprintRequiredTag])
        };
        var topSchedule = new TimelineSchedule(
            120_000,
            [],
            [],
            [],
            [],
            [],
            new TimelinePhaseGraph("looper",
            [
                new("looper", "Looper", null, [], [], [
                    new("pantokrator", TimelinePhaseTrigger.Time(4_000), Priority: 1)
                ], []),
                new("pantokrator", "Pantokrator", null, [], pantoEvents, [], [])
            ]));

        // ---- Case A：RDM Dualcast(1249) 软窗保护 + Looper 严禁预支疾跑 + Pantokrator 10Hz 连续跑动（267ms 边界） ----
        {
            using var driver = new MechanicAvoidanceDriver(DriverJobProfile.RedMageCaster, arrivalDeadbandYalms: 0.25f);
            driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
            driver.BossOrigin = Vector2.Zero;
            driver.TimelineSchedule = topSchedule;
            driver.ActivePhaseId = "looper";
            driver.V2ContinuousRunStageMask = 0b1110u; // Pantokrator 连续跑动段清除 StopAtStageAnchor -> 启用 267ms 10Hz 切边裕度！
            driver.World.SetEncounter(CreateUltimateEncounter());
            driver.World.SetEntities([CreateBossEntity(BossId, "Omega", Vector3.Zero)]);
            driver.World.SetCurrentTarget(BossId);
            driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, 8.0f) });

            var script = new TopLooperPantokratorScript(selfId: PlayerId, looperEndSec: 4.0f);
            driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 401);
            SetupLooperQueueParty(driver);

            // Looper 阶段（t=1.0..2.0s）小偏移软窗尝试申请疾跑 -> 必须被 63s 跨阶段预留完全拦下！
            driver.V2SoftSprintAttemptProvider = t =>
            {
                if (t >= 1.0f && t <= 2.0f)
                {
                    var nowMs = driver.World.MonotonicTimeMs;
                    return new SprintScheduleRequest(nowMs, nowMs + 800, nowMs + 1_200, SprintSchedulePriority.UptimeOptimization, "looper-small-offset");
                }

                return null;
            };

            // Pantokrator 连续追踪黄圈 + 旋转激光真值校验（严格走 10Hz 滞后真值坐标）。
            driver.AddV2TruthHazard(new V2TruthHazardSpec(
                HazardPrimitive.CreateCircle(new Vector2(0f, 8.0f), 4.2f, startSec: 5.5f, endSec: 5.8f, id: 4101),
                ServerAnnouncedAtMs: 4_000L));
            driver.AddV2TruthHazard(new V2TruthHazardSpec(
                HazardPrimitive.CreateCircle(new Vector2(7.5f, 3.0f), 4.2f, startSec: 7.2f, endSec: 7.5f, id: 4102),
                ServerAnnouncedAtMs: 5_200L));
            driver.AddV2TruthHazard(new V2TruthHazardSpec(
                HazardPrimitive.CreateCircle(new Vector2(7.5f, -5.0f), 4.2f, startSec: 9.0f, endSec: 9.3f, id: 4103),
                ServerAnnouncedAtMs: 6_800L));

            var dualcastApplied = false;
            var dualcastCleared = false;

            var report = driver.RunForV2(
                totalMs: 9_800,
                stepMs: 25,
                onBeforeStep: (d, t) =>
                {
                    if (t >= 4.0f)
                    {
                        d.ActivePhaseId = "pantokrator";
                        d.TimelinePhaseStateOverride = new TimelinePhaseState("pantokrator", (long)((t - 4.0f) * 1000f), 1);
                    }
                    else
                    {
                        d.ActivePhaseId = "looper";
                        d.TimelinePhaseStateOverride = new TimelinePhaseState("looper", (long)(t * 1000f), 0);
                    }

                    // 进入 Pantokrator Soft 窗前挂上 RDM Dualcast(1249)，0.5s 后消耗释放，验证 0 非 PONR 吞连咏！
                    if (!dualcastApplied && t >= 3.90f && t < 4.45f)
                    {
                        dualcastApplied = true;
                        d.World.SetStatuses([new StatusSnapshot(PlayerId, SprintJobGuardrails.RedMageDualcastStatusId, PlayerId, 15_000, 1)]);
                    }
                    else if (dualcastApplied && !dualcastCleared && t >= 4.45f)
                    {
                        dualcastCleared = true;
                        d.World.SetStatuses([]);
                    }
                });

            Assert.Equal(0, report.SprintReservationViolationCount);
            Assert.Equal(0, report.NonPonrJobDisruptionCount);
            Assert.Equal(0, report.LaggedTruthHitCount);
            Assert.Empty(report.LaggedTruthHits);
            Assert.True(report.SprintTriggerCount >= 1, "Expected Pantokrator mandatory sprint to trigger for RDM.");
            var rdmSprintSec = report.V2Frames[report.SprintTriggerFrames[0]].TimeMs / 1000f;
            Assert.True(rdmSprintSec >= 4.45f, $"Expected RDM Sprint deferred until Dualcast(1249) cleared (>=4.45s), fired at {rdmSprintSec:F2}s");
            Assert.True(report.Periodic10HzPackets >= 8, $"Expected sustained 10Hz continuous movement packets, actual={report.Periodic10HzPackets}");
        }

        // ---- Case B：NIN Mudra(496) 软窗保护 + Hard PONR 保命兜底（0 非 PONR 吞结印 & 0 吃伤） ----
        {
            using var driver = new MechanicAvoidanceDriver(DriverJobProfile.NinjaMelee, arrivalDeadbandYalms: 0.25f);
            driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
            driver.BossOrigin = Vector2.Zero;
            driver.TimelineSchedule = topSchedule;
            driver.ActivePhaseId = "pantokrator";
            driver.TimelinePhaseStateOverride = new TimelinePhaseState("pantokrator", 0, 1);
            driver.V2ContinuousRunStageMask = 0b1111u;
            driver.World.SetEncounter(CreateUltimateEncounter());
            driver.World.SetEntities([CreateBossEntity(BossId, "Omega", Vector3.Zero)]);
            driver.World.SetCurrentTarget(BossId);
            driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(-12.0f, 0f, 0f) });

            // 极限必死距离（19.5y / 2.95s 窗 -> 必须进入 Hard PONR 抢交疾跑保命，即便身上仍挂 NIN Mudra 496）。
            var script = new HardPonrSprintRescueScript(targetXZ: new Vector2(8.0f, 0f), resolveAtSec: 3.1f);
            driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: 402);

            driver.AddV2TruthHazard(new V2TruthHazardSpec(
                HazardPrimitive.CreateRect(new Vector2(-4.0f, 0f), 0f, 20.0f, 9.0f, 20.0f, startSec: 3.1f, endSec: 3.5f, id: 4201),
                ServerAnnouncedAtMs: 0L));

            // 全程保持 NIN Mudra(496)，验证 Soft 窗绝对不吞，仅在 Hard PONR 窗口触发合法保命疾跑！
            driver.World.SetStatuses([new StatusSnapshot(PlayerId, SprintJobGuardrails.NinjaMudraStatusId, PlayerId, 6_000, 1)]);

            var report = driver.RunForV2(totalMs: 3_500, stepMs: 25);

            Assert.Equal(0, report.NonPonrJobDisruptionCount);
            Assert.Equal(0, report.LaggedTruthHitCount);
            Assert.Empty(report.LaggedTruthHits);
            Assert.True(report.SprintTriggerCount >= 1, "Expected Hard PONR to override Mudra(496) and fire lifesaving Sprint.");
        }
    }

    // ==================== B5：TEA Wormhole / 未来观测 α+β（复合压测 + 多随机队友扰动种子） ====================

    [Theory]
    [InlineData(TeaPerturbationKind.HighSpeedPassThrough, 501, 0, 0)]
    [InlineData(TeaPerturbationKind.HumanHesitationOneSecond, 502, 0, 0)]
    [InlineData(TeaPerturbationKind.LowSpeedWrongSlotOccupancy, 503, 1, 1)]
    [InlineData(TeaPerturbationKind.AllyDeathOnVitalSlot, 504, 1, 1)]
    public void B5_TeaWormholeAndFateCalibration_CloneReplayStillnessCompoundDisplacementAndPerturbationSeeds(
        TeaPerturbationKind perturbation,
        int seed,
        int expectedMinRebinds,
        int expectedMaxRebinds)
    {
        var profileJson = StrategyProfileCatalog.SerializeToJson(StrategyProfile.CreatePreset(StrategyPresetKind.Game8));
        Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);

        using var driver = new MechanicAvoidanceDriver(DriverJobProfile.ReaperMelee, arrivalDeadbandYalms: 0.25f);
        driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 18f);
        driver.BossOrigin = Vector2.Zero;
        driver.World.SetEncounter(CreateUltimateEncounter());
        driver.World.SetEntities([CreateBossEntity(BossId, "PerfectAlexander", Vector3.Zero)]);
        driver.World.SetCurrentTarget(BossId);

        // 玩家起始位置 (0, -2)，标准槽位 0 位于 (-7.5, -5.0)，空槽位 1 位于 (+7.5, -5.0)。
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(0f, 0f, -2.0f) });
        const ulong rogueAllyId = 1002UL;
        const ulong vitalAllyId = 1003UL;

        var stillnessSnapSec = 5.4f;
        var stillnessEndSec = 6.0f;
        var stillnessRemovedSec = 6.15f;
        var compoundTriggerSec = 8.4f;

        var script = new TeaWormholeFateScript(
            selfId: PlayerId,
            cloneId: 9001UL,
            slotResolveSec: 4.4f,
            stillnessSnapSec: stillnessSnapSec,
            stillnessEndSec: stillnessEndSec,
            stillnessRemovedSec: stillnessRemovedSec,
            compoundTriggerSec: compoundTriggerSec);

        driver.EnableV2UltimateMode(profile!, script, NetworkSimulationProfile.Standard150Ms, simulatedComputeLatencyMs: 20L, serverJitterSeed: seed);
        SetupTeaParty(driver, rogueAllyId, vitalAllyId, perturbation);

        // 1) 静止命令真值校验（<= 400ms 提前零输入 + 必须等 StatusRemoved 才解禁！）。
        driver.AddV2TruthStillnessCheck(new V2TruthStillnessCheck(
            SnapAtSec: stillnessSnapSec,
            ScheduledEndSec: stillnessEndSec,
            StatusRemovedAtSec: stillnessRemovedSec,
            Label: $"TEA-Stillness-{perturbation}"));

        // 2) 击退 + 强制移动复合位移真值事件（向西击退 8y + 向南强移 5y，均必须留在 18y 场地内 0 掉崖！）。
        driver.AddV2CompoundDisplacementEvent(new V2CompoundDisplacementTruthEvent(
            TriggerAtSec: compoundTriggerSec,
            Knockback: KnockbackPreImage.CreateDirectional(new Vector2(1f, 0f), distanceYalms: 6.0f, impactSec: compoundTriggerSec, durationSec: 0.4f),
            ForcedMarch: new ForcedMarchSpec
            {
                IsActive = true,
                DirectionKind = ForcedMarchDirectionKind.FixedWorldDirection,
                DistanceYalms = 4.0f,
                TriggerSec = compoundTriggerSec + 0.4f,
                DurationSec = 0.5f,
                FixedWorldFacingRad = 0f
            },
            RespectAntiKnockbackImmunity: true));

        // 3) 分身延迟投影大圈危险（t = 4.4s 结算于中场 (0, 2)，检验玩家已就位合法槽位 0 吃伤）。
        driver.AddV2TruthHazard(new V2TruthHazardSpec(
            HazardPrimitive.CreateCircle(new Vector2(0f, 3.0f), 4.0f, startSec: 4.4f, endSec: 4.7f, id: 5101),
            ServerAnnouncedAtMs: 0L));

        var allyDiedTriggered = false;
        var report = driver.RunForV2(
            totalMs: 9_400,
            stepMs: 25,
            onBeforeStep: (d, t) =>
            {
                switch (perturbation)
                {
                    case TeaPerturbationKind.HighSpeedPassThrough:
                        // 队友以 6.5 y/s 高速横穿玩家标准槽位 (-7.5, -5.0) -> 严禁触发误让！
                        var passX = -13.5f + (t * 6.5f);
                        UpdatePartyMemberPosition(d, rogueAllyId, new Vector2(MathF.Min(12.0f, passX), -5.0f));
                        break;

                    case TeaPerturbationKind.HumanHesitationOneSecond:
                        // 队友开场迟疑 1.0s 静止在槽位边缘，1.0s 后平稳归位自己的东槽位 -> 严禁触发误让！
                        var hesPos = t < 1.0f
                            ? new Vector2(-6.5f, -5.0f)
                            : Vector2.Lerp(new Vector2(-6.5f, -5.0f), new Vector2(0f, -11.0f), Math.Clamp((t - 1.0f) / 1.5f, 0f, 1f));
                        UpdatePartyMemberPosition(d, rogueAllyId, hesPos);
                        break;

                    case TeaPerturbationKind.LowSpeedWrongSlotOccupancy:
                        // 队友低速占错玩家标准槽位 (-7.5, -5.0) 持续超过驻留阈值，触发 1 次补位后即便 2.6s 离开也不得因 Tabu 锁震荡回跳！
                        var occPos = t < 2.6f
                            ? new Vector2(-7.5f, -5.0f)
                            : new Vector2(-12.0f, 2.0f);
                        UpdatePartyMemberPosition(d, rogueAllyId, occPos);
                        break;

                    case TeaPerturbationKind.AllyDeathOnVitalSlot:
                        // 启动保护期内（t = 0.4s）必踩塔队友阵亡 -> 立即单次重绑定补位（<= 1 次，0 震荡）！
                        if (!allyDiedTriggered && t >= 0.40f)
                        {
                            allyDiedTriggered = true;
                            MarkPartyMemberDead(d, vitalAllyId);
                        }

                        break;
                }
            });

        Assert.Equal(0, report.LaggedTruthHitCount);
        Assert.Empty(report.LaggedTruthHits);
        Assert.Equal(0, report.StillnessViolationCount);
        Assert.Equal(0, report.BaseReport.OutOfBoundsViolationCount);
        Assert.InRange(report.TotalRebinds, expectedMinRebinds, expectedMaxRebinds);
        Assert.True(report.MaxRebindsInSingleStage <= 1, $"Expected <= 1 rebind per stage (zero oscillation), actual={report.MaxRebindsInSingleStage}");
    }

    // ==================== 额外门禁：主线程护栏 0 B / <0.15ms & 100% 比特级确定性复现 ====================

    [Fact]
    public void V2Gates_MainThreadGuardZeroAllocSub015MsAndBitExactDeterminismAcrossRuns()
    {
        // 运行两次完全相同种子 + 脚本化虚拟延迟序列 [12, 24, 18, 20] 的绝本仿真（含 Remote 疾跑触发 + 10Hz 量化 + 搭档位移）。
        static V2UltimateSimulationReport RunDeterministicBenchmark()
        {
            var profileJson = StrategyProfileCatalog.SerializeToJson(StrategyProfile.CreatePreset(StrategyPresetKind.Game8));
            Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(profileJson, out var profile, out var err), err);

            using var driver = new MechanicAvoidanceDriver(DriverJobProfile.ReaperMelee, arrivalDeadbandYalms: 0.25f);
            driver.FixedArena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
            driver.BossOrigin = Vector2.Zero;
            driver.World.SetEncounter(CreateUltimateEncounter());
            driver.World.SetEntities([CreateBossEntity(BossId, "OmegaMF", Vector3.Zero)]);
            driver.World.SetCurrentTarget(BossId);

            const ulong partnerId = 1002UL;
            var script = new TopPartySynergyScript(
                isRemoteGlitch: true,
                mfRotationRad: 0f,
                selfId: PlayerId,
                partnerId: partnerId,
                resolveAtSec: 3.4f);

            driver.EnableV2UltimateMode(
                profile!,
                script,
                NetworkSimulationProfile.Standard150Ms,
                simulatedComputeLatencyMs: 20L,
                scriptedComputeLatenciesMs: [12L, 24L, 18L, 20L],
                serverJitterSeed: 777);

            SetupTopPartySynergyParty(driver, partnerId, isRemoteGlitch: true, partnerStartXZ: new Vector2(-18.5f, 0f), selfStartXZ: new Vector2(-1.5f, 0f));
            driver.AddV2TruthTetherCheck(new V2TruthTetherCheck(3.4f, partnerId, 35.0f, float.PositiveInfinity, "DetGate-Remote"));

            // 预热 Tier 1 JIT 以获得真实主线程护栏零分配与亚 0.15ms 读数。
            driver.WarmupV2HotPath(64);
            driver.WarmupFramesForPerfStats = 4;

            return driver.RunForV2(totalMs: 3_800, stepMs: 25, steadyStateStartFrame: 4);
        }

        var run1 = RunDeterministicBenchmark();
        var run2 = RunDeterministicBenchmark();

        // 1. 门禁 A：主线程同步护栏热路径严格 0 B 堆分配且 < 0.15ms（Release 严控 150us，Debug 无内联按 4x 放宽避免假红）。
        Assert.Equal(0L, run1.SteadyStateMaxGuardAllocatedBytes);
        Assert.Equal(0L, run2.SteadyStateMaxGuardAllocatedBytes);
#if DEBUG
        const double maxAvgGuardUs = 600.0;
#else
        const double maxAvgGuardUs = 150.0;
#endif
        Assert.True(
            run1.AverageGuardMicroseconds < maxAvgGuardUs,
            $"Expected SyncRealtimeGuard average latency < {maxAvgGuardUs:F0}us, actual={run1.AverageGuardMicroseconds:F1}us (max={run1.MaxGuardMicroseconds}us)");

        // 2. 门禁 B：两次同种子运行的每帧轨迹、朝向、代际号与疾跑触发帧 100% 比特级完全一致！
        Assert.Equal(0, run1.LaggedTruthHitCount);
        Assert.Equal(0, run2.LaggedTruthHitCount);
        Assert.True(run1.SprintTriggerCount >= 1);
        Assert.Equal(run1.SprintTriggerFrames, run2.SprintTriggerFrames);
        Assert.Equal(run1.V2Frames.Count, run2.V2Frames.Count);

        for (var i = 0; i < run1.V2Frames.Count; i++)
        {
            var f1 = run1.V2Frames[i];
            var f2 = run2.V2Frames[i];
            Assert.Equal(f1.TimeMs, f2.TimeMs);
            Assert.Equal(BitConverter.SingleToInt32Bits(f1.Position3D.X), BitConverter.SingleToInt32Bits(f2.Position3D.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(f1.Position3D.Y), BitConverter.SingleToInt32Bits(f2.Position3D.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(f1.Position3D.Z), BitConverter.SingleToInt32Bits(f2.Position3D.Z));
            Assert.Equal(BitConverter.SingleToInt32Bits(f1.FacingRad), BitConverter.SingleToInt32Bits(f2.FacingRad));
            Assert.Equal(f1.ActivePlanGeneration, f2.ActivePlanGeneration);
            Assert.Equal(f1.GuardReason, f2.GuardReason);
            Assert.Equal(f1.SprintTriggeredThisFrame, f2.SprintTriggeredThisFrame);
            Assert.Equal(f1.SelfSlotIndex, f2.SelfSlotIndex);
        }

        _output.WriteLine(
            $"V2Gates: frames={run1.V2Frames.Count}, avgGuardUs={run1.AverageGuardMicroseconds:F2}us, maxGuardUs={run1.MaxGuardMicroseconds}us, " +
            $"steadyGuardAlloc={run1.SteadyStateMaxGuardAllocatedBytes}B, packets={run1.TotalPositionPacketsSent} (10Hz={run1.Periodic10HzPackets}, stop={run1.StopFlushPackets}), " +
            $"maxLag={run1.MaxObservedPositionLagYalms:F3}y, asyncSolves={run1.CompletedAsyncSolves}, sprintTriggers={run1.SprintTriggerCount}");
    }

    // ==================== 辅助类型与极薄 8 原语剧本映射（零寻路/零疾跑手写逻辑） ====================

    /// <summary>B5 TEA 队友随机扰动测试类型。</summary>
    public enum TeaPerturbationKind : byte
    {
        /// <summary>队友高速斜穿路过玩家标准槽位。</summary>
        HighSpeedPassThrough = 0,

        /// <summary>队友开场迟疑 1.0s 后再归位。</summary>
        HumanHesitationOneSecond = 1,

        /// <summary>队友低速驻停占错玩家标准槽位。</summary>
        LowSpeedWrongSlotOccupancy = 2,

        /// <summary>必踩槽位队友阵亡需立即补位。</summary>
        AllyDeathOnVitalSlot = 3
    }

    private static EncounterSnapshot CreateUltimateEncounter() => new()
    {
        DutyState = DutyState.InProgress,
        InCombat = true,
        IsHighEndDuty = true,
        IsPvp = false,
        TerritoryId = 1122u
    };

    private static SimEntity CreateBossEntity(ulong objectId, string name, Vector3 pos) => new(
        new EntitySnapshot(
            ObjectId: objectId,
            DataId: 90001u,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 3.0f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 10_000_000,
            MaxHp: 10_000_000,
            CurrentMp: 0,
            MaxMp: 0,
            CurrentTargetObjectId: PlayerId),
        name);

    private static PartyMemberSnapshot CreateMember(byte slot, ulong id, JobId job, JobRole role, Vector2 posXZ, bool isDead = false) =>
        new(
            Slot: slot,
            ObjectId: id,
            JobId: job,
            Level: 100,
            CurrentHp: isDead ? 0u : 100_000u,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsDead: isDead)
        {
            Role = role,
            PositionYalms = new Vector3(posXZ.X, 0f, posXZ.Y),
            IsNpcBuddy = false,
            IsTargetable = true
        };

    private static void SetupTopPartySynergyParty(
        MechanicAvoidanceDriver driver,
        ulong partnerId,
        bool isRemoteGlitch,
        Vector2 partnerStartXZ,
        Vector2 selfStartXZ)
    {
        driver.World.SetPlayer(driver.World.Player with { PositionYalms = new Vector3(selfStartXZ.X, 0f, selfStartXZ.Y) });

        var xScale = isRemoteGlitch ? 18.0f : 11.5f;
        var party = new PartyMemberSnapshot[]
        {
            CreateMember(1, PlayerId, JobId.Reaper, JobRole.MeleeDps, selfStartXZ),
            CreateMember(2, partnerId, JobId.Warrior, JobRole.Tank, partnerStartXZ),
            CreateMember(3, 1003UL, JobId.DarkKnight, JobRole.Tank, new Vector2(-xScale, -6f)),
            CreateMember(4, 1004UL, JobId.WhiteMage, JobRole.Healer, new Vector2(-xScale, 3f)),
            CreateMember(5, 1005UL, JobId.Scholar, JobRole.Healer, new Vector2(-xScale, 8f)),
            CreateMember(6, 1006UL, JobId.Dragoon, JobRole.MeleeDps, new Vector2(xScale, -6f)),
            CreateMember(7, 1007UL, JobId.Bard, JobRole.RangedDps, new Vector2(xScale, 3f)),
            CreateMember(8, 1008UL, JobId.BlackMage, JobRole.MagicDps, new Vector2(xScale, 8f))
        };
        driver.World.SetParty(party);

        driver.SetV2PartyMetadata([
            new V2PartyMemberMeta(PlayerId, PartyPosition.D1, JobRole.MeleeDps, PairSymbol.Circle, PartnerEntityId: partnerId),
            new V2PartyMemberMeta(partnerId, PartyPosition.MT, JobRole.Tank, PairSymbol.Circle, PartnerEntityId: PlayerId),
            new V2PartyMemberMeta(1003UL, PartyPosition.ST, JobRole.Tank, PairSymbol.Triangle, PartnerEntityId: 1006UL),
            new V2PartyMemberMeta(1004UL, PartyPosition.H1, JobRole.Healer, PairSymbol.Square, PartnerEntityId: 1007UL),
            new V2PartyMemberMeta(1005UL, PartyPosition.H2, JobRole.Healer, PairSymbol.Cross, PartnerEntityId: 1008UL),
            new V2PartyMemberMeta(1006UL, PartyPosition.D2, JobRole.MeleeDps, PairSymbol.Triangle, PartnerEntityId: 1003UL),
            new V2PartyMemberMeta(1007UL, PartyPosition.D3, JobRole.RangedDps, PairSymbol.Square, PartnerEntityId: 1004UL),
            new V2PartyMemberMeta(1008UL, PartyPosition.D4, JobRole.MagicDps, PairSymbol.Cross, PartnerEntityId: 1005UL)
        ]);
    }

    private static void SetupLooperQueueParty(MechanicAvoidanceDriver driver)
    {
        driver.World.SetParty([
            CreateMember(1, PlayerId, JobId.RedMage, JobRole.MagicDps, new Vector2(0f, 8.0f)),
            CreateMember(2, 1002UL, JobId.Warrior, JobRole.Tank, new Vector2(0f, -8.0f)),
            CreateMember(3, 1003UL, JobId.WhiteMage, JobRole.Healer, new Vector2(-8.0f, 0f)),
            CreateMember(4, 1004UL, JobId.Dragoon, JobRole.MeleeDps, new Vector2(8.0f, 0f))
        ]);
        driver.SetV2PartyMetadata([
            new V2PartyMemberMeta(PlayerId, PartyPosition.D4, JobRole.MagicDps, DynamicRank: 1),
            new V2PartyMemberMeta(1002UL, PartyPosition.MT, JobRole.Tank, DynamicRank: 2),
            new V2PartyMemberMeta(1003UL, PartyPosition.H1, JobRole.Healer, DynamicRank: 3),
            new V2PartyMemberMeta(1004UL, PartyPosition.D1, JobRole.MeleeDps, DynamicRank: 4)
        ]);
    }

    private static void SetupTeaParty(
        MechanicAvoidanceDriver driver,
        ulong rogueAllyId,
        ulong vitalAllyId,
        TeaPerturbationKind perturbation)
    {
        var rogueStart = perturbation switch
        {
            TeaPerturbationKind.HighSpeedPassThrough => new Vector2(-13.5f, -5.0f),
            TeaPerturbationKind.HumanHesitationOneSecond => new Vector2(-6.5f, -5.0f),
            TeaPerturbationKind.LowSpeedWrongSlotOccupancy => new Vector2(-7.5f, -5.0f),
            _ => new Vector2(0f, -11.0f)
        };

        driver.World.SetParty([
            CreateMember(1, PlayerId, JobId.Reaper, JobRole.MeleeDps, new Vector2(0f, -2.0f)),
            CreateMember(2, rogueAllyId, JobId.Warrior, JobRole.Tank, rogueStart),
            CreateMember(3, vitalAllyId, JobId.WhiteMage, JobRole.Healer, new Vector2(7.5f, -5.0f)),
            CreateMember(4, 1004UL, JobId.Bard, JobRole.RangedDps, new Vector2(0f, 10.5f))
        ]);
        driver.SetV2PartyMetadata([
            new V2PartyMemberMeta(PlayerId, PartyPosition.D3, JobRole.MeleeDps),
            new V2PartyMemberMeta(rogueAllyId, PartyPosition.MT, JobRole.Tank),
            new V2PartyMemberMeta(vitalAllyId, PartyPosition.H1, JobRole.Healer),
            new V2PartyMemberMeta(1004UL, PartyPosition.D4, JobRole.RangedDps)
        ]);
    }

    private static void UpdatePartyMemberPosition(MechanicAvoidanceDriver driver, ulong entityId, Vector2 posXZ)
    {
        var partyBuf = new PartyMemberSnapshot[8];
        if (!driver.World.TryCopyParty(partyBuf, out var count))
            return;

        var updated = new PartyMemberSnapshot[count];
        for (var i = 0; i < count; i++)
        {
            updated[i] = partyBuf[i].ObjectId == entityId
                ? partyBuf[i] with { PositionYalms = new Vector3(posXZ.X, 0f, posXZ.Y) }
                : partyBuf[i];
        }

        driver.World.SetParty(updated);
    }

    private static void MarkPartyMemberDead(MechanicAvoidanceDriver driver, ulong entityId)
    {
        var partyBuf = new PartyMemberSnapshot[8];
        if (!driver.World.TryCopyParty(partyBuf, out var count))
            return;

        var updated = new PartyMemberSnapshot[count];
        for (var i = 0; i < count; i++)
        {
            updated[i] = partyBuf[i].ObjectId == entityId
                ? partyBuf[i] with { CurrentHp = 0, IsDead = true }
                : partyBuf[i];
        }

        driver.World.SetParty(updated);
    }

    // ==================== B1–B5 极薄绝本剧本映射器（仅发射 8 类正交原语） ====================

    /// <summary>B1 TOP P2 索尼远近线极薄映射脚本（仅发射 SlotAssignmentRule + CoupledBandConstraint）。</summary>
    private sealed class TopPartySynergyScript(
        bool isRemoteGlitch,
        float mfRotationRad,
        ulong selfId,
        ulong partnerId,
        float resolveAtSec) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = frame;
            _ = activePhaseId;

            var xHalf = isRemoteGlitch ? 18.4f : 10.5f;
            ReadOnlySpan<ChoreographySlotCandidate> slots =
            [
                new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-xHalf, -3.0f), Symbol = PairSymbol.Circle, PairGroupId = 1, Side = SlotSidePreference.WestOrLeft, PreferredPosition = PartyPosition.MT },
                new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(-xHalf, -6.0f), Symbol = PairSymbol.Triangle, PairGroupId = 2, Side = SlotSidePreference.WestOrLeft, PreferredPosition = PartyPosition.ST },
                new ChoreographySlotCandidate { SlotIndex = 2, AnchorXZ = new Vector2(-xHalf, 3.0f), Symbol = PairSymbol.Square, PairGroupId = 3, Side = SlotSidePreference.WestOrLeft, PreferredPosition = PartyPosition.H1 },
                new ChoreographySlotCandidate { SlotIndex = 3, AnchorXZ = new Vector2(-xHalf, 8.0f), Symbol = PairSymbol.Cross, PairGroupId = 4, Side = SlotSidePreference.WestOrLeft, PreferredPosition = PartyPosition.H2 },
                new ChoreographySlotCandidate { SlotIndex = 4, AnchorXZ = new Vector2(xHalf, isRemoteGlitch ? 0.0f : -3.0f), Symbol = PairSymbol.Circle, PairGroupId = 1, Side = SlotSidePreference.EastOrRight, PreferredPosition = PartyPosition.D1 },
                new ChoreographySlotCandidate { SlotIndex = 5, AnchorXZ = new Vector2(xHalf, -6.0f), Symbol = PairSymbol.Triangle, PairGroupId = 2, Side = SlotSidePreference.EastOrRight, PreferredPosition = PartyPosition.D2 },
                new ChoreographySlotCandidate { SlotIndex = 6, AnchorXZ = new Vector2(xHalf, 3.0f), Symbol = PairSymbol.Square, PairGroupId = 3, Side = SlotSidePreference.EastOrRight, PreferredPosition = PartyPosition.D3 },
                new ChoreographySlotCandidate { SlotIndex = 7, AnchorXZ = new Vector2(xHalf, 8.0f), Symbol = PairSymbol.Cross, PairGroupId = 4, Side = SlotSidePreference.EastOrRight, PreferredPosition = PartyPosition.D4 }
            ];

            sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                ruleId: isRemoteGlitch ? 102u : 101u,
                stageIndex: 0,
                activateAtSec: 0f,
                resolveAtSec: resolveAtSec,
                mode: SlotAssignmentMode.SymbolPairing,
                slots: slots,
                arenaCenterXZ: Vector2.Zero,
                rotationOffsetRad: mfRotationRad,
                applyStrategyRotation: !isRemoteGlitch,
                pairMinDistanceYalms: isRemoteGlitch ? 35.0f : 20.0f,
                pairMaxDistanceYalms: isRemoteGlitch ? 0f : 26.0f,
                enforceNonCrossing: true));

            sink.SubmitCoupledBand(new CoupledBandConstraint
            {
                RuleId = isRemoteGlitch ? 112u : 111u,
                StageIndex = 0,
                Kind = isRemoteGlitch ? CoupledConstraintKind.MinDistanceOnly : CoupledConstraintKind.DistanceBand,
                EntityAId = selfId,
                EntityBId = partnerId,
                ActivateAtSec = 0f,
                ResolveAtSec = resolveAtSec,
                MinDistanceYalms = isRemoteGlitch ? 35.0f : 20.0f,
                MaxDistanceYalms = isRemoteGlitch ? 0f : 26.0f,
                ContinuousDeadzoneYalms = 0.40f,
                AllowDiscreteSwap = false
            });
        }
    }

    /// <summary>B2 FRU P3 时间压缩·绝极薄映射脚本（仅发射 DebuffWaveExpander + TemporalAnchorConstraint）。</summary>
    private sealed class FruUltimateRelativityScript(
        ulong selfId,
        float shortSnapSec,
        float returnPlaceSec,
        float mediumSnapSec,
        float returnStunSec,
        float longReturnSnapSec,
        Vector2 safeWestAnchorXZ) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = frame;
            _ = activePhaseId;

            // Stage 0: Short 11s（中场沙漏 AOE）
            sink.SubmitDebuffWave(new DebuffWaveExpander
            {
                RuleId = 201u,
                BaseStageIndex = 0,
                OwnerEntityId = selfId,
                Tier = DebuffTier.Short,
                Behavior = DebuffWaveBehavior.SpreadCircle,
                AppliedAtSec = 0f,
                DurationSec = shortSnapSec,
                OuterRadiusYalms = 4.5f,
                SnapshotDurationSec = 0.4f,
                AnchorXZ = Vector2.Zero,
                HasFixedAnchor = true
            });

            // Stage 1 (t=18s 放置 Return) -> Stage 3 (t=31s 回返 + Shadoweye 定身前朝外锁向)
            sink.SubmitTemporalAnchor(new TemporalAnchorConstraint
            {
                RuleId = 202u,
                PlacementStageIndex = 1,
                ReturnStageIndex = 3,
                OwnerEntityId = selfId,
                PlaceAtSec = returnPlaceSec,
                StunAtSec = returnStunSec,
                ReturnAtSec = longReturnSnapSec,
                DesiredAnchorXZ = safeWestAnchorXZ,
                AnchorToleranceYalms = 0.40f,
                RequiresPreStunFacingLock = true,
                FaceAwayFromGazeSource = true,
                GazeSourceXZ = Vector2.Zero,
                GazeHalfAngleRad = MathF.PI / 3f,
                RequireBackwardIntersection = true
            });

            // Stage 2: Medium 21s（南侧火分散）
            sink.SubmitDebuffWave(new DebuffWaveExpander
            {
                RuleId = 203u,
                BaseStageIndex = 2,
                OwnerEntityId = selfId,
                Tier = DebuffTier.Medium,
                Behavior = DebuffWaveBehavior.SpreadCircle,
                AppliedAtSec = 0f,
                DurationSec = mediumSnapSec,
                OuterRadiusYalms = 5.0f,
                SnapshotDurationSec = 0.4f,
                AnchorXZ = new Vector2(0f, 9.0f),
                HasFixedAnchor = true
            });

            // Stage 3: Long 31s（回返阶段结算）
            sink.SubmitDebuffWave(new DebuffWaveExpander
            {
                RuleId = 204u,
                BaseStageIndex = 3,
                OwnerEntityId = selfId,
                Tier = DebuffTier.Long,
                Behavior = DebuffWaveBehavior.GazeOrigin,
                AppliedAtSec = 0f,
                DurationSec = longReturnSnapSec,
                OuterRadiusYalms = 4.0f,
                SnapshotDurationSec = 0.6f,
                AnchorXZ = Vector2.Zero,
                HasFixedAnchor = true
            });
        }
    }

    /// <summary>B3 FRU P4 结晶时间极薄映射脚本（仅发射 TrailingWaveSpec + CoupledBandConstraint + SprintWindowDeclaration + SlotAssignmentRule）。</summary>
    private sealed class FruCrystallizeTimeScript(
        uint tidalRuleId,
        Vector2 crystalCenterXZ,
        float mandatorySprintStartSec) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = frame;

            // 1. Tidal Light 1.2s 波次穿尾序列（ActionEffect 抵达即时 0ms 解封）
            // Stage 0 (Wave 0 @ 2.8s) -> Stage 1 (Wave 1 @ 4.0s，穿尾踏入已炸 Wave 0) -> Stage 2 (Wave 2 @ 5.2s) -> Stage 3 (Spirit Taker @ 8.6s)
            sink.SubmitTrailingWave(new TrailingWaveSpec
            {
                RuleId = tidalRuleId,
                StageIndex = 0,
                OriginXZ = new Vector2(0f, 2.5f),
                StepVectorXZ = new Vector2(0f, -4.5f),
                FacingRad = 0f,
                ShapeKind = HazardKind.Rect,
                Param1 = 2.25f,
                Param2 = 18.0f,
                Param3 = 2.25f,
                FirstWaveSnapAtSec = 2.8f,
                WaveIntervalSec = 1.2f,
                WaveCount = 1,
                ActiveDurationSec = 0.15f,
                ConfirmedWaveIndex = -1,
                ConfirmedResolvedAtSec = float.NaN
            });
            sink.SubmitTrailingWave(new TrailingWaveSpec
            {
                RuleId = tidalRuleId + 1u,
                StageIndex = 1,
                OriginXZ = new Vector2(0f, -2.0f),
                StepVectorXZ = new Vector2(0f, -4.5f),
                FacingRad = 0f,
                ShapeKind = HazardKind.Rect,
                Param1 = 2.25f,
                Param2 = 18.0f,
                Param3 = 2.25f,
                FirstWaveSnapAtSec = 4.0f,
                WaveIntervalSec = 1.2f,
                WaveCount = 1,
                ActiveDurationSec = 0.15f,
                ConfirmedWaveIndex = -1,
                ConfirmedResolvedAtSec = float.NaN
            });
            sink.SubmitTrailingWave(new TrailingWaveSpec
            {
                RuleId = tidalRuleId + 2u,
                StageIndex = 2,
                OriginXZ = new Vector2(0f, -6.5f),
                StepVectorXZ = new Vector2(0f, -4.5f),
                FacingRad = 0f,
                ShapeKind = HazardKind.Rect,
                Param1 = 2.25f,
                Param2 = 18.0f,
                Param3 = 2.25f,
                FirstWaveSnapAtSec = 5.2f,
                WaveIntervalSec = 1.2f,
                WaveCount = 1,
                ActiveDurationSec = 0.15f,
                ConfirmedWaveIndex = -1,
                ConfirmedResolvedAtSec = float.NaN
            });

            // 2. 北侧水晶 Fragment of Fate 友方保护禁区（Minkowski 2.5 + 6.0 = 8.5y，覆盖全部阶段）
            for (byte st = 0; st <= 3; st++)
            {
                sink.SubmitCoupledBand(new CoupledBandConstraint
                {
                    RuleId = 320u + st,
                    StageIndex = st,
                    Kind = CoupledConstraintKind.FriendlyExclusionMinkowski,
                    StaticAnchorXZ = crystalCenterXZ,
                    ProtectedRadiusYalms = 2.5f,
                    PlayerAoeRadiusYalms = 6.0f,
                    ActivateAtSec = 0f,
                    ResolveAtSec = 9.0f
                });
            }

            // 3. Stage 3 远端极限分散目标（强制触发结晶时间段疾跑，且此前 63s 预留封锁软窗）
            ReadOnlySpan<ChoreographySlotCandidate> ctSlots =
            [
                new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(12.5f, 11.0f), PreferredPosition = PartyPosition.D1 }
            ];
            sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                ruleId: 330u,
                stageIndex: 3,
                activateAtSec: 5.5f,
                resolveAtSec: 8.6f,
                mode: SlotAssignmentMode.PriorityQueue,
                slots: ctSlots));

            // 4. 声明未来硬性疾跑窗口（< 55s 内，触发 63s 跨阶段预留封锁前置软窗）
            sink.SubmitSprintWindow(new SprintWindowDeclaration
            {
                RuleId = 340u,
                StageIndex = 3,
                PhaseId = activePhaseId,
                Tag = TimelineSprintReservationAdvisor.MandatorySprintTag,
                Priority = SprintDirectivePriority.MandatoryHard,
                WindowStartSec = mandatorySprintStartSec,
                WindowEndSec = 8.6f,
                DeadlineSec = 8.6f,
                MinDistanceYalms = 16.0f,
                IsMandatory = true
            });
        }
    }

    /// <summary>B4 TOP P1 Looper → Pantokrator 连续段极薄映射脚本。</summary>
    private sealed class TopLooperPantokratorScript(ulong selfId, float looperEndSec) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = selfId;
            var nowSec = frame.Header.SampledAtMs / 1000f;

            // 按当前时间轴阶段发射对应原语：looper 阶段发 1~4 号动态优先级队列，pantokrator 阶段发连续跑动切边航点。
            if (string.Equals(activePhaseId, "looper", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<ChoreographySlotCandidate> looperSlots =
                [
                    new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(0f, 8.0f), PreferredPosition = PartyPosition.D4 },
                    new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(0f, -8.0f), PreferredPosition = PartyPosition.MT },
                    new ChoreographySlotCandidate { SlotIndex = 2, AnchorXZ = new Vector2(-8.0f, 0f), PreferredPosition = PartyPosition.H1 },
                    new ChoreographySlotCandidate { SlotIndex = 3, AnchorXZ = new Vector2(8.0f, 0f), PreferredPosition = PartyPosition.D1 }
                ];
                sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                    ruleId: 401u,
                    stageIndex: 0,
                    activateAtSec: 0f,
                    resolveAtSec: looperEndSec,
                    mode: SlotAssignmentMode.PriorityQueue,
                    slots: looperSlots));
            }
            else
            {
                // 阶段 1..3：Pantokrator 顺时针连续跑动切边航点（配合 10Hz 267ms 切边裕度；首段保留充足 Soft 窗以检验 RDM 1249 暂缓保护）
                var pantoTarget = nowSec < 6.8f
                    ? new Vector2(7.5f, 3.0f)
                    : (nowSec < 8.4f ? new Vector2(7.5f, -5.0f) : new Vector2(-2.0f, -9.0f));
                var pantoStage = (byte)(nowSec < 6.8f ? 1 : (nowSec < 8.4f ? 2 : 3));
                var pantoResolve = nowSec < 6.8f ? 6.8f : (nowSec < 8.4f ? 8.4f : 9.6f);

                ReadOnlySpan<ChoreographySlotCandidate> pantoSlot =
                [
                    new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = pantoTarget, PreferredPosition = PartyPosition.D4 }
                ];
                sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                    ruleId: (uint)(410 + pantoStage),
                    stageIndex: pantoStage,
                    activateAtSec: looperEndSec,
                    resolveAtSec: pantoResolve,
                    mode: SlotAssignmentMode.PriorityQueue,
                    slots: pantoSlot));
            }

            sink.SubmitSprintWindow(new SprintWindowDeclaration
            {
                RuleId = 420u,
                StageIndex = 1,
                PhaseId = "pantokrator",
                Tag = TimelineSprintReservationAdvisor.SprintRequiredTag,
                Priority = SprintDirectivePriority.MandatoryHard,
                WindowStartSec = looperEndSec,
                WindowEndSec = 9.6f,
                DeadlineSec = 6.8f,
                MinDistanceYalms = 18.0f,
                IsMandatory = true
            });
        }
    }

    /// <summary>B4 Hard PONR 保命疾跑极薄映射脚本（用于验证 NIN 496 Hard PONR 合法破锁救命）。</summary>
    private sealed class HardPonrSprintRescueScript(Vector2 targetXZ, float resolveAtSec) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = frame;
            _ = activePhaseId;

            ReadOnlySpan<ChoreographySlotCandidate> slot =
            [
                new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = targetXZ, PreferredPosition = PartyPosition.D1 }
            ];
            sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                ruleId: 451u,
                stageIndex: 0,
                activateAtSec: 0f,
                resolveAtSec: resolveAtSec,
                mode: SlotAssignmentMode.PriorityQueue,
                slots: slot));

            sink.SubmitSprintWindow(new SprintWindowDeclaration
            {
                RuleId = 452u,
                StageIndex = 0,
                PhaseId = "pantokrator",
                Tag = TimelineSprintReservationAdvisor.MandatorySprintTag,
                Priority = SprintDirectivePriority.MandatoryHard,
                WindowStartSec = 0f,
                WindowEndSec = resolveAtSec,
                DeadlineSec = resolveAtSec,
                MinDistanceYalms = 20.0f,
                IsMandatory = true
            });
        }
    }

    /// <summary>B5 TEA Wormhole / 未来观测 α+β 极薄映射脚本（仅发射 CloneProjectionRule + SlotAssignmentRule + KinematicsOverrideSpec）。</summary>
    private sealed class TeaWormholeFateScript(
        ulong selfId,
        ulong cloneId,
        float slotResolveSec,
        float stillnessSnapSec,
        float stillnessEndSec,
        float stillnessRemovedSec,
        float compoundTriggerSec) : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            _ = activePhaseId;
            var nowSec = frame.Header.SampledAtMs / 1000f;

            // 1. 分身 Player ↔ Clone 状态机回放（未来观测静止命令 + 延迟投影大圈）
            sink.SubmitCloneProjection(new CloneProjectionRule
            {
                RuleId = 501u,
                StageIndex = 1,
                PlayerEntityId = selfId,
                CloneEntityId = cloneId,
                ObservedAtSec = 0.0f,
                ReplayDelaySec = stillnessSnapSec,
                DurationSec = stillnessEndSec - stillnessSnapSec,
                ArenaCenterXZ = Vector2.Zero,
                CloneOriginXZ = new Vector2(0f, -3.0f),
                MirrorAcrossCenter = true,
                ProjectedKind = CloneProjectedMechanicKind.StillnessCommand,
                HasProjectedHazard = true,
                ProjectedHazard = HazardPrimitive.CreateCircle(new Vector2(0f, -3.0f), 4.0f, 0f, 0.3f, id: 5101)
            });

            // 2. Stage 0：防震荡 4 槽位分配（含空槽与必踩塔，用于压测高速路过/迟疑/占错/阵亡种子）
            ReadOnlySpan<ChoreographySlotCandidate> wormholeSlots =
            [
                new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-7.5f, -5.0f), CoreRadiusYalms = 1.8f, PreferredPosition = PartyPosition.D3, IsVitalSlot = true },
                new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(7.5f, -5.0f), CoreRadiusYalms = 1.8f, PreferredPosition = PartyPosition.H1, IsVitalSlot = true },
                new ChoreographySlotCandidate { SlotIndex = 2, AnchorXZ = new Vector2(0f, -11.0f), CoreRadiusYalms = 1.8f, PreferredPosition = PartyPosition.MT, IsVitalSlot = false },
                new ChoreographySlotCandidate { SlotIndex = 3, AnchorXZ = new Vector2(0f, 10.5f), CoreRadiusYalms = 1.8f, PreferredPosition = PartyPosition.D4, IsVitalSlot = false },
                new ChoreographySlotCandidate { SlotIndex = 4, AnchorXZ = new Vector2(-11.0f, 4.0f), CoreRadiusYalms = 1.8f, PreferredPosition = PartyPosition.None, IsVitalSlot = false }
            ];
            sink.SubmitSlotAssignment(SlotAssignmentRule.Create(
                ruleId: 502u,
                stageIndex: 0,
                activateAtSec: 0f,
                resolveAtSec: slotResolveSec,
                mode: SlotAssignmentMode.PriorityQueue,
                slots: wormholeSlots));

            // 3. Stage 1：Stillness 静止命令（提前 <= 400ms 断输入，严格等 StatusRemoved 才解禁！）
            sink.SubmitKinematicsOverride(new KinematicsOverrideSpec
            {
                RuleId = 503u,
                StageIndex = 1,
                Kind = KinematicsOverrideKind.Stillness,
                TargetEntityId = selfId,
                StartSec = stillnessSnapSec,
                EndSec = stillnessEndSec,
                StatusRemovedOrResolved = nowSec >= stillnessRemovedSec
            });

            // 4. Stage 2：击退 + 强制移动复合变换（向东击退 6y + 向南强移 4y，必须在 18y 场地内安全落点）
            sink.SubmitKinematicsOverride(new KinematicsOverrideSpec
            {
                RuleId = 504u,
                StageIndex = 2,
                Kind = KinematicsOverrideKind.KnockbackThenForcedMarch,
                TargetEntityId = selfId,
                StartSec = compoundTriggerSec,
                EndSec = compoundTriggerSec + 0.9f,
                IsDirectionalKnockback = true,
                KnockbackDirectionXZ = new Vector2(1f, 0f),
                KnockbackDistanceYalms = 6.0f,
                ForcedMarchDistanceYalms = 4.0f,
                ForcedMarchDurationSec = 0.5f,
                ForcedMarchAngleOffsetRad = 0f
            });
        }
    }
}
