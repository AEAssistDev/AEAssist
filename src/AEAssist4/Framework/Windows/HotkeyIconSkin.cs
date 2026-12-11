using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.Framework.Windows;

// 浮层与总览热键页共用的一颗"格子"：图标（或文字）+ 底部角标 + 边框，支持动态逻辑边长（OverlayLayout.IconSize）。
internal sealed class HotkeyIconSkin
{
    private const string FrameFile = "iconframe.png";
    private const string DisabledFrameFile = "icona_frame_disabled.png";
    private const string ActiveFrameFile = "activeaction.png";
    private static readonly string[] ChargeFiles = ["Charge0.png", "Charge1.png", "Charge2.png", "Charge3.png"];

    private static readonly Vector4 InactiveFace = new(0.22f, 0.22f, 0.22f, 1f);
    private static readonly Vector4 InactiveHovered = new(0.26f, 0.26f, 0.26f, 1f);
    private static readonly Vector4 InactivePressed = new(0.30f, 0.30f, 0.30f, 1f);

    private readonly IMemApiIcon _icons;
    private readonly RuntimePathLayout? _pathLayout;
    private readonly string[] _chargePaths = new string[4];
    private string? _cachedResourcesDir;
    private string? _cachedBaseDir;
    private string _framePath = string.Empty;
    private string _disabledFramePath = string.Empty;
    private string _activeFramePath = string.Empty;

    public HotkeyIconSkin(IMemApiIcon icons, RuntimePathLayout? pathLayout = null)
    {
        _icons = icons;
        _pathLayout = pathLayout;
        EnsurePaths();
    }

    // 格子绘制返回结果：供调用方在不分配闭包的情况下直接叠加冷却与充能。
    internal readonly record struct TileDrawResult(bool Pressed, Vector2 IconMin, Vector2 IconMax);

    // 默认图标本体的边长（屏幕像素）。
    internal static float TileSide => TileSideFor(OverlayLayoutLimits.DefaultIconSize);

    // 按指定逻辑边长计算当前 DPI 下的图标边长（屏幕像素）。
    internal static float TileSideFor(float logicalIconSize)
        => Math.Clamp(logicalIconSize, OverlayLayoutLimits.MinIconSize, OverlayLayoutLimits.MaxIconSize) * ImGuiHelpers.GlobalScale;

    // 一个格子要多大多高。`label` 非空 = 还要画文字，空 = 只有图标与角标。
    internal static Vector2 CellSize(string? label, string badge, float logicalIconSize = OverlayLayoutLimits.DefaultIconSize)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var tileSide = TileSideFor(logicalIconSize);
        var strip = BadgeStrip(badge);
        var badgeWidth = badge.Length == 0 ? 0f : KeyCap.Size(badge).X + 2f * scale;

        if (string.IsNullOrEmpty(label))
            return new Vector2(MathF.Max(tileSide, badgeWidth), tileSide + strip);

        var padding = ImGui.GetStyle().FramePadding;
        var text = ImGui.CalcTextSize(label);
        return new Vector2(
            MathF.Max(text.X + padding.X * 2f, badgeWidth),
            text.Y + padding.Y * 2f + strip);
    }

    // 图标本体的屏幕矩形。浮层要靠它在图标内叠冷却秒数与充能层数。
    internal static (Vector2 Min, Vector2 Max) IconRect(Vector2 cellMin, Vector2 cell, float logicalIconSize = OverlayLayoutLimits.DefaultIconSize)
    {
        var tileSide = TileSideFor(logicalIconSize);
        var min = new Vector2(cellMin.X + (cell.X - tileSide) * 0.5f, cellMin.Y);
        return (min, new Vector2(min.X + tileSide, min.Y + tileSide));
    }

    // 画一个格子并返回是否被点及图标区域（便于调用方零分配叠加状态）。
    internal TileDrawResult Draw(string id, Vector2 cell, ImTextureID? icon, string? label, string badge, bool enabled,
        bool active, bool troubled, Vector4? face = null,
        float logicalIconSize = OverlayLayoutLimits.DefaultIconSize)
    {
        var tint = enabled ? face : null;
        var painted = tint is not null || !enabled;
        using var colors = UiColors
            .Push(ImGuiCol.Button, tint ?? InactiveFace, painted)
            .Push(ImGuiCol.ButtonHovered, tint is { } hovered ? hovered * 1.15f : InactiveHovered, painted)
            .Push(ImGuiCol.ButtonActive, tint is { } pressedFace ? pressedFace * 0.9f : InactivePressed, painted);

        var buttonId = id.StartsWith("##", StringComparison.Ordinal) ? id : "##" + id;
        var pressed = ImGui.Button(buttonId, cell);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var scale = ImGuiHelpers.GlobalScale;
        var tileSide = TileSideFor(logicalIconSize);
        var drawList = ImGui.GetWindowDrawList();
        var strip = BadgeStrip(badge);

        var iconMin = min;
        var iconMax = max;
        if (icon is { } handle)
        {
            (iconMin, iconMax) = IconRect(min, cell, logicalIconSize);
            var inset = tileSide * 0.1f;
            drawList.AddImage(handle, iconMin + new Vector2(inset, inset), iconMax - new Vector2(inset, inset),
                Vector2.Zero, Vector2.One, 0xFFFFFFFFu);

            var frame = Frame(enabled, active);
            if (frame is { } frameHandle)
                drawList.AddImage(frameHandle, iconMin, iconMax);
        }
        else if (!string.IsNullOrEmpty(label))
        {
            var text = ImGui.CalcTextSize(label);
            var region = cell.Y - strip;
            drawList.AddText(new Vector2(min.X + (cell.X - text.X) * 0.5f, min.Y + (region - text.Y) * 0.5f),
                ImGui.GetColorU32(ImGuiCol.Text), label);
        }

        if (badge.Length > 0)
        {
            var room = cell.X - 2f * scale;
            var cap = KeyCap.Size(badge, room);
            var capMin = new Vector2(min.X + (cell.X - cap.X) * 0.5f, max.Y - cap.Y - scale);
            drawList.AddRectFilled(new Vector2(min.X, capMin.Y - scale), max, 0xC0000000u);
            KeyCap.Paint(capMin, badge, KeyCap.Ink, room);
        }

        if (troubled)
            drawList.AddRect(min, max, ImGui.GetColorU32(UiColors.Warning), ImGui.GetStyle().FrameRounding,
                ImDrawFlags.None, 1.5f * scale);
        else if (ImGui.IsItemHovered() && icon is not null)
            drawList.AddRect(min, max, ImGui.GetColorU32(ImGuiCol.ButtonHovered), ImGui.GetStyle().FrameRounding);

        if (UiAutomationProbe.Enabled)
        {
            var rawId = id.StartsWith("##", StringComparison.Ordinal) ? id[2..] : id;
            UiAutomationProbe.RecordCustom(
                UiWidgetRole.HotkeyTile,
                $"{label ?? string.Empty}##{rawId}",
                min,
                max,
                ImGuiP.GetItemID(),
                ImGui.IsItemHovered(),
                ImGui.IsItemActive(),
                ImGui.IsItemVisible(),
                enabled,
                isChecked: active,
                valueText: badge);
        }

        return new(pressed, iconMin, iconMax);
    }

    internal ImTextureID? ChargePip(int charges)
    {
        if ((uint)charges >= (uint)_chargePaths.Length)
            return null;
        EnsurePaths();
        return LoadPath(_chargePaths[charges]);
    }

    private static float BadgeStrip(string badge)
        => badge.Length == 0 ? 0f : KeyCap.Size(badge).Y + ImGuiHelpers.GlobalScale;

    internal ImTextureID? Frame(bool enabled, bool active)
    {
        EnsurePaths();
        return LoadPath(active ? _activeFramePath : enabled ? _framePath : _disabledFramePath);
    }

    private void EnsurePaths()
    {
        var currentResources = !string.IsNullOrEmpty(_pathLayout?.ResourcesDirectory)
            ? _pathLayout.ResourcesDirectory
            : App.ResourcesDirectory;
        var currentBase = !string.IsNullOrEmpty(_pathLayout?.RuntimeRoot)
            ? _pathLayout.RuntimeRoot
            : App.BaseDirectory;
        if (string.Equals(_cachedResourcesDir, currentResources, StringComparison.Ordinal)
            && string.Equals(_cachedBaseDir, currentBase, StringComparison.Ordinal))
            return;

        _cachedResourcesDir = currentResources;
        _cachedBaseDir = currentBase;
        var resourcesDir = string.IsNullOrEmpty(currentResources)
            ? Path.Combine(currentBase, "Resources")
            : currentResources;
        var iconDir = Path.Combine(resourcesDir, "Spells", "Icon");
        _framePath = Path.Combine(iconDir, FrameFile);
        _disabledFramePath = Path.Combine(iconDir, DisabledFrameFile);
        _activeFramePath = Path.Combine(iconDir, ActiveFrameFile);
        for (var i = 0; i < ChargeFiles.Length; i++)
            _chargePaths[i] = Path.Combine(iconDir, ChargeFiles[i]);
    }

    private ImTextureID? LoadPath(string path)
        => _icons.TryGetTexture(path, out var texture) && texture is not null ? texture.Handle : null;
}
