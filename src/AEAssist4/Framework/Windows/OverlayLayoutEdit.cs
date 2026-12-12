using System.Numerics;

namespace AEAssist4.Framework.Windows;

// 浮层与总览设置页的纯函数编辑原语：改窗格字段、全局样式、总览窗开关与独立面板布局。
// 所有函数均保持三条不变量：找不到目标原样返回同一实例；无变化返回同一实例；越界数值按 OverlayLayoutLimits 钳制。
internal static class OverlayLayoutEdit
{
    internal static OverlayLayout Update(OverlayLayout layout, string paneKey, Func<OverlayPaneLayout, OverlayPaneLayout> change)
    {
        var index = IndexOf(layout, paneKey);
        if (index < 0)
            return layout;

        var current = layout.Panes[index];
        var updated = change(current);
        if (ReferenceEquals(updated, current))
            return layout;

        var rows = new OverlayPaneLayout[layout.Panes.Count];
        for (var position = 0; position < rows.Length; position++)
            rows[position] = position == index ? updated : layout.Panes[position];
        return layout with { Panes = rows };
    }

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

    internal static OverlayLayout SetAllAlpha(OverlayLayout layout, double alpha)
    {
        var clamped = double.IsFinite(alpha)
            ? Math.Clamp(alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha)
            : OverlayLayoutLimits.MinAlpha;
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

    internal static OverlayLayout Recentre(OverlayLayout layout, string paneKey, Vector2 position)
        => Update(layout, paneKey, pane => pane with { X = position.X, Y = position.Y });

    internal static OverlayLayout SetIconSize(OverlayLayout layout, float iconSize)
    {
        var clamped = float.IsFinite(iconSize)
            ? Math.Clamp(iconSize, OverlayLayoutLimits.MinIconSize, OverlayLayoutLimits.MaxIconSize)
            : OverlayLayoutLimits.DefaultIconSize;
        return layout.IconSize.Equals(clamped) ? layout : layout with { IconSize = clamped };
    }

    internal static OverlayLayout SetPillHeight(OverlayLayout layout, float pillHeight)
    {
        var clamped = float.IsFinite(pillHeight)
            ? Math.Clamp(pillHeight, OverlayLayoutLimits.MinPillHeight, OverlayLayoutLimits.MaxPillHeight)
            : OverlayLayoutLimits.DefaultPillHeight;
        return layout.PillHeight.Equals(clamped) ? layout : layout with { PillHeight = clamped };
    }

    internal static OverlayLayout SetItemSpacing(OverlayLayout layout, float itemSpacing)
    {
        var clamped = float.IsFinite(itemSpacing)
            ? Math.Clamp(itemSpacing, OverlayLayoutLimits.MinItemSpacing, OverlayLayoutLimits.MaxItemSpacing)
            : OverlayLayoutLimits.DefaultItemSpacing;
        return layout.ItemSpacing.Equals(clamped) ? layout : layout with { ItemSpacing = clamped };
    }

    internal static OverlayLayout SetHideTitleWhenLocked(OverlayLayout layout, bool hide)
        => layout.HideTitleWhenLocked == hide ? layout : layout with { HideTitleWhenLocked = hide };

    internal static OverlayLayout SetHubOpen(OverlayLayout layout, bool open)
        => layout.HubOpen == open ? layout : layout with { HubOpen = open };

    internal static OverlayLayout SetAccentColor(OverlayLayout layout, double r, double g, double b)
    {
        var nr = double.IsFinite(r) ? Math.Clamp(r, 0d, 1d) : 0d;
        var ng = double.IsFinite(g) ? Math.Clamp(g, 0d, 1d) : 0d;
        var nb = double.IsFinite(b) ? Math.Clamp(b, 0d, 1d) : 0d;
        if (layout.AccentColor is { Length: 3 } cur
            && cur[0].Equals(nr) && cur[1].Equals(ng) && cur[2].Equals(nb))
            return layout;

        return layout with { AccentColor = [nr, ng, nb] };
    }

    internal static OverlayLayout ResetStyle(OverlayLayout layout)
    {
        var reset = SetAllAlpha(layout, OverlayLayoutLimits.DefaultPaneAlpha);
        return reset with
        {
            AccentColor = OverlayLayoutLimits.DefaultAccentColor(),
            Clickthrough = false,
            IconSize = OverlayLayoutLimits.DefaultIconSize,
            PillHeight = OverlayLayoutLimits.DefaultPillHeight,
            ItemSpacing = OverlayLayoutLimits.DefaultItemSpacing,
            HideTitleWhenLocked = OverlayLayoutLimits.DefaultHideTitleWhenLocked,
        };
    }

    internal static OverlayLayout UpdateStandalonePanel(
        OverlayLayout layout,
        string panelKey,
        Func<StandalonePanelLayout, StandalonePanelLayout> change)
    {
        var panels = layout.StandalonePanels;
        var index = IndexOfPanel(panels, panelKey);
        if (index < 0)
            return layout;

        var current = panels[index];
        var updated = change(current);
        if (ReferenceEquals(updated, current))
            return layout;

        var clamped = updated with
        {
            Alpha = double.IsFinite(updated.Alpha)
                ? Math.Clamp(updated.Alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha)
                : OverlayLayoutLimits.MinAlpha,
        };
        if (clamped == current)
            return layout;

        var rows = new StandalonePanelLayout[panels.Count];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = i == index ? clamped : panels[i];
        return layout with { StandalonePanels = rows };
    }

    internal static OverlayLayout ToggleStandalonePanelPopout(
        OverlayLayout layout,
        string panelKey,
        bool defaultOpen = true,
        bool defaultPoppedOut = false)
    {
        var panels = layout.StandalonePanels;
        var index = IndexOfPanel(panels, panelKey);
        if (index >= 0)
        {
            var cur = panels[index];
            var nextPopped = !cur.PoppedOut;
            return UpdateStandalonePanel(layout, panelKey, p => p with
            {
                PoppedOut = nextPopped,
                Visible = nextPopped || p.Visible,
            });
        }

        var nextPoppedNew = !defaultPoppedOut;
        var added = new StandalonePanelLayout(
            panelKey,
            PoppedOut: nextPoppedNew,
            Visible: nextPoppedNew || defaultOpen,
            X: OverlayLayoutLimits.DefaultOriginX + 360f + panels.Count * 24f,
            Y: OverlayLayoutLimits.DefaultOriginY + panels.Count * 24f,
            Alpha: OverlayLayoutLimits.DefaultPanelAlpha,
            Locked: false);
        return layout with { StandalonePanels = [.. panels, added] };
    }

    internal static OverlayLayout SetStandalonePanelVisible(OverlayLayout layout, string panelKey, bool visible)
    {
        var panels = layout.StandalonePanels;
        var index = IndexOfPanel(panels, panelKey);
        if (index >= 0)
            return UpdateStandalonePanel(layout, panelKey, p => p with { Visible = visible });

        var added = new StandalonePanelLayout(
            panelKey,
            PoppedOut: visible,
            Visible: visible,
            X: OverlayLayoutLimits.DefaultOriginX + 360f + panels.Count * 24f,
            Y: OverlayLayoutLimits.DefaultOriginY + panels.Count * 24f,
            Alpha: OverlayLayoutLimits.DefaultPanelAlpha,
            Locked: false);
        return layout with { StandalonePanels = [.. panels, added] };
    }

    private static int IndexOf(OverlayLayout layout, string paneKey)
    {
        for (var index = 0; index < layout.Panes.Count; index++)
            if (string.Equals(layout.Panes[index].PaneKey, paneKey, StringComparison.Ordinal))
                return index;
        return -1;
    }

    private static int IndexOfPanel(IReadOnlyList<StandalonePanelLayout> panels, string panelKey)
    {
        for (var index = 0; index < panels.Count; index++)
            if (string.Equals(panels[index].PanelKey, panelKey, StringComparison.Ordinal))
                return index;
        return -1;
    }
}
