using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 静态文本，一对一替换 <c>ImGui.Text*</c> 那一族。
/// </summary>
/// <remarks>
/// 参数一律是显示文本，不是 i18n key：本库不引用 Core，调用点先 <c>App.Loc(...)</c> 再传入。
/// 实现用 <c>TextUnformatted</c> 而非 <c>Text</c>：后者按 printf 解析，文案里的 <c>%</c> 会被当成格式符吃掉。
/// </remarks>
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
        // ImGui.TextWrapped 内部就是 PushTextWrapPos(0) + 文本，但它同样吃 % 格式串。
        // 这里用 ImRaii 自己压/弹换行位置（0 = 右边界），排版与 TextWrapped 一致。
        using var wrap = ImRaii.TextWrapPos(0f);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, stripId: false);
    }

    /// <summary>次要/禁用样式的文本。颜色取主题的 <c>ImGuiCol.TextDisabled</c>，不写死灰度。</summary>
    public static void Disabled(string text)
    {
        // 取主题里那个颜色而不是硬编码灰度：界面配色换了，这里跟着换。
        var disabled = ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
        using var color = ImRaii.PushColor(ImGuiCol.Text, disabled);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, enabled: false, stripId: false);
    }

    /// <summary>列表条目：一个圆点 + 一行文本。</summary>
    public static void Bullet(string text)
    {
        // 与 ImGui.BulletText 同样的排版（圆点 + 零间距接文本），只是不吃 % 格式串。
        ImGui.Bullet();
        ImGui.SameLine(0f, 0f);
        ImGui.TextUnformatted(text);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Text, text, valueText: text, stripId: false);
    }
}
