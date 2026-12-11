using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// Checkbox + 即时回调：值变更时通过 onSave 通知调用方持久化，自身不持有配置引用。
/// </summary>
public static class ConfigCheckbox
{
    /// <summary>
    /// 绘制 Checkbox，值变更时调用 onSave。
    /// </summary>
    /// <param name="label">控件标签。</param>
    /// <param name="currentValue">当前布尔值。</param>
    /// <param name="onSave">值变更时的回调，参数为新值。</param>
    /// <returns>true 如果值发生了变更。</returns>
    public static bool Draw(string label, bool currentValue, Action<bool> onSave)
    {
        var value = currentValue;
        var pressed = ImGui.Checkbox(label, ref value);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Checkbox, label, isChecked: value);
        if (pressed)
        {
            onSave(value);
            return true;
        }
        return false;
    }
}
