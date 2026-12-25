using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Windows;

namespace AEAssist4.CombatRoutine.Ui;

// 宿主设置「刷新全部 ACR 外观配置」与「复制浮层外观与位置」：
// - ForceApplyAll：纯宿主默认外观覆盖，不碰位置、显隐与独立面板；
// - CopyFromAcr：以选定源 ACR 为基准，按勾选项把外观和/或指定类型窗格的 (X, Y) 复制到选定目标 ACR，
//   保留目标 ACR 的显隐、每行个数、锁定、排序与独立面板弹出态。调用方须在框架线程。
[Service(typeof(IOverlayStyleForceApplier))]
internal sealed class OverlayStyleForceApplier : IOverlayStyleForceApplier
{
    private readonly RotationManager _rotationManager;

    public OverlayStyleForceApplier(RotationManager rotationManager)
    {
        _rotationManager = rotationManager;
    }

    public int ForceApplyAll(OverlayStyleDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var normalized = defaults.Normalize();
        var applied = 0;
        foreach (var rotation in _rotationManager.Snapshot.LoadedRotations)
            if (ApplyTo(rotation.Ui, normalized))
                applied++;
        return applied;
    }

    public IReadOnlyList<OverlayCopyTarget> GetCopyTargets()
    {
        var snapshot = _rotationManager.Snapshot;
        var loaded = snapshot.LoadedRotations;
        if (loaded.Count == 0)
            return [];

        var currentKey = snapshot.CurrentRotationKey;
        var result = new List<OverlayCopyTarget>(loaded.Count);
        for (var i = 0; i < loaded.Count; i++)
        {
            var rotation = loaded[i];
            var isCurrent = currentKey is not null && string.Equals(rotation.Key, currentKey, StringComparison.Ordinal);
            result.Add(new OverlayCopyTarget(rotation.Key, FormatLabel(rotation), isCurrent));
        }

        result.Sort(static (a, b) =>
        {
            if (a.IsCurrent != b.IsCurrent)
                return a.IsCurrent ? -1 : 1;
            return string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase);
        });
        return result;
    }

    public int CopyFromAcr(string sourceKey, IReadOnlyCollection<string> targetKeys, OverlayCopyItems items)
    {
        if (string.IsNullOrWhiteSpace(sourceKey) || targetKeys is null || targetKeys.Count == 0 || items == OverlayCopyItems.None)
            return 0;

        var loaded = _rotationManager.Snapshot.LoadedRotations;
        LoadedRotation? source = null;
        for (var i = 0; i < loaded.Count; i++)
        {
            if (string.Equals(loaded[i].Key, sourceKey, StringComparison.Ordinal))
            {
                source = loaded[i];
                break;
            }
        }

        if (source is null)
            return 0;

        var applied = 0;
        for (var i = 0; i < loaded.Count; i++)
        {
            var target = loaded[i];
            if (string.Equals(target.Key, source.Key, StringComparison.Ordinal))
                continue;
            if (!targetKeys.Contains(target.Key))
                continue;
            if (ApplyFromSource(target.Ui, source.Ui, items))
                applied++;
        }

        return applied;
    }

    /// <summary>对单个会话回填默认外观：抽出纯应用路径便于会话级测试，走的是会话自己的落盘队列。</summary>
    internal static bool ApplyTo(IRotationUiSession ui, OverlayStyleDefaults normalized)
        => ui.ApplyOverlayLayout(OverlayLayoutEdit.ResetStyle(ui.OverlayLayout, normalized));

    /// <summary>从源会话按勾选范围复制外观与/或指定类型窗格的有限坐标 (X, Y) 到目标会话。</summary>
    internal static bool ApplyFromSource(IRotationUiSession target, IRotationUiSession source, OverlayCopyItems items)
    {
        if (items == OverlayCopyItems.None || ReferenceEquals(target, source))
            return false;

        var next = target.OverlayLayout;
        if ((items & OverlayCopyItems.Appearance) != 0)
            next = CopyAppearance(next, target.Panes, source.OverlayLayout, source.Panes);
        if ((items & (OverlayCopyItems.ControlsPosition | OverlayCopyItems.HotkeysPosition)) != 0)
            next = CopyPanePositions(next, target.Panes, source.OverlayLayout, source.Panes, items);
        return target.ApplyOverlayLayout(next);
    }

    private static OverlayLayout CopyAppearance(
        OverlayLayout targetLayout,
        IReadOnlyList<OverlayPane> targetPanes,
        OverlayLayout sourceLayout,
        IReadOnlyList<OverlayPane> sourcePanes)
    {
        var fallbackAlpha = sourceLayout.Panes.Count > 0
            ? sourceLayout.Panes[0].Alpha
            : OverlayLayoutLimits.DefaultPaneAlpha;
        var defaults = new OverlayStyleDefaults
        {
            AccentColor = OverlayStyleDefaults.NormalizeAccent(sourceLayout.AccentColor),
            IconSize = sourceLayout.IconSize,
            PillHeight = sourceLayout.PillHeight,
            ItemSpacing = sourceLayout.ItemSpacing,
            PaneAlpha = fallbackAlpha,
            HideTitleWhenLocked = sourceLayout.HideTitleWhenLocked,
            PaneTitles = sourceLayout.PaneTitles,
            Clickthrough = sourceLayout.Clickthrough,
        }.Normalize();

        var result = OverlayLayoutEdit.ResetStyle(targetLayout, defaults);

        // 若源 ACR 各窗格透明度不同，按 (窗格类型, 同类序号) 精确复制。
        var sourceAlphas = new Dictionary<(OverlayPaneKind Kind, int Ordinal), double>();
        var sourceOrdinals = new Dictionary<OverlayPaneKind, int>();
        for (var i = 0; i < sourcePanes.Count; i++)
        {
            var pane = sourcePanes[i];
            var ordinal = NextOrdinal(sourceOrdinals, pane.Kind);
            if (FindPaneLayout(sourceLayout.Panes, pane.Key) is { } stored && double.IsFinite(stored.Alpha))
                sourceAlphas[(pane.Kind, ordinal)] = Math.Clamp(stored.Alpha, OverlayLayoutLimits.MinAlpha, OverlayLayoutLimits.MaxAlpha);
        }

        if (sourceAlphas.Count == 0)
            return result;

        var targetOrdinals = new Dictionary<OverlayPaneKind, int>();
        for (var i = 0; i < targetPanes.Count; i++)
        {
            var pane = targetPanes[i];
            var ordinal = NextOrdinal(targetOrdinals, pane.Kind);
            if (sourceAlphas.TryGetValue((pane.Kind, ordinal), out var alpha))
                result = OverlayLayoutEdit.Update(result, pane.Key, current => current with { Alpha = alpha });
        }

        return result;
    }

    private static OverlayLayout CopyPanePositions(
        OverlayLayout targetLayout,
        IReadOnlyList<OverlayPane> targetPanes,
        OverlayLayout sourceLayout,
        IReadOnlyList<OverlayPane> sourcePanes,
        OverlayCopyItems items)
    {
        var sourceCoords = new Dictionary<(OverlayPaneKind Kind, int Ordinal), Vector2>();
        var sourceOrdinals = new Dictionary<OverlayPaneKind, int>();
        for (var i = 0; i < sourcePanes.Count; i++)
        {
            var pane = sourcePanes[i];
            if (!ShouldCopyKind(pane.Kind, items))
                continue;

            var ordinal = NextOrdinal(sourceOrdinals, pane.Kind);
            if (FindPaneLayout(sourceLayout.Panes, pane.Key) is { } stored
                && float.IsFinite(stored.X) && float.IsFinite(stored.Y))
            {
                sourceCoords[(pane.Kind, ordinal)] = new Vector2(stored.X, stored.Y);
            }
        }

        if (sourceCoords.Count == 0)
            return targetLayout;

        var result = targetLayout;
        var targetOrdinals = new Dictionary<OverlayPaneKind, int>();
        for (var i = 0; i < targetPanes.Count; i++)
        {
            var pane = targetPanes[i];
            if (!ShouldCopyKind(pane.Kind, items))
                continue;

            var ordinal = NextOrdinal(targetOrdinals, pane.Kind);
            if (sourceCoords.TryGetValue((pane.Kind, ordinal), out var position))
                result = OverlayLayoutEdit.Recentre(result, pane.Key, position);
        }

        return result;
    }

    private static bool ShouldCopyKind(OverlayPaneKind kind, OverlayCopyItems items) => kind switch
    {
        OverlayPaneKind.Controls => (items & OverlayCopyItems.ControlsPosition) != 0,
        OverlayPaneKind.Hotkeys => (items & OverlayCopyItems.HotkeysPosition) != 0,
        _ => false,
    };

    private static string FormatLabel(LoadedRotation rotation)
    {
        var name = rotation.DisplayName;
        if (rotation.SupportedJobs.Count == 1)
        {
            var jobName = JobLocalization.GetDisplayName(rotation.SupportedJobs[0]);
            if (!string.IsNullOrWhiteSpace(jobName) && !name.Contains(jobName, StringComparison.OrdinalIgnoreCase))
                return $"{jobName} · {name}";
        }
        return name;
    }

    private static int NextOrdinal(Dictionary<OverlayPaneKind, int> ordinals, OverlayPaneKind kind)
    {
        ordinals.TryGetValue(kind, out var current);
        ordinals[kind] = current + 1;
        return current;
    }

    private static OverlayPaneLayout? FindPaneLayout(IReadOnlyList<OverlayPaneLayout> panes, string paneKey)
    {
        for (var i = 0; i < panes.Count; i++)
            if (string.Equals(panes[i].PaneKey, paneKey, StringComparison.Ordinal))
                return panes[i];
        return null;
    }
}
