using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 浮岛风格的搜索框：圆角 10 的暗色输入框，左侧一个放大镜，空着时显示提示语。
/// </summary>
public static class IslandSearchBox
{
    private const float Radius = 10f;
    private const float PadX = 12f;
    private const float PadY = 9f;
    private const float IconSlot = 23f;

    /// <summary>画搜索框并返回文字是否变化。<paramref name="width"/> 为屏幕像素；<paramref name="focus"/> 为 true 时把键盘焦点交给它（热键 Ctrl+F 用）。</summary>
    public static bool Draw(string id, string hint, ref string text, float width, int maxLength = 64, bool focus = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        using var style = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, Radius * scale);
        // 左内边距多留出放大镜的位置，文字从放大镜右边开始。
        style.Push(ImGuiStyleVar.FramePadding, new Vector2((PadX + IconSlot) * scale, PadY * scale));
        style.Push(ImGuiStyleVar.FrameBorderSize, MathF.Max(1f, scale));
        using var color = ImRaii.PushColor(ImGuiCol.FrameBg, UiColors.IslandRow);
        color.Push(ImGuiCol.Border, UiColors.IslandLine);
        color.Push(ImGuiCol.TextDisabled, UiColors.IslandGrip);

        ImGui.SetNextItemWidth(MathF.Max(1f, float.IsFinite(width) ? width : 1f));
        if (focus)
            ImGui.SetKeyboardFocusHere();
#if WINDOWS
        var changed = ImGui.InputTextWithHint(id, hint, ref text, maxLength);
#else
        // macOS: Dalamud.Bindings.ImGui 的 InputTextEx 帶 Vector2 結構傳值，在 SysV ABI 下崩潰，
        // 改直接呼叫 cimgui 的 igInputTextWithHint（無結構傳值參數）。
        var changed = InputTextWithHintNative(id, hint, ref text, maxLength);
#endif
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.TextInput, UiAutomationProbe.CombineRawId(hint, id), valueText: text);

        var center = new Vector2(start.X + (PadX + 7.5f) * scale, (min.Y + max.Y) * 0.5f);
        IslandButton.DrawGlyph(ImGui.GetWindowDrawList(), IslandGlyph.Search, center, scale, ImGui.GetColorU32(UiColors.IslandGrip));
        return changed;
    }

    [DllImport("cimgui", EntryPoint = "igInputTextWithHint", ExactSpelling = true)]
    private static extern byte igInputTextWithHint(byte[] label, byte[] hint, byte[] buf, nuint bufSize, int flags, IntPtr callback, IntPtr userData);

    internal static bool InputTextWithHintNative(string id, string hint, ref string text, int maxLength)
    {
        var buf = new byte[maxLength + 1];
        var current = Encoding.UTF8.GetBytes(text ?? string.Empty);
        Array.Copy(current, buf, Math.Min(current.Length, maxLength));
        var labelBytes = Encoding.UTF8.GetBytes(id + "\0");
        var hintBytes = Encoding.UTF8.GetBytes((hint ?? string.Empty) + "\0");
        var changed = igInputTextWithHint(labelBytes, hintBytes, buf, (nuint)buf.Length, 0, IntPtr.Zero, IntPtr.Zero) != 0;
        if (changed)
        {
            var len = Array.IndexOf(buf, (byte)0);
            if (len < 0)
                len = buf.Length;
            text = Encoding.UTF8.GetString(buf, 0, len);
        }
        return changed;
    }
}
