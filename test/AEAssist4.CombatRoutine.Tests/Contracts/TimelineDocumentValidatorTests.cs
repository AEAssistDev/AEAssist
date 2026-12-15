using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 共享 <see cref="TimelineDocumentValidator"/> 的 schema v4 校验测试：
/// 覆盖合法 v4 文档、拒绝 v3 及更早版本、encounter/job 双格式、坏 JSON、未知顶层字段、
/// 以及 <c>phase</c> / <c>entity</c> / <c>statusByDataId</c> / <c>sourceStatus</c> / <c>event.actorDataId</c> 新条件，
/// 和策略树 <c>scope</c> / <c>confirmed</c> 的可满足形状。
/// </summary>
public sealed class TimelineDocumentValidatorTests
{
    [Fact]
    public void AcceptsValidV4TriggerAndScheduleDocumentWithAllValueKindsAndNewConditions()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "id": "demo-v4",
              "title": "Demo v4",
              "variables": [
                { "name": "flag", "kind": "Bool", "default": true },
                { "name": "count", "kind": "Int64", "default": 42 },
                { "name": "ratio", "kind": "FiniteDouble", "default": 1.25 },
                { "name": "phase", "kind": "Utf8String", "default": "opener" },
                { "name": "window", "kind": "DurationMs", "default": 15000 }
              ],
              "schedule": {
                "lengthMs": 60000,
                "segments": [
                  { "startMs": 10000, "endMs": 15000, "window": "untargetable" }
                ],
                "events": [
                  {
                    "id": "raidwide-1",
                    "offsetMs": 12000,
                    "actionId": 10001,
                    "name": "Opening Raidwide",
                    "castMs": 4000,
                    "impactOffsetMs": 4000,
                    "kind": "Raidwide",
                    "damageType": "Magical",
                    "severity": "High",
                    "skippable": false,
                    "tags": ["mitigate"]
                  }
                ],
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "name": "Phase 1",
                      "transitions": [
                        {
                          "targetPhaseId": "p2",
                          "priority": 10,
                          "trigger": { "kind": "hp-below", "hpPercent": 70 }
                        }
                      ],
                      "syncPoints": [
                        {
                          "expectedOffsetMs": 20000,
                          "windowBeforeMs": 3000,
                          "windowAfterMs": 3000,
                          "trigger": { "kind": "ability-cast", "actionId": 10001 }
                        }
                      ]
                    },
                    {
                      "id": "p2",
                      "name": "Phase 2"
                    }
                  ]
                }
              },
              "root": {
                "kind": "sequence",
                "children": [
                  {
                    "kind": "wait",
                    "condition": {
                      "kind": "all",
                      "operands": [
                        { "kind": "jobGauge", "fact": "SoulVoice", "op": "GreaterOrEqual", "value": 50 },
                        { "kind": "bardGauge", "fact": "Repertoire", "op": "Equal", "value": 3 },
                        { "kind": "phase", "fact": "PhaseId", "op": "Equal", "value": "p2" },
                        { "kind": "phase", "fact": "PhaseElapsedMs", "op": "GreaterOrEqual", "value": 1000 },
                        { "kind": "entity", "bossOnly": true, "fact": "HpPercent", "op": "Less", "value": 70 },
                        { "kind": "statusByDataId", "statusId": 1234, "targetScope": "boss", "minimumRemainingMs": 2000 },
                        { "kind": "sourceStatus", "statusId": 5678, "targetScope": "anyParty", "targetDataId": 999 },
                        { "kind": "event", "eventKind": 1, "dataId": 101, "actorDataId": 19287, "rejected": false },
                        { "kind": "variable", "name": "flag", "op": "Equal", "value": true },
                        { "kind": "variable", "name": "count", "op": "Greater", "valueKind": "Int64", "value": 10 },
                        { "kind": "variable", "name": "ratio", "op": "LessOrEqual", "valueKind": "FiniteDouble", "value": 2.5 },
                        { "kind": "fact", "name": "phase.name", "op": "Equal", "valueKind": "Utf8String", "value": "opener" },
                        { "kind": "fact", "name": "burst.remain", "op": "GreaterOrEqual", "valueKind": "DurationMs", "value": 5000 }
                      ]
                    }
                  },
                  {
                    "kind": "action",
                    "actions": [
                      { "kind": "setting", "mutationKey": "burst.on" },
                      { "kind": "variable", "name": "count", "valueKind": "Int64", "value": 99 },
                      { "kind": "variable", "name": "window", "valueKind": "DurationMs", "value": 2000 }
                    ]
                  }
                ]
              }
            }
            """;

        TimelineDocumentValidator.Validate(json, "demo.json", requireAcrId: true);
        TimelineDocumentValidator.Validate(json, "demo.json", requireAcrId: false);
    }

    [Fact]
    public void AcceptsPureFightScheduleWithoutAcrIdWhenNotRequired()
    {
        const string json = """
            {
              "kind": "encounter",
              "id": "m2s",
              "schemaVersion": 4,
              "title": "Two bosses",
              "territoryId": 1228,
              "contentId": 992,
              "encounter": 102,
              "zone": 73,
              "patch": "7.5",
              "schedule": { "lengthMs": 120000, "segments": [] },
              "layout": { "dummyHost": "boss" },
              "evidence": [],
              "unresolved": []
            }
            """;

        TimelineDocumentValidator.Validate(json, "m2s.json", requireAcrId: false);

        var hostError = Assert.Throws<FormatException>(
            () => TimelineDocumentValidator.Validate(json, "m2s.json", requireAcrId: true));
        Assert.Contains("unknown top-level field", hostError.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AcceptsDualFileJobDocumentWithLoweringPlans()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "ai.bard",
              "id": "bard-m2s",
              "title": "Bard M2S",
              "encounterId": "m2s",
              "encounterHash": "0123456789abcdef",
              "burstPlan": [
                { "startMs": 2000, "endMs": 22000, "mode": "allowed" }
              ],
              "mitigationPlan": [
                { "eventId": "raidwide-1", "leadMs": 3000, "command": "mit.party.troubadour" }
              ],
              "jobResponse": {
                "songAxis": []
              },
              "rules": [
                {
                  "when": { "kind": "entity", "bossOnly": true, "fact": "IsCasting", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "util.anti_kb" } ],
                  "repeat": "cooldown",
                  "cooldownMs": 5000
                }
              ]
            }
            """;

        TimelineDocumentValidator.Validate(json, "bard.job.json", requireAcrId: true);
    }

    [Fact]
    public void AcceptsPhaseBoundScopeAndConfirmationThatImmediatelyFollowsItsCommand()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "ai.mch",
              "encounterId": "m10s",
              "schedule": {
                "lengthMs": 600000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [ { "id": "p1" } ]
                }
              },
              "root": {
                "kind": "sequence",
                "children": [
                  {
                    "kind": "scope",
                    "timeoutMs": 4000,
                    "holdBurst": true,
                    "phaseBound": true,
                    "children": [
                      {
                        "kind": "action",
                        "actions": [ { "kind": "command", "name": "mit.party.tactician" } ]
                      },
                      { "kind": "confirmed", "actionKey": "tactician" }
                    ]
                  }
                ]
              }
            }
            """;

        // 内联 schedule 的阶段图即证明；显式声明 true 同样成立。
        TimelineDocumentValidator.Validate(json, "confirmed.job.json", requireAcrId: true);
        TimelineDocumentValidator.Validate(json, "confirmed.job.json", requireAcrId: true, encounterHasPhaseGraph: true);

        // 作用域内再包一层有序 sequence 仍满足“在 scope 内并紧跟目标 action”。
        const string nested = """
            {
              "schemaVersion": 4,
              "acrId": "ai.mch",
              "root": {
                "kind": "sequence",
                "children": [
                  {
                    "kind": "scope",
                    "timeoutMs": 4000,
                    "children": [
                      {
                        "kind": "sequence",
                        "children": [
                          {
                            "kind": "action",
                            "actions": [ { "kind": "command", "name": "mit.party.tactician" } ]
                          },
                          { "kind": "confirmed", "actionKey": "tactician" }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;
        TimelineDocumentValidator.Validate(nested, "confirmed-nested.job.json", requireAcrId: true);
    }

    [Fact]
    public void RejectsConfirmationOutsideScopeOrWithoutItsTargetActionImmediatelyBefore()
    {
        static void AssertRejected(string root, string expected)
        {
            var json = $$"""
                { "schemaVersion": 4, "acrId": "ai.mch", "root": {{root}} }
                """;
            var error = Assert.Throws<FormatException>(
                () => TimelineDocumentValidator.Validate(json, "confirmed-shape.json"));
            Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        }

        // 作用域外没有超时与阶段边界，确认无法归属到本次尝试。
        AssertRejected(
            """
            { "kind": "sequence", "children": [
              { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.tactician" } ] },
              { "kind": "confirmed", "actionKey": "tactician" }
            ] }
            """,
            "inside a scope");

        // 中间隔着别的节点：确认与目标 action 不是同一次紧邻尝试。
        AssertRejected(
            """
            { "kind": "scope", "timeoutMs": 4000, "children": [
              { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.tactician" } ] },
              { "kind": "delay", "durationMs": 100 },
              { "kind": "confirmed", "actionKey": "tactician" }
            ] }
            """,
            "immediately follow");

        // 作用域首个子节点没有可确认的目标 action。
        AssertRejected(
            """
            { "kind": "scope", "timeoutMs": 4000, "children": [
              { "kind": "confirmed", "actionKey": "tactician" },
              { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.tactician" } ] }
            ] }
            """,
            "immediately follow");

        // 只有命令会记录可匹配的动作尝试；setting/hotkey 不能作为确认目标。
        AssertRejected(
            """
            { "kind": "scope", "timeoutMs": 4000, "children": [
              { "kind": "action", "actions": [ { "kind": "setting", "mutationKey": "burst.on" } ] },
              { "kind": "confirmed", "actionKey": "tactician" }
            ] }
            """,
            "immediately follow");

        // 并行分支不保证 action 先于确认推进。
        AssertRejected(
            """
            { "kind": "scope", "timeoutMs": 4000, "children": [
              { "kind": "parallel", "mode": "WaitAll", "children": [
                { "kind": "action", "actions": [ { "kind": "command", "name": "mit.party.tactician" } ] },
                { "kind": "confirmed", "actionKey": "tactician" }
              ] }
            ] }
            """,
            "parallel");
    }

    [Fact]
    public void RejectsPhaseBoundScopeWithoutEncounterPhaseGraph()
    {
        const string withoutSchedule = """
            {
              "schemaVersion": 4,
              "acrId": "ai.mch",
              "root": {
                "kind": "scope",
                "timeoutMs": 4000,
                "phaseBound": true,
                "children": [ { "kind": "delay", "durationMs": 100 } ]
              }
            }
            """;

        // 调用方明确知道配套副本轴没有阶段图。
        var error = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(
            withoutSchedule, "phasebound.job.json", requireAcrId: true, encounterHasPhaseGraph: false));
        Assert.Contains("phaseGraph", error.Message, StringComparison.Ordinal);

        const string withScheduleWithoutGraph = """
            {
              "schemaVersion": 4,
              "acrId": "ai.mch",
              "schedule": { "lengthMs": 60000 },
              "root": {
                "kind": "scope",
                "timeoutMs": 4000,
                "phaseBound": true,
                "children": [ { "kind": "delay", "durationMs": 100 } ]
              }
            }
            """;

        // 内联 schedule 没有 phaseGraph 时由校验器自行判定并拒绝。
        error = Assert.Throws<FormatException>(
            () => TimelineDocumentValidator.Validate(withScheduleWithoutGraph, "phasebound.job.json"));
        Assert.Contains("phaseGraph", error.Message, StringComparison.Ordinal);

        // 不声明 phaseBound 的作用域不要求阶段图；未知上下文不额外拒绝。
        var unbound = withScheduleWithoutGraph.Replace(
            "\"phaseBound\": true", "\"phaseBound\": false", StringComparison.Ordinal);
        TimelineDocumentValidator.Validate(unbound, "phasebound.job.json");
        TimelineDocumentValidator.Validate(withoutSchedule, "phasebound.job.json");
        TimelineDocumentValidator.Validate(
            withoutSchedule, "phasebound.job.json", requireAcrId: true, encounterHasPhaseGraph: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void RejectsNonV4SchemaVersions(int version)
    {
        var json = $$"""{ "schemaVersion": {{version}}, "acrId": "bard", "schedule": { "lengthMs": 1000 } }""";

        var error = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(json, "old.json"));
        Assert.Contains("schemaVersion", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WrapsMalformedJsonIntoFormatException()
    {
        var error = Assert.Throws<FormatException>(
            () => TimelineDocumentValidator.Validate("{ invalid json", "broken.json"));
        Assert.Contains("invalid JSON", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsUnknownTopLevelField()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "unknownExtra": 123,
              "schedule": { "lengthMs": 1000 }
            }
            """;

        var error = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(json, "extra.json"));
        Assert.Contains("unknownExtra", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsTriggerDocumentMissingAcrId()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "root": { "kind": "delay", "durationMs": 500 }
            }
            """;

        var error = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(json, "no-acr.json"));
        Assert.Contains("acrId", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"Cast\"")]
    [InlineData("-1")]
    [InlineData("256")]
    public void RejectsNonByteEventKind(string eventKindLiteral)
    {
        var json = $$"""
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "event", "eventKind": {{eventKindLiteral}} }
              }
            }
            """;

        var error = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(json, "event.json"));
        Assert.Contains("eventKind", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bool", "123")]
    [InlineData("Int64", "\"abc\"")]
    [InlineData("FiniteDouble", "true")]
    [InlineData("Utf8String", "42")]
    [InlineData("DurationMs", "-10")]
    public void RejectsMismatchedTypedVariableAndFactValues(string valueKind, string badValueLiteral)
    {
        var variableJson = $$"""
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "variable", "name": "x", "op": "Equal", "valueKind": "{{valueKind}}", "value": {{badValueLiteral}} }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(variableJson, "var.json"));

        var factJson = $$"""
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "fact", "name": "f", "op": "Equal", "valueKind": "{{valueKind}}", "value": {{badValueLiteral}} }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(factJson, "fact.json"));
    }

    [Fact]
    public void RejectsJobGaugeWithMissingOperatorOrInvalidValue()
    {
        const string missingOp = """
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "jobGauge", "fact": "SoulVoice", "value": 50 }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(missingOp, "gauge.json"));

        const string nonIntValue = """
            {
              "schemaVersion": 4,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "jobGauge", "fact": "SoulVoice", "op": "Equal", "value": "50" }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(nonIntValue, "gauge2.json"));
    }

    [Fact]
    public void RejectsInvalidPhaseGraphAndDuplicateEventIds()
    {
        const string badTransition = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "schedule": {
                "lengthMs": 60000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "transitions": [
                        { "targetPhaseId": "missing", "trigger": { "kind": "time", "atMs": 5000 } }
                      ]
                    }
                  ]
                }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(badTransition, "bad-trans.json"));

        const string duplicateEvent = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "schedule": {
                "lengthMs": 60000,
                "events": [
                  { "id": "ev1", "offsetMs": 1000, "kind": "Raidwide" },
                  { "id": "ev1", "offsetMs": 2000, "kind": "Raidwide" }
                ]
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(duplicateEvent, "dup-ev.json"));
    }

    [Fact]
    public void PhaseTriggerOccurrenceRoundTripsThroughReaderAndRejectsOutOfRange()
    {
        const string withOccurrence = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "schedule": {
                "lengthMs": 600000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "transitions": [
                        { "targetPhaseId": "p2", "trigger": { "kind": "ability-cast", "actionId": 9917, "occurrence": 2 } }
                      ]
                    },
                    { "id": "p2" }
                  ]
                }
              }
            }
            """;

        TimelineDocumentValidator.Validate(withOccurrence, "occurrence.json");
        using var document = JsonDocument.Parse(withOccurrence);
        var schedule = TimelineScheduleReader.Read(document.RootElement.GetProperty("schedule"), "occurrence.json");
        var transition = Assert.Single(schedule.PhaseGraph!.Phases[0].Transitions);
        Assert.Equal(2, transition.Trigger.Occurrence);
        Assert.Contains("x2", transition.Trigger.Describe(), StringComparison.Ordinal);

        // 单次触发器不写 occurrence，哈希保持一致（既有文档不会因新字段失效）。
        var first = TimelinePhaseTrigger.AbilityCast(9917);
        var explicitFirst = TimelinePhaseTrigger.AbilityCast(9917, occurrence: 1);
        Assert.Equal(first.Occurrence, explicitFirst.Occurrence);

        // 越界的“第 N 次”直接拒绝。
        const string occurrenceOutOfRange = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "schedule": {
                "lengthMs": 600000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "transitions": [
                        { "targetPhaseId": "p2", "trigger": { "kind": "ability-cast", "actionId": 9917, "occurrence": 0 } }
                      ]
                    },
                    { "id": "p2" }
                  ]
                }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(occurrenceOutOfRange, "bad-occurrence.json"));
    }

    [Fact]
    public void FocusLimitUsesOverlappingIntervalsAndKeepsUnknownFieldChecks()
    {
        const string json = """
            {"lengthMs":10000,"targets":[
              {"id":"a","role":"focus","dataId":1,"spawnMs":0},
              {"id":"b","role":"focus","dataId":2,"spawnMs":0,"targetable":[[0,5000]]},
              {"id":"c","role":"focus","dataId":3,"spawnMs":5000}
            ]}
            """;
        using var valid = JsonDocument.Parse(json);
        var schedule = TimelineScheduleReader.Read(valid.RootElement, "focus");
        Assert.Equal(["a", "b", "c"], schedule.Targets.Select(target => target.Id));
        using var overlap = JsonDocument.Parse(json.Replace("[0,5000]", "[0,5001]", StringComparison.Ordinal));
        Assert.Throws<FormatException>(() => TimelineScheduleReader.Read(overlap.RootElement, "focus"));
        using var unexpected = JsonDocument.Parse(json.Replace("\"lengthMs\"", "\"LengthMs\":1,\"lengthMs\"", StringComparison.Ordinal));
        Assert.Throws<FormatException>(() => TimelineScheduleReader.Read(unexpected.RootElement, "focus"));
    }

    [Fact]
    public void ScriptPathRejectsEmbeddedNullAndNormalizesRelativePath()
    {
        Assert.False(TimelineDocumentValidator.TryValidateRelativeScriptPath("scripts/a\0b.cs", out _, out var reason));
        Assert.Equal("script path contains invalid characters", reason);
        Assert.True(TimelineDocumentValidator.TryValidateRelativeScriptPath(@"scripts\./a.cs", out var path, out _));
        Assert.Equal("scripts/a.cs", path);
    }

    [Fact]
    public void EncounterActionIdVariantsRoundTripAndRejectInvalidAliases()
    {
        const string valid = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "schedule": {
                "lengthMs": 600000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    { "id": "p1", "events": [
                      { "id": "branch", "offsetMs": 1000, "actionId": 10, "actionIds": [11, 12], "kind": "mechanic", "tags": ["left", "right"] }
                    ] }
                  ]
                }
              }
            }
            """;

        TimelineDocumentValidator.Validate(valid, "variants.json");
        using var document = JsonDocument.Parse(valid);
        var schedule = TimelineScheduleReader.Read(document.RootElement.GetProperty("schedule"), "variants.json");
        var variant = Assert.Single(schedule.PhaseGraph!.Phases[0].Events);
        Assert.Equal(new uint[] { 11, 12 }, variant.ActionIds);
        Assert.Equal(["left", "right"], variant.Tags);
        Assert.True(variant.MatchesActionId(10));
        Assert.True(variant.MatchesActionId(11));
        Assert.True(variant.MatchesActionId(12));
        Assert.False(variant.MatchesActionId(13));

        var withoutAliases = valid.Replace(", \"actionIds\": [11, 12]", "", StringComparison.Ordinal);
        using var legacyDocument = JsonDocument.Parse(withoutAliases);
        var legacySchedule = TimelineScheduleReader.Read(legacyDocument.RootElement.GetProperty("schedule"), "legacy.json");
        Assert.NotEqual(TimelineScheduleHash.Of(legacySchedule), TimelineScheduleHash.Of(schedule));
        var reversed = valid.Replace("[11, 12]", "[12, 11]", StringComparison.Ordinal);
        using var reversedDocument = JsonDocument.Parse(reversed);
        var reversedSchedule = TimelineScheduleReader.Read(reversedDocument.RootElement.GetProperty("schedule"), "reversed.json");
        Assert.Equal(TimelineScheduleHash.Of(schedule), TimelineScheduleHash.Of(reversedSchedule));

        foreach (var aliases in new[] { "[0]", "[10]", "[11, 11]", "[\"11\"]" })
        {
            var invalid = valid.Replace("[11, 12]", aliases, StringComparison.Ordinal);
            Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(invalid, "bad-variants.json"));
        }
    }
}
