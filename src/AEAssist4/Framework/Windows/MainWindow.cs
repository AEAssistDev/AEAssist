using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Windows;

// 主窗口：左侧 NavRailLayout 导航与状态页脚 + 右侧模块内容区。
[Service]
internal sealed class MainWindow : Window
{
    private const float RailLogicalWidth = 180f;

    private readonly ModuleManager _moduleManager;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IMemApiClient _client;
    private readonly ConfigWindow _configWindow;
    private readonly string? _buildDateText;

    // 主界面最后一次绘制的位置：关闭后 `MainWindowDock` 从这里冒出来，避免图标跳到一个陌生角落。
    public Vector2 LastPosition { get; private set; } = new(40f, 40f);

    public MainWindow(
        ModuleManager moduleManager,
        IDalamudPluginInterface pluginInterface,
        ICombatRoutineService combatRoutine,
        RotationManager rotationManager,
        IMemApiClient client,
        ConfigWindow configWindow,
        RuntimePathLayout? pathLayout = null)
        : base("AEAssist4##MainWindow")
    {
        _moduleManager = moduleManager;
        _pluginInterface = pluginInterface;
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _client = client;
        _configWindow = configWindow;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(600, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        // 生产流式加载下 typeof(CoreEntry).Assembly.Location 为空，优先读取注入布局并回退到 CoreEntry 解析策略。
        var baseDir = pathLayout?.RuntimeRoot
            ?? (string.IsNullOrEmpty(App.BaseDirectory)
                ? pluginInterface.AssemblyLocation?.Directory?.FullName
                : App.BaseDirectory);
        var assemblyLocation = CoreEntry.ResolveAssemblyFilePath(baseDir, pluginInterface.AssemblyLocation?.FullName);
        if (!string.IsNullOrEmpty(assemblyLocation))
        {
            try
            {
                _buildDateText = File.GetLastWriteTime(assemblyLocation).ToString("yyyy-MM-dd");
            }
            catch (Exception ex)
            {
                CoreLogger.Warning($"{ex}");
            }
        }
    }

    public override void Draw()
    {
        NavRailLayout.Draw("##main-nav", RailLogicalWidth, DrawLeftPanel, DrawRightPanel);
        LastPosition = ImGui.GetWindowPos();
    }

    private void DrawLeftPanel()
    {
        var manifest = _pluginInterface.Manifest;
        UiText.Label(manifest.Name ?? "AEAssist4");
        UiText.Disabled($"v{manifest.AssemblyVersion}");

        if (!string.IsNullOrEmpty(_buildDateText))
        {
            UiText.Disabled(_buildDateText);
        }

        UiLayout.Divider();

        var modules = _moduleManager.Modules;
        for (var i = 0; i < modules.Count; i++)
        {
            var module = modules[i];
            var isSelected = _moduleManager.SelectedModule == module;

            if (UiSelect.Selectable(App.Loc(module.Info.LocKey), isSelected)) // LocKey 取值如 "module.home"→"首页"、"module.combat"→"战斗循环"
            {
                _moduleManager.SelectModule(i);
            }

            if (isSelected)
                ImGui.SetItemDefaultFocus();
        }

        DrawRailFooter();
    }

    private void DrawRailFooter()
    {
        var state = SegmentedStateBar.MapState(_combatRoutine.IsEnabled, _combatRoutine.IsPaused, _combatRoutine.IsStopped);
        var stateLabel = state switch
        {
            CombatControlState.Running => App.Loc("combat.state_run"),   // 运行
            CombatControlState.Paused => App.Loc("combat.state_pause"),  // 暂停
            _ => App.Loc("combat.state_stop"),                           // 停止
        };

        var jobText = _client.CurrentJob is { } job
            ? job.ToString()
            : App.Loc("home.job_none"); // 未登录 / 未知
        var acrText = _rotationManager.Snapshot.CurrentRotation?.DisplayName
            ?? App.Loc("combat.none"); // 无
        var metaText = $"{jobText} · {acrText}";

        var scale = ImGuiHelpers.GlobalScale;
        var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        var metaSize = ImGui.CalcTextSize(metaText, false, availW);
        var badgeH = ImGui.GetTextLineHeight() + 4f * scale;
        var btnH = ImGui.GetFrameHeight();
        var spacingY = ImGui.GetStyle().ItemSpacing.Y;
        var footerH = spacingY * 4f + 2f + badgeH + metaSize.Y + btnH;

        var pushDown = ImGui.GetContentRegionAvail().Y - footerH;
        if (pushDown > 0f)
            UiLayout.Placeholder(new Vector2(0f, pushDown));

        UiLayout.Divider();
        StatusBadge.Draw(stateLabel, SegmentedStateBar.StateAccentColor(state));
        UiText.Wrapped(metaText);

        if (ScaledButton.Draw(App.Loc("main.open_settings"), widthLogical: MathF.Max(1f, availW / scale))) // 宿主设置
            _configWindow.IsOpen = true;
    }

    private void DrawRightPanel()
    {
        _moduleManager.SelectedModule?.DrawContent();
    }
}
