using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 带颜色的状态标签，颜色取自 <see cref="UiColors"/> 的语义色。
/// </summary>
public static class StatusBadge
{
    /// <summary>绘制带颜色的文本。</summary>
    public static void Draw(string text, Vector4 color)
    {
        using var c = UiColors.Push(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Badge, text, valueText: text, stripId: false);
    }

    /// <summary>成功状态文本。</summary>
    public static void Success(string text) => Draw(text, UiColors.Success);

    /// <summary>警告状态文本。</summary>
    public static void Warning(string text) => Draw(text, UiColors.Warning);

    /// <summary>错误状态文本。</summary>
    public static void Error(string text) => Draw(text, UiColors.Error);

    /// <summary>信息状态文本。</summary>
    public static void Info(string text) => Draw(text, UiColors.Info);
}
