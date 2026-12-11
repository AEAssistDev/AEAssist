using System.Numerics;

namespace AEAssist4.ImGuiEx.Automation;

/// <summary>
/// 单帧采集到的 UI 控件语义节点，包含角色、标签、屏幕矩形、裁切矩形与状态。
/// </summary>
public sealed record UiWidgetNode(
    // 帧内绘制序号（从 0 递增）。
    int OrderIndex,
    // 所属顶层根窗口名。
    string RootWindowName,
    // 直接所在窗口/子窗口名。
    string OwnerWindowName,
    // 控件语义角色。
    UiWidgetRole Role,
    // 原始 ImGui 标签或固定 ID（含 `##` / `###` 后缀）。
    string RawId,
    // 剥离 `##` / `###` 后的可见显示文本。
    string Label,
    // ImGui 内部计算出的控件 ID。
    uint ImGuiId,
    // 控件矩形左上角（屏幕像素）。
    Vector2 Min,
    // 控件矩形右下角（屏幕像素）。
    Vector2 Max,
    // 所在窗口内容裁切矩形左上角。
    Vector2 ClipMin,
    // 所在窗口内容裁切矩形右下角。
    Vector2 ClipMax,
    // 本帧是否被鼠标悬停。
    bool Hovered,
    // 本帧是否处于激活按压态。
    bool Active,
    // 本帧是否可见（未被完全裁切）。
    bool Visible,
    // 控件是否处于可交互启用态。
    bool Enabled,
    // 可选勾选/选中/展开状态（Checkbox / PillToggle / Selectable / TreeNode / Combo / Tab）。
    bool? Checked,
    // 可选当前值或角标文本。
    string? ValueText,
    // 是否位于弹出层上下文内。
    bool IsPopup)
{
    /// <summary>控件宽度（像素）。</summary>
    public float Width => Max.X - Min.X;

    /// <summary>控件高度（像素）。</summary>
    public float Height => Max.Y - Min.Y;

    /// <summary>控件中心点屏幕坐标。</summary>
    public Vector2 Center => new((Min.X + Max.X) * 0.5f, (Min.Y + Max.Y) * 0.5f);
}
