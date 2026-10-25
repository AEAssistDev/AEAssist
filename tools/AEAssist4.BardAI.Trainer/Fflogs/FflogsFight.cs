using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 报告里的一场战斗（`fights` 查询的投影）。**只取重放用得到的三段时间**：
/// `startTime`/`endTime` 是报告的绝对毫秒，减掉起点才是重放用的相对时刻。
///
/// `startTime` 是 epoch 毫秒（1.7e12 量级），必须用 `long`——用 `int` 会在 1970 年附近绕回去，
/// 症状是"每份报告的战斗都只有几毫秒"。
/// </summary>
public sealed record FflogsFight
{
    /// <summary>报告内的战斗 id（网页 URL 的 `?fight=N`）。</summary>
    [JsonPropertyName("id")]
    public int Id { get; init; }

    /// <summary>战斗名（通常是 boss 名与阶段）。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>战斗开始的报告绝对毫秒。</summary>
    [JsonPropertyName("startTime")]
    public long StartTime { get; init; }

    /// <summary>战斗结束的报告绝对毫秒。</summary>
    [JsonPropertyName("endTime")]
    public long EndTime { get; init; }

    /// <summary>是否击杀。null = 老报告没这个字段。</summary>
    [JsonPropertyName("kill")]
    public bool? Kill { get; init; }

    /// <summary>战斗时长（毫秒）。</summary>
    public long DurationMs => EndTime - StartTime;
}
