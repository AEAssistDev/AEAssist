using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴独立选敌规则：JSON 解析、严格校验、数量/深度上限与哈希参与。
public sealed class TimelineTargetRuleContractsTests
{
    [Fact]
    public void ReadsRulesWithIndependentConditionsWeightsPhasesAndWindow()
    {
        var doc = Document(
            """
            [
              {
                "id": "focus-adds",
                "weight": 60,
                "exclude": false,
                "phases": ["p1"],
                "window": [1000, 9000],
                "driftMs": 200,
                "when": {
                  "all": [
                    { "kind": "inEnemyList" },
                    { "kind": "dataId", "in": [101, 102] },
                    { "kind": "hpPercent", "lte": 30 },
                    { "any": [
                      { "kind": "status", "id": 1234, "minStacks": 1, "maxStacks": 3, "minRemainingMs": 500, "on": "target" },
                      { "kind": "distance", "lte": 10 }
                    ] }
                  ]
                }
              },
              {
                "id": "not-ignored",
                "exclude": true,
                "when": { "not": { "kind": "marker", "ignore": true } }
              }
            ]
            """,
            phaseGraph: """{ "initialPhaseId": "p1", "phases": [ { "id": "p1" }, { "id": "p2" } ] }""");

        TimelineDocumentValidator.Validate(doc, "rules.encounter.json");
        var schedule = ReadSchedule(doc);
        Assert.Equal(2, schedule.TargetRules.Count);

        var focus = schedule.TargetRules[0];
        Assert.Equal("focus-adds", focus.Id);
        Assert.Equal(60, focus.Weight);
        Assert.False(focus.Exclude);
        Assert.Equal(["p1"], focus.Phases);
        Assert.Equal(1000, focus.WindowStartMs);
        Assert.Equal(9000, focus.WindowEndMs);
        Assert.Equal(200, focus.DriftMs);
        var all = focus.When!;
        Assert.NotNull(all);
        Assert.Equal(TargetRuleConditionKind.All, all.Kind);
        Assert.Equal(4, all.Children.Count);
        Assert.Equal(TargetRuleConditionKind.InEnemyList, all.Children[0].Kind);
        Assert.Equal([101u, 102u], all.Children[1].Ids);
        Assert.Equal(30, all.Children[2].Lte);
        var any = all.Children[3];
        Assert.Equal(TargetRuleConditionKind.Any, any.Kind);
        Assert.Equal(2, any.Children.Count);
        var status = any.Children[0];
        Assert.Equal(TargetRuleConditionKind.Status, status.Kind);
        Assert.Equal(1234u, status.Value);
        Assert.Equal(1, status.MinStacks);
        Assert.Equal(3, status.MaxStacks);
        Assert.Equal(500, status.MinRemainingMs);
        Assert.Equal(TargetRuleStatusScope.Target, status.StatusScope);
        Assert.Equal(10, any.Children[1].Lte);

        var ignored = schedule.TargetRules[1];
        Assert.True(ignored.Exclude);
        Assert.Equal(0, ignored.Weight);
        Assert.Equal(TargetRuleConditionKind.Not, ignored.When!.Kind);
        var marker = Assert.Single(ignored.When.Children);
        Assert.Equal(TargetRuleConditionKind.Marker, marker.Kind);
        Assert.True(marker.Flag);
    }

    [Fact]
    public void RulesParticipateInScheduleHashOnlyWhenNonEmpty()
    {
        var without = ReadSchedule(Document("[]", phaseGraph: null));
        var empty = ReadSchedule(Document("[]", phaseGraph: null));
        Assert.Equal(TimelineScheduleHash.Of(without), TimelineScheduleHash.Of(empty));

        var rules = ReadSchedule(Document(
            """[ { "id": "prefer", "weight": 60, "when": { "kind": "dataId", "value": 101 } } ]""",
            phaseGraph: null));
        Assert.NotEqual(TimelineScheduleHash.Of(without), TimelineScheduleHash.Of(rules));

        var sameRuleDifferentWeight = ReadSchedule(Document(
            """[ { "id": "prefer", "weight": 61, "when": { "kind": "dataId", "value": 101 } } ]""",
            phaseGraph: null));
        Assert.NotEqual(TimelineScheduleHash.Of(rules), TimelineScheduleHash.Of(sameRuleDifferentWeight));
    }

    [Fact]
    public void RejectsUnknownFieldsAndConditionKinds()
    {
        AssertFormatError("""[ { "id": "a", "weight": 10, "unknown": true } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "kind": "healthPick" } } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "kind": "status", "id": 1234, "extra": 1 } } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "all": [ { "kind": "inEnemyList" } ], "any": [] } } ]""");
    }

    [Fact]
    public void RejectsInvalidWeightsWindowsPhasesAndDuplicates()
    {
        AssertFormatError("""[ { "id": "a", "weight": 10001 } ]""");
        AssertFormatError("""[ { "id": "a", "weight": -10001 } ]""");
        AssertFormatError("""[ { "id": "a", "window": [10, 10] } ]""");
        AssertFormatError("""[ { "id": "a", "window": [10] } ]""");
        AssertFormatError("""[ { "id": "a" }, { "id": "a" } ]""");
        AssertFormatError("""[ { "id": "a", "phases": ["missing"] } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "kind": "hpPercent", "gte": 101 } } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "kind": "marker", "attack": 9 } } ]""");
        AssertFormatError("""[ { "id": "a", "when": { "kind": "casting" } } ]""");
    }

    [Fact]
    public void RejectsTooManyRulesLeavesAndExcessiveNesting()
    {
        var rules = string.Join(",", Enumerable.Range(0, TimelineTargetRule.MaxRules + 1)
            .Select(index => $$"""{ "id": "r{{index}}", "weight": 1 }"""));
        AssertFormatError($"[{rules}]");

        var leaves = string.Join(",", Enumerable.Range(0, TimelineTargetRule.MaxLeafConditions + 1)
            .Select(_ => """{ "kind": "inEnemyList" }"""));
        AssertFormatError($$"""[ { "id": "a", "when": { "any": [ {{leaves}} ] } } ]""");

        AssertFormatError("""[ { "id": "a", "when": { "all": [ { "all": [ { "all": [ { "all": [ { "kind": "inEnemyList" } ] } ] } ] } ] } } ]""");
    }

    [Fact]
    public void RuleActivationRequiresMatchingPhaseAndHalfOpenWindow()
    {
        var rule = new TimelineTargetRule("prefer", 10, phases: ["p1"], windowStartMs: 1_000, windowEndMs: 2_000, driftMs: 100);

        Assert.True(rule.IsActive("p1", 1_500));
        Assert.False(rule.IsActive("p2", 1_500));
        Assert.False(rule.IsActive(null, 1_500));
        Assert.True(rule.IsActive("p1", 900));
        Assert.False(rule.IsActive("p1", 899));
        Assert.True(rule.IsActive("p1", 2_099));
        Assert.False(rule.IsActive("p1", 2_100));
        Assert.False(rule.IsActive("p1", null));
    }

    private static void AssertFormatError(string targetRules)
    {
        var doc = Document(targetRules, phaseGraph: """{ "initialPhaseId": "p1", "phases": [ { "id": "p1" } ] }""");
        var exception = Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(doc, "rules.encounter.json"));
        Assert.NotEmpty(exception.Message);
    }

    private static string Document(string targetRules, string? phaseGraph) =>
        $$"""
        {
          "schemaVersion": 4,
          "kind": "encounter",
          "id": "rule-test",
          "schedule": {
            "lengthMs": 120000,
            {{(phaseGraph is null ? string.Empty : $"\"phaseGraph\": {phaseGraph},")}}
            "targetRules": {{targetRules}}
          }
        }
        """;

    private static TimelineSchedule ReadSchedule(string doc)
    {
        using var json = JsonDocument.Parse(doc);
        return TimelineScheduleReader.Read(json.RootElement.GetProperty("schedule"), "rules.encounter.json");
    }
}
