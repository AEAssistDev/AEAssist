namespace AEAssist4.ImGuiEx.Automation;

/// <summary>
/// 语义化 UI 控件角色分类，用于自动化定位与布局审计。
/// </summary>
public enum UiWidgetRole : byte
{
    /// <summary>顶层或浮动窗口。</summary>
    Window = 0,
    /// <summary>卡片分组容器。</summary>
    Card = 1,
    /// <summary>普通点击按钮。</summary>
    Button = 2,
    /// <summary>无圆点胶囊开关。</summary>
    PillToggle = 3,
    /// <summary>复选框。</summary>
    Checkbox = 4,
    /// <summary>可点选列表行。</summary>
    Selectable = 5,
    /// <summary>下拉选择框。</summary>
    Combo = 6,
    /// <summary>折叠树节点。</summary>
    TreeNode = 7,
    /// <summary>分段标签页。</summary>
    Tab = 8,
    /// <summary>左侧导航栏条目。</summary>
    NavItem = 9,
    /// <summary>三态运行状态胶囊分段。</summary>
    StateSegment = 10,
    /// <summary>浮点滑杆。</summary>
    SliderFloat = 11,
    /// <summary>整数滑杆。</summary>
    SliderInt = 12,
    /// <summary>浮点数值拖动框。</summary>
    DragFloat = 13,
    /// <summary>整数数值拖动框。</summary>
    DragInt = 14,
    /// <summary>文本输入框。</summary>
    TextInput = 15,
    /// <summary>颜色选择器。</summary>
    ColorEdit = 16,
    /// <summary>快捷键技能图标格。</summary>
    HotkeyTile = 17,
    /// <summary>右键上下文弹出菜单。</summary>
    ContextMenu = 18,
    /// <summary>静态展示文本。</summary>
    Text = 19,
    /// <summary>状态徽章文本。</summary>
    Badge = 20,
    /// <summary>指标行与进度条指标。</summary>
    Metric = 21,
}
