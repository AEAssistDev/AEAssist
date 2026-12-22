using System.Numerics;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.TrustReplay;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v4 Phase 3 基于 FFLogs 与 <c>combat-log-v1</c> 的离线闭环仿真回归测试套件：
/// 1. 真实 <c>UCOBModule</c>（P1 非对称拘束器 + P2 奈尔台词 + P3 灾厄三重奏）10Hz + 150ms 闭环回放、0 可规避受击、稳态 0 B GC 与标准 <c>combat-log-v1</c> 导出；
/// 2. 同场 FFLogs 战报多视角（D1 近战 vs D3 远敏 vs D4 法系）Uptime 量化对比；
/// 3. 确定性队友对抗扰动（队友阵亡补位 / 错占槽位）+ 多攻略 <see cref="StrategyAbComparator"/> A/B 差异报告；
/// 4. 标准 <c>combat-log-v1</c> <c>.jsonl</c> 反向回放无损闭环验收。
/// </summary>
public sealed class TrustFflogsReplayTests
{
    // ─────────────────────────── 测试 1：FFLogs 格式 UCOB（P1 拘束器 + P2 奈尔台词 + P3 灾厄三重奏）闭环回放 ───────────────────────────

    [Fact]
    public void UcobFflogsReplay_P1NeurolinksP2NaelQuoteP3Fellruin_ZeroHitsZeroSteadyGcAndCombatLogV1()
    {
        using var packStage = StagedUltimatesPackScope.Create();
        var (fflogsJson, augmentJson) = BuildUcobFflogsAndAugmentJson();
        var timeline = ReplayInputLoader.LoadFromFflogsJson(fflogsJson, augmentJson);

        Assert.Equal(ReplayInputSourceKind.FflogsBundle, timeline.SourceKind);
        Assert.Equal(733u, timeline.TerritoryId);
        Assert.True(timeline.Actors.Count >= 14); // 8 players + 3 bosses + 3 neurolinks

        var runner = new FflogsTrustReplayRunner();
        var report = runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.MT,
            ModuleKey = "ucob",
            PacksDirectory = packStage.PacksDirectory,
            StrategyPresetId = "game8",
            StepMs = 50L,
            SimulatedComputeLatencyMs = 20L,
            NetworkProfile = ReplayNetworkProfile.Standard150Ms,
            AsyncSolverEnabled = true,
            CaptureFrameTrace = true,
            MeasureSteadyStateAllocations = true,
        });

        Assert.False(report.IsModuleTripped, report.TripReason ?? string.Empty);
        Assert.Equal("ucob", report.ModuleKey);
        Assert.Equal(733u, report.TerritoryId);
        Assert.Equal("MT", report.PerspectivePosition);
        Assert.Contains("P1_Twintania", report.VisitedPhases);
        Assert.Contains("P2_Nael", report.VisitedPhases);
        Assert.Contains("P3_Bahamut", report.VisitedPhases);

        Assert.Equal(0, report.Metrics.AvoidableHits);
        Assert.Equal(0L, report.Metrics.SteadyStateAllocBytes);
        Assert.True(report.Metrics.AvgScriptFrameUs < 1000.0, $"Expected avg script frame < 1000us, got {report.Metrics.AvgScriptFrameUs:F2}us");
        Assert.True(report.Metrics.TotalPositionPackets > 0);
        Assert.True(report.Metrics.AsyncCompletedSolves > 0);
        Assert.True(report.HitEvents.Count >= 3, $"Expected >= 3 resolved UCOB mechanics (Dynamo, Chariot, Profusion), got {report.HitEvents.Count}");
        Assert.DoesNotContain(report.HitEvents, h => !h.IsUnavoidable && h.WasHit);
        Assert.NotEmpty(report.FrameTrace);

        // 验证导出标准 combat-log-v1 JSONL 与 2D replay-trace.json 均可干净解析。
        var jsonl = CombatLogV1Exporter.SerializeToJsonl(timeline, report);
        var lines = jsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length >= 20);

        using (var firstDoc = JsonDocument.Parse(lines[0]))
        {
            Assert.Equal("combat.start", firstDoc.RootElement.GetProperty("ev").GetString());
            Assert.Equal("combat", firstDoc.RootElement.GetProperty("cat").GetString());
            Assert.Equal(1, firstDoc.RootElement.GetProperty("d").GetProperty("schemaVersion").GetInt32());
            Assert.Equal(733u, firstDoc.RootElement.GetProperty("d").GetProperty("territoryId").GetUInt32());
        }

        using (var lastDoc = JsonDocument.Parse(lines[^1]))
        {
            Assert.Equal("combat.end", lastDoc.RootElement.GetProperty("ev").GetString());
            Assert.True(lastDoc.RootElement.GetProperty("d").GetProperty("hadCombat").GetBoolean());
        }

        var traceJson = ReplayTraceExporter.SerializeTraceJson(report);
        using var traceDoc = JsonDocument.Parse(traceJson);
        Assert.Equal("ucob", traceDoc.RootElement.GetProperty("moduleKey").GetString());
        Assert.True(traceDoc.RootElement.GetProperty("frames").GetArrayLength() == report.FrameTrace.Count);
    }

    // ─────────────────────────── 测试 2：多视角（D1 近战 vs D3 远敏 vs D4 法系）与 Uptime 量化对比 ───────────────────────────

    [Fact]
    public void MultiPerspectiveReplay_D1MeleeVsD3OuterBaitVsD4Caster_QuantifiesUptimeAndZeroHits()
    {
        var (fflogsJson, augmentJson) = BuildRoleSplitFflogsAndAugmentJson();
        var timeline = ReplayInputLoader.LoadFromFflogsJson(fflogsJson, augmentJson);
        var runner = new FflogsTrustReplayRunner();

        var reportD1 = runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.D1,
            ModuleInstance = new RoleSplitAndStrategyTestModule(),
            ModuleKey = "role_split_demo",
            StrategyPresetId = "uptime_melee",
            CaptureFrameTrace = false,
        });

        var reportD3 = runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.D3,
            ModuleInstance = new RoleSplitAndStrategyTestModule(),
            ModuleKey = "role_split_demo",
            StrategyPresetId = "uptime_melee",
            CaptureFrameTrace = false,
        });

        var reportD4 = runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.D4,
            ModuleInstance = new RoleSplitAndStrategyTestModule(),
            ModuleKey = "role_split_demo",
            StrategyPresetId = "uptime_melee",
            SimulateCasterCasts = true,
            CaptureFrameTrace = false,
        });

        Assert.False(reportD1.IsModuleTripped);
        Assert.False(reportD3.IsModuleTripped);
        Assert.False(reportD4.IsModuleTripped);

        Assert.Equal(0, reportD1.Metrics.AvoidableHits);
        Assert.Equal(0, reportD3.Metrics.AvoidableHits);
        Assert.Equal(0, reportD4.Metrics.AvoidableHits);
        Assert.Equal(0L, reportD1.Metrics.SteadyStateAllocBytes);

        // D1 近战留在 Boss Hitbox(4.0) + 3.0 = 7.0y 输出圈内，离开近战圈时间显著低于外圈引导视角 D3。
        Assert.True(
            reportD1.Metrics.MeleeOutOfRangeSec + 1.5 < reportD3.Metrics.MeleeOutOfRangeSec,
            $"Expected D1 melee out-of-range ({reportD1.Metrics.MeleeOutOfRangeSec:F2}s) to be significantly lower than D3 outer bait ({reportD3.Metrics.MeleeOutOfRangeSec:F2}s).");
        Assert.True(
            reportD1.Metrics.MeleeUptimeRatio > reportD3.Metrics.MeleeUptimeRatio + 0.25,
            $"Expected D1 uptime ({reportD1.Metrics.MeleeUptimeRatio:P1}) > D3 ({reportD3.Metrics.MeleeUptimeRatio:P1}).");

        // 使用 StrategyAbComparator 做视角对比同样产出清晰结构化差异。
        var perspectiveDiff = StrategyAbComparator.BuildReport(reportD1, reportD3, "D1_Melee", "D3_OuterBait");
        Assert.True(perspectiveDiff.MeleeOutOfRangeSecDelta > 1.5);
        Assert.Equal("A", perspectiveDiff.Winner);
        Assert.Equal("higher_melee_uptime", perspectiveDiff.WinnerReasonCode);
    }

    // ─────────────────────────── 测试 3：队友扰动（阵亡补位 / 错占槽位）+ 多攻略 A/B 对比 ───────────────────────────

    [Fact]
    public void AllyPerturbationAndStrategyAbComparison_DeadAllyFillInZeroHitsAndReproducibleAbDiff()
    {
        var (fflogsJson, augmentJson) = BuildRoleSplitFflogsAndAugmentJson();
        var timeline = ReplayInputLoader.LoadFromFflogsJson(fflogsJson, augmentJson);
        var runner = new FflogsTrustReplayRunner();

        // 3A. 注入确定性对抗扰动：ST 于 400ms 阵亡（需 D1 接管北侧关键塔位），同时 H1 延迟 0.5s、D2 错占原近战位。
        var perturbedReport = runner.Run(timeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.D1,
            ModuleInstance = new DeadAllyFillInTestModule(),
            ModuleKey = "fillin_demo",
            Perturbation = new AllyPerturbationSpec
            {
                KillAllyPosition = PartyPosition.ST,
                KillAllyAtMs = 400L,
                WrongSlotAllyPos = PartyPosition.D2,
                WrongSlotOverrideXZ = new Vector2(0f, 4.5f),
                WrongSlotStartMs = 300L,
                WrongSlotEndMs = 6_000L,
                DelayAllyPosition = PartyPosition.H1,
                DelayAllySec = 0.5f,
            },
            CaptureFrameTrace = false,
        });

        Assert.False(perturbedReport.IsModuleTripped);
        Assert.Equal(0, perturbedReport.Metrics.AvoidableHits);
        Assert.NotEmpty(perturbedReport.HitEvents);
        Assert.DoesNotContain(perturbedReport.HitEvents, h => !h.IsUnavoidable && h.WasHit);

        // 3B. 多攻略 A/B 对比（uptime_melee vs safe_outer）：验证量化差异与 100% 确定性复现。
        var comparator = new StrategyAbComparator(runner);
        var diff1 = comparator.Compare(
            timeline,
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleInstance = new RoleSplitAndStrategyTestModule(),
                ModuleKey = "role_split_demo",
                StrategySelection = new EncounterStrategySelection { PresetId = "uptime_melee" },
                CaptureFrameTrace = false,
            },
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleInstance = new RoleSplitAndStrategyTestModule(),
                ModuleKey = "role_split_demo",
                StrategySelection = new EncounterStrategySelection { PresetId = "safe_outer" },
                CaptureFrameTrace = false,
            },
            labelA: "uptime_melee",
            labelB: "safe_outer");

        var diff2 = comparator.Compare(
            timeline,
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleInstance = new RoleSplitAndStrategyTestModule(),
                ModuleKey = "role_split_demo",
                StrategySelection = new EncounterStrategySelection { PresetId = "uptime_melee" },
                CaptureFrameTrace = false,
            },
            new TrustReplayOptions
            {
                PerspectivePosition = PartyPosition.D1,
                ModuleInstance = new RoleSplitAndStrategyTestModule(),
                ModuleKey = "role_split_demo",
                StrategySelection = new EncounterStrategySelection { PresetId = "safe_outer" },
                CaptureFrameTrace = false,
            },
            labelA: "uptime_melee",
            labelB: "safe_outer");

        Assert.Equal(0, diff1.ReportA.Metrics.AvoidableHits);
        Assert.Equal(0, diff1.ReportB.Metrics.AvoidableHits);
        Assert.Equal("uptime_melee", diff1.ReportA.StrategyPresetId);
        Assert.Equal("safe_outer", diff1.ReportB.StrategyPresetId);
        Assert.True(diff1.MeleeOutOfRangeSecDelta > 1.5, $"Expected safe_outer melee out-of-range delta > 1.5s, got {diff1.MeleeOutOfRangeSecDelta:F2}s");
        Assert.True(diff1.TotalMoveDistanceDeltaYalms > 1.0, $"Expected safe_outer move delta > 1.0y, got {diff1.TotalMoveDistanceDeltaYalms:F2}y");
        Assert.Equal("A", diff1.Winner);
        Assert.Equal("higher_melee_uptime", diff1.WinnerReasonCode);

        // 比特级确定性复现校验。
        Assert.Equal(diff1.Winner, diff2.Winner);
        Assert.Equal(diff1.AvoidableHitsDelta, diff2.AvoidableHitsDelta);
        Assert.Equal(diff1.MeleeOutOfRangeSecDelta, diff2.MeleeOutOfRangeSecDelta);
        Assert.Equal(diff1.TotalMoveDistanceDeltaYalms, diff2.TotalMoveDistanceDeltaYalms);
        Assert.Equal(diff1.MinSafetyMarginYalmsDelta, diff2.MinSafetyMarginYalmsDelta);
    }

    // ─────────────────────────── 测试 4：combat-log-v1 .jsonl 反向回放无损闭环 ───────────────────────────

    [Fact]
    public void CombatLogV1ReverseReplay_RoundTripFromUcobExport_LosslessClosedLoop()
    {
        using var packStage = StagedUltimatesPackScope.Create();
        var (fflogsJson, augmentJson) = BuildUcobFflogsAndAugmentJson();
        var originalTimeline = ReplayInputLoader.LoadFromFflogsJson(fflogsJson, augmentJson);

        var runner = new FflogsTrustReplayRunner();
        var originalReport = runner.Run(originalTimeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.MT,
            ModuleKey = "ucob",
            PacksDirectory = packStage.PacksDirectory,
            StrategyPresetId = "game8",
            CaptureFrameTrace = false,
        });

        Assert.Equal(0, originalReport.Metrics.AvoidableHits);

        // 1. 导出标准 combat-log-v1 .jsonl。
        var exportedJsonl = CombatLogV1Exporter.SerializeToJsonl(originalTimeline, originalReport);

        // 2. 喂回 ReplayInputLoader 反向解析为统一 ReplayFightTimeline 并重跑真实 UCOBModule。
        var roundTripTimeline = ReplayInputLoader.LoadFromCombatLogJsonl(exportedJsonl, "ucob_roundtrip");
        Assert.Equal(ReplayInputSourceKind.CombatLogV1, roundTripTimeline.SourceKind);
        Assert.Equal(originalTimeline.TerritoryId, roundTripTimeline.TerritoryId);
        Assert.Equal(originalTimeline.Actors.Count, roundTripTimeline.Actors.Count);
        Assert.Equal(originalTimeline.HitRules.Count, roundTripTimeline.HitRules.Count);

        var roundTripReport = runner.Run(roundTripTimeline, new TrustReplayOptions
        {
            PerspectivePosition = PartyPosition.MT,
            ModuleKey = "ucob",
            PacksDirectory = packStage.PacksDirectory,
            StrategyPresetId = "game8",
            CaptureFrameTrace = false,
        });

        Assert.False(roundTripReport.IsModuleTripped, roundTripReport.TripReason ?? string.Empty);
        Assert.Equal(0, roundTripReport.Metrics.AvoidableHits);
        Assert.Equal(0L, roundTripReport.Metrics.SteadyStateAllocBytes);
        Assert.Equal(originalReport.VisitedPhases, roundTripReport.VisitedPhases);
        Assert.Equal(originalReport.HitEvents.Count, roundTripReport.HitEvents.Count);
        Assert.DoesNotContain(roundTripReport.HitEvents, h => !h.IsUnavoidable && h.WasHit);
    }

    // ─────────────────────────── 夹具构造：UCOB FFLogs + Augment JSON ───────────────────────────

    private static (string FflogsJson, string AugmentJson) BuildUcobFflogsAndAugmentJson()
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
            new(103, 0x1FE8, "BahamutPrime", "Boss", "Boss"),
        };

        var events = new List<FflogsEncounterEvent>
        {
            // P1 初始站位（7 名队友 + 本机 MT）。
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 1, TargetId = 101, AbilityGameId = 9, X = 0f, Y = 3f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 2, TargetId = 101, AbilityGameId = 31, X = 4f, Y = -4f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 3, TargetId = 101, AbilityGameId = 119, X = -4f, Y = 5f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 4, TargetId = 101, AbilityGameId = 17869, X = 4f, Y = 5f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 5, TargetId = 101, AbilityGameId = 75, X = -2f, Y = -2f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 6, TargetId = 101, AbilityGameId = 2240, X = 2f, Y = -2f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 7, TargetId = 101, AbilityGameId = 97, X = -6f, Y = 6f, Facing = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 8, TargetId = 101, AbilityGameId = 142, X = 6f, Y = 6f, Facing = 0f },
            new() { Timestamp = fightStart + 200, Type = "begincast", SourceId = 101, TargetId = 1, AbilityGameId = 9897, Duration = 1500, X = 0f, Y = -6f },

            // P2 奈尔：月环(9916) -> 钢铁(9915) 结算，队友同步按真实机制内收与外撤。
            new() { Timestamp = fightStart + 3_200, Type = "cast", SourceId = 2, TargetId = 102, AbilityGameId = 31, X = 10f, Y = 0f },
            new() { Timestamp = fightStart + 3_200, Type = "cast", SourceId = 5, TargetId = 102, AbilityGameId = 75, X = 8f, Y = 2f },
            new() { Timestamp = fightStart + 7_800, Type = "cast", SourceId = 2, TargetId = 102, AbilityGameId = 31, X = 2f, Y = 0f },
            new() { Timestamp = fightStart + 7_800, Type = "cast", SourceId = 5, TargetId = 102, AbilityGameId = 75, X = -2f, Y = 1f },
            new() { Timestamp = fightStart + 8_300, Type = "cast", SourceId = 102, AbilityGameId = 9916, AbilityName = "LunarDynamo", X = 0f, Y = 0f },
            new() { Timestamp = fightStart + 11_000, Type = "cast", SourceId = 2, TargetId = 102, AbilityGameId = 31, X = 12f, Y = 0f },
            new() { Timestamp = fightStart + 11_000, Type = "cast", SourceId = 5, TargetId = 102, AbilityGameId = 75, X = -12f, Y = 2f },
            new() { Timestamp = fightStart + 11_400, Type = "cast", SourceId = 102, AbilityGameId = 9915, AbilityName = "IronChariot", X = 0f, Y = 0f },

            // P3 巴哈姆特（东侧 (15, 0)）：灾厄三重奏(9956) + 以太溢流(9905) 强制站入顺时针映射拘束器。
            new() { Timestamp = fightStart + 13_600, Type = "begincast", SourceId = 103, AbilityGameId = 9956, AbilityName = "FellruinTrio", Duration = 3000, X = 15f, Y = 0f },
            new() { Timestamp = fightStart + 14_000, Type = "begincast", SourceId = 103, AbilityGameId = 9905, AbilityName = "AethericProfusion", Duration = 5000, X = 15f, Y = 0f },
            new() { Timestamp = fightStart + 18_500, Type = "cast", SourceId = 2, TargetId = 103, AbilityGameId = 31, X = -1.5f, Y = 11.4f },
            new() { Timestamp = fightStart + 18_500, Type = "cast", SourceId = 5, TargetId = 103, AbilityGameId = 75, X = -7.5f, Y = -6.5f },
            new() { Timestamp = fightStart + 19_000, Type = "cast", SourceId = 103, AbilityGameId = 9905, AbilityName = "AethericProfusion", X = 15f, Y = 0f },
        };

        var bundle = new FflogsCachedFightBundle
        {
            ReportCode = "UCOBTEST01",
            FightId = 7,
            EncounterId = 1060,
            EncounterName = "TheUnendingCoilOfBahamut",
            TerritoryId = 733u,
            StartTime = fightStart,
            EndTime = fightStart + 20_000L,
            Kill = true,
            Actors = actors,
            Events = events,
        };

        // 配套增补：P1 坦克实测放下的 3 个非对称拘束器 EventObj (0x1E88FF) + Boss 阶段切换存活窗 + P2 奈尔台词 6492。
        var augment = new ReplayAugmentDocument
        {
            TerritoryId = 733u,
            ModuleKey = "ucob",
            InitialEntities =
            [
                new ReplayAugmentEntitySpec { ActorId = 101, DataId = 0x1FDFu, Name = "Twintania", Kind = "Boss", X = 0f, Z = -6f, HitboxRadius = 4.0f, IsTargetable = true, SpawnAtMs = 0L, DespawnAtMs = 3_000L },
                new ReplayAugmentEntitySpec { ActorId = 102, DataId = 0x1FE1u, Name = "NaelDeusDarnus", Kind = "Boss", X = 0f, Z = 0f, HitboxRadius = 4.0f, IsTargetable = true, SpawnAtMs = 3_000L, DespawnAtMs = 13_500L },
                new ReplayAugmentEntitySpec { ActorId = 103, DataId = 0x1FE8u, Name = "BahamutPrime", Kind = "Boss", X = 15f, Z = 0f, HitboxRadius = 4.5f, IsTargetable = true, SpawnAtMs = 13_500L, DespawnAtMs = 20_500L },
                new ReplayAugmentEntitySpec { ActorId = 5001, DataId = 0x1E88FFu, Name = "Neurolink1", Kind = "EventObj", X = -7.5f, Z = -6.5f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 200L },
                new ReplayAugmentEntitySpec { ActorId = 5002, DataId = 0x1E88FFu, Name = "Neurolink2", Kind = "EventObj", X = 10.2f, Z = -1.8f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 200L },
                new ReplayAugmentEntitySpec { ActorId = 5003, DataId = 0x1E88FFu, Name = "Neurolink3", Kind = "EventObj", X = -1.5f, Z = 11.4f, HitboxRadius = 1.5f, IsTargetable = false, SpawnAtMs = 200L },
            ],
            Events =
            [
                new ReplayAugmentEventSpec { AtMs = 3_200L, Kind = "NpcYell", SourceActorId = 102, SourceDataId = 0x1FE1u, ActionOrIconId = 6492u, X = 0f, Z = 0f, Label = "DynamoChariot" },
            ],
            HitRules =
            [
                new ReplayActionHitRule { ActionId = 9916u, Kind = ReplayHitRuleKind.Donut, InnerRadiusOrHalfWidth = 6.0f, OuterRadius = 22.0f, CenterX = 0f, CenterZ = 0f, ActionName = "LunarDynamo" },
                new ReplayActionHitRule { ActionId = 9915u, Kind = ReplayHitRuleKind.Circle, OuterRadius = 8.55f, CenterX = 0f, CenterZ = 0f, ActionName = "IronChariot" },
                new ReplayActionHitRule { ActionId = 9905u, Kind = ReplayHitRuleKind.SoakMandatoryGoal, OuterRadius = 1.85f, ActionName = "AethericProfusion" },
            ],
        };

        return (JsonSerializer.Serialize(bundle), JsonSerializer.Serialize(augment));
    }

    private static (string FflogsJson, string AugmentJson) BuildRoleSplitFflogsAndAugmentJson()
    {
        const long fightStart = 50_000L;
        var actors = new List<FflogsEncounterActor>
        {
            new(1, 0, "TankMT", "Player", "Paladin") { PartyPositionHint = "MT" },
            new(2, 0, "TankST", "Player", "Warrior") { PartyPositionHint = "ST" },
            new(3, 0, "HealH1", "Player", "WhiteMage") { PartyPositionHint = "H1" },
            new(4, 0, "HealH2", "Player", "Scholar") { PartyPositionHint = "H2" },
            new(5, 0, "MeleeD1", "Player", "Dragoon") { PartyPositionHint = "D1" },
            new(6, 0, "MeleeD2", "Player", "Ninja") { PartyPositionHint = "D2" },
            new(7, 0, "RangedD3", "Player", "Bard") { PartyPositionHint = "D3" },
            new(8, 0, "CasterD4", "Player", "BlackMage") { PartyPositionHint = "D4" },
            new(201, 0x9001, "ArenaBoss", "Boss", "Boss"),
        };

        var events = new List<FflogsEncounterEvent>
        {
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 1, TargetId = 201, AbilityGameId = 9, X = 0f, Y = -4.5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 2, TargetId = 201, AbilityGameId = 31, X = -4.5f, Y = -4.5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 3, TargetId = 201, AbilityGameId = 119, X = -6f, Y = 5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 4, TargetId = 201, AbilityGameId = 17869, X = 6f, Y = 5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 5, TargetId = 201, AbilityGameId = 75, X = 0f, Y = 4.5f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 6, TargetId = 201, AbilityGameId = 2240, X = 4.5f, Y = 0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 7, TargetId = 201, AbilityGameId = 97, X = 0f, Y = 9.0f },
            new() { Timestamp = fightStart + 0, Type = "cast", SourceId = 8, TargetId = 201, AbilityGameId = 142, X = -9.5f, Y = 0f },

            new() { Timestamp = fightStart + 500, Type = "begincast", SourceId = 201, AbilityGameId = 41001u, AbilityName = "RoleSplitWave", Duration = 5_000L, X = 0f, Y = 0f },
            new() { Timestamp = fightStart + 5_500, Type = "cast", SourceId = 201, AbilityGameId = 41001u, AbilityName = "RoleSplitWave", X = 0f, Y = 0f },
        };

        var bundle = new FflogsCachedFightBundle
        {
            ReportCode = "ROLESPLIT01",
            FightId = 1,
            EncounterId = 9001,
            EncounterName = "RoleSplitBenchmark",
            TerritoryId = 9001u,
            StartTime = fightStart,
            EndTime = fightStart + 6_500L,
            Kill = true,
            Actors = actors,
            Events = events,
        };

        var augment = new ReplayAugmentDocument
        {
            TerritoryId = 9001u,
            ModuleKey = "role_split_demo",
            InitialEntities =
            [
                new ReplayAugmentEntitySpec { ActorId = 201, DataId = 0x9001u, Name = "ArenaBoss", Kind = "Boss", X = 0f, Z = 0f, HitboxRadius = 4.0f, IsTargetable = true, SpawnAtMs = 0L },
            ],
            HitRules =
            [
                new ReplayActionHitRule { ActionId = 41001u, Kind = ReplayHitRuleKind.SoakMandatoryGoal, OuterRadius = 1.9f, ActionName = "RoleSplitWave" },
            ],
        };

        return (JsonSerializer.Serialize(bundle), JsonSerializer.Serialize(augment));
    }

    // ─────────────────────────── 辅助测试模块：多视角与多攻略 Uptime 对比模块 ───────────────────────────

    private sealed class RoleSplitAndStrategyTestModule : EncounterModule
    {
        private readonly RoleSplitComponent _comp;

        public RoleSplitAndStrategyTestModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 20f))
        {
            _comp = new RoleSplitComponent(this);
            OnInitializeComponents();
        }

        protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
        {
            builder
                .AddPreset("uptime_melee", "UptimeMelee", preferClockwise: true)
                .AddPreset("safe_outer", "SafeOuter", preferClockwise: false);
        }

        protected override void OnInitializeComponents() => ActivateComponent(_comp);

        protected override EncounterStateMachine BuildStateMachine()
        {
            var b = new EncounterStateMachineBuilder();
            b.Phase("P1_Split", p => p.State(1u, "p1_split", durationSec: 0f).Terminal());
            return b.Build();
        }

        private sealed class RoleSplitComponent(EncounterModule module) : EncounterComponent(module)
        {
            public override bool KeepOnPhaseChange => true;

            public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
            {
                var isSafeOuter = string.Equals(Module.ActiveStrategy.ActivePresetId, "safe_outer", StringComparison.OrdinalIgnoreCase);
                var target = world.Player.PartyPosition switch
                {
                    PartyPosition.D1 => isSafeOuter ? new Vector2(0f, 12.5f) : new Vector2(0f, 4.5f),
                    PartyPosition.D2 => isSafeOuter ? new Vector2(12.5f, 0f) : new Vector2(4.5f, 0f),
                    PartyPosition.D3 => new Vector2(0f, 14.5f),
                    PartyPosition.D4 => new Vector2(-9.5f, 0f),
                    PartyPosition.MT => new Vector2(0f, -4.5f),
                    PartyPosition.ST => new Vector2(-4.5f, -4.5f),
                    PartyPosition.H1 => new Vector2(-6f, 5f),
                    _ => new Vector2(6f, 5f),
                };

                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = target,
                    RadiusYalms = 1.6f,
                    Weight = 15f,
                    StartSec = world.NowSec,
                    EndSec = world.NowSec + 5.0f,
                    DeadbandYalms = 0.2f,
                    IsMandatory = true,
                });
            }
        }
    }

    // ─────────────────────────── 辅助测试模块：队友阵亡自动补位验证模块 ───────────────────────────

    private sealed class DeadAllyFillInTestModule : EncounterModule
    {
        private readonly DeadAllyFillInComponent _comp;

        public DeadAllyFillInTestModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 20f))
        {
            _comp = new DeadAllyFillInComponent(this);
            OnInitializeComponents();
        }

        protected override void OnInitializeComponents() => ActivateComponent(_comp);

        protected override EncounterStateMachine BuildStateMachine()
        {
            var b = new EncounterStateMachineBuilder();
            b.Phase("P1_FillIn", p => p.State(1u, "p1_fillin", durationSec: 0f).Terminal());
            return b.Build();
        }

        private sealed class DeadAllyFillInComponent(EncounterModule module) : EncounterComponent(module)
        {
            private static readonly Vector2 StTowerXZ = new(-4.5f, -4.5f);
            private static readonly Vector2 D1DefaultXZ = new(0f, 4.5f);
            private static readonly Vector2 D1AltXZ = new(-4.5f, 4.5f);

            public override bool KeepOnPhaseChange => true;

            public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
            {
                var stDead = false;
                var d1SpotOccupiedByOther = false;
                for (var i = 0; i < world.Party.Length; i++)
                {
                    var member = world.Party[i];
                    if (member.EntityId == world.Player.EntityId)
                        continue;

                    if (member.PartyPosition == PartyPosition.ST && member.IsDead)
                        stDead = true;

                    if (!member.IsDead && Vector2.Distance(member.PosXZ, D1DefaultXZ) <= 1.5f)
                        d1SpotOccupiedByOther = true;
                }

                // 若 ST 阵亡则优先动态补位接管 ST 关键塔位；否则若原位被队友错占则避让至备选安全槽。
                var goalXZ = stDead ? StTowerXZ : (d1SpotOccupiedByOther ? D1AltXZ : D1DefaultXZ);

                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = goalXZ,
                    RadiusYalms = 1.6f,
                    Weight = 16f,
                    StartSec = world.NowSec,
                    EndSec = world.NowSec + 5.0f,
                    DeadbandYalms = 0.2f,
                    IsMandatory = true,
                });
            }
        }
    }

    // ─────────────────────────── 剧本包临时目录夹具 ───────────────────────────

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
            Assert.True(File.Exists(dllPath), $"TrustPack.Ultimates.dll not found at '{debugDll}' or '{releaseDll}'. Build TrustPack.Ultimates first.");

            var indexSrc = Path.Combine(repoRoot, "trust-packs", "pack-index.json");
            Assert.True(File.Exists(indexSrc), $"pack-index.json not found at '{indexSrc}'.");

            var tempDir = Path.Combine(Path.GetTempPath(), "ae4_fflogs_replay_" + Guid.NewGuid().ToString("N"));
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
