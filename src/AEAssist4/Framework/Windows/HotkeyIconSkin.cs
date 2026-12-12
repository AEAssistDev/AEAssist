using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.Framework.Windows;

// 浮层与总览热键页共用的一颗"格子"：一个圆角方块，图标铺满（没有图标时是暗底上的两行小字），
// 键位角标贴在右下角并略微伸出格子。边长跟随 OverlayLayout.IconSize。
internal sealed class HotkeyIconSkin
{
    private const string FrameFile = "iconframe.png";
    private const string DisabledFrameFile = "icona_frame_disabled.png";
    private const string ActiveFrameFile = "activeaction.png";
    private static readonly string[] ChargeFiles = ["Charge0.png", "Charge1.png", "Charge2.png", "Charge3.png"];

    // 格子圆角、角标伸出格子的距离与角标内边距（逻辑像素，取自设计稿）。
    internal const float TileRadius = 9f;
    internal const float BadgeOverhangX = 4f;
    internal const float BadgeOverhangY = 6f;
    private const float BadgePadX = 5f;
    private const float BadgePadY = 1f;
    private const float BadgeRadius = 4f;
    private const float LabelInset = 3f;
    private const float LabelLineHeight = 1.2f;
    private const float LabelMinRatio = 0.8f;
    // 标签字号：13 号，用单独烘焙的小字号字体原尺寸绘制（UiFont），不靠缩小正文字体。
    private const float LabelLogicalSize = UiFont.SmallLogicalSize;
    private const int MaxSplitCacheEntries = 256;

    private readonly IMemApiIcon _icons;
    private readonly RuntimePathLayout? _pathLayout;
    private readonly string[] _chargePaths = new string[4];
    private readonly Dictionary<string, (string First, string Second)> _splitCache = new(StringComparer.Ordinal);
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

    // 一个格子的大小：有没有图标、键位多长都是同一个方块，整排才对得齐。
    internal static Vector2 CellSize(float logicalIconSize = OverlayLayoutLimits.DefaultIconSize)
    {
        var side = TileSideFor(logicalIconSize);
        return new Vector2(side, side);
    }

    // 画一个格子并返回是否被点及图标区域（便于调用方零分配叠加状态）。
    internal TileDrawResult Draw(string id, Vector2 cell, ImTextureID? icon, string? label, string badge, bool enabled,
        bool active, bool troubled, Vector4? face = null)
    {
        var buttonId = id.StartsWith("##", StringComparison.Ordinal) ? id : "##" + id;
        var pressed = ImGui.InvisibleButton(buttonId, cell);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var scale = ImGuiHelpers.GlobalScale;
        var rounding = TileRadius * scale;
        var drawList = ImGui.GetWindowDrawList();

        // 悬停、按下都是渐变；点一下整个格子先缩一点再弹回来。
        var itemId = ImGuiP.GetItemID();
        var hoverT = UiAnim.Toggle(itemId, hovered && enabled);
        var pressT = UiAnim.Toggle(itemId ^ 0x2545F491u, held && enabled, 0.06f);
        if (pressed && enabled)
            UiAnim.Kick(itemId);
        var grow = MathF.Round((UiAnim.Bounce(itemId) * 3f - pressT * 1.5f) * scale);
        var drawMin = min - new Vector2(grow, grow);
        var drawMax = max + new Vector2(grow, grow);

        if (icon is { } handle)
        {
            // 禁用的图标压暗并半透明；按住时逐渐压暗作为按下反馈。
            var shade = (uint)Math.Clamp(255f - 55f * pressT, 0f, 255f);
            var tint = !enabled ? 0x99808080u : 0xFF000000u | (shade << 16) | (shade << 8) | shade;
            drawList.AddImageRounded(handle, drawMin, drawMax, Vector2.Zero, Vector2.One, ImGui.GetColorU32(tint), rounding); // 经 GetColorU32 才会跟着面板淡入淡出
        }
        else
        {
            var fill = face ?? UiColors.Mix(UiColors.IslandTile, UiColors.IslandTileHovered, hoverT);
            if (!enabled)
                fill.W *= 0.6f;
            drawList.AddRectFilled(drawMin, drawMax, ImGui.GetColorU32(fill), rounding);
            if (!string.IsNullOrEmpty(label))
                DrawLabel(drawList, min, max, label, enabled, scale);
        }

        if (troubled)
            drawList.AddRect(min, max, ImGui.GetColorU32(UiColors.Warning), rounding, ImDrawFlags.None, 1.5f * scale);
        else if (active)
            drawList.AddRect(min, max, ImGui.GetColorU32(ImGuiCol.ButtonActive), rounding, ImDrawFlags.None, 2f * scale);
        else if (hoverT > 0f)
            drawList.AddRect(drawMin, drawMax, ImGui.GetColorU32(UiColors.IslandGrip with { W = hoverT }), rounding, ImDrawFlags.None, MathF.Max(1f, scale));

        if (badge.Length > 0)
            DrawBadge(drawList, max, badge, enabled, scale);

        if (UiAutomationProbe.Enabled)
        {
            var rawId = id.StartsWith("##", StringComparison.Ordinal) ? id[2..] : id;
            UiAutomationProbe.RecordCustom(
                UiWidgetRole.HotkeyTile,
                $"{label ?? string.Empty}##{rawId}",
                min,
                max,
                ImGuiP.GetItemID(),
                hovered,
                held,
                ImGui.IsItemVisible(),
                enabled,
                isChecked: active,
                valueText: badge);
        }

        return new(pressed, min, max);
    }

    // 没有图标的格子：把标签拆成上下两行小字居中；一行放不下就等比缩小，仍放不下则按格子裁掉。
    private void DrawLabel(ImDrawListPtr drawList, Vector2 min, Vector2 max, string label, bool enabled, float scale)
    {
        if (!_splitCache.TryGetValue(label, out var lines))
        {
            UiFont.SplitTwoLines(label, out var first, out var second);
            lines = (first, second);
            if (_splitCache.Count < MaxSplitCacheEntries)
                _splitCache[label] = lines;
        }

        var size = MathF.Min(ImGui.GetFontSize(), LabelLogicalSize * scale);
        var room = max.X - min.X - LabelInset * 2f * scale;
        var widest = MathF.Max(UiFont.Measure(lines.First, size).X, lines.Second.Length == 0 ? 0f : UiFont.Measure(lines.Second, size).X);
        size = UiFont.FitSize(size, widest, room, size * LabelMinRatio);

        var lineHeight = size * LabelLineHeight;
        var lineCount = lines.Second.Length == 0 ? 1 : 2;
        var top = min.Y + (max.Y - min.Y - lineHeight * lineCount) * 0.5f + (lineHeight - size) * 0.5f;
        var color = ImGui.GetColorU32(enabled ? UiColors.IslandText : UiColors.IslandText with { W = 0.5f });

        drawList.PushClipRect(min, max, true);
        DrawCentered(drawList, min.X, max.X, top, lines.First, size, color);
        if (lineCount == 2)
            DrawCentered(drawList, min.X, max.X, top + lineHeight, lines.Second, size, color);
        drawList.PopClipRect();
    }

    private static void DrawCentered(ImDrawListPtr drawList, float left, float right, float y, string text, float size, uint color)
    {
        var width = UiFont.Measure(text, size).X;
        UiFont.Draw(drawList, new Vector2(MathF.Floor(left + (right - left - width) * 0.5f), MathF.Floor(y)), color, text, size);
    }

    // 键位角标：右下角对齐格子的右下角，再向右、向下各伸出一点，压在格子边缘上。
    private static void DrawBadge(ImDrawListPtr drawList, Vector2 tileMax, string badge, bool enabled, float scale)
    {
        var size = UiFont.TinySize;
        var text = UiFont.Measure(badge, size);
        var badgeMax = new Vector2(MathF.Floor(tileMax.X + BadgeOverhangX * scale), MathF.Floor(tileMax.Y + BadgeOverhangY * scale));
        var badgeMin = new Vector2(
            MathF.Floor(badgeMax.X - text.X - BadgePadX * 2f * scale),
            MathF.Floor(badgeMax.Y - text.Y - BadgePadY * 2f * scale));
        drawList.AddRectFilled(badgeMin, badgeMax, ImGui.GetColorU32(UiColors.IslandSurface), BadgeRadius * scale);
        drawList.AddRect(badgeMin, badgeMax, ImGui.GetColorU32(UiColors.IslandLine), BadgeRadius * scale, ImDrawFlags.None, 1f);
        var ink = enabled ? UiColors.IslandGrip : UiColors.IslandGrip with { W = 0.5f };
        UiFont.Draw(drawList, new Vector2(badgeMin.X + BadgePadX * scale, badgeMin.Y + BadgePadY * scale), ImGui.GetColorU32(ink), badge, size);
    }

    internal ImTextureID? ChargePip(int charges)
    {
        if ((uint)charges >= (uint)_chargePaths.Length)
            return null;
        EnsurePaths();
        return LoadPath(_chargePaths[charges]);
    }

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
