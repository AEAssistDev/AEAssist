using System.Numerics;

namespace AEAssist4.ImGuiEx.Automation;

/// <summary>
/// 绘制时刻所在 ImGui 窗口上下文快照（由宿主/模拟器在每帧探针启用时提供）。
/// </summary>
public readonly record struct UiWindowContext(
    // 所属顶层根窗口名（ChildWindow 会向上追溯至最外层非子窗口）。
    string RootWindowName,
    // 直接绘制所在的窗口或子窗口名。
    string OwnerWindowName,
    // 当前窗口内容裁切矩形左上角（屏幕坐标）。
    Vector2 ClipMin,
    // 当前窗口内容裁切矩形右下角（屏幕坐标）。
    Vector2 ClipMax,
    // 当前窗口或菜单是否属于弹出层（Combo / ContextPopup / Modal）。
    bool IsPopup);
