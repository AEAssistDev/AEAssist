using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.Simulator.Automation;

// 纯 ImGuiIO 合成输入驱动：直接向 ImGui 事件队列注入焦点、鼠标移动/点击/滚轮与键盘字符事件，
// 不移动或劫持宿主机物理键鼠。
internal sealed class SyntheticInputDriver
{
    public void InitializeFocus()
    {
        ImGui.GetIO().AddFocusEvent(true);
    }

    public void BeginFrame(int viewportWidth, int viewportHeight, float deltaSeconds = 1f / 60f)
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(viewportWidth, viewportHeight);
        io.DisplayFramebufferScale = Vector2.One;
        io.DeltaTime = deltaSeconds;
    }

    public void MoveMouse(Vector2 screenPos)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(screenPos.X, screenPos.Y);
        io.MousePos = screenPos;
    }

    public void MouseButton(ImGuiMouseButton button, bool down)
    {
        var io = ImGui.GetIO();
        io.AddMouseButtonEvent((int)button, down);
        io.MouseDown[(int)button] = down;
    }

    public void MouseWheel(float wheelY)
    {
        ImGui.GetIO().AddMouseWheelEvent(0f, wheelY);
    }

    public void Key(ImGuiKey key, bool down)
    {
        var io = ImGui.GetIO();
        io.AddKeyEvent(key, down);
        if (key is ImGuiKey.LeftCtrl or ImGuiKey.RightCtrl)
            io.AddKeyEvent(ImGuiKey.ModCtrl, down);
        else if (key is ImGuiKey.LeftShift or ImGuiKey.RightShift)
            io.AddKeyEvent(ImGuiKey.ModShift, down);
        else if (key is ImGuiKey.LeftAlt or ImGuiKey.RightAlt)
            io.AddKeyEvent(ImGuiKey.ModAlt, down);
    }

    public void TypeText(string text)
    {
        var io = ImGui.GetIO();
        for (var i = 0; i < text.Length; i++)
            io.AddInputCharacter(text[i]);
    }
}
