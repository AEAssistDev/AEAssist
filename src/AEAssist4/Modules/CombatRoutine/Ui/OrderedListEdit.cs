namespace AEAssist4.CombatRoutine.Ui;

// 有序列表的两个动作：相邻交换与移除。
//
// 抽成纯函数是为了让"越界不动"这条判据只有一处：按钮点下去会怎样，由它决定。
// **移除是独立方法，不用 `to < 0` 当哨兵**——上移对第一项算出来就是 -1，两者撞车会让"第一项上移"变成删歌。
internal static class OrderedListEdit
{
    // 只做相邻交换：|to - from| != 1 一律拒绝。
    // 调用方算 `index - 1` / `index + 1` 而不过问边界，越界由这里还 null 表示"什么都不变"。
    public static IReadOnlyList<string>? Move(IReadOnlyList<string> items, int from, int to)
    {
        if (from < 0 || from >= items.Count || to < 0 || to >= items.Count || Math.Abs(to - from) != 1)
            return null;

        var copy = new List<string>(items);
        (copy[from], copy[to]) = (copy[to], copy[from]);
        return copy;
    }

    // 移除一项。空结果合法：`SettingValue.FromOrderedUniqueList` 只拒绝空白项与重复项，
    // 所以"移除最后一项"不会抛。
    public static IReadOnlyList<string>? Remove(IReadOnlyList<string> items, int index)
    {
        if (index < 0 || index >= items.Count)
            return null;

        var copy = new List<string>(items);
        copy.RemoveAt(index);
        return copy;
    }
}
