using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个事件。除 `timestamp` 与 `type` 外全部可空：同一 `type` 在不同场景会省字段，缺字段不是坏数据；
/// 缺 `timestamp`/`type` 的事件一定是坏的（拼错页、串了流），用 <see cref="Validate"/> 当场点名。
/// `sourceID`/`targetID` 是报告内 actor id（对应 <see cref="FflogsActor.Id"/>）；未知字段收进 <see cref="Extra"/>。
/// </summary>
public sealed record FflogsEvent
{
    /// <summary>报告零点起的绝对毫秒（减 fight 的 `startTime` 才是相对时刻）。</summary>
    [JsonPropertyName("timestamp")]
    public long? Timestamp { get; init; }

    /// <summary>事件类型，取值见 <see cref="FflogsEventType"/>。</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("sourceID")]
    public long? SourceId { get; init; }

    [JsonPropertyName("targetID")]
    public long? TargetId { get; init; }

    /// <summary>来源实例号（多实例 boss 才有）。</summary>
    [JsonPropertyName("sourceInstance")]
    public long? SourceInstance { get; init; }

    [JsonPropertyName("targetInstance")]
    public long? TargetInstance { get; init; }

    [JsonPropertyName("ability")]
    public FflogsAbility? Ability { get; init; }

    [JsonPropertyName("stack")]
    public long? Stack { get; init; }

    /// <summary>持续时间毫秒（buff 类事件）。</summary>
    [JsonPropertyName("duration")]
    public long? Duration { get; init; }

    /// <summary>伤害/治疗量（`damage` / `calculateddamage`）。</summary>
    [JsonPropertyName("amount")]
    public long? Amount { get; init; }

    /// <summary>未减免量（`calculateddamage`）。</summary>
    [JsonPropertyName("unmitigatedAmount")]
    public long? UnmitigatedAmount { get; init; }

    /// <summary>命中类型位（是否暴击/直击/格挡）。</summary>
    [JsonPropertyName("hitType")]
    public long? HitType { get; init; }

    /// <summary>同一发攻击的多段共享一个 `packetID`——段数是这么数出来的。</summary>
    [JsonPropertyName("packetID")]
    public long? PacketId { get; init; }

    [JsonPropertyName("multiplier")]
    public double? Multiplier { get; init; }

    /// <summary>量谱 id（`gaugeupdate`）。字符串：FFLogs 原样给的是名字不是数字。</summary>
    [JsonPropertyName("gaugeID")]
    public string? GaugeId { get; init; }

    /// <summary>量谱数据 1..4（含义随 `gaugeID` 变，见 `FflogsV2Gauge`）。</summary>
    [JsonPropertyName("data1")]
    public string? Data1 { get; init; }

    [JsonPropertyName("data2")]
    public string? Data2 { get; init; }

    [JsonPropertyName("data3")]
    public string? Data3 { get; init; }

    [JsonPropertyName("data4")]
    public string? Data4 { get; init; }

    /// <summary>来源那一刻的位置/血量。</summary>
    [JsonPropertyName("sourceResources")]
    public FflogsResources? SourceResources { get; init; }

    [JsonPropertyName("targetResources")]
    public FflogsResources? TargetResources { get; init; }

    /// <summary>开场快照身上的状态（只有 `combatantinfo` 带）。</summary>
    [JsonPropertyName("auras")]
    public List<FflogsAura>? Auras { get; init; }

    /// <summary>`targetabilityupdate` 的可选中标志（0 / 1）；参考侧 KPI 用它算没有 boss 可选中的区间。</summary>
    [JsonPropertyName("targetable")]
    public long? Targetable { get; init; }

    /// <summary>没被建模的字段。留着是为了让"多了一个键"不变成解码失败。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>相对战斗开始的毫秒数（`Timestamp` 减 fight 起点）。</summary>
    public long RelativeMs(long fightStartTime) => (Timestamp ?? fightStartTime) - fightStartTime;

    /// <summary>
    /// 必填字段检查。`index` 是这条事件在本页里的序号，`raw` 是原文（截断后进消息），都为了坏在哪一条能被定位。
    /// </summary>
    public FflogsEvent Validate(int index, string raw)
    {
        if (Timestamp is null)
            throw new FormatException($"FFLogs event #{index} has no timestamp: {Trim(raw)}");
        if (string.IsNullOrEmpty(Type))
            throw new FormatException($"FFLogs event #{index} has no type: {Trim(raw)}");
        return this;
    }

    private static string Trim(string raw) => raw.Length > 240 ? raw[..240] + "..." : raw;
}
