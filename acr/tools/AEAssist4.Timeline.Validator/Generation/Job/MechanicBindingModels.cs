using System.Globalization;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>
/// 机制语义引用解析失败分类：把“引用写错”（阶段/技能/序号非法）与“副本轴本身不可安全解析”
/// （阶段缺失、候选缺失、歧义、同时间、归属矛盾）分开，便于生成器决定重写引用还是回退人工锁定。
/// </summary>
public enum MechanicBindingFailureKind : byte
{
    /// <summary>阶段 ID 为空或全空白。</summary>
    InvalidPhaseId = 0,

    /// <summary>技能 ID 为 0；副本轴约定 0 表示无特定技能，不能作为锚。</summary>
    InvalidActionId = 1,

    /// <summary>序号不是从 1 起的正整数。</summary>
    InvalidOccurrence = 2,

    /// <summary>副本轴没有阶段图，或阶段图中不存在该阶段。</summary>
    NoValidPhase = 3,

    /// <summary>该阶段内不存在携带该技能 ID 的事件。</summary>
    Missing = 4,

    /// <summary>未指定序号而候选多于一个。</summary>
    Ambiguous = 5,

    /// <summary>序号超过该阶段内该技能 ID 的候选数量。</summary>
    OccurrenceOutOfRange = 6,

    /// <summary>目标序号落入起止时刻完全相同的候选组，时间无法区分它们。</summary>
    SameTimeIndistinguishable = 7,

    /// <summary>候选归属矛盾或事件 ID 在整份副本轴内不唯一，无法安全匹配到单一事件。</summary>
    UnsafeMatch = 8,
}

/// <summary>
/// 机制语义引用无法解析为单一副本事件；<see cref="Failure"/> 给出机器可读的分类。
/// 继承 <see cref="FormatException"/>，与时间轴 JSON 读写错误同属 CLI 可直接捕获的输入类失败。
/// </summary>
public sealed class MechanicBindingException : FormatException
{
    // 消息用英文：它是给时间轴作者与生成器看的技术诊断，不进入玩家界面文案。
    internal MechanicBindingException(
        MechanicBindingFailureKind failure,
        string? phaseId,
        uint actionId,
        int? occurrence,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
        PhaseId = phaseId;
        ActionId = actionId;
        Occurrence = occurrence;
    }

    /// <summary>失败分类。</summary>
    public MechanicBindingFailureKind Failure { get; }

    /// <summary>调用方传入的阶段 ID；为空或空白时保留原文。</summary>
    public string? PhaseId { get; }

    /// <summary>调用方传入的技能 ID。</summary>
    public uint ActionId { get; }

    /// <summary>调用方传入的序号；省略时为 null。</summary>
    public int? Occurrence { get; }
}

/// <summary>
/// 稳定的机制语义引用：阶段 ID + 技能 ID + 该阶段内按时间排序的第 N 次出现（从 1 起）。
/// 它不依赖生成时的事件 ID，因此副本轴重新生成、事件 ID 变化后仍可重新解析。
/// </summary>
public sealed record MechanicBindingReference
{
    /// <summary>构造一条语义引用；阶段、技能与序号都必须可用于定位。</summary>
    public MechanicBindingReference(string phaseId, uint actionId, int occurrence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phaseId);
        ArgumentOutOfRangeException.ThrowIfZero(actionId);
        if (occurrence < 1)
            throw new ArgumentOutOfRangeException(nameof(occurrence), occurrence, "Occurrence must be >= 1.");

        PhaseId = phaseId;
        ActionId = actionId;
        Occurrence = occurrence;
    }

    /// <summary>阶段 ID。</summary>
    [JsonPropertyName("phaseId")]
    public string PhaseId { get; }

    /// <summary>技能 ID。</summary>
    [JsonPropertyName("actionId")]
    public uint ActionId { get; }

    /// <summary>该阶段内按时间排序的第 N 次出现（从 1 起）。</summary>
    [JsonPropertyName("occurrence")]
    public int Occurrence { get; }

    /// <summary>确定性文本形式，与 <see cref="ToString"/> 相同，便于报告直接引用。</summary>
    [JsonPropertyName("token")]
    public string Token => ToString();

    /// <summary>确定性文本形式 <c>phaseId:actionId#occurrence</c>，可安全用于日志与报告。</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{PhaseId}:{ActionId}#{Occurrence}");
}

/// <summary>
/// 单条语义引用的审计结果：可解析时给出具体事件 ID 与时刻；不可解析时给出失败分类与可操作说明。
/// 同时间组中的每个序号都会各占一行，EventId 仍指向该序号对应的候选，便于人工判断改锁定哪一条。
/// </summary>
public sealed record MechanicBindingAuditEntry(
    [property: JsonPropertyName("reference")] MechanicBindingReference Reference,
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("offsetMs")] long OffsetMs,
    [property: JsonPropertyName("impactAtMs")] long ImpactAtMs,
    [property: JsonPropertyName("kind")] TimelineEncounterEventKind Kind,
    [property: JsonPropertyName("severity")] TimelineEventSeverity Severity,
    [property: JsonPropertyName("name")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    [property: JsonPropertyName("isResolvable")] bool IsResolvable,
    [property: JsonPropertyName("failure")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MechanicBindingFailureKind? Failure,
    [property: JsonPropertyName("detail")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail);

/// <summary>
/// 无法形成阶段语义引用的候选事件缺口：技能 ID 为 0、事件声明的阶段与所在阶段矛盾，
/// 或顶层事件指向未声明的阶段。这类事件只能继续用具体事件 ID 锁定，不能迁移到语义引用。
/// </summary>
public sealed record MechanicBindingGap(
    [property: JsonPropertyName("phaseId")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PhaseId,
    [property: JsonPropertyName("actionId")] uint ActionId,
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("offsetMs")] long OffsetMs,
    [property: JsonPropertyName("failure")] MechanicBindingFailureKind Failure,
    [property: JsonPropertyName("detail")] string Detail);

/// <summary>
/// 一份副本轴的机制语义引用审计报告：<see cref="References"/> 逐条列出可生成与不可生成的引用，
/// <see cref="Gaps"/> 列出根本无法形成阶段引用的事件。
/// </summary>
public sealed class MechanicBindingAudit
{
    internal MechanicBindingAudit(
        IReadOnlyList<MechanicBindingAuditEntry> references,
        IReadOnlyList<MechanicBindingGap> gaps)
    {
        References = references;
        Gaps = gaps;
    }

    /// <summary>按阶段声明顺序、技能 ID、序号升序排列的全部引用。</summary>
    [JsonPropertyName("references")]
    public IReadOnlyList<MechanicBindingAuditEntry> References { get; }

    /// <summary>无法形成阶段语义引用的事件缺口。</summary>
    [JsonPropertyName("gaps")]
    public IReadOnlyList<MechanicBindingGap> Gaps { get; }

    /// <summary>可唯一解析的引用数量。</summary>
    [JsonPropertyName("resolvableCount")]
    public int ResolvableCount => References.Count(static entry => entry.IsResolvable);

    /// <summary>存在缺失、歧义、越界或同时间竞争的引用数量。</summary>
    [JsonPropertyName("unresolvableCount")]
    public int UnresolvableCount => References.Count - ResolvableCount;
}
