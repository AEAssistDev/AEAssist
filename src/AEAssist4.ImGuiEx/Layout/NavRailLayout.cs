using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Safety;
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
/// 浮岛风格：两栏都不画边框，中间只有一条细竖线；导航条目是圆角行，选中的是亮底 + 左侧强调色竖条 + 粗体字。
/// </summary>
public static class NavRailLayout
{
    /// <summary>两栏之间的间距（逻辑像素），竖线画在正中。</summary>
    public const float PaneGap = 16f;

    private const float ItemPadX = 12f;
    private const float ItemPadY = 7f;
    private const float ItemRadius = 8f;
    private const float ItemBarWidth = 3f;
    private const float ItemBarInset = 7f;

    private static bool _barPending;
    private static uint _barWindow;
    private static float _barMinX;
    private static float _barTop;
    private static float _barHeight;

    /// <summary>
    /// 画出本栏的选中竖条：用弹簧从上一个选中项滑到当前项（有加速、减速和一点回弹）。在一栏条目全部画完之后调用一次；
    /// <see cref="Draw"/> 与 <see cref="DrawNavigation"/> 已经内置，自己逐个调 <see cref="Item"/> 的地方要在最后补一句。
    /// </summary>
    public static void FlushBar()
    {
        var window = ImGuiP.GetCurrentWindow();
        var id = window.ID;
        var scale = ImGuiHelpers.GlobalScale;
        // 位置按"相对本栏顶部"记，窗口拖动或滚动时竖条跟着条目走。
        var origin = ImGui.GetWindowPos().Y - ImGui.GetScrollY();
        if (_barPending && id == _barWindow)
            Bars[id] = new BarState(_barMinX - ImGui.GetWindowPos().X, _barTop - origin, _barHeight);
        if (UiColors.Terminal && !_barPending)
            Bars.Remove(id);
        _barPending = false;
        // 点了排在前面的条目时，这一帧里旧的选中项已经不算选中、新的那项又已经画过了，没有任何条目报到。
        // 这一帧照样按上次记下的位置推进弹簧并画出竖条——断一帧弹簧就会被当成"刚出现"直接跳到目标，往上切就没了动画。
        if (!Bars.TryGetValue(id, out var bar))
            return;
        var barY = origin + UiAnim.Spring(id ^ 0x4E617642u, bar.Top);
        var inset = ItemBarInset * scale;
        var x = ImGui.GetWindowPos().X + bar.OffsetX;
        ImGui.GetWindowDrawList().AddRectFilled(
            new Vector2(x, MathF.Floor(barY + inset)),
            new Vector2(x + ItemBarWidth * scale, MathF.Floor(barY + bar.Height - inset)),
            ImGui.GetColorU32(UiColors.Accent()),
            ItemBarWidth * scale * 0.5f);
    }

    private static readonly Dictionary<uint, BarState> Bars = new();

    private readonly record struct BarState(float OffsetX, float Top, float Height);
    /// <summary>
    /// 画一个导航条目并返回是否被点击。悬停与选中都匀速过渡；<paramref name="badge"/> 是可选的尾部弱化角标。
    /// <paramref name="role"/> 是登记给界面自动化的角色（主窗口的模块列表沿用 <see cref="UiWidgetRole.Selectable"/>）。
    /// </summary>
    public static bool Item(string id, string label, bool active, string? badge = null, UiWidgetRole role = UiWidgetRole.NavItem)
        => IndexedItem(id,label,active,badge,role);

    /// <summary>带档案编号的导航项。</summary>
    public static bool IndexedItem(string id, string label, bool active, string? badge = null, UiWidgetRole role = UiWidgetRole.NavItem, int index = -1)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var textSize = ImGui.CalcTextSize(label);
        var size = new Vector2(MathF.Max(1f, ImGui.GetContentRegionAvail().X), textSize.Y + ItemPadY * 2f * scale);
        var pressed = ImGui.InvisibleButton(id, size);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var itemId = ImGui.GetID(id);
        var itemHovered = ImGui.IsItemHovered();
        if (itemHovered)
            UiMouse.Hand();
        var hover = UiAnim.Toggle(itemId, itemHovered);
        var on = UiAnim.Toggle(itemId ^ 0x9E3779B9u, active, UiAnim.StateSeconds);
        var drawList = ImGui.GetWindowDrawList();

        var indexed = UiColors.Terminal && index >= 0;
        var fillAlpha = MathF.Max(on, hover * 0.6f);
        if (indexed)
        {
            var fill = UiColors.Mix(UiColors.Paper, UiColors.ActiveIslandTile, hover);
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(UiColors.Mix(fill, UiColors.Ink, on)));
            drawList.AddLine(new(min.X, max.Y), max, ImGui.GetColorU32(UiColors.ActiveIslandBorder));
        }
        else if (fillAlpha > 0f)
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(UiColors.ActiveIslandTile with { W = fillAlpha }), ItemRadius * scale);
        if (active)
        {
            // 左侧强调色竖条整栏共用一根。这里只记下选中项的位置，等整栏条目都画完再画（见 FlushBar）：
            // 当场画的话，竖条往上滑时会被排在后面的条目底色盖住，看起来就像"上移没有动画"。
            _barPending = true;
            _barWindow = ImGuiP.GetCurrentWindow().ID;
            _barMinX = min.X;
            _barTop = min.Y;
            _barHeight = max.Y - min.Y;
        }
        var ink = ImGui.GetColorU32(UiColors.Mix(UiColors.ActiveIslandGrip, UiColors.ActiveIslandText, MathF.Max(on, hover)));
        var textPos = new Vector2(MathF.Floor(min.X + ItemPadX * scale), MathF.Floor(min.Y + ItemPadY * scale));
        drawList.PushClipRect(min, max, true);
        if (indexed)
        {
            var number = UiColors.Mix(UiColors.ActiveIslandGrip, UiColors.Amber, on);
            UiFont.Draw(drawList, textPos + new Vector2(0,(textSize.Y-UiFont.SmallSize)*.5f), ImGui.GetColorU32(number), TerminalLayout.Number(index), UiFont.SmallSize);
            textPos.X += (28 + 4 * hover) * scale;
            ink = ImGui.GetColorU32(UiColors.Mix(UiColors.Ink, Vector4.One, on));
        }
        UiFont.Text(drawList, textPos, ink, label);
        if (!string.IsNullOrEmpty(badge))
        {
            var badgeSize = ImGui.CalcTextSize(badge);
            drawList.AddText(
                new Vector2(MathF.Floor(max.X - ItemPadX * scale - badgeSize.X), textPos.Y),
                indexed ? ink : ImGui.GetColorU32(UiColors.ActiveIslandGrip),
                badge);
        }

        drawList.PopClipRect();

        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(role, $"{label}{id}", isChecked: active);
        return pressed;
    }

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
        var spacing = PaneGap * scale;
        var (railW, contentW) = ComputePaneWidths(avail.X, railLogicalWidth * scale, 200f * scale, spacing);
        var height = MathF.Max(1f, avail.Y);

        // 条目之间只留 2 像素，导航才像一组；内容区恢复主题默认间距。
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f * scale, 2f * scale)))
        using (var railChild = ImRaii.Child($"{id}##nav-rail", new Vector2(railW, height), false, AEAssist4.ImGuiEx.Effects.UiScroll.Flags))
        {
            if (railChild)
            {
                using var railScroll = AEAssist4.ImGuiEx.Effects.UiScroll.Begin();
                drawRail();
            FlushBar();
            }
        }

        var railMax = ImGui.GetItemRectMax();
        var dividerX = MathF.Floor(railMax.X + spacing * 0.5f);
        ImGui.GetWindowDrawList().AddLine(
            new Vector2(dividerX, railMax.Y - height),
            new Vector2(dividerX, railMax.Y),
            ImGui.GetColorU32(UiColors.ActiveIslandBorder),
            MathF.Max(1f, scale));

        ImGui.SameLine(0f, spacing);

        using var contentChild = ImRaii.Child($"{id}##nav-content", new Vector2(contentW, height), false, AEAssist4.ImGuiEx.Effects.UiScroll.Flags);
        if (contentChild)
        {
            // 内容区：滚轮平滑滚动，上下边缘渐隐。
            using var contentScroll = AEAssist4.ImGuiEx.Effects.UiScroll.Begin();
            drawContent();
        }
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
                    if (IndexedItem($"##nav-{item.Key}", item.Label, active, item.Badge, index: i))
                        updatedIndex = i;
                }
            },
            () =>
            {
                if (items.Count == 0)
                    return;
                // 切导航项时右侧内容淡入并滑到位。
                using var page = UiLayout.PageEnter("##nav-page", updatedIndex);
                drawContent(updatedIndex);
            });
        selectedIndex = updatedIndex;
    }
}
