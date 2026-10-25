namespace AEAssist4.CombatRoutine.Ui;

/// <summary>一个段：段标题的 i18n key（null = 无标题）+ 段内控件（保持声明顺序）。</summary>
internal readonly record struct UiSection(
    // 段标题键；null 表示这些控件不属于任何段。
    string? Key,
    // 段内控件，顺序即声明顺序。
    IReadOnlyList<Contracts.UiControl> Controls);

// 按 SectionKey 切段。判据只有两条：**首次出现顺序**与**段内声明顺序**，
// 都不许排序——顺序对用户就是"先看哪个开关"。
internal static class UiSections
{
    public static IReadOnlyList<UiSection> Group(IReadOnlyList<Contracts.UiControl> controls)
    {
        var order = new List<string?>();
        // `Dictionary` 不接受 null 键，而"不属于任何段"是一个合法的桶：空串只是它的存值。
        // 空串同时是"清空段"的写法、已被归一成 null，所以这个哨兵不可能与真实段键撞上。
        var buckets = new Dictionary<string, List<Contracts.UiControl>>(StringComparer.Ordinal);
        foreach (var control in controls)
        {
            var key = string.IsNullOrEmpty(control.SectionKey) ? null : control.SectionKey;
            if (!buckets.TryGetValue(key ?? string.Empty, out var bucket))
            {
                order.Add(key);
                buckets[key ?? string.Empty] = bucket = [];
            }
            bucket.Add(control);
        }

        var result = new UiSection[order.Count];
        for (var index = 0; index < order.Count; index++)
            result[index] = new UiSection(order[index], buckets[order[index] ?? string.Empty].ToArray());
        return result;
    }
}
