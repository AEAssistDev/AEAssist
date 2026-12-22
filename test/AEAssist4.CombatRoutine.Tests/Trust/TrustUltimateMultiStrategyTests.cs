using System.Numerics;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.TrustReplay;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v4 Phase 4B：6 大核心绝本（UCOB / FRU / TOP / TEA / DSW2 / UWU）多攻略方案、
/// <c>MT..D4</c> 全队站位一致零冲突、<see cref="SlotUptimeAffinity"/> 输出保持升级与
/// <see cref="StrategyAbComparator"/> 多攻略 A/B 闭环仿真回归测试集。
/// </summary>
public sealed class TrustUltimateMultiStrategyTests
{
    private const ulong PlayerId = 1001UL;
    private const ulong Ally2Id = 1002UL;
    private const ulong Ally3Id = 1003UL;
    private const ulong Ally4Id = 1004UL;
    private const ulong Ally5Id = 1005UL;
    private const ulong Ally6Id = 1006UL;
    private const ulong Ally7Id = 1007UL;
    private const ulong Ally8Id = 1008UL;

    // ─────────────────────────── 测试 1：UCOB 三攻略切换实测（cn-guozi / jp-game8 / na-naur） ───────────────────────────

    [Fact]
    public void Ucob_ThreeStrategyPresets_AssignDistinctFellruinNeurolinksForMtAndOtWithZeroHitsAndZeroGc()
    {
        using var packStage = StagedUltimatesPackScope.Create();
        var (fflogsJson, augmentJson) = BuildUcobAsymmetricNeurolinkFight();
        var timeline = ReplayInputLoader.LoadFromFflogsJson(fflogsJson, augmentJson);
        var runner = new FflogsTrustReplayRunner();

        // 非对称 P1 拘束器（SpawnOrder 1=nl1, 2=nl2, 3=nl3），巴哈在正东 (15, 0)：
        // 顺时针排序：[0]=nl3(-1.5, 11.4), [1]=nl1(-7.5, -6.5), [2]=nl2(10.2, -1.8)
        //   - cn-guozi (Clockwise_OT_Party_MT):   OT=nl3, Party=nl1, MT=nl2
        //   - jp-game8 (CounterClockwise_MT_Party_OT): MT=nl3, Party=nl1, OT=nl2
        //   - na-naur  (Fixed_SpawnOrder):        MT=nl1, Party=nl2, OT=nl3
        var nl1 = new Vector2(-7.5f, -6.5f);
        var nl2 = new Vector2(10.2f, -1.8f);
        var nl3 = new Vector2(-1.5f, 11.4f);

        var mtGuozi = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.MT, "cn-guozi");
        var mtGame8 = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.MT, "jp-game8");
        var mtNaur = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.MT, "na-naur");

        var otGuozi = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.ST, "cn-guozi");
        var otGame8 = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.ST, "jp-game8");
        var otNaur = RunUcobWithPreset(runner, timeline, packStage.PacksDirectory, PartyPosition.ST, "na-naur");

        // 1. 3 套攻略（MT 与 OT 视角共 6 场）全部 0 可规避受击、未熔断、稳态 0 B GC。
        TrustReplayReport[] allReports = [mtGuozi, mtGame8, mtNaur, otGuozi, otGame8, otNaur];
        foreach (var rep in allReports)
        {
            Assert.False(rep.IsModuleTripped, rep.TripReason ?? string.Empty);
            Assert.Equal(0, rep.Metrics.AvoidableHits);
            Assert.Equal(0L, rep.Metrics.SteadyStateAllocBytes);
            Assert.Contains("P3_Bahamut", rep.VisitedPhases);
        }

        // 2. 验证 MT 在 3 套攻略下分别精准站入 3 个完全不同的 P1 拘束器！
        var mtGuoziPos = SamplePlayerPosAt(mtGuozi, 19_000L);
        var mtGame8Pos = SamplePlayerPosAt(mtGame8, 19_000L);
        var mtNaurPos = SamplePlayerPosAt(mtNaur, 19_000L);

        Assert.True(Vector2.Distance(mtGuoziPos, nl2) <= 1.85f, $"cn-guozi MT expected {nl2}, actual={mtGuoziPos}");
        Assert.True(Vector2.Distance(mtGame8Pos, nl3) <= 1.85f, $"jp-game8 MT expected {nl3}, actual={mtGame8Pos}");
        Assert.True(Vector2.Distance(mtNaurPos, nl1) <= 1.85f, $"na-naur MT expected {nl1}, actual={mtNaurPos}");

        Assert.True(Vector2.Distance(mtGuoziPos, mtGame8Pos) > 8.0f);
        Assert.True(Vector2.Distance(mtGuoziPos, mtNaurPos) > 8.0f);
        Assert.True(Vector2.Distance(mtGame8Pos, mtNaurPos) > 8.0f);

        // 3. 验证 OT 在 cn-guozi / jp-game8 / na-naur 下分别精准站入各自策略拘束器且与 MT 严格互斥！
        var otGuoziPos = SamplePlayerPosAt(otGuozi, 19_000L);
        var otGame8Pos = SamplePlayerPosAt(otGame8, 19_000L);
        var otNaurPos = SamplePlayerPosAt(otNaur, 19_000L);

        Assert.True(Vector2.Distance(otGuoziPos, nl3) <= 1.85f, $"cn-guozi OT expected {nl3}, actual={otGuoziPos}");
        Assert.True(Vector2.Distance(otGame8Pos, nl2) <= 1.85f, $"jp-game8 OT expected {nl2}, actual={otGame8Pos}");
        Assert.True(Vector2.Distance(otNaurPos, nl3) <= 1.85f, $"na-naur OT expected {nl3}, actual={otNaurPos}");

        Assert.True(Vector2.Distance(otGuoziPos, otGame8Pos) > 8.0f);
        Assert.True(Vector2.Distance(mtGuoziPos, otGuoziPos) > 8.0f);
        Assert.True(Vector2.Distance(mtGame8Pos, otGame8Pos) > 8.0f);
        Assert.True(Vector2.Distance(mtNaurPos, otNaurPos) > 8.0f);

        // 4. 验证单项选项覆写（heavensfall.tower_priority）确实改变 P3 踩塔优先级与 SlotUptimeAffinity。
        using var loader = new TrustPackLoader(packStage.PacksDirectory);
        using var host = new TrustEncounterHost(loader);
        Assert.True(host.TryActivateForEncounter(733u, 0u, "ucob"));
        var ucob = host.ActiveModule!;
        ucob.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-guozi" });
        ucob.StateMachine.ForcePhase("P3_Bahamut", ucob, 10f);

        var towerEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2003UL, ActionId = 9951u, EffectPositionYalms = new Vector3(0f, 0f, -10f), ObservedAtMs = 10_000L },
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2004UL, ActionId = 9951u, EffectPositionYalms = new Vector3(10f, 0f, 0f), ObservedAtMs = 10_000L }
        };
        var towerFrame = BuildEightPlayerFrame(10_000L, 733u, Vector3.Zero, [MakeBoss(2003UL, 0x1FE8u, Vector3.Zero)], events: towerEvents);
        host.UpdateFrame(in towerFrame);
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        var guoziFirstPref = host.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).PreferredPosition;

        ucob.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "na-naur" });
        host.UpdateFrame(in towerFrame);
        var naurFirstPref = host.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).PreferredPosition;
        Assert.Equal(PartyPosition.H1, guoziFirstPref);
        Assert.Equal(PartyPosition.MT, naurFirstPref);
    }

    // ─────────────────────────── 测试 2：FRU & TOP 多攻略 + StrategyAbComparator A/B 对比 ───────────────────────────

    [Fact]
    public void FruAndTop_MultiStrategyPresets_ChangeTopologyAndProduceStructuredAbDiffReport()
    {
        using var packStage = StagedUltimatesPackScope.Create();

        // 2A. FRU P4 结晶时间（cn-moogle YShape vs jp-game8 Hourglass）端到端 StrategyAbComparator A/B 对比！
        var (fruJson, fruAugment) = BuildFruP4CrystallizeTimeFight();
        var fruTimeline = ReplayInputLoader.LoadFromFflogsJson(fruJson, fruAugment);
        var comparator = new StrategyAbComparator(new FflogsTrustReplayRunner());

        var fruDiff = comparator.Compare(
            fruTimeline,
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleKey = "fru",
                PacksDirectory = packStage.PacksDirectory,
                StrategySelection = new EncounterStrategySelection { PresetId = "cn-moogle" },
                StepMs = 50L,
                SimulatedComputeLatencyMs = 20L,
                NetworkProfile = ReplayNetworkProfile.Standard150Ms,
                AsyncSolverEnabled = true,
                CaptureFrameTrace = true,
                MeasureSteadyStateAllocations = true
            },
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleKey = "fru",
                PacksDirectory = packStage.PacksDirectory,
                StrategySelection = new EncounterStrategySelection { PresetId = "jp-game8" },
                StepMs = 50L,
                SimulatedComputeLatencyMs = 20L,
                NetworkProfile = ReplayNetworkProfile.Standard150Ms,
                AsyncSolverEnabled = true,
                CaptureFrameTrace = true,
                MeasureSteadyStateAllocations = true
            },
            labelA: "fru:cn-moogle",
            labelB: "fru:jp-game8");

        Assert.False(fruDiff.ReportA.IsModuleTripped, fruDiff.ReportA.TripReason ?? string.Empty);
        Assert.False(fruDiff.ReportB.IsModuleTripped, fruDiff.ReportB.TripReason ?? string.Empty);
        Assert.Equal(0, fruDiff.ReportA.Metrics.AvoidableHits);
        Assert.Equal(0, fruDiff.ReportB.Metrics.AvoidableHits);
        Assert.Equal(0L, fruDiff.ReportA.Metrics.SteadyStateAllocBytes);
        Assert.Equal(0L, fruDiff.ReportB.Metrics.SteadyStateAllocBytes);
        Assert.Equal("fru:cn-moogle", fruDiff.LabelA);
        Assert.Equal("fru:jp-game8", fruDiff.LabelB);

        // YShape 让 D1 贴 Boss 中南输出圈（距中心 ~6.7y <= 7.5y），Hourglass 让 D1 外移至西南（距中心 ~12.1y）：
        // 两者站位显著不同，且 StrategyAbComparator 量化出近战输出保持与移动距离的清晰差异！
        var fruPosMoogle = SamplePlayerPosAt(fruDiff.ReportA, 5_500L);
        var fruPosGame8 = SamplePlayerPosAt(fruDiff.ReportB, 5_500L);
        Assert.True(Vector2.Distance(fruPosMoogle, fruPosGame8) > 3.5f,
            $"FRU P4 YShape ({fruPosMoogle}) vs Hourglass ({fruPosGame8}) should differ significantly.");
        Assert.True(fruDiff.MeleeOutOfRangeSecDelta > 0.5 || Math.Abs(fruDiff.TotalMoveDistanceDeltaYalms) > 1.0,
            $"Expected meaningful A/B delta: oorDelta={fruDiff.MeleeOutOfRangeSecDelta:F2}s, moveDelta={fruDiff.TotalMoveDistanceDeltaYalms:F2}y");
        Assert.NotEqual("Tie", fruDiff.Winner);

        // 2B. 验证 FRU P2 光暴（cn-moogle / jp-game8 / na-pf）槽位拓扑与 SlotUptimeAffinity 真实切换。
        using var loader = new TrustPackLoader(packStage.PacksDirectory);
        using var fruHost = new TrustEncounterHost(loader);
        Assert.True(fruHost.TryActivateForEncounter(1238u, 0u, "fru"));
        var fruMod = fruHost.ActiveModule!;
        fruMod.StateMachine.ForcePhase("P2", fruMod, 5f);

        var p2Boss = MakeBoss(2100UL, 0x459Fu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x9D14u);
        var lrEvents = new[] { new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2100UL, ActionId = 0x9D14u, ObservedAtMs = 5_000L } };
        var lrFrame = BuildEightPlayerFrame(5_000L, 1238u, new Vector3(100f, 0f, 105f), [p2Boss], events: lrEvents);

        fruMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-moogle" });
        fruHost.UpdateFrame(in lrFrame);
        Assert.True(fruHost.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        var lrMoogleSlot0 = fruHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).AnchorXZ;
        var lrMoogleAff0 = fruHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).UptimeAffinity;

        fruMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "jp-game8" });
        fruHost.UpdateFrame(in lrFrame);
        var lrGame8Slot0 = fruHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).AnchorXZ;

        fruMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "na-pf" });
        fruHost.UpdateFrame(in lrFrame);
        var lrNaPfSlot0 = fruHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).AnchorXZ;

        Assert.Equal(SlotUptimeAffinity.MeleeMaxUptime, lrMoogleAff0);
        Assert.True(Vector2.Distance(lrMoogleSlot0, lrGame8Slot0) > 3.0f);
        Assert.True(Vector2.Distance(lrMoogleSlot0, lrNaPfSlot0) > 3.0f);
        Assert.True(Vector2.Distance(lrGame8Slot0, lrNaPfSlot0) > 3.0f);

        // 2C. TOP P2 Party Synergy（cn-moogle SouthPairSwap vs cn-wild AllFlex vs jp-game8 AllFlex+CCW）
        // 验证符号顺序、槽位锚点与 StrategyAbComparator A/B 对比报告。
        using var topHost = new TrustEncounterHost(loader);
        Assert.True(topHost.TryActivateForEncounter(1122u, 0u, "top"));
        var topMod = topHost.ActiveModule!;
        topMod.StateMachine.ForcePhase("P2", topMod, 8f);

        var omegaM = MakeBoss(2010UL, 0x3D60u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B3Eu);
        var optEye = MakeHelper(2011UL, 0x3D64u, new Vector3(100f, 0f, 80f));
        var psEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.Headmarker, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 0x1A0u, ObservedAtMs = 8_000L },
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ActorObjectId = 2010UL, TargetObjectId = PlayerId, ActionId = 0xD63u, ObservedAtMs = 8_000L }
        };
        var psFrame = BuildEightPlayerFrame(8_000L, 1122u, new Vector3(100f, 0f, 105f), [omegaM, optEye], events: psEvents);

        topMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-moogle" });
        topHost.UpdateFrame(in psFrame);
        var psMoogleRule = topHost.Sink.ChoreographyBuffer.SlotRules[0];

        topMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-wild" });
        topHost.UpdateFrame(in psFrame);
        var psWildRule = topHost.Sink.ChoreographyBuffer.SlotRules[0];

        topMod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "jp-game8" });
        topHost.UpdateFrame(in psFrame);
        var psGame8Rule = topHost.Sink.ChoreographyBuffer.SlotRules[0];

        Assert.Equal(SlotAssignmentMode.SymbolPairing, psMoogleRule.Mode);
        Assert.Equal(PairSymbol.Cross, psMoogleRule.GetSlot(0).Symbol);
        Assert.Equal(PairSymbol.Circle, psWildRule.GetSlot(0).Symbol);
        Assert.True(Vector2.Distance(psMoogleRule.GetSlot(0).AnchorXZ, psWildRule.GetSlot(0).AnchorXZ) > 0.5f);
        Assert.True(Vector2.Distance(psWildRule.GetSlot(0).AnchorXZ, psGame8Rule.GetSlot(0).AnchorXZ) > 10.0f);
        Assert.Equal(SlotUptimeAffinity.MeleeMaxUptime, psMoogleRule.GetSlot(2).UptimeAffinity);
        Assert.Equal(SlotUptimeAffinity.OuterBait, psMoogleRule.GetSlot(6).UptimeAffinity);

        // TOP P1 Looper 端到端 StrategyAbComparator A/B 对比（cn-moogle vs cn-wild）
        var (topJson, topAugment) = BuildTopP1LooperFight();
        var topTimeline = ReplayInputLoader.LoadFromFflogsJson(topJson, topAugment);
        var topDiff = comparator.Compare(
            topTimeline,
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.MT,
                ModuleKey = "top",
                PacksDirectory = packStage.PacksDirectory,
                StrategySelection = new EncounterStrategySelection { PresetId = "cn-moogle" },
                StepMs = 50L,
                SimulatedComputeLatencyMs = 20L,
                NetworkProfile = ReplayNetworkProfile.Standard150Ms,
                AsyncSolverEnabled = true,
                CaptureFrameTrace = true,
                MeasureSteadyStateAllocations = true
            },
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.MT,
                ModuleKey = "top",
                PacksDirectory = packStage.PacksDirectory,
                StrategySelection = new EncounterStrategySelection { PresetId = "cn-wild" },
                StepMs = 50L,
                SimulatedComputeLatencyMs = 20L,
                NetworkProfile = ReplayNetworkProfile.Standard150Ms,
                AsyncSolverEnabled = true,
                CaptureFrameTrace = true,
                MeasureSteadyStateAllocations = true
            },
            labelA: "top:cn-moogle",
            labelB: "top:cn-wild");

        Assert.False(topDiff.ReportA.IsModuleTripped, topDiff.ReportA.TripReason ?? string.Empty);
        Assert.False(topDiff.ReportB.IsModuleTripped, topDiff.ReportB.TripReason ?? string.Empty);
        Assert.Equal(0, topDiff.ReportA.Metrics.AvoidableHits);
        Assert.Equal(0, topDiff.ReportB.Metrics.AvoidableHits);
        Assert.Equal(0L, topDiff.ReportA.Metrics.SteadyStateAllocBytes);
        Assert.Equal(0L, topDiff.ReportB.Metrics.SteadyStateAllocBytes);

        // 在 H1 与 MT 同为 1 号时：cn-moogle (H1>MT) 让 MT 踩南塔，cn-wild (MT>H1) 让 MT 踩北塔！
        var topPosMoogle = SamplePlayerPosAt(topDiff.ReportA, 5_000L);
        var topPosWild = SamplePlayerPosAt(topDiff.ReportB, 5_000L);
        Assert.True(Vector2.Distance(topPosMoogle, topPosWild) > 10.0f,
            $"TOP P1 Looper priority flip expected distinct towers for MT: moogle={topPosMoogle}, wild={topPosWild}");
    }

    // ─────────────────────────── 测试 3：6 大绝本策略目录完备性 + MT..D4 零冲突 + SlotUptimeAffinity + 0 B GC ───────────────────────────

    [Fact]
    public void AllSixUltimates_StrategyCatalogCompleteness_EightClientZeroConflict_UptimeAffinityAndZeroGc()
    {
        using var packStage = StagedUltimatesPackScope.Create();
        using var loader = new TrustPackLoader(packStage.PacksDirectory);

        (string ModuleKey, uint TerritoryId, int MinPresets, int MinOptions)[] expectedUltimates =
        [
            ("ucob", 733u, 3, 3),
            ("fru", 1238u, 3, 3),
            ("top", 1122u, 3, 3),
            ("tea", 887u, 3, 2),
            ("dsw2", 968u, 3, 2),
            ("uwu", 777u, 3, 2)
        ];

        // 1. 校验 6 大绝本全部声明 >= 3 预设与 >= 2 选项，且每次热路径查询与稳态帧均为 0 B GC。
        foreach (var (key, tid, minPresets, minOptions) in expectedUltimates)
        {
            using var host = new TrustEncounterHost(loader);
            Assert.True(host.TryActivateForEncounter(tid, 0u, key), $"Failed to activate ultimate module '{key}'.");
            var mod = host.ActiveModule!;
            var catalog = mod.StrategyCatalog;

            Assert.True(catalog.HasStrategies, $"Ultimate '{key}' must declare strategies.");
            Assert.True(catalog.Presets.Count >= minPresets, $"Ultimate '{key}' expected >= {minPresets} presets, got {catalog.Presets.Count}.");
            Assert.True(catalog.Options.Count >= minOptions, $"Ultimate '{key}' expected >= {minOptions} options, got {catalog.Options.Count}.");

            // 轮流应用每个预设并校验热路径稳态帧严格 0 B 堆分配。
            var steadyFrame = BuildEightPlayerFrame(2_000L, tid, new Vector3(100f, 0f, 100f), []);
            foreach (var preset in catalog.Presets)
            {
                mod.ApplyStrategySelection(new EncounterStrategySelection { PresetId = preset.PresetId });
                Assert.Equal(preset.PresetId, mod.ActiveStrategy.ActivePresetId);

                host.UpdateFrame(in steadyFrame);
                host.UpdateFrame(in steadyFrame);
                var before = GC.GetAllocatedBytesForCurrentThread();
                host.UpdateFrame(in steadyFrame);
                var after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);
            }
        }

        // 2. 实测 TEA（P2 麻将 + P3 虫洞）、DSW2（P2 圣杖陨石 + P3 尼德霍格踩塔）、UWU（P3 石牢 + P5 乱击）策略切换真实生效。
        using (var teaHost = new TrustEncounterHost(loader))
        {
            Assert.True(teaHost.TryActivateForEncounter(887u, 0u, "tea"));
            var tea = teaHost.ActiveModule!;
            tea.StateMachine.ForcePhase("P2_BJCC", tea, 3f);

            var lcEvents = new[] { new CombatEvent { Kind = CombatEventKind.Headmarker, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 79u, ObservedAtMs = 3_000L } };
            var teaFrame = BuildEightPlayerFrame(3_000L, 887u, new Vector3(100f, 0f, 100f), [MakeBoss(2202UL, 0x2C4Eu, new Vector3(100f, 0f, 100f))], events: lcEvents);

            tea.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-wild" });
            teaHost.UpdateFrame(in teaFrame);
            var teaWildSlot0 = teaHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).AnchorXZ;

            tea.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "jp-game8" });
            teaHost.UpdateFrame(in teaFrame);
            var teaGame8Rule = teaHost.Sink.ChoreographyBuffer.SlotRules[0];
            var teaGame8Slot0 = teaGame8Rule.GetSlot(0).AnchorXZ;

            Assert.True(Vector2.Distance(teaWildSlot0, teaGame8Slot0) > 2.0f);
            VerifyEightClientZeroConflictAndUptimeAffinity(in teaGame8Rule);
        }

        using (var dsw2Host = new TrustEncounterHost(loader))
        {
            Assert.True(dsw2Host.TryActivateForEncounter(968u, 0u, "dsw2"));
            var dsw2 = dsw2Host.ActiveModule!;
            dsw2.StateMachine.ForcePhase("P2_Thordan", dsw2, 4f);

            var sanctityEvents = new[] { new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2401UL, ActionId = 25569u, ObservedAtMs = 4_000L } };
            var dsw2Frame = BuildEightPlayerFrame(4_000L, 968u, new Vector3(100f, 0f, 100f), [MakeBoss(2401UL, 0x313Cu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 25569u)], events: sanctityEvents);

            dsw2.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-wild" });
            dsw2Host.UpdateFrame(in dsw2Frame);
            var dswWildRule = dsw2Host.Sink.ChoreographyBuffer.SlotRules[0];

            dsw2.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "na-pf" });
            dsw2Host.UpdateFrame(in dsw2Frame);
            var dswNaRule = dsw2Host.Sink.ChoreographyBuffer.SlotRules[0];

            Assert.True(Vector2.Distance(dswWildRule.GetSlot(0).AnchorXZ, dswNaRule.GetSlot(0).AnchorXZ) > 4.0f);
            VerifyEightClientZeroConflictAndUptimeAffinity(in dswWildRule);
        }

        using (var uwuHost = new TrustEncounterHost(loader))
        {
            Assert.True(uwuHost.TryActivateForEncounter(777u, 0u, "uwu"));
            var uwu = uwuHost.ActiveModule!;
            uwu.StateMachine.ForcePhase("P3_Titan", uwu, 5f);

            // 3 名点名者：MT(PlayerId)、H1(Ally3Id)、D1(Ally5Id)
            var titan = MakeBoss(2103UL, 0x2217u, new Vector3(100f, 0f, 85f));
            var gaolEvents = new[]
            {
                new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = PlayerId, ActionId = 11115u, ObservedAtMs = 5_000L },
                new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = Ally3Id, ActionId = 11116u, ObservedAtMs = 5_000L },
                new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = Ally5Id, ActionId = 11116u, ObservedAtMs = 5_000L }
            };
            var uwuFrame = BuildEightPlayerFrame(5_000L, 777u, new Vector3(100f, 0f, 100f), [titan], events: gaolEvents);

            uwu.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-wild" });
            uwuHost.UpdateFrame(in uwuFrame);
            var gaolWildSlot0 = uwuHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0);

            uwu.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "jp-game8" });
            uwuHost.UpdateFrame(in uwuFrame);
            var gaolGame8Slot0 = uwuHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0);

            uwu.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "na-pf" });
            uwuHost.UpdateFrame(in uwuFrame);
            var gaolNaSlot0 = uwuHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0);

            // cn-wild(PartySlotOrder): MT 首位；jp-game8(H1MTST...): H1 首位；na-pf(DpsFirst): D1 首位！
            Assert.Equal(PartyPosition.MT, gaolWildSlot0.PreferredPosition);
            Assert.Equal(PartyPosition.H1, gaolGame8Slot0.PreferredPosition);
            Assert.Equal(PartyPosition.D1, gaolNaSlot0.PreferredPosition);
            Assert.Equal(SlotUptimeAffinity.MeleeMaxUptime, gaolNaSlot0.UptimeAffinity);

            // 再测 P5 乱击 8 人分散槽位在 8 客户端乱序视角下零冲突 + SlotUptimeAffinity！
            uwu.StateMachine.ForcePhase("P5_Suppression", uwu, 10f);
            var supFrame = BuildEightPlayerFrame(10_000L, 777u, new Vector3(100f, 0f, 100f), [MakeBoss(2104UL, 0x221Eu, new Vector3(100f, 0f, 100f))]);
            uwu.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "cn-wild" });
            uwuHost.UpdateFrame(in supFrame);
            var supWildRule = uwuHost.Sink.ChoreographyBuffer.SlotRules[0];

            uwu.ApplyStrategySelection(new EncounterStrategySelection { PresetId = "jp-game8" });
            uwuHost.UpdateFrame(in supFrame);
            var supGame8Rule = uwuHost.Sink.ChoreographyBuffer.SlotRules[0];

            Assert.True(Vector2.Distance(supWildRule.GetSlot(0).AnchorXZ, supGame8Rule.GetSlot(0).AnchorXZ) > 2.0f);
            VerifyEightClientZeroConflictAndUptimeAffinity(in supWildRule);
        }
    }

    // ─────────────────────────── 辅助验证：8 客户端乱序 MT..D4 零冲突 + UptimeAffinity 验证 ───────────────────────────

    private static void VerifyEightClientZeroConflictAndUptimeAffinity(in SlotAssignmentRule rule)
    {
        Assert.Equal(8, rule.SlotCount);

        // 验证该绝本槽位规约中确实覆盖了 MeleeMaxUptime / CasterLowMove / OuterBait 亲和标注。
        var hasMeleeAffinity = false;
        var hasCasterAffinity = false;
        var hasOuterAffinity = false;
        for (var i = 0; i < rule.SlotCount; i++)
        {
            var aff = rule.GetSlot(i).UptimeAffinity;
            if (aff == SlotUptimeAffinity.MeleeMaxUptime)
                hasMeleeAffinity = true;
            else if (aff == SlotUptimeAffinity.CasterLowMove)
                hasCasterAffinity = true;
            else if (aff == SlotUptimeAffinity.OuterBait)
                hasOuterAffinity = true;
        }
        Assert.True(hasMeleeAffinity, "Expected at least one MeleeMaxUptime slot.");
        Assert.True(hasCasterAffinity, "Expected at least one CasterLowMove slot.");
        Assert.True(hasOuterAffinity, "Expected at least one OuterBait slot.");

        var specs = new (ulong Id, JobId Job, JobRole Role)[]
        {
            (PlayerId, JobId.Warrior, JobRole.Tank),
            (Ally2Id, JobId.Paladin, JobRole.Tank),
            (Ally3Id, JobId.WhiteMage, JobRole.Healer),
            (Ally4Id, JobId.Sage, JobRole.Healer),
            (Ally5Id, JobId.Dragoon, JobRole.MeleeDps),
            (Ally6Id, JobId.Ninja, JobRole.MeleeDps),
            (Ally7Id, JobId.Bard, JobRole.RangedDps),
            (Ally8Id, JobId.BlackMage, JobRole.MagicDps)
        };

        int[][] perms =
        [
            [0, 1, 2, 3, 4, 5, 6, 7],
            [1, 7, 5, 3, 0, 6, 4, 2],
            [2, 4, 6, 0, 7, 5, 3, 1],
            [3, 0, 7, 2, 5, 1, 6, 4],
            [4, 6, 1, 7, 2, 0, 5, 3],
            [5, 2, 0, 6, 3, 7, 1, 4],
            [6, 3, 5, 1, 4, 2, 7, 0],
            [7, 5, 4, 6, 1, 3, 2, 0]
        ];

        var resolver = new PartyPositionResolver();
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        Dictionary<ulong, Vector2>? baseline = null;

        for (var c = 0; c < 8; c++)
        {
            var perm = perms[c];
            var self = specs[perm[0]];
            var party = new PartyMemberSnapshot[7];
            for (var i = 1; i < 8; i++)
            {
                var m = specs[perm[i]];
                party[i - 1] = new PartyMemberSnapshot((byte)(i + 1), m.Id, m.Job, 100, 100_000u, 100_000u, 10_000u, 10_000u, false)
                {
                    Role = m.Role,
                    PositionYalms = new Vector3(100f, 0f, 100f)
                };
            }

            var frame = new CombatFrame
            {
                Header = new CombatFrameHeader(1_000L, 968u, 1UL),
                Player = new PlayerSnapshot(self.Id, self.Job, 100, new Vector3(100f, 0f, 100f), 0f, 100_000u, 100_000u, 10_000u, 10_000u, false, true)
                {
                    Role = self.Role,
                    PartyPosition = PartyPosition.None
                },
                Party = party
            };

            var roster = resolver.Resolve(in frame);
            Assert.True(roster.IsCollisionFree);
            Assert.Equal(PartyPositionMask.All, roster.AssignedPositionMask);

            var members = new SlotMemberState[8];
            for (var i = 0; i < 8; i++)
            {
                var m = specs[perm[i]];
                members[i] = new SlotMemberState
                {
                    EntityId = m.Id,
                    PartyPosition = roster.GetPosition(m.Id),
                    Role = m.Role,
                    PositionXZ = new Vector2(100f, 100f),
                    IsAlive = true,
                    IsSelf = i == 0
                };
            }

            var solver = new CombinatorialSlotSolver();
            var res = solver.Solve(in rule, strategy, members, nowSec: 0f);
            Assert.Equal(8, res.AssignmentCount);

            var map = new Dictionary<ulong, Vector2>(8);
            for (var i = 0; i < res.AssignmentCount; i++)
            {
                var a = res.GetAssignment(i);
                map[a.EntityId] = a.AssignedAnchorXZ;
            }
            Assert.Equal(8, new HashSet<Vector2>(map.Values).Count);

            if (baseline is null)
                baseline = map;
            else
                Assert.Equal(baseline, map);
        }
    }

    // ─────────────────────────── 辅助工厂：UCOB / FRU / TOP 仿真夹具 ───────────────────────────

    private static TrustReplayReport RunUcobWithPreset(
        FflogsTrustReplayRunner runner,
        ReplayFightTimeline timeline,
        string packsDir,
        PartyPosition perspective,
        string presetId) =>
        runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = perspective,
            ModuleKey = "ucob",
            PacksDirectory = packsDir,
            StrategySelection = new EncounterStrategySelection { PresetId = presetId },
            StepMs = 50L,
            SimulatedComputeLatencyMs = 20L,
            NetworkProfile = ReplayNetworkProfile.Standard150Ms,
            AsyncSolverEnabled = true,
            CaptureFrameTrace = true,
            MeasureSteadyStateAllocations = true
        });

    private static Vector2 SamplePlayerPosAt(TrustReplayReport report, long targetAtMs)
    {
        Assert.NotEmpty(report.FrameTrace);
        var best = report.FrameTrace[^1];
        var bestDiff = long.MaxValue;
        for (var i = 0; i < report.FrameTrace.Count; i++)
        {
            var f = report.FrameTrace[i];
            var diff = Math.Abs(f.AtMs - targetAtMs);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = f;
            }
        }
        return new Vector2(best.ServerX, best.ServerZ);
    }

    private static (string FflogsJson, string AugmentJson) BuildUcobAsymmetricNeurolinkFight()
    {
        const long fightStart = 100_000L;
        var actors = new List<FflogsEncounterActor>
        {
            new(1, 0, "PlayerMT", "Player", "Paladin") { PartyPositionHint = "MT" },
            new(2, 0, "PlayerST", "Player", "Warrior") { PartyPositionHint = "ST" },
            new(3, 0, "PlayerH1", "Player", "WhiteMage") { PartyPositionHint = "H1" },
            new(4, 0, "PlayerH2", "Player", "Scholar") { PartyPositionHint = "H2" },
            new(5, 0, "PlayerD1", "Player", "Dragoon") { PartyPositionHint = "D1" },
            new(6, 0, "PlayerD2", "Player", "Ninja") { PartyPositionHint = "D2" },
            new(7, 0, "PlayerD3", "Player", "Bard") { PartyPositionHint = "D3" },
            new(8, 0, "PlayerD4", "Player", "BlackMage") { PartyPositionHint = "D4" },
            new(101, 0x1FDF, "Twintania", "Boss", "Boss"),
            new(102, 0x1FE1, "NaelDeusDarnus", "Boss", "Boss"),
            new(103, 0x1FE8, "BahamutPrime", "Boss", "Boss")
        };

        var events = new List<FflogsEncounterEvent>
        {
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 1, TargetId = 101, AbilityGameId = 9, X = 0f, Y = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 2, TargetId = 101, AbilityGameId = 31, X = 0f, Y = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 3, TargetId = 101, AbilityGameId = 119, X = -4f, Y = 5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 4, TargetId = 101, AbilityGameId = 17869, X = 4f, Y = 5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 5, TargetId = 101, AbilityGameId = 75, X = -2f, Y = -2f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 6, TargetId = 101, AbilityGameId = 2240, X = 2f, Y = -2f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 7, TargetId = 101, AbilityGameId = 97, X = -6f, Y = 6f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 8, TargetId = 101, AbilityGameId = 142, X = 6f, Y = 6f },
            new() { Timestamp = fightStart + 13_600, Type = "begincast", SourceId = 103, AbilityGameId = 9956, AbilityName = "FellruinTrio", Duration = 3000, X = 15f, Y = 0f },
            new() { Timestamp = fightStart + 14_000, Type = "begincast", SourceId = 103, AbilityGameId = 9905, AbilityName = "AethericProfusion", Duration = 5000, X = 15f, Y = 0f },
            new() { Timestamp = fightStart + 19_000, Type = "cast", SourceId = 103, AbilityGameId = 9905, AbilityName = "AethericProfusion", X = 15f, Y = 0f }
        };

        var bundle = new FflogsCachedFightBundle
        {
            ReportCode = "UCOBSTRAT01",
            FightId = 1,
            EncounterId = 1060,
            EncounterName = "TheUnendingCoilOfBahamut",
            TerritoryId = 733u,
            StartTime = fightStart,
            EndTime = fightStart + 20_000L,
            Kill = true,
            Actors = actors,
            Events = events
        };

        var augment = new ReplayAugmentDocument
        {
            TerritoryId = 733u,
            ModuleKey = "ucob",
            InitialEntities =
            [
                new ReplayAugmentEntitySpec { ActorId = 101, DataId = 0x1FDFu, Name = "Twintania", Kind = "Boss", X = 0f, Z = -6f, HitboxRadius = 4.0f, IsTargetable = true, SpawnAtMs = 0L, DespawnAtMs = 3_000L },
                new ReplayAugmentEntitySpec { ActorId = 102, DataId = 0x1FE1u, Name = "NaelDeusDarnus", Kind = "Boss", X = 0f, Z = 0f, HitboxRadius = 4.0f, IsTargetable = true, SpawnAtMs = 3_000L, DespawnAtMs = 13_500L },
                new ReplayAugmentEntitySpec { ActorId = 103, DataId = 0x1FE8u, Name = "BahamutPrime", Kind = "Boss", X = 15f, Z = 0f, HitboxRadius = 4.5f, IsTargetable = true, SpawnAtMs = 13_500L, DespawnAtMs = 20_500L },
                // 依次在不同时刻落地，保证 SpawnOrder 严格为 1(nl1) < 2(nl2) < 3(nl3)。
                new ReplayAugmentEntitySpec { ActorId = 5001, DataId = 0x1E88FFu, Name = "Neurolink1", Kind = "EventObj", X = -7.5f, Z = -6.5f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 200L },
                new ReplayAugmentEntitySpec { ActorId = 5002, DataId = 0x1E88FFu, Name = "Neurolink2", Kind = "EventObj", X = 10.2f, Z = -1.8f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 500L },
                new ReplayAugmentEntitySpec { ActorId = 5003, DataId = 0x1E88FFu, Name = "Neurolink3", Kind = "EventObj", X = -1.5f, Z = 11.4f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 800L }
            ],
            HitRules =
            [
                new ReplayActionHitRule { ActionId = 9905u, Kind = ReplayHitRuleKind.SoakMandatoryGoal, OuterRadius = 1.85f, ActionName = "AethericProfusion" }
            ]
        };

        return (JsonSerializer.Serialize(bundle), JsonSerializer.Serialize(augment));
    }

    private static (string FflogsJson, string AugmentJson) BuildFruP4CrystallizeTimeFight()
    {
        const long fightStart = 200_000L;
        var actors = new List<FflogsEncounterActor>
        {
            new(1, 0, "FruMT", "Player", "Paladin") { PartyPositionHint = "MT" },
            new(2, 0, "FruST", "Player", "Warrior") { PartyPositionHint = "ST" },
            new(3, 0, "FruH1", "Player", "WhiteMage") { PartyPositionHint = "H1" },
            new(4, 0, "FruH2", "Player", "Scholar") { PartyPositionHint = "H2" },
            new(5, 0, "FruD1", "Player", "Dragoon") { PartyPositionHint = "D1" },
            new(6, 0, "FruD2", "Player", "Ninja") { PartyPositionHint = "D2" },
            new(7, 0, "FruD3", "Player", "Bard") { PartyPositionHint = "D3" },
            new(8, 0, "FruD4", "Player", "BlackMage") { PartyPositionHint = "D4" },
            new(201, 0x45A9, "UsurperOfFrostP4", "Boss", "Boss")
        };

        var events = new List<FflogsEncounterEvent>
        {
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 1, TargetId = 201, AbilityGameId = 9, X = 96.5f, Y = 104f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 2, TargetId = 201, AbilityGameId = 31, X = 103.5f, Y = 104f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 3, TargetId = 201, AbilityGameId = 119, X = 91.5f, Y = 110f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 4, TargetId = 201, AbilityGameId = 17869, X = 108.5f, Y = 110f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 5, TargetId = 201, AbilityGameId = 75, X = 97f, Y = 106f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 6, TargetId = 201, AbilityGameId = 2240, X = 103f, Y = 106f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 7, TargetId = 201, AbilityGameId = 97, X = 100f, Y = 116.5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 8, TargetId = 201, AbilityGameId = 142, X = 100f, Y = 111.5f },
            new() { Timestamp = fightStart + 500, Type = "begincast", SourceId = 201, AbilityGameId = 0x9D30, AbilityName = "CrystallizeTimeUsurper", Duration = 5_000L, X = 100f, Y = 100f },
            new() { Timestamp = fightStart + 5_500, Type = "cast", SourceId = 201, AbilityGameId = 0x9D30, AbilityName = "CrystallizeTimeUsurper", X = 100f, Y = 100f }
        };

        var bundle = new FflogsCachedFightBundle
        {
            ReportCode = "FRUSTRAT01",
            FightId = 1,
            EncounterId = 1079,
            EncounterName = "FuturesRewrittenUltimate",
            TerritoryId = 1238u,
            StartTime = fightStart,
            EndTime = fightStart + 6_500L,
            Kill = true,
            Actors = actors,
            Events = events
        };

        var augment = new ReplayAugmentDocument
        {
            TerritoryId = 1238u,
            ModuleKey = "fru",
            InitialEntities =
            [
                new ReplayAugmentEntitySpec { ActorId = 201, DataId = 0x45A9u, Name = "UsurperOfFrostP4", Kind = "Boss", X = 100f, Z = 100f, HitboxRadius = 4.5f, IsTargetable = true, SpawnAtMs = 0L },
                new ReplayAugmentEntitySpec { ActorId = 6001, DataId = 0x45B1u, Name = "FragmentOfFate", Kind = "Helper", X = 100f, Z = 84f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 0L }
            ],
            HitRules =
            [
                new ReplayActionHitRule { ActionId = 0x9D30u, Kind = ReplayHitRuleKind.SoakMandatoryGoal, OuterRadius = 2.2f, ActionName = "CrystallizeTimeUsurper" }
            ]
        };

        return (JsonSerializer.Serialize(bundle), JsonSerializer.Serialize(augment));
    }

    private static (string FflogsJson, string AugmentJson) BuildTopP1LooperFight()
    {
        const long fightStart = 300_000L;
        var actors = new List<FflogsEncounterActor>
        {
            new(1, 0, "TopMT", "Player", "Paladin") { PartyPositionHint = "MT" },
            new(2, 0, "TopST", "Player", "Warrior") { PartyPositionHint = "ST" },
            new(3, 0, "TopH1", "Player", "WhiteMage") { PartyPositionHint = "H1" },
            new(4, 0, "TopH2", "Player", "Scholar") { PartyPositionHint = "H2" },
            new(5, 0, "TopD1", "Player", "Dragoon") { PartyPositionHint = "D1" },
            new(6, 0, "TopD2", "Player", "Ninja") { PartyPositionHint = "D2" },
            new(7, 0, "TopD3", "Player", "Bard") { PartyPositionHint = "D3" },
            new(8, 0, "TopD4", "Player", "BlackMage") { PartyPositionHint = "D4" },
            new(301, 0x3D5C, "OmegaP1", "Boss", "Boss")
        };

        var events = new List<FflogsEncounterEvent>
        {
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 1, TargetId = 301, AbilityGameId = 9, X = 100f, Y = 100f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 2, TargetId = 301, AbilityGameId = 31, X = 100f, Y = 103f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 3, TargetId = 301, AbilityGameId = 119, X = 100f, Y = 97f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 4, TargetId = 301, AbilityGameId = 17869, X = 97f, Y = 100f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 5, TargetId = 301, AbilityGameId = 75, X = 103f, Y = 100f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 6, TargetId = 301, AbilityGameId = 2240, X = 98f, Y = 102f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 7, TargetId = 301, AbilityGameId = 97, X = 102f, Y = 102f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 8, TargetId = 301, AbilityGameId = 142, X = 102f, Y = 98f },
            new() { Timestamp = fightStart + 200, Type = "begincast", SourceId = 301, AbilityGameId = 0x7B03, AbilityName = "ProgramLoop", Duration = 5_000L, X = 100f, Y = 100f },
            new() { Timestamp = fightStart + 250, Type = "applydebuff", SourceId = 301, TargetId = 1, AbilityGameId = 0xBBC, Duration = 15_000L },
            new() { Timestamp = fightStart + 250, Type = "applydebuff", SourceId = 301, TargetId = 3, AbilityGameId = 0xBBC, Duration = 15_000L },
            new() { Timestamp = fightStart + 5_000, Type = "cast", SourceId = 301, AbilityGameId = 0x7B04, AbilityName = "StorageViolation1", X = 100f, Y = 100f }
        };

        var bundle = new FflogsCachedFightBundle
        {
            ReportCode = "TOPSTRAT01",
            FightId = 1,
            EncounterId = 1068,
            EncounterName = "TheOmegaProtocol",
            TerritoryId = 1122u,
            StartTime = fightStart,
            EndTime = fightStart + 6_000L,
            Kill = true,
            Actors = actors,
            Events = events
        };

        var augment = new ReplayAugmentDocument
        {
            TerritoryId = 1122u,
            ModuleKey = "top",
            InitialEntities =
            [
                new ReplayAugmentEntitySpec { ActorId = 301, DataId = 0x3D5Cu, Name = "OmegaP1", Kind = "Boss", X = 100f, Z = 100f, HitboxRadius = 4.5f, IsTargetable = true, SpawnAtMs = 0L },
                new ReplayAugmentEntitySpec { ActorId = 4001, DataId = 0x1EB83Du, Name = "TowerNorth", Kind = "EventObj", X = 100f, Z = 88f, HitboxRadius = 3.0f, IsTargetable = false, SpawnAtMs = 200L },
                new ReplayAugmentEntitySpec { ActorId = 4002, DataId = 0x1EB83Du, Name = "TowerSouth", Kind = "EventObj", X = 100f, Z = 112f, HitboxRadius = 3.0f, IsTargetable = false, SpawnAtMs = 200L }
            ],
            HitRules =
            [
                new ReplayActionHitRule { ActionId = 0x7B04u, Kind = ReplayHitRuleKind.SoakMandatoryGoal, OuterRadius = 3.0f, ActionName = "StorageViolation1" }
            ]
        };

        return (JsonSerializer.Serialize(bundle), JsonSerializer.Serialize(augment));
    }

    private static CombatFrame BuildEightPlayerFrame(
        long sampledAtMs,
        uint territoryId,
        Vector3 playerPos,
        EntitySnapshot[] entities,
        CombatEvent[]? events = null)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(1, PlayerId, JobId.Warrior, 100, 100_000u, 100_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, ResolvedPartyPosition = PartyPosition.MT, PositionYalms = playerPos },
            new PartyMemberSnapshot(2, Ally2Id, JobId.Paladin, 100, 100_000u, 100_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, ResolvedPartyPosition = PartyPosition.ST, PositionYalms = playerPos + new Vector3(3f, 0f, 0f) },
            new PartyMemberSnapshot(3, Ally3Id, JobId.WhiteMage, 100, 80_000u, 80_000u, 10_000u, 10_000u, false) { Role = JobRole.Healer, ResolvedPartyPosition = PartyPosition.H1, PositionYalms = playerPos + new Vector3(-3f, 0f, 0f) },
            new PartyMemberSnapshot(4, Ally4Id, JobId.Sage, 100, 80_000u, 80_000u, 10_000u, 10_000u, false) { Role = JobRole.Healer, ResolvedPartyPosition = PartyPosition.H2, PositionYalms = playerPos + new Vector3(0f, 0f, 3f) },
            new PartyMemberSnapshot(5, Ally5Id, JobId.Dragoon, 100, 90_000u, 90_000u, 10_000u, 10_000u, false) { Role = JobRole.MeleeDps, ResolvedPartyPosition = PartyPosition.D1, PositionYalms = playerPos + new Vector3(-2f, 0f, -2f) },
            new PartyMemberSnapshot(6, Ally6Id, JobId.Ninja, 100, 90_000u, 90_000u, 10_000u, 10_000u, false) { Role = JobRole.MeleeDps, ResolvedPartyPosition = PartyPosition.D2, PositionYalms = playerPos + new Vector3(2f, 0f, -2f) },
            new PartyMemberSnapshot(7, Ally7Id, JobId.Bard, 100, 85_000u, 85_000u, 10_000u, 10_000u, false) { Role = JobRole.RangedDps, ResolvedPartyPosition = PartyPosition.D3, PositionYalms = playerPos + new Vector3(-4f, 0f, 4f) },
            new PartyMemberSnapshot(8, Ally8Id, JobId.BlackMage, 100, 85_000u, 85_000u, 10_000u, 10_000u, false) { Role = JobRole.MagicDps, ResolvedPartyPosition = PartyPosition.D4, PositionYalms = playerPos + new Vector3(4f, 0f, 4f) }
        };

        var primaryTarget = entities.Length > 0 ? entities[0].ObjectId : (ulong?)null;
        return new CombatFrame
        {
            Header = new CombatFrameHeader(sampledAtMs, territoryId, 99UL),
            Encounter = new EncounterSnapshot
            {
                DutyState = DutyState.InProgress,
                InCombat = true,
                InBossBattle = true,
                IsHighEndDuty = true,
                IsPvp = false,
                TerritoryId = territoryId
            },
            Player = new PlayerSnapshot(
                ObjectId: PlayerId,
                JobId: JobId.Warrior,
                Level: 100,
                PositionYalms: playerPos,
                FacingRadians: 0f,
                CurrentHp: 100_000u,
                MaxHp: 100_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsMoving: false,
                IsCasting: false,
                CastActionId: null,
                CastRemainingMs: null,
                IsDead: false,
                InCombat: true,
                CurrentTargetObjectId: primaryTarget)
            {
                Role = JobRole.Tank,
                HitboxRadiusYalms = 0.5f,
                PartyPosition = PartyPosition.MT
            },
            CurrentTarget = new CurrentTargetSnapshot(primaryTarget),
            Party = party,
            Entities = entities,
            Events = new CombatEventBatch(
                sampledAtMs - 50L,
                sampledAtMs,
                new EventLoss(EventLossKind.Complete, null),
                events ?? [])
        };
    }

    private static EntitySnapshot MakeBoss(ulong objectId, uint dataId, Vector3 pos, bool isCasting = false, uint castActionId = 0u) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 4.5f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 3_500L : null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 10_000_000u,
            MaxHp: 10_000_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = pos,
            CastTotalMs = isCasting ? 4_000L : null
        };

    private static EntitySnapshot MakeHelper(ulong objectId, uint dataId, Vector3 pos) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 1.0f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: false,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 1u,
            MaxHp: 1u,
            CurrentMp: 0u,
            MaxMp: 0u,
            CurrentTargetObjectId: null)
        {
            ObjectKind = EntityObjectKind.BattleNpc
        };

    private sealed class StagedUltimatesPackScope : IDisposable
    {
        private StagedUltimatesPackScope(string packsDirectory)
        {
            PacksDirectory = packsDirectory;
        }

        public string PacksDirectory { get; }

        public static StagedUltimatesPackScope Create()
        {
            var repoRoot = FindRepoRoot();
            var debugDll = Path.Combine(repoRoot, "Output", "Debug", "TrustPacks", "TrustPack.Ultimates.dll");
            var releaseDll = Path.Combine(repoRoot, "Output", "Release", "TrustPacks", "TrustPack.Ultimates.dll");
            var dllPath = File.Exists(debugDll) ? debugDll : releaseDll;
            Assert.True(File.Exists(dllPath), $"TrustPack.Ultimates.dll not found at '{debugDll}' or '{releaseDll}'.");

            var indexSrc = Path.Combine(repoRoot, "trust-packs", "pack-index.json");
            Assert.True(File.Exists(indexSrc), $"pack-index.json not found at '{indexSrc}'.");

            var tempDir = Path.Combine(Path.GetTempPath(), "ae4_ult_multistrat_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            File.Copy(dllPath, Path.Combine(tempDir, "TrustPack.Ultimates.dll"), overwrite: true);
            File.Copy(indexSrc, Path.Combine(tempDir, "pack-index.json"), overwrite: true);
            return new StagedUltimatesPackScope(tempDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(PacksDirectory))
                    Directory.Delete(PacksDirectory, recursive: true);
            }
            catch
            {
            }
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root containing AEAssist4.sln.");
        }
    }
}
