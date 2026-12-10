using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>职业轴爆发计划窗条目（完全兼容 <c>TimelineDocumentValidator</c> 与 <c>TimelineJobLowering</c>）。</summary>
public sealed record BurstPlanWindowEntry
{
    [JsonPropertyName("startMs")]
    public long StartMs { get; init; }

    [JsonPropertyName("endMs")]
    public long EndMs { get; init; }

    [JsonPropertyName("mode")]
    public string Mode { get; init; } = "allowed";

    [JsonPropertyName("phaseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhaseId { get; init; }

    [JsonPropertyName("offsetMs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? OffsetMs { get; init; }

    [JsonPropertyName("action")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Action { get; init; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }

    [JsonPropertyName("origin")]
    public string Origin { get; init; } = "auto";

    [JsonPropertyName("locked")]
    public bool Locked { get; init; }
}

/// <summary>职业轴爆发计划容器。</summary>
public sealed record BurstPlanDocument
{
    [JsonPropertyName("windows")]
    public IReadOnlyList<BurstPlanWindowEntry> Windows { get; init; } = [];
}

/// <summary>职业轴减伤计划条目。</summary>
public sealed record MitigationPlanEntry
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    [JsonPropertyName("eventId")]
    public string EventId { get; init; } = string.Empty;

    [JsonPropertyName("phaseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhaseId { get; init; }

    [JsonPropertyName("offsetMs")]
    public long OffsetMs { get; init; }

    [JsonPropertyName("leadMs")]
    public long LeadMs { get; init; }

    [JsonPropertyName("command")]
    public string Command { get; init; } = string.Empty;

    [JsonPropertyName("actionKey")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActionKey { get; init; }

    [JsonPropertyName("scope")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }

    [JsonPropertyName("exclusivityGroup")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExclusivityGroup { get; init; }

    [JsonPropertyName("origin")]
    public string Origin { get; init; } = "auto";

    [JsonPropertyName("locked")]
    public bool Locked { get; init; }

    /// <summary>附加的自定义属性（合并时保留手动条目原样字段）。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>时间轴变量声明条目。</summary>
public sealed record TimelineVariableEntry
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "Bool";

    [JsonPropertyName("default")]
    public JsonElement Default { get; init; }
}

/// <summary>反应式规则条目（兼容 <c>TimelineDocumentValidator.ValidateRules</c> 与 <c>TimelineJobLowering</c>）。</summary>
public sealed record JobRuleEntry
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    [JsonPropertyName("when")]
    public JsonElement When { get; init; }

    [JsonPropertyName("then")]
    public JsonElement Then { get; init; }

    [JsonPropertyName("repeat")]
    public string Repeat { get; init; } = "once";

    [JsonPropertyName("cooldownMs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CooldownMs { get; init; }

    [JsonPropertyName("origin")]
    public string Origin { get; init; } = "auto";

    [JsonPropertyName("locked")]
    public bool Locked { get; init; }
}

/// <summary>完整的 schema v4 职业时间轴文档（<c>.job.json</c>）。</summary>
public sealed record JobTimelineDocument
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = TimelineDocumentValidator.SupportedSchemaVersion;

    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "job";

    [JsonPropertyName("acrId")]
    public string AcrId { get; init; } = string.Empty;

    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("encounterId")]
    public string EncounterId { get; init; } = string.Empty;

    [JsonPropertyName("encounterHash")]
    public string EncounterHash { get; init; } = string.Empty;

    [JsonPropertyName("variables")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TimelineVariableEntry>? Variables { get; init; }

    [JsonPropertyName("burstPlan")]
    public BurstPlanDocument BurstPlan { get; init; } = new();

    [JsonPropertyName("mitigationPlan")]
    public IReadOnlyList<MitigationPlanEntry> MitigationPlan { get; init; } = [];

    [JsonPropertyName("rules")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<JobRuleEntry>? Rules { get; init; }

    [JsonPropertyName("evidence")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EncounterEvidenceEntry>? Evidence { get; init; }

    [JsonPropertyName("unresolved")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EncounterUnresolvedEntry>? Unresolved { get; init; }
}

/// <summary>职业时间轴 JSON 读写助手。</summary>
public static class JobTimelineSerializer
{
    /// <summary>共享序列化选项。</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>序列化职业时间轴为 JSON。</summary>
    public static string Serialize(JobTimelineDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    /// <summary>从 JSON 反序列化职业时间轴。</summary>
    public static JobTimelineDocument Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<JobTimelineDocument>(json, JsonOptions)
            ?? throw new FormatException("Invalid .job.json payload.");
    }
}
