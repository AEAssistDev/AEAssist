using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可编辑控件：滑杆、拖动、文本框、取色。一对一替换
/// <c>SliderFloat</c> / <c>SliderInt</c> / <c>DragFloat</c> / <c>DragInt</c> /
/// <c>InputText</c> / <c>ColorEdit3</c>，<b>返回值都是"用户改变了值"</b>。
/// </summary>
/// <remarks>
/// <para>
/// <paramref name="label"/> 是显示文本（不是 i18n key），并且**同时是这个控件的 ImGui ID**：
/// 同一个窗口里两个同名控件会撞 ID，让它们互相串值。要么给不同的标签，要么用 ImGui 的
/// <c>"显示文本##固定id"</c> 写法（`##` 之后那段只算 ID、不显示）——本类的调用点遵循同一个约定。
/// </para>
/// <para>
/// **参数顺序照 ImGui 原样**（label → ref 值 → 速度/范围 → 格式串），这样"从裸调用换过来"是纯机械的，
/// 不需要重新想每个数是什么。范围/格式串都有默认值，与 ImGui 自己的默认值相同（`0,0` 表示不夹逼）。
/// </para>
/// </remarks>
public static class UiInput
{
    /// <summary>浮点滑杆。</summary>
    public static bool SliderFloat(string label, ref float value, float min, float max)
        => ImGui.SliderFloat(label, ref value, min, max);

    /// <summary>整数滑杆。</summary>
    public static bool SliderInt(string label, ref int value, int min, int max)
        => ImGui.SliderInt(label, ref value, min, max);

    /// <summary>浮点拖动。<paramref name="format"/> 决定显示几位小数（默认与 ImGui 一致的三位）。</summary>
    public static bool DragFloat(string label, ref float value, float speed,
        float min = 0f, float max = 0f, string format = "%.3f")
        => ImGui.DragFloat(label, ref value, speed, min, max, format);

    /// <summary>整数拖动。</summary>
    public static bool DragInt(string label, ref int value, float speed, int min = 0, int max = 0)
        => ImGui.DragInt(label, ref value, speed, min, max);

    /// <summary>
    /// 单行文本框。<paramref name="flags"/> 里最常用的是 <c>EnterReturnsTrue</c>（回车即提交）。
    /// </summary>
    public static bool Text(string label, ref string value, int maxLength = 512,
        ImGuiInputTextFlags flags = ImGuiInputTextFlags.None)
        => ImGui.InputText(label, ref value, maxLength, flags);

    /// <summary>三维取色（RGB）。</summary>
    public static bool Color(string label, ref Vector3 value)
        => ImGui.ColorEdit3(label, ref value);
}
