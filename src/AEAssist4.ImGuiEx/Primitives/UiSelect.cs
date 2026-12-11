using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可点选行与下拉框封装（必传 <c>selected</c>，防止漏传导致选中不高亮）。
/// </summary>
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

    /// <summary>下拉选择框封装（由 <c>ImRaii.Combo</c> 保证配对 <c>EndCombo</c>）。</summary>
    public static void Combo(string label, string preview, Action drawOptions, ImGuiComboFlags flags = ImGuiComboFlags.None)
    {
        using var combo = ImRaii.Combo(label, preview, flags);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Combo, label, isChecked: (bool)combo, valueText: preview);
        if (combo)
            drawOptions();
    }
}
