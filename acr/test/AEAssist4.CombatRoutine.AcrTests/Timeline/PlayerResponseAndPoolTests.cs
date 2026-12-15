using System.Net;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;
using AEAssist4.Timeline.Validator.Validation;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// Wave 2C 回归测试：覆盖 <see cref="DefensiveActionCatalog"/>、v2 缓存校验与在线重采样、
/// 4 信号玩家响应机制蒸馏（防击退/换坦/团减/单减/多段聚合/忽视防击退）、
/// 无序阶段池 <c>pool</c> 合成与回放、以及新触发器种类与 <c>ExpectedDurationMs</c> 序列化/校验。
/// </summary>
public sealed class PlayerResponseAndPoolTests
{
    private static readonly IReadOnlyList<FflogsEncounterActor> StandardActors =
    [
        new(1, 0, "MainTank", "Player", "Warrior"),
        new(2, 0, "OffTank", "Player", "Paladin"),
        new(3, 0, "HealerOne", "Player", "WhiteMage"),
        new(4, 0, "DpsOne", "Player", "Bard"),
        new(5, 0, "DpsTwo", "Player", "Machinist"),
        new(99, 12345, "Boss", "NPC", "Boss"),
    ];

    [Fact]
    public void DefensiveActionCatalogSeparatesAntiKnockbackAndExcludesOffensiveSkills()
    {
        var antiKbIds = DefensiveActionCatalog.All
            .Where(static a => a.Category == DefensiveActionCategory.AntiKnockback)
            .Select(static a => a.ActionId)
            .OrderBy(static id => id)
            .ToArray();
        Assert.Equal([7548u, 7559u], antiKbIds);

        // 绝不收录 7389（原初的解放）或常规输出技能
        Assert.False(DefensiveActionCatalog.Contains(7389));
        Assert.False(DefensiveActionCatalog.Contains(31));

        Assert.True(DefensiveActionCatalog.TryGet(7533, out var provoke));
        Assert.Equal(DefensiveActionCategory.TankSwap, provoke.Category);
        Assert.True(DefensiveActionCatalog.TryGet(7537, out var shirk));
        Assert.Equal(DefensiveActionCategory.TankSwap, shirk.Category);

        Assert.True(DefensiveActionCatalog.TryGet(28, out var ironWill));
        Assert.Equal(DefensiveActionCategory.TankStance, ironWill.Category);

        Assert.True(DefensiveActionCatalog.TryGet(7535, out var reprisal));
        Assert.Equal(DefensiveActionCategory.PartyMitigation, reprisal.Category);
        Assert.Equal(15_000, reprisal.DurationMs);

        Assert.True(DefensiveActionCatalog.TryGet(7531, out var rampart));
        Assert.Equal(DefensiveActionCategory.TankPersonalMitigation, rampart.Category);
        Assert.Equal(20_000, rampart.DurationMs);
    }

    [Fact]
    public async Task SamplerRejectsLegacyV0CacheOfflineAndResamplesToV2WithDefensiveStream()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ae-v2-resample-" + Guid.NewGuid().ToString("N"));
        var cacheDir = Path.Combine(tempRoot, "cache");
        var cfgPath = Path.Combine(tempRoot, "cli-missing-creds.json");
        Directory.CreateDirectory(cacheDir);
        var prevId = Environment.GetEnvironmentVariable("FFLOGS_CLIENT_ID");
        var prevSecret = Environment.GetEnvironmentVariable("FFLOGS_CLIENT_SECRET");

        try
        {
            Environment.SetEnvironmentVariable("FFLOGS_CLIENT_ID", null);
            Environment.SetEnvironmentVariable("FFLOGS_CLIENT_SECRET", null);
            File.WriteAllText(cfgPath, "{}");

            // 写入旧版 schema v0 缓存
            var legacyBundle = new FflogsCachedFightBundle
            {
                CacheSchemaVersion = 0,
                ReportCode = "LEGACY1",
                FightId = 4,
                EncounterId = 1042,
                StartTime = 1_000,
                EndTime = 61_000,
                Actors = StandardActors,
                Events = [],
            };
            File.WriteAllText(Path.Combine(cacheDir, "LEGACY1_4.json"), JsonSerializer.Serialize(legacyBundle));

            var offlineSampler = new FflogsEncounterSampler();
            var err = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                offlineSampler.SampleAsync(
                    new FflogsEncounterSampleRequest
                    {
                        CacheDir = cacheDir,
                        ExplicitReports = [new ReportFightRef("LEGACY1", 4)],
                        CliConfigPath = cfgPath,
                    },
                    TestContext.Current.CancellationToken));
            Assert.Contains("resample", err.Message, StringComparison.OrdinalIgnoreCase);

            // 也验证仅传 --cache-dir 时同样拒绝 v0 缓存
            var cacheOnlyErr = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                offlineSampler.SampleAsync(
                    new FflogsEncounterSampleRequest
                    {
                        CacheDir = cacheDir,
                        CliConfigPath = cfgPath,
                    },
                    TestContext.Current.CancellationToken));
            Assert.Contains("resample", cacheOnlyErr.Message, StringComparison.OrdinalIgnoreCase);

            // 提供在线凭据与模拟 GraphQL 响应：自动抓取第 3 条 Friendlies/Casts 流并过滤为 DefensiveActionCatalog，覆盖写出 v2 缓存
            var queriedStreams = new List<string>();
            using var handler = new StubHttpHandler(async (req, ct) =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("/oauth/token", StringComparison.Ordinal))
                    return JsonResponse("""{ "access_token": "tok-v2", "expires_in": 3600 }""");

                var body = await req.Content!.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (body.Contains("ReportMeta", StringComparison.Ordinal))
                {
                    return JsonResponse("""
                        {
                          "data": {
                            "reportData": {
                              "report": {
                                "zone": { "id": 62 },
                                "fights": [
                                  { "id": 4, "encounterID": 1042, "name": "Synthetic v2", "startTime": 1000, "endTime": 31000, "kill": true }
                                ],
                                "masterData": {
                                  "actors": [
                                    { "id": 1, "gameID": 0, "name": "MainTank", "type": "Player", "subType": "Warrior" },
                                    { "id": 99, "gameID": 12345, "name": "Boss", "type": "NPC", "subType": "Boss" }
                                  ]
                                }
                              }
                            }
                          }
                        }
                        """);
                }

                if (body.Contains("dataType: Casts", StringComparison.Ordinal))
                {
                    queriedStreams.Add("Friendlies/Casts");
                    return JsonResponse("""
                        {
                          "data": {
                            "reportData": {
                              "report": {
                                "events": {
                                  "data": [
                                    { "timestamp": 11000, "type": "cast", "sourceID": 1, "abilityGameID": 7548 },
                                    { "timestamp": 11500, "type": "cast", "sourceID": 1, "abilityGameID": 7389 },
                                    { "timestamp": 12000, "type": "cast", "sourceID": 1, "abilityGameID": 31 }
                                  ],
                                  "nextPageTimestamp": null
                                }
                              }
                            }
                          }
                        }
                        """);
                }

                queriedStreams.Add("Other");
                return JsonResponse("""
                    { "data": { "reportData": { "report": { "events": { "data": [], "nextPageTimestamp": null } } } } }
                    """);
            });

            var onlineSampler = new FflogsEncounterSampler(handler);
            var resampled = await onlineSampler.SampleAsync(
                new FflogsEncounterSampleRequest
                {
                    CacheDir = cacheDir,
                    ClientId = "cid",
                    ClientSecret = "csec",
                    CliConfigPath = cfgPath,
                },
                TestContext.Current.CancellationToken);

            var bundle = Assert.Single(resampled);
            Assert.Equal(FflogsCachedFightBundle.CurrentCacheSchemaVersion, bundle.CacheSchemaVersion);
            Assert.Contains("Friendlies/Casts", queriedStreams);
            var retainedCast = Assert.Single(bundle.Events);
            Assert.Equal(7548u, retainedCast.ResolvedAbilityId);

            // 磁盘缓存已被覆盖升级为 v2，之后离线也可零网络读取
            var reloaded = await offlineSampler.SampleAsync(
                new FflogsEncounterSampleRequest { CacheDir = cacheDir, CliConfigPath = cfgPath },
                TestContext.Current.CancellationToken);
            Assert.Equal(2, Assert.Single(reloaded).CacheSchemaVersion);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FFLOGS_CLIENT_ID", prevId);
            Environment.SetEnvironmentVariable("FFLOGS_CLIENT_SECRET", prevSecret);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void FourSignalDistillationFiltersNoiseAggregatesMultiHitAndDistinguishesRealVsIgnoredKnockback()
    {
        const long start = 1_000_000;
        var luminaDir = Path.Combine(Path.GetTempPath(), "ae-lumina-4sig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(luminaDir);

        try
        {
            var luminaPath = Path.Combine(luminaDir, "lumina.json");
            File.WriteAllText(luminaPath, """
                {
                  "actions": {
                    "11111": { "name": "Upheaval", "castMs": 3000, "damageType": "Physical", "isKnockback": true },
                    "11112": { "name": "Landslide Push", "castMs": 3000, "damageType": "Magical", "isKnockback": true }
                  }
                }
                """);
            var lumina = LuminaLookupAdapter.LoadFromJsonFile(luminaPath);

            FflogsCachedFightBundle BuildFight(string code, int id, bool includeStanceAloneOnNoise)
            {
                var ev = new List<FflogsEncounterEvent>
                {
                    // 0. 噪声读条（无玩家承伤、无防御响应）-> 应当被蒸馏过滤，但保留给阶段锚点/同步点
                    new() { Timestamp = start + 5_000, Type = "begincast", SourceId = 99, AbilityGameId = 90001, AbilityName = "Visual Pose" },
                    new() { Timestamp = start + 8_000, Type = "cast", SourceId = 99, AbilityGameId = 90001, AbilityName = "Visual Pose" },

                    // 1. 忽视防击退的击退元数据技能（泰坦 Upheaval 11111）：无人交 7548/7559，但有团减 7535 -> 不得归为 Knockback，归类为 Raidwide
                    new() { Timestamp = start + 15_000, Type = "begincast", SourceId = 99, AbilityGameId = 11111, AbilityName = "Upheaval", Knockback = true },
                    new() { Timestamp = start + 18_000, Type = "cast", SourceId = 99, AbilityGameId = 11111, AbilityName = "Upheaval", Knockback = true },
                    new() { Timestamp = start + 16_500, Type = "cast", SourceId = 1, AbilityGameId = 7535 },
                    new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11111, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                    new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 2, AbilityGameId = 11111, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                    new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 3, AbilityGameId = 11111, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                    new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 4, AbilityGameId = 11111, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },

                    // 2. 有效防击退机制（11112）：玩家提前 2s 交 7548 Arm's Length -> 强制 Knockback + "knockback-immune-valid"
                    new() { Timestamp = start + 30_000, Type = "begincast", SourceId = 99, AbilityGameId = 11112, AbilityName = "Landslide Push", Knockback = true },
                    new() { Timestamp = start + 33_000, Type = "cast", SourceId = 99, AbilityGameId = 11112, AbilityName = "Landslide Push", Knockback = true },
                    new() { Timestamp = start + 31_000, Type = "cast", SourceId = 4, AbilityGameId = 7548 },
                    new() { Timestamp = start + 33_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11112, UnmitigatedAmount = 10_000, TargetMaxHitPoints = 100_000 },

                    // 3. 换坦死刑（90002）：Provoke(7533) + Shirk(7537) + 命中坦克 -> TankBuster + "tank-swap"
                    new() { Timestamp = start + 45_000, Type = "begincast", SourceId = 99, AbilityGameId = 90002, AbilityName = "Wicked Wheel" },
                    new() { Timestamp = start + 48_000, Type = "cast", SourceId = 99, AbilityGameId = 90002, AbilityName = "Wicked Wheel" },
                    new() { Timestamp = start + 47_000, Type = "cast", SourceId = 2, AbilityGameId = 7533 },
                    new() { Timestamp = start + 49_000, Type = "cast", SourceId = 1, AbilityGameId = 7537 },
                    new() { Timestamp = start + 48_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 90002, UnmitigatedAmount = 65_000, TargetMaxHitPoints = 100_000 },

                    // 4. 仅开盾姿的普通顺劈（90003，无 Provoke/Shirk 且低伤害无减伤）-> 盾姿不得独立触发换坦，整条应被过滤
                    new() { Timestamp = start + 58_000, Type = "begincast", SourceId = 99, AbilityGameId = 90003, AbilityName = "Soft Cleave" },
                    new() { Timestamp = start + 60_000, Type = "cast", SourceId = 99, AbilityGameId = 90003, AbilityName = "Soft Cleave" },
                    new() { Timestamp = start + 60_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 90003, UnmitigatedAmount = 10_000, TargetMaxHitPoints = 100_000 },

                    // 5. 多段无读条团伤（Tumult 11288，8 段间隔 900ms + 团减 188）-> 折叠为 1 条 MultiHit + "hits:8"
                    new() { Timestamp = start + 70_000, Type = "cast", SourceId = 3, AbilityGameId = 188 },

                    // 6. 连续坦克喷吐（Incinerate 11094，3 段间隔 1200ms + Rampart 7531）-> 折叠为 1 条 TankBuster + "hits:3"
                    new() { Timestamp = start + 88_000, Type = "cast", SourceId = 1, AbilityGameId = 7531 },

                    // 7. 保留的非减伤指定技能（90004）-> 通过 KeepActions 保留
                    new() { Timestamp = start + 100_000, Type = "begincast", SourceId = 99, AbilityGameId = 90004, AbilityName = "Keep Transition" },
                    new() { Timestamp = start + 103_000, Type = "cast", SourceId = 99, AbilityGameId = 90004, AbilityName = "Keep Transition" },
                };

                if (includeStanceAloneOnNoise)
                    ev.Add(new FflogsEncounterEvent { Timestamp = start + 61_000, Type = "cast", SourceId = 2, AbilityGameId = 28 });

                for (var h = 0; h < 8; h++)
                {
                    var ts = start + 71_000 + h * 900L;
                    ev.Add(new() { Timestamp = ts, Type = "cast", SourceId = 99, AbilityGameId = 11288, AbilityName = "Tumult" });
                    for (long p = 1; p <= 4; p++)
                    {
                        ev.Add(new() { Timestamp = ts + 20, Type = "damage", SourceId = 99, TargetId = p, AbilityGameId = 11288, UnmitigatedAmount = 12_000, TargetMaxHitPoints = 100_000 });
                    }
                }

                for (var h = 0; h < 3; h++)
                {
                    var ts = start + 90_000 + h * 1_200L;
                    ev.Add(new() { Timestamp = ts, Type = "cast", SourceId = 99, AbilityGameId = 11094, AbilityName = "Incinerate" });
                    ev.Add(new() { Timestamp = ts + 20, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11094, UnmitigatedAmount = 32_000, TargetMaxHitPoints = 100_000 });
                }

                return new FflogsCachedFightBundle
                {
                    CacheSchemaVersion = FflogsCachedFightBundle.CurrentCacheSchemaVersion,
                    ReportCode = code,
                    FightId = id,
                    EncounterId = 777,
                    StartTime = start,
                    EndTime = start + 120_000,
                    Actors = StandardActors,
                    Events = ev,
                };
            }

            var bundles = new[] { BuildFight("F1", 1, true), BuildFight("F2", 2, true) };
            var analysis = MultiLogPhaseAnalyzer.BuildAnalysis(bundles, lumina, new EncounterAnalysisOptions
            {
                EncounterId = "uwu-4sig",
            });

            Assert.True(analysis.HasPlayerResponseTelemetry);
            var tumultAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11288);
            Assert.Equal(1.0, tumultAnalysis.PlayerHitPresenceRate);
            Assert.Equal(1.0, tumultAnalysis.PartyMitigationRate);
            Assert.Equal(4.0, tumultAnalysis.MedianPlayerHitCount);

            var kbAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11112);
            Assert.Equal(1.0, kbAnalysis.AntiKnockbackRate);

            var ignoredKbAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11111);
            Assert.Equal(0.0, ignoredKbAnalysis.AntiKnockbackRate);

            var stanceNoiseAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 90003);
            Assert.Equal(0.0, stanceNoiseAnalysis.TankSwapRate);

            var spec = new EncounterPhaseSpecDocument(1, "uwu-4sig", [
                new EncounterPhaseSpecPhase("p1", "P1", KeepActions: [90004u]),
            ]);

            var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec);
            var p1 = Assert.Single(composed.Schedule.PhaseGraph!.Phases);

            // 90001 噪声与 90003 仅开盾姿均被过滤，但 90001 仍出现在同步点里
            Assert.DoesNotContain(p1.Events, e => e.ActionId == 90001);
            Assert.DoesNotContain(p1.Events, e => e.ActionId == 90003);
            Assert.Contains(p1.SyncPoints, sp => sp.Trigger.ActionId == 90001);

            // 11111 忽视防击退 -> Raidwide，而非 Knockback
            var upheaval = Assert.Single(p1.Events, e => e.ActionId == 11111);
            Assert.Equal(TimelineEncounterEventKind.Raidwide, upheaval.Kind);
            Assert.Equal("p1_11111_1", upheaval.Id);

            // 11112 有效防击退 -> Knockback + tag
            var push = Assert.Single(p1.Events, e => e.ActionId == 11112);
            Assert.Equal(TimelineEncounterEventKind.Knockback, push.Kind);
            Assert.True(push.Severity >= TimelineEventSeverity.Medium);
            Assert.Contains("knockback-immune-valid", push.Tags);

            // 90002 换坦死刑 -> TankBuster + "tank-swap"
            var swap = Assert.Single(p1.Events, e => e.ActionId == 90002);
            Assert.Equal(TimelineEncounterEventKind.TankBuster, swap.Kind);
            Assert.True(swap.Severity >= TimelineEventSeverity.High);
            Assert.Contains("tank-swap", swap.Tags);

            // 11288 Tumult 8 段折叠为 MultiHit + "hits:8"
            var tumult = Assert.Single(p1.Events, e => e.ActionId == 11288);
            Assert.Equal(TimelineEncounterEventKind.MultiHit, tumult.Kind);
            Assert.Contains("hits:8", tumult.Tags);

            // 11094 Incinerate 3 段折叠为 TankBuster + "hits:3"
            var incinerate = Assert.Single(p1.Events, e => e.ActionId == 11094);
            Assert.Equal(TimelineEncounterEventKind.TankBuster, incinerate.Kind);
            Assert.Contains("hits:3", incinerate.Tags);

            // 90004 KeepActions 保留
            Assert.Contains(p1.Events, e => e.ActionId == 90004);
        }
        finally
        {
            if (Directory.Exists(luminaDir))
                Directory.Delete(luminaDir, recursive: true);
        }
    }

    [Fact]
    public void UnorderedPoolComposeAndReplayAlignsSwappedPhasesAndProjectsEffectsAndStatuses()
    {
        const long start = 1_000_000;

        FflogsCachedFightBundle BuildRouletteFight(string code, int fightId, bool aFirst)
        {
            var tFirst = 20_000L;
            var tSecond = 50_000L;
            var tA = aFirst ? tFirst : tSecond;
            var tB = aFirst ? tSecond : tFirst;

            var events = new List<FflogsEncounterEvent>
            {
                // Intro
                new() { Timestamp = start + 5_000, Type = "begincast", SourceId = 99, AbilityGameId = 50001, AbilityName = "Opener" },
                new() { Timestamp = start + 8_000, Type = "cast", SourceId = 99, AbilityGameId = 50001 },

                // Pool A (start 50101, internal mechanic 50102 at +10s)
                new() { Timestamp = start + tA, Type = "begincast", SourceId = 99, AbilityGameId = 50101, AbilityName = "Pool A Start" },
                new() { Timestamp = start + tA + 3_000, Type = "cast", SourceId = 99, AbilityGameId = 50101 },
                new() { Timestamp = start + tA + 10_000, Type = "begincast", SourceId = 99, AbilityGameId = 50102, AbilityName = "Pool A Mechanic" },
                new() { Timestamp = start + tA + 13_000, Type = "cast", SourceId = 99, AbilityGameId = 50102 },

                // Pool B (start 50201, internal mechanic 50202 at +12s, status buff 8888)
                new() { Timestamp = start + tB, Type = "begincast", SourceId = 99, AbilityGameId = 50201, AbilityName = "Pool B Start" },
                new() { Timestamp = start + tB + 3_000, Type = "cast", SourceId = 99, AbilityGameId = 50201 },
                new() { Timestamp = start + tB + 5_000, Type = "applybuff", SourceId = 99, TargetId = 99, AbilityGameId = 8888 },
                new() { Timestamp = start + tB + 12_000, Type = "begincast", SourceId = 99, AbilityGameId = 50202, AbilityName = "Pool B Mechanic" },
                new() { Timestamp = start + tB + 15_000, Type = "cast", SourceId = 99, AbilityGameId = 50202 },

                // Converge (action-effect anchor via cast 50900 at 85s)
                new() { Timestamp = start + 82_000, Type = "begincast", SourceId = 99, AbilityGameId = 50900, AbilityName = "Converge" },
                new() { Timestamp = start + 85_000, Type = "cast", SourceId = 99, AbilityGameId = 50900, AbilityName = "Converge" },
                new() { Timestamp = start + 95_000, Type = "begincast", SourceId = 99, AbilityGameId = 50901, AbilityName = "Final Buster" },
                new() { Timestamp = start + 98_000, Type = "cast", SourceId = 99, AbilityGameId = 50901 },
            };

            return new FflogsCachedFightBundle
            {
                ReportCode = code,
                FightId = fightId,
                EncounterId = 888,
                StartTime = start,
                EndTime = start + 110_000,
                Actors = StandardActors,
                Events = events,
            };
        }

        var fightAB = BuildRouletteFight("AB", 1, aFirst: true);
        var fightBA = BuildRouletteFight("BA", 2, aFirst: false);
        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis([fightAB, fightBA], LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "roulette-pool",
        });

        var spec = new EncounterPhaseSpecDocument(1, "roulette-pool", [
            new EncounterPhaseSpecPhase("p0", "Intro", Transitions: [
                new EncounterPhaseTransitionSpec("pa", new EncounterTriggerSpec("ability-cast", ActionId: 50101)),
                new EncounterPhaseTransitionSpec("pb", new EncounterTriggerSpec("ability-cast", ActionId: 50201)),
            ]),
            new EncounterPhaseSpecPhase("pa", "Pool A",
                Start: new EncounterPhaseAnchor(ActionId: 50101, Occurrence: 1),
                Pool: "roulette",
                Transitions: [
                    new EncounterPhaseTransitionSpec("pb", new EncounterTriggerSpec("ability-cast", ActionId: 50201)),
                    new EncounterPhaseTransitionSpec("pc", new EncounterTriggerSpec("action-effect", ActionId: 50900)),
                ]),
            new EncounterPhaseSpecPhase("pb", "Pool B",
                Start: new EncounterPhaseAnchor(ActionId: 50201, Occurrence: 1),
                Pool: "roulette",
                Transitions: [
                    new EncounterPhaseTransitionSpec("pa", new EncounterTriggerSpec("ability-cast", ActionId: 50101)),
                    new EncounterPhaseTransitionSpec("pc", new EncounterTriggerSpec("action-effect", ActionId: 50900)),
                ]),
            new EncounterPhaseSpecPhase("pc", "Converge",
                Start: new EncounterPhaseAnchor(ActionId: 50900, Occurrence: 1, EventKind: "effect"),
                Transitions: []),
        ]);

        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec);
        var json = MultiLogPhaseAnalyzer.SerializeEncounterJson(composed);
        TimelineDocumentValidator.Validate(json, "roulette-pool.encounter.json", requireAcrId: false);

        var phases = composed.Schedule.PhaseGraph!.Phases;
        Assert.Equal(4, phases.Count);

        var pa = phases[1];
        var pb = phases[2];
        var pc = phases[3];

        // 无论日志是 A->B 还是 B->A，pa 都只含 50101/50102 且相对偏移精确为 0s / 10s
        Assert.Contains(pa.Events, e => e.ActionId == 50102 && e.OffsetMs == 10_000);
        Assert.DoesNotContain(pa.Events, e => e.ActionId == 50202);
        Assert.Equal(32_500L, pa.ExpectedDurationMs); // (30s in AB + 35s in BA) / 2

        Assert.Contains(pb.Events, e => e.ActionId == 50202 && e.OffsetMs == 12_000);
        Assert.DoesNotContain(pb.Events, e => e.ActionId == 50102);
        Assert.Equal(32_500L, pb.ExpectedDurationMs);

        // pc 以 effect(50900) @85s 为锚，所以 50901(@95s) 偏移为 10s
        Assert.Contains(pc.Events, e => e.ActionId == 50901 && e.OffsetMs == 10_000);
        Assert.Equal(25_000L, pc.ExpectedDurationMs);

        // 回放验证：同一份 ReplayOracle（含 Pool 与 Effect 边界）对 AB 和 BA 均能精确通过
        var oracle = new ReplayOracle(
            888,
            ["AB_1", "BA_2"],
            new() { [12345] = 12345 },
            [
                new ReplayBoundary("p0"),
                new ReplayBoundary("pa", Cast: 50101, Pool: "roulette"),
                new ReplayBoundary("pb", Cast: 50201, Pool: "roulette"),
                new ReplayBoundary("pc", Effect: 50900),
            ]);

        var resAB = EncounterReplay.Replay(composed.Schedule.PhaseGraph!, oracle, fightAB);
        var resBA = EncounterReplay.Replay(composed.Schedule.PhaseGraph!, oracle, fightBA);

        Assert.True(resAB.Passed);
        Assert.Equal(["p0", "pa", "pb", "pc"], resAB.Actual.Select(static v => v.Phase));

        Assert.True(resBA.Passed);
        Assert.Equal(["p0", "pb", "pa", "pc"], resBA.Actual.Select(static v => v.Phase));
    }

    [Fact]
    public void SerializationAndL2HandleNewTriggerKindsAndPacketOnlyFallbackWarning()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ae-l2-trig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            var p1 = new TimelinePhase(
                "p1",
                "Phase 1",
                null,
                [],
                [],
                [
                    new TimelinePhaseTransition("p2", TimelinePhaseTrigger.Headmarker(0x0017)),
                    new TimelinePhaseTransition("p3", TimelinePhaseTrigger.Any([
                        TimelinePhaseTrigger.MapEffect(1, 0x00020001),
                        TimelinePhaseTrigger.AbilityCast(9991, stage: TimelineCastStage.Finish),
                    ])),
                    new TimelinePhaseTransition("p4", TimelinePhaseTrigger.VoiceLine(yellId: 1234)),
                ],
                [])
            {
                ExpectedDurationMs = 45_000,
            };
            var p2 = new TimelinePhase("p2", "P2", null, [], [], [], []) { ExpectedDurationMs = 30_000 };
            var p3 = new TimelinePhase("p3", "P3", null, [], [], [], []);
            var p4 = new TimelinePhase("p4", "P4", null, [], [], [], []);

            var graph = new TimelinePhaseGraph("p1", [p1, p2, p3, p4]);
            var schedule = new TimelineSchedule(120_000, [], [], [], [], [], graph);
            var enc = new EncounterGenerationResult("trig-test", "Trig Test", 777, null, null, null, null, schedule, [], []);

            var json = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            TimelineDocumentValidator.Validate(json, "trig-test.encounter.json", requireAcrId: false);

            using var doc = JsonDocument.Parse(json);
            var parsedSchedule = TimelineScheduleReader.Read(doc.RootElement.GetProperty("schedule"), "trig-test.encounter.json");
            Assert.Equal(45_000L, parsedSchedule.PhaseGraph!.Phases[0].ExpectedDurationMs);
            Assert.Equal(TimelineCastStage.Finish, parsedSchedule.PhaseGraph.Phases[0].Transitions[1].Trigger.Children[1].CastStage);
            Assert.Equal(1234u, parsedSchedule.PhaseGraph.Phases[0].Transitions[2].Trigger.YellId);

            var encPath = Path.Combine(dir, "trig-test.encounter.json");
            File.WriteAllText(encPath, json);
            var l2Report = TimelineValidatorRunner.Run(new ValidationRequest { EncounterPath = encPath, Level = "L2" });
            Assert.True(l2Report.Passed);
            // p1->p2 仅靠 Headmarker 无 cast/effect 回退应告警，p1->p3 有 Any(..., AbilityCast) 不得告警
            var warn = Assert.Single(l2Report.Findings, static f => f.Code == "L2-PACKET-ONLY-TRIGGER-NO-FALLBACK");
            Assert.Contains("p2", warn.Message);

            // TimelineInspector 与 PhaseGraphNavigator 应尊重 ExpectedDurationMs（即使阶段内无事件/窗口）
            var inspectMd = AEAssist4.Timeline.Validator.Generation.Job.TimelineInspector.Inspect(parsedSchedule);
            Assert.Contains("p2 (P2)` (ref start: 00:45.0)", inspectMd, StringComparison.Ordinal);

            // L3 CD 推演应尊重 p1.ExpectedDurationMs=45s：若 p1 事件在 0s、p2 事件在 50s，总跨度 95s >= Troubadour 90s CD，应通过
            var cdSchedule = new TimelineSchedule(120_000, [], [], [], [], [], new TimelinePhaseGraph("p1", [
                new TimelinePhase("p1", "P1", null, [],
                    [new TimelineEncounterEvent("e1", 0, 1001, "A1", 2000, 2000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1")],
                    [new TimelinePhaseTransition("p2", TimelinePhaseTrigger.AbilityCast(9991))], [])
                { ExpectedDurationMs = 45_000 },
                new TimelinePhase("p2", "P2", null, [],
                    [new TimelineEncounterEvent("e2", 50_000, 1002, "A2", 2000, 2000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p2")],
                    [], [])
                { ExpectedDurationMs = 60_000 },
            ]));
            var cdEncJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(
                new EncounterGenerationResult("cd-exp", "CD Exp", 777, null, null, null, null, cdSchedule, [], []));
            var cdEncPath = Path.Combine(dir, "cd-exp.encounter.json");
            File.WriteAllText(cdEncPath, cdEncJson);
            var cdScriptsDir = Path.Combine(dir, "scripts");
            Directory.CreateDirectory(cdScriptsDir);
            File.WriteAllText(Path.Combine(cdScriptsDir, "CdExp.cs"), """
                using AEAssist4.CombatRoutine.Contracts;
                namespace TimelineScripts;
                public sealed class CdExpScript : ITimelineJobScript
                {
                    public void Configure(ITimelineJobPlan plan)
                    {
                        plan.Phases("p1", "p2");
                        plan.OnMechanic("p1", "e1", TimelineAnchor.Start, leadMs: 0, windowMs: 2000).UseCommand("mit.party.troubadour");
                        plan.OnMechanic("p2", "e2", TimelineAnchor.Start, leadMs: 0, windowMs: 2000).UseCommand("mit.party.troubadour");
                    }
                }
                """);
            var cdJobDoc = new AEAssist4.Timeline.Validator.Generation.Job.JobTimelineDocument
            {
                SchemaVersion = 4,
                Kind = "job",
                AcrId = "ai.bard",
                Id = "cd-exp-bard",
                Title = "CD Exp Bard",
                EncounterId = "cd-exp",
                EncounterHash = TimelineScheduleHash.Of(cdSchedule),
                Scripts = ["scripts/CdExp.cs"],
            };
            var cdJobPath = Path.Combine(dir, "cd-exp.job.json");
            File.WriteAllText(cdJobPath, AEAssist4.Timeline.Validator.Generation.Job.JobTimelineSerializer.Serialize(cdJobDoc));
            var l3Report = TimelineValidatorRunner.Run(new ValidationRequest { EncounterPath = cdEncPath, JobPath = cdJobPath, Level = "L3" });
            Assert.True(l3Report.Passed, l3Report.Summary);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ComposeFromSpecSupportsStatusAnchorFromApplyBuffObservations()
    {
        const long start = 1_000_000;
        var fight1 = new FflogsCachedFightBundle
        {
            ReportCode = "ST1",
            FightId = 1,
            EncounterId = 901,
            StartTime = start,
            EndTime = start + 80_000,
            Actors = StandardActors,
            Events =
            [
                new() { Timestamp = start + 5_000, Type = "begincast", SourceId = 99, AbilityGameId = 60001, AbilityName = "Opener" },
                new() { Timestamp = start + 8_000, Type = "cast", SourceId = 99, AbilityGameId = 60001 },
                new() { Timestamp = start + 25_000, Type = "applybuff", SourceId = 99, TargetId = 99, AbilityGameId = 7777 },
                new() { Timestamp = start + 35_000, Type = "begincast", SourceId = 99, AbilityGameId = 60002, AbilityName = "After Buff" },
                new() { Timestamp = start + 38_000, Type = "cast", SourceId = 99, AbilityGameId = 60002 },
            ],
        };

        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis([fight1], LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "status-anchor",
        });

        var spec = new EncounterPhaseSpecDocument(1, "status-anchor", [
            new EncounterPhaseSpecPhase("p1", "P1", Transitions: [
                new EncounterPhaseTransitionSpec("p2", new EncounterTriggerSpec("status-changed") { StatusId = 7777, Gained = true }),
            ]),
            new EncounterPhaseSpecPhase("p2", "P2",
                Start: new EncounterPhaseAnchor(EventKind: "status", StatusId: 7777)),
        ]);

        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec);
        var p2 = composed.Schedule.PhaseGraph!.Phases[1];
        Assert.Equal(55_000L, p2.ExpectedDurationMs);
        var afterBuff = Assert.Single(p2.Events, e => e.ActionId == 60002);
        Assert.Equal(10_000L, afterBuff.OffsetMs);
    }

    [Fact]
    public void CalculatedDamagePlusDamageCountsAsSingleWaveAndTumultCountsEight()
    {
        const long start = 2_000_000;
        var events = new List<FflogsEncounterEvent>
        {
            // 1-hit raidwide (11099): FFLogs emits both calculateddamage and damage with same PacketId
            new() { Timestamp = start + 10_000, Type = "begincast", SourceId = 99, AbilityGameId = 11099, AbilityName = "Tank Purge" },
            new() { Timestamp = start + 13_000, Type = "cast", SourceId = 99, AbilityGameId = 11099, AbilityName = "Tank Purge" },
            new() { Timestamp = start + 11_500, Type = "cast", SourceId = 1, AbilityGameId = 7535 },

            // 8-hit Tumult (11288): each wave emits both calculateddamage and damage
            new() { Timestamp = start + 30_000, Type = "cast", SourceId = 3, AbilityGameId = 188 },
        };

        for (var target = 1; target <= 4; target++)
        {
            events.Add(new() { Timestamp = start + 13_020, Type = "calculateddamage", PacketId = 101, SourceId = 99, TargetId = target, AbilityGameId = 11099, UnmitigatedAmount = 40_000, TargetMaxHitPoints = 100_000 });
            events.Add(new() { Timestamp = start + 13_050, Type = "damage", PacketId = 101, SourceId = 99, TargetId = target, AbilityGameId = 11099, UnmitigatedAmount = 40_000, TargetMaxHitPoints = 100_000 });
        }

        for (var wave = 0; wave < 8; wave++)
        {
            var calcTs = start + 32_000 + wave * 900L;
            var dmgTs = calcTs + 30L;
            var pkt = 200L + wave;
            for (var target = 1; target <= 4; target++)
            {
                events.Add(new() { Timestamp = calcTs, Type = "calculateddamage", PacketId = pkt, SourceId = 99, TargetId = target, AbilityGameId = 11288, AbilityName = "Tumult", UnmitigatedAmount = 10_000, TargetMaxHitPoints = 100_000 });
                events.Add(new() { Timestamp = dmgTs, Type = "damage", PacketId = pkt, SourceId = 99, TargetId = target, AbilityGameId = 11288, AbilityName = "Tumult", UnmitigatedAmount = 10_000, TargetMaxHitPoints = 100_000 });
            }
        }

        var fight = new FflogsCachedFightBundle
        {
            CacheSchemaVersion = 2,
            ReportCode = "DOUBLEWAVE1",
            FightId = 1,
            EncounterId = 1042,
            StartTime = start,
            EndTime = start + 60_000,
            Actors = StandardActors,
            Events = events,
        };

        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis([fight], LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "uwu-double-wave",
        });
        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, new EncounterPhaseSpecDocument(1, "uwu-double-wave", [
            new EncounterPhaseSpecPhase("p1", "P1"),
        ]));
        var p1 = Assert.Single(composed.Schedule.PhaseGraph!.Phases);

        var tankPurge = Assert.Single(p1.Events, e => e.ActionId == 11099);
        Assert.Equal(TimelineEncounterEventKind.Raidwide, tankPurge.Kind);
        Assert.DoesNotContain("hits:2", tankPurge.Tags);

        var tumult = Assert.Single(p1.Events, e => e.ActionId == 11288);
        Assert.Equal(TimelineEncounterEventKind.MultiHit, tumult.Kind);
        Assert.Contains("hits:8", tumult.Tags);
        Assert.DoesNotContain("hits:16", tumult.Tags);
    }

    [Fact]
    public void TankSwapDoesNotOverwriteRaidwideOrFloorAoeAndIgnoresUnrelatedTankDebuff()
    {
        const long start = 3_000_000;
        FflogsCachedFightBundle BuildFight(string code, int id) => new()
        {
            CacheSchemaVersion = 2,
            ReportCode = code,
            FightId = id,
            EncounterId = 1042,
            StartTime = start,
            EndTime = start + 80_000,
            Actors = StandardActors,
            Events =
            [
                // 1. 4-player raidwide near Provoke/Shirk + unrelated debuff 55555 on tank -> must stay Raidwide, NOT TankBuster
                new() { Timestamp = start + 15_000, Type = "begincast", SourceId = 99, AbilityGameId = 11090, AbilityName = "Tank Purge" },
                new() { Timestamp = start + 18_000, Type = "cast", SourceId = 99, AbilityGameId = 11090, AbilityName = "Tank Purge" },
                new() { Timestamp = start + 16_000, Type = "cast", SourceId = 1, AbilityGameId = 7535 },
                new() { Timestamp = start + 17_000, Type = "cast", SourceId = 2, AbilityGameId = 7533 },
                new() { Timestamp = start + 19_000, Type = "cast", SourceId = 1, AbilityGameId = 7537 },
                new() { Timestamp = start + 18_020, Type = "applydebuff", SourceId = 99, TargetId = 1, AbilityGameId = 55555 },
                new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11090, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 2, AbilityGameId = 11090, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 3, AbilityGameId = 11090, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 18_050, Type = "damage", SourceId = 99, TargetId = 4, AbilityGameId = 11090, UnmitigatedAmount = 35_000, TargetMaxHitPoints = 100_000 },

                // 2. 0-hit floor AoE near the same Provoke/Shirk + unrelated debuff -> must be filtered out
                new() { Timestamp = start + 21_000, Type = "begincast", SourceId = 99, AbilityGameId = 11085, AbilityName = "Feather Rain" },
                new() { Timestamp = start + 22_000, Type = "cast", SourceId = 99, AbilityGameId = 11085, AbilityName = "Feather Rain" },
                new() { Timestamp = start + 22_020, Type = "applydebuff", SourceId = 99, TargetId = 1, AbilityGameId = 55555 },

                // 3. Genuine 1-tank buster with Provoke/Shirk -> TankBuster + "tank-swap"
                new() { Timestamp = start + 45_000, Type = "begincast", SourceId = 99, AbilityGameId = 11092, AbilityName = "Wicked Wheel Swap" },
                new() { Timestamp = start + 48_000, Type = "cast", SourceId = 99, AbilityGameId = 11092, AbilityName = "Wicked Wheel Swap" },
                new() { Timestamp = start + 47_000, Type = "cast", SourceId = 2, AbilityGameId = 7533 },
                new() { Timestamp = start + 49_000, Type = "cast", SourceId = 1, AbilityGameId = 7537 },
                new() { Timestamp = start + 48_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11092, UnmitigatedAmount = 70_000, TargetMaxHitPoints = 100_000 },
            ],
        };

        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis([BuildFight("TS1", 1), BuildFight("TS2", 2)], LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "uwu-tank-swap",
        });

        var purgeAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11090);
        Assert.Equal(4.0, purgeAnalysis.MedianPlayerHitCount);

        var floorAoeAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11085);
        Assert.Equal(0.0, floorAoeAnalysis.TankHitOrDebuffRate);

        var busterAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11092);
        Assert.Equal(1.0, busterAnalysis.TankHitOrDebuffRate);

        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, new EncounterPhaseSpecDocument(1, "uwu-tank-swap", [
            new EncounterPhaseSpecPhase("p1", "P1"),
        ]));
        var p1 = Assert.Single(composed.Schedule.PhaseGraph!.Phases);

        var purge = Assert.Single(p1.Events, e => e.ActionId == 11090);
        Assert.Equal(TimelineEncounterEventKind.Raidwide, purge.Kind);
        Assert.DoesNotContain("tank-swap", purge.Tags);

        Assert.DoesNotContain(p1.Events, e => e.ActionId == 11085);

        var buster = Assert.Single(p1.Events, e => e.ActionId == 11092);
        Assert.Equal(TimelineEncounterEventKind.TankBuster, buster.Kind);
        Assert.Contains("tank-swap", buster.Tags);
    }

    [Fact]
    public void AntiKnockbackSingleAttributionPreventsTailBleedAndRequiresQuarterRate()
    {
        const long start = 4_000_000;
        var fights = new List<FflogsCachedFightBundle>(10);
        for (var i = 0; i < 10; i++)
        {
            var events = new List<FflogsEncounterEvent>
            {
                // Knockback event at +20s; Arm's Length 7548 pressed at +19s
                new() { Timestamp = start + 18_000, Type = "begincast", SourceId = 99, AbilityGameId = 11095, AbilityName = "Vulcan Burst", Knockback = true },
                new() { Timestamp = start + 20_000, Type = "cast", SourceId = 99, AbilityGameId = 11095, AbilityName = "Vulcan Burst", Knockback = true },
                new() { Timestamp = start + 19_000, Type = "cast", SourceId = 4, AbilityGameId = 7548 },
                new() { Timestamp = start + 18_500, Type = "cast", SourceId = 1, AbilityGameId = 7535 },
                new() { Timestamp = start + 20_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11095, UnmitigatedAmount = 25_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 20_050, Type = "damage", SourceId = 99, TargetId = 2, AbilityGameId = 11095, UnmitigatedAmount = 25_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 20_050, Type = "damage", SourceId = 99, TargetId = 3, AbilityGameId = 11095, UnmitigatedAmount = 25_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 20_050, Type = "damage", SourceId = 99, TargetId = 4, AbilityGameId = 11095, UnmitigatedAmount = 25_000, TargetMaxHitPoints = 100_000 },

                // +2.8s later (+3.8s after 7548, inside 6.2s tail): tank hit 11094 must NOT receive 7548 bleed
                new() { Timestamp = start + 21_800, Type = "begincast", SourceId = 99, AbilityGameId = 11094, AbilityName = "Incinerate" },
                new() { Timestamp = start + 22_800, Type = "cast", SourceId = 99, AbilityGameId = 11094, AbilityName = "Incinerate" },
                new() { Timestamp = start + 22_000, Type = "cast", SourceId = 1, AbilityGameId = 7531 },
                new() { Timestamp = start + 22_850, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11094, UnmitigatedAmount = 55_000, TargetMaxHitPoints = 100_000 },

                // Raidwide at +40s: only 2/10 fights press Surecast 7559 (rate 0.20 < 0.25) -> stays Raidwide
                new() { Timestamp = start + 38_000, Type = "begincast", SourceId = 99, AbilityGameId = 11096, AbilityName = "Geocrush" },
                new() { Timestamp = start + 40_000, Type = "cast", SourceId = 99, AbilityGameId = 11096, AbilityName = "Geocrush" },
                new() { Timestamp = start + 39_000, Type = "cast", SourceId = 1, AbilityGameId = 7535 },
                new() { Timestamp = start + 40_050, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = 11096, UnmitigatedAmount = 45_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 40_050, Type = "damage", SourceId = 99, TargetId = 2, AbilityGameId = 11096, UnmitigatedAmount = 45_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 40_050, Type = "damage", SourceId = 99, TargetId = 3, AbilityGameId = 11096, UnmitigatedAmount = 45_000, TargetMaxHitPoints = 100_000 },
                new() { Timestamp = start + 40_050, Type = "damage", SourceId = 99, TargetId = 4, AbilityGameId = 11096, UnmitigatedAmount = 45_000, TargetMaxHitPoints = 100_000 },
            };

            if (i < 2)
                events.Add(new() { Timestamp = start + 39_200, Type = "cast", SourceId = 3, AbilityGameId = 7559 });

            fights.Add(new FflogsCachedFightBundle
            {
                CacheSchemaVersion = 2,
                ReportCode = $"AKB{i + 1}",
                FightId = i + 1,
                EncounterId = 1042,
                StartTime = start,
                EndTime = start + 60_000,
                Actors = StandardActors,
                Events = events,
            });
        }

        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis(fights, LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "uwu-akb",
        });

        var vulcanAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11095);
        Assert.Equal(1.0, vulcanAnalysis.AntiKnockbackRate);

        var incinerateAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11094);
        Assert.Equal(0.0, incinerateAnalysis.AntiKnockbackRate);

        var geocrushAnalysis = Assert.Single(analysis.Events, e => e.ActionId == 11096);
        Assert.Equal(0.2, geocrushAnalysis.AntiKnockbackRate, precision: 3);

        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, new EncounterPhaseSpecDocument(1, "uwu-akb", [
            new EncounterPhaseSpecPhase("p1", "P1"),
        ]));
        var p1 = Assert.Single(composed.Schedule.PhaseGraph!.Phases);

        var vulcan = Assert.Single(p1.Events, e => e.ActionId == 11095);
        Assert.Equal(TimelineEncounterEventKind.Knockback, vulcan.Kind);
        Assert.Contains("knockback-immune-valid", vulcan.Tags);

        var incinerate = Assert.Single(p1.Events, e => e.ActionId == 11094);
        Assert.Equal(TimelineEncounterEventKind.TankBuster, incinerate.Kind);
        Assert.DoesNotContain("knockback-immune-valid", incinerate.Tags);

        var geocrush = Assert.Single(p1.Events, e => e.ActionId == 11096);
        Assert.Equal(TimelineEncounterEventKind.Raidwide, geocrush.Kind);
        Assert.DoesNotContain("knockback-immune-valid", geocrush.Tags);
    }

    [Fact]
    public void LuminaLookupAdapterParsesChineseAndJapaneseAttackTypes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ae-lumina-cjk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "lumina.json");
            File.WriteAllText(path, """
                {
                  "actions": {
                    "1001": { "name": "物理", "damageType": "物理" },
                    "1002": { "name": "斬", "damageType": "斬" },
                    "1003": { "name": "斩", "damageType": "斩" },
                    "1004": { "name": "打", "damageType": "打" },
                    "1005": { "name": "突", "damageType": "突" },
                    "1006": { "name": "射", "damageType": "射" },
                    "1007": { "name": "魔法", "damageType": "魔法" },
                    "1008": { "name": "ブレス", "damageType": "ブレス" },
                    "1009": { "name": "吐息", "damageType": "吐息" },
                    "1010": { "name": "特殊", "damageType": "特殊" },
                    "1011": { "name": "darkness", "damageType": "darkness" }
                  }
                }
                """);

            var adapter = LuminaLookupAdapter.LoadFromJsonFile(path);

            foreach (var physId in new uint[] { 1001, 1002, 1003, 1004, 1005, 1006 })
            {
                Assert.True(adapter.TryGetAction(physId, out var info));
                Assert.Equal(TimelineDamageType.Physical, info.DamageType);
            }

            foreach (var magId in new uint[] { 1007, 1008, 1009 })
            {
                Assert.True(adapter.TryGetAction(magId, out var info));
                Assert.Equal(TimelineDamageType.Magical, info.DamageType);
            }

            foreach (var darkId in new uint[] { 1010, 1011 })
            {
                Assert.True(adapter.TryGetAction(darkId, out var info));
                Assert.Equal(TimelineDamageType.Darkness, info.DamageType);
            }
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OptionalTailAndOptionalPoolPhasesAreOmittedOnFastKillInComposeAndReplay()
    {
        const long start = 5_000_000;

        static List<FflogsEncounterEvent> Raidwide(long offset, uint actionId, string name) =>
        [
            new() { Timestamp = start + offset - 2_000, Type = "begincast", SourceId = 99, AbilityGameId = actionId, AbilityName = name },
            new() { Timestamp = start + offset, Type = "cast", SourceId = 99, AbilityGameId = actionId, AbilityName = name },
            new() { Timestamp = start + offset - 1_000, Type = "cast", SourceId = 1, AbilityGameId = 7535 },
            new() { Timestamp = start + offset + 50, Type = "damage", SourceId = 99, TargetId = 1, AbilityGameId = actionId, UnmitigatedAmount = 30_000, TargetMaxHitPoints = 100_000 },
            new() { Timestamp = start + offset + 50, Type = "damage", SourceId = 99, TargetId = 2, AbilityGameId = actionId, UnmitigatedAmount = 30_000, TargetMaxHitPoints = 100_000 },
            new() { Timestamp = start + offset + 50, Type = "damage", SourceId = 99, TargetId = 3, AbilityGameId = actionId, UnmitigatedAmount = 30_000, TargetMaxHitPoints = 100_000 },
            new() { Timestamp = start + offset + 50, Type = "damage", SourceId = 99, TargetId = 4, AbilityGameId = actionId, UnmitigatedAmount = 30_000, TargetMaxHitPoints = 100_000 },
        ];

        var slowEvents = new List<FflogsEncounterEvent>();
        slowEvents.AddRange(Raidwide(5_000, 50001, "Opener"));
        slowEvents.AddRange(Raidwide(12_000, 50101, "PoolA Start"));
        slowEvents.AddRange(Raidwide(22_000, 50102, "PoolA Mech"));
        slowEvents.AddRange(Raidwide(42_000, 50201, "PoolB Start"));
        slowEvents.AddRange(Raidwide(52_000, 50202, "PoolB Mech"));
        slowEvents.AddRange(Raidwide(72_000, 50900, "Converge"));
        slowEvents.AddRange(Raidwide(77_000, 50901, "Converge Mech"));
        slowEvents.AddRange(Raidwide(90_000, 59999, "Enrage Tail"));

        var fastEvents = new List<FflogsEncounterEvent>();
        fastEvents.AddRange(Raidwide(5_000, 50001, "Opener"));
        fastEvents.AddRange(Raidwide(12_000, 50101, "PoolA Start"));
        fastEvents.AddRange(Raidwide(22_000, 50102, "PoolA Mech"));
        // PoolB skipped & Enrage Tail skipped on fast kill
        fastEvents.AddRange(Raidwide(37_000, 50900, "Converge"));
        fastEvents.AddRange(Raidwide(42_000, 50901, "Converge Mech"));

        var slowFight = new FflogsCachedFightBundle
        {
            CacheSchemaVersion = 2,
            ReportCode = "SLOW",
            FightId = 1,
            EncounterId = 889,
            StartTime = start,
            EndTime = start + 100_000,
            Actors = StandardActors,
            Events = slowEvents,
        };

        var fastFight = new FflogsCachedFightBundle
        {
            CacheSchemaVersion = 2,
            ReportCode = "FAST",
            FightId = 2,
            EncounterId = 889,
            StartTime = start,
            EndTime = start + 50_000,
            Actors = StandardActors,
            Events = fastEvents,
        };

        var analysis = MultiLogPhaseAnalyzer.BuildAnalysis([slowFight, fastFight], LuminaLookupAdapter.Empty, new EncounterAnalysisOptions
        {
            EncounterId = "optional-fast-kill",
        });
        var spec = new EncounterPhaseSpecDocument(1, "optional-fast-kill", [
            new EncounterPhaseSpecPhase("p0", "P0", Transitions: [
                new EncounterPhaseTransitionSpec("pa", new EncounterTriggerSpec("ability-cast") { ActionId = 50101 }),
                new EncounterPhaseTransitionSpec("pb", new EncounterTriggerSpec("ability-cast") { ActionId = 50201 }),
            ]),
            new EncounterPhaseSpecPhase("pa", "Pool A",
                Start: new EncounterPhaseAnchor(ActionId: 50101),
                Transitions: [
                    new EncounterPhaseTransitionSpec("pb", new EncounterTriggerSpec("ability-cast") { ActionId = 50201 }),
                    new EncounterPhaseTransitionSpec("pc", new EncounterTriggerSpec("ability-cast") { ActionId = 50900 }),
                ],
                Pool: "roulette"),
            new EncounterPhaseSpecPhase("pb", "Pool B",
                Start: new EncounterPhaseAnchor(ActionId: 50201, Optional: true),
                Transitions: [
                    new EncounterPhaseTransitionSpec("pa", new EncounterTriggerSpec("ability-cast") { ActionId = 50101 }),
                    new EncounterPhaseTransitionSpec("pc", new EncounterTriggerSpec("ability-cast") { ActionId = 50900 }),
                ],
                Pool: "roulette",
                Optional: true),
            new EncounterPhaseSpecPhase("pc", "Converge",
                Start: new EncounterPhaseAnchor(ActionId: 50900),
                Transitions: [
                    new EncounterPhaseTransitionSpec("p_enrage", new EncounterTriggerSpec("ability-cast") { ActionId = 59999 }),
                ]),
            new EncounterPhaseSpecPhase("p_enrage", "Enrage",
                Start: new EncounterPhaseAnchor(ActionId: 59999, Optional: true),
                Transitions: [],
                Optional: true),
        ]);

        var composed = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec);
        Assert.DoesNotContain(composed.Unresolved, u => u.Id.Contains("missing-anchor-pb", StringComparison.Ordinal));
        Assert.DoesNotContain(composed.Unresolved, u => u.Id.Contains("missing-anchor-p_enrage", StringComparison.Ordinal));

        var phases = composed.Schedule.PhaseGraph!.Phases;
        var pa = Assert.Single(phases, p => p.Id == "pa");
        var pb = Assert.Single(phases, p => p.Id == "pb");
        var pc = Assert.Single(phases, p => p.Id == "pc");
        var enrage = Assert.Single(phases, p => p.Id == "p_enrage");

        Assert.Contains(pa.Events, e => e.ActionId == 50102);
        Assert.Contains(pb.Events, e => e.ActionId == 50202);
        Assert.Equal(30_000L, pb.ExpectedDurationMs);
        Assert.Contains(pc.Events, e => e.ActionId == 50901);
        Assert.Contains(enrage.Events, e => e.ActionId == 59999);
        Assert.Equal(12_000L, enrage.ExpectedDurationMs);

        var oracle = new ReplayOracle(
            889,
            ["SLOW_1", "FAST_2"],
            new() { [12345] = 12345 },
            [
                new ReplayBoundary("p0"),
                new ReplayBoundary("pa", Cast: 50101, Pool: "roulette"),
                new ReplayBoundary("pb", Cast: 50201, Pool: "roulette", Optional: true),
                new ReplayBoundary("pc", Cast: 50900),
                new ReplayBoundary("p_enrage", Cast: 59999, Optional: true),
            ]);

        var resSlow = EncounterReplay.Replay(composed.Schedule.PhaseGraph!, oracle, slowFight);
        var resFast = EncounterReplay.Replay(composed.Schedule.PhaseGraph!, oracle, fastFight);

        Assert.True(resSlow.Passed);
        Assert.Equal(["p0", "pa", "pb", "pc", "p_enrage"], resSlow.Actual.Select(static v => v.Phase));

        Assert.True(resFast.Passed);
        Assert.Equal(["p0", "pa", "pc"], resFast.Actual.Select(static v => v.Phase));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
