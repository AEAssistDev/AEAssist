using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 报告里的一个 actor（`masterData.actors` 的投影）。`gameId` 认职业，`id` 对事件里的 `sourceID`/`targetID`。
/// </summary>
public sealed record FflogsActor
{
    [JsonPropertyName("gameID")]
    public long GameId { get; init; }

    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// 两种站点形状不同：国际服玩家 `subType = "Player"`、职业在 `gameID`；国服职业名在 `subType`。
    /// 认职业两边都认，见 <see cref="FflogsBardActorPicker"/>。
    /// </summary>
    [JsonPropertyName("subType")]
    public string? SubType { get; init; }

    /// <summary>大类型（`Player` / `NPC` / `Pet` …）；国服玩家靠它区分。</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }
}
