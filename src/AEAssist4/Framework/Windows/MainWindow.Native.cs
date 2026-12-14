using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Framework.Windows;

// 原生窗口沿用宿主页面状态与业务入口，仅离线探针仍使用 Window 的布局适配。
internal sealed partial class MainWindow
{
    private readonly TerminalSurface _terminal = new();
    internal TerminalSurface Surface => _terminal;
    private bool _nativeVisible;
    private bool _archiveWasOpen;

    // 每帧开始选一次渲染器。切换时只收起旧窗口，不触发 OnClose 清空当前页。
    internal bool SelectRenderer(bool native, HostWindowSwitchboard windows)
    {
        if (native == windows.NativeTerminal) return native;
        if (_archiveWasOpen) _terminal.ResetDeck(App.Resolve<IArchiveRenderer>());
        windows.ArchiveOpen = _archiveWasOpen = false;
        if (!native)
        {
            _terminal.Hide();
            _nativeVisible = false;
        }
        windows.NativeTerminal = native;
        return native;
    }

    internal void HideTerminal() => _terminal.Hide();
    internal void DisposeTerminal()
    {
        _terminal.Dispose();
    }

    internal void NativeFrame(nint owner, long now)
    {
        var windows = App.Resolve<HostWindowSwitchboard>();
        if (!IsOpen)
        {
            if (_nativeVisible) { OnClose(); _nativeVisible = false; }
            if (_archiveWasOpen) _terminal.ResetDeck(App.Resolve<IArchiveRenderer>());
            windows.ArchiveOpen = _archiveWasOpen = false;
            _terminal.Hide();
            return;
        }
        if (owner != 0 && !_terminal.NeedsPaint(now, windows.ArchiveOpen)) return;
        _nativeVisible = true;
        _terminal.Show(owner, now);
        LastPosition = _terminal.Position;
        LastSize = _terminal.Size;
        if (windows.ArchiveOpen)
        {
            windows.ArchiveOpen = _archiveWasOpen = _terminal.ArchiveFrame(App.Resolve<IArchiveRenderer>());
            _terminal.Present();
            return;
        }
        if (_archiveWasOpen)
        {
            _terminal.ResetDeck(App.Resolve<IArchiveRenderer>());
            _archiveWasOpen = false;
        }
        if (!SettingsOpen && _releaseNotes.Pending && _notesView == NotesView.Closed) _notesView = NotesView.Recent;
        var section = SettingsOpen ? 7 : _notesView != NotesView.Closed ? 6 : _moduleManager.SelectedIndex;
        var title = SettingsOpen ? App.Loc("config.window_title") // 宿主设置
            : section == 6 ? App.Loc("main.release_notes") // 更新日志
            : section == 0 ? App.Loc("home.dashboard_title") // 控制面板
            : App.Loc(_moduleManager.SelectedModule?.Info.LocKey ?? "module.home"); // 首页
        var state = SegmentedStateBar.MapState(_combatRoutine.IsEnabled, _combatRoutine.IsPaused, _combatRoutine.IsStopped);
        var label = App.Loc(state switch { CombatControlState.Running => "combat.capsule_running", CombatControlState.Paused => "combat.capsule_paused", _ => "combat.capsule_stopped" }); // 运行状态
        var detail = (_client.CurrentJob?.ToString() ?? App.Loc("home.job_none")) + "  /  " + (_rotationManager.Snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none")); // 职业和循环
        var settings = App.Loc(SettingsOpen ? "home.action_close_settings" : "main.open_settings"); // 宿主设置
        int choice = _terminal.Frame(section, title, _versionText, _moduleManager.Modules, label, detail, settings, DrawBody);
        _terminal.Present();
        if (_terminal.CloseRequested) { IsOpen = false; _terminal.Hide(); OnClose(); _nativeVisible = false; return; }
        if (choice < 0) return;
        SettingsOpen = choice == 7 && !SettingsOpen;
        _notesView = choice == 6 ? NotesView.History : NotesView.Closed;
        _openedForSettings = false;
        if (choice < _moduleManager.Modules.Count) _moduleManager.SelectModule(choice);
    }
}
