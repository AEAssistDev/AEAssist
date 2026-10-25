using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份下载的元信息。**写全"这次是什么"**：报告 code、fight、站点、窗口、诗人 actor、抓取时刻、
/// 事件数、请求数。没有这几项，`artifacts/fflogs/v2/` 下的一个目录过两周就没人知道它是什么。
/// </summary>
public sealed record FflogsDatasetMeta
{
    /// <summary>报告 code。</summary>
    [JsonPropertyName("reportCode")]
    public string ReportCode { get; init; } = string.Empty;

    /// <summary>报告内的战斗 id。</summary>
    [JsonPropertyName("fightId")]
    public int FightId { get; init; }

    /// <summary>站点（`cn` / `global`）：同一份 code 在两个站点是两份不同的数据。</summary>
    [JsonPropertyName("realm")]
    public string Realm { get; init; } = string.Empty;

    /// <summary>战斗名（人工核对用）。</summary>
    [JsonPropertyName("fightName")]
    public string? FightName { get; init; }

    /// <summary>战斗起点（报告绝对毫秒）。</summary>
    [JsonPropertyName("startTime")]
    public long StartTime { get; init; }

    /// <summary>战斗终点（报告绝对毫秒）。</summary>
    [JsonPropertyName("endTime")]
    public long EndTime { get; init; }

    /// <summary>时长（毫秒）。</summary>
    [JsonPropertyName("durationMs")]
    public long DurationMs { get; init; }

    /// <summary>诗人自己的 actor id（事件里 `sourceID`）。</summary>
    [JsonPropertyName("bardActorId")]
    public int BardActorId { get; init; }

    /// <summary>
    /// 是否击杀；**老缓存里没有这个键**（读回 null = 不知道）。写进 meta 是为了让导入出来的
    /// 参考循环不带一个错的 `kill=false`。
    /// </summary>
    [JsonPropertyName("kill")]
    public bool? Kill { get; init; }

    /// <summary>抓取时刻（UTC）。</summary>
    [JsonPropertyName("fetchedAtUtc")]
    public DateTimeOffset FetchedAtUtc { get; init; }

    /// <summary>事件条数（应与 `events.jsonl` 的行数相同）。</summary>
    [JsonPropertyName("eventCount")]
    public int EventCount { get; init; }

    /// <summary>
    /// 抓取花掉的 GraphQL 请求数（配额的一阶近似）：`fights` + `actors` + 事件页，**不是**只有事件页。
    /// 老缓存里这个键可能还只是事件页数。
    /// </summary>
    [JsonPropertyName("requests")]
    public int Requests { get; init; }
}
