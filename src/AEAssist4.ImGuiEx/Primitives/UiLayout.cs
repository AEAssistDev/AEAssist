using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 排版积木：一行并排、竖直留白、分隔线、子窗口、只影响下一个控件的宽度。
/// 一对一替换 <c>SameLine</c> / <c>Spacing</c> / <c>Separator</c> / <c>BeginChild</c> / <c>SetNextItemWidth</c>。
/// </summary>
/// <remarks>
/// <see cref="Child"/> 内部走 <c>ImRaii.Child</c>：裸 <c>BeginChild</c> 漏一个 <c>EndChild</c>
/// 会让后面的 ImGui 调用全部错位，调用点拿不到裸的 Begin/End。
/// </remarks>
public static class UiLayout
{
    /// <summary>一行两个控件并排。</summary>
    public static void Row(Action first, Action second)
    {
        first();
        ImGui.SameLine();
        second();
    }

    /// <summary>
    /// 把内容画在刚画完的那一项的同一行，用于"第二项按条件出现"的排版
    /// （如按钮后跟一句状态文字）；这种形状无法用 <see cref="Row(Action, Action)"/> 表达。
    /// </summary>
    public static void SameLine(Action content)
    {
        ImGui.SameLine();
        content();
    }

    /// <summary>竖直留白（一个空行）。</summary>
    public static void Spacer() => ImGui.Spacing();

    /// <summary>横向分隔线。</summary>
    public static void Divider() => ImGui.Separator();

    /// <summary>
    /// 占一块给定尺寸的空间，什么都不画。用于补齐行宽：不补时内容宽度变化会让容器
    /// （尤其浮层窗格）跟着缩，最后一行少一格时整块抖动。
    /// </summary>
    public static void Placeholder(Vector2 size) => ImGui.Dummy(size);

    /// <summary>
    /// 固定尺寸的子窗口（带边框）。尺寸是 ImGui 单位，<c>0</c> 表示"该方向用剩余空间"。
    /// 内容回调只在子窗口真的被展开时执行——与 <c>ImRaii.Child</c> 的返回值同义。
    /// </summary>
    public static void Child(string id, Vector2 size, Action content)
    {
        using var child = ImRaii.Child(id, size, true);
        if (child)
            content();
    }

    /// <summary>
    /// 只影响紧接着下一个控件的宽度。<paramref name="logicalWidth"/> 是逻辑像素，内部乘 <c>GlobalScale</c>；
    /// 这一层替调用点做 DPI 换算。
    /// </summary>
    public static void Width(float logicalWidth, Action control)
    {
        ImGui.SetNextItemWidth(logicalWidth * ImGuiHelpers.GlobalScale);
        control();
    }
}
