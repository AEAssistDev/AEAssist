namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 缺口队列的一行：<c>(集, 场景, 窗序号, 资源)</c> 上的账本读数，加上"这段缺口里有多少充能是本来省得下的"。
///
/// <para>
/// <b>它只陈述事实与算式，不给建议</b>：哪一行值不值得改判据，是下一阶段的事。这一行能自己回答的
/// 只有"这个窗头差几层"（<see cref="Headroom"/>）、"窗间花掉几次"（<see cref="SpentOutside"/>）、
/// "其中几次可无损扣住"（<see cref="BankableCharges"/>）、"其中几次只能相位搬移"
/// （<see cref="PhaseShiftable"/>），以及两列各自按窗内倍率折算值多少威力
/// （<see cref="PotencyAtStake"/> / <see cref="PhaseShiftNetPotencyAtStake"/>，能算才算）。
/// </para>
/// <para>
/// <b>两列必须分开</b>：<see cref="BankableCharges"/> 是"扣住不花也不溢出"的那部分，符号为正；
/// <see cref="PhaseShiftable"/> 只出现在单充能动作上——扣住不消费只是把下一次就绪整体后移
/// （复唱在消费那一刻才起算），窗内少打一发、那一发只多吃到倍率，净额恒负。后者既不是无损也不是
/// 上行空间，所以它不进 <see cref="Actionable"/>、不进排序。
/// </para>
/// <para>
/// <b>计数与证据分开</b>：<see cref="BankableCharges"/> / <see cref="PhaseShiftable"/> 按缺口截断
/// （<see cref="Actionable"/> 的口径）；<see cref="BankableRaw"/> / <see cref="PhaseShiftRaw"/> 是未截断
/// 的计数——窗头缺 3 层而窗间打掉 5 发时，截断会把"其实打掉了几发"这层证据吃掉，满缺口行之间
/// 就分不出谁更满。
/// </para>
/// <para>
/// 排序（<see cref="GapQueue.Sort"/>）：<see cref="PotencyAtStake"/> 降序、null 最后，然后按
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
/// <param name="Arrived">窗头到手量（账本 <c>Arrived</c> 原值）。</param>
/// <param name="Cap">该资源的充能/层数上限（账本 <c>Cap</c> 原值）。</param>
/// <param name="Headroom">窗头缺多少（账本 <c>Headroom</c>；诗心为 null）。</param>
/// <param name="SpentOutside">窗间（上一窗结束 → 本窗头）花掉的次数（账本原值）。</param>
/// <param name="UsedInside">窗内花掉的次数（账本原值）。</param>
/// <param name="Kind">队列口径的分档：账本的 `full`/`regen-capped`/`headroom`/`observed-only`/`time-unbounded`/`not-applicable`，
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
/// <param name="PotencyAtStake">`BankableCharges × PotencyPerCast × (WindowMultiplier − 1)`；任一因子取不到为 null。</param>
/// <param name="PhaseShiftNetPotencyAtStake">`PhaseShiftable × (PotencyPerCast × (WindowMultiplier − 1) − PotencyPerCast)`
/// = `PhaseShiftable × PotencyPerCast × (WindowMultiplier − 2)`，**恒为负**：扣住一发单充能动作 =
/// 窗内少打一发 + 那一发搬进窗里多吃的倍率，净额只有在倍率差抵得过那一发本身（`f ≥ 2`）时才为正。
/// 同样的 null 规则；不参与排序、不进 `Actionable`。</param>
internal sealed record GapRow(
    string Set,
    string Probe,
    string Scenario,
    string Resource,
    int WindowIndex,
    long WindowStartMs,
    long WindowLengthMs,
    long Arrived,
    int Cap,
    long? Headroom,
    long SpentOutside,
    long UsedInside,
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
    float? PotencyAtStake,
    float? PhaseShiftNetPotencyAtStake);
