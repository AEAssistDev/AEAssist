using System.Numerics;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AEAssist4.Framework.Windows;

// 主界面关闭后留在屏幕上的小图标：只显示 AE2Logo，点击把主界面恢复回来。
// 由 WindowSystem 每帧调用 PreOpenCheck，因此主界面一关就出现、一开就消失，不需要额外轮询。
[Service]
internal sealed class MainWindowDock : Window
{
    private const float IconLogicalSize = 32f;
    private const string LogoFile = "AE2Logo.png";

    private readonly MainWindow _mainWindow;
    private readonly IMemApiIcon _icons;
    private readonly string? _logoPath;
    private bool _dragged;
    private bool _placed;

    public MainWindowDock(MainWindow mainWindow, IMemApiIcon icons, RuntimePathLayout? pathLayout = null)
        : base("AEAssist4###MainWindowDock")
    {
        _mainWindow = mainWindow;
        _icons = icons;
        _logoPath = ResolveLogoPath(pathLayout);

        // 只留图标本身：无标题栏/背景/边框，点击与拖动都由图标那一块区域处理。
        BgAlpha = 0f;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        IsTopMost = true;
        PositionCondition = ImGuiCond.FirstUseEver;
        Flags = ImGuiWindowFlags.NoTitleBar
            | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.AlwaysAutoResize;
    }

    public override void PreOpenCheck()
    {
        var shouldOpen = !_mainWindow.IsOpen;
        IsOpen = shouldOpen;
        if (!shouldOpen || _placed)
            return;

        // 第一次出现时贴着主界面原来的位置，用户拖过之后由 ImGui 记住新位置。
        Position = _mainWindow.LastPosition;
        _placed = true;
    }

    public override void Draw()
    {
        var size = new Vector2(IconLogicalSize * ImGuiHelpers.GlobalScale);
        var topLeft = ImGui.GetCursorScreenPos();
        if (TryGetLogoHandle(out var handle))
            UiImage.Scaled(handle, IconLogicalSize);
        else
            DrawFallback(topLeft, size);

        ImGui.SetCursorScreenPos(topLeft);
        var clicked = ImGui.InvisibleButton("##ae2-logo", size);
        // 悬停时外圈渐亮一道强调色的环，提示它点得动。
        var dockHover = UiAnim.Toggle(ImGui.GetID("##ae2-logo-hover"), ImGui.IsItemHovered());
        if (dockHover > 0f)
        {
            ImGui.GetWindowDrawList().AddRect(topLeft, topLeft + size, ImGui.GetColorU32(UiColors.Accent() with { W = 0.85f * dockHover }),
                ImGui.GetStyle().WindowRounding, ImDrawFlags.None, MathF.Max(1f, 2f * ImGuiHelpers.GlobalScale));
        }

        if (ImGui.IsItemHovered())
            UiTooltip.ForLast(App.Loc("main.dock_tooltip")); // 点击恢复主界面

        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            _dragged = true;
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }

        if (clicked && !_dragged)
        {
            _mainWindow.IsOpen = true;
            _mainWindow.BringToFront();
            _mainWindow.RequestFocus = true;
        }

        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            _dragged = false;
    }

    private bool TryGetLogoHandle(out ImTextureID handle)
    {
        handle = default;
        if (_logoPath is null
            || !_icons.TryGetTexture(_logoPath, out var wrap)
            || wrap is null)
            return false;

        handle = wrap.Handle;
        return true;
    }

    private static void DrawFallback(Vector2 topLeft, Vector2 size)
    {
        var drawList = ImGui.GetWindowDrawList();
        var rounding = ImGui.GetStyle().WindowRounding;
        drawList.AddRectFilled(topLeft, topLeft + size, ImGui.GetColorU32(new Vector4(0.10f, 0.10f, 0.12f, 0.85f)), rounding);

        var text = "AE2";
        var textSize = ImGui.CalcTextSize(text);
        drawList.AddText(
            UiFont.Snap(topLeft + (size - textSize) * 0.5f),
            ImGui.GetColorU32(new Vector4(0.95f, 0.35f, 0.55f, 1f)),
            text);
    }

    private static string? ResolveLogoPath(RuntimePathLayout? pathLayout)
    {
        var resources = !string.IsNullOrEmpty(pathLayout?.ResourcesDirectory)
            ? pathLayout.ResourcesDirectory
            : App.ResourcesDirectory;
        if (string.IsNullOrEmpty(resources))
        {
            var baseDir = !string.IsNullOrEmpty(pathLayout?.RuntimeRoot) ? pathLayout.RuntimeRoot : App.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir))
                return null;
            resources = Path.Combine(baseDir, "Resources");
        }

        return Path.Combine(resources, LogoFile);
    }
}
