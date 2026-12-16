using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>单个职业对策轴在 <c>sync-encounter</c> 中的处理结果。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SyncJobOutcome>))]
public enum SyncJobOutcome
{
    /// <summary>原哈希已与副本轴一致且 L1–L3 全部通过，无需写盘。</summary>
    AlreadyUpToDate = 0,

    /// <summary>已刷新 <c>encounterHash</c> 并通过 L1–L3（仅非 <c>--dry-run</c> 时写回磁盘）。</summary>
    Updated = 1,

    /// <summary>刷新 <c>encounterHash</c> 后在 L1–L3 发现至少 1 项 Error，已拒绝覆盖磁盘文件。</summary>
    Broken = 2,
}

/// <summary><c>sync-encounter</c> 子命令执行参数。</summary>
public sealed record SyncEncounterOptions
{
    /// <summary>目标副本轴路径（<c>.encounter.json</c>）。</summary>
    public required string EncounterPath { get; init; }

    /// <summary>可选职业对策轴扫描目录；未指定时向上探测时间轴仓库根目录的 <c>jobs/</c>。</summary>
    public string? JobsDirectory { get; init; }

    /// <summary>可选 ACR 能力清单路径或目录。</summary>
    public string? CapabilitiesPath { get; init; }

    /// <summary>可选 ACR 包根目录。</summary>
    public string? AcrDirectory { get; init; }

    /// <summary>干跑模式：只校验与报告，不回写任何 <c>.job.json</c>。</summary>
    public bool DryRun { get; init; }

    /// <summary>可选 JSON 报告输出路径。</summary>
    public string? JsonReportPath { get; init; }
}

/// <summary><c>sync-encounter</c> 单条校验诊断摘要。</summary>
public sealed record SyncEncounterFinding(
    string Level,
    string Severity,
    string Code,
    string Message,
    string? Location);

/// <summary><c>sync-encounter</c> 对单个匹配 <c>.job.json</c> 的同步结果。</summary>
public sealed record SyncJobEntryResult(
    string JobPath,
    string? AcrId,
    string? EncounterId,
    string? OriginalHash,
    string NewHash,
    SyncJobOutcome Outcome,
    bool WrittenToDisk,
    IReadOnlyList<SyncEncounterFinding> Errors,
    IReadOnlyList<SyncEncounterFinding> Warnings);

/// <summary><c>sync-encounter</c> 汇总报告。</summary>
public sealed record SyncEncounterReport
{
    /// <summary>副本轴绝对路径。</summary>
    public required string EncounterPath { get; init; }

    /// <summary>副本轴顶层 <c>id</c>。</summary>
    public string? EncounterId { get; init; }

    /// <summary>当前副本轴 <c>schedule</c> 的规范哈希。</summary>
    public string? NewHash { get; init; }

    /// <summary>副本轴自身 L1+L2 是否通过。</summary>
    public bool EncounterValid { get; init; }

    /// <summary>是否处于 <c>--dry-run</c> 模式。</summary>
    public bool DryRun { get; init; }

    /// <summary>匹配到同 <c>encounterId</c> 的职业轴总数。</summary>
    public int MatchedCount { get; init; }

    /// <summary>本已最新且 L1–L3 通过的文件数。</summary>
    public int AlreadyUpToDateCount { get; init; }

    /// <summary>哈希刷新且 L1–L3 通过的文件数。</summary>
    public int UpdatedCount { get; init; }

    /// <summary>L1–L3 失败并拒绝覆盖的文件数。</summary>
    public int BrokenCount { get; init; }

    /// <summary>副本轴自身 L1+L2 诊断列表。</summary>
    public IReadOnlyList<SyncEncounterFinding> EncounterDiagnostics { get; init; } = [];

    /// <summary>每个匹配职业轴的同步详情。</summary>
    public IReadOnlyList<SyncJobEntryResult> Jobs { get; init; } = [];

    /// <summary>人类可读单行总结。</summary>
    public required string Summary { get; init; }
}

/// <summary><c>sync-encounter</c> JSON 报告序列化设置。</summary>
public static class SyncEncounterSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>将 <see cref="SyncEncounterReport"/> 序列化为 JSON。</summary>
    public static string Serialize(SyncEncounterReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, Options);
    }
}
