using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 缺口队列的一行：<c>(集, 场景, 窗序号, 资源)</c> 上的账本读数，加上「这段缺口里有多少充能是本来省得下的」。
/// 它只陈述事实与算式，不给建议。
/// <para>
/// 两列必须分开：<see cref="BankableCharges"/> 是「扣住不花也不溢出」的那部分（符号为正）；
/// <see cref="PhaseShiftable"/> 只出现在单充能动作上——扣住不消费只是把下一次就绪整体后移（复唱在消费那一刻才起算），
/// 窗内少打一发、那一发只多吃到倍率，净额恒负，所以它不进 <see cref="Actionable"/>、不进排序。
/// </para>
/// <para>
/// 毛额与可兑现也是两列，读收益只读后者：<see cref="GrossPotencyAtStake"/> 假设攒下的层都能在窗内花掉，只表示倍率差；
/// <see cref="DeliverablePotencyAtStake"/> 把 <see cref="BankableCharges"/> 换成它与 <see cref="SpareWeaveSlots"/> 的较小者，
/// 后者已扣掉本行自己的窗内施放与同窗其它 oGCD 的占用，格数不够时毛额会系统性多报。
/// </para>
/// <para>
/// 计数与证据分开：<see cref="BankableCharges"/> / <see cref="PhaseShiftable"/> 按缺口截断（<see cref="Actionable"/> 的口径），
/// <see cref="BankableRaw"/> / <see cref="PhaseShiftRaw"/> 是未截断的计数——窗头缺 3 层而窗间打掉 5 发时，
/// 截断会把「其实打掉了几发」这层证据吃掉，满缺口行之间就分不出谁更满。
/// </para>
/// <para>
/// 排序（<see cref="GapQueue.Sort"/>）：<see cref="DeliverablePotencyAtStake"/> 降序、null 最后，再按
/// <see cref="Resource"/> 字典序与 <see cref="Set"/> / <see cref="Scenario"/> / <see cref="WindowIndex"/>；没有时间戳。
/// </para>
/// </summary>
/// <param name="OtherOgcdUsesInside">同窗里除本资源外、排班之外的 oGCD 施放数；它是 <see cref="WeaveSlotsEstimate"/> 没扣的最大一项。</param>
/// <param name="SpareWeaveSlots"><c>max(0, WeaveSlotsEstimate − 窗内排班之外的 oGCD 施放数)</c>，本行自己的窗内施放已含在扣掉的占用里。</param>
/// <param name="ChargeZoneMs">攒层区毫秒数 = cap × per（<c>c = 0</c> 时的可无损扣住宽度，不是窗间的固定边界）；非充能资源为 null。</param>
/// <param name="WindowLeadMs">本窗头距上一窗结束的毫秒数（首个窗以 0 为上一窗结束，与账本同一口径）。</param>
/// <param name="BankableCharges">窗间消费里可无损扣住的充能数，上限 <see cref="Headroom"/>。</param>
/// <param name="PhaseShiftable">单充能动作里落在 <c>[W − per, W)</c> 的窗间消费数，上限 <see cref="Headroom"/>；多充能资源恒为 0。</param>
/// <param name="Actionable">只用无损那一列（相位搬移不算），且数不矛盾时才为真。</param>
/// <param name="Why">一句话说明这一行为什么可咎责 / 不可咎责（分支见 <see cref="GapWhy"/>）。</param>
/// <param name="GrossPotencyAtStake">毛额：只表示倍率差，不是收益；任一因子取不到为 null。</param>
/// <param name="DeliverablePotencyAtStake">可兑现：null 表示算不了，0 表示这一窗一格也腾不出来。</param>
/// <param name="PhaseShiftNetPotencyAtStake">相位搬移的净额；前提不成立时为 null 并在 <see cref="Why"/> 里写明原因，不编一个收益数。</param>
/// <param name="JudgeableOutside">日志跑道窗间带 `chgBefore` 的充能施放数；为 0 表示这一行没有可判的施放（不是判了但攒不下）。</param>
/// <param name="PhaseShiftPremise">相位搬移净额那一列的前提；不可算时写的是为什么算不了，与 <see cref="Why"/> 同一句。</param>
internal sealed record GapRow(
    string Set,
    string Probe,
    string Scenario,
    string Resource,
    int WindowIndex,
    long WindowStartMs,
    long WindowLengthMs,
    int WeaveSlotsEstimate,
    long Arrived,
    int Cap,
    long? Headroom,
    long SpentOutside,
    long UsedInside,
    long OtherOgcdUsesInside,
    int SpareWeaveSlots,
    string Kind,
    long? ChargeZoneMs,
    long WindowLeadMs,
    long BankableCharges,
    long BankableRaw,
    long PhaseShiftable,
    long PhaseShiftRaw,
    bool Actionable,
    string Why,
    float? PotencyPerCast,
    float? WindowMultiplier,
    float? GrossPotencyAtStake,
    float? DeliverablePotencyAtStake,
    float? PhaseShiftNetPotencyAtStake,
    // 日志跑道多出的两列：放在最后并给默认值，且 null 时不进 JSON——episode / replay 两条跑道的
    // 输出（控制台与报告）因此逐字节不变。
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? JudgeableOutside = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PhaseShiftPremise = null);
