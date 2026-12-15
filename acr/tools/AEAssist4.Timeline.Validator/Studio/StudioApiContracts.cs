using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Job;
using AEAssist4.Timeline.Validator.Validation;

namespace AEAssist4.Timeline.Validator.Studio;

/// <summary>Studio 加载工作区文件请求载荷（支持单轴/双轴加载及仅副本轴清空职业轴）。</summary>
internal sealed record LoadRequest
{
    public string? EncounterPath { get; init; }
    public string? JobPath { get; init; }
    public bool? ClearJob { get; init; }
}

/// <summary>Studio 计算副本时间轴指纹哈希请求载荷。</summary>
internal sealed record ComputeHashRequest
{
    public string? EncounterJson { get; init; }
}

/// <summary>Studio 计算副本时间轴指纹哈希响应载荷。</summary>
internal sealed record ComputeHashResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("encounterHash")] string EncounterHash);

/// <summary>Studio 离线校验请求载荷（支持 <see cref="Fast"/> 快速预览与全量多路径校验）。</summary>
internal sealed record ValidateRequest
{
    public string? EncounterJson { get; init; }
    public string? JobJson { get; init; }
    public IReadOnlyList<ScriptDraftItem>? Scripts { get; init; }
    public string? Levels { get; init; }
    public bool? Fast { get; init; }
}

/// <summary>Studio 保存/部署请求载荷。</summary>
internal sealed record SaveRequest
{
    public string? Mode { get; init; }
    public string? EncounterJson { get; init; }
    public string? JobJson { get; init; }
    public string? EncounterPath { get; init; }
    public string? JobPath { get; init; }
    public IReadOnlyList<ScriptDraftItem>? Scripts { get; init; }
    public bool? Backup { get; init; }
    public string? Repository { get; init; }
    public bool? AllowBaselineDeploy { get; init; }
}

/// <summary>Studio 草稿附带的 C# 脚本条目。</summary>
internal sealed record ScriptDraftItem
{
    public string RelativePath { get; init; } = string.Empty;
    public string? Content { get; init; }
}

/// <summary>Studio 通用 HTTP 错误响应载荷。</summary>
internal sealed record ApiErrorResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("error")] string Error);

/// <summary>Studio 保存前置 L1 校验失败响应载荷。</summary>
internal sealed record SaveErrorResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("error")] string Error,
    [property: JsonPropertyName("validation")] ValidationReport Validation);

/// <summary>Studio 保存或部署成功响应载荷（可选附带重读重解析后的最新脚本投影与诊断）。</summary>
internal sealed record SaveSuccessResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("savedPaths")] IReadOnlyList<string> SavedPaths,
    [property: JsonPropertyName("backupPaths")] IReadOnlyList<string> BackupPaths,
    [property: JsonPropertyName("validation")] ValidationReport Validation,
    [property: JsonPropertyName("projection"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JobPlanProjection? Projection = null,
    [property: JsonPropertyName("parseDiagnostics"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ParseJobDiagnosticProjection>? ParseDiagnostics = null,
    [property: JsonPropertyName("scripts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LoadedScriptState>? Scripts = null,
    [property: JsonPropertyName("jobJson"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JobJson = null);

/// <summary>Studio 重新解析职业脚本并构建只读计划投影的请求载荷。</summary>
internal sealed record ParseJobRequest
{
    public string? EncounterJson { get; init; }
    public string? JobJson { get; init; }
    public string? JobPath { get; init; }
    public IReadOnlyList<ScriptDraftItem>? Scripts { get; init; }
    public bool? ReloadFromDisk { get; init; }
}

/// <summary>Studio 重新解析职业脚本响应载荷。</summary>
internal sealed record ParseJobResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; init; }

    [JsonPropertyName("projection")]
    public JobPlanProjection? Projection { get; init; }

    [JsonPropertyName("scripts")]
    public IReadOnlyList<LoadedScriptState>? Scripts { get; init; }

    [JsonPropertyName("diagnostics")]
    public IReadOnlyList<ParseJobDiagnosticProjection> Diagnostics { get; init; } = [];

    [JsonPropertyName("jobJson")]
    public string? JobJson { get; init; }
}

/// <summary>Studio 工作区完整状态快照（用于 <c>/api/state</c> 与 <c>/api/load</c>）。</summary>
internal sealed record StudioStateResponse
{
    public bool Ok { get; init; }
    public string TimelinesDir { get; init; } = string.Empty;
    public IReadOnlyList<DiscoveredEncounterItem> DiscoveredEncounters { get; init; } = [];
    public IReadOnlyList<DiscoveredJobItem> DiscoveredJobs { get; init; } = [];
    public LoadedEncounterState? Encounter { get; init; }
    public LoadedJobState? Job { get; init; }
    public IReadOnlyList<LoadedScriptState> Scripts { get; init; } = [];
    public JobPlanProjection? Projection { get; init; }
    public IReadOnlyList<ParseJobDiagnosticProjection>? ParseDiagnostics { get; init; }
    public IReadOnlyList<DiscoveredJobProfileInfo> JobProfiles { get; init; } = [];
    public IReadOnlyList<AcrCapabilityManifest> Capabilities { get; init; } = [];
}

/// <summary>已扫描发现的副本时间轴摘要。</summary>
internal sealed record DiscoveredEncounterItem(string Name, string Path, uint? TerritoryId, string EncounterId);

/// <summary>已扫描发现的职业时间轴摘要。</summary>
internal sealed record DiscoveredJobItem(string Name, string Path, uint? TerritoryId, string? AcrId, string EncounterId);

/// <summary>当前会话已加载的副本时间轴状态。</summary>
internal sealed record LoadedEncounterState(string Path, string Json, string? EncounterId, string? EncounterHash);

/// <summary>当前会话已加载的职业时间轴状态。</summary>
internal sealed record LoadedJobState(string Path, string Json, string? AcrId, string? EncounterId);

/// <summary>当前会话已加载的 C# 扩展脚本内容。</summary>
internal sealed record LoadedScriptState(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("relativePath")] string RelativePath,
    [property: JsonPropertyName("content")] string Content);

/// <summary>已加载的职业配置档案元信息。</summary>
internal sealed record DiscoveredJobProfileInfo(
    string Name,
    string Path,
    string AcrId,
    string JobName,
    string Role,
    BurstProfileSpec BurstProfile,
    IReadOnlyList<MitigationSkillSpec> MitigationProfile);
