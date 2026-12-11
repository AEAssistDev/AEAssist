using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 无圆点胶囊开关控件：纯色圆角胶囊底 + 居中简洁标签，无内部滑块圆点。
/// 开启态使用主题强调色底 + 高对比度纯白文字；关闭态使用深板岩灰底 + 细描边 + 弱化文字。
/// </summary>
public static class PillToggle
{
    private const float EstimatedAsciiCharWidth = 7.5f;
    private const float EstimatedWideCharWidth = 14f;

    /// <summary>计算胶囊圆角半径（高度的一半）。</summary>
    public static float ComputeRounding(float height) => MathF.Max(1f, height) * 0.5f;

    /// <summary>
    /// 纯函数计算胶囊尺寸：保证宽度不小于高度且左右留足内边距。
    /// 可在无 ImGui 上下文的单元测试中直接调用。
    /// </summary>
    public static Vector2 ComputePillSize(float textWidth, float height, float horizontalPadding)
    {
        var clampedHeight = MathF.Max(1f, height);
        var clampedWidth = MathF.Max(0f, textWidth);
        var clampedPad = MathF.Max(0f, horizontalPadding);
        var width = MathF.Max(clampedHeight, clampedWidth + clampedPad * 2f);
        return new Vector2(width, clampedHeight);
    }

    /// <summary>
    /// 纯函数计算胶囊尺寸（重载，接收文本二维尺寸）。
    /// </summary>
    public static Vector2 ComputePillSize(Vector2 textSize, float height, float horizontalPadding)
        => ComputePillSize(textSize.X, height, horizontalPadding);

    /// <summary>
    /// 无 ImGui 上下文的纯逻辑尺寸估算，用于无头单元测试验证测量与留边规则。
    /// 真实绘制路径请使用 <see cref="MeasureScreen"/> 以获取当前字体的精确像素宽度。
    /// </summary>
    public static Vector2 Measure(string label, float height, float horizontalPadding)
    {
        var visible = VisibleSpan(label);
        var estimatedWidth = 0f;
        for (var i = 0; i < visible.Length; i++)
            estimatedWidth += visible[i] > 0x7F ? EstimatedWideCharWidth : EstimatedAsciiCharWidth;
        return ComputePillSize(estimatedWidth, height, horizontalPadding);
    }

    /// <summary>
    /// 在有效 ImGui 上下文中按当前字体与 DPI 缩放测量胶囊的屏幕像素尺寸。
    /// </summary>
    public static Vector2 MeasureScreen(string label, float logicalHeight, float logicalHorizontalPadding)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var textWidth = ImGui.CalcTextSize(StripDisplayText(label)).X;
        return ComputePillSize(textWidth, logicalHeight * scale, logicalHorizontalPadding * scale);
    }

    /// <summary>
    /// 绘制无圆点胶囊开关；绘制路径零堆分配。返回本帧是否被点击。
    /// </summary>
    public static bool Draw(string id, string label, bool isOn, Vector4 accentColor, Vector2 size, bool enabled = true)
        => DrawWithRole(id, label, isOn, accentColor, size, UiWidgetRole.PillToggle, enabled);

    /// <summary>以指定语义角色绘制胶囊控件（供胶囊开关与三态控制栏复用）。</summary>
    internal static bool DrawWithRole(string id, string label, bool isOn, Vector4 accentColor, Vector2 size, UiWidgetRole role, bool enabled = true)
    {
        var clampedSize = new Vector2(MathF.Max(1f, size.X), MathF.Max(1f, size.Y));
        using var disabled = UiLayout.Disabled(!enabled);

        var pressed = ImGui.InvisibleButton(id, clampedSize) && enabled;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var hovered = enabled && ImGui.IsItemHovered();
        var active = enabled && ImGui.IsItemActive();

        var rounding = ComputeRounding(clampedSize.Y);
        var drawList = ImGui.GetWindowDrawList();

        Vector4 bg;
        Vector4 border;
        Vector4 textColor;
        if (isOn)
        {
            var baseAlpha = Math.Clamp(accentColor.W <= 0f ? 1f : accentColor.W, 0.85f, 1f);
            var factor = !enabled ? 0.52f : active ? 0.86f : hovered ? 1.15f : 1.0f;
            bg = UiColors.ScaleRgb(accentColor, factor, enabled ? baseAlpha : 0.60f);
            border = UiColors.ScaleRgb(accentColor, hovered ? 1.28f : 1.15f, enabled ? 0.72f : 0.35f);
            textColor = enabled ? UiColors.TextOnAccent : UiColors.TextOnAccent with { W = 0.58f };
        }
        else
        {
            bg = !enabled
                ? UiColors.MutedPillBg with { W = 0.55f }
                : active
                    ? UiColors.MutedPillActive
                    : hovered
                        ? UiColors.MutedPillHovered
                        : UiColors.MutedPillBg;
            border = enabled
                ? (hovered ? UiColors.MutedPillBorder with { W = 0.95f } : UiColors.MutedPillBorder)
                : UiColors.MutedPillBorder with { W = 0.40f };
            textColor = enabled ? UiColors.MutedPillText : UiColors.MutedPillText with { W = 0.52f };
        }

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(bg), rounding);
        drawList.AddRect(min, max, ImGui.GetColorU32(border), rounding, ImDrawFlags.None, 1f);

        var textSize = ImGui.CalcTextSize(label);
        var textPos = new Vector2(
            min.X + MathF.Max(2f, (clampedSize.X - textSize.X) * 0.5f),
            min.Y + (clampedSize.Y - textSize.Y) * 0.5f);

        drawList.PushClipRect(min + new Vector2(2f, 0f), max - new Vector2(2f, 0f), true);
        drawList.AddText(textPos, ImGui.GetColorU32(textColor), label);
        drawList.PopClipRect();

        if (UiAutomationProbe.Enabled)
        {
            var raw = id.StartsWith("##", StringComparison.Ordinal) ? $"{label}{id}" : $"{label}##{id}";
            UiAutomationProbe.RecordCustom(
                role,
                raw,
                min,
                max,
                ImGuiP.GetItemID(),
                hovered,
                active,
                ImGui.IsItemVisible(),
                enabled,
                isChecked: isOn);
        }

        return pressed;
    }

    private static ReadOnlySpan<char> VisibleSpan(string? label)
    {
        if (string.IsNullOrEmpty(label))
            return ReadOnlySpan<char>.Empty;
        var sep = label.IndexOf("##", StringComparison.Ordinal);
        return sep >= 0 ? label.AsSpan(0, sep) : label.AsSpan();
    }

    private static string StripDisplayText(string label)
    {
        if (string.IsNullOrEmpty(label))
            return string.Empty;
        var sep = label.IndexOf("##", StringComparison.Ordinal);
        return sep >= 0 ? label[..sep] : label;
    }
}
