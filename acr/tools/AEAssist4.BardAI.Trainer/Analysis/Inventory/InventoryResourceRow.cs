namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一格的档位。除了 <see cref="Headroom"/>，每一档都是"不能咎责"的如实说明，
/// 不是"原因不明"的兜底。
/// </summary>
internal enum InventoryRowKind
{
    /// <summary>窗头到手量等于上限：这一格没有缺口。</summary>
    Full,

    /// <summary>
    /// 窗间库存下界加起来都到不了上限（<c>CapacityLowerBound &lt; Cap</c>）：
    /// 从看得见的读数看，就算一发都不花也攒不满，所以缺口归产出、不归选择。这一档不能拿去咎责。
    /// 下界已经含了"窗间花掉的"这份消耗证据（见 <see cref="InventoryResourceRow"/>），
    /// 所以这一档比只数增量时窄得多——它不再把"其实攒得满、只是被花在窗外"的窗说成攒不满。
    /// </summary>
    RegenCapped,

    /// <summary>
    /// 窗间库存下界已经够攒满（<c>CapacityLowerBound &gt;= Cap</c>），窗头却空着：
    /// 缺口只能来自窗外的消耗，即"攒得出来但被花掉了"。这一档是可咎责的缺口。
    /// </summary>
    Headroom,

    /// <summary>这一行在这个窗里不适用（例如贤者歌不给诗心，上限为 0）。</summary>
    NotApplicable,

    /// <summary>
    /// 量谱层数（诗心）：读数是真的，但产出受在场那首歌与概率判定约束，
    /// 缺口不可能归因给选择。这一档<b>永远不可咎责</b>，只报窗头层数与发数。
    /// </summary>
    ObservedOnly,

    /// <summary>
    /// 没有被动恢复（DoT 剩余毫秒、尾声种类）：时间不产生库存，"攒了几份"不成立，
    /// 所以只报窗头余量，不参与缺口归因。<c>Arrived = 0</c> 就是"窗头那一刻 DoT 没在身上"。
    /// </summary>
    TimeUnbounded,

    /// <summary>
    /// 这一行没有窗头读数：数据源压根没给那一列，不是"读到了 0"，也不是"这个资源不适用"。
    /// 真机日志里只有 <c>use</c> 行（施放那一刻的池子），没有逐帧 gauge，所以 arrived / headroom /
    /// capacityLowerBound / increments 都无从谈起；<b>不能把它们当 0</b>——0 是"窗头池子空着"这个
    /// 可咎责的判断，而未知只是没看见。能精确给的只有窗内/窗外施放数，与逐发的 <c>c</c>。
    /// 这一档永远不可咎责（<see cref="InventoryResourceRow.IsAttributable"/> 为 false）。
    /// 这一段里带 <c>chgBefore</c> 的充能施放不为零时改标 <see cref="Partial"/>：窗头仍然未知，
    /// 但逐发可判的那几列有读数了。
    /// </summary>
    Unobserved,

    /// <summary>
    /// 日志跑道：**部分列可判**。窗头快照仍然不存在（arrived / headroom / capacityLowerBound /
    /// increments 依旧未知，所以这一档也不可咎责），但这一段里有带 <c>chgBefore</c> 的充能施放，
    /// 于是 <see cref="LogChargeTally.BankableOutside"/> 可以逐发算出来——新增这一档就是为了
    /// 不把"没有窗头快照"错读成"整行无法判定"。
    ///
    /// <para>
    /// 放在 <see cref="Unobserved"/> 之后是刻意的：既有档位的数值不变，队列的 <c>Kind</c> 文案
    /// 也只是多一个 <c>partial</c>，episode / replay 两条跑道永远走不到这一档。
    /// </para>
    /// </summary>
    Partial,
}

/// <summary>
/// 库存账的一格：某个爆发窗起点上、某一行资源的观测读数与可咎责判决。
///
/// <para>
/// <see cref="CarriedOver"/> 是上一窗结束时的库存；<see cref="Increments"/> 是窗间逐帧采样里
/// <b>观测到的正向增量之和</b>（不是按复唱推的份数：复唱速率随歌与 proc 变，静态事实推不出来）。
/// </para>
/// <para>
/// <see cref="CapacityLowerBound"/> 是窗间库存的<b>模型无关下界</b>，取两个下界里大的那个：
/// 记 a=窗头到手、c=窗间起点携带、g=期间真的长出来过多少、s=窗间花掉、
/// o≥0=满层溢出损失，行内恒等式是 <c>a = c + g − s − o</c>，于是 <c>c + g = a + s + o ≥ a + s</c>。
/// 也就是说"这段时间至少长出来过多少"既不低于 <c>c + Increments</c>（逐帧看到的增量），
/// 也不低于 <c>Arrived + SpentOutside</c>（每一发消耗自身也在证明产出）。只取前者会把同一行里
/// 已经攥在手上的消耗证据整个扔掉。它仍然只是下界：100ms 采样看不见"同一帧长出来又打出去"的那一层，
/// 所以它可能低于真实产出，不能拿来当硬上界用。它也<b>不</b>钳到 <see cref="Cap"/>：池只装得下
/// <see cref="Cap"/> 份，窗间却可以长出来更多份（长出来就被打掉），钳了会让这一列比同一行摆着的
/// 消耗证据还小。"窗头<b>能不能</b>攒满"是拿这一列与 <see cref="Cap"/> 比，不是把它压到 Cap 以下。
/// <see cref="Arrived"/> 是窗开那一刻真实到手的量，<see cref="Headroom"/> = <c>Cap - Arrived</c>
/// 是窗头空着的格数。
/// </para>
/// <para>
/// <see cref="SpentOutside"/> 是上一窗结束到本窗开之间这个资源被消耗的次数（按白名单数施放），
/// <see cref="UsedInside"/> 是本窗内被消耗的次数（收益侧读数）。
/// </para>
/// <para>
/// <see cref="LogCharges"/> 只在日志跑道非 null：它按发记下窗外"可判 / 可攒 / 只能搬移"的计数。
/// 那几列**不按缺口截断**——日志里缺口（headroom）本身是未知，拿 0 去截会把"可判两发"读成
/// "一发都攒不了"，那正是这次要修的错。
/// </para>
/// <para>
/// <see cref="Inconsistent"/> 是账的护栏，只在<b>不可能状态</b>上置真：<c>Arrived &gt; Cap</c>
/// （上限声明或采样出错）。这一位<b>恒为假</b>是账可信的前提；不为假时先修账，不要拿去判玩家。
/// </para>
/// <para>
/// <see cref="SpentOutside"/> 与 <see cref="CapacityLowerBound"/> 现在有硬关系：
/// <c>Arrived + SpentOutside &lt;= CapacityLowerBound</c>（恒成立，除非出现不可能状态才可能被
/// <see cref="Inconsistent"/> 标出来）。这正是下界取 <c>Arrived + SpentOutside</c> 的那一半的目的。
/// 它<b>不</b>反过来当"超发"判据：
/// 世界的动作队列允许提前 <c>CombatScheduler.ActionQueueWindowMs</c>（500ms）接受一发，
/// 并在充能刚好转好的那一刻放出来——那一层从没在两帧读数之间出现过（实测 <c>free</c> 的
/// 20 发碎心箭里有 6 发前后帧都是 0）。所以下界只能被消耗证据抬高，不能反过来把消耗说成矛盾。
/// </para>
/// <para>
/// 单位：充能行是份数；诗心行 <see cref="Arrived"/>/<see cref="Cap"/> 是层数，
/// 而 <see cref="SpentOutside"/>/<see cref="UsedInside"/> 是<b>发数</b>（一发清 4 层）。
/// DoT 行是毫秒。
/// </para>
/// <para>
/// <see cref="Headroom"/> 与 <see cref="CapacityLowerBound"/> 在诗心行给 <c>null</c>：
/// 诗心产出受在场那首歌与 0.8 概率门控，窗头层数补不满不能归因给选择，给它一个 headroom
/// 就会被读成"缺口可算"。DoT/尾声行保留 <see cref="Headroom"/>（窗头余量就是它们的读数），
/// 但 <see cref="CapacityLowerBound"/> 为 <c>null</c>：时间不产生库存，"攒了几份"不成立。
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
    // 日志跑道逐发判出来的窗外充能账；episode / replay 两条跑道恒为 null（它们的 c 来自逐帧采样，
    // 由 `GapQueue.ChargeNumbersOf` 现算，不需要这一层缓存）。放在最后并给默认值，是为了让那两条
    // 跑道的构造点与输出一个字节都不动。
    LogChargeTally? LogCharges = null)
{
    /// <summary>这一格是否构成"可咎责的缺口"（攒得满、却没攒到窗头）。</summary>
    public bool IsAttributable => Kind == InventoryRowKind.Headroom && !Inconsistent;

    /// <summary>这一格的缺口是否被产出约束解释掉了（不可咎责）。</summary>
    public bool IsRegenCapped => Kind == InventoryRowKind.RegenCapped;
}
