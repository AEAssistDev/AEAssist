using AEAssist4.ImGuiEx.Automation;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 右键上下文弹出菜单封装，确保 <c>BeginPopupContext*</c> 与 <c>EndPopup</c> 严格成对。
/// </summary>
public static class UiPopup
{
    /// <summary>为当前窗口绘制右键上下文菜单。</summary>
    public static void ContextWindow(string id, Action content)
    {
        if (!ImGui.BeginPopupContextWindow(id))
            return;

        try
        {
            if (UiAutomationProbe.Enabled)
            {
                var pos = ImGui.GetWindowPos();
                UiAutomationProbe.RecordCustom(UiWidgetRole.ContextMenu, id, pos, pos + ImGui.GetWindowSize(), isChecked: true);
            }
            content();
        }
        finally
        {
            ImGui.EndPopup();
        }
    }

    /// <summary>为上一个控件绘制右键上下文菜单。</summary>
    public static void ContextItem(string id, Action content)
    {
        if (!ImGui.BeginPopupContextItem(id))
            return;

        try
        {
            if (UiAutomationProbe.Enabled)
            {
                var pos = ImGui.GetWindowPos();
                UiAutomationProbe.RecordCustom(UiWidgetRole.ContextMenu, id, pos, pos + ImGui.GetWindowSize(), isChecked: true);
            }
            content();
        }
        finally
        {
            ImGui.EndPopup();
        }
    }
}
