using System.Globalization;
using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可编辑控件封装（滑杆、拖动框、文本框、RGB 取色），返回本帧数值是否被用户修改。
/// label 同时作为显示文本与 ImGui ID，同名控件须附加 <c>##id</c> 后缀区分。
/// </summary>
public static class UiInput
{
    /// <summary>浮点滑杆。</summary>
    public static bool SliderFloat(string label, ref float value, float min, float max)
        => SliderFloat(label, ref value, min, max, DefaultFloatFormat(min, max));

    /// <summary>纯函数：没指定格式时按取值范围选小数位——范围够大（≥ 20）显示整数，否则两位小数。不再一律三位小数。</summary>
    public static string DefaultFloatFormat(float min, float max) => MathF.Abs(max - min) >= 20f ? "%.0f" : "%.2f";

    /// <summary>纯函数：数值在 [min, max] 中的位置（0..1）；区间为空或数值非法时为 0。</summary>
    public static float Fraction(float value, float min, float max)
        => max > min && float.IsFinite(value) ? Math.Clamp((value - min) / (max - min), 0f, 1f) : 0f;

    // 滑杆的底自己画成"填充式"：从左端到当前值铺一段强调色，边上一道亮线当把手，数值文字浮在上面不被挡住；
    // 填充长度平滑跟随数值，悬停时渐亮。之后让 ImGui 用透明的底和把手画滑杆本体（交互与文字不变）。
    private static uint SliderBackdrop(string label, float fraction)
    {
        var style = ImGui.GetStyle();
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var min = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.CalcItemWidth(), ImGui.GetFrameHeight());
        var max = min + size;
        var id = ImGui.GetID(label);
        var hover = AEAssist4.ImGuiEx.Effects.UiAnim.Peek(id);
        var shown = AEAssist4.ImGuiEx.Effects.UiAnim.Follow(id ^ 0x511DE000u, fraction, 0.04f);
        var drawList = ImGui.GetWindowDrawList();
        var rounding = style.FrameRounding;
        var bg = AEAssist4.ImGuiEx.Safety.UiColors.Mix(
            ImGui.ColorConvertU32ToFloat4(ImGui.GetColorU32(ImGuiCol.FrameBg)),
            ImGui.ColorConvertU32ToFloat4(ImGui.GetColorU32(ImGuiCol.FrameBgHovered)),
            hover);
        drawList.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(bg), rounding);

        // 把手中心的位置与 ImGui 的换算一致：两端各留 2 像素和半个把手宽。
        var grab = style.GrabMinSize;
        var edge = min.X + 2f + grab * 0.5f + shown * MathF.Max(0f, size.X - 4f - grab);
        var accent = AEAssist4.ImGuiEx.Safety.UiColors.Accent();
        using (new ClipRectScope(drawList, min, new Vector2(edge, max.Y), true))
        {
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(accent with { W = 0.26f + 0.12f * hover }), rounding);
        }
        var line = MathF.Max(2f, MathF.Round(2f * scale));
        var inset = MathF.Round(4f * scale);
        drawList.AddRectFilled(new Vector2(edge - line * 0.5f, min.Y + inset), new Vector2(edge + line * 0.5f, max.Y - inset),
            ImGui.GetColorU32(accent with { W = 0.75f + 0.25f * hover }), line * 0.5f);
        return id;
    }


    /// <summary>浮点滑杆（带自定义格式串）。</summary>
    public static bool SliderFloat(string label, ref float value, float min, float max, string format)
    {
        var id = SliderBackdrop(label, Fraction(value, min, max));
        bool changed;
        using (var colors = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero))
        {
            colors.Push(ImGuiCol.FrameBgHovered, Vector4.Zero);
            colors.Push(ImGuiCol.FrameBgActive, Vector4.Zero);
            colors.Push(ImGuiCol.SliderGrab, Vector4.Zero);
            colors.Push(ImGuiCol.SliderGrabActive, Vector4.Zero);
            changed = ImGui.SliderFloat(label, ref value, min, max, format);
        }

        AEAssist4.ImGuiEx.Effects.UiAnim.Toggle(id, ImGui.IsItemHovered() || ImGui.IsItemActive());
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.SliderFloat, label, valueText: value.ToString("G6", CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>整数滑杆。</summary>
    public static bool SliderInt(string label, ref int value, int min, int max)
    {
        var id = SliderBackdrop(label, Fraction(value, min, max));
        bool changed;
        using (var colors = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero))
        {
            colors.Push(ImGuiCol.FrameBgHovered, Vector4.Zero);
            colors.Push(ImGuiCol.FrameBgActive, Vector4.Zero);
            colors.Push(ImGuiCol.SliderGrab, Vector4.Zero);
            colors.Push(ImGuiCol.SliderGrabActive, Vector4.Zero);
            changed = ImGui.SliderInt(label, ref value, min, max);
        }

        AEAssist4.ImGuiEx.Effects.UiAnim.Toggle(id, ImGui.IsItemHovered() || ImGui.IsItemActive());
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.SliderInt, label, valueText: value.ToString(CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>浮点拖动。<paramref name="format"/> 决定显示几位小数（默认与 ImGui 一致的三位）。</summary>
    public static bool DragFloat(string label, ref float value, float speed,
        float min = 0f, float max = 0f, string format = "%.3f")
    {
        var changed = ImGui.DragFloat(label, ref value, speed, min, max, format);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.DragFloat, label, valueText: value.ToString("G6", CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>整数拖动。</summary>
    public static bool DragInt(string label, ref int value, float speed, int min = 0, int max = 0)
    {
        var changed = ImGui.DragInt(label, ref value, speed, min, max);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.DragInt, label, valueText: value.ToString(CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>
    /// 单行文本框。<paramref name="flags"/> 里最常用的是 <c>EnterReturnsTrue</c>（回车即提交）。
    /// </summary>
    public static bool Text(string label, ref string value, int maxLength = 512,
        ImGuiInputTextFlags flags = ImGuiInputTextFlags.None)
    {
        var changed = ImGui.InputText(label, ref value, maxLength, flags);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.TextInput, label, valueText: value);
        return changed;
    }

    /// <summary>三维取色（RGB）。</summary>
    public static bool Color(string label, ref Vector3 value)
    {
        var changed = ImGui.ColorEdit3(label, ref value);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(
                UiWidgetRole.ColorEdit,
                label,
                valueText: string.Create(CultureInfo.InvariantCulture, $"{value.X:F2},{value.Y:F2},{value.Z:F2}"));
        return changed;
    }
}
