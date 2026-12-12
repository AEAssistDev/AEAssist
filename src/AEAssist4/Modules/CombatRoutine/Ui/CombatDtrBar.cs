using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Localization;
using AEAssist4.ImGuiEx.Controls;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AEAssist4.CombatRoutine;

// 服务器信息栏与主面板共用循环三态，选敌开关独立于循环状态。
[Service]
internal sealed class CombatDtrBar(
    IDtrBar bar,
    ICombatRoutineService combat,
    Configuration configuration,
    IDalamudPluginInterface pluginInterface,
    ILocalization loc) : IFrameworkUpdate, IDisposable
{
    private IDtrBarEntry? _entry;
    private (CombatControlState State, bool Targeting, uint? Hold, string Language)? _displayed;
    private bool _disposed;

    public int Priority => UpdatePriorities.DtrBar;

    private CombatControlState State =>
        SegmentedStateBar.MapState(combat.IsEnabled, combat.IsPaused, combat.IsStopped);

    public void OnFrameworkUpdate()
    {
        if (_disposed)
            return;

        // 仅比较轻量字段，避免逐帧构造战斗快照、SeString 和触发原生布局刷新。
        var state = State;
        var targeting = configuration.TargetSelector.Enabled;
        var hold = state == CombatControlState.Running ? combat.NoCastingStatusId : null;
        var current = (state, targeting, hold, loc.CurrentLanguage);
        if (_displayed == current)
            return;

        var status = state switch
        {
            CombatControlState.Running => loc.Translate("combat.overlay_status_run"), // 运行
            CombatControlState.Paused => loc.Translate("combat.overlay_status_paused"), // 暂停
            _ => loc.Translate("combat.overlay_status_stopped"), // 停止
        };
        var tooltip = loc.Translate("dtr.tooltip"); // 循环与自动选敌操作
        if (hold is > 0)
        {
            status += loc.Translate("dtr.hold"); // 临时停手
            tooltip += "\n" + loc.Translate("combat.no_casting_status", hold); // 临时停手状态 ID
        }
        var target = targeting ? loc.Translate("dtr.target_on") : loc.Translate("dtr.target_off"); // 选敌开 / 关
        var text = $"AE4 {status} · {target}";
        if (_entry is null)
        {
            _entry = bar.Get("AEAssist4", text);
            _entry.OnClick = OnClick;
        }
        else
            _entry.Text = text;
        _entry.Tooltip = tooltip;
        _displayed = current;
    }

    private void OnClick(DtrInteractionEvent e)
    {
        if (_disposed || e.ScrollDirection != MouseScrollDirection.None)
            return;

        switch (e.ClickType, e.ModifierKeys)
        {
            case (MouseClickType.Left, ClickModifierKeys.None):
                RotationPanel.ApplyControlState(combat, State == CombatControlState.Running
                    ? CombatControlState.Paused : CombatControlState.Running);
                break;
            case (MouseClickType.Left, ClickModifierKeys.Shift):
                RotationPanel.ApplyControlState(combat, CombatControlState.Stopped);
                break;
            case (MouseClickType.Right, ClickModifierKeys.None):
                var settings = configuration.TargetSelector;
                settings.Enabled = !settings.Enabled;
                configuration.Save(pluginInterface);
                break;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_entry is null)
            return;
        _entry.OnClick = null;
        _entry.Dispose();
        _entry = null;
    }
}
