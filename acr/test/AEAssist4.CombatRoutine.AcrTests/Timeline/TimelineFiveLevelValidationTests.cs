using System.Diagnostics;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests;
using AEAssist4.Timeline.Validator.Generation.Encounter;
using AEAssist4.Timeline.Validator.Generation.Job;
using AEAssist4.Timeline.Validator.Validation;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// 五级时间轴校验与能力清单导出回归测试：
/// 覆盖 <c>export-capabilities</c> 与 <c>validate --level=L1|L2|L3|L5|all</c> 的正反用例
/// （不可达阶段、不可逃逸环、命令拼写错误、CD 冲突、伤害属性错配、快杀卡死等待/分支回退、哈希错配）。
/// </summary>
[Collection("CoreLogger Dalamud sink")]
public sealed class TimelineFiveLevelValidationTests
{
    [Fact]
    public void L5RejectsEncounterStuckInInitialPhase()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "stuck.encounter.json");
            File.WriteAllText(path, """
                {"schemaVersion":4,"kind":"encounter","id":"stuck","title":"Stuck","territoryId":777,
                 "schedule":{"lengthMs":60000,"segments":[],"targets":[],"dotBlacklist":[],
                   "phaseGraph":{"initialPhaseId":"a","phases":[{"id":"a","transitions":[
                   {"targetPhaseId":"b","trigger":{"kind":"time","atMs":90000}}]},{"id":"b"}]}}}
                """);
            var report = TimelineValidatorRunner.Run(new ValidationRequest { EncounterPath = path, Level = "L5" });
            Assert.Contains(report.Findings, f => f.Code == "L5-PHASE-TRACKER-STUCK");
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L5CanRetireAfterAnInitialTargetabilityGuard()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "guarded.encounter.json");
            var retirement = TimelinePhaseTrigger.All([
                TimelinePhaseTrigger.Time(12000),
                TimelinePhaseTrigger.All([TimelinePhaseTrigger.HpBelow(1, 11347),
                    TimelinePhaseTrigger.TargetableChanged(false, 11347)])]);
            var graph = new TimelinePhaseGraph("a", [
                new("a", null, null, [], [], [new("b", retirement)], []),
                new("b", null, null, [], [], [], []),
            ]);
            File.WriteAllText(path, MultiLogPhaseAnalyzer.SerializeEncounterJson(BuildEncounter("guarded", 60000, graph)));
            var report = TimelineValidatorRunner.Run(new ValidationRequest { EncounterPath = path, Level = "L5" });
            Assert.True(report.Passed, string.Join("; ", report.Findings.Select(f => f.Message)));
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void ExportCapabilitiesExportsAllFourRealAcrManifests()
    {
        var acrDir = CapabilitiesCommand.TryResolveAcrDirectory(null);
        Assert.NotNull(acrDir);
        Assert.Equal(Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR"), acrDir, ignoreCase: true);

        var tempDir = CreateTempDir();
        try
        {
            var exported = CapabilitiesCommand.ExportFromAcrDirectory(acrDir!);
            Assert.True(exported.Count >= 4);

            var ids = exported.Select(static e => e.Manifest.AcrId).OrderBy(static x => x, StringComparer.Ordinal).ToArray();
            Assert.Contains("ai.bard", ids);
            Assert.Contains("ai.mch", ids);
            Assert.Contains("ai.war", ids);
            Assert.Contains("ai.whm", ids);

            foreach (var item in exported)
            {
                var path = Path.Combine(tempDir, $"acr-capabilities.{item.Manifest.AcrId}.json");
                var json = CapabilitiesCommand.SerializeManifest(item.Manifest);
                File.WriteAllText(path, json);

                var roundTrip = CapabilitiesCommand.DeserializeManifest(File.ReadAllText(path));
                Assert.Equal(item.Manifest.AcrId, roundTrip.AcrId);
                Assert.NotEmpty(roundTrip.ActionKeys);
                if (roundTrip.AcrId is "ai.bard" or "ai.mch" or "ai.war" or "ai.whm")
                    Assert.NotEmpty(roundTrip.CommandNames);
                Assert.Contains(FrameworkBurst.Enable, roundTrip.MutationKeys);
                Assert.Contains(FrameworkBurst.Disable, roundTrip.MutationKeys);
            }
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Theory]
    [InlineData("L1")]
    [InlineData("L2")]
    [InlineData("L3")]
    [InlineData("L4")]
    [InlineData("L5")]
    [InlineData("all")]
    public void ValidEncounterAndJobPassEveryValidationLevel(string level)
    {
        var tempDir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(tempDir, "bard");
            var reportPath = Path.Combine(tempDir, "report.json");

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = level,
                JsonReportPath = reportPath,
            });

            Assert.True(report.Passed, report.Summary + " | " + string.Join("; ", report.Findings.Select(static f => $"{f.Code}:{f.Message}")));
            Assert.DoesNotContain(report.Findings, static f => f.Severity == ValidationSeverity.Error);
            Assert.True(File.Exists(reportPath));

            using var jsonDoc = JsonDocument.Parse(File.ReadAllText(reportPath));
            Assert.True(jsonDoc.RootElement.GetProperty("passed").GetBoolean());
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L1RejectsEncounterHashMismatch()
    {
        var tempDir = CreateTempDir();
        try
        {
            var (encPath, jobPath, jobDoc) = CreateValidPair(tempDir, "bard");
            var brokenJob = jobDoc with { EncounterHash = "0000000000000000" };
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(brokenJob));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L1",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L1 && f.Code == "L1-ENCOUNTER-HASH-MISMATCH");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L1RequiresCompanionPhaseGraphForPhaseBoundScopes()
    {
        var tempDir = CreateTempDir();
        try
        {
            // 无 phaseGraph 的副本轴：phaseBound 引用不到任何阶段代次，L1 必须拒绝这条永不可能满足的形状。
            var plainPath = Path.Combine(tempDir, "phase-bound-plain.encounter.json");
            File.WriteAllText(plainPath, """
                {"schemaVersion":4,"kind":"encounter","id":"phase-bound-plain","title":"Plain","territoryId":777,
                 "schedule":{"lengthMs":60000,"segments":[],"targets":[],"dotBlacklist":[],"events":[]}}
                """);
            var plainJobPath = Path.Combine(tempDir, "phase-bound-plain.job.json");
            File.WriteAllText(plainJobPath, PhaseBoundJobJson("phase-bound-plain", ScheduleHash(plainPath)));

            var rejected = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = plainPath,
                JobPath = plainJobPath,
                Level = "L1",
            });

            Assert.False(rejected.Passed);
            Assert.Contains(rejected.Findings, static f =>
                f.Level == ValidationLevel.L1
                && f.Code == "L1-JOB-SCHEMA"
                && f.Message.Contains("phaseBound", StringComparison.Ordinal));

            // 同一份职业轴配上带 phaseGraph 的副本轴即可通过：阶段绑定才是可满足的。
            var graphPath = Path.Combine(tempDir, "phase-bound-graph.encounter.json");
            File.WriteAllText(graphPath, """
                {"schemaVersion":4,"kind":"encounter","id":"phase-bound-graph","title":"Graph","territoryId":777,
                 "schedule":{"lengthMs":60000,"segments":[],"targets":[],"dotBlacklist":[],"events":[],
                   "phaseGraph":{"initialPhaseId":"p1","phases":[{"id":"p1"}]}}}
                """);
            var graphJobPath = Path.Combine(tempDir, "phase-bound-graph.job.json");
            File.WriteAllText(graphJobPath, PhaseBoundJobJson("phase-bound-graph", ScheduleHash(graphPath)));

            var accepted = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = graphPath,
                JobPath = graphJobPath,
                Level = "L1",
            });

            Assert.True(accepted.Passed, accepted.Summary);
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void StrategyComposerRequiresCompanionPhaseGraphForPhaseBoundScopes()
    {
        const string strategy = """
            {"schemaVersion":4,"kind":"job","id":"bard-phase-bound","acrId":"ai.bard","encounterId":"phase-bound-compose",
             "root":{"kind":"scope","timeoutMs":4000,"phaseBound":true,"children":[
            {"kind":"wait","condition":{"kind":"phase","fact":"PhaseId","op":"Equal","value":"p1" } } ] } }
            """;

        var withoutGraph = new TimelineSchedule(60_000, [], [], [], [], []);
        var rejection = Assert.Throws<FormatException>(
            () => StrategyComposer.Compose("phase-bound-compose", withoutGraph, strategy));
        Assert.Contains("phaseBound", rejection.Message, StringComparison.Ordinal);

        var withGraph = new TimelineSchedule(
            60_000,
            [],
            [],
            [],
            [],
            [],
            new TimelinePhaseGraph("p1", [new TimelinePhase("p1", null, null, [], [], [], [])]));
        var composed = StrategyComposer.Compose("phase-bound-compose", withGraph, strategy);
        Assert.Contains("\"phaseBound\": true", composed, StringComparison.Ordinal);
    }

    [Fact]
    public void L2RejectsUnreachableDeadPhase()
    {
        var tempDir = CreateTempDir();
        try
        {
            var p1 = new TimelinePhase("p1", "Main", null, [], [], [], []);
            var orphan = new TimelinePhase("orphan", "Dead Phase", null, [], [], [], []);
            var enc = BuildEncounter("unreachable", 60_000, new TimelinePhaseGraph("p1", [p1, orphan]));

            var encPath = Path.Combine(tempDir, "unreachable.encounter.json");
            File.WriteAllText(encPath, MultiLogPhaseAnalyzer.SerializeEncounterJson(enc));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                Level = "L2",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L2 && f.Code == "L2-UNREACHABLE-PHASE");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L2RejectsInescapableCycle()
    {
        var tempDir = CreateTempDir();
        try
        {
            var p1 = new TimelinePhase("p1", "Start", null, [], [], [new("a", TimelinePhaseTrigger.Time(10_000))], []);
            var a = new TimelinePhase("a", "Loop A", null, [], [], [new("b", TimelinePhaseTrigger.Time(10_000))], [], reentrant: true);
            var b = new TimelinePhase("b", "Loop B", null, [], [], [new("a", TimelinePhaseTrigger.Time(10_000))], [], reentrant: true);
            var enc = BuildEncounter("cycle", 60_000, new TimelinePhaseGraph("p1", [p1, a, b]));

            var encPath = Path.Combine(tempDir, "cycle.encounter.json");
            File.WriteAllText(encPath, MultiLogPhaseAnalyzer.SerializeEncounterJson(enc));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                Level = "L2",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L2 && f.Code == "L2-INESCAPABLE-CYCLE");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L3RejectsMisspelledCommandName()
    {
        var tempDir = CreateTempDir();
        try
        {
            var (encPath, jobPath, jobDoc) = CreateValidPair(tempDir, "bard");
            var mutated = jobDoc with
            {
                MitigationPlan =
                [
                    jobDoc.MitigationPlan[0] with { Command = "mit.party.troubador_typo" },
                ],
            };
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(mutated));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L3",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L3 && f.Code == "L3-UNKNOWN-COMMAND");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L3BurstWarningsFollowTheRetirementPathRatherThanTheRecoveryShortcut()
    {
        var dir = CreateTempDir();
        try
        {
            var graph = new TimelinePhaseGraph("a", [
                new("a", null, null, [], [], [new("gap", TimelinePhaseTrigger.Time(10000), 3),
                    new("b", TimelinePhaseTrigger.AbilityCast(42))], []),
                new("gap", null, null, [], [], [new("b", TimelinePhaseTrigger.Time(10000))], []),
                new("b", null, null, [new(0, 5000, TimelineWindowFlags.Untargetable)], [], [], []),
            ]);
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(BuildEncounter("gap", 60000, graph));
            var encPath = Path.Combine(dir, "gap.encounter.json");
            var jobPath = Path.Combine(dir, "gap.job.json");
            File.WriteAllText(encPath, encJson);
            var job = JobTimelineGenerator.GenerateFromEncounterJson(encJson, JobProfileLoader.Load("bard"),
                new JobGenerationOptions { EncounterId = "gap" });
            var plan = new BurstPlanDocument { Windows = [new() { StartMs = 10000, EndMs = 15000 }, new() { StartMs = 20000, EndMs = 25000 }] };
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(job with { BurstPlan = plan }));
            var report = TimelineValidatorRunner.Run(new ValidationRequest { EncounterPath = encPath, JobPath = jobPath, Level = "L3" });
            var warning = Assert.Single(report.Findings, f => f.Code == "L3-BURST-DOWNTIME-OVERLAP");
            Assert.Contains("[20000,25000)", warning.Message);
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L3RejectsCooldownConflictAcrossShortestPath()
    {
        var tempDir = CreateTempDir();
        try
        {
            var p1 = new TimelinePhase(
                "p1",
                "Main",
                null,
                [],
                [
                    new TimelineEncounterEvent("rw1", 10_000, 1001, "AoE 1", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                    new TimelineEncounterEvent("rw2", 30_000, 1002, "AoE 2", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                ],
                [],
                []);
            var enc = BuildEncounter("cd-conflict", 60_000, new TimelinePhaseGraph("p1", [p1]));
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            var encPath = Path.Combine(tempDir, "cd-conflict.encounter.json");
            File.WriteAllText(encPath, encJson);

            var profile = JobProfileLoader.Load("bard");
            var jobDoc = JobTimelineGenerator.GenerateFromEncounterJson(encJson, profile, new JobGenerationOptions { EncounterId = "cd-conflict" });
            var conflictJob = jobDoc with
            {
                MitigationPlan =
                [
                    new MitigationPlanEntry { Id = "m1", EventId = "rw1", PhaseId = "p1", OffsetMs = 10_000, LeadMs = 3_000, Command = "mit.party.troubadour", ActionKey = "troubadour" },
                    new MitigationPlanEntry { Id = "m2", EventId = "rw2", PhaseId = "p1", OffsetMs = 30_000, LeadMs = 3_000, Command = "mit.party.troubadour", ActionKey = "troubadour" },
                ],
            };
            var jobPath = Path.Combine(tempDir, "cd-conflict.job.json");
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(conflictJob));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L3",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L3 && f.Code == "L3-CD-CONFLICT");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L3RejectsDamageTypeMismatchWhenPhysicalMitigationTargetsMagicalAoe()
    {
        var tempDir = CreateTempDir();
        try
        {
            var p1 = new TimelinePhase(
                "p1",
                "Main",
                null,
                [],
                [
                    new TimelineEncounterEvent("mag_rw", 15_000, 1001, "Magical Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                ],
                [],
                []);
            var enc = BuildEncounter("dmg-mismatch", 60_000, new TimelinePhaseGraph("p1", [p1]));
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            var encPath = Path.Combine(tempDir, "dmg-mismatch.encounter.json");
            File.WriteAllText(encPath, encJson);

            // 自定义职业档案将技能标记为仅物理有效（Physical），用于验证对 Magical 团伤的 L3 拒收。
            var customProfilePath = Path.Combine(tempDir, "phys-warrior.json");
            File.WriteAllText(customProfilePath, """
                {
                  "acrId": "ai.war",
                  "jobName": "Warrior",
                  "role": "Tank",
                  "mitigationProfile": [
                    {
                      "command": "mit.party.reprisal",
                      "actionKey": "reprisal",
                      "cooldownMs": 60000,
                      "durationMs": 15000,
                      "leadMs": 3000,
                      "scope": "party",
                      "effectiveAgainst": ["Raidwide"],
                      "effectiveDamageTypes": ["Physical"]
                    }
                  ]
                }
                """);

            var warProfile = JobProfileLoader.Load("warrior");
            var jobDoc = JobTimelineGenerator.GenerateFromEncounterJson(encJson, warProfile, new JobGenerationOptions { EncounterId = "dmg-mismatch" });
            var mismatchJob = jobDoc with
            {
                MitigationPlan =
                [
                    new MitigationPlanEntry { Id = "m1", EventId = "mag_rw", PhaseId = "p1", OffsetMs = 15_000, LeadMs = 3_000, Command = "mit.party.reprisal", ActionKey = "reprisal" },
                ],
            };
            var jobPath = Path.Combine(tempDir, "dmg-mismatch.job.json");
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(mismatchJob));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L3",
                ProfileNameOrPath = customProfilePath,
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L3 && f.Code == "L3-DAMAGE-TYPE-MISMATCH");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Theory]
    [InlineData(false, "mit.party.troubadour", null)]
    [InlineData(false, "bard.potion", "L5-UNCONFIRMED-COMMAND")]
    [InlineData(true, "mit.party.troubadour", "L5-SCOPE-COMMAND")]
    [InlineData(false, "bard.set_dot_mode", "L5-SCOPE-COMMAND")]
    public void L5DistinguishesScopeDispatchFromObservedExecution(bool onCooldown, string command, string? failure)
    {
        var dir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(dir, "bard");
            using var enc = JsonDocument.Parse(File.ReadAllText(encPath));
            var schedule = TimelineScheduleReader.Read(enc.RootElement.GetProperty("schedule"), encPath);
            // bard.potion 写入喝药请求并返回 Completed（派发已接受，但未触发行吟确认 -> L5-UNCONFIRMED-COMMAND，acceptedScopeCommands=1）；
            // 冷却中的 mit.party.troubadour（ExecuteDefensive 校验 IsOffCooldownForCommand）与缺参的 bard.set_dot_mode 均直接返回 Rejected（-> L5-SCOPE-COMMAND，acceptedScopeCommands=0）。
            var preUse = onCooldown ? """
                {"kind":"sequence","children":[{"kind":"delay","durationMs":2000},
                 {"kind":"action","actions":[{"kind":"command","name":"mit.party.troubadour"}]}]},
                """ : "";
            var strategy = $$"""
                {"schemaVersion":4,"kind":"job","id":"scope-check","acrId":"ai.bard","encounterId":"valid-sim",
                 "root":{"kind":"parallel","mode":"WaitAll","children":[{{preUse}}
                   {"kind":"sequence","children":[
                    {"kind":"mechanicWindow","phaseId":"p1","actionId":1001,"anchor":"start","widthMs":1000},
                    {"kind":"scope","timeoutMs":4000,"children":[
                        {"kind":"action","actions":[{"kind":"command","name":"{{command}}"}]},
                        {"kind":"confirmed","actionKey":"troubadour"}]}]}]}
                }
                """;
            File.WriteAllText(jobPath, StrategyComposer.Compose("valid-sim", schedule, strategy));
            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath, JobPath = jobPath, Level = "L5", FastSimulation = true,
            });
            if (failure is not null)
            {
                Assert.Contains(report.Findings, f => f.Code == failure);
                Assert.Equal(failure == "L5-UNCONFIRMED-COMMAND" ? 1 : 0, report.Metrics!["normal.acceptedScopeCommands"]);
                if (command == "bard.set_dot_mode")
                    Assert.Contains(report.Findings, static f => f.Code == "L5-MITIGATION-REJECTED");
            }
            else
            {
                Assert.True(report.Passed, report.Summary);
                Assert.Equal(1, report.Metrics!["normal.acceptedScopeCommands"]);
                Assert.Equal(1, report.Metrics["normal.confirmations"]);
            }
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L5DerivesExpectedScopeActionWithoutMitigationPlan()
    {
        var dir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(dir, "bard");
            using var enc = JsonDocument.Parse(File.ReadAllText(encPath));
            var schedule = TimelineScheduleReader.Read(enc.RootElement.GetProperty("schedule"), encPath);
            // 反例：mitigationPlan 为空、命令被拒，旧口径没有任何期望动作可对照，只能报 PASS；
            // 机制窗在 scope 内且确认紧跟命令，形状本身合法，也不会触发 L5-SCOPE-COMMAND/L5-STUCK-WAIT。
            var strategy = """
                {"schemaVersion":4,"kind":"job","id":"scope-empty-plan","acrId":"ai.bard","encounterId":"valid-sim",
                 "mitigationPlan":[],
                 "root":{"kind":"scope","timeoutMs":120000,"children":[
                   {"kind":"mechanicWindow","phaseId":"p1","actionId":1001,"anchor":"start","widthMs":1000},
                   {"kind":"action","actions":[{"kind":"command","name":"bard.set_dot_mode"}]},
                   {"kind":"confirmed","actionKey":"troubadour"}]}
                }
                """;
            File.WriteAllText(jobPath, StrategyComposer.Compose("valid-sim", schedule, strategy));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath, JobPath = jobPath, Level = "L5", FastSimulation = true,
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Code == "L5-MITIGATION-REJECTED");
            Assert.Single(report.Findings, static f => f.Severity == ValidationSeverity.Error);
            Assert.DoesNotContain(report.Findings, static f => f.Code == "L5-SCOPE-COMMAND");
            Assert.DoesNotContain(report.Findings, static f => f.Code == "L5-STUCK-WAIT");
            Assert.Equal(1, report.Metrics!["strategyWatches"]);
            // 确认查询撞上历史裁剪：只暴露未知计数与告警，不能升级成失败或漏确认错误。
            Assert.True(report.Metrics["normal.undecidableConfirmations"] >= 1);
            Assert.Contains(report.Findings, static f =>
                f.Code == "L5-CONFIRMATION-UNDECIDABLE" && f.Severity == ValidationSeverity.Warning);
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L5DiagnosesStrategyCommandsWithoutAWatch()
    {
        var dir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(dir, "bard");
            using var enc = JsonDocument.Parse(File.ReadAllText(encPath));
            var schedule = TimelineScheduleReader.Read(enc.RootElement.GetProperty("schedule"), encPath);
            // 作用域里的命令没有绑定机制窗，无法派生 L5 监控项：L5 必须显式告警 L5-STRATEGY-COMMAND-UNWATCHED，而不是静默通过。
            // 先延时 500ms 让宿主完成首帧采样（ExecuteDefensive 需读取实时帧校验等级与冷却），同时不引入机制窗。
            var strategy = """
                {"schemaVersion":4,"kind":"job","id":"scope-unwatched","acrId":"ai.bard","encounterId":"valid-sim",
                 "root":{"kind":"scope","timeoutMs":4000,"children":[
                   {"kind":"delay","durationMs":500},
                   {"kind":"action","actions":[{"kind":"command","name":"mit.party.troubadour"}]},
                   {"kind":"confirmed","actionKey":"troubadour"}]}
                }
                """;
            File.WriteAllText(jobPath, StrategyComposer.Compose("valid-sim", schedule, strategy));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath, JobPath = jobPath, Level = "L5", FastSimulation = true,
            });

            Assert.True(report.Passed, report.Summary);
            Assert.Contains(report.Findings, static f =>
                f.Code == "L5-STRATEGY-COMMAND-UNWATCHED"
                && f.Severity == ValidationSeverity.Warning
                && f.Message.Contains("mit.party.troubadour", StringComparison.Ordinal));
            Assert.Equal(0, report.Metrics!["strategyWatches"]);
            Assert.Equal(1, report.Metrics["strategyCommandGaps"]);
            Assert.Equal(0, report.Metrics["normal.undecidableConfirmations"]);
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L5ReportsPhaseBoundScopeExitMetric()
    {
        var dir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(dir, "bard");
            using var enc = JsonDocument.Parse(File.ReadAllText(encPath));
            var schedule = TimelineScheduleReader.Read(enc.RootElement.GetProperty("schedule"), encPath);
            // phaseBound 作用域在阶段代次变化时提前结束：原因要作为 L5 轨迹指标暴露，不能混进超时或失败。
            var strategy = """
                {"schemaVersion":4,"kind":"job","id":"scope-phase-bound","acrId":"ai.bard","encounterId":"valid-sim",
                 "root":{"kind":"scope","timeoutMs":120000,"phaseBound":true,"children":[
                   {"kind":"wait","condition":{"kind":"constant","value":"False"}}]}}
                """;
            File.WriteAllText(jobPath, StrategyComposer.Compose("valid-sim", schedule, strategy));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath, JobPath = jobPath, Level = "L5", FastSimulation = true,
            });

            Assert.True(report.Passed, report.Summary);
            Assert.Equal(1, report.Metrics!["normal.phaseBoundScopeExits"]);
        }
        finally
        {
            DeleteTempDir(dir);
        }
    }

    [Fact]
    public void L5DetectsFastKillStuckWaitAndBranchRegression()
    {
        var tempDir = CreateTempDir();
        try
        {
            // p1 在 HP<70% 时切入 p2（正常击杀约在 36s 切 p2，快杀在 19s 切 p2）：
            // 若作者用单条 sequence 串起 wait(p1@32s) -> wait(p2@5s)，正常击杀能跑通，快杀下 p2@5s 永久卡死！
            var p1 = new TimelinePhase(
                "p1",
                "Phase 1",
                null,
                [],
                [
                    new TimelineEncounterEvent("p1_rw", 10_000, 1001, "P1 Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
                ],
                [new TimelinePhaseTransition("p2", TimelinePhaseTrigger.HpBelow(70f), Priority: 10)],
                []);
            var p2 = new TimelinePhase(
                "p2",
                "Phase 2",
                null,
                [],
                [
                    new TimelineEncounterEvent("p2_rw", 5_000, 1002, "P2 Raidwide", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p2"),
                ],
                [],
                []);

            var enc = BuildEncounter("fastkill-stuck", 120_000, new TimelinePhaseGraph("p1", [p1, p2]));
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            var encPath = Path.Combine(tempDir, "fastkill-stuck.encounter.json");
            File.WriteAllText(encPath, encJson);

            var hash = TimelineScheduleHash.Of(enc.Schedule);
            var stuckJobJson = $$"""
                {
                  "schemaVersion": 4,
                  "kind": "job",
                  "acrId": "ai.bard",
                  "id": "bard-fastkill-stuck",
                  "encounterId": "fastkill-stuck",
                  "encounterHash": "{{hash}}",
                  "root": {
                    "kind": "sequence",
                    "children": [
                      {
                        "kind": "wait",
                        "condition": {
                          "kind": "all",
                          "operands": [
                            { "kind": "phase", "fact": "PhaseId", "op": "Equal", "value": "p1" },
                            { "kind": "phase", "fact": "PhaseElapsedMs", "op": "GreaterOrEqual", "value": 32000 }
                          ]
                        }
                      },
                      { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.natures_minne" } ] },
                      {
                        "kind": "wait",
                        "condition": {
                          "kind": "all",
                          "operands": [
                            { "kind": "phase", "fact": "PhaseId", "op": "Equal", "value": "p2" },
                            { "kind": "phase", "fact": "PhaseElapsedMs", "op": "GreaterOrEqual", "value": 5000 }
                          ]
                        }
                      },
                      { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.troubadour" } ] }
                    ]
                  }
                }
                """;
            var jobPath = Path.Combine(tempDir, "fastkill-stuck.job.json");
            File.WriteAllText(jobPath, stuckJobJson);

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L5",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L5 && f.Code == "L5-STUCK-WAIT");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L5DetectsBranchRegressionAndCooldownRejectionAcrossBranches()
    {
        var tempDir = CreateTempDir();
        try
        {
            var pre = new TimelinePhase(
                "pre",
                "Pre",
                null,
                [],
                [],
                [
                    new TimelinePhaseTransition("b1", TimelinePhaseTrigger.AbilityCast(101), Priority: 10),
                    new TimelinePhaseTransition("b2", TimelinePhaseTrigger.AbilityCast(102), Priority: 5),
                ],
                []);
            var b1 = new TimelinePhase(
                "b1",
                "Branch 1",
                null,
                [],
                [new TimelineEncounterEvent("b1_rw", 8_000, 1001, "B1 AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "b1")],
                [new TimelinePhaseTransition("b2", TimelinePhaseTrigger.Time(15_000), Priority: 10)],
                []);
            var b2 = new TimelinePhase(
                "b2",
                "Branch 2",
                null,
                [],
                [new TimelineEncounterEvent("b2_rw", 8_000, 1002, "B2 AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "b2")],
                [],
                []);

            var enc = BuildEncounter("branch-reg", 60_000, new TimelinePhaseGraph("pre", [pre, b1, b2]));
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            var encPath = Path.Combine(tempDir, "branch-reg.encounter.json");
            File.WriteAllText(encPath, encJson);

            var hash = TimelineScheduleHash.Of(enc.Schedule);
            var warJobJson = $$"""
                {
                  "schemaVersion": 4,
                  "kind": "job",
                  "acrId": "ai.war",
                  "id": "war-branch-reg",
                  "encounterId": "branch-reg",
                  "encounterHash": "{{hash}}",
                  "mitigationPlan": [
                    { "id": "m1", "eventId": "b1_rw", "phaseId": "b1", "offsetMs": 8000, "leadMs": 3000, "command": "mit.party.reprisal", "actionKey": "reprisal" },
                    { "id": "m2", "eventId": "b2_rw", "phaseId": "b2", "offsetMs": 8000, "leadMs": 3000, "command": "mit.party.reprisal", "actionKey": "reprisal" }
                  ]
                }
                """;
            var jobPath = Path.Combine(tempDir, "branch-reg.job.json");
            File.WriteAllText(jobPath, warJobJson);

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L5",
            });

            Assert.False(report.Passed);
            Assert.Contains(report.Findings, static f => f.Level == ValidationLevel.L5 && f.Code == "L5-MITIGATION-REJECTED");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void ValidatorCliSupportsExportCapabilitiesAndValidateSubcommandExitCodes()
    {
        var tempDir = CreateTempDir();
        try
        {
            var cliDll = ResolveValidatorCliDll();
            var capsDir = Path.Combine(tempDir, "caps");

            var (exportCode, exportOut, exportErr) = RunCli(cliDll, $"export-capabilities --out-dir \"{capsDir}\"");
            Assert.True(exportCode == 0, $"export-capabilities failed ({exportCode}): {exportOut}\n{exportErr}");
            Assert.True(File.Exists(Path.Combine(capsDir, "acr-capabilities.ai.bard.json")));
            Assert.True(File.Exists(Path.Combine(capsDir, "acr-capabilities.ai.war.json")));

            var (encPath, jobPath, jobDoc) = CreateValidPair(tempDir, "warrior");
            var reportPath = Path.Combine(tempDir, "cli-report.json");
            var (valCode, valOut, valErr) = RunCli(
                cliDll,
                $"validate --level=all --encounter \"{encPath}\" --job \"{jobPath}\" --capabilities \"{capsDir}\" --json \"{reportPath}\"");
            Assert.True(valCode == 0, $"validate failed ({valCode}): {valOut}\n{valErr}");
            Assert.True(File.Exists(reportPath));

            // 破坏哈希后 CLI validate 必须返回退出码 1。
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(jobDoc with { EncounterHash = "deadbeef00000000" }));
            var (failCode, _, _) = RunCli(cliDll, $"validate --level=L1 --encounter \"{encPath}\" --job \"{jobPath}\"");
            Assert.Equal(1, failCode);

            // 缺失文件必须返回退出码 2。
            var (missingCode, _, _) = RunCli(cliDll, $"validate --level=L1 --encounter \"{Path.Combine(tempDir, "missing.json")}\"");
            Assert.Equal(2, missingCode);
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    [Trait("suite", "slow")]
    public void L4AndAllLevelsPassWithControlledCSharpScriptsIncludingCheatsheetExamples()
    {
        var tempDir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(tempDir, "bard");
            var scriptsDir = Path.Combine(tempDir, "scripts");
            Directory.CreateDirectory(scriptsDir);

            const string partyVarianceScript = """
                using AEAssist4.CombatRoutine.Contracts;

                namespace TimelineScripts;

                public sealed class PartyVarianceMitigation : ITimelineScript
                {
                    private long _lastMitMs = long.MinValue;

                    public void OnFightStart(ITimelineScriptContext context)
                    {
                        _lastMitMs = long.MinValue;
                    }

                    public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }

                    public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
                    {
                        var party = frame.Party.Span;
                        if (party.Length < 2)
                            return;

                        double minRatio = 1.0;
                        double maxRatio = 0.0;
                        int injuredCount = 0;

                        for (int i = 0; i < party.Length; i++)
                        {
                            ref readonly var member = ref party[i];
                            if (member.IsDead == true || member.CurrentHp is not { } cur || member.MaxHp is not (> 0 and var max))
                                continue;

                            double ratio = (double)cur / max;
                            if (ratio < minRatio) minRatio = ratio;
                            if (ratio > maxRatio) maxRatio = ratio;
                            if (ratio < 0.70) injuredCount++;
                        }

                        double spread = maxRatio - minRatio;
                        long nowMs = context.CombatElapsedMs;
                        if (injuredCount >= 2 && spread >= 0.25 && (_lastMitMs == long.MinValue || nowMs - _lastMitMs >= 90_000))
                        {
                            _lastMitMs = nowMs;
                            context.InvokeCommand("mit.party.troubadour");
                            context.LogInfo("Triggered party mitigation on uneven HP spread.");
                        }
                    }

                    public void OnFightEnd(ITimelineScriptContext context) { }
                }
                """;

            const string debuffUtilityScript = """
                using AEAssist4.CombatRoutine.Contracts;

                namespace TimelineScripts;

                public sealed class DebuffUtilityHook : ITimelineScript
                {
                    private const uint TargetDebuffStatusId = 1001;

                    public void OnFightStart(ITimelineScriptContext context) { }
                    public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
                    public void OnFrame(in CombatFrame frame, ITimelineScriptContext context) { }
                    public void OnFightEnd(ITimelineScriptContext context) { }

                    public bool EvaluateCondition(string name, in CombatFrame frame, ITimelineScriptContext context)
                    {
                        if (name != "HasCriticalDebuff")
                            return false;

                        var statuses = frame.Statuses.Span;
                        for (int i = 0; i < statuses.Length; i++)
                        {
                            ref readonly var st = ref statuses[i];
                            if (st.StatusId == TargetDebuffStatusId && st.RemainingMs >= 1_500)
                                return true;
                        }
                        return false;
                    }

                    public void ExecuteAction(string name, in CombatFrame frame, ITimelineScriptContext context)
                    {
                        if (name == "TriggerCleanseAndHoldBurst")
                            context.InvokeCommand("util.cleanse.wardens_paean");
                    }
                }
                """;

            File.WriteAllText(Path.Combine(scriptsDir, "PartyVarianceMitigation.cs"), partyVarianceScript);
            File.WriteAllText(Path.Combine(scriptsDir, "DebuffUtilityHook.cs"), debuffUtilityScript);

            // 为已有 .job.json 挂载 scripts[] 与 script 条件/动作规则。
            using var jobDocJson = JsonDocument.Parse(File.ReadAllText(jobPath));
            var jobObj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(jobDocJson.RootElement.GetRawText())!;
            jobObj["scripts"] = JsonDocument.Parse("""["scripts/PartyVarianceMitigation.cs","scripts/DebuffUtilityHook.cs"]""").RootElement.Clone();
            jobObj["rules"] = JsonDocument.Parse("""
                [
                  {
                    "when": { "kind": "script", "entry": "HasCriticalDebuff" },
                    "then": [ { "kind": "script", "entry": "TriggerCleanseAndHoldBurst" } ],
                    "repeat": "cooldown",
                    "cooldownMs": 45000
                  }
                ]
                """).RootElement.Clone();
            File.WriteAllText(jobPath, JsonSerializer.Serialize(jobObj, new JsonSerializerOptions { WriteIndented = true }));

            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "all",
            });

            Assert.True(report.Passed, report.Summary + " | " + string.Join("; ", report.Findings.Select(static f => $"{f.Code}:{f.Message}")));
            Assert.Equal(["L1", "L2", "L3", "L4", "L5"], report.Levels.Select(static l => l.Level).ToArray());
            Assert.NotNull(report.Metrics);
            Assert.Equal(2.0, report.Metrics!["l4ScriptCount"]);
            Assert.Equal(1.0, report.Metrics["l4AlcUnloaded"]);
            Assert.True(report.Metrics["l4AvgFrameMs"] < TimelineL4Validator.MaxAverageFrameMs);

            var cliDll = ResolveValidatorCliDll();
            var (cliCode, cliOut, cliErr) = RunCli(cliDll, $"validate --level=all --encounter \"{encPath}\" --job \"{jobPath}\"");
            Assert.True(cliCode == 0, $"CLI validate --level=all failed ({cliCode}): {cliOut}\n{cliErr}");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L4RejectsForbiddenApiAndRuntimeExceptions()
    {
        var tempDir = CreateTempDir();
        try
        {
            var (encPath, jobPath, _) = CreateValidPair(tempDir, "bard");
            var scriptsDir = Path.Combine(tempDir, "scripts");
            Directory.CreateDirectory(scriptsDir);

            using var jobDocJson = JsonDocument.Parse(File.ReadAllText(jobPath));
            var jobObj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(jobDocJson.RootElement.GetRawText())!;
            jobObj["scripts"] = JsonDocument.Parse("""["scripts/Bad.cs"]""").RootElement.Clone();
            File.WriteAllText(jobPath, JsonSerializer.Serialize(jobObj, new JsonSerializerOptions { WriteIndented = true }));

            // 1. 禁止 API 触发 L4-SCRIPT-SECURITY。
            File.WriteAllText(Path.Combine(scriptsDir, "Bad.cs"), """
                using System.IO;
                using AEAssist4.CombatRoutine.Contracts;
                public sealed class Bad : ITimelineScript
                {
                    public void OnFightStart(ITimelineScriptContext c) { _ = File.Exists("x"); }
                    public void OnPhaseEnter(string p, ITimelineScriptContext c) { }
                    public void OnFrame(in CombatFrame f, ITimelineScriptContext c) { }
                    public void OnFightEnd(ITimelineScriptContext c) { }
                }
                """);

            var secReport = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L4",
            });
            Assert.False(secReport.Passed);
            Assert.Contains(secReport.Findings, static f => f.Level == ValidationLevel.L4 && f.Code == "L4-SCRIPT-SECURITY");

            // 2. 运行期异常触发 L4-RUNTIME-EXCEPTION。
            File.WriteAllText(Path.Combine(scriptsDir, "Bad.cs"), """
                using System;
                using AEAssist4.CombatRoutine.Contracts;
                public sealed class Bad : ITimelineScript
                {
                    public void OnFightStart(ITimelineScriptContext c) { }
                    public void OnPhaseEnter(string p, ITimelineScriptContext c) { }
                    public void OnFrame(in CombatFrame f, ITimelineScriptContext c) { throw new InvalidOperationException("bad frame"); }
                    public void OnFightEnd(ITimelineScriptContext c) { }
                }
                """);

            var runtimeReport = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L4",
            });
            Assert.True(runtimeReport.Passed == false && runtimeReport.Findings.Any(static f => f.Level == ValidationLevel.L4 && f.Code == "L4-RUNTIME-EXCEPTION"));
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void L3ValidatesThirtyUseTwoChargeGroupWithinBudget()
    {
        var tempDir = CreateTempDir();
        try
        {
            const int phaseCount = 15;
            var phases = new List<TimelinePhase>(phaseCount);
            for (var i = 0; i < phaseCount; i++)
            {
                var transitions = i + 1 < phaseCount
                    ? new List<TimelinePhaseTransition>
                    {
                        new($"p{i + 1}", TimelinePhaseTrigger.Time(70_000), Priority: 1),
                        new($"p{i + 1}", TimelinePhaseTrigger.HpBelow(Math.Max(5f, 95f - i * 6f)), Priority: 2),
                    }
                    : [];
                var events = new List<TimelineEncounterEvent>
                {
                    new($"tb_{i}_a", 10_000, (uint)(2000 + i * 2), "Buster A", 3_000, 3_000, TimelineEncounterEventKind.TankBuster, TimelineDamageType.Physical, TimelineEventSeverity.High, $"p{i}"),
                    new($"tb_{i}_b", 45_000, (uint)(2001 + i * 2), "Buster B", 3_000, 3_000, TimelineEncounterEventKind.TankBuster, TimelineDamageType.Physical, TimelineEventSeverity.High, $"p{i}"),
                };
                phases.Add(new TimelinePhase($"p{i}", $"Phase {i}", null, [], events, transitions, []));
            }

            var enc = BuildEncounter("bench-2charge", phaseCount * 70_000L, new TimelinePhaseGraph("p0", phases));
            var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
            var encPath = Path.Combine(tempDir, "bench-2charge.encounter.json");
            File.WriteAllText(encPath, encJson);

            var profile = JobProfileLoader.Load("whitemage");
            var jobDoc = JobTimelineGenerator.GenerateFromEncounterJson(encJson, profile, new JobGenerationOptions { EncounterId = "bench-2charge" });
            var jobPath = Path.Combine(tempDir, "bench-2charge.job.json");
            File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(jobDoc));

            var sw = Stopwatch.StartNew();
            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = "L3",
            });
            sw.Stop();

            Assert.True(report.Passed, string.Join("; ", report.Findings.Select(f => $"{f.Code}:{f.Message}")));
            Assert.True(sw.ElapsedMilliseconds < 500, $"L3 validation took {sw.ElapsedMilliseconds}ms (>= 500ms budget).");
        }
        finally
        {
            DeleteTempDir(tempDir);
        }
    }

    private static (string EncPath, string JobPath, JobTimelineDocument JobDoc) CreateValidPair(string dir, string profileName)
    {
        var p1 = new TimelinePhase(
            "p1",
            "Phase 1",
            null,
            [],
            [
                new TimelineEncounterEvent("p1_rw", 8_000, 1001, "Opening AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p1"),
            ],
            [new TimelinePhaseTransition("p2", TimelinePhaseTrigger.HpBelow(75f), Priority: 10)],
            []);
        var p2 = new TimelinePhase(
            "p2",
            "Phase 2",
            null,
            [],
            [
                new TimelineEncounterEvent("p2_rw", 6_000, 1002, "Second AoE", 3000, 3000, TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High, "p2"),
            ],
            [],
            []);

        var enc = BuildEncounter("valid-sim", 60_000, new TimelinePhaseGraph("p1", [p1, p2]));
        var encJson = MultiLogPhaseAnalyzer.SerializeEncounterJson(enc);
        var encPath = Path.Combine(dir, "valid-sim.encounter.json");
        File.WriteAllText(encPath, encJson);

        var profile = JobProfileLoader.Load(profileName);
        var jobDoc = JobTimelineGenerator.GenerateFromEncounterJson(encJson, profile, new JobGenerationOptions { EncounterId = "valid-sim" });
        var jobPath = Path.Combine(dir, "valid-sim.job.json");
        File.WriteAllText(jobPath, JobTimelineSerializer.Serialize(jobDoc));
        return (encPath, jobPath, jobDoc);
    }

    // 只要 scope 带 phaseBound，它的可满足性完全取决于配套副本轴是否真有阶段图。
    private static string PhaseBoundJobJson(string encounterId, string encounterHash) => $$"""
        {"schemaVersion":4,"kind":"job","acrId":"ai.bard","id":"bard-phase-bound","encounterId":"{{encounterId}}",
         "encounterHash":"{{encounterHash}}",
         "root":{"kind":"scope","timeoutMs":4000,"phaseBound":true,"children":[
           {"kind":"wait","condition":{"kind":"phase","fact":"PhaseId","op":"Equal","value":"p1" } } ] } }
        """;

    private static string ScheduleHash(string encounterPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(encounterPath));
        return TimelineScheduleHash.Of(TimelineScheduleReader.Read(doc.RootElement.GetProperty("schedule"), encounterPath));
    }

    private static EncounterGenerationResult BuildEncounter(string id, long lengthMs, TimelinePhaseGraph graph)
    {
        var schedule = new TimelineSchedule(
            lengthMs,
            [],
            [],
            [new TimelineTarget("boss", 19287, TimelineTargetRole.Focus, 0, null, [], 54321, "Boss")],
            [],
            [],
            graph);
        return new EncounterGenerationResult(id, id, 1228, 992, 101, 73, "7.5", schedule, [], []);
    }

    private static string ResolveValidatorCliDll()
    {
        var cursor = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
        {
            var candidate = Path.Combine(cursor, "Output", "Tools", "Timeline.Validator", "AEAssist4.Timeline.Validator.dll");
            if (File.Exists(candidate))
                return candidate;
            cursor = Path.GetDirectoryName(cursor);
        }

        throw new FileNotFoundException("AEAssist4.Timeline.Validator.dll not found under Output/Tools/Timeline.Validator.");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunCli(string dllPath, string arguments)
    {
        var psi = new ProcessStartInfo("dotnet", $"\"{dllPath}\" {arguments}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "ae-tl-v5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDir(string path)
    {
        if (Directory.Exists(path))
        {
            try { Directory.Delete(path, recursive: true); }
            catch { /* ignore cleanup lock */ }
        }
    }
}
