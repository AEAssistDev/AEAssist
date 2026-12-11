using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Windows;

// 布局 reconcile：把"磁盘上那一份"与"作者这一版声明的窗格及独立面板"对起来。纯函数，无 I/O、无 ImGui。
//
// 语义是四句话：
// ①**v2 自动迁移至 v3**（保留已有窗格/主色/穿透，补齐 v3 样式与独立面板默认值）；
// ②**用户的改动一律保留**（顺序、显隐、位置、锁定、透明度、样式参数与独立面板弹出状态）；
// ③不再被声明的项与独立面板静默退出；
// ④新项按声明序追加到末尾，新窗格与新独立面板使用声明默认值且位置互不重叠。
internal static class OverlayLayoutReconcile
{
    internal static OverlayLayout Apply(OverlayLayout? stored, IReadOnlyList<OverlayPane> declared, SettingsOwner owner)
        => Apply(stored, declared, owner, []);

    internal static OverlayLayout Apply(
        OverlayLayout? stored,
        IReadOnlyList<OverlayPane> declared,
        SettingsOwner owner,
        IReadOnlyList<StandalonePanelDescriptor> declaredPanels)
    {
        var source = UpgradeFromV2IfNeeded(stored);

        var storedPanes = new Dictionary<string, OverlayPaneLayout>(StringComparer.Ordinal);
        if (source is not null)
            foreach (var pane in source.Panes ?? [])
                if (!string.IsNullOrWhiteSpace(pane.PaneKey))
                    storedPanes[pane.PaneKey] = pane;

        var panes = new List<OverlayPaneLayout>(declared.Count);
        foreach (var declaration in declared)
        {
            panes.Add(storedPanes.TryGetValue(declaration.Key, out var existing)
                ? ReconcilePane(existing, declaration)
                : NewPane(declaration, panes));
        }

        var storedPanels = new Dictionary<string, StandalonePanelLayout>(StringComparer.Ordinal);
        if (source?.StandalonePanels is not null)
            foreach (var panel in source.StandalonePanels)
                if (!string.IsNullOrWhiteSpace(panel.PanelKey))
                    storedPanels[panel.PanelKey] = panel;

        var panels = new List<StandalonePanelLayout>(declaredPanels.Count);
        for (var i = 0; i < declaredPanels.Count; i++)
        {
            var decl = declaredPanels[i];
            panels.Add(storedPanels.TryGetValue(decl.PanelKey, out var existingPanel)
                ? ReconcilePanel(existingPanel)
                : NewPanel(decl, panels.Count));
        }

        var iconSize = source is null
            ? OverlayLayoutLimits.DefaultIconSize
            : Clamp("global", "iconSize", source.IconSize, OverlayLayoutLimits.MinIconSize, OverlayLayoutLimits.MaxIconSize);
        var pillHeight = source is null
            ? OverlayLayoutLimits.DefaultPillHeight
            : Clamp("global", "pillHeight", source.PillHeight, OverlayLayoutLimits.MinPillHeight, OverlayLayoutLimits.MaxPillHeight);
        var itemSpacing = source is null
            ? OverlayLayoutLimits.DefaultItemSpacing
            : Clamp("global", "itemSpacing", source.ItemSpacing, OverlayLayoutLimits.MinItemSpacing, OverlayLayoutLimits.MaxItemSpacing);

        return new OverlayLayout(
            OverlayLayoutLimits.SchemaVersion,
            owner,
            source?.Revision ?? 0,
            panes,
            Accent(source?.AccentColor),
            source?.Clickthrough ?? false)
        {
            IconSize = iconSize,
            PillHeight = pillHeight,
            ItemSpacing = itemSpacing,
            HideTitleWhenLocked = source?.HideTitleWhenLocked ?? OverlayLayoutLimits.DefaultHideTitleWhenLocked,
            HubOpen = source?.HubOpen ?? OverlayLayoutLimits.DefaultHubOpen,
            StandalonePanels = panels,
        };
    }

    // 将旧版 Schema v2（或更早版本）载荷显式升级为 v3，保留所有 v2 用户状态并赋予 v3 默认参数。
    internal static OverlayLayout? UpgradeFromV2IfNeeded(OverlayLayout? stored)
    {
        if (stored is null || stored.SchemaVersion >= OverlayLayoutLimits.SchemaVersion)
            return stored;

        return new OverlayLayout(
            OverlayLayoutLimits.SchemaVersion,
            stored.Owner,
            stored.Revision,
            stored.Panes ?? [],
            stored.AccentColor,
            stored.Clickthrough)
        {
            IconSize = OverlayLayoutLimits.DefaultIconSize,
            PillHeight = OverlayLayoutLimits.DefaultPillHeight,
            ItemSpacing = OverlayLayoutLimits.DefaultItemSpacing,
            HideTitleWhenLocked = OverlayLayoutLimits.DefaultHideTitleWhenLocked,
            HubOpen = OverlayLayoutLimits.DefaultHubOpen,
            StandalonePanels = [],
        };
    }

    // 已有窗格：只动"键集合"与"越界数值"，其余字段原样带过来。
    private static OverlayPaneLayout ReconcilePane(OverlayPaneLayout stored, OverlayPane declaration)
    {
        var declaredKeys = declaration.ItemKeys;
        var declared = new HashSet<string>(declaredKeys, StringComparer.Ordinal);

        var order = new List<string>(declaredKeys.Count);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in stored.Order ?? [])
            if (declared.Contains(key) && placed.Add(key))
                order.Add(key);

        foreach (var key in declaredKeys)
            if (placed.Add(key))
                order.Add(key);

        var hidden = new List<string>(stored.Hidden?.Count ?? 0);
        var hiddenSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in stored.Hidden ?? [])
            if (declared.Contains(key) && hiddenSeen.Add(key))
                hidden.Add(key);

        return new OverlayPaneLayout(
            stored.PaneKey,
            stored.Visible,
            stored.X,
            stored.Y,
            Clamp(stored.PaneKey, "perRow", stored.PerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow),
            Clamp(stored.PaneKey, "alpha", stored.Alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha),
            stored.Locked,
            order,
            hidden);
    }

    private static OverlayPaneLayout NewPane(OverlayPane declaration, IReadOnlyList<OverlayPaneLayout> placed)
    {
        var perRow = Clamp(declaration.Key, "perRow", declaration.DefaultPerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow);
        var position = placed.Count > 0
            ? OverlayGrid.BelowPane(placed[placed.Count - 1])
            : new Vector2(OverlayLayoutLimits.DefaultOriginX, OverlayLayoutLimits.DefaultOriginY);

        return new OverlayPaneLayout(
            declaration.Key,
            Visible: true,
            position.X,
            position.Y,
            perRow,
            OverlayLayoutLimits.DefaultPaneAlpha,
            Locked: false,
            declaration.ItemKeys,
            Array.Empty<string>());
    }

    private static StandalonePanelLayout ReconcilePanel(StandalonePanelLayout stored)
        => stored with
        {
            X = float.IsFinite(stored.X) ? stored.X : OverlayLayoutLimits.DefaultOriginX,
            Y = float.IsFinite(stored.Y) ? stored.Y : OverlayLayoutLimits.DefaultOriginY,
            Alpha = Clamp(stored.PanelKey, "panelAlpha", stored.Alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha),
        };

    private static StandalonePanelLayout NewPanel(StandalonePanelDescriptor declaration, int index)
        => new(
            declaration.PanelKey,
            PoppedOut: declaration.DefaultPoppedOut,
            Visible: declaration.DefaultOpen,
            X: OverlayLayoutLimits.DefaultOriginX + 360f + index * 24f,
            Y: OverlayLayoutLimits.DefaultOriginY + index * 24f,
            Alpha: OverlayLayoutLimits.DefaultPaneAlpha,
            Locked: false);

    private static double[] Accent(double[]? stored)
    {
        if (stored is not { Length: 3 })
            return OverlayLayoutLimits.DefaultAccentColor();
        foreach (var component in stored)
            if (!double.IsFinite(component) || component < 0 || component > 1)
                return OverlayLayoutLimits.DefaultAccentColor();
        return [stored[0], stored[1], stored[2]];
    }

    private static int Clamp(string paneKey, string field, int value, int minimum, int maximum)
    {
        var clamped = Math.Clamp(value, minimum, maximum);
        if (clamped != value) LogClamp(paneKey, field, value, clamped);
        return clamped;
    }

    private static double Clamp(string paneKey, string field, double value, double minimum, double maximum)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : minimum;
        if (!clamped.Equals(value)) LogClamp(paneKey, field, value, clamped);
        return clamped;
    }

    private static float Clamp(string paneKey, string field, float value, float minimum, float maximum)
    {
        var clamped = float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : minimum;
        if (!clamped.Equals(value)) LogClamp(paneKey, field, value, clamped);
        return clamped;
    }

    private static void LogClamp(string paneKey, string field, object stored, object clamped)
        => CoreLogger.Debug($"Overlay layout {paneKey}.{field} clamped: {stored} -> {clamped}");
}
