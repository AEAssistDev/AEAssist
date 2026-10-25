using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 静态文本。一对一替换 <c>ImGui.Text*</c> 那一族。
/// </summary>
/// <remarks>
/// <para>
/// **参数一律是显示文本，不是 i18n key**：本库不引用 Core，也不该知道 i18n 的存在——调用点自己
/// <c>App.Loc("...")</c> 之后把结果传进来（并在那行调用后面写出它显示什么，那是项目级约定）。
/// 本库所有带 `label` 的参数都是这个口径，与 <see cref="Controls.ComboSelector"/> / <see cref="Layout.Section"/> 一致。
/// </para>
/// <para>
/// **本类的实现用 `TextUnformatted` 而不是 `Text`**：`ImGui.Text` 走的是 printf 那一套，文案里出现
/// 一个 `%` 就会被当成格式符吃掉（`% 完成` 会画成乱码，严重时直接崩）。文本 id 化的文案里 `%` 并不罕见，
/// 而这个替换是静默的，所以在这里一次性挡掉。换行/缩进/自动换行都照旧。
/// </para>
/// </remarks>
public static class UiText
{
    /// <summary>一行文本。</summary>
    public static void Label(string text) => ImGui.TextUnformatted(text);

    /// <summary>一行自动换行到可用宽度的文本。</summary>
    public static void Wrapped(string text)
    {
        // ImGui.TextWrapped 内部就是 PushTextWrapPos(0) + 文本，但它同样吃 % 格式串。
        // 这里用 ImRaii 自己压/弹换行位置（0 = 右边界），排版与 TextWrapped 一致。
        using var wrap = ImRaii.TextWrapPos(0f);
        ImGui.TextUnformatted(text);
    }

    /// <summary>次要/禁用样式的文本。颜色取主题的 <c>ImGuiCol.TextDisabled</c>，不写死灰度。</summary>
    public static void Disabled(string text)
    {
        // 取主题里那个颜色而不是硬编码灰度：界面配色换了，这里跟着换。
        var disabled = ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
        using var color = ImRaii.PushColor(ImGuiCol.Text, disabled);
        ImGui.TextUnformatted(text);
    }

    /// <summary>列表条目：一个圆点 + 一行文本。</summary>
    public static void Bullet(string text)
    {
        // 与 ImGui.BulletText 同样的排版（圆点 + 零间距接文本），只是不吃 % 格式串。
        ImGui.Bullet();
        ImGui.SameLine(0f, 0f);
        ImGui.TextUnformatted(text);
    }
}
