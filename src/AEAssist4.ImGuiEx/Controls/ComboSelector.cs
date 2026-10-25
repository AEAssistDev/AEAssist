using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 通用下拉选择器。内部使用 ImRaii.Combo 保证栈安全。
/// 消除重复的 BeginCombo + Selectable 循环 + EndCombo 模式。
/// </summary>
public static class ComboSelector
{
    /// <summary>
    /// 绘制下拉选择器。
    /// </summary>
    /// <typeparam name="T">选项类型。</typeparam>
    /// <param name="label">控件标签。</param>
    /// <param name="previewValue">当前选中项的显示文本。</param>
    /// <param name="items">可选项列表。</param>
    /// <param name="displayText">获取选项显示文本的函数。</param>
    /// <param name="isSelected">判断选项是否被选中的函数。</param>
    /// <param name="onSelect">用户选择新项时的回调。</param>
    /// <returns>true 如果用户选择了新项。</returns>
    public static bool Draw<T>(
        string label,
        string previewValue,
        IReadOnlyList<T> items,
        Func<T, string> displayText,
        Func<T, bool> isSelected,
        Action<T> onSelect)
    {
        using var combo = ImRaii.Combo(label, previewValue);
        if (!combo) return false;

        foreach (var item in items)
        {
            var selected = isSelected(item);
            if (ImGui.Selectable(displayText(item), selected))
            {
                onSelect(item);
                return true;
            }
            if (selected)
                ImGui.SetItemDefaultFocus();
        }
        return false;
    }

    /// <summary>
    /// 简化版：当前值 + IEquatable 比较。
    /// </summary>
    public static bool Draw<T>(
        string label,
        T currentValue,
        IReadOnlyList<T> items,
        Func<T, string> displayText,
        Action<T> onSelect) where T : IEquatable<T>
    {
        return Draw(label, displayText(currentValue), items, displayText,
            item => item.Equals(currentValue), onSelect);
    }
}
