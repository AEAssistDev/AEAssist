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
    }

    public override void Draw()
    {
        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = Math.Max(avail.X * 0.3f, 200);
        var rightWidth = avail.X - leftWidth;

        // 两个子窗口都是固定尺寸 + 边框。配对由 UiLayout.Child 内部的 ImRaii 保证——
        // 以前这里是 `try/finally`，中途抛异常靠 finally 补 EndChild，现在连补都不用写。
        UiLayout.Child("##LeftPanel", new Vector2(leftWidth, avail.Y), DrawLeftPanel);
        UiLayout.SameLine(() => UiLayout.Child("##RightPanel", new Vector2(rightWidth, avail.Y), DrawRightPanel));
    }

    private void DrawLeftPanel()
    {
        var manifest = _pluginInterface.Manifest;
        UiText.Label(manifest.Name ?? "AEAssist4");
        UiText.Disabled($"v{manifest.AssemblyVersion}");

        var assemblyLocation = typeof(CoreEntry).Assembly.Location;
        if (!string.IsNullOrEmpty(assemblyLocation))
        {
            try
            {
                var buildDate = File.GetLastWriteTime(assemblyLocation);
                UiText.Disabled(buildDate.ToString("yyyy-MM-dd"));
            }
            catch (Exception ex)
            {
                CoreLogger.Warning($"{ex}");
            }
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
