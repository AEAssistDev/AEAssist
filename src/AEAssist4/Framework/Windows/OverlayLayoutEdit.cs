using System.Numerics;

namespace AEAssist4.Framework.Windows;

// 浮层设置页的三个编辑动作：改一个窗格的一个字段、全部显示/隐藏、重置位置。纯函数。
//
// 为什么编辑也要走纯函数、而不是在页面里对 record 做 `with`：页面那半边在无头进程里测不了
// （没有 ImGui context 就是进程级访问违例），所以"点了按钮到底改了什么"只有纯函数能钉。
// 同一族的先例是 `DefaultsReset`（恢复默认）与 `OrderedListEdit`（有序列表的上移/下移/移除）。
//
// 三条判据：
// ①只改被点名的那一格（`Update` 的索引找不到就**原样返回同一个实例**，回调一次都不调）；
// ②没变化就返回同一个实例（页面据它跳过落盘，否则每帧拖滑杆会排队写一次盘）；
// ③越界数值走 `OverlayLayoutLimits` 的区间——与 reconcile 读取时用的是同一份常量。
internal static class OverlayLayoutEdit
{
    // 改一个窗格的一个字段。`change` 只对命中的那一格调用；写回走"换一个新布局实例"，
    // 于是渲染器那边靠引用比较就能看出"别处改过它"。
    internal static OverlayLayout Update(OverlayLayout layout, string paneKey, Func<OverlayPaneLayout, OverlayPaneLayout> change)
    {
        var index = IndexOf(layout, paneKey);
        if (index < 0)
            return layout;

        var rows = new OverlayPaneLayout[layout.Panes.Count];
        for (var position = 0; position < rows.Length; position++)
            rows[position] = position == index ? change(layout.Panes[position]) : layout.Panes[position];
        return layout with { Panes = rows };
    }

    // 全部显示 / 全部隐藏（浮层页那两个按钮）。已经是目标状态就返回同一个实例。
    internal static OverlayLayout SetAllVisible(OverlayLayout layout, bool visible)
    {
        var changed = false;
        foreach (var pane in layout.Panes)
            if (pane.Visible != visible)
                changed = true;
        if (!changed)
            return layout;

        var rows = new OverlayPaneLayout[layout.Panes.Count];
        for (var position = 0; position < rows.Length; position++)
            rows[position] = layout.Panes[position] with { Visible = visible };
        return layout with { Panes = rows };
    }

    // 全局那一节的"不透明度"滑杆：一次改所有窗格。
    //
    // 透明度在存档里是每窗格一份（它确实是能逐格调的外观），而全局滑杆的语义是"一次改全部"，
    // 不是第二份权威——读它的时候取第一格的值（正常用下来它们一致，逐格调过才会不同）。
    internal static OverlayLayout SetAllAlpha(OverlayLayout layout, double alpha)
    {
        var clamped = Math.Clamp(alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha);
        var changed = false;
        foreach (var pane in layout.Panes)
            if (!pane.Alpha.Equals(clamped))
                changed = true;
        if (!changed)
            return layout;

        var rows = new OverlayPaneLayout[layout.Panes.Count];
        for (var position = 0; position < rows.Length; position++)
            rows[position] = layout.Panes[position] with { Alpha = clamped };
        return layout with { Panes = rows };
    }

    // 重置位置：只挪被点名的那一格。位置由调用方算（页面拿 `OverlayGrid.NextPanePosition`），
    // 所以这个函数不知道"主窗口在哪"，也就不需要 ImGui。
    internal static OverlayLayout Recentre(OverlayLayout layout, string paneKey, Vector2 position)
        => Update(layout, paneKey, pane => pane with { X = position.X, Y = position.Y });

    private static int IndexOf(OverlayLayout layout, string paneKey)
    {
        for (var index = 0; index < layout.Panes.Count; index++)
            if (string.Equals(layout.Panes[index].PaneKey, paneKey, StringComparison.Ordinal))
                return index;
        return -1;
    }
}
