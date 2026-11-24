using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件里的 `sourceResources` / `targetResources`：那一刻的位置与血量。
/// 坐标是游戏内厘米（ffreplay 除以 100 换成米），这里原样保存，不做单位换算——
/// 重放只关心"有没有动/在不在近战距离"，换算放到消费者那边，免得两处各有一个系数。
/// </summary>
public sealed record FflogsResources
{
    /// <summary>当前血量。</summary>
    [JsonPropertyName("hitPoints")]
    public long? HitPoints { get; init; }

    /// <summary>最大血量。</summary>
    [JsonPropertyName("maxHitPoints")]
    public long? MaxHitPoints { get; init; }

    [JsonPropertyName("x")]
    public long? X { get; init; }

    [JsonPropertyName("y")]
    public long? Y { get; init; }

    [JsonPropertyName("facing")]
    public long? Facing { get; init; }
}
