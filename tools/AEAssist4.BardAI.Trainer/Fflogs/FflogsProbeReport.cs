using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 探针报告的纯值形状（落 `probe.json` 并打印）。**它就是"待实测清单"的答案纸**：
/// 没有凭据的时候写不出这份报告，有凭据时一条命令把它填满，之后所有"形状未知"都不再是未知。
/// </summary>
public sealed record FflogsProbeReport
{
    /// <summary>报告 code。</summary>
    [JsonPropertyName("reportCode")]
    public string ReportCode { get; init; } = string.Empty;

    /// <summary>战斗 id。</summary>
    [JsonPropertyName("fightId")]
    public int FightId { get; init; }

    /// <summary>站点。</summary>
    [JsonPropertyName("realm")]
    public string Realm { get; init; } = string.Empty;

    /// <summary>诗人 actor id。</summary>
    [JsonPropertyName("bardActorId")]
    public int BardActorId { get; init; }

    /// <summary>战斗时长（毫秒）。</summary>
    [JsonPropertyName("durationMs")]
    public long DurationMs { get; init; }

    /// <summary>事件总数。</summary>
    [JsonPropertyName("eventCount")]
    public int EventCount { get; init; }

    /// <summary>每种事件类型各多少条（降序）。</summary>
    [JsonPropertyName("types")]
    public IReadOnlyList<FflogsProbeCount> Types { get; init; } = [];

    /// <summary>出现过的 `gaugeID`，带样本数据。</summary>
    [JsonPropertyName("gauges")]
    public IReadOnlyList<FflogsProbeGauge> Gauges { get; init; } = [];

    /// <summary>我们关心的状态（鹰眼/三首歌/三条确定性的 proc）各被施加/移除多少次。</summary>
    [JsonPropertyName("watch")]
    public IReadOnlyList<FflogsProbeStatus> Watch { get; init; } = [];

    /// <summary>DoT 跳伤害时刻对 3 秒取模的直方图（全局 DoT 节拍的相位）。</summary>
    [JsonPropertyName("tickPhases")]
    public IReadOnlyList<FflogsProbeCount> TickPhases { get; init; } = [];

    /// <summary>量谱主人的职业 id（`data1` 最低字节）：23 = 诗人。0 = 没有量谱或解不出来。</summary>
    [JsonPropertyName("gaugeOwnerJobId")]
    public int GaugeOwnerJobId { get; init; }

    /// <summary>这份量谱是不是诗人自己的（`gaugeOwnerJobId == 23`）。不是就读不出诗心。</summary>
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
/// <param name="Label">标签（事件类型名 / 毫秒数）。</param>
/// <param name="Count">条数。</param>
public sealed record FflogsProbeCount(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("count")] int Count);

/// <summary>一个量谱：id、出现次数、几条样本（含 `data1..4` 原文）。</summary>
/// <param name="GaugeId">`gaugeID` 原文。</param>
/// <param name="Events">该量谱的事件数。</param>
/// <param name="Samples">最多 3 条样本（相对毫秒 + data1..4）。</param>
public sealed record FflogsProbeGauge(
    [property: JsonPropertyName("gaugeId")] string GaugeId,
    [property: JsonPropertyName("events")] int Events,
    [property: JsonPropertyName("samples")] IReadOnlyList<string> Samples);

/// <summary>一个被关注状态：施加/移除次数与首次出现的相对时刻。</summary>
/// <param name="StatusId">状态 id。</param>
/// <param name="Name">给人看的名字（英文，避免与 i18n 约定冲突）。</param>
/// <param name="Applies">施加类事件数（`applybuff` / `refreshbuff` / `applybuffstack`）。</param>
/// <param name="Removes">移除类事件数（`removebuff` / `removebuffstack`）。</param>
/// <param name="FirstRelativeMs">首次施加的相对毫秒；没出现就是 null。</param>
public sealed record FflogsProbeStatus(
    [property: JsonPropertyName("statusId")] long StatusId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("applies")] int Applies,
    [property: JsonPropertyName("removes")] int Removes,
    [property: JsonPropertyName("firstRelativeMs")] long? FirstRelativeMs);
