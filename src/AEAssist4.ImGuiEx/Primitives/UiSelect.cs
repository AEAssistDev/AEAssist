using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 可点选的一行：下拉里的一个选项、导航列表里的一个条目。
/// 一对一替换 <c>ImGui.Selectable</c>。
/// </summary>
/// <remarks>
/// selected 是必填参数：裸 <c>Selectable</c> 的第二个参数可选，漏传就永远不高亮，
/// 界面上只表现为"点了看不出选中了哪个"，不会报错。
/// </remarks>
public static class UiSelect
{
    /// <summary>画一行可点选项；<paramref name="selected"/> 为真时高亮。<paramref name="label"/> 是显示文本。</summary>
    /// <returns>true 表示这一帧点了它。</returns>
    public static bool Selectable(string label, bool selected) => ImGui.Selectable(label, selected);
}
