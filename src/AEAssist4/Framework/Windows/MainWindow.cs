using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Windows;

// 主窗口：左侧 NavRailLayout 导航与状态页脚 + 右侧模块内容区。整扇窗口套浮岛主题（PreDraw 推入、PostDraw 释放）。
[Service]
internal sealed partial class MainWindow : Window
{
    private const float RailLogicalWidth = 180f;

    private readonly ModuleManager _moduleManager;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly string _stackedVersionText;
    public Vector2 LastSize { get; private set; }
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IMemApiClient _client;
    private readonly ConfigWindow _configWindow;
    private readonly ReleaseNotesPage _releaseNotes;
    private enum NotesView { Closed, Recent, History }
    private NotesView _notesView;
    private readonly string _versionText;
    private IslandTheme.Scope _theme;
    private bool _openedForSettings;

    /// <summary>右侧是否正显示宿主设置页（而不是某个模块）。</summary>
    public bool SettingsOpen { get; private set; }

    /// <summary>主窗口开着并且正停在宿主设置页。</summary>
    public bool SettingsShowing => IsOpen && SettingsOpen;

    /// <summary>
    /// 宿主设置的统一开关：卫月安装器的"设置"按钮、`/ae config`、设置面板与首页的入口都走这里。
    /// 没显示就切到设置页（主窗口关着则顺带打开）；已显示就退回模块页——若主窗口是为了看设置才打开的，一并关上。
    /// </summary>
    public void ToggleSettings()
    {
        if (SettingsShowing)
        {
            SettingsOpen = false;
            if (_openedForSettings)
                IsOpen = false;
            _openedForSettings = false;
            return;
        }

        _openedForSettings = !IsOpen;
        IsOpen = true;
        _notesView = NotesView.Closed;
        SettingsOpen = true;
    }

    public override void OnClose()
    {
        _notesView = NotesView.Closed;
        SettingsOpen = false;
        _openedForSettings = false;
    }

    // 主界面最后一次绘制的位置：关闭后 `MainWindowDock` 从这里冒出来，避免图标跳到一个陌生角落。
    public Vector2 LastPosition { get; private set; } = new(40f, 40f);

    public MainWindow(
        ModuleManager moduleManager,
        IDalamudPluginInterface pluginInterface,
        ICombatRoutineService combatRoutine,
        RotationManager rotationManager,
        IMemApiClient client,
        ConfigWindow configWindow,
        ReleaseNotesPage releaseNotes,
        CoreVersionInfo version)
        : base("AEAssist4##MainWindow")
    {
        _moduleManager = moduleManager;
        _pluginInterface = pluginInterface;
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _client = client;
        _configWindow = configWindow;
        _releaseNotes = releaseNotes;
        // 标题栏只留关闭按钮：卫月的三条杠菜单（固定窗口、鼠标穿透）对主界面没有用，还容易和关闭按钮点混。
        AllowPinning = false;
        AllowClickthrough = false;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(600, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        _versionText = version.DisplayText;
        _stackedVersionText = _versionText.Replace(" · ", "\n", StringComparison.Ordinal);
    }

    public override void PreDraw()
    {
        // 毛玻璃由 UiGlass 统一画（强度、圆角与其余窗口一致），不用 Dalamud 按用户样式自动加的那一层，免得模糊两遍。
        AllowBackgroundBlur = false;
        // 不要标题栏上的折叠按钮：浮岛主题的控件内边距较大，ImGui 把折叠和关闭两个按钮的点击范围算得互相重叠，点 X 会点成折叠。
        Flags |= ImGuiWindowFlags.NoCollapse;
        _theme = IslandTheme.Push(fadeId: 0xAE000001u);
    }

    public override void PostDraw() => _theme.Dispose();

    public override void Draw()
    {
        UiGlass.WindowBackdrop();
        if (!SettingsOpen && _releaseNotes.Pending && _notesView == NotesView.Closed)
            _notesView = NotesView.Recent;
        LastPosition = ImGui.GetWindowPos();
        LastSize = ImGui.GetWindowSize();

        NavRailLayout.Draw("##main-nav", RailLogicalWidth, DrawLeftPanel, DrawRightPanel);
    }

    private void DrawLeftPanel()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var manifest = _pluginInterface.Manifest;
        // 抬头：宽字体或版本号较长时，将构建日期整体换到下一行。
        var inset = 12f * scale;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + inset);
        UiText.Label(manifest.Name ?? "AEAssist4");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + inset);
        UiText.Disabled(ImGui.CalcTextSize(_versionText).X <= ImGui.GetContentRegionAvail().X ? _versionText : _stackedVersionText);
        UiLayout.Placeholder(new Vector2(1f, 8f * scale));

        var modules = _moduleManager.Modules;
        for (var i = 0; i < modules.Count; i++)
        {
            var module = modules[i];
            var isSelected = !SettingsOpen && _notesView == NotesView.Closed && _moduleManager.SelectedModule == module;

            using var id = ImRaii.PushId(i);
            if (NavRailLayout.Item("##main-nav-item", App.Loc(module.Info.LocKey), isSelected, role: UiWidgetRole.Selectable)) // LocKey 取值如 "module.home"→"首页"、"module.combat"→"战斗循环"
            {
                _moduleManager.SelectModule(i);
                _notesView = NotesView.Closed;
                SettingsOpen = false;
                _openedForSettings = false;
            }
        }

        if (NavRailLayout.Item("##main-release-notes", App.Loc("main.release_notes"), // 更新日志
                _notesView != NotesView.Closed, role: UiWidgetRole.Selectable))
        {
            _notesView = NotesView.History;
            SettingsOpen = false;
            _openedForSettings = false;
        }

        DrawRailFooter();
    }

    private void DrawRailFooter()
    {
        var state = SegmentedStateBar.MapState(_combatRoutine.IsEnabled, _combatRoutine.IsPaused, _combatRoutine.IsStopped);
        // 和状态胶囊同一套说法：状态点 + 文字，不只靠颜色。
        var stateLabel = state switch
        {
            CombatControlState.Running => App.Loc("combat.capsule_running"), // 运行中
            CombatControlState.Paused => App.Loc("combat.capsule_paused"),   // 已暂停
            _ => App.Loc("combat.capsule_stopped"),                          // 已停止
        };

        var jobText = _client.CurrentJob is { } job
            ? job.ToString()
            : App.Loc("home.job_none"); // 未登录 / 未知
        var acrText = _rotationManager.Snapshot.CurrentRotation?.DisplayName
            ?? App.Loc("combat.none"); // 无
        var metaText = $"{jobText} · {acrText}";

        var scale = ImGuiHelpers.GlobalScale;
        var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        var metaSize = ImGui.CalcTextSize(metaText, false, MathF.Max(1f, availW - 12f * scale));
        var lineH = ImGui.GetTextLineHeight();
        var btnH = ImGui.GetFrameHeight();
        var spacingY = ImGui.GetStyle().ItemSpacing.Y;
        var gap = 8f * scale;
        var footerH = spacingY * 5f + lineH + metaSize.Y + gap + btnH;

        var pushDown = ImGui.GetContentRegionAvail().Y - footerH;
        if (pushDown > 0f)
            UiLayout.Placeholder(new Vector2(0f, pushDown));

        // 状态行：状态点（运行时带呼吸光环）+ 加粗的状态文字。
        var stateColor = SegmentedStateBar.StateAccentColor(state);
        var dot = 10f * scale;
        var inset = 12f * scale;
        UiLayout.Placeholder(new Vector2(availW, lineH));
        var rowMin = ImGui.GetItemRectMin();
        var drawList = ImGui.GetWindowDrawList();
        UiFx.DrawStatusDot(drawList, new Vector2(rowMin.X + inset + dot * 0.5f, rowMin.Y + lineH * 0.5f), dot * 0.5f, stateColor, ImGui.GetTime(), state == CombatControlState.Running);
        var textPos = new Vector2(MathF.Floor(rowMin.X + inset + dot + 8f * scale), rowMin.Y);
        var ink = ImGui.GetColorU32(UiColors.IslandText);
        drawList.AddText(new Vector2(textPos.X, MathF.Floor(textPos.Y)), ink, stateLabel);

        using (UiColors.Push(ImGuiCol.Text, UiColors.IslandGrip))
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + inset);
            UiText.Wrapped(metaText);
        }

        UiLayout.Placeholder(new Vector2(1f, gap));
        var settingsLabel = SettingsOpen
            ? App.Loc("home.action_close_settings") // 关闭宿主设置
            : App.Loc("main.open_settings");        // 宿主设置
        if (ScaledButton.Draw($"{settingsLabel}##main-footer-settings", widthLogical: MathF.Max(1f, availW / scale)))
        {
            _notesView = NotesView.Closed;
            SettingsOpen = !SettingsOpen;
            _openedForSettings = false;
        }
    }

    private void DrawRightPanel()
    {
        // 切换左侧模块时右侧内容淡入并滑到位。
        var pageId = _notesView switch
        {
            NotesView.Recent => -3,
            NotesView.History => -4,
            _ => SettingsOpen ? -2 : _moduleManager.SelectedIndex,
        };
        using var page = UiLayout.PageEnter("##main-page", pageId);
        DrawBody();
    }

    private void DrawBody()
    {
        if (_notesView != NotesView.Closed)
            _releaseNotes.Draw(_notesView == NotesView.Recent);
        else if (SettingsOpen)
            _configWindow.DrawContent();
        else
            _moduleManager.SelectedModule?.DrawContent();
    }
}
