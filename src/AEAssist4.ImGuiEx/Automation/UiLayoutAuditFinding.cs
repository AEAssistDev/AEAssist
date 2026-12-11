namespace AEAssist4.ImGuiEx.Automation;

/// <summary>
/// 布局自动审计发现的单个异常条目。
/// </summary>
public sealed record UiLayoutAuditFinding(
    // 检查规则编码（如 WindowOutOfViewport / ZeroSizeWidget / HorizontalOverflow / SiblingOverlap / UnresolvedLocKey）。
    string Rule,
    // 是否为阻塞测试通过的严重问题。
    bool IsError,
    // 涉及的根窗口或直接窗口名称。
    string WindowName,
    // 人类可读的英文诊断摘要（包含控件标识与坐标数据）。
    string Message);
