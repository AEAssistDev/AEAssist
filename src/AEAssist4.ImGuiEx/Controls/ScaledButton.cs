using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// DPI 安全的 Button 封装。自动将逻辑像素乘以 GlobalScale。
/// </summary>
public static class ScaledButton
{
    /// <summary>
    /// 绘制按钮，尺寸自动缩放。
    /// </summary>
    /// <param name="label">按钮文本。</param>
    /// <param name="widthLogical">逻辑宽度（像素）。0 表示自适应。</param>
    /// <param name="heightLogical">逻辑高度（像素）。0 表示自适应。</param>
    /// <returns>true 如果按钮被点击。</returns>
    public static bool Draw(string label, float widthLogical = 0, float heightLogical = 0)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(
            widthLogical > 0 ? widthLogical * scale : 0,
            heightLogical > 0 ? heightLogical * scale : 0);
        var clicked = ImGui.Button(label, size);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Button, label);
        return clicked;
    }

    /// <summary>
    /// 小号按钮（列表行里的"上移/下移/移除"那种）。尺寸由 ImGui 的样式决定，没有可缩放的尺寸参数。
    /// </summary>
    /// <param name="label">按钮文本。</param>
    /// <returns>true 如果按钮被点击。</returns>
    public static bool Small(string label)
    {
        var clicked = ImGui.SmallButton(label);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Button, label);
        return clicked;
    }
}
