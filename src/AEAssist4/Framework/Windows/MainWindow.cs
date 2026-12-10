using System.Numerics;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Windows;

// 主窗口：左导航 + 右模块内容。
[Service]
internal sealed class MainWindow : Window
{
    private readonly ModuleManager _moduleManager;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly string? _buildDateText;

    public MainWindow(ModuleManager moduleManager, IDalamudPluginInterface pluginInterface)
        : base("AEAssist4##MainWindow")
    {
        _moduleManager = moduleManager;
        _pluginInterface = pluginInterface;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(600, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        // 生产流式加载下 typeof(CoreEntry).Assembly.Location 为空，复用 CoreEntry 的约定路径解析策略。
        var baseDir = string.IsNullOrEmpty(App.BaseDirectory)
            ? pluginInterface.AssemblyLocation?.Directory?.FullName
            : App.BaseDirectory;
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
        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = Math.Max(avail.X * 0.3f, 200);
        var rightWidth = avail.X - leftWidth;

        // 左右两个子窗口固定尺寸且带边框，配对由 UiLayout.Child 内部的 ImRaii 保证。
        UiLayout.Child("##LeftPanel", new Vector2(leftWidth, avail.Y), DrawLeftPanel);
        UiLayout.SameLine(() => UiLayout.Child("##RightPanel", new Vector2(rightWidth, avail.Y), DrawRightPanel));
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
    }

    private void DrawRightPanel()
    {
        _moduleManager.SelectedModule?.DrawContent();
    }
}
