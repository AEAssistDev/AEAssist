using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可点选的一行：下拉里的一个选项、导航列表里的一个条目。
/// 一对一替换 <c>ImGui.Selectable</c>。
/// </summary>
/// <remarks>
/// 收成一处不是为了少写几个字符，是为了让"这一行是不是当前项"只有一种写法：
/// 裸 `<c>Selectable</c>` 的第二个参数是可选的，漏传就等于永远不高亮，而那种漏法在界面上
/// 只表现为"点了之后看不出选中了哪个"，不会有任何报错。
/// </remarks>
public static class UiSelect
{
    /// <summary>画一行可点选项；<paramref name="selected"/> 为真时高亮。<paramref name="label"/> 是显示文本。</summary>
    /// <returns>true 表示这一帧点了它。</returns>
    public static bool Selectable(string label, bool selected) => ImGui.Selectable(label, selected);
}
