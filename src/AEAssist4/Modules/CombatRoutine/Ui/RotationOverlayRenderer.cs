using System.Globalization;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine;

// 战斗浮层的渲染器：统一绘制三大独立浮窗（Popup 1 热键浮层 / Popup 2 胶囊开关浮层 / Popup 3 ACR 总览窗）
// 与已弹出的 IAcrStandalonePanel 独立工具窗口。
[Service(typeof(IUiOverlayRenderer))]
public sealed class RotationOverlayRenderer : IFrameworkUpdate, IUiOverlayRenderer
{
    public const long LayoutFlushThrottleMs = 500;
    private const long HotkeyActiveMs = 600;
    private const float GcdCooldownToleranceMs = 250f;
    private const float PillHorizontalPadding = 12f;

    private readonly IRotationUiService _ui;
    private readonly IBindingDispatcher _dispatcher;
    private readonly ICombatRoutineService _combatRoutine;
    private readonly IClock _clock;
    private readonly IMemApiIcon _icons;
    private readonly IMemApiAction _action;
    private readonly IMemApiTargetOutline? _targetOutline;
    private readonly RotationManager? _rotationManager;
    private readonly HotkeyIconSkin _skin;
    private readonly AcrHubWindow _hubWindow;
    private readonly AcrPanelContext _poppedOutPanelContext = new(isPoppedOut: true);

    private readonly Dictionary<string, long> _hotkeyActiveUntilMs = new(StringComparer.Ordinal);
    private readonly List<PaneState> _panes = [];
    private readonly Dictionary<string, PanelRuntimeState> _panelStates = new(StringComparer.Ordinal);
    private bool _hasSession;
    private PackageSessionKey _sessionKey;
    private OverlayLayout? _sessionLayout;
    private long? _dirtySinceMs;

    public RotationOverlayRenderer(
        IRotationUiService ui,
        IBindingDispatcher dispatcher,
        IClock clock,
        IMemApiIcon icons,
        IMemApiAction action,
        ICombatRoutineService combatRoutine,
        IMemApiTargetOutline? targetOutline = null,
        RotationManager? rotationManager = null,
        HotkeyCapture? hotkeyCapture = null)
    {
        _ui = ui;
        _dispatcher = dispatcher;
        _combatRoutine = combatRoutine;
        _clock = clock;
        _icons = icons;
        _action = action;
        _targetOutline = targetOutline;
        _rotationManager = rotationManager;
        _skin = new HotkeyIconSkin(icons);
        _hubWindow = new AcrHubWindow(dispatcher, hotkeyCapture, _skin);
    }

    public int Priority => UpdatePriorities.OverlayLayoutFlush;

    public void Draw()
    {
        if (_targetOutline?.MarkerPosition is { } position)
            UiWorldMarker.DrawDownTriangle(position);

        if (_ui.Current is not { } session)
        {
            ForgetSession();
            return;
        }

        if (!_hasSession || session.SessionKey != _sessionKey)
            SyncSession(session);
        else
            AdoptSessionLayout(session.OverlayLayout);

        var layout = _sessionLayout;
        if (layout is null)
            return;

        // Popup 1（热键）与 Popup 2（开关）
        for (var index = 0; index < _panes.Count; index++)
        {
            var pane = _panes[index];
            if (pane.Layout is not { Visible: true } windowLayout)
                continue;
            DrawPane(session, layout, pane, windowLayout);
        }

        // Popup 3（ACR 总览）
        var currentRotation = ResolveLoadedRotation(session);
        _hubWindow.Draw(session, currentRotation, mutated => ApplyImmediateLayout(session, mutated));

        // 已弹出的 ACR 独立工具面板
        if (currentRotation is not null)
            DrawPoppedOutStandalonePanels(session, currentRotation, session.OverlayLayout);
    }

    public void OnFrameworkUpdate()
    {
        _hubWindow.TickHotkeyRecording();

        if (_dirtySinceMs is not { } dirtySince)
            return;
        if (_ui.Current is not { } session || !_hasSession || session.SessionKey != _sessionKey)
        {
            _dirtySinceMs = null;
            return;
        }
        if (_clock.ElapsedMs - dirtySince < LayoutFlushThrottleMs)
            return;

        _dirtySinceMs = null;
        session.ApplyOverlayLayout(BuildLayout());
    }

    private LoadedRotation? ResolveLoadedRotation(IRotationUiSession session)
    {
        var current = _rotationManager?.Snapshot.CurrentRotation;
        if (current is not null && current.SessionKey == session.SessionKey && current.Identity == session.Owner.Rotation)
            return current;
        return null;
    }

    private bool ApplyImmediateLayout(IRotationUiSession session, OverlayLayout mutated)
    {
        if (!session.ApplyOverlayLayout(mutated))
            return false;
        AdoptSessionLayout(session.OverlayLayout);
        _dirtySinceMs = null;
        return true;
    }

    private void SyncSession(IRotationUiSession session)
    {
        _hasSession = true;
        _sessionKey = session.SessionKey;
        _panes.Clear();
        _panelStates.Clear();
        _sessionLayout = null;
        _dirtySinceMs = null;
        _hubWindow.Reset();

        var controls = session.Definition.Controls;
        var hotkeys = session.Definition.Hotkeys;
        foreach (var pane in session.Panes)
        {
            var items = BuildItems(pane, controls, hotkeys);
            if (pane.Kind == OverlayPaneKind.Hotkeys)
                foreach (var item in items.Values)
                    item.ActionId = HotkeyIconResolver.ActionIdFor(session.Definition, session.Catalog, item.IconActionId, item.Binding);
            _panes.Add(new PaneState(pane.Key, pane.TitleKey, items));
        }

        AdoptSessionLayout(session.OverlayLayout);
    }

    private void ForgetSession()
    {
        if (!_hasSession)
            return;
        _hasSession = false;
        _panes.Clear();
        _panelStates.Clear();
        _sessionLayout = null;
        _dirtySinceMs = null;
        _hotkeyActiveUntilMs.Clear();
        _hubWindow.Reset();
    }

    private void AdoptSessionLayout(OverlayLayout layout)
    {
        if (ReferenceEquals(layout, _sessionLayout))
            return;
        _sessionLayout = layout;

        foreach (var pane in _panes)
        {
            if (FindPane(layout, pane.Key) is not { } row)
            {
                pane.PushGeometry = true;
                continue;
            }

            var changed = pane.Layout is not { } previous
                || row.X != previous.X || row.Y != previous.Y
                || row.Visible != previous.Visible
                || row.PerRow != previous.PerRow
                || !ReferenceEquals(row.Hidden, previous.Hidden);
            pane.Layout = row;
            if (changed)
                pane.PushGeometry = true;
        }

        for (var i = 0; i < layout.StandalonePanels.Count; i++)
        {
            var row = layout.StandalonePanels[i];
            if (!_panelStates.TryGetValue(row.PanelKey, out var state))
            {
                state = new PanelRuntimeState();
                _panelStates[row.PanelKey] = state;
            }

            var changed = state.Layout is not { } previous
                || row.X != previous.X || row.Y != previous.Y
                || row.PoppedOut != previous.PoppedOut
                || row.Visible != previous.Visible;
            state.Layout = row;
            if (changed)
                state.PushGeometry = true;
        }
    }

    private void DrawPane(IRotationUiSession session, OverlayLayout layout, PaneState pane, OverlayPaneLayout windowLayout)
    {
        var flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize;
        if (windowLayout.Locked)
            flags |= ImGuiWindowFlags.NoMove;
        if (windowLayout.Locked && layout.HideTitleWhenLocked)
            flags |= ImGuiWindowFlags.NoTitleBar;
        if (layout.Clickthrough)
            flags |= ImGuiWindowFlags.NoInputs;

        if (pane.PushGeometry)
        {
            ImGui.SetNextWindowPos(new Vector2(windowLayout.X, windowLayout.Y), ImGuiCond.Always);
            pane.PushGeometry = false;
        }

        var spacingPx = Math.Clamp(layout.ItemSpacing, OverlayLayoutLimits.MinItemSpacing, OverlayLayoutLimits.MaxItemSpacing) * ImGuiHelpers.GlobalScale;
        using var paneColors = PushPaneColors(layout.AccentColor, (float)windowLayout.Alpha);
        using var spacingStyle = UiLayout.WithItemSpacing(new Vector2(spacingPx, spacingPx));

        var title = string.IsNullOrEmpty(pane.TitleKey) ? pane.Key : App.Loc(pane.TitleKey); // 浮层窗格标题（由 ACR 声明）
        using var window = UiWindow.Begin($"{title}###acr-overlay-{pane.Key}", flags);
        if (!window.Visible)
            return;

        ReadBackGeometry(pane, windowLayout);
        var currentLayout = pane.Layout ?? windowLayout;
        DrawItems(session, pane, layout, currentLayout);

        if (!layout.Clickthrough)
            DrawPaneContextMenu(session, layout, pane, currentLayout);
    }

    private void DrawPaneContextMenu(IRotationUiSession session, OverlayLayout layout, PaneState pane, OverlayPaneLayout current)
    {
        UiPopup.ContextWindow($"##overlay-ctx-{pane.Key}", () =>
        {
            var lockLabel = current.Locked
                ? App.Loc("combat.overlay_ctx_unlock") // 解锁位置
                : App.Loc("combat.overlay_ctx_lock");  // 锁定位置
            if (UiSelect.Selectable(lockLabel, false))
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.Update(session.OverlayLayout, pane.Key, p => p with { Locked = !p.Locked }));
            }

            if (UiSelect.Selectable(App.Loc("combat.overlay_ctx_open_hub"), false)) // 打开 ACR 总览
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.SetHubOpen(session.OverlayLayout, true));
            }

            if (UiSelect.Selectable(App.Loc("combat.overlay_ctx_hide"), false)) // 隐藏此浮层
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.Update(session.OverlayLayout, pane.Key, p => p with { Visible = false }));
            }
        });
    }

    private void DrawPoppedOutStandalonePanels(IRotationUiSession session, LoadedRotation rotation, OverlayLayout layout)
    {
        var descriptors = rotation.Rotation.StandalonePanels;
        if (descriptors.Count == 0 || layout.StandalonePanels.Count == 0)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        for (var i = 0; i < layout.StandalonePanels.Count; i++)
        {
            var panelLayout = layout.StandalonePanels[i];
            if (!panelLayout.PoppedOut || !panelLayout.Visible)
                continue;

            if (FindDescriptor(descriptors, panelLayout.PanelKey) is not { } descriptor)
                continue;

            if (!_panelStates.TryGetValue(panelLayout.PanelKey, out var state))
            {
                state = new PanelRuntimeState { Layout = panelLayout, PushGeometry = true };
                _panelStates[panelLayout.PanelKey] = state;
            }

            var current = state.Layout ?? panelLayout;
            var flags = ImGuiWindowFlags.NoCollapse;
            if (current.Locked)
                flags |= ImGuiWindowFlags.NoMove;
            if (current.Locked && layout.HideTitleWhenLocked)
                flags |= ImGuiWindowFlags.NoTitleBar;
            if (layout.Clickthrough)
                flags |= ImGuiWindowFlags.NoInputs;

            ImGui.SetNextWindowSize(new Vector2(380f * scale, 280f * scale), ImGuiCond.FirstUseEver);
            if (state.PushGeometry)
            {
                ImGui.SetNextWindowPos(new Vector2(current.X, current.Y), ImGuiCond.Always);
                state.PushGeometry = false;
            }

            using var panelColors = PushPaneColors(layout.AccentColor, (float)current.Alpha);
            var title = App.Loc(descriptor.TitleKey); // 独立面板标题（由 ACR 声明）
            var open = true;
            using var window = UiWindow.Begin($"{title}###acr-panel-{session.Owner.Rotation.RotationId.Value}-{descriptor.PanelKey}", ref open, flags);
            if (!open)
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.SetStandalonePanelVisible(session.OverlayLayout, descriptor.PanelKey, false));
                continue;
            }

            if (!window.Visible)
                continue;

            ReadBackPanelGeometry(state, current);

            try
            {
                rotation.Rotation.DrawStandalonePanel(descriptor.PanelKey, _poppedOutPanelContext);
            }
            catch (Exception ex)
            {
                CoreLogger.Warning($"Popped-out standalone panel '{descriptor.PanelKey}' draw faulted: {ex.Message}");
                StatusBadge.Error(App.Loc("combat.hub_panel_draw_error")); // 面板绘制出错，详见日志
            }

            if (!layout.Clickthrough)
                DrawStandalonePanelContextMenu(session, descriptor.PanelKey, state.Layout ?? current);
        }
    }

    private void DrawStandalonePanelContextMenu(IRotationUiSession session, string panelKey, StandalonePanelLayout current)
    {
        UiPopup.ContextWindow($"##panel-ctx-{panelKey}", () =>
        {
            var lockLabel = current.Locked
                ? App.Loc("combat.overlay_ctx_unlock") // 解锁位置
                : App.Loc("combat.overlay_ctx_lock");  // 锁定位置
            if (UiSelect.Selectable(lockLabel, false))
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.UpdateStandalonePanel(session.OverlayLayout, panelKey, p => p with { Locked = !p.Locked }));
            }

            if (UiSelect.Selectable(App.Loc("combat.hub_dock_back"), false)) // 收回总览
            {
                var updated = OverlayLayoutEdit.UpdateStandalonePanel(session.OverlayLayout, panelKey, p => p with { PoppedOut = false });
                updated = OverlayLayoutEdit.SetHubOpen(updated, true);
                ApplyImmediateLayout(session, updated);
            }

            if (UiSelect.Selectable(App.Loc("combat.overlay_ctx_hide"), false)) // 隐藏此浮层
            {
                ApplyImmediateLayout(session, OverlayLayoutEdit.SetStandalonePanelVisible(session.OverlayLayout, panelKey, false));
            }
        });
    }

    private void ReadBackGeometry(PaneState pane, OverlayPaneLayout current)
    {
        var position = ImGui.GetWindowPos();
        if (position.X == current.X && position.Y == current.Y)
            return;

        pane.Layout = current with { X = position.X, Y = position.Y };
        _dirtySinceMs ??= _clock.ElapsedMs;
    }

    private void ReadBackPanelGeometry(PanelRuntimeState state, StandalonePanelLayout current)
    {
        var position = ImGui.GetWindowPos();
        if (position.X == current.X && position.Y == current.Y)
            return;

        state.Layout = current with { X = position.X, Y = position.Y };
        _dirtySinceMs ??= _clock.ElapsedMs;
    }

    private void DrawItems(IRotationUiSession session, PaneState pane, OverlayLayout layout, OverlayPaneLayout windowLayout)
    {
        var perRow = Math.Clamp(windowLayout.PerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow);
        var hidden = pane.HiddenSetFor(windowLayout.Hidden);

        var visibleCount = 0;
        var cell = Vector2.Zero;
        foreach (var key in windowLayout.Order)
        {
            if (hidden.Contains(key) || !pane.Items.TryGetValue(key, out var counted) || !counted.Renderable)
                continue;
            visibleCount++;
            var measured = MeasureItem(session, counted, layout);
            if (measured.X > cell.X) cell.X = measured.X;
            if (measured.Y > cell.Y) cell.Y = measured.Y;
        }

        if (visibleCount == 0)
            return;

        var (_, columns) = OverlayGrid.Split(visibleCount, perRow);
        var slot = 0;
        foreach (var key in windowLayout.Order)
        {
            if (hidden.Contains(key) || !pane.Items.TryGetValue(key, out var item) || !item.Renderable)
                continue;

            if (slot % columns != 0)
                ImGui.SameLine();
            using (ImRaii.PushId(item.Key))
                DrawItem(session, item, cell, layout);
            slot++;
        }

        var remainder = slot % columns;
        if (remainder != 0)
        {
            for (var index = remainder; index < columns; index++)
            {
                ImGui.SameLine();
                UiLayout.Placeholder(cell);
            }
        }
    }

    private Vector2 MeasureItem(IRotationUiSession session, OverlayItem item, OverlayLayout layout)
    {
        if (item.IsHotkey)
        {
            var label = ResolveIcon(item) is null ? LocalizeLabel(item.LabelKey) : null;
            return HotkeyIconSkin.CellSize(label, HotkeyFormatter.Format(session.ReadHotkey(item.Key).Chord), layout.IconSize);
        }

        var displayLabel = LocalizeLabel(item.ShortLabelKey ?? item.LabelKey);
        return item.RenderKind switch
        {
            // 无圆点胶囊开关：用短标签与 PillHeight 测量，两态文字一致，避免切换抖动。
            OverlayItemRenderKind.Toggle => PillToggle.MeasureScreen(displayLabel, layout.PillHeight, PillHorizontalPadding),
            _ => MeasureText(displayLabel, layout.PillHeight),
        };
    }

    private static Vector2 MeasureText(string text, float minLogicalHeight)
    {
        var padding = ImGui.GetStyle().FramePadding;
        var size = ImGui.CalcTextSize(text);
        var minH = Math.Clamp(minLogicalHeight, OverlayLayoutLimits.MinPillHeight, OverlayLayoutLimits.MaxPillHeight) * ImGuiHelpers.GlobalScale;
        return new Vector2(size.X + padding.X * 2f, MathF.Max(size.Y + padding.Y * 2f, minH));
    }

    private void DrawItem(IRotationUiSession session, OverlayItem item, Vector2 cell, OverlayLayout layout)
    {
        switch (item.RenderKind)
        {
            case OverlayItemRenderKind.Toggle:
                DrawToggle(session, item, cell, layout.AccentColor);
                return;
            case OverlayItemRenderKind.Action:
                if (item.IsHotkey)
                    DrawHotkey(session, item, cell, layout.IconSize);
                else
                    DrawAction(session, item, cell);
                return;
            default:
                return;
        }
    }

    private void DrawAction(IRotationUiSession session, OverlayItem item, Vector2 cell)
    {
        var label = LocalizeLabel(item.ShortLabelKey ?? item.LabelKey);
        var clicked = ImGui.Button(label, cell);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Button, label);
        if (clicked && item.Binding is { } binding)
            _dispatcher.Dispatch(binding, session.SessionKey);
        ShowControlTooltip(session, item);
    }

    // Popup 2 开关窗格：渲染无圆点胶囊开关 PillToggle，悬停展示完整标签、说明及关联热键。
    private void DrawToggle(IRotationUiSession session, OverlayItem item, Vector2 cell, double[] accent)
    {
        var on = ReadToggle(session, item);
        var shortLabel = LocalizeLabel(item.ShortLabelKey ?? item.LabelKey);
        var accentColor = OverlayItemHelper.ToVector4(accent);
        if (PillToggle.Draw("##pill", shortLabel, on, accentColor, cell))
            SetToggle(session, item, !on);
        ShowControlTooltip(session, item);
    }

    internal bool ReadToggle(IRotationUiSession session, OverlayItem item)
    {
        if (item.FrameworkToggle is { } frameworkToggle)
            return frameworkToggle.Read(_combatRoutine);
        var read = session.Snapshot.Controls.Read(item.Key, SettingValueKind.Bool);
        return read.Kind == SettingReadStatus.Found && read.Value.Bool;
    }

    internal void SetToggle(IRotationUiSession session, OverlayItem item, bool enabled)
    {
        if (item.FrameworkToggle is { } frameworkToggle)
            frameworkToggle.Write(_combatRoutine, enabled);
        else
            session.SetControl(item.Key, SettingValue.FromBool(enabled));
    }

    // Popup 1 热键窗格：动态图标尺寸 + CD/充能角标 + 热键角标。
    private void DrawHotkey(IRotationUiSession session, OverlayItem item, Vector2 cell, float iconSize)
    {
        var (enabled, chord) = session.ReadHotkey(item.Key);
        var icon = ResolveIcon(item);
        var label = icon is null ? LocalizeLabel(item.LabelKey) : null;
        var active = IsHotkeyActive(item.Key);
        var pressed = _skin.Draw(item.Key, cell, icon, label, HotkeyFormatter.Format(chord), enabled, active,
            troubled: false, face: null, decorate: (min, max) => DrawHotkeyStatus(item, min, max, iconSize),
            logicalIconSize: iconSize);

        if (pressed)
        {
            _hotkeyActiveUntilMs[item.Key] = _clock.ElapsedMs + HotkeyActiveMs;
            session.InvokeHotkey(item.Key, candidate => CombatRoutineHotkeys.Dispatch(_dispatcher, session, candidate));
        }

        ShowHotkeyTooltip(session, item);
    }

    private void DrawHotkeyStatus(OverlayItem item, Vector2 iconMin, Vector2 iconMax, float iconSize)
    {
        if (item.ActionId == 0)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var drawList = ImGui.GetWindowDrawList();
        var remainingMs = _action.GetNextChargeMs(item.ActionId);
        if (!float.IsFinite(remainingMs) || remainingMs <= 0f)
            remainingMs = _action.GetCooldownMs(item.ActionId);
        if (float.IsFinite(remainingMs) && remainingMs > 0f && MathF.Abs(remainingMs - _action.GetRemainingGCDMs()) < GcdCooldownToleranceMs)
            remainingMs = 0f;
        if (float.IsFinite(remainingMs) && remainingMs > 0f && remainingMs < 3_600_000f)
        {
            var seconds = ((int)MathF.Ceiling(remainingMs / 1000f)).ToString(CultureInfo.InvariantCulture);
            var position = new Vector2(iconMin.X + 3f * scale, iconMax.Y - ImGui.GetTextLineHeight() - 2f * scale);
            drawList.AddText(position + new Vector2(scale, scale), 0xB0000000u, seconds);
            drawList.AddText(position, 0xFFFFFFFFu, seconds);
        }

        if (_action.MaxCharges(item.ActionId) <= 1)
            return;
        var charges = (int)_action.CurrentCharges(item.ActionId);
        if (_skin.ChargePip(charges) is not { } chargeHandle)
            return;
        var pip = HotkeyIconSkin.TileSideFor(iconSize) * 0.3f;
        drawList.AddImage(chargeHandle,
            new Vector2(iconMax.X - pip - 2f * scale, iconMax.Y - pip - 2f * scale),
            new Vector2(iconMax.X - 2f * scale, iconMax.Y - 2f * scale));
    }

    private bool IsHotkeyActive(string key)
        => _hotkeyActiveUntilMs.TryGetValue(key, out var until) && _clock.ElapsedMs < until;

    private static void ShowControlTooltip(IRotationUiSession session, OverlayItem item)
    {
        if (!ImGui.IsItemHovered())
            return;

        var label = LocalizeLabel(item.LabelKey);
        var description = LocalizeLabel(item.DescriptionKey ?? string.Empty);
        var boundHotkeys = OverlayItemHelper.FormatBoundHotkeys(session, item.Key);
        if (label.Length == 0 && description.Length == 0 && boundHotkeys is null)
            return;

        var text = label;
        if (description.Length > 0)
            text = text.Length > 0 ? $"{text}\n{description}" : description;
        if (!string.IsNullOrEmpty(boundHotkeys))
            text = $"{text}\n{App.Loc("combat.overlay_bound_hotkey", boundHotkeys)}"; // 热键：{0}
        UiTooltip.ForLast(text);
    }

    private static void ShowHotkeyTooltip(IRotationUiSession session, OverlayItem item)
    {
        if (!ImGui.IsItemHovered())
            return;
        var (enabled, chord) = session.ReadHotkey(item.Key);
        var text = $"{LocalizeLabel(item.LabelKey)}\n{HotkeyFormatter.Describe(chord)}";
        if (!enabled)
            text += "\n" + App.Loc("combat.overlay_hotkey_disabled"); // 已禁用：按下去不会派发
        if (item.RepeatIntervalMs > 0)
            text += "\n" + App.Loc("combat.overlay_hotkey_repeat", item.RepeatDelayMs, item.RepeatIntervalMs); // 长按重复：{0}ms 后开始，此后每 {1}ms
        UiTooltip.ForLast(text);
    }

    private static string LocalizeLabel(string labelKey) => string.IsNullOrEmpty(labelKey) ? string.Empty : App.Loc(labelKey); // 控件/项标签（由 ACR 声明）

    private static ImRaii.ColorDisposable PushPaneColors(double[] accent, float alpha)
    {
        var red = (float)accent[0];
        var green = (float)accent[1];
        var blue = (float)accent[2];
        return UiColors
            .Push(ImGuiCol.WindowBg, new Vector4(0f, 0f, 0f, Math.Clamp(alpha, (float)OverlayLayoutLimits.MinAlpha, (float)OverlayLayoutLimits.MaxAlpha)))
            .Push(ImGuiCol.Header, Shade(red, green, blue, 0.8f))
            .Push(ImGuiCol.Button, Shade(red, green, blue, 0.55f))
            .Push(ImGuiCol.ButtonHovered, Shade(red, green, blue, 0.75f))
            .Push(ImGuiCol.ButtonActive, Shade(red, green, blue, 1.0f))
            .Push(ImGuiCol.Border, Shade(red, green, blue, 0.4f))
            .Push(ImGuiCol.Text, new Vector4(0.85f + 0.15f * red, 0.85f + 0.15f * green, 0.85f + 0.15f * blue, 1f));
    }

    private static Vector4 Shade(float red, float green, float blue, float scale)
        => new(red * scale, green * scale, blue * scale, 1f);

    private OverlayLayout BuildLayout()
    {
        var rows = new OverlayPaneLayout[_panes.Count];
        for (var index = 0; index < _panes.Count; index++)
            rows[index] = _panes[index].Layout!;

        var current = _sessionLayout!;
        if (_panelStates.Count == 0 || current.StandalonePanels.Count == 0)
            return current with { Panes = rows };

        var panelRows = new StandalonePanelLayout[current.StandalonePanels.Count];
        for (var i = 0; i < panelRows.Length; i++)
        {
            var existing = current.StandalonePanels[i];
            panelRows[i] = _panelStates.TryGetValue(existing.PanelKey, out var state) && state.Layout is { } updated
                ? updated
                : existing;
        }
        return current with { Panes = rows, StandalonePanels = panelRows };
    }

    private static OverlayPaneLayout? FindPane(OverlayLayout layout, string key)
    {
        for (var index = 0; index < layout.Panes.Count; index++)
            if (string.Equals(layout.Panes[index].PaneKey, key, StringComparison.Ordinal))
                return layout.Panes[index];
        return null;
    }

    private static StandalonePanelDescriptor? FindDescriptor(IReadOnlyList<StandalonePanelDescriptor> descriptors, string panelKey)
    {
        for (var i = 0; i < descriptors.Count; i++)
            if (string.Equals(descriptors[i].PanelKey, panelKey, StringComparison.Ordinal))
                return descriptors[i];
        return null;
    }

    public static Dictionary<string, OverlayItem> BuildItems(OverlayPane pane, IReadOnlyList<UiControl> controls, IReadOnlyList<RotationHotkey> hotkeys)
    {
        var items = new Dictionary<string, OverlayItem>(pane.ItemKeys.Count, StringComparer.Ordinal);
        foreach (var key in pane.ItemKeys)
        {
            if (pane.Kind == OverlayPaneKind.Hotkeys)
            {
                var hotkey = FindHotkey(hotkeys, key);
                items[key] = hotkey is null
                    ? OverlayItem.Unrenderable(key)
                    : new OverlayItem(key, OverlayItemRenderKind.Action, hotkey.LabelKey, hotkey.Binding, isHotkey: true)
                    {
                        RepeatDelayMs = hotkey.RepeatDelayMs,
                        RepeatIntervalMs = hotkey.RepeatIntervalMs,
                        IconFile = hotkey.IconFile,
                        IconId = hotkey.IconId,
                        IconActionId = hotkey.IconActionId,
                    };
                continue;
            }

            if (FrameworkCombatToggle.FindOverlayToggle(key, controls, hotkeys) is { } toggle)
            {
                items[key] = new OverlayItem(key, OverlayItemRenderKind.Toggle, toggle.LabelKey, binding: null, isHotkey: false)
                {
                    ShortLabelKey = toggle.ShortLabelKey,
                    DescriptionKey = toggle.DescriptionKey,
                    FrameworkToggle = toggle,
                };
                continue;
            }

            if (FindControl(controls, key) is not { } control)
            {
                items[key] = OverlayItem.Unrenderable(key);
                continue;
            }

            var kind = OverlayItemKind.Classify(control.Kind);
            if (kind == OverlayItemRenderKind.Omitted)
                CoreLogger.Debug($"Overlay pane '{pane.Key}' lists a value control '{key}' ({control.Kind}); value controls are not drawn on the overlay.");
            items[key] = new OverlayItem(key, kind, control.LabelKey, control.Binding, isHotkey: false)
            {
                ShortLabelKey = control.ShortLabelKey,
                DescriptionKey = control.DescriptionKey,
            };
        }
        return items;
    }

    public ImTextureID? ResolveIcon(OverlayItem item)
    {
        if (!item.IsHotkey || !item.Renderable)
            return null;

        return HotkeyIconResolver.Resolve(_icons, item.IconFile, item.IconId, item.ActionId);
    }

    private static UiControl? FindControl(IReadOnlyList<UiControl> controls, string key)
    {
        for (var index = 0; index < controls.Count; index++)
            if (string.Equals(controls[index].Key, key, StringComparison.Ordinal))
                return controls[index];
        return null;
    }

    private static RotationHotkey? FindHotkey(IReadOnlyList<RotationHotkey> hotkeys, string key)
    {
        for (var index = 0; index < hotkeys.Count; index++)
            if (string.Equals(hotkeys[index].Key, key, StringComparison.Ordinal))
                return hotkeys[index];
        return null;
    }

    private sealed class PaneState(string key, string titleKey, Dictionary<string, OverlayItem> items)
    {
        public string Key { get; } = key;
        public string TitleKey { get; } = titleKey;
        public Dictionary<string, OverlayItem> Items { get; } = items;
        public OverlayPaneLayout? Layout { get; set; }
        public bool PushGeometry { get; set; }
        private IReadOnlyList<string>? _hiddenSource;
        private HashSet<string> _hidden = new(StringComparer.Ordinal);

        public HashSet<string> HiddenSetFor(IReadOnlyList<string> hidden)
        {
            if (ReferenceEquals(hidden, _hiddenSource))
                return _hidden;
            _hiddenSource = hidden;
            _hidden = new HashSet<string>(hidden, StringComparer.Ordinal);
            return _hidden;
        }
    }

    private sealed class PanelRuntimeState
    {
        public StandalonePanelLayout? Layout { get; set; }
        public bool PushGeometry { get; set; }
    }

    /// <summary>浮层窗格中的单个可绘制项投影。</summary>
    public sealed class OverlayItem(string key, OverlayItemRenderKind renderKind, string labelKey, Binding? binding, bool isHotkey)
    {
        public string Key { get; } = key;
        public OverlayItemRenderKind RenderKind { get; } = renderKind;
        public bool Renderable => RenderKind != OverlayItemRenderKind.Omitted;
        public string LabelKey { get; } = labelKey;
        public string? ShortLabelKey { get; init; }
        public Binding? Binding { get; } = binding;
        public bool IsHotkey { get; } = isHotkey;
        internal FrameworkCombatToggle? FrameworkToggle { get; init; }
        public string? DescriptionKey { get; init; }
        public int RepeatDelayMs { get; init; }
        public int RepeatIntervalMs { get; init; }
        public string? IconFile { get; init; }
        public uint IconId { get; init; }
        public uint IconActionId { get; init; }
        public uint ActionId { get; set; }

        public static OverlayItem Unrenderable(string key)
            => new(key, OverlayItemRenderKind.Omitted, string.Empty, binding: null, isHotkey: false);
    }
}
