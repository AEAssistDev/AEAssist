using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可点选的一行与下拉框：下拉里的选项、导航列表条目与 Combo 容器。
/// 一对一替换 <c>ImGui.Selectable</c> 与 <c>ImRaii.Combo</c>。
/// </summary>
/// <remarks>
/// selected 是必填参数：裸 <c>Selectable</c> 的第二个参数可选，漏传就永远不高亮，
/// 界面上只表现为"点了看不出选中了哪个"，不会报错。
/// </remarks>
public static class UiSelect
{
    /// <summary>画一行可点选项；<paramref name="selected"/> 为真时高亮。<paramref name="label"/> 是显示文本。</summary>
    /// <returns>true 表示这一帧点了它。</returns>
    public static bool Selectable(string label, bool selected)
        => SelectableWithRole(label, selected, UiWidgetRole.Selectable);

    /// <summary>以下拉列表等语义角色画一行可点选项。</summary>
    internal static bool SelectableWithRole(string label, bool selected, UiWidgetRole role)
    {
        var clicked = ImGui.Selectable(label, selected);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(role, label, isChecked: selected);
        return clicked;
    }

    /// <summary>
    /// 成对封装下拉选择框，内部通过 <c>ImRaii.Combo</c> 确保 <c>EndCombo</c> 必调，
    /// 并在下拉体之前记录 Combo 按钮本身的几何矩形。
    /// </summary>
    public static void Combo(string label, string preview, Action drawOptions, ImGuiComboFlags flags = ImGuiComboFlags.None)
    {
        using var combo = ImRaii.Combo(label, preview, flags);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Combo, label, isChecked: (bool)combo, valueText: preview);
        if (combo)
            drawOptions();
    }
}
