using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个事件。**除了 `timestamp` 与 `type`，全部可空**：FFLogs 同一个 `type` 在不同场景下会省字段
/// （自施 buff 没有 `targetID`，`applybuff` 不带 `stack`，`damage` 的 `amount` 可能缺），
/// 缺字段不是坏数据。反过来，缺 `timestamp`/`type` 的事件**一定**是坏的（拼错页、串了流），
/// 用 <see cref="Validate"/> 当场点名。
///
/// 未知字段收进 <see cref="Extra"/>：v2 会加字段，我们不想为了"多了一个键"就改一遍解码。
/// </summary>
public sealed record FflogsEvent
{
    /// <summary>报告零点起的绝对毫秒（减 fight 的 `startTime` 才是相对时刻）。</summary>
    [JsonPropertyName("timestamp")]
    public long? Timestamp { get; init; }

    /// <summary>事件类型，取值见 <see cref="FflogsEventType"/>。</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>来源 actor id。</summary>
    [JsonPropertyName("sourceID")]
    public long? SourceId { get; init; }

    /// <summary>目标 actor id。</summary>
    [JsonPropertyName("targetID")]
    public long? TargetId { get; init; }

    /// <summary>来源实例号（多实例 boss 才有）。</summary>
    [JsonPropertyName("sourceInstance")]
    public long? SourceInstance { get; init; }

    /// <summary>目标实例号。</summary>
    [JsonPropertyName("targetInstance")]
    public long? TargetInstance { get; init; }

    /// <summary>动作/状态 id。</summary>
    [JsonPropertyName("ability")]
    public FflogsAbility? Ability { get; init; }

    /// <summary>层数（buff 类事件）。</summary>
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

    /// <summary>伤害倍率（`calculateddamage`）。</summary>
    [JsonPropertyName("multiplier")]
    public double? Multiplier { get; init; }

    /// <summary>量谱 id（`gaugeupdate`）。**字符串**：FFLogs 原样给的是名字不是数字。</summary>
    [JsonPropertyName("gaugeID")]
    public string? GaugeId { get; init; }

    /// <summary>量谱数据 1（含义随 `gaugeID` 变，待实测）。</summary>
    [JsonPropertyName("data1")]
    public string? Data1 { get; init; }

    /// <summary>量谱数据 2。</summary>
    [JsonPropertyName("data2")]
    public string? Data2 { get; init; }

    /// <summary>量谱数据 3。</summary>
    [JsonPropertyName("data3")]
    public string? Data3 { get; init; }

    /// <summary>量谱数据 4。</summary>
    [JsonPropertyName("data4")]
    public string? Data4 { get; init; }

    /// <summary>来源那一刻的位置/血量。</summary>
    [JsonPropertyName("sourceResources")]
    public FflogsResources? SourceResources { get; init; }

    /// <summary>目标那一刻的位置/血量。</summary>
    [JsonPropertyName("targetResources")]
    public FflogsResources? TargetResources { get; init; }

    /// <summary>开场快照身上的状态（只有 `combatantinfo` 带）。</summary>
    [JsonPropertyName("auras")]
    public List<FflogsAura>? Auras { get; init; }

    /// <summary>
    /// `targetabilityupdate` 的可选中标志（0 / 1；其他类型没有这个键）。
    /// 参考侧 KPI 用它算"没有任何 boss 可选中"的区间——不读 <see cref="Extra"/> 是因为
    /// 这是唯一一条需要逐事件判真假的可选字段，藏在扩展字段里会让调用点散开。
    /// </summary>
    [JsonPropertyName("targetable")]
    public long? Targetable { get; init; }

    /// <summary>没被建模的字段。留着是为了让"多了一个键"不变成解码失败。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>相对战斗开始的毫秒数（`Timestamp` 减 fight 起点）。</summary>
    public long RelativeMs(long fightStartTime) => (Timestamp ?? fightStartTime) - fightStartTime;

    /// <summary>
    /// 必填字段的检查。`index` 是这条事件在本页里的序号，`raw` 是原文（截断后进消息），
    /// 两者都为了"坏在哪一条"能被直接定位，而不是抛一个 `NullReferenceException`。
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
