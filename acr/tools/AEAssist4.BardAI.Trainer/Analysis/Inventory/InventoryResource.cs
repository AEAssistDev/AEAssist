namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一行资源的记账方式。它决定这一行能不能被咎责——不是由数字决定，而是由
/// "产出过程能不能被观测完全解释"决定。
/// </summary>
internal enum InventoryAccounting
{
    /// <summary>
    /// 离散充能（碎心箭 / 九天连箭 / 侧风诱导箭）：库存只随复唱上涨、只随施放下降，
    /// 两个方向都能逐帧看见，所以"窗间长出来过几份"是观测事实，缺口可咎责。
    /// </summary>
    Charges,

    /// <summary>
    /// 量谱层数（诗心）：层数确实能逐帧看见，但产出受<b>在场那首歌</b>与概率判定约束，
    /// 缺口不能归因给选择，所以只报读数、不报咎责档。
    /// </summary>
    ObservedOnly,

    /// <summary>
    /// 只有窗头余量（DoT 剩余毫秒、尾声种类）：时间不产生库存，"攒了几份"这个问题不成立，
    /// 只报窗头那一刻的绝对值。
    /// </summary>
    Remainder,
}

/// <summary>
/// 库存账里一行的取数槽位。策略面与重放采样面都按这个槽位给值，账本身不知道数据从哪来。
/// </summary>
internal enum InventorySlot
{
    /// <summary>碎心箭充能（动作 36975）。</summary>
    HeartbreakShot,

    /// <summary>九天连箭充能（动作 3558）。</summary>
    EmpyrealArrow,

    /// <summary>侧风诱导箭复唱（动作 3562，单层充能）。</summary>
    Sidewinder,

    /// <summary>诗心层数（量谱）。</summary>
    PitchPerfect,

    /// <summary>尾声种类数（量谱，光辉序曲消耗）。</summary>
    Coda,

    /// <summary>烈毒咬箭剩余（状态 1200）。</summary>
    CausticBite,

    /// <summary>狂风蚀箭剩余（状态 1201）。</summary>
    Stormbite,
}

/// <summary>
/// 库存账的一行资源定义：键名、取数槽位、记账方式、上限、计量单位，以及"谁在花它"。
///
/// <para>
/// <b>这里没有单层复唱（<c>PerMs</c>）</b>。上一版按 <c>min(cap, carried + floor(elapsed / per))</c>
/// 推"可达上界"，那个量既不是上界（丢了小数进度），也用错了 <c>per</c>：
/// 军神歌的诗心判定会把碎心箭那一组复唱往前推（<c>BardGaugeModel.GrantRepertoire</c>），
/// 世界的复唱速率随歌与 proc 变，静态事实根本推不出来。用错的结果是账目自相矛盾：
/// <c>spentOutside(15) &gt; carried + gained(6)</c>。现在窗间涨了多少只数<b>逐帧观测到的增量</b>，
/// 不需要任何复唱模型（见 <see cref="WindowInventoryLedger"/>）。
/// </para>
/// <para>
/// <see cref="ConsumerGameIds"/> 是这一行的消耗归因白名单：只有这些动作的施放才算
/// "这个资源被花掉了"。没有白名单就没法把"少一发"归到具体是谁花的。
/// </para>
/// </summary>
internal sealed record InventoryResource(
    string Key,
    InventorySlot Slot,
    InventoryAccounting Accounting,
    int Cap,
    string Unit,
    IReadOnlyList<uint> ConsumerGameIds,
    string? Note = null);
