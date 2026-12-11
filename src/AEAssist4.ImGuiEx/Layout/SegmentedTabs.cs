using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 分段 pill 控件，替代原生 ImGui TabBar 的外观。
/// 选中状态按索引记在静态字典里（键是 bar id），跨帧保持，与原生 TabBar 一样。
/// </summary>
/// <remarks>
/// 选中状态必须按索引记：按标签文字判选中时，同一排里两个同名标签会同时被判为选中，
/// 两个页面各自被调一次 `OnSelected`，两份正文画在同一个位置。
/// <see cref="Draw"/> 一次画完整条并返回选中项索引，调用方不需要配对。
/// </remarks>
public static class SegmentedTabs
{
    private const int MaxTrackedTabs = 64;
    private const int StackWidthLimit = 16;

    private static readonly Dictionary<string, int> Selected = new(StringComparer.Ordinal);
    private static readonly Queue<string> InsertionOrder = new();

    /// <summary>
    /// 当前选中的索引，钳进 <c>[0, count)</c>：没记过、或标签比上次少了，都回到第 0 项。
    /// </summary>
    /// <param name="id">bar 标识（状态存在这个键下）。</param>
    /// <param name="count">这一排有几个分段。</param>
    public static int ActiveIndex(string id, int count)
    {
        if (count <= 0)
            return 0;

        return Selected.TryGetValue(id, out var active) && active >= 0 && active < count ? active : 0;
    }


    /// <summary>画出分段条并返回选中项的索引。</summary>
    public static int Draw(string id, IReadOnlyList<string> labels)
    {
        if (labels.Count == 0)
            return 0;

        var active = ActiveIndex(id, labels.Count);

        var scale = ImGuiHelpers.GlobalScale;
        var fontSize = ImGui.GetTextLineHeight();
        var segPadY = 4f * scale;
        var segPadX = 12f * scale;
        var gap = 2f * scale;
        var framePad = 3f * scale;
        var segHeight = fontSize + segPadY * 2;
        var barHeight = segHeight + framePad * 2;

        // 小列表（<= 16 个页签）在栈上测量宽度，消除每帧堆数组分配；超出时平滑退回堆分配。
        Span<float> stackWidths = stackalloc float[StackWidthLimit];
        var widths = labels.Count <= StackWidthLimit
            ? stackWidths[..labels.Count]
            : new float[labels.Count];
        var total = framePad * 2;
        for (var i = 0; i < labels.Count; i++)
        {
            widths[i] = ImGui.CalcTextSize(Strip(labels[i])).X + segPadX * 2;
            total += widths[i];
            if (i > 0)
                total += gap;
        }

        var barMin = ImGui.GetCursorScreenPos();
        var barMax = barMin + new Vector2(total, barHeight);
        var drawList = ImGui.GetWindowDrawList();

        // 容器：圆角药丸底 + 边框
        drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(ImGuiCol.FrameBg, 0.5f), barHeight / 2f, ImDrawFlags.None);
        drawList.AddRect(barMin, barMax, ImGui.GetColorU32(ImGuiCol.Border, 0.65f), barHeight / 2f, ImDrawFlags.None);

        // 占住布局空间
        ImGui.Dummy(new Vector2(total, barHeight));

        // 只在窗口本身被悬停时做命中测试（弹层不能切页签）
        var hovered = -1;
        if (ImGui.IsWindowHovered())
        {
            var cursorX = barMin.X + framePad;
            for (var i = 0; i < labels.Count; i++)
            {
                var segMin = new Vector2(cursorX, barMin.Y + framePad);
                var segMax = new Vector2(cursorX + widths[i], segMin.Y + segHeight);
                if (ImGui.IsMouseHoveringRect(segMin, segMax))
                {
                    hovered = i;
                    break;
                }

                cursorX += widths[i] + gap;
            }

            if (hovered >= 0 && hovered != active && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                active = hovered;
                RecordSelection(id, hovered);
            }
        }

        // 各分段
        var gold = ImGui.GetColorU32(new Vector4(0.9f, 0.75f, 0.2f, 1f));
        var textOnGold = ImGui.GetColorU32(new Vector4(0.11f, 0.12f, 0.15f, 1f));
        var cursorX2 = barMin.X + framePad;
        for (var i = 0; i < labels.Count; i++)
        {
            var segMin = new Vector2(cursorX2, barMin.Y + framePad);
            var segMax = new Vector2(cursorX2 + widths[i], segMin.Y + segHeight);
            var label = Strip(labels[i]);

            if (i == active)
            {
                drawList.AddRectFilled(segMin, segMax, gold, segHeight / 2f, ImDrawFlags.None);
                drawList.AddText(new Vector2(cursorX2 + segPadX, segMin.Y + segPadY), textOnGold, label);
            }
            else
            {
                if (i == hovered)
                    drawList.AddRectFilled(segMin, segMax, ImGui.GetColorU32(ImGuiCol.Button, 0.5f), segHeight / 2f, ImDrawFlags.None);
                drawList.AddText(new Vector2(cursorX2 + segPadX, segMin.Y + segPadY), ImGui.GetColorU32(ImGuiCol.Text), label);
            }

            cursorX2 += widths[i] + gap;

            if (UiAutomationProbe.Enabled)
                UiAutomationProbe.RecordCustom(UiWidgetRole.Tab, $"{label}{id}-{i}", segMin, segMax, hovered: i == hovered, isChecked: i == active);
        }

        return active;
    }

    private static void RecordSelection(string id, int index)
    {
        if (!Selected.ContainsKey(id))
        {
            while (Selected.Count >= MaxTrackedTabs && InsertionOrder.Count > 0)
                Selected.Remove(InsertionOrder.Dequeue());
            InsertionOrder.Enqueue(id);
        }

        Selected[id] = index;
    }

    private static string Strip(string label)
    {
        var idx = label.IndexOf("##", StringComparison.Ordinal);
        return idx >= 0 ? label[..idx] : label;
    }
}
