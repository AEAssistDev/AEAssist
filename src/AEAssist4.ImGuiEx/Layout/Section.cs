using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 折叠区域的安全封装。等价于 CollapsingHeader + 内容块，
/// 但用 ImRaii 保证 Header 的 TreePop 一定被调用。
/// </summary>
public static class Section
{
    /// <summary>
    /// 绘制一个可折叠区域。
    /// </summary>
    /// <param name="label">区域标题。</param>
    /// <param name="content">展开时绘制的内容。</param>
    /// <returns>true 如果区域当前展开。</returns>
    public static bool Draw(string label, Action content)
    {
        using var header = ImRaii.TreeNode(label, ImGuiTreeNodeFlags.DefaultOpen);
        if (!header) return false;

        content();
        return true;
    }

    /// <summary>
    /// 绘制一个带分隔线的可折叠区域。
    /// </summary>
    public static bool DrawWithSeparator(string label, Action content)
    {
        using var header = ImRaii.TreeNode(label, ImGuiTreeNodeFlags.DefaultOpen);
        if (!header) return false;

        ImGui.Separator();
        content();
        return true;
    }
}
