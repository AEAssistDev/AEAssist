using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>左侧导航栏条目定义。</summary>
public readonly record struct NavRailItem(
    // 条目稳定键。
    string Key,
    // 已本地化的显示文本。
    string Label,
    // 可选尾部角标文本（如弹出状态提示）。
    string? Badge = null);

/// <summary>
/// 左侧导航栏 + 右侧内容区双栏布局容器，左右分别以 <c>ImRaii.Child</c> 隔离滚动与裁切。
/// </summary>
public static class NavRailLayout
{
    /// <summary>
    /// 纯函数计算左右两栏宽度（保证内容区不低于 <paramref name="minContentWidth"/>）。
    /// </summary>
    public static (float RailWidth, float ContentWidth) ComputePaneWidths(
        float availableWidth,
        float railWidth,
        float minContentWidth = 220f,
        float spacing = 8f)
    {
        var safeAvail = MathF.Max(1f, availableWidth);
        var safeSpacing = MathF.Max(0f, spacing);
        var maxRail = MathF.Max(80f, safeAvail - MathF.Max(0f, minContentWidth) - safeSpacing);
        var actualRail = Math.Clamp(railWidth, 80f, maxRail);
        var actualContent = MathF.Max(1f, safeAvail - actualRail - safeSpacing);
        return (actualRail, actualContent);
    }

    /// <summary>将选中索引钳制到合法区间 <c>[0, itemCount)</c>。</summary>
    public static int ClampSelectedIndex(int selectedIndex, int itemCount)
    {
        if (itemCount <= 0)
            return 0;
        return Math.Clamp(selectedIndex, 0, itemCount - 1);
    }

    /// <summary>绘制左导航 + 右内容双栏布局。</summary>
    public static void Draw(string id, float railLogicalWidth, Action drawRail, Action drawContent)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var avail = ImGui.GetContentRegionAvail();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var (railW, contentW) = ComputePaneWidths(avail.X, railLogicalWidth * scale, 200f * scale, spacing);
        var height = MathF.Max(1f, avail.Y);

        using (var railChild = ImRaii.Child($"{id}##nav-rail", new Vector2(railW, height), true))
        {
            if (railChild)
                drawRail();
        }

        ImGui.SameLine();

        using var contentChild = ImRaii.Child($"{id}##nav-content", new Vector2(contentW, height), true);
        if (contentChild)
            drawContent();
    }

    /// <summary>使用标准条目集合绘制左导航栏并渲染选中项内容。</summary>
    public static void DrawNavigation(
        string id,
        IReadOnlyList<NavRailItem> items,
        ref int selectedIndex,
        float railLogicalWidth,
        Action<int> drawContent)
    {
        var selected = ClampSelectedIndex(selectedIndex, items.Count);
        var updatedIndex = selected;
        Draw(
            id,
            railLogicalWidth,
            () =>
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    var active = i == updatedIndex;
                    if (UiSelect.SelectableWithRole($"{item.Label}##nav-{item.Key}", active, UiWidgetRole.NavItem))
                        updatedIndex = i;
                    if (!string.IsNullOrEmpty(item.Badge))
                    {
                        ImGui.SameLine();
                        UiText.Disabled(item.Badge);
                    }
                }
            },
            () =>
            {
                if (items.Count > 0)
                    drawContent(updatedIndex);
            });
        selectedIndex = updatedIndex;
    }
}
