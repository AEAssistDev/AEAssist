using System.Numerics;

namespace AEAssist4.Framework.Windows;

// 浮层网格布局与新窗格落点计算的纯函数（便于脱离 ImGui 进行单元测试）。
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

    // 新窗格初始位置：首个放在主窗口右侧（避免重叠遮挡），后续依次往下排并按声明项数估算高度。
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
