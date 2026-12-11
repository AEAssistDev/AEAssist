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
    /// <summary>绘制按 <c>GlobalScale</c> 缩放逻辑宽高的按钮（0 表示自适应）。</summary>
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

    /// <summary>绘制小号按钮（尺寸跟随 ImGui 样式）。</summary>
    public static bool Small(string label)
    {
        var clicked = ImGui.SmallButton(label);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Button, label);
        return clicked;
    }
}
