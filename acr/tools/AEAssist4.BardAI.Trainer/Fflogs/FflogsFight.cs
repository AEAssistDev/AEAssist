using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 报告里的一场战斗（`fights` 查询的投影）。`startTime`/`endTime` 是报告绝对毫秒，减起点才是相对时刻；
/// 必须 `long`（epoch 毫秒 1.7e12 量级，`int` 会绕回去）。
/// </summary>
public sealed record FflogsFight
{
    /// <summary>报告内的战斗 id（网页 URL 的 `?fight=N`）。</summary>
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("startTime")]
    public long StartTime { get; init; }

    [JsonPropertyName("endTime")]
    public long EndTime { get; init; }

    /// <summary>是否击杀。null = 老报告没这个字段。</summary>
    [JsonPropertyName("kill")]
    public bool? Kill { get; init; }

    public long DurationMs => EndTime - StartTime;
}
