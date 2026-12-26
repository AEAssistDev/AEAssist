using AEAssist4.CombatReplay;
using AEAssist4.CombatReplay.Data;
using AEAssist4.CombatReplay.Engine;
using AEAssist4.CombatReplay.Waymarks;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using AEAssist4.Simulation;
using System.Numerics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.CombatReplay;

/// <summary>
/// TLS-027 回归测试：覆盖 <see cref="FflogsV2Client.ValidateReportCode"/> 报告码校验、
/// <see cref="RaidBuffCatalog.ExtractPartyRaidBuffs"/> 多目标键隔离，
/// 以及 <see cref="WaymarkSlotJson.ToFieldMarkerState"/> 非有限坐标防护。
/// （注：<c>DutyDataValidator</c> 所在的 <c>AEAssist4.DutyDataGen</c> 暂未由本测试工程引用，后续独立测试工程覆盖。）
/// </summary>
public sealed class CombatReplayAndToolsRegressionTests
{
    [Theory]
    [InlineData("abcXYZ012-34_56")]
    [InlineData("R")]
    public void ValidateReportCodeAcceptsSafeAsciiCodes(string code)
    {
        FflogsV2Client.ValidateReportCode(code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../escape")]
    [InlineData("bad/code")]
    [InlineData("bad\\code")]
    [InlineData("bad..code")]
    [InlineData("bad code")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ValidateReportCodeRejectsUnsafeOrOversizedCodes(string? code)
    {
        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode(code));
    }

    [Fact]
    public void RaidBuffCatalogTracksOpenWindowsPerTargetSeparately()
    {
        var timeline = new ReplayFightTimeline
        {
            FightKey = "raid-buff-multi-target",
            DurationMs = 30_000,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 1UL,
                    Kind = ReplayEntityKind.Player,
                    JobId = JobId.Scholar,
                    Role = JobRole.Healer,
                    PartyPosition = PartyPosition.H2,
                },
                new ReplayActorTrack
                {
                    ActorId = 10,
                    ObjectId = 10UL,
                    Kind = ReplayEntityKind.Boss,
                },
                new ReplayActorTrack
                {
                    ActorId = 11,
                    ObjectId = 11UL,
                    Kind = ReplayEntityKind.Boss,
                },
            ],
            Events =
            [
                // 同一学者对两个目标施加连环计（1221），仅移除目标 10 时不得提前关闭目标 11。
                new ReplayTimelineEvent
                {
                    Sequence = 1,
                    AtMs = 1_000,
                    Kind = ReplayTimelineEventKind.StatusApplied,
                    SourceActorId = 1,
                    TargetActorId = 10,
                    ActionId = 1221u,
                },
                new ReplayTimelineEvent
                {
                    Sequence = 2,
                    AtMs = 1_000,
                    Kind = ReplayTimelineEventKind.StatusApplied,
                    SourceActorId = 1,
                    TargetActorId = 11,
                    ActionId = 1221u,
                },
                new ReplayTimelineEvent
                {
                    Sequence = 3,
                    AtMs = 5_000,
                    Kind = ReplayTimelineEventKind.StatusRemoved,
                    SourceActorId = 1,
                    TargetActorId = 10,
                    ActionId = 1221u,
                },
            ],
        };

        var windows = RaidBuffCatalog.ExtractPartyRaidBuffs(timeline);
        Assert.NotEmpty(windows);
        // 目标 11 未被提前关闭，其默认 20s 窗口持续至 21_000ms。
        Assert.Contains(windows, static w => w.StatusId == 1221u && w.StartMs == 1_000L && w.EndMs == 21_000L);
    }

    [Theory]
    [InlineData(float.NaN, 0f, 0f)]
    [InlineData(0f, float.PositiveInfinity, 0f)]
    [InlineData(0f, 0f, float.NegativeInfinity)]
    public void WaymarkSlotJsonRejectsNonFiniteCoordinates(float x, float y, float z)
    {
        var slot = new WaymarkSlotJson { Id = 0, Active = true, X = x, Y = y, Z = z };
        var marker = slot.ToFieldMarkerState();
        Assert.False(marker.Active);
        Assert.Equal(0, marker.XMm);
        Assert.Equal(0, marker.YMm);
        Assert.Equal(0, marker.ZMm);
    }

    [Fact]
    public void WaymarkSlotJsonConvertsFiniteCoordinatesToMillimeters()
    {
        var slot = new WaymarkSlotJson { Id = 0, Active = true, X = 12.345f, Y = -1.5f, Z = 0.25f };
        var marker = slot.ToFieldMarkerState();
        Assert.True(marker.Active);
        Assert.Equal(12_345, marker.XMm);
        Assert.Equal(-1_500, marker.YMm);
        Assert.Equal(250, marker.ZMm);
    }

    [Theory]
    [InlineData("gl_fan060_1bf", 30f)]
    [InlineData("gl_fan090_1bf", 45f)]
    [InlineData("gl_fan120_1bf", 60f)]
    [InlineData("gl_fan270_0100af", 135f)]
    [InlineData("m0070_fan180_0h", 90f)]
    [InlineData("c0501_fan240af", 120f)]
    [InlineData("gl_fan030_0f", 15f)]
    [InlineData("gl_fan045_1bf", 22.5f)]
    [InlineData("m0611_fan_60x", 30f)]
    [InlineData("gl_fan020_0f", 10f)]
    public void TryParseConeHalfAngleFromOmenPathParsesRealPaths(string path, float expectedHalfDeg)
    {
        Assert.True(ReplayActionGeometryFactory.TryParseConeHalfAngleFromOmenPath(path, out var halfAngleRad));
        Assert.Equal(expectedHalfDeg * (MathF.PI / 180f), halfAngleRad, 4);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("gl_circle_1bf")]
    [InlineData("m0532om_fan01x")]
    [InlineData("gl_fan_o60h30m6p")]
    public void TryParseConeHalfAngleFromOmenPathRejectsInvalidPaths(string? path)
    {
        Assert.False(ReplayActionGeometryFactory.TryParseConeHalfAngleFromOmenPath(path, out _));
    }

    [Fact]
    public void ArenaCoordinateCalibratorKeepsUnknownScaled100xCoordinatesUnshifted()
    {
        var timeline = new ReplayFightTimeline
        {
            FightKey = "unknown-100x-native",
            TerritoryId = 99999u,
            DurationMs = 10_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 1UL,
                    Kind = ReplayEntityKind.Player,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, 25_000f, -15_000f, 0f),
                        new ReplayActorWaypoint(1_000, 25_500f, -14_500f, 0f),
                        new ReplayActorWaypoint(2_000, 24_500f, -15_500f, 0f),
                    ],
                },
            ],
        };

        var (calibrated, report) = ArenaCoordinateCalibrator.Calibrate(timeline, encounterKey: "unknown_custom");
        Assert.Equal(0.01f, report.CoordScale, 4);
        Assert.Equal(0f, report.OffsetX, 3);
        Assert.Equal(0f, report.OffsetZ, 3);
        Assert.Equal("scaled-100x-native", report.Source);
        Assert.Equal(250f, calibrated.Actors[0].Waypoints[0].X, 2);
        Assert.Equal(-150f, calibrated.Actors[0].Waypoints[0].Z, 2);
    }

    [Fact]
    public void ArenaCoordinateCalibratorResolvesKnownNonDefaultCenters()
    {
        Assert.True(ArenaCoordinateCalibrator.TryResolveKnownCenter("q1", 0u, out var q1ByKey));
        Assert.Equal(-600f, q1ByKey.X, 2);
        Assert.Equal(-300f, q1ByKey.Y, 2);

        Assert.True(ArenaCoordinateCalibrator.TryResolveKnownCenter(null, 1311u, out var q1ByTid));
        Assert.Equal(-600f, q1ByTid.X, 2);
        Assert.Equal(-300f, q1ByTid.Y, 2);

        Assert.True(ArenaCoordinateCalibrator.TryResolveKnownCenter(null, 733u, out var ucob));
        Assert.Equal(0f, ucob.X, 2);
        Assert.Equal(0f, ucob.Y, 2);

        Assert.False(ArenaCoordinateCalibrator.TryResolveKnownCenter("unknown_custom", 99999u, out _));
    }

    [Fact]
    public void SimulatedCombatWorldApplyNpcStatusPropagatesExtraParam()
    {
        var world = new SimulatedCombatWorld();
        const ulong bossObjId = 0x4000_0001UL;
        const uint statusId = 4160u;

        world.ApplyNpcStatus(bossObjId, statusId, bossObjId, durationMs: 10_000L, stacks: 1, extraParam: 42);
        Span<StatusSnapshot> buf = stackalloc StatusSnapshot[8];
        Assert.True(world.TryCopyStatuses(buf, out var count));
        Assert.Equal(1, count);
        Assert.Equal((ushort)42, buf[0].ExtraParam);

        world.ApplyNpcStatus(bossObjId, statusId, bossObjId, durationMs: 12_000L, stacks: 2, extraParam: 99);
        Assert.True(world.TryCopyStatuses(buf, out count));
        Assert.Equal(1, count);
        Assert.Equal((ushort)99, buf[0].ExtraParam);
        Assert.Equal((byte)2, buf[0].Stacks);
    }

    [Fact]
    public void ResolveLuminaSqpackPathFallsBackToLauncherConfig()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ae4_sqpack_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var fakeAppData = Path.Combine(tempRoot, "AppData");
            var fakeGameDir = Path.Combine(tempRoot, "Game");
            var fakeSqpack = Path.Combine(fakeGameDir, "game", "sqpack");
            var cnConfigDir = Path.Combine(fakeAppData, "XIVLauncherCN");
            Directory.CreateDirectory(fakeSqpack);
            Directory.CreateDirectory(cnConfigDir);

            var escapedGameDir = fakeGameDir.Replace("\\", "\\\\");
            File.WriteAllText(
                Path.Combine(cnConfigDir, "launcherConfigV3.json"),
                $"{{\"GamePath\":\"{escapedGameDir}\"}}");

            var resolved = ReplayActionGeometryFactory.ResolveLuminaSqpackPath(
                explicitSqpackPath: null,
                appDataDirectory: fakeAppData,
                ignoreEnvironmentVariables: true);
            Assert.Equal(Path.GetFullPath(fakeSqpack), resolved);

            var missing = ReplayActionGeometryFactory.ResolveLuminaSqpackPath(
                explicitSqpackPath: null,
                appDataDirectory: Path.Combine(tempRoot, "EmptyAppData"),
                ignoreEnvironmentVariables: true);
            Assert.Null(missing);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TriEngineReplayRunnerEmitsHazardsDespiteManyOutOfCombatHostileHelpers()
    {
        var dutiesDir = ReplayActionGeometryFactory.ResolveDutiesDirectory();
        Assert.False(string.IsNullOrWhiteSpace(dutiesDir));

        const uint fruTerritoryId = 1238u;
        const uint fruBossP1DataId = 0x459Bu;
        const uint aidBlackHalo = 40290u;

        var actors = new List<ReplayActorTrack>(80)
        {
            new()
            {
                ActorId = 1L,
                ObjectId = 0x1000_0001UL,
                Name = "Self",
                Kind = ReplayEntityKind.Player,
                JobId = JobId.Samurai,
                Role = JobRole.MeleeDps,
                PartyPosition = PartyPosition.D1,
                Waypoints = [new ReplayActorWaypoint(0L, 100f, 105f, MathF.PI, true)],
            },
            new()
            {
                ActorId = 100L,
                ObjectId = 0x4000_0001UL,
                DataId = fruBossP1DataId,
                Name = "Fatebreaker",
                Kind = ReplayEntityKind.Boss,
                InitialTargetable = true,
                HitboxRadiusYalms = 5.0f,
                Waypoints = [new ReplayActorWaypoint(0L, 100f, 100f, 0f, true)],
            },
        };

        // 注入 75 个非战斗敌方辅助克隆体，验证未溢出 CombatFramePublisher 默认 64 容量敌对列表。
        for (var i = 0; i < 75; i++)
        {
            actors.Add(new ReplayActorTrack
            {
                ActorId = 1000L + i,
                ObjectId = 0x4000_1000UL + (ulong)i,
                DataId = 0x459Cu,
                Name = $"Helper#{i}",
                Kind = ReplayEntityKind.Helper,
                InitialTargetable = false,
                Waypoints = [new ReplayActorWaypoint(0L, 100f, 100f, 0f, false)],
            });
        }

        var timeline = new ReplayFightTimeline
        {
            FightKey = "enemy-list-overflow-regression",
            TerritoryId = fruTerritoryId,
            ModuleKeyHint = "fru",
            DurationMs = 4_000L,
            Actors = actors,
            Events =
            [
                new ReplayTimelineEvent
                {
                    Sequence = 1,
                    AtMs = 200L,
                    Kind = ReplayTimelineEventKind.CastStarted,
                    SourceActorId = 100L,
                    TargetActorId = 1L,
                    SourceDataId = fruBossP1DataId,
                    ActionId = aidBlackHalo,
                    CastDurationMs = 3_000L,
                    X = 100f,
                    Z = 100f,
                    FacingRad = 0f,
                },
            ],
        };

        var tape = EncounterTapeBuilder.Build(timeline, encounterKey: "fru", strategyId: "game8", disableWaymarks: true);
        var runner = new TriEngineReplayRunner();
        var report = runner.Run(tape, new TriEngineReplayOptions
        {
            RequestedJobId = JobId.Samurai,
            EnableAcr = false,
            EnableTrust = true,
            EnableTimeline = false,
            DutiesDirectory = dutiesDir,
            ModuleKey = "fru",
            StepMs = 50L,
            MaxSimDurationMs = 3_500L,
            DisableWaymarks = true,
            CaptureFrameTrace = false,
        });

        Assert.Equal("fru", report.ModuleKey);
        Assert.True(report.Scorecard.HazardActiveFrameRatio > 0.0,
            $"Expected HazardActiveFrameRatio > 0 when 75 out-of-combat hostile helpers are present, got {report.Scorecard.HazardActiveFrameRatio}.");
    }

    [Fact]
    public void FflogsAnonymousReportCodesParseValidateAndSanitizeCachePath()
    {
        var fightRef = FflogsV2Client.ParseFightRef("a:4BXyfFwaPKkcAHQ2:5", FflogsRealm.Global);
        Assert.Equal("a:4BXyfFwaPKkcAHQ2", fightRef.ReportCode);
        Assert.Equal(5, fightRef.FightId);
        Assert.Equal(FflogsRealm.Global, fightRef.Realm);

        FflogsV2Client.ValidateReportCode("a:4BXyfFwaPKkcAHQ2");
        FflogsV2Client.ValidateReportCode("a:" + new string('x', 62));

        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode("a:"));
        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode("a:" + new string('x', 63)));
        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode("a:bad:code"));
        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode("a:../escape"));
        Assert.Throws<FormatException>(() => FflogsV2Client.ValidateReportCode("A:4BXyfFwaPKkcAHQ2"));

        var tempDir = Path.Combine(Path.GetTempPath(), "ae4_fflogs_cache_test");
        var cachePath = FflogsV2Client.BuildCachePath(tempDir, new FflogsFightRef("a:4BXyfFwaPKkcAHQ2", 5, FflogsRealm.Cn));
        var fileName = Path.GetFileName(cachePath);
        Assert.Equal("cn_a_4BXyfFwaPKkcAHQ2_5.fflogs.json", fileName);
        Assert.DoesNotContain(':', fileName);
    }

    [Fact]
    public void ArenaCoordinateCalibratorKeepsQ1Un5AndShiftedNativeFightsNativeWhileRecenteringTrueMismatch()
    {
        Assert.True(ArenaCoordinateCalibrator.TryResolveKnownCenter("un5", 0u, out var un5ByKey));
        Assert.Equal(Vector2.Zero, un5ByKey);
        Assert.True(ArenaCoordinateCalibrator.TryResolveKnownCenter(null, 1372u, out var un5ByTid));
        Assert.Equal(Vector2.Zero, un5ByTid);

        // q1 原生 (-600, -300) 且跨度 44.6y，不得误缩 100x 或平移。
        var q1 = new ReplayFightTimeline
        {
            FightKey = "q1-native",
            TerritoryId = 1311u,
            ModuleKeyHint = "q1",
            DurationMs = 60_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 1UL,
                    Kind = ReplayEntityKind.Player,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, -622.3f, -310f, 0f),
                        new ReplayActorWaypoint(10_000, -577.7f, -290f, 0f),
                        new ReplayActorWaypoint(20_000, -600f, -300f, 0f),
                    ],
                },
            ],
        };
        var (_, q1Report) = ArenaCoordinateCalibrator.Calibrate(q1, encounterKey: "q1");
        Assert.Equal(1.0f, q1Report.CoordScale, 4);
        Assert.Equal(0f, q1Report.OffsetX, 3);
        Assert.Equal(0f, q1Report.OffsetZ, 3);
        Assert.Equal("native", q1Report.Source);

        // un5 原生 (0, 0) 质心略偏（15y <= 25y）应保持原生。
        var un5 = new ReplayFightTimeline
        {
            FightKey = "un5-native",
            TerritoryId = 1372u,
            ModuleKeyHint = "un5",
            DurationMs = 60_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 1UL,
                    Kind = ReplayEntityKind.Player,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, 14f, 5f, 0f),
                        new ReplayActorWaypoint(10_000, 15f, 4f, 0f),
                    ],
                },
            ],
        };
        var (_, un5Report) = ArenaCoordinateCalibrator.Calibrate(un5, encounterKey: "un5");
        Assert.Equal(1.0f, un5Report.CoordScale, 4);
        Assert.Equal(0f, un5Report.OffsetX, 3);
        Assert.Equal(0f, un5Report.OffsetZ, 3);
        Assert.Equal("native", un5Report.Source);

        // m4s/m7s/ex74/ex71 场景：开场 60s 在 (100,100) 附近，后期转场拉偏全量质心 >40y，仍应保持原生不平移。
        foreach (var (key, tid) in new[] { ("m4s", 1232u), ("m7s", 1261u), ("ex74", 1308u), ("ex71", 1243u) })
        {
            var wps = new List<ReplayActorWaypoint>
            {
                new(0, 100f, 100f, 0f),
                new(15_000, 104f, 96f, 0f),
                new(30_000, 98f, 103f, 0f),
            };
            for (var i = 0; i < 12; i++)
                wps.Add(new ReplayActorWaypoint(90_000 + i * 5_000L, 100f, 165f, 0f));

            var multiArena = new ReplayFightTimeline
            {
                FightKey = $"{key}-native",
                TerritoryId = tid,
                ModuleKeyHint = key,
                DurationMs = 150_000L,
                Actors =
                [
                    new ReplayActorTrack { ActorId = 1, ObjectId = 1UL, Kind = ReplayEntityKind.Player, Waypoints = wps },
                ],
            };
            var (_, report) = ArenaCoordinateCalibrator.Calibrate(multiArena, encounterKey: key);
            Assert.Equal(1.0f, report.CoordScale, 4);
            Assert.Equal(0f, report.OffsetX, 3);
            Assert.Equal(0f, report.OffsetZ, 3);
            Assert.Equal("native", report.Source);
        }

        // 真实 (0,0) vs (100,100) 141y 偏差仍须执行平移。
        var mismatched = new ReplayFightTimeline
        {
            FightKey = "true-mismatch",
            TerritoryId = 1238u,
            ModuleKeyHint = "fru",
            DurationMs = 30_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 1UL,
                    Kind = ReplayEntityKind.Player,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, 1f, -1f, 0f),
                        new ReplayActorWaypoint(10_000, -1f, 1f, 0f),
                        new ReplayActorWaypoint(20_000, 0f, 0f, 0f),
                    ],
                },
            ],
        };
        var (_, mismatchReport) = ArenaCoordinateCalibrator.Calibrate(mismatched, encounterKey: "fru");
        Assert.Equal(1.0f, mismatchReport.CoordScale, 4);
        Assert.InRange(mismatchReport.OffsetX, 98f, 102f);
        Assert.InRange(mismatchReport.OffsetZ, 98f, 102f);
        Assert.Equal("recentered-centroid", mismatchReport.Source);
    }

    [Fact]
    public void TriEngineReplayRunnerSkipsSelfOwnedDynamicAndMatchesGroundTruthRuleIdFallback()
    {
        var selfCircle = HazardPrimitive.CreateCircle(
            new Vector2(100f, 100f),
            radiusYalms: 6f,
            startSec: 1f,
            endSec: 5f,
            certainty: HazardCertainty.SelfOwnedDynamic,
            id: 45675u);
        Assert.True(TriEngineReplayRunner.IsHazardSkippedInEvaluation(in selfCircle, ruleId: 45675u));

        var hostileCircle = HazardPrimitive.CreateCircle(
            new Vector2(100f, 100f),
            radiusYalms: 6f,
            startSec: 1f,
            endSec: 5f,
            certainty: HazardCertainty.DeterministicStatic,
            id: 45675u);
        Assert.False(TriEngineReplayRunner.IsHazardSkippedInEvaluation(in hostileCircle, ruleId: 45675u));

        Assert.True(TriEngineReplayRunner.IsGroundTruthModeledByHazard(hazardActionId: 40290u, hazardRuleId: 1u, actionId: 40290u));
        Assert.True(TriEngineReplayRunner.IsGroundTruthModeledByHazard(hazardActionId: 0u, hazardRuleId: 40290u, actionId: 40290u));
        Assert.False(TriEngineReplayRunner.IsGroundTruthModeledByHazard(hazardActionId: 0u, hazardRuleId: 12345u, actionId: 40290u));
        Assert.False(TriEngineReplayRunner.IsGroundTruthModeledByHazard(hazardActionId: 99999u, hazardRuleId: 40290u, actionId: 40290u));
    }

    [Fact]
    public void TriEngineReplayRunnerHidesDormantHelpersOutsideActivityWindow()
    {
        long[] activity = [20_000L, 120_000L];
        Assert.Equal(0x800, TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, false, activity, 10_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, false, activity, 18_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, false, activity, 32_000L));
        Assert.Equal(0x800, TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, false, activity, 60_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, false, activity, 125_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, true, false, activity, 60_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Helper, false, true, activity, 60_000L));
        Assert.Null(TriEngineReplayRunner.ResolveHelperRenderFlags(ReplayEntityKind.Boss, false, false, activity, 60_000L));
    }

    [Fact]
    public void TriEngineReplayRunnerDeduplicatesSimultaneousMultiTargetActionEffects()
    {
        const uint fruTerritoryId = 1238u;
        const uint fruBossP1DataId = 0x459Bu;
        const uint aidBlackHalo = 40290u;

        var timeline = new ReplayFightTimeline
        {
            FightKey = "multi-target-dedup-regression",
            TerritoryId = fruTerritoryId,
            ModuleKeyHint = "fru",
            DurationMs = 5_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1L,
                    ObjectId = 0x1000_0001UL,
                    Name = "Self",
                    Kind = ReplayEntityKind.Player,
                    JobId = JobId.Samurai,
                    Role = JobRole.MeleeDps,
                    PartyPosition = PartyPosition.D1,
                    Waypoints = [new ReplayActorWaypoint(0L, 100f, 105f, MathF.PI, true)],
                },
                new ReplayActorTrack
                {
                    ActorId = 100L,
                    ObjectId = 0x4000_0001UL,
                    DataId = fruBossP1DataId,
                    Name = "Fatebreaker",
                    Kind = ReplayEntityKind.Boss,
                    InitialTargetable = true,
                    HitboxRadiusYalms = 5.0f,
                    Waypoints = [new ReplayActorWaypoint(0L, 100f, 100f, 0f, true)],
                },
            ],
            Events =
            [
                new ReplayTimelineEvent
                {
                    Sequence = 1,
                    AtMs = 200L,
                    Kind = ReplayTimelineEventKind.CastStarted,
                    SourceActorId = 100L,
                    TargetActorId = 1L,
                    SourceDataId = fruBossP1DataId,
                    ActionId = aidBlackHalo,
                    CastDurationMs = 2_000L,
                    X = 100f,
                    Z = 100f,
                    FacingRad = 0f,
                },
                // 同一 200ms 窗口内 4 个目标的同时结算只应评估 1 次。
                new ReplayTimelineEvent { Sequence = 2, AtMs = 2_200L, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 100L, TargetActorId = 1L, SourceDataId = fruBossP1DataId, ActionId = aidBlackHalo, X = 100f, Z = 100f, FacingRad = 0f },
                new ReplayTimelineEvent { Sequence = 3, AtMs = 2_200L, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 100L, TargetActorId = 2L, SourceDataId = fruBossP1DataId, ActionId = aidBlackHalo, X = 100f, Z = 100f, FacingRad = 0f },
                new ReplayTimelineEvent { Sequence = 4, AtMs = 2_250L, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 100L, TargetActorId = 3L, SourceDataId = fruBossP1DataId, ActionId = aidBlackHalo, X = 100f, Z = 100f, FacingRad = 0f },
                new ReplayTimelineEvent { Sequence = 5, AtMs = 2_250L, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 100L, TargetActorId = 4L, SourceDataId = fruBossP1DataId, ActionId = aidBlackHalo, X = 100f, Z = 100f, FacingRad = 0f },
            ],
        };

        var tape = EncounterTapeBuilder.Build(timeline, encounterKey: "fru", strategyId: "game8", disableWaymarks: true);
        var runner = new TriEngineReplayRunner();
        var report = runner.Run(tape, new TriEngineReplayOptions
        {
            RequestedJobId = JobId.Samurai,
            EnableAcr = false,
            EnableTrust = true,
            EnableTimeline = false,
            DutiesDirectory = ReplayActionGeometryFactory.ResolveDutiesDirectory(),
            ModuleKey = "fru",
            StepMs = 50L,
            MaxSimDurationMs = 3_000L,
            DisableWaymarks = true,
            CaptureFrameTrace = false,
        });

        var blackHaloHits = report.HitEvents.Count(h => h.ActionId == aidBlackHalo);
        Assert.True(blackHaloHits <= 1, $"Expected simultaneous multi-target ActionEffects to be deduplicated to <= 1 evaluation, got {blackHaloHits}.");
    }
}
