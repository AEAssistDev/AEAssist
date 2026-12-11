using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 分段 pill 页签控件，按 bar id 在静态字典中以索引保持选中态（避免同名标签冲突），无需调用方配对。
/// </summary>
public static class SegmentedTabs
{
    private const int MaxTrackedTabs = 64;
    private const int StackWidthLimit = 16;

    private static readonly Dictionary<string, int> Selected = new(StringComparer.Ordinal);
    private static readonly Queue<string> InsertionOrder = new();

    /// <summary>当前选中的索引，钳制到 <c>[0, count)</c>。</summary>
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
        var activeColor = UiColors.Accent();
        var activeBg = ImGui.GetColorU32(activeColor);
        var textOnActive = ImGui.GetColorU32(UiColors.TextOnColor(activeColor));
        var cursorX2 = barMin.X + framePad;
        for (var i = 0; i < labels.Count; i++)
        {
            var segMin = new Vector2(cursorX2, barMin.Y + framePad);
            var segMax = new Vector2(cursorX2 + widths[i], segMin.Y + segHeight);
            var label = Strip(labels[i]);

            if (i == active)
            {
                drawList.AddRectFilled(segMin, segMax, activeBg, segHeight / 2f, ImDrawFlags.None);
                drawList.AddText(new Vector2(cursorX2 + segPadX, segMin.Y + segPadY), textOnActive, label);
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
