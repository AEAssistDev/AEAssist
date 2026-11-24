namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 某一时刻的库存快照（只读事实）：两种跑道给同一形状，episode 跑道从 <c>BardKpiSamples</c> 逐帧转写，
/// 重放跑道由 <see cref="InventoryRecorder"/> 逐帧记下。所有字段都是那一刻的原值，不做任何推算。
/// </summary>
internal readonly record struct InventorySample(
    // 采样时刻（战斗毫秒）。
    long AtMs,
    // 碎心箭充能层数。
    int HeartbreakCharges,
    // 九天连箭充能层数。
    int EmpyrealArrowCharges,
    // 侧风诱导箭充能层数（上限 1，等价于"复唱好了没有"）。
    int SidewinderCharges,
    // 诗心层数。
    int PitchPerfectStacks,
    // 当前这首歌的诗心上限（贤者歌是 0：那时诗心不攒层，账要能认出"不适用"）。
    int RepertoireCap,
    // 尾声种类数。
    int CodaCount,
    // 烈毒咬箭剩余（毫秒；0 = 没有）。
    long CausticRemainingMs,
    // 狂风蚀箭剩余（毫秒；0 = 没有）。
    long StormRemainingMs,
    // 哪些槽位这次真的读到了（0 = 全部已知）。未知不能写成 0：0 是「窗头池子空着」的可咎责事实，未知是「没看见」。
    // 两者判断相反。
    byte KnownMask = 0)
{
    /// <summary>这一格的读数是否可当真：掩码为 0（场景跑道 / default）时全部可当真，否则只认置位的槽位。</summary>
    public bool IsKnown(InventorySlot slot) =>
        KnownMask == 0 || (KnownMask & (1 << (int)slot)) != 0;

    /// <summary>按槽位取这一行的库存量；未知槽位当场抛（不静默返回 0）。</summary>
    public long ValueOf(InventorySlot slot) => slot switch
    {
        InventorySlot.HeartbreakShot => HeartbreakCharges,
        InventorySlot.EmpyrealArrow => EmpyrealArrowCharges,
        InventorySlot.Sidewinder => SidewinderCharges,
        InventorySlot.PitchPerfect => PitchPerfectStacks,
        InventorySlot.Coda => CodaCount,
        InventorySlot.CausticBite => CausticRemainingMs,
        InventorySlot.Stormbite => StormRemainingMs,
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Unknown inventory slot."),
    };

    /// <summary>按槽位取这一行的上限；诗心随歌变，所以上限也从快照里读。</summary>
    public int CapOf(InventorySlot slot, int declaredCap) =>
        slot == InventorySlot.PitchPerfect ? RepertoireCap : declaredCap;
}
