using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Windows;

// 布局 reconcile：把"磁盘上那一份"与"作者今天声明的窗格"对起来。纯函数，无 I/O、无 ImGui。
//
// 语义是三句话：
// ①**用户的改动一律保留**（顺序、显隐、位置、尺寸、锁定、透明度）；
// ②删掉的项静默退出（从 `Order` 里滤掉、从 `Hidden` 里求交掉），删掉的窗格整份丢弃；
// ③新项按**声明序追加到末尾**，新窗格用声明里的默认版式新建、位置排在已有窗格右侧（不重叠）。
//
// 为什么不复用 `RotationUiService.Reconcile`：那个管"值按 kind 校验并回退默认"，这个管
// "键集合的增删"。两个不同的失效模式合成一个函数会让两边都变难改（spec §6.4 明写）。
//
// 唯一的副作用是越界数值 clamp 时打一条 Debug（spec §6.4 要求），且只在真被 clamp 时打：
// 返回值仍然是输入的确定函数。
internal static class OverlayLayoutReconcile
{
    internal static OverlayLayout Apply(OverlayLayout? stored, IReadOnlyList<OverlayPane> declared, SettingsOwner owner)
    {
        // 存档里的窗格按 key 索引。重复 key 取最后一条：文件是可信输入里最不可信的那一类，
        // 与其抛（会让整份布局退成默认），不如按"后来的覆盖先前的"这一条最不意外的规则收敛。
        var storedPanes = new Dictionary<string, OverlayPaneLayout>(StringComparer.Ordinal);
        if (stored is not null)
            foreach (var pane in stored.Panes)
                if (!string.IsNullOrWhiteSpace(pane.PaneKey))
                    storedPanes[pane.PaneKey] = pane;

        var panes = new List<OverlayPaneLayout>(declared.Count);
        foreach (var declaration in declared)
        {
            // 窗格顺序**永远**跟声明序走：设置页与渲染器都按同一份列表遍历，而窗格之间没有
            // 用户可排的顺序（用户能排的是窗格里的项）。声明序也是"新窗格追加在最后"的落点。
            panes.Add(storedPanes.TryGetValue(declaration.Key, out var existing)
                ? ReconcilePane(existing, declaration)
                : NewPane(declaration, panes));
        }

        return new OverlayLayout(
            OverlayLayoutLimits.SchemaVersion,
            owner,
            stored?.Revision ?? 0,
            panes,
            Accent(stored?.AccentColor),
            stored?.Clickthrough ?? false);
    }

    // 已有窗格：只动"键集合"与"越界数值"，其余字段原样带过来。
    private static OverlayPaneLayout ReconcilePane(OverlayPaneLayout stored, OverlayPane declaration)
    {
        var declaredKeys = declaration.ItemKeys;
        var declared = new HashSet<string>(declaredKeys, StringComparer.Ordinal);

        // 用户在 `Order` 里排过的键：只留仍被声明的，顺序一个都不动。
        var order = new List<string>(declaredKeys.Count);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in stored.Order ?? [])
            if (declared.Contains(key) && placed.Add(key))
                order.Add(key);

        // 新键按声明序追加到末尾。声明里同一个键写两遍的情况已被 `ValidatePanes` 挡在 CreateSession，
        // 这里用 `placed` 再判一次是为了纯函数的自洽：它不该假设调用方一定校验过。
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

    // 新窗格：版式取它**自己的**声明默认值（不是第一个窗格的），位置排在已摆好的窗格下方。
    private static OverlayPaneLayout NewPane(OverlayPane declaration, IReadOnlyList<OverlayPaneLayout> placed)
    {
        var perRow = Clamp(declaration.Key, "perRow", declaration.DefaultPerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow);

        // 位置：落在上一个窗格下方（同一列），避免全部叠在原点。用户拖动之后存档里就有值了，
        // 这条只影响"这个窗格第一次出现"的那一帧。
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

    // 主色只接受"三个 0..1 的有限数"，其余一律回默认：一个 NaN 进了 `PushStyleColor`
    // 之后是整块浮层变成白色（ImGui 对 NaN 的处理是实现细节，界面上就是"颜色没了"）。
    private static double[] Accent(double[]? stored)
    {
        if (stored is not { Length: 3 })
            return OverlayLayoutLimits.DefaultAccentColor();
        foreach (var component in stored)
            if (!double.IsFinite(component) || component < 0 || component > 1)
                return OverlayLayoutLimits.DefaultAccentColor();
        return [stored[0], stored[1], stored[2]];
    }

    // 越界 clamp + 一条 Debug。区间是闭区间；**只在真被 clamp 时**打日志，
    // 否则每帧 reconcile 一次就等于每帧刷一条（这条 Debug 只在 Debug 构建或用户开了详细日志时收）。
    private static int Clamp(string paneKey, string field, int value, int minimum, int maximum)
    {
        var clamped = Math.Clamp(value, minimum, maximum);
        if (clamped != value) LogClamp(paneKey, field, value, clamped);
        return clamped;
    }

    private static double Clamp(string paneKey, string field, double value, double minimum, double maximum)
    {
        // NaN 比较全为 false，`Math.Clamp` 会把 NaN 原样返回，所以先单独收敛一次。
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

    // 日志文案是英文（日志不进 i18n）；带窗格键与字段名，"哪个窗格的哪个数被改了"要一眼看出来。
    private static void LogClamp(string paneKey, string field, object stored, object clamped)
        => CoreLogger.Debug($"Overlay layout {paneKey}.{field} clamped: {stored} -> {clamped}");
}
