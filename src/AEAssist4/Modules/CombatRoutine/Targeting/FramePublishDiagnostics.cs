namespace AEAssist4.CombatRoutine;

// 量谱分区被丢掉的原因。**只用于报告**，不参与任何判定——判定那边只回答"合法/不合法"。
public enum GaugeDropReason : byte
{
    // 没有丢掉过（诊断字段的初值）。
    None = 0,
    // 载荷的结构版本与 `JobGaugeMapping.PayloadSchemaVersion` 不符。
    SchemaVersion = 1,
    // 载荷的种类不是 `JobGaugeKind` 里已定义的成员。
    UndefinedKind = 2,
    // 种类对应的那个槽位是空的（青魔在这一档：它在游戏侧没有量谱分区，槽位无从填起）。
    SlotMismatch = 3,
    // 一份载荷填了多于一个职业的槽位。
    MultipleSlots = 4
}

// 读数超出已知内容上界的字段身份。**只用于报告**：这些上界是内容知识（来自官方职业技能表），
// 编错一个的代价只能是"多一条日志"，绝不允许变成判定——判定编错的代价见 `CombatFramePublisher.RejectGauge`。
public enum GaugeAnomalyField : byte
{
    // 没有离谱读数（诊断字段的初值）。
    None = 0,
    // 诗人诗心（`BardGauge.Repertoire`）。
    BardRepertoire = 1,
    // 诗人灵魂之声（`BardGauge.SoulVoice`）。
    BardSoulVoice = 2
}

/// <summary>帧发布诊断计数：已发布帧数、各跳过原因、量谱分区的丢弃与离谱读数累计（仅宿主诊断，不上帧、不进 ABI）。</summary>
public readonly record struct FramePublishDiagnostics(
    // 已发布（回调已执行）的帧数。
    long PublishedFrames,
    // 因采样不连贯而跳过的总帧数。**量谱分区被丢掉不算跳过**（帧照发），见 `DroppedInvalidGauge`。
    long SkippedFrames,
    // 因玩家快照缺失/非法而跳过的帧数（未登录等）。
    long SkippedNoPlayer,
    // 因快照源拷贝失败而跳过的帧数。
    long SkippedSourceFault,
    // 因集合容量溢出而跳过的帧数。
    long SkippedCapacityOverflow,
    // 因动作采样失败而跳过的帧数。
    long SkippedActionSamplerFault,
    // 因采样期间 generation 变了而跳过的帧数。
    long SkippedGenerationSkew,
    // 量谱载荷自身结构非法、**只丢掉量谱分区**的帧数（帧照发，载荷缺失）。
    long DroppedInvalidGauge,
    // 最近一次丢掉量谱分区的原因。
    GaugeDropReason GaugeDrop,
    // 量谱字段读数超出已知内容上界的次数（一帧里几个字段离谱就算几次）。只报不拦。
    long GaugeAnomalies,
    // 最近一次离谱读数的字段身份（同一帧里多个字段离谱时是最后查到的那个）。
    GaugeAnomalyField GaugeAnomaly,
    // 最近一次离谱读数的取值。
    int GaugeAnomalyValue,
    // 因敌对列表分区拷贝失败而跳过的帧数（来源声明支持这张表，但这一帧读不出来）。
    long SkippedEnemyListFault = 0);
