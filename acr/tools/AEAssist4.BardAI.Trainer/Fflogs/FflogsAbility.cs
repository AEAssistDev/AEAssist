using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件里的 `ability`。`guid` 是游戏内 id（动作/状态同一套数）；`name` 随客户端语言变，判定只认 `guid`。
/// </summary>
public sealed record FflogsAbility
{
    [JsonPropertyName("guid")]
    public long Guid { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("abilityIcon")]
    public string? Icon { get; init; }
}
