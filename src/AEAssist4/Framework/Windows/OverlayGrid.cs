using System.Numerics;

namespace AEAssist4.Framework.Windows;

// 浮层网格的纯函数部分：一行摆几个、下一个窗格摆在哪。
//
// 抽出来的理由不是"整洁"，而是这两个判据**在界面上出错时不报错**：列数算错是"列歪了"，
// 新窗格位置算错是"我新加的窗格被盖住了"，两种都没有异常、没有日志、声明面测试也全绿。
// 只有把算法本身抽成无头可断言的纯函数，它们才有网。
internal static class OverlayGrid
{
    // 项数 → (行数, 列数)。`perRow` 是用户可调的（1..12），所以这里也要自己兜住 0/负数：
    // 那个值来自布局文件，读取时已经 clamp 过，但纯函数不该假设调用方一定做过。
    internal static (int Rows, int Columns) Split(int itemCount, int perRow)
    {
        if (itemCount <= 0)
            return (0, 1);
        var columns = Math.Clamp(perRow, 1, Math.Max(1, itemCount));
        var rows = (itemCount + columns - 1) / columns;
        return (rows, columns);
    }

    // 下一个窗格的位置。
    //
    // 空列表：落在主窗口**右侧**（避开面板本身——上一轮"浮层看不见"的一半原因是它和主窗口叠在
    // 同一个角落）。
    // 已有窗格：**往下排**（上一个的下方 + 间距）。窗格尺寸自适应之后宿主拿不到上一格这一帧的真实高度
    // （reconcile 跑在 ImGui 之外），所以按"它装了几行"估一个高度——这比一个定值准得多，而且只影响
    // "首次出现 / 点重置位置"那一刻，用户拖动之后存档里就是真实坐标。
    //
    // 它只服务"这个窗格还没有位置"的那一次（首次出现 / 用户点了重置位置），不是每帧的排版。
    internal static Vector2 NextPanePosition(IReadOnlyList<OverlayPaneLayout> placed, Vector2 mainWindowPos, Vector2 mainWindowSize)
    {
        if (placed.Count == 0)
            return new Vector2(mainWindowPos.X + mainWindowSize.X + OverlayLayoutLimits.PaneGap, mainWindowPos.Y);

        return BelowPane(placed[placed.Count - 1]);
    }

    // "排在这个窗格下面"。reconcile 建新窗格与设置页的"重置位置"共用这一条公式：
    // 两处各写一遍，改了一个另一个就会静默地叠上去。
    internal static Vector2 BelowPane(OverlayPaneLayout above)
        => new(above.X, above.Y + EstimateHeight(above) + OverlayLayoutLimits.PaneGap);

    // 估算一个窗格的高度：标题栏 + 行数 × 行高 + 上下留边。行数从**它自己声明的项数**与每行个数算，
    // 所以"一格八项"不会和"一格两项"排成同一个步长。误差只会让两格挨得近一点，不会让第二格消失。
    internal static float EstimateHeight(OverlayPaneLayout pane)
    {
        var perRow = Math.Clamp(pane.PerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow);
        var rows = Math.Max(1, (pane.Order.Count + perRow - 1) / perRow);
        return OverlayLayoutLimits.EstimatedTitleHeight
            + rows * OverlayLayoutLimits.EstimatedRowHeight
            + OverlayLayoutLimits.EstimatedPanePadding;
    }
}
