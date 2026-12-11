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
        => SliderFloat(label, ref value, min, max, "%.3f");

    /// <summary>浮点滑杆（带自定义格式串）。</summary>
    public static bool SliderFloat(string label, ref float value, float min, float max, string format)
    {
        var changed = ImGui.SliderFloat(label, ref value, min, max, format);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.SliderFloat, label, valueText: value.ToString("G6", CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>整数滑杆。</summary>
    public static bool SliderInt(string label, ref int value, int min, int max)
    {
        var changed = ImGui.SliderInt(label, ref value, min, max);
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
