using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件里的 `ability`。**`guid` 是游戏内 id**（与 `SimulatedActionSpec.ActionId`／状态 id 同一套数），
/// `name` 只是给人看的（随上传客户端的语言变），一切判定只认 `guid`。
/// </summary>
public sealed record FflogsAbility
{
    /// <summary>游戏内动作 id 或状态 id。</summary>
    [JsonPropertyName("guid")]
    public long Guid { get; init; }

    /// <summary>显示名（可能是英文，也可能是中文/日文）。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>图标路径（`abilityIcon`），只在渲染时用。</summary>
    [JsonPropertyName("abilityIcon")]
    public string? Icon { get; init; }
}
