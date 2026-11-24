namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一格的档位。除 <see cref="Headroom"/> 外每一档都是「不能咎责」的如实说明，不是「原因不明」的兜底。</summary>
internal enum InventoryRowKind
{
    /// <summary>窗头到手量等于上限：这一格没有缺口。</summary>
    Full,

    /// <summary>
    /// 窗间库存下界加起来都到不了上限（<c>CapacityLowerBound &lt; Cap</c>）：就算一发都不花也攒不满，
    /// 所以缺口归产出、不归选择。下界已含「窗间花掉的」这份消耗证据，因此这一档比只数增量时窄。
    /// </summary>
    RegenCapped,

    /// <summary>窗间库存下界已经够攒满（<c>CapacityLowerBound &gt;= Cap</c>），窗头却空着：缺口只能来自窗外的消耗，这一档可咎责。</summary>
    Headroom,

    /// <summary>这一行在这个窗里不适用（例如贤者歌不给诗心，上限为 0）。</summary>
    NotApplicable,

    /// <summary>量谱层数（诗心）：读数是真的，但产出受在场那首歌与概率判定约束，缺口不可能归因给选择。永远不可咎责。</summary>
    ObservedOnly,

    /// <summary>没有被动恢复（DoT 剩余毫秒、尾声种类）：时间不产生库存，「攒了几份」不成立，只报窗头余量；<c>Arrived = 0</c> 即窗头没在身上。</summary>
    TimeUnbounded,

    /// <summary>
    /// 这一行没有窗头读数：数据源压根没给那一列，不是「读到了 0」，也不是「这个资源不适用」。真机日志里只有
    /// <c>use</c> 行（施放那一刻的池子），没有逐帧 gauge，所以 arrived / headroom / capacityLowerBound /
    /// increments 都无从谈起，也不能当 0。这一档永远不可咎责；带 <c>chgBefore</c> 的充能施放不为零时改标 <see cref="Partial"/>。
    /// </summary>
    Unobserved,

    /// <summary>
    /// 日志跑道：**部分列可判**。窗头快照仍然不存在（所以这一档也不可咎责），但这一段里有带 <c>chgBefore</c> 的充能施放，
    /// 于是 <see cref="LogChargeTally.BankableOutside"/> 可以逐发算出来——不把「没有窗头快照」错读成「整行无法判定」。
    /// 放在 <see cref="Unobserved"/> 之后是刻意的：既有档位的数值不变，队列的 <c>Kind</c> 文案只多一个 <c>partial</c>。
    /// </summary>
    Partial,
}

/// <summary>
/// 库存账的一格：某个爆发窗起点上、某一行资源的观测读数与可咎责判决。
/// <para>
/// <see cref="CarriedOver"/> 是上一窗结束时的库存；<see cref="Increments"/> 是窗间逐帧采样里观测到的正向增量之和
/// （不按复唱推：复唱速率随歌与 proc 变，静态事实推不出来）。
/// </para>
/// <para>
/// <see cref="CapacityLowerBound"/> 是窗间库存的模型无关下界，取 <c>CarriedOver + Increments</c> 与
/// <c>Arrived + SpentOutside</c> 里大的那个（每一发消耗自身也在证明产出）；它只是下界，100ms 采样看不见
/// 「同一帧长出来又打出去」的那一层，也不能反过来当超发判据（动作队列允许提前
/// <c>CombatScheduler.ActionQueueWindowMs</c> 放行）。它<b>不</b>钳到 <see cref="Cap"/>：池只装得下 Cap 份，
/// 窗间却可以长出来更多份，「窗头能不能攒满」是拿这一列与 Cap 比。
/// </para>
/// <para>
/// <see cref="Arrived"/> 是窗开那一刻真实到手的量，<see cref="Headroom"/> = <c>Cap - Arrived</c> 是窗头空着的格数；
/// <see cref="SpentOutside"/> / <see cref="UsedInside"/> 是上一窗结束到本窗开之间 / 本窗内被消耗的次数（按白名单数施放）。
/// </para>
/// <para>
/// <see cref="LogCharges"/> 只在日志跑道非 null：按发记下窗外「可判 / 可攒 / 只能搬移」的计数，且<b>不按缺口截断</b>
/// ——日志里 headroom 本身未知，拿 0 去截会把「可判两发」读成「一发都攒不了」。
/// </para>
/// <para>
/// <see cref="Inconsistent"/> 只在<b>不可能状态</b>上置真（<c>Arrived &gt; Cap</c>）；它恒为假是账可信的前提，不为假时先修账。
/// </para>
/// <para>
/// 单位：充能行是份数；诗心行 <see cref="Arrived"/>/<see cref="Cap"/> 是层数而 <see cref="SpentOutside"/>/
/// <see cref="UsedInside"/> 是发数（一发清 4 层）；DoT 行是毫秒。诗心行的 <see cref="Headroom"/> 与
/// <see cref="CapacityLowerBound"/> 为 <c>null</c>（产出受歌与 0.8 概率门控）；DoT/尾声行保留 Headroom 但
/// <see cref="CapacityLowerBound"/> 为 null（时间不产生库存）。
/// </para>
/// </summary>
internal sealed record InventoryResourceRow(
    string Key,
    string Unit,
    int Cap,
    long CarriedOver,
    long Arrived,
    long? Headroom,
    long Increments,
    long? CapacityLowerBound,
    long SpentOutside,
    long UsedInside,
    InventoryRowKind Kind,
    bool Inconsistent,
    long SampledAtMs,
    string? Note,
    // 日志跑道逐发判出来的窗外充能账；episode / replay 两条跑道恒为 null（它们的 c 由 `GapQueue` 现算）。
    // 放在最后并给默认值，是为了让那两条跑道的构造点与输出一个字节都不动。
    LogChargeTally? LogCharges = null)
{
    /// <summary>这一格是否构成"可咎责的缺口"（攒得满、却没攒到窗头）。</summary>
    public bool IsAttributable => Kind == InventoryRowKind.Headroom && !Inconsistent;

    /// <summary>这一格的缺口是否被产出约束解释掉了（不可咎责）。</summary>
    public bool IsRegenCapped => Kind == InventoryRowKind.RegenCapped;
}
