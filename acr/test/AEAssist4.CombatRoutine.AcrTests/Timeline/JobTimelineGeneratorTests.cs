using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;
using AEAssist4.Timeline.Validator.Generation.Job;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// 职业时间轴生成器、增量合并器与审阅器回归测试：
/// 覆盖 4 个职业档案（诗人/机工/战士/白魔）、爆发停手延后判定、减伤互斥组与阶段图最短路径 CD 可达性、
/// 乱序池布尔变量自动声明、<see cref="TimelineDocumentValidator"/> 与 <see cref="TimelineJobLowering"/> 全量通关，
/// 以及 <see cref="TimelinePatchMerger"/> 与 <see cref="TimelineInspector"/>。
/// </summary>
public sealed class JobTimelineGeneratorTests
{
    [Fact]
    public void SkippedTailCannotFundAnotherPartyCooldown()
    {
        static TimelineEncounterEvent Hit(string id, long at, string phase, bool optional = false) =>
            new(id, at, 201, id, 3000, 3000, TimelineEncounterEventKind.Raidwide,
                TimelineDamageType.Magical, TimelineEventSeverity.High, phase, optional);
        var graph = new TimelinePhaseGraph("a", [
            new("a", null, null, [], [Hit("first", 5000, "a"), Hit("tail", 130000, "a", true)],
                [new("b", TimelinePhaseTrigger.AbilityCast(202))], []),
            new("b", null, null, [], [Hit("next", 5000, "b")], [], []),
        ]);
        var job = JobTimelineGenerator.Generate(new TimelineSchedule(180000, [], [], [], [], [], graph),
            JobProfileLoader.Load("bard"), new JobGenerationOptions { EncounterId = "fast-phase" });
        Assert.Single(job.MitigationPlan, m => m.EventId is "first" or "next" && m.Command == "mit.party.troubadour");
    }

    [Theory]
    [InlineData("bard")]
    [InlineData("machinist")]
    [InlineData("warrior")]
    [InlineData("whitemage")]
    [InlineData("scholar")]
    [InlineData("astrologian")]
    [InlineData("sage")]
    public void AllFourProfilesGenerateValidJobTimelinesAndMatchRealAcrCommands(string profileName)
    {
        var profile = JobProfileLoader.Load(profileName);
        var (expectedCommands, expectedActions) = GetRealAcrManifest(profile.AcrId);

        foreach (var mit in profile.MitigationProfile)
        {
            Assert.Contains(mit.Command, expectedCommands);
            Assert.Contains(mit.ActionKey, expectedActions);
        }

        var encounterResult = CreateRichEncounter();
        var encounterJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(encounterResult);
        TimelineDocumentValidator.Validate(encounterJson, "rich.encounter.json", requireAcrId: false);

        var jobDoc = JobTimelineGenerator.GenerateFromEncounterJson(
            encounterJson,
            profile,
            new JobGenerationOptions { ObservedBurstCastMs = [5_000L, 145_000L] },
            "rich.encounter.json");

        var jobJson = JobTimelineSerializer.Serialize(jobDoc);

        // 1. 必须通过共享 schema v4 校验器（requireAcrId: true）。
        TimelineDocumentValidator.Validate(jobJson, $"{profileName}.job.json", requireAcrId: true);

        // 2. 必须通过 TimelineJobLowering 下沉编译。
        using var jobJsonDoc = JsonDocument.Parse(jobJson);
        var publication = TimelineJobLowering.Lower(
            jobJsonDoc.RootElement,
            encounterResult.Schedule,
            PackageSessionKey.Create(profile.AcrId),
            $"{profileName}.job.json");

        Assert.NotNull(publication.Schedule);
        Assert.NotEmpty(publication.Schedule!.BurstWindows);

        // 3. 所有自动生成条目必须携带 origin="auto", locked=false。
        Assert.All(jobDoc.BurstPlan.Windows, w =>
        {
            Assert.Equal("auto", w.Origin);
            Assert.False(w.Locked);
        });
        Assert.All(jobDoc.MitigationPlan, m =>
        {
            Assert.Equal("auto", m.Origin);
            Assert.False(m.Locked);
        });

        // 4. 校验引用一致性（经宿主 EncounterTimelineLoader 双文件布局端到端加载校验）。
        var tempRoot = Path.Combine(Path.GetTempPath(), "ae-tl-e2e-" + Guid.NewGuid().ToString("N"));
        try
        {
            var encDir = Path.Combine(tempRoot, "Timelines", "encounters", "default");
            var jobDir = Path.Combine(tempRoot, "Timelines", "jobs", "default", profile.AcrId);
            Directory.CreateDirectory(encDir);
            Directory.CreateDirectory(jobDir);
            File.WriteAllText(Path.Combine(encDir, $"{encounterResult.EncounterId}.encounter.json"), encounterJson);
            var jobFilePath = Path.Combine(jobDir, $"{encounterResult.EncounterId}.job.json");
            File.WriteAllText(jobFilePath, jobJson);

            var loader = new EncounterTimelineLoader();
            var candidates = loader.FindCandidates(tempRoot, 1228, profile.AcrId);
            var candidate = Assert.Single(candidates);

            var mutationKeys = new HashSet<string>([FrameworkBurst.Enable, FrameworkBurst.Disable], StringComparer.Ordinal);
            var loaded = loader.Load(
                candidate.FilePath,
                PackageSessionKey.Create(profile.AcrId),
                mutationKeys,
                expectedCommands,
                new HashSet<string>(StringComparer.Ordinal),
                expectedActions,
                new HashSet<string>(StringComparer.Ordinal));

            Assert.True(loaded.Outcome == EncounterTimelineLoadOutcome.Loaded, loaded.Diagnostic);
            Assert.NotNull(loaded.Publication);
            Assert.NotNull(loaded.Publication!.Schedule);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void DelaysBurstAcrossDowntimeWhenTotalBurstCountIsPreserved()
    {
        var profile = JobProfileLoader.Load("bard");
        // 战斗长 300s，循环 120s：正常第 2 轮爆发在 125s，正好撞上 [120s, 140s) 停手窗口；
        // 延后到 140s（总爆发仍为 5s, 140s, 260s 共 3 轮，不减少次数）-> 必须发射 hold+resume！
        var schedule = new TimelineSchedule(
            300_000,
            [new TimelineSegment(120_000, 140_000, TimelineWindowFlags.Untargetable)],
            [],
            [],
            []);

        var jobDoc = JobTimelineGenerator.Generate(schedule, profile, new JobGenerationOptions
        {
            EncounterId = "downtime-hold",
            FastKillDurationMs = 285_000,
            MedianKillDurationMs = 295_000,
        });

        Assert.Contains(jobDoc.BurstPlan.Windows, w => w.Mode == "forbidden" && w.StartMs == 120_000 && w.EndMs == 140_000);
        Assert.Contains(jobDoc.BurstPlan.Windows, w => w.Mode == "allowed" && w.StartMs == 140_000);

        var jobJson = JobTimelineSerializer.Serialize(jobDoc);
        TimelineDocumentValidator.Validate(jobJson, "hold.job.json", requireAcrId: true);
        using var parsed = JsonDocument.Parse(jobJson);
        var lowered = TimelineJobLowering.Lower(parsed.RootElement, schedule, PackageSessionKey.Create(profile.AcrId));
        Assert.Contains(lowered.Schedule!.BurstWindows, b => b.Mode == TimelineBurstMode.Forbidden && b.StartMs == 120_000);
    }

    [Fact]
    public void SixtySecondJobsKeepTheOneHundredTwentySecondMainCycleAndPlaceMiniBurstsInBetween()
    {
        // 三个 60s 小爆发职业（武士/骑士/战士）的主循环仍是 120s，60s 只是两次主爆发之间的小开窗。
        foreach (var name in new[] { "samurai", "paladin", "warrior" })
        {
            var profile = JobProfileLoader.Load(name);
            Assert.Equal(120_000L, profile.BurstProfile.CycleMs);
            Assert.Equal(60_000L, profile.BurstProfile.MinorCycleMs);

            var schedule = new TimelineSchedule(300_000, [], [], [], []);
            var jobDoc = JobTimelineGenerator.Generate(schedule, profile, new JobGenerationOptions
            {
                EncounterId = "mini-burst",
                FastKillDurationMs = 300_000,
                MedianKillDurationMs = 300_000,
            });

            var major = jobDoc.BurstPlan.Windows.Where(static w => w.Action == "burst").ToList();
            var minor = jobDoc.BurstPlan.Windows.Where(static w => w.Action == "mini-burst").ToList();
            Assert.True(major.Count >= 2, $"{name}: expected at least two main bursts");
            Assert.True(minor.Count >= 2, $"{name}: expected at least two mini bursts");

            // 主爆发严格 120s；小爆发也严格 120s，且恰好落在两次主爆发的中点。
            Assert.All(major.Zip(major.Skip(1)), pair => Assert.Equal(120_000L, pair.Second.StartMs - pair.First.StartMs));
            Assert.All(minor.Zip(minor.Skip(1)), pair => Assert.Equal(120_000L, pair.Second.StartMs - pair.First.StartMs));
            Assert.All(minor, m => Assert.Contains(major, b => b.StartMs + 60_000L == m.StartMs));

            // 运行时要求 burstPlan 窗口有序且互不重叠，这里直接按该规则断言。
            var ordered = jobDoc.BurstPlan.Windows.ToList();
            for (var index = 1; index < ordered.Count; index++)
                Assert.True(ordered[index].StartMs >= ordered[index - 1].EndMs,
                    $"{name}: overlapping burst windows [{ordered[index - 1].StartMs},{ordered[index - 1].EndMs}) and [{ordered[index].StartMs},{ordered[index].EndMs})");

            var jobJson = JobTimelineSerializer.Serialize(jobDoc);
            TimelineDocumentValidator.Validate(jobJson, $"{name}-mini.job.json", requireAcrId: true);
        }
    }

    [Fact]
    public void EnforcesWarriorExclusivityGroupAndBranchPoolCooldownReachability()
    {
        var warrior = JobProfileLoader.Load("warrior");
        var bard = JobProfileLoader.Load("bard");

        // 场景 A：战士在 t=30s 遇死刑并开了个人减伤，紧接着 t=32s 全屏团伤：
        // Shake It Off 与个人减伤同属 war-shake-personal 互斥组，不得在重叠窗口同时排出！
        var p1 = new TimelinePhase(
            "p1",
            "Main",
            null,
            [],
            [
                new TimelineEncounterEvent("tb1", 30_000, 1001, "Buster", 3000, 3000, TimelineEncounterEventKind.TankBuster, TimelineDamageType.Physical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("rw1", 32_000, 1002, "Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
            ],
            [],
            []);
        var warSchedule = new TimelineSchedule(120_000, [], [], [], [], [], new TimelinePhaseGraph("p1", [p1]));
        var warJob = JobTimelineGenerator.Generate(warSchedule, warrior, new JobGenerationOptions { EncounterId = "war-excl" });

        var tbMit = warJob.MitigationPlan.FirstOrDefault(m => m.EventId == "tb1");
        var rwMit = warJob.MitigationPlan.FirstOrDefault(m => m.EventId == "rw1");
        Assert.NotNull(tbMit);
        Assert.NotNull(rwMit);
        Assert.NotEqual("mit.party.shake_it_off", rwMit!.Command);

        // 场景 B：互斥分支（Fire / Ice）均可用同一 90s 减伤；但乱序池（pool_a <-> pool_b，各自只有 15s）
        // 最坏情况间隔只有 15s < 90s，不允许在两块同时排同一 90s 技能！
        var branchPre = new TimelinePhase("pre", "Pre", null, [], [],
            [
                new("b1", TimelinePhaseTrigger.AbilityCast(101), 10),
                new("b2", TimelinePhaseTrigger.AbilityCast(102), 10),
            ], []);
        var branch1 = new TimelinePhase("b1", "Fire", null, [],
            [new("b1_rw", 5_000, 201, "Fire RW", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "b1")], [], []);
        var branch2 = new TimelinePhase("b2", "Ice", null, [],
            [new("b2_rw", 5_000, 202, "Ice RW", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "b2")], [], []);

        var branchSchedule = new TimelineSchedule(120_000, [], [], [], [], [], new TimelinePhaseGraph("pre", [branchPre, branch1, branch2]));
        var brdBranchJob = JobTimelineGenerator.Generate(branchSchedule, bard, new JobGenerationOptions { EncounterId = "branches" });

        var b1Mit = Assert.Single(brdBranchJob.MitigationPlan, m => m.EventId == "b1_rw");
        var b2Mit = Assert.Single(brdBranchJob.MitigationPlan, m => m.EventId == "b2_rw");
        Assert.Equal("mit.party.troubadour", b1Mit.Command);
        Assert.Equal("mit.party.troubadour", b2Mit.Command);

        // 乱序池：pool_a 与 pool_b 互可达且各仅 15s，Troubadour (90s CD) 不能在两边重复使用。
        var hub = new TimelinePhase("hub", "Hub", null, [], [],
            [
                new("pa", TimelinePhaseTrigger.AbilityCast(301), 10),
                new("pb", TimelinePhaseTrigger.AbilityCast(302), 10),
                new("pc", TimelinePhaseTrigger.All([TimelinePhaseTrigger.Variable("done_pa", "true"), TimelinePhaseTrigger.Variable("done_pb", "true")]), 20),
            ], [], reentrant: true);
        var pa = new TimelinePhase("pa", "Pool A", null, [],
            [new("pa_rw", 10_000, 301, "A RW", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "pa")],
            [new("pb", TimelinePhaseTrigger.AbilityCast(302), 10), new("hub", TimelinePhaseTrigger.Time(15_000), 5)], []);
        var pb = new TimelinePhase("pb", "Pool B", null, [],
            [new("pb_rw", 10_000, 302, "B RW", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "pb")],
            [new("pa", TimelinePhaseTrigger.AbilityCast(301), 10), new("hub", TimelinePhaseTrigger.Time(15_000), 5)], []);
        var pc = new TimelinePhase("pc", "Converge", null, [], [], [], []);

        var poolSchedule = new TimelineSchedule(120_000, [], [], [], [], [], new TimelinePhaseGraph("hub", [hub, pa, pb, pc]));
        var brdPoolJob = JobTimelineGenerator.Generate(poolSchedule, bard, new JobGenerationOptions { EncounterId = "pool" });

        // 应自动声明 done_pa / done_pb 布尔变量及规则，且 pa_rw / pb_rw 不复用同一技能。
        Assert.NotNull(brdPoolJob.Variables);
        Assert.Contains(brdPoolJob.Variables!, v => v.Name == "done_pa" && v.Kind == "Bool");
        Assert.Contains(brdPoolJob.Variables!, v => v.Name == "done_pb" && v.Kind == "Bool");
        Assert.NotNull(brdPoolJob.Rules);
        Assert.Equal(2, brdPoolJob.Rules!.Count);

        var paMit = Assert.Single(brdPoolJob.MitigationPlan, m => m.EventId == "pa_rw");
        var pbMit = Assert.Single(brdPoolJob.MitigationPlan, m => m.EventId == "pb_rw");
        Assert.NotEqual(paMit.Command, pbMit.Command);
    }

    [Fact]
    public void PatchMergerPreservesManualAndLockedEntriesAndWarnsOnShiftedOrMissingEvents()
    {
        var profile = JobProfileLoader.Load("bard");

        // 基线职业轴包含：1 条 locked+manual 减伤（ev_keep_shifted @15000ms）、
        // 1 条 locked 减伤（ev_deleted @30000ms）、1 条 auto 减伤（ev_auto_old），以及 1 个 manual 爆发窗。
        const string oldJobJson = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "ai.bard",
              "id": "bard-patch",
              "title": "Bard Patch",
              "encounterId": "patch-test",
              "encounterHash": "0000000000000000",
              "burstPlan": {
                "windows": [
                  { "startMs": 3000, "endMs": 23000, "mode": "allowed", "origin": "manual", "locked": true },
                  { "startMs": 125000, "endMs": 145000, "mode": "allowed", "origin": "auto", "locked": false }
                ]
              },
              "mitigationPlan": [
                { "id": "m-manual", "eventId": "ev_shifted", "phaseId": "p1", "offsetMs": 15000, "leadMs": 3000, "command": "mit.party.troubadour", "origin": "manual", "locked": true },
                { "id": "m-missing", "eventId": "ev_deleted", "phaseId": "p1", "offsetMs": 30000, "leadMs": 3000, "command": "mit.party.natures_minne", "origin": "auto", "locked": true },
                { "id": "m-auto-old", "eventId": "ev_auto_old", "phaseId": "p1", "offsetMs": 110000, "leadMs": 3000, "command": "mit.party.troubadour", "origin": "auto", "locked": false }
              ]
            }
            """;

        // 更新后的副本轴：ev_shifted 从 15000ms 移到 19000ms（偏移 +4000ms > 2000ms），ev_deleted 被移除，新增 ev_new。
        var newP1 = new TimelinePhase(
            "p1",
            "Phase 1",
            null,
            [],
            [
                new TimelineEncounterEvent("ev_shifted", 19_000, 1001, "Shifted Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("ev_new", 120_000, 1002, "New Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
            ],
            [],
            []);
        var newSchedule = new TimelineSchedule(180_000, [], [], [], [], [], new TimelinePhaseGraph("p1", [newP1]));
        var generatedAuto = JobTimelineGenerator.Generate(newSchedule, profile, new JobGenerationOptions { EncounterId = "patch-test" });

        var mergeResult = TimelinePatchMerger.Merge(oldJobJson, generatedAuto, newSchedule);

        // 1. manual/locked 爆发窗与减伤原样保留；auto 旧条目被替换。
        Assert.Contains(mergeResult.MergedDocument.BurstPlan.Windows, w => w.StartMs == 3000 && w.Origin == "manual" && w.Locked);
        Assert.DoesNotContain(mergeResult.MergedDocument.MitigationPlan, m => m.Id == "m-auto-old");
        var keptShifted = Assert.Single(mergeResult.MergedDocument.MitigationPlan, m => m.EventId == "ev_shifted");
        Assert.Equal(15_000L, keptShifted.OffsetMs);
        Assert.Equal("manual", keptShifted.Origin);
        Assert.True(keptShifted.Locked);

        // 2. 必须发出显式告警（ev_shifted 偏移 >2000ms 且 ev_deleted 消失）。
        Assert.Single(mergeResult.DiffSummary.MissingLockedEventIds, id => id == "ev_deleted");
        Assert.Single(mergeResult.DiffSummary.ShiftedLockedEvents, s => s.Contains("ev_shifted", StringComparison.Ordinal));
        Assert.Equal(2, mergeResult.Warnings.Count);

        // 3. 若去掉已消失的 ev_deleted 条目，合并结果也必须直接通过 Lowering。
        var cleanOldJson = oldJobJson.Replace(
            """{ "id": "m-missing", "eventId": "ev_deleted", "phaseId": "p1", "offsetMs": 30000, "leadMs": 3000, "command": "mit.party.natures_minne", "origin": "auto", "locked": true },""",
            string.Empty,
            StringComparison.Ordinal);
        var cleanMerge = TimelinePatchMerger.Merge(cleanOldJson, generatedAuto, newSchedule);
        var mergedJson = JobTimelineSerializer.Serialize(cleanMerge.MergedDocument);
        TimelineDocumentValidator.Validate(mergedJson, "merged.job.json", requireAcrId: true);
        using var mergedParsed = JsonDocument.Parse(mergedJson);
        var lowered = TimelineJobLowering.Lower(mergedParsed.RootElement, newSchedule, PackageSessionKey.Create(profile.AcrId));
        Assert.NotNull(lowered.Schedule);
    }

    [Fact]
    public void InspectorOutputsMarkdownTablesWithCdMarginAndUncoveredHighSeverityWarnings()
    {
        var profile = JobProfileLoader.Load("bard");
        var p1 = new TimelinePhase(
            "p1",
            "Main",
            null,
            [new TimelinePhaseScript(60_000, 10_000, TimelineWindowFlags.Untargetable)],
            [
                new TimelineEncounterEvent("ev1", 15_000, 101, "Opening AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("ev2", 25_000, 102, "Second AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("ev3", 130_000, 103, "Late AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
            ],
            [],
            []);
        var schedule = new TimelineSchedule(180_000, [], [], [], [], [], new TimelinePhaseGraph("p1", [p1]));
        var job = JobTimelineGenerator.Generate(schedule, profile, new JobGenerationOptions { EncounterId = "inspect-test" });

        // 构造一个带未覆盖 High 事件与正/负 CD 余量场景的审阅副本。
        var trimmedJob = job with
        {
            MitigationPlan = job.MitigationPlan.Where(m => m.EventId != "ev3").ToList(),
        };

        var markdown = TimelineInspector.Inspect(schedule, trimmedJob, profile, "inspect-test");

        Assert.Contains("## Phase `p1 (Main)`", markdown, StringComparison.Ordinal);
        Assert.Contains("| Local Offset | Ref Abs Time | Mechanic | Kind / DamageType / Severity |", markdown, StringComparison.Ordinal);
        Assert.Contains("Opening AoE", markdown, StringComparison.Ordinal);
        Assert.Contains("Uncovered High Raidwide", markdown, StringComparison.Ordinal);
        Assert.Contains("## Warnings", markdown, StringComparison.Ordinal);
    }

    private static EncounterGenerationResult CreateRichEncounter()
    {
        var p1 = new TimelinePhase(
            "p1",
            "Phase 1",
            null,
            [new TimelinePhaseScript(120_000, 15_000, TimelineWindowFlags.Untargetable)],
            [
                new TimelineEncounterEvent("p1_rw1", 15_000, 10001, "Opening Raidwide", 4000, 4000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("p1_tb1", 30_000, 10002, "Tank Buster", 3000, 3000, TimelineEncounterEventKind.TankBuster, TimelineDamageType.Physical, TimelineEventSeverity.High, "p1"),
                new TimelineEncounterEvent("p1_kb1", 45_000, 10003, "Gale Push", 4000, 4000, TimelineEncounterEventKind.Knockback, TimelineDamageType.Magical, TimelineEventSeverity.Medium, "p1"),
                new TimelineEncounterEvent("p1_mh1", 150_000, 10004, "Multi Stack", 4000, 4000, TimelineEncounterEventKind.MultiHit, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
            ],
            [new TimelinePhaseTransition("p2", TimelinePhaseTrigger.HpBelow(70f), Priority: 10)],
            [new TimelinePhaseSyncPoint(15_000, 3000, 3000, TimelinePhaseTrigger.AbilityCast(10001))]);

        var p2 = new TimelinePhase(
            "p2",
            "Phase 2",
            null,
            [],
            [
                new TimelineEncounterEvent("p2_bleed", 20_000, 20001, "Toxic Bleed", 3000, 3000, TimelineEncounterEventKind.Bleed, TimelineDamageType.Darkness, TimelineEventSeverity.High, "p2"),
            ],
            [],
            []);

        var schedule = new TimelineSchedule(
            300_000,
            [new TimelineSegment(120_000, 135_000, TimelineWindowFlags.Untargetable)],
            [],
            [new TimelineTarget("boss", 19287, TimelineTargetRole.Focus, 0, null, [], 54321, "Synthetic Boss")],
            [],
            [],
            new TimelinePhaseGraph("p1", [p1, p2]));

        return new EncounterGenerationResult(
            "rich-encounter",
            "Rich Synthetic Encounter",
            1228,
            992,
            101,
            73,
            "7.5",
            schedule,
            [],
            []);
    }

    private static (HashSet<string> Commands, HashSet<string> Actions) GetRealAcrManifest(string acrId)
    {
        if (acrId == "ai.bard")
        {
            var bardRotation = new BardAiRotationEntry().Create();
            var info = new RotationInfo(new RotationId("ai.bard"), "Bard", "AEAssist4", [JobId.Bard]);
            return ExtractManifest(info, bardRotation);
        }

        var folder = acrId switch
        {
            "ai.mch" => "MachinistAI",
            "ai.war" => "WarriorAI",
            "ai.whm" => "WhiteMageAI",
            "ai.sch" => "ScholarAI",
            "ai.ast" => "AstrologianAI",
            "ai.sge" => "SageAI",
            _ => throw new ArgumentOutOfRangeException(nameof(acrId), acrId, null),
        };

        var dllPath = FindBuiltAcrDll(folder);
        var alc = new AcrManifestLoadContext(Path.GetDirectoryName(dllPath)!);
        try
        {
            var asm = alc.LoadFromAssemblyPath(dllPath);
            var pkgType = asm.GetTypes().Single(static t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract);
            var pkg = (IRoutinePackage)Activator.CreateInstance(pkgType)!;
            var info = pkg.GetRotations().Single(r => r.RotationId.Value == acrId);
            var rotation = pkg.CreateRotation(info.RotationId);
            return ExtractManifest(info, rotation);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static (HashSet<string> Commands, HashSet<string> Actions) ExtractManifest(RotationInfo info, Rotation rotation)
    {
        var manifest = AcrCapabilityManifest.FromRotation(info, rotation);
        return (
            new HashSet<string>(manifest.CommandNames, StringComparer.Ordinal),
            new HashSet<string>(manifest.ActionKeys, StringComparer.Ordinal));
    }

    private static string FindBuiltAcrDll(string folder)
    {
        var cursor = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
        {
            foreach (var config in new[] { "Release", "Debug" })
            {
                var candidate = Path.Combine(cursor, "Output", config, "ACR", folder, folder + ".dll");
                if (File.Exists(candidate))
                    return candidate;
            }
            cursor = Path.GetDirectoryName(cursor);
        }

        throw new FileNotFoundException($"Built ACR assembly not found for '{folder}'.");
    }

    private sealed class AcrManifestLoadContext(string acrDir) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            foreach (var loaded in Default.Assemblies)
            {
                if (string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                    return loaded;
            }

            var candidate = Path.Combine(acrDir, assemblyName.Name + ".dll");
            if (File.Exists(candidate))
                return LoadFromAssemblyPath(candidate);

            return null;
        }
    }
}
