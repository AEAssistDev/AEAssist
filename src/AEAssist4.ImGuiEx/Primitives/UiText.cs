using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 静态文本封装，底层使用 <c>TextUnformatted</c> 避免文案中的 <c>%</c> 被当作 printf 格式符解析。
/// 参数须由调用点先经 <c>App.Loc(...)</c> 翻译。
/// </summary>
public static class UiText
{
    /// <summary>一行文本。</summary>
    public static void Label(string text)
    {
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, stripId: false);
    }

    /// <summary>一行自动换行到可用宽度的文本。</summary>
    public static void Wrapped(string text)
    {
        // 用 TextWrapPos(0) + TextUnformatted 替代 TextWrapped，避免 % 格式符解析。
        using var wrap = ImRaii.TextWrapPos(0f);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, stripId: false);
    }

    /// <summary>次要/禁用样式的文本。颜色取主题的 <c>ImGuiCol.TextDisabled</c>，不写死灰度。</summary>
    public static void Disabled(string text)
    {
        // 从当前主题读取禁用文本色，随皮肤切换同步变化。
        var disabled = ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
        using var color = ImRaii.PushColor(ImGuiCol.Text, disabled);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, enabled: false, stripId: false);
    }

    /// <summary>列表条目：一个圆点 + 一行文本。</summary>
    public static void Bullet(string text)
    {
        // 与 BulletText 等价，避免 % 格式符解析。
        ImGui.Bullet();
        ImGui.SameLine(0f, 0f);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, stripId: false);
    }
}
