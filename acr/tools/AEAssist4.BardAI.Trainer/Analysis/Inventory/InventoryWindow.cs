namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 库存账的一窗：区间 <c>[StartMs, EndMs)</c> 加上这一窗起点上每一行资源的读数。
///
/// <para>
/// <see cref="Index"/> 从 0 起，按窗的先后顺序编号；窗与窗之间不重叠（见
/// <see cref="WindowInventoryWindows"/>）。
/// </para>
/// </summary>
internal sealed record InventoryWindow(
    int Index,
    long StartMs,
    long EndMs,
    IReadOnlyList<InventoryResourceRow> Rows)
{
    /// <summary>这个窗覆盖多长（毫秒）。</summary>
    public long LengthMs => EndMs - StartMs;

    /// <summary>
    /// 这一窗**估计**能腾出几个织入格给攒下的层（见 <see cref="InventoryWeaveCapacity"/>）：窗长按整 GCD 槽取整、
    /// 每槽两发，再扣掉窗内排班强制要交的 oGCD 件数。
    /// <b>不是严格上界也不是严格下界</b>：窗尾不完整的槽被丢掉（偏小）、GCD 网格其实锚在爆发锚点而不是窗头
    /// （偏大）、同窗其它 oGCD 的实际占用没扣（偏大，最大的一项，见 <see cref="InventoryWeaveOccupancy"/>）。
    /// </summary>
    public int WeaveSlotsEstimate => InventoryWeaveCapacity.EstimateOf(StartMs, EndMs);

    /// <summary>取某一行的读数；行不存在当场抛（不静默造假行）。</summary>
    public InventoryResourceRow RowOf(string key)
    {
        for (var index = 0; index < Rows.Count; index++)
        {
            if (string.Equals(Rows[index].Key, key, StringComparison.Ordinal))
                return Rows[index];
        }

        throw new ArgumentOutOfRangeException(nameof(key), key, "Inventory row key is not part of the ledger.");
    }
}
