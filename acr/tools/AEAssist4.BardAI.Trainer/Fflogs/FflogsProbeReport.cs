using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 探针报告的纯值形状（落 `probe.json` 并打印）：所有"形状未知"项的答案纸。
/// </summary>
public sealed record FflogsProbeReport
{
    [JsonPropertyName("reportCode")]
    public string ReportCode { get; init; } = string.Empty;

    [JsonPropertyName("fightId")]
    public int FightId { get; init; }

    [JsonPropertyName("realm")]
    public string Realm { get; init; } = string.Empty;

    [JsonPropertyName("bardActorId")]
    public int BardActorId { get; init; }

    [JsonPropertyName("durationMs")]
    public long DurationMs { get; init; }

    [JsonPropertyName("eventCount")]
    public int EventCount { get; init; }

    [JsonPropertyName("types")]
    public IReadOnlyList<FflogsProbeCount> Types { get; init; } = [];

    [JsonPropertyName("gauges")]
    public IReadOnlyList<FflogsProbeGauge> Gauges { get; init; } = [];

    [JsonPropertyName("watch")]
    public IReadOnlyList<FflogsProbeStatus> Watch { get; init; } = [];

    /// <summary>DoT 跳伤害时刻对 3 秒取模的直方图（全局 DoT 节拍的相位）。</summary>
    [JsonPropertyName("tickPhases")]
    public IReadOnlyList<FflogsProbeCount> TickPhases { get; init; } = [];

    /// <summary>量谱主人的职业 id（`data1` 最低字节）：23 = 诗人。0 = 没有量谱或解不出来。</summary>
    [JsonPropertyName("gaugeOwnerJobId")]
    public int GaugeOwnerJobId { get; init; }

    /// <summary>量谱是不是诗人自己的（`gaugeOwnerJobId == 23`）；不是就读不出诗心。</summary>
    [JsonPropertyName("gaugeOwnedByBard")]
    public bool GaugeOwnedByBard { get; init; }

    /// <summary>DoT 跳伤害的 3 秒相位（相对战斗起点对 3000 取模），-1 = 量不到。</summary>
    [JsonPropertyName("dotTickPhaseMs")]
    public long DotTickPhaseMs { get; init; }

    /// <summary>诗心判定节拍的相位（量谱 3 秒倒计时推出来的），-1 = 量不到（量谱不是诗人的或没有量谱）。</summary>
    [JsonPropertyName("repertoireRollPhaseMs")]
    public long RepertoireRollPhaseMs { get; init; }

    /// <summary>自动结论：哪些未知项已经被这份数据回答、哪些仍然没有证据。</summary>
    [JsonPropertyName("findings")]
    public IReadOnlyList<string> Findings { get; init; } = [];
}

/// <summary>一个"标签 → 计数"。</summary>
public sealed record FflogsProbeCount(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("count")] int Count);

/// <summary>一个量谱：id、出现次数与最多 3 条样本（相对毫秒 + `data1..4` 原文）。</summary>
public sealed record FflogsProbeGauge(
    [property: JsonPropertyName("gaugeId")] string GaugeId,
    [property: JsonPropertyName("events")] int Events,
    [property: JsonPropertyName("samples")] IReadOnlyList<string> Samples);

/// <summary>一个被关注状态：施加类（含 refresh/stack）与移除类次数、首次施加的相对毫秒（没出现为 null）。</summary>
public sealed record FflogsProbeStatus(
    [property: JsonPropertyName("statusId")] long StatusId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("applies")] int Applies,
    [property: JsonPropertyName("removes")] int Removes,
    [property: JsonPropertyName("firstRelativeMs")] long? FirstRelativeMs);
