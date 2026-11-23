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
