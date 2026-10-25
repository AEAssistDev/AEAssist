using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 悬停说明。一对一替换 <c>if (IsItemHovered()) SetTooltip(...)</c> 这个组合。
/// </summary>
/// <remarks>
/// <para>
/// 只服务"鼠标落在**上一个画出来的控件**上"这一种形态——所有真实调用点都是这个形态。
/// 空文本不弹：没有说明就该安静，而不是弹一个空框（空框看起来像界面坏了）。
/// </para>
/// <para>
/// **别把它用在"点别处才继续"那种判据上**：`IsItemHovered()` 还有一个用法是"鼠标没落在这块上，
/// 所以这次点击算点到别处了"（真正的外点关闭）。那是另一个语义，收进来会让人误以为悬停说明能当判据用。
/// </para>
/// </remarks>
public static class UiTooltip
{
    /// <summary>上一个控件被悬停时显示说明。<paramref name="text"/> 是显示文本。</summary>
    public static void ForLast(string text)
    {
        if (string.IsNullOrEmpty(text) || !ImGui.IsItemHovered())
            return;

        // SetTooltip 自己就是完整的一次调用（内部 BeginTooltip/EndTooltip 成对），没有配对可漏，
        // 所以这里不需要 ImRaii。
        ImGui.SetTooltip(text);
    }
}
