namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一行资源的记账方式：决定这一行能不能被咎责，即产出过程能不能被观测完全解释。</summary>
internal enum InventoryAccounting
{
    /// <summary>离散充能（碎心箭 / 九天连箭 / 侧风诱导箭）：库存只随复唱上涨、只随施放下降，两个方向都能逐帧看见，缺口可咎责。</summary>
    Charges,

    /// <summary>量谱层数（诗心）：层数能逐帧看见，但产出受在场那首歌与概率门控约束，只报读数、不报咎责档。</summary>
    ObservedOnly,

    /// <summary>只有窗头余量（DoT 剩余毫秒、尾声种类）：时间不产生库存，「攒了几份」不成立，只报窗头那一刻的绝对值。</summary>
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
/// 库存账的一行资源定义：键名、取数槽位、记账方式、上限、计量单位，以及「谁在花它」。
/// 窗间涨了多少只数逐帧观测到的正向增量，不按复唱模型推算（复唱速率随歌与 proc 变，静态事实推不出来）。
/// <see cref="ConsumerGameIds"/> 是这一行的消耗归因白名单：只有这些动作的施放才算这个资源被花掉了。
/// </summary>
internal sealed record InventoryResource(
    string Key,
    InventorySlot Slot,
    InventoryAccounting Accounting,
    int Cap,
    string Unit,
    IReadOnlyList<uint> ConsumerGameIds,
    string? Note = null);
