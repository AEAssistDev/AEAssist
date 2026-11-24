using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `combatantinfo` 的 `auras[]` 元素：开场那一刻已有的状态，否则只能从第一条 `applybuff` 起算。
/// </summary>
public sealed record FflogsAura
{
    /// <summary>施法者 actor id（自己的 buff 就是自己的 id）。</summary>
    [JsonPropertyName("source")]
    public long Source { get; init; }

    [JsonPropertyName("ability")]
    public long Ability { get; init; }

    [JsonPropertyName("stacks")]
    public long Stacks { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
