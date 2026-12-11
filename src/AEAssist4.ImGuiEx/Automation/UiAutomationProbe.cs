using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Automation;

/// <summary>
/// 零生产开销的 ImGui 语义化自动化探针。
/// 默认关闭（仅一次静态布尔分支，生产与零分配基准下零堆分配）；在模拟器自动化测试期间开启以采集控件树。
/// </summary>
public static class UiAutomationProbe
{
    private static readonly List<UiWidgetNode> RecordedNodes = new(256);
    private static int _orderCounter;

    /// <summary>是否开启语义节点采集。默认 false。</summary>
    public static bool Enabled { get; set; }

    /// <summary>
    /// 当前绘制窗口上下文提供器；由测试宿主在 ImGui 上下文内注入。
    /// 为 null 时回退到空上下文（绝不触发不安全指针访问）。
    /// </summary>
    public static Func<UiWindowContext>? WindowContextProvider { get; set; }

    /// <summary>当前帧已采集到的所有控件节点。</summary>
    public static IReadOnlyList<UiWidgetNode> Nodes => RecordedNodes;

    /// <summary>在每帧开始绘制 UI 前清空上一帧节点缓冲。</summary>
    public static void BeginFrame()
    {
        RecordedNodes.Clear();
        _orderCounter = 0;
    }

    /// <summary>在每帧结束绘制 UI 后固化当前节点列表。</summary>
    public static void EndFrame()
    {
        // Reserved hook for post-frame post-processing if needed.
    }

    /// <summary>剥离 ImGui 标签中的 `##` / `###` 稳定 ID 后缀，返回用户可见文本。</summary>
    public static string StripLabel(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var tripleIndex = raw.IndexOf("###", StringComparison.Ordinal);
        var doubleIndex = raw.IndexOf("##", StringComparison.Ordinal);
        var cut = (tripleIndex, doubleIndex) switch
        {
            (>= 0, >= 0) => Math.Min(tripleIndex, doubleIndex),
            (>= 0, < 0) => tripleIndex,
            (< 0, >= 0) => doubleIndex,
            _ => -1,
        };
        return cut >= 0 ? raw[..cut] : raw;
    }

    /// <summary>采集刚提交给 ImGui 的上一个控件状态与矩形。</summary>
    public static void RecordLastItem(
        UiWidgetRole role,
        string rawLabel,
        bool? isChecked = null,
        string? valueText = null,
        bool enabled = true,
        bool stripId = true)
    {
        if (!Enabled)
            return;

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var id = ImGuiP.GetItemID();
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        var visible = ImGui.IsItemVisible();

        AppendNode(
            role,
            rawLabel,
            stripId ? StripLabel(rawLabel) : rawLabel,
            min,
            max,
            id,
            hovered,
            active,
            visible,
            enabled,
            isChecked,
            valueText);
    }

    /// <summary>采集自定义绘制控件（如 DrawList 胶囊、卡片、自定义分段页签等）的语义与几何矩形。</summary>
    public static void RecordCustom(
        UiWidgetRole role,
        string rawLabel,
        Vector2 min,
        Vector2 max,
        uint imguiId = 0,
        bool hovered = false,
        bool active = false,
        bool visible = true,
        bool enabled = true,
        bool? isChecked = null,
        string? valueText = null,
        bool stripId = true)
    {
        if (!Enabled)
            return;

        AppendNode(
            role,
            rawLabel,
            stripId ? StripLabel(rawLabel) : rawLabel,
            min,
            max,
            imguiId,
            hovered,
            active,
            visible,
            enabled,
            isChecked,
            valueText);
    }

    private static void AppendNode(
        UiWidgetRole role,
        string rawId,
        string visibleLabel,
        Vector2 min,
        Vector2 max,
        uint imguiId,
        bool hovered,
        bool active,
        bool visible,
        bool enabled,
        bool? isChecked,
        string? valueText)
    {
        var context = WindowContextProvider is { } provider
            ? provider()
            : new UiWindowContext(string.Empty, string.Empty, min, max, false);

        RecordedNodes.Add(new UiWidgetNode(
            _orderCounter++,
            context.RootWindowName,
            context.OwnerWindowName,
            role,
            rawId,
            visibleLabel,
            imguiId,
            min,
            max,
            context.ClipMin,
            context.ClipMax,
            hovered,
            active,
            visible,
            enabled,
            isChecked,
            valueText,
            context.IsPopup));
    }
}
