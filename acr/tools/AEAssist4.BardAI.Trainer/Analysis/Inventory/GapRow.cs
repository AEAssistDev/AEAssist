using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 缺口队列的一行：<c>(集, 场景, 窗序号, 资源)</c> 上的账本读数，加上"这段缺口里有多少充能是本来省得下的"。
///
/// <para>
/// <b>它只陈述事实与算式，不给建议</b>：哪一行值不值得改判据，是下一阶段的事。这一行能自己回答的
/// 只有"这个窗头差几层"（<see cref="Headroom"/>）、"窗间花掉几次"（<see cref="SpentOutside"/>）、
/// "其中几次可无损扣住"（<see cref="BankableCharges"/>）、"其中几次只能相位搬移"
/// （<see cref="PhaseShiftable"/>），以及按窗内倍率折算的威力：<see cref="GrossPotencyAtStake"/> /
/// <see cref="DeliverablePotencyAtStake"/>，加上相位搬移那列的净额
/// <see cref="PhaseShiftNetPotencyAtStake"/>（能算才算）。
/// </para>
/// <para>
/// <b>两列必须分开</b>：<see cref="BankableCharges"/> 是"扣住不花也不溢出"的那部分，符号为正；
/// <see cref="PhaseShiftable"/> 只出现在单充能动作上——扣住不消费只是把下一次就绪整体后移
/// （复唱在消费那一刻才起算），窗内少打一发、那一发只多吃到倍率，净额恒负。后者既不是无损也不是
/// 上行空间，所以它不进 <see cref="Actionable"/>、不进排序。
/// </para>
/// <para>
/// <b>毛额与可兑现也是两列，读收益只读后者</b>：<see cref="GrossPotencyAtStake"/>
/// <b>假设攒下的层都能在窗内花掉</b>，它只表示倍率差；<see cref="DeliverablePotencyAtStake"/>
/// 把毛额里的 <see cref="BankableCharges"/> 换成它与 <see cref="SpareWeaveSlots"/> 的较小者——
/// 后者是"窗内腾得出的格数"，已经扣掉本行自己的窗内施放（<see cref="UsedInside"/>）与同窗其它 oGCD 的占用
/// （<see cref="OtherOgcdUsesInside"/>）。格数不够时毛额会系统性多报，队列按可兑现排序，就是这个理由。
/// </para>
/// <para>
/// <b>计数与证据分开</b>：<see cref="BankableCharges"/> / <see cref="PhaseShiftable"/> 按缺口截断
/// （<see cref="Actionable"/> 的口径）；<see cref="BankableRaw"/> / <see cref="PhaseShiftRaw"/> 是未截断
/// 的计数——窗头缺 3 层而窗间打掉 5 发时，截断会把"其实打掉了几发"这层证据吃掉，满缺口行之间
/// 就分不出谁更满。
/// </para>
/// <para>
/// 排序（<see cref="GapQueue.Sort"/>）：<see cref="DeliverablePotencyAtStake"/> 降序、null 最后，然后按
/// <see cref="Resource"/> 字典序、再按 <see cref="Set"/> / <see cref="Scenario"/> / <see cref="WindowIndex"/>。
/// 同一输入因此逐位可复现——没有时间戳、没有依插入顺序的并列。
/// </para>
/// </summary>
/// <param name="Set">`--sets` 里的集名（`selection` 或 fflogs 集名）。</param>
/// <param name="Probe">读数来源：`episode`（episode 跑道）或 `replay`（世界出手日志）；两把尺子不可比。</param>
/// <param name="Scenario">场景名（selection 的五场，或 `<c>{set}#{rank}</c>`）。</param>
/// <param name="Resource">账本行键（`heartbreak-shot`、`empyreal-arrow`、`pitch-perfect`、`dot:caustic-bite`…）。</param>
/// <param name="WindowIndex">窗序号（从 0 起，与账本的 `window N` 对齐）。</param>
/// <param name="WindowStartMs">窗头（团辅最早施放拍）毫秒。</param>
/// <param name="WindowLengthMs">窗长毫秒（连通分量外凸包）。</param>
/// <param name="WeaveSlotsEstimate">这一窗**估计**能腾出几个织入格（见 <see cref="InventoryWeaveCapacity"/>）：
/// 整 GCD 槽 × 每槽两发，减去窗头排班强制占掉的件数。**不是严格上界也不是严格下界**——窗尾不完整的槽被丢掉
/// （偏小）、GCD 网格其实锚在爆发锚点而不是窗头（偏大）、同窗其它 oGCD 的占用这里没扣（偏大，最大的一项，
/// 见 <see cref="OtherOgcdUsesInside"/>）。</param>
/// <param name="Arrived">窗头到手量（账本 <c>Arrived</c> 原值）。</param>
/// <param name="Cap">该资源的充能/层数上限（账本 <c>Cap</c> 原值）。</param>
/// <param name="Headroom">窗头缺多少（账本 <c>Headroom</c>；诗心为 null）。</param>
/// <param name="SpentOutside">窗间（上一窗结束 → 本窗头）花掉的次数（账本原值）。</param>
/// <param name="UsedInside">窗内花掉的次数（账本原值）。它已经占掉的格不在本行的可兑现范围里。</param>
/// <param name="OtherOgcdUsesInside">同窗里**除本资源外**、排班之外的 oGCD 施放数：按世界动作表的类别数，
/// 不写动作 id 名单。它是 <see cref="WeaveSlotsEstimate"/> 没扣的最大一项（reference#1 首窗：碎心箭行 6 发，
/// dot 行 10 发；全语料最大 10）。</param>
/// <param name="SpareWeaveSlots"><c>max(0, WeaveSlotsEstimate − 窗内排班之外的 oGCD 施放数)</c>：
/// 本行自己的窗内施放也占格，所以 `UsedInside` 已含在扣掉的占用里。</param>
/// <param name="Kind">队列口径的分档：账本的 `full`/`regen-capped`/`headroom`/`observed-only`/`time-unbounded`/`not-applicable`/`unobserved`/`partial`，
/// 或在 `headroom` 上只有相位搬移时标成 `phase-shift`（见 <see cref="GapWhy.KindLabelOf"/>）。</param>
/// <param name="ChargeZoneMs">攒层区毫秒数 = `cap × per`（职业事实，忽略歌加速，见 <see cref="InventoryChargeZone"/>）；
/// 它是 <c>c = 0</c> 时的可无损扣住宽度，不是窗间的固定边界；非充能资源为 null。</param>
/// <param name="WindowLeadMs">本窗头距**上一窗结束**的毫秒数（首个窗以 0 为上一窗结束，与账本同一口径）。</param>
/// <param name="BankableCharges">窗间消费里**可无损扣住**的充能数：逐发按那一发消费时的层数 <c>c</c> 判
/// <c>c &lt; cap</c> 且 <c>W − 该发时刻 ≤ (cap − c) × per</c>，上限 <see cref="Headroom"/>。</param>
/// <param name="BankableRaw">同一判据下**未截断**的计数（≥ <see cref="BankableCharges"/>）：只做展示，
/// 不进 <see cref="Actionable"/>；缺口满格时它才是"窗间其实打掉了几发"的证据。</param>
/// <param name="PhaseShiftable">单充能动作里落在 `[W − per, W)` 的窗间消费数（扣住只是把下一次就绪后移），
/// 上限 <see cref="Headroom"/>；多充能资源恒为 0。</param>
/// <param name="PhaseShiftRaw">同一判据下未截断的计数（≥ <see cref="PhaseShiftable"/>），只做展示。</param>
/// <param name="Actionable">`Kind == headroom &amp;&amp; !Inconsistent &amp;&amp; BankableCharges &gt; 0`——
/// **只用无损那一列**，相位搬移不算。</param>
/// <param name="Why">一句话说明这一行为什么可咎责 / 不可咎责（分支见 <see cref="GapWhy"/>）。</param>
/// <param name="PotencyPerCast">这一发的基础威力（职业事实）；不可归因的行不给。</param>
/// <param name="WindowMultiplier">窗内最高倍率（三件团辅状态同时在场的时刻，见 <see cref="GapWindowMultiplier"/>）；
/// 取不到为 null。</param>
/// <param name="GrossPotencyAtStake">**毛额**：`BankableCharges × PotencyPerCast × (WindowMultiplier − 1)`，
/// <b>假设攒下的层都能在窗内花掉</b>——只表示倍率差，不是收益；任一因子取不到为 null。</param>
/// <param name="DeliverablePotencyAtStake">**可兑现**：`min(BankableCharges, SpareWeaveSlots) × PotencyPerCast ×
/// (WindowMultiplier − 1)`——在这个估计下窗内腾得出的格能兑现的威力。同样的 null 规则；窗内腾得出的格数
/// 不够时它严格小于毛额，为 0 表示这一窗一格也腾不出来。</param>
/// <param name="PhaseShiftNetPotencyAtStake">`PhaseShiftable × (PotencyPerCast × (WindowMultiplier − 1) − PotencyPerCast)`
/// = `PhaseShiftable × PotencyPerCast × (WindowMultiplier − 2)`：扣住一发单充能动作 = 窗内少打一发 +
/// 那一发搬进窗里多吃的倍率。这个式子**有前提**（见 <see cref="PhaseShiftPremise"/>）：扣住真的会丢一发。
/// 位移短于复唱时前提不成立（扣住只是把就绪整体后移，丢不丢发取决于剩余战斗长度），此时这一列为 null
/// 并在 <see cref="Why"/> 里写明原因——不编一个收益数。同样的 null 规则；不参与排序、不进 `Actionable`。</param>
/// <param name="JudgeableOutside">日志跑道窗间带 `chgBefore` 的充能施放数（可逐发判的发数）；其余跑道为 null。
/// 它为 0 表示这一行没有可判的施放（不是"判了但攒不下"）。</param>
/// <param name="PhaseShiftPremise">相位搬移净额那一列的前提；只在它可算或可判时给出，其余跑道为 null。
/// 前提不成立时这里写的是"为什么算不了"，与 <see cref="Why"/> 同一句。</param>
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
