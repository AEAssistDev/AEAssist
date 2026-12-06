using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 共享 <see cref="TimelineDocumentValidator"/> 的 schema v3 校验测试：
/// 覆盖合法 v3 文档、拒绝 v2、坏 JSON、未知顶层字段、<c>jobGauge</c>/<c>bardGauge</c>、
/// <c>eventKind</c> 字节校验、以及多类型 <c>variable</c>/<c>fact</c>。
/// </summary>
public sealed class TimelineDocumentValidatorTests
{
    [Fact]
    public void AcceptsValidV3TriggerAndScheduleDocumentWithAllValueKinds()
    {
        const string json = """
            {
              "schemaVersion": 3,
              "acrId": "bard",
              "id": "demo-v3",
              "title": "Demo v3",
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
                ]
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
                        { "kind": "event", "eventKind": 1, "dataId": 101, "rejected": false },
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
              "id": "m2s",
              "schemaVersion": 3,
              "title": "Two bosses",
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void RejectsNonV3SchemaVersions(int version)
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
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
              "schemaVersion": 3,
              "acrId": "bard",
              "root": {
                "kind": "wait",
                "condition": { "kind": "jobGauge", "fact": "SoulVoice", "op": "Equal", "value": "50" }
              }
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(nonIntValue, "gauge2.json"));
    }
}
