using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 报告里的一个 actor（`masterData.actors` 的投影）。**`gameId` 是游戏内的 id**（职业/怪物 id），
/// `id` 才是事件里 `sourceID`/`targetID` 用的那个——两个都要：一个用来认职业，一个用来对事件。
/// </summary>
public sealed record FflogsActor
{
    /// <summary>游戏内 id（`gameID`）；玩家这里是职业 id。</summary>
    [JsonPropertyName("gameID")]
    public long GameId { get; init; }

    /// <summary>报告内 actor id（事件里用的就是它）。</summary>
    [JsonPropertyName("id")]
    public long Id { get; init; }

    /// <summary>名字。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>子类型（`Player` / `NPC` / `Pet` …）。</summary>
    [JsonPropertyName("subType")]
    public string? SubType { get; init; }
}
