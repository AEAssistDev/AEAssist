using System.Numerics;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.Framework.Windows;

// 页面只维护一套业务回调。原生终端用独立布局与命中检测，离线探针和兼容面板使用已有控件。
internal static class PageUi
{
    internal static TerminalSurface? Native { get; set; }

    internal static IslandTheme.Scope PushTheme(Vector4 accent, float windowPaddingLogical = IslandTheme.WindowPadding,
        float framePaddingYLogical = 5f, uint fadeId = 0)
        => App.Resolve<Config.Configuration>().UseRhineLab
            ? IslandTheme.PushTerminal(accent, windowPaddingLogical, framePaddingYLogical, fadeId)
            : IslandTheme.Push(accent, windowPaddingLogical, framePaddingYLogical, fadeId);
    internal static float Available => Native?.Available ?? ImGui.GetContentRegionAvail().X;
    internal static float Scale => Native == null ? ImGuiHelpers.GlobalScale : 1;
    internal static float LastRight => Native?.LastRight ?? ImGui.GetItemRectMax().X;
    internal static float Right => Native?.Right ?? (ImGui.GetWindowPos().X + ImGui.GetContentRegionMax().X);
    internal static float TextWidth(string label) => Native?.WidthOf(label) ?? ImGui.CalcTextSize(label).X;
    internal static float Gap => Native == null ? ImGui.GetStyle().ItemSpacing.X : 8;
    internal static float Inner => Native == null ? ImGui.GetStyle().ItemInnerSpacing.X : 6;
    internal static float Pad => Native == null ? ImGui.GetStyle().FramePadding.X : 10;
    internal static IDisposable Accent() => Native == null ? UiColors.Push(ImGuiCol.Text, UiColors.Accent()) : new TerminalSurface.Exit(static () => { });
    internal static IDisposable Disabled(bool disabled = true) => Native?.Disable(disabled) ?? UiLayout.Disabled(disabled);
    internal static IDisposable Indent() => Native?.Indent() ?? UiLayout.Indent();
    internal static IDisposable Id(int i) => Native?.Scope(i) ?? ImRaii.PushId(i);
    internal static IDisposable Id(string i) => Native?.Scope(i) ?? ImRaii.PushId(i);
    internal static IDisposable Page(string id, int key) => Native?.Scope(key) ?? UiLayout.PageEnter(id, key);
    internal static IDisposable SetWidth(float width) => Native?.Width(width) ?? UiLayout.WithItemWidth(width);
    internal static void Width(float w, Action body) { if (Native == null) UiLayout.Width(w, body); else { using var scope = Native.Width(w); body(); } }
    internal static void Same(float x = 0, float spacing = -1) { if (Native != null) Native.Same(); else ImGui.SameLine(x, spacing); }
    internal static void RowEnd(Action body) { Same(); body(); }
    internal static void Tree(string label, Action body, ImGuiTreeNodeFlags flags = 0)
    {
        if (Native != null) Native.Tree(label, body, flags.HasFlag(ImGuiTreeNodeFlags.DefaultOpen)); else UiLayout.TreeNode(label, body, flags);
    }
    internal static bool Edited() => Native?.Edited ?? ImGui.IsItemDeactivatedAfterEdit();
    internal static bool Button(string label, float widthLogical = 0, float heightLogical = 0) => Native?.Button(label, (int)widthLogical, heightLogical > 0 ? (int)heightLogical : 32) ?? ScaledButton.Draw(label, widthLogical, heightLogical);
    internal static bool Small(string label) => Native?.Button(label, 0, 26) ?? ScaledButton.Small(label);
    internal static bool Check(string label, bool value, Action<bool> change) => Native?.Checkbox(label, value, change) ?? ConfigCheckbox.Draw(label, value, change);
    internal static bool Int(string label, ref int value, int min, int max)
    {
        if (Native == null) return UiInput.SliderInt(label, ref value, min, max);
        float v = value; Native.Slider(label, ref v, min, max, "");
        var old = value; value = (int)MathF.Round(v); return value != old;
    }
    internal static bool Float(string label, ref float value, float min, float max, string fmt = "%.3f") => Native?.Slider(label, ref value, min, max, fmt) ?? UiInput.SliderFloat(label, ref value, min, max, fmt);
    internal static bool Input(string id, ref string value, int limit) => Native?.Input(id, "", ref value, limit) ?? UiInput.Text(id, ref value, limit);
    internal static bool Search(string id, string hint, ref string value, int limit, float logicalWidth) => Native?.Input(id, hint, ref value, limit, (int)logicalWidth) ?? UiSearchInput.Draw(id, hint, ref value, limit, logicalWidth: logicalWidth);
    internal static bool Select(string label, bool selected) => Native?.Select(label, selected) ?? UiSelect.Selectable(label, selected);
    internal static void Combo(string label, string preview, Action options) { if (Native != null) Native.Combo(label, preview, options); else UiSelect.Combo(label, preview, options); }
    internal static int Tabs(string id, IReadOnlyList<string> labels) => Native?.Tabs(id, labels) ?? SegmentedTabs.Draw(id, labels);
    internal static bool Archive(string label) => Native?.Archive(label) ?? ScaledButton.Draw($"{label}##home-archive");
    internal static void Dial(string job) => Native?.Dial(job);
    internal static void Section(int i, string title)
    {
        if (Native != null) Native.Section(title);
        else UiText.Label(title);
    }
    internal static void Metric(string label, string value, bool highlight = false)
    {
        if (Native == null) MetricGrid.MetricRow(label, value, highlight);
        else { Native.Label(label, 1); Native.Same(); Native.Label(value, highlight ? 3 : 0); }
    }
    internal static Vector2 Measure(string label, float height, float padding) => Native != null ? new(Native.WidthOf(label) + 2 * padding, height) : PillToggle.MeasureScreen(label, height, padding);
    internal static bool Pill(string id, string label, bool on, Vector4 accent, Vector2 size) => Native?.Button(label, (int)size.X, (int)size.Y, on) ?? PillToggle.Draw(id, label, on, accent, size);
    internal static CombatControlState State(string id, CombatControlState current, string run, string pause, string stop, float height)
    {
        if (Native == null) return SegmentedStateBar.Draw(id, current, run, pause, stop, height);
        if (Native.Button(run, 0, 29, current == CombatControlState.Running)) current = CombatControlState.Running;
        Native.Same();
        if (Native.Button(pause, 0, 29, current == CombatControlState.Paused)) current = CombatControlState.Paused;
        Native.Same();
        if (Native.Button(stop, 0, 29, current == CombatControlState.Stopped)) current = CombatControlState.Stopped;
        return current;
    }
    internal static bool Danger(string label, string confirm, ref UiDangerButtonState state, long now)
        => Native != null ? Native.Button(state.IsArmed(now) ? confirm : label) && state.OnClick(now) : UiDangerButton.Draw(label, confirm, ref state, now);
    internal static void Toast(ref UiToastState state, long now) { if (Native == null) UiToast.DrawSameLine(ref state, now); else if (state.IsVisible(now)) Native.Label(state.Message, 2); }
    internal static void Copy(string value) { if (Native == null) ImGui.SetClipboardText(value); else Native.Copy(value); }
    internal ref struct TableScope
    {
        private ImRaii.TableDisposable _table;
        private TerminalSurface.Grid? _grid;
        internal TableScope(string id, int count, ImGuiTableFlags flags)
        {
            if (Native != null) _grid = Native.BeginGrid(count);
            else _table = ImRaii.Table(id, count, flags);
        }
        public void Dispose() { if (_grid != null) _grid.Dispose(); else _table.Dispose(); }
        public static implicit operator bool(TableScope t) => t._grid != null || (bool)t._table;
    }
    internal static TableScope Table(string id, int count, ImGuiTableFlags flags) => new(id, count, flags);
    internal static void Header(string title, ImGuiTableColumnFlags flags = 0) { if (Native != null) Native.Table.Header(title); else ImGui.TableSetupColumn(title, flags); }
    internal static void Label(string s) { if (Native != null) Native.Label(s); else UiText.Label(s); }
    internal static void Wrapped(string s) { if (Native != null) Native.Label(s); else UiText.Wrapped(s); }
    internal static void Bullet(string s) { if (Native != null) Native.Label("·  " + s); else UiText.Bullet(s); }
    internal static void Muted(string s) { if (Native != null) Native.Label(s, 1); else UiText.Disabled(s); }
    internal static void Space() { if (Native != null) Native.Space(); else UiLayout.Spacer(); }
    internal static void Divider() { if (Native != null) Native.Divider(); else UiLayout.Divider(); }
    internal static void Tip(string s) { if (Native != null) Native.Tip(s); else UiTooltip.ForLast(s); }
    internal static void Headers() { if (Native != null) Native.Table.Headers(); else ImGui.TableHeadersRow(); }
    internal static void Row() { if (Native != null) Native.Table.Row(); else ImGui.TableNextRow(); }
    internal static void Column() { if (Native != null) Native.Table.Column(); else ImGui.TableNextColumn(); }
    internal static void Info(string s) { if (Native != null) Native.Label(s, 5); else StatusBadge.Info(s); }
    internal static void Warning(string s) { if (Native != null) Native.Label(s, 3); else StatusBadge.Warning(s); }
    internal static void Error(string s) { if (Native != null) Native.Label(s, 4); else StatusBadge.Error(s); }
    internal static void Success(string s) { if (Native != null) Native.Label(s, 2); else StatusBadge.Success(s); }
    internal static void InfoBox(string s) { if (Native != null) Native.Label(s, 5); else UiBanner.Info(s); }
    internal static void WarningBox(string s) { if (Native != null) Native.Label(s, 3); else UiBanner.Warning(s); }
    internal static void ErrorBox(string s) { if (Native != null) Native.Label(s, 4); else UiBanner.Error(s); }
}

// 页面分区在原生终端不创建子窗口。
internal sealed class PageBlock : Card
{
    public new void Draw()
    {
        if (PageUi.Native is { } ui) ui.Block(Id, Label, ContentsAction);
        else base.Draw();
    }
}
