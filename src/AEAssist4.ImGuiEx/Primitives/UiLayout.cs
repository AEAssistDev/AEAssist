using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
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
    /// 折叠树节点成对封装，内部通过 <c>ImRaii.TreeNode</c> 保证 <c>TreePop</c> 必调，
    /// 并在展开内容前记录折叠头本身的几何矩形。
    /// </summary>
    public static void TreeNode(string label, Action drawContent, ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.None)
    {
        using var node = ImRaii.TreeNode(label, flags);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.TreeNode, label, isChecked: (bool)node);
        if (node)
            drawContent();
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

    /// <summary>
    /// 控件宽度作用域，一对一替换 <c>ImGui.PushItemWidth</c> / <c>ImGui.PopItemWidth</c>。
    /// <paramref name="logicalWidth"/> 为逻辑像素，内部乘 <c>GlobalScale</c>；用 <c>readonly struct</c> + <c>using</c> 避免每帧闭包分配。
    /// </summary>
    public static ItemWidthScope WithItemWidth(float logicalWidth)
    {
        ImGui.PushItemWidth(logicalWidth * ImGuiHelpers.GlobalScale);
        return new ItemWidthScope(active: true);
    }

    /// <summary>
    /// 禁用态作用域，一对一替换 <c>ImGui.BeginDisabled</c> / <c>ImGui.EndDisabled</c>。
    /// <paramref name="disabled"/> 为 <c>false</c> 时不压栈，退出也不弹栈；用 <c>readonly struct</c> + <c>using</c> 避免每帧闭包分配。
    /// </summary>
    public static DisabledScope Disabled(bool disabled = true)
    {
        if (disabled)
            ImGui.BeginDisabled(true);
        return new DisabledScope(disabled);
    }

    /// <summary>
    /// 缩进作用域，一对一替换 <c>ImGui.Indent</c> / <c>ImGui.Unindent</c>。
    /// 用 <c>readonly struct</c> + <c>using</c> 避免每帧闭包分配，且保证早退/异常时缩进栈一定恢复。
    /// </summary>
    public static IndentScope Indent(float width = 0f)
    {
        ImGui.Indent(width);
        return new IndentScope(width);
    }

    /// <summary>
    /// 临时覆盖项间距的作用域，一对一替换 <c>ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, ...)</c> / <c>PopStyleVar</c>。
    /// </summary>
    public static StyleVarScope WithItemSpacing(Vector2 spacing)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, spacing);
        return new StyleVarScope(active: true);
    }

    /// <summary><see cref="WithItemSpacing"/> 返回的样式作用域。</summary>
    public readonly struct StyleVarScope : IDisposable
    {
        private readonly bool _active;

        internal StyleVarScope(bool active) => _active = active;

        /// <summary>弹出当前样式变量。</summary>
        public void Dispose()
        {
            if (_active)
                ImGui.PopStyleVar();
        }
    }

    /// <summary><see cref="WithItemWidth"/> 返回的控件宽度作用域。</summary>
    public readonly struct ItemWidthScope : IDisposable
    {
        private readonly bool _active;

        internal ItemWidthScope(bool active) => _active = active;

        /// <summary>弹出当前控件宽度。</summary>
        public void Dispose()
        {
            if (_active)
                ImGui.PopItemWidth();
        }
    }

    /// <summary><see cref="Disabled"/> 返回的禁用态作用域。</summary>
    public readonly struct DisabledScope : IDisposable
    {
        private readonly bool _active;

        internal DisabledScope(bool active) => _active = active;

        /// <summary>退出禁用态作用域。</summary>
        public void Dispose()
        {
            if (_active)
                ImGui.EndDisabled();
        }
    }

    /// <summary><see cref="Indent"/> 返回的缩进作用域。</summary>
    public readonly struct IndentScope : IDisposable
    {
        private readonly float _width;

        internal IndentScope(float width) => _width = width;

        /// <summary>恢复缩进。</summary>
        public void Dispose() => ImGui.Unindent(_width);
    }
}
