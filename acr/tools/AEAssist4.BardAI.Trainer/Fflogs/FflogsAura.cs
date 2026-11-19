using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `combatantinfo` 的 `auras[]` 元素：开场那一刻身上已有的状态。
/// 用它才能知道"第一发 GCD 之前已经有什么"，否则只能从第一条 `applybuff` 开始算。
/// </summary>
public sealed record FflogsAura
{
    /// <summary>施法者 actor id（自己的 buff 就是自己的 id）。</summary>
    [JsonPropertyName("source")]
    public long Source { get; init; }

    /// <summary>状态 id。</summary>
    [JsonPropertyName("ability")]
    public long Ability { get; init; }

    /// <summary>层数。</summary>
    [JsonPropertyName("stacks")]
    public long Stacks { get; init; }

    /// <summary>显示名（只给人看）。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
