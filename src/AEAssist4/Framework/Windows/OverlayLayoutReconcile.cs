using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Windows;

// 布局 reconcile 纯函数（无 I/O、无 ImGui）：对齐磁盘存档与当前声明的窗格/独立面板：
// ① v3/v2 存档自动升级至 v4（保留已有窗格/主色/穿透/样式，补齐独立面板默认值，并把旧的默认不透明窗格迁到透明）；
// ② 保留用户已调整的顺序、显隐、位置、锁定、透明度、样式参数与独立面板弹出状态；
// ③ 移除不再声明的项与面板；④ 新增项追加至末尾，新窗格/面板使用互不重叠的默认坐标。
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
        var source = UpgradeIfNeeded(stored);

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

    // 将 Schema v3/v2（或更早版本）载荷升级为 v4：保留用户状态；v3 的样式与独立面板原样保留，
    // v2 补 v3 样式默认值；v4 之前“默认不透明”的窗格迁到透明背景（仅 alpha 恰为 1.0 的窗格，用户调过的值不动）。
    internal static OverlayLayout? UpgradeIfNeeded(OverlayLayout? stored)
    {
        if (stored is null || stored.SchemaVersion >= OverlayLayoutLimits.SchemaVersion)
            return stored;

        var panes = stored.SchemaVersion < 4
            ? MigrateOpaquePanesToTransparent(stored.Panes ?? [])
            : stored.Panes ?? [];

        var upgraded = new OverlayLayout(
            OverlayLayoutLimits.SchemaVersion,
            stored.Owner,
            stored.Revision,
            panes,
            stored.AccentColor,
            stored.Clickthrough);

        if (stored.SchemaVersion < 3)
        {
            return upgraded with
            {
                IconSize = OverlayLayoutLimits.DefaultIconSize,
                PillHeight = OverlayLayoutLimits.DefaultPillHeight,
                ItemSpacing = OverlayLayoutLimits.DefaultItemSpacing,
                HideTitleWhenLocked = OverlayLayoutLimits.DefaultHideTitleWhenLocked,
                HubOpen = OverlayLayoutLimits.DefaultHubOpen,
                StandalonePanels = [],
            };
        }

        return upgraded with
        {
            IconSize = stored.IconSize,
            PillHeight = stored.PillHeight,
            ItemSpacing = stored.ItemSpacing,
            HideTitleWhenLocked = stored.HideTitleWhenLocked,
            HubOpen = stored.HubOpen,
            StandalonePanels = stored.StandalonePanels ?? [],
        };
    }

    private static IReadOnlyList<OverlayPaneLayout> MigrateOpaquePanesToTransparent(IReadOnlyList<OverlayPaneLayout> panes)
    {
        var changed = false;
        var rows = new OverlayPaneLayout[panes.Count];
        for (var index = 0; index < panes.Count; index++)
        {
            var pane = panes[index];
            var alpha = pane.Alpha;
            if (alpha.Equals(1.0))
            {
                alpha = OverlayLayoutLimits.DefaultPaneAlpha;
                changed = true;
            }

            rows[index] = pane with { Alpha = alpha };
        }

        return changed ? rows : panes;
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
            Alpha: OverlayLayoutLimits.DefaultPanelAlpha,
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
