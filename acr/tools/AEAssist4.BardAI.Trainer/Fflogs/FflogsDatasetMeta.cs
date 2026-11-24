using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份下载的元信息：报告、fight、站点、窗口、诗人 actor、捕获时刻、事件数与请求数。
/// </summary>
public sealed record FflogsDatasetMeta
{
    [JsonPropertyName("reportCode")]
    public string ReportCode { get; init; } = string.Empty;

    [JsonPropertyName("fightId")]
    public int FightId { get; init; }

    /// <summary>站点（`cn` / `global`）：同一份 code 在两站是两份不同数据。</summary>
    [JsonPropertyName("realm")]
    public string Realm { get; init; } = string.Empty;

    [JsonPropertyName("fightName")]
    public string? FightName { get; init; }

    /// <summary>战斗起点（报告绝对毫秒）。</summary>
    [JsonPropertyName("startTime")]
    public long StartTime { get; init; }

    [JsonPropertyName("endTime")]
    public long EndTime { get; init; }

    [JsonPropertyName("durationMs")]
    public long DurationMs { get; init; }

    /// <summary>诗人自己的 actor id（事件里 `sourceID`）。</summary>
    [JsonPropertyName("bardActorId")]
    public int BardActorId { get; init; }

    /// <summary>
    /// 是否击杀；老缓存里没有这个键（读回 null = 不知道），别当成 `false`。
    /// </summary>
    [JsonPropertyName("kill")]
    public bool? Kill { get; init; }

    [JsonPropertyName("fetchedAtUtc")]
    public DateTimeOffset FetchedAtUtc { get; init; }

    /// <summary>事件条数（应等于 `events.jsonl` 的行数）。</summary>
    [JsonPropertyName("eventCount")]
    public int EventCount { get; init; }

    /// <summary>
    /// 捕获花掉的 GraphQL 请求数（配额一阶近似），含 `fights`/`actors`；老缓存里可能只是事件页数。
    /// </summary>
    [JsonPropertyName("requests")]
    public int Requests { get; init; }
}
