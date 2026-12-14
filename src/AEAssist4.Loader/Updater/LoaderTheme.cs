using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.Loader.Updater;

// Loader 独立浮岛主题与轻量绘图辅助：零 AEAssist4.ImGuiEx / Core 依赖，严格走 ImGui + ImRaii。
internal sealed class LoaderTheme
{
    public static readonly Vector4 Surface = new(0x12 / 255f, 0x13 / 255f, 0x16 / 255f, 1f);
    public static readonly Vector4 CardBg = new(0x1F / 255f, 0x21 / 255f, 0x26 / 255f, 1f);
    public static readonly Vector4 SubtleBg = new(0x26 / 255f, 0x29 / 255f, 0x30 / 255f, 1f);
    public static readonly Vector4 TileBg = new(0x2D / 255f, 0x30 / 255f, 0x38 / 255f, 1f);
    public static readonly Vector4 TileHovered = new(0x3B / 255f, 0x3F / 255f, 0x49 / 255f, 1f);
    public static readonly Vector4 TileActive = new(0x24 / 255f, 0x26 / 255f, 0x2C / 255f, 1f);
    public static readonly Vector4 Border = new(0x3A / 255f, 0x3D / 255f, 0x46 / 255f, 1f);
    public static readonly Vector4 Line = new(0x4A / 255f, 0x4E / 255f, 0x59 / 255f, 1f);
    public static readonly Vector4 TextPrimary = new(0xEC / 255f, 0xED / 255f, 0xEE / 255f, 1f);
    public static readonly Vector4 TextMuted = new(0xB4 / 255f, 0xB8 / 255f, 0xC4 / 255f, 1f);
    public static readonly Vector4 Accent = new(0x8B / 255f, 0x9B / 255f, 0xFF / 255f, 1f);
    public static readonly Vector4 AccentButton = new(0x5E / 255f, 0x72 / 255f, 0xE4 / 255f, 1f);
    public static readonly Vector4 AccentButtonHovered = new(0x6E / 255f, 0x82 / 255f, 0xEE / 255f, 1f);
    public static readonly Vector4 AccentButtonActive = new(0x4D / 255f, 0x60 / 255f, 0xD0 / 255f, 1f);
    public static readonly Vector4 Success = new(0x4A / 255f, 0xDE / 255f, 0x80 / 255f, 1f);
    public static readonly Vector4 Warning = new(0xFB / 255f, 0xBF / 255f, 0x24 / 255f, 1f);
    public static readonly Vector4 Error = new(0xF8 / 255f, 0x71 / 255f, 0x71 / 255f, 1f);
    public static readonly Vector4 Info = new(0x7D / 255f, 0xD3 / 255f, 0xFC / 255f, 1f);
    public static readonly Vector4 Neutral = new(0x8C / 255f, 0x90 / 255f, 0x9C / 255f, 1f);
    public static readonly Vector4 ProgressTrack = new(0x24 / 255f, 0x26 / 255f, 0x2C / 255f, 1f);

    private readonly Dictionary<string, float> _cardHeights = new(StringComparer.Ordinal);

    public static float Scale => ImGuiHelpers.GlobalScale;

    public static Scope Push()
    {
        var scale = Scale;
        var line = MathF.Max(1f, scale);

        var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 14f * scale);
        style.Push(ImGuiStyleVar.WindowPadding, new Vector2(16f * scale, 14f * scale));
        style.Push(ImGuiStyleVar.WindowBorderSize, line);
        style.Push(ImGuiStyleVar.WindowTitleAlign, new Vector2(0f, 0.5f));
        style.Push(ImGuiStyleVar.ChildRounding, 12f * scale);
        style.Push(ImGuiStyleVar.ChildBorderSize, line);
        style.Push(ImGuiStyleVar.PopupRounding, 10f * scale);
        style.Push(ImGuiStyleVar.PopupBorderSize, line);
        style.Push(ImGuiStyleVar.FrameRounding, 8f * scale);
        style.Push(ImGuiStyleVar.FramePadding, new Vector2(10f * scale, 5f * scale));
        style.Push(ImGuiStyleVar.FrameBorderSize, 0f);
        style.Push(ImGuiStyleVar.ItemSpacing, new Vector2(8f * scale, 6f * scale));
        style.Push(ImGuiStyleVar.ItemInnerSpacing, new Vector2(6f * scale, 4f * scale));
        style.Push(ImGuiStyleVar.ScrollbarSize, 8f * scale);
        style.Push(ImGuiStyleVar.ScrollbarRounding, 4f * scale);

        var color = ImRaii.PushColor(ImGuiCol.Text, TextPrimary);
        color.Push(ImGuiCol.TextDisabled, TextMuted);
        color.Push(ImGuiCol.WindowBg, Surface);
        color.Push(ImGuiCol.ChildBg, Vector4.Zero);
        color.Push(ImGuiCol.PopupBg, CardBg);
        color.Push(ImGuiCol.Border, Border);
        color.Push(ImGuiCol.BorderShadow, Vector4.Zero);
        color.Push(ImGuiCol.FrameBg, TileBg);
        color.Push(ImGuiCol.FrameBgHovered, TileHovered);
        color.Push(ImGuiCol.FrameBgActive, TileActive);
        color.Push(ImGuiCol.TitleBg, Surface);
        color.Push(ImGuiCol.TitleBgActive, Surface);
        color.Push(ImGuiCol.TitleBgCollapsed, Surface);
        color.Push(ImGuiCol.ScrollbarBg, Vector4.Zero);
        color.Push(ImGuiCol.ScrollbarGrab, Line);
        color.Push(ImGuiCol.ScrollbarGrabHovered, TextMuted);
        color.Push(ImGuiCol.ScrollbarGrabActive, TextPrimary);
        color.Push(ImGuiCol.CheckMark, Accent);
        color.Push(ImGuiCol.Button, TileBg);
        color.Push(ImGuiCol.ButtonHovered, TileHovered);
        color.Push(ImGuiCol.ButtonActive, TileActive);
        color.Push(ImGuiCol.Header, TileBg);
        color.Push(ImGuiCol.HeaderHovered, TileHovered);
        color.Push(ImGuiCol.HeaderActive, TileActive);
        color.Push(ImGuiCol.Separator, Border);
        color.Push(ImGuiCol.PlotHistogram, Accent);
        return new Scope(style, color);
    }

    public void DrawCard(string id, Vector4 borderColor, Vector4 bgColor, Action drawContent, float gapLogical = 10f)
    {
        var scale = Scale;
        var padX = 14f * scale;
        var padY = 12f * scale;
        var rounding = 12f * scale;
        var gap = gapLogical * scale;

        var start = ImGui.GetCursorScreenPos();
        var width = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        var bodyHeight = MathF.Max(_cardHeights.TryGetValue(id, out var cached) ? cached : 0f, ImGui.GetTextLineHeight());

        ImGui.SetCursorScreenPos(new Vector2(start.X + padX, start.Y + padY));
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero))
        using (var child = ImRaii.Child(
            "###LoaderCard/" + id,
            new Vector2(MathF.Max(1f, width - padX * 2f), bodyHeight),
            false,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground))
        {
            if (child)
            {
                using (ImRaii.Group())
                    drawContent();

                _cardHeights[id] = MathF.Max(ImGui.GetItemRectSize().Y, ImGui.GetTextLineHeight());
            }
        }

        var end = new Vector2(start.X + width, start.Y + padY * 2f + bodyHeight);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(bgColor), rounding);
        drawList.AddRect(start, end, ImGui.GetColorU32(borderColor), rounding);

        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y));
        ImGui.Dummy(new Vector2(width, MathF.Max(0f, gap - ImGui.GetStyle().ItemSpacing.Y)));
    }

    public static void DrawStatusPill(string text, Vector4 color)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var scale = Scale;
        var padX = 7f * scale;
        var padY = 2f * scale;
        var textSize = ImGui.CalcTextSize(text);
        var size = new Vector2(textSize.X + padX * 2f, textSize.Y + padY * 2f);
        var min = ImGui.GetCursorScreenPos();
        var max = min + size;
        var rounding = size.Y * 0.5f;

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(color with { W = 0.16f }), rounding);
        drawList.AddRect(min, max, ImGui.GetColorU32(color with { W = 0.50f }), rounding);
        drawList.AddText(new Vector2(min.X + padX, min.Y + padY), ImGui.GetColorU32(color with { W = 1f }), text);

        ImGui.Dummy(size);
    }

    public static void DrawProgressBar(double progress, bool indeterminate, float heightLogical = 8f)
    {
        var scale = Scale;
        var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        var height = MathF.Max(4f, heightLogical * scale);
        var min = ImGui.GetCursorScreenPos();
        var max = new Vector2(min.X + availW, min.Y + height);
        var rounding = height * 0.5f;

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(ProgressTrack), rounding);
        drawList.AddRect(min, max, ImGui.GetColorU32(Border), rounding);

        if (indeterminate)
        {
            var t = (float)((ImGui.GetTime() * 0.85) % 1.0);
            var barW = availW * 0.32f;
            var offset = (availW + barW) * t - barW;
            var fillMinX = Math.Clamp(min.X + offset, min.X, max.X);
            var fillMaxX = Math.Clamp(min.X + offset + barW, min.X, max.X);
            if (fillMaxX - fillMinX > 2f)
                drawList.AddRectFilled(new Vector2(fillMinX, min.Y), new Vector2(fillMaxX, max.Y), ImGui.GetColorU32(Accent), rounding);
        }
        else
        {
            var clamped = Math.Clamp((float)progress, 0f, 1f);
            if (clamped > 0.001f)
            {
                var fillW = MathF.Max(height, availW * clamped);
                var fillMax = new Vector2(MathF.Min(max.X, min.X + fillW), max.Y);
                drawList.AddRectFilled(min, fillMax, ImGui.GetColorU32(Accent), rounding);
            }
        }

        ImGui.Dummy(new Vector2(availW, height));
    }

    public static bool DrawPrimaryButton(string label, Vector2 size = default)
    {
        using var colors = ImRaii.PushColor(ImGuiCol.Button, AccentButton);
        colors.Push(ImGuiCol.ButtonHovered, AccentButtonHovered);
        colors.Push(ImGuiCol.ButtonActive, AccentButtonActive);
        colors.Push(ImGuiCol.Text, new Vector4(1f, 1f, 1f, 1f));
        return ImGui.Button(label, size);
    }

    public static bool DrawSecondaryButton(string label, Vector2 size = default)
    {
        using var border = ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, MathF.Max(1f, Scale));
        using var colors = ImRaii.PushColor(ImGuiCol.Button, TileBg);
        colors.Push(ImGuiCol.ButtonHovered, TileHovered);
        colors.Push(ImGuiCol.ButtonActive, TileActive);
        colors.Push(ImGuiCol.Border, Line);
        return ImGui.Button(label, size);
    }

    public static bool DrawDangerSubtleButton(string label, Vector2 size = default)
    {
        using var border = ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, MathF.Max(1f, Scale));
        using var colors = ImRaii.PushColor(ImGuiCol.Button, TileBg);
        colors.Push(ImGuiCol.ButtonHovered, Error with { W = 0.22f });
        colors.Push(ImGuiCol.ButtonActive, Error with { W = 0.32f });
        colors.Push(ImGuiCol.Text, Error);
        colors.Push(ImGuiCol.Border, Error with { W = 0.45f });
        return ImGui.Button(label, size);
    }

    public static void DrawMutedText(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, TextMuted);
        ImGui.TextUnformatted(text);
    }

    public static void DrawMutedWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, TextMuted);
        ImGui.TextWrapped(text);
    }

    // 主题样式/配色栈作用域。
    public struct Scope : IDisposable
    {
        private IDisposable? _style;
        private IDisposable? _color;

        internal Scope(IDisposable style, IDisposable color)
        {
            _style = style;
            _color = color;
        }

        public void Dispose()
        {
            _color?.Dispose();
            _color = null;
            _style?.Dispose();
            _style = null;
        }
    }
}

// ImGui.Begin/End 必须成对；Loader 不能引用 AEAssist4.ImGuiEx，因此由该作用域统一配对并豁免 AEAS0009。
internal readonly ref struct UpdateWindowScope
{
    private readonly bool _visible;

    private UpdateWindowScope(bool visible) => _visible = visible;

    public bool Visible => _visible;

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.Begin/End pair.")]
    public static UpdateWindowScope Begin(string name, ImGuiWindowFlags flags) => new(ImGui.Begin(name, flags));

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.Begin/End pair.")]
    public void Dispose() => ImGui.End();
}

// ImGui.BeginDisabled/EndDisabled 成对作用域（ImRaii 未提供带参 Disabled 时用于保护禁用块）。
internal readonly ref struct LoaderDisabledScope
{
    private readonly bool _active;

    private LoaderDisabledScope(bool active) => _active = active;

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.BeginDisabled/EndDisabled pair.")]
    public static LoaderDisabledScope Begin(bool disabled)
    {
        if (disabled)
            ImGui.BeginDisabled(true);
        return new LoaderDisabledScope(disabled);
    }

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.BeginDisabled/EndDisabled pair.")]
    public void Dispose()
    {
        if (_active)
            ImGui.EndDisabled();
    }
}
