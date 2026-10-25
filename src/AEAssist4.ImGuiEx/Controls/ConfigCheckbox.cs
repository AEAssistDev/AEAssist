using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// Checkbox + 即时回调。不持有配置引用，通过 onSave 回调通知调用方持久化。
/// 消除重复的 "读值 - Checkbox - 写回 - Save" 模式。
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
        if (ImGui.Checkbox(label, ref value))
        {
            onSave(value);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 带 tooltip 的版本。
    /// </summary>
    public static bool Draw(string label, bool currentValue, Action<bool> onSave, string tooltip)
    {
        var changed = Draw(label, currentValue, onSave);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
        return changed;
    }
}
