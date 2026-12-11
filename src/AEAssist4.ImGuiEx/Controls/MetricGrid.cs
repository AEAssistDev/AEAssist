using System.Globalization;
using System.Numerics;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 独立状态/调试面板复用的网格与行原语：键值指标行、进度条行、决策轨迹行。
/// </summary>
public static class MetricGrid
{
    /// <summary>将进度比例安全钳制到 <c>[0, 1]</c>。</summary>
    public static float ClampFraction(float fraction)
        => float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;

    /// <summary>将比例格式化为整数百分比文本（如 <c>75%</c>）。</summary>
    public static string FormatPercent(float fraction)
        => $"{MathF.Round(ClampFraction(fraction) * 100f).ToString("0", CultureInfo.InvariantCulture)}%";

    /// <summary>绘制一行键值对指标。</summary>
    public static void MetricRow(string label, string value, Vector4? valueColor = null)
    {
        UiText.Disabled(label);
        ImGui.SameLine();
        if (valueColor is { } color)
        {
            using var push = UiColors.Push(ImGuiCol.Text, color);
            UiText.Label(value);
        }
        else
        {
            UiText.Label(value);
        }
    }

    /// <summary>绘制一行键值对指标，按 <paramref name="highlight"/> 决定是否高亮。</summary>
    public static void MetricRow(string label, string value, bool highlight)
        => MetricRow(label, value, highlight ? UiColors.Highlight : null);

    /// <summary>绘制带百分比/说明文本的横向进度条行。</summary>
    public static void ProgressRow(
        string label,
        float fraction,
        string? overlayText = null,
        float barLogicalWidth = 160f,
        Vector4? fillColor = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var clamped = ClampFraction(fraction);
        var text = overlayText ?? FormatPercent(clamped);
        var width = barLogicalWidth > 0f
            ? barLogicalWidth * scale
            : MathF.Max(80f * scale, ImGui.GetContentRegionAvail().X);
        var height = MathF.Max(14f * scale, ImGui.GetTextLineHeight() + 4f * scale);

        UiText.Disabled(label);
        ImGui.SameLine();

        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, height);
        var rounding = height * 0.25f;
        var drawList = ImGui.GetWindowDrawList();

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(UiColors.ProgressTrack), rounding);
        if (clamped > 0f)
        {
            var fillMax = new Vector2(min.X + width * clamped, max.Y);
            drawList.AddRectFilled(min, fillMax, ImGui.GetColorU32(fillColor ?? UiColors.Info), rounding);
        }
        drawList.AddRect(min, max, ImGui.GetColorU32(UiColors.ProgressBorder), rounding);

        var textSize = ImGui.CalcTextSize(text);
        var textPos = new Vector2(
            min.X + (width - textSize.X) * 0.5f,
            min.Y + (height - textSize.Y) * 0.5f);
        drawList.AddText(textPos, ImGui.GetColorU32(UiColors.TextPrimary), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>绘制一条紧凑的决策轨迹行（时间 + 车道 + 规则 + 动作）。</summary>
    public static void TraceRow(string timestamp, string lane, string ruleId, string actionText, Vector4? laneColor = null)
    {
        UiText.Disabled(timestamp);
        ImGui.SameLine();
        using (UiColors.Push(ImGuiCol.Text, laneColor ?? UiColors.Info))
            UiText.Label(lane);
        ImGui.SameLine();
        UiText.Label(ruleId);
        if (!string.IsNullOrEmpty(actionText))
        {
            ImGui.SameLine();
            UiText.Disabled(actionText);
        }
    }
}
