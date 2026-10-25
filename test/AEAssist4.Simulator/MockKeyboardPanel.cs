using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace AEAssist4.Simulator;

// 模拟器的"键盘"面板：把 `MockKeyState` 上的几个键做成 toggle，于是"按一下热键"在模拟器里
// 变成一件能用鼠标做的事。进程外没有真键盘可读，所以 `IKeyState` 在这个环境里是**整体替换**的
// （见 `DalamudMock/AGENTS.md` 的归属说明），唯一的驱动入口是 `MockKeyState.Set`，而这块面板
// 是它的鼠标侧驱动点。
//
// **它不持有按键状态**：勾选框的初值从 `MockKeyState` 读、写回也只写回它。两处各存一份的话，
// 面板上显示"Ctrl 按住"而热键路径读不到，就又成了本仓反复记档的"两份键盘"。
//
// 它不做"按下再弹起"的时序：热键的边沿、1 秒防抖、按住重复全在生产判定链里（会话），
// 这里只是那台键盘。
internal sealed class MockKeyboardPanel(MockKeyState keys)
{
    // 面板提供的键（Win32 虚键码，与作者声明的 `VirtualKeys` 同一个域）。
    // 覆盖 BardAI 声明的每一条热键的主键与修饰键——漏一个的症状是"某个热键在模拟器里按不出来"，
    // 而面板上看不出少了什么。网是 `OverlaySimulatorWiringTests.TheSimulatorKeyboardCanPressEveryAiHotkey`。
    //
    // 六条热键用到的主键：B（爆发开/关/临时关）、G（DoT 开/关/临时关），修饰键 Ctrl / Shift / Alt。
    // 其余键位是模拟器面板自己的调试开关（旧手写包时代留下的键，仍可用于手工操作）。
    internal static readonly IReadOnlyList<int> Keys =
    [
        (int)VirtualKey.CONTROL,
        (int)VirtualKey.SHIFT,
        (int)VirtualKey.MENU,
        VirtualKeys.VK_J,
        VirtualKeys.VK_M,
        VirtualKeys.VK_T,
        VirtualKeys.VK_O,
        VirtualKeys.VK_P,
        VirtualKeys.VK_L,
        VirtualKeys.VK_S,
        VirtualKeys.VK_B,
        VirtualKeys.VK_G,
        VirtualKeys.VK_D,
        VirtualKeys.VK_1,
        VirtualKeys.VK_2,
    ];

    // 一行摆几个（纯粹为了别把面板拉成一列）。
    private const int KeysPerRow = 6;

    public void Draw()
    {
        for (var index = 0; index < Keys.Count; index++)
        {
            var code = Keys[index];
            var down = keys[(VirtualKey)code];
            if (ImGui.Checkbox($"{LabelFor(code)}##sim-key-{code}", ref down))
                keys.Set((VirtualKey)code, down);
            if ((index + 1) % KeysPerRow != 0 && index + 1 < Keys.Count)
                ImGui.SameLine();
        }
    }

    // 修饰键用键帽上的名字（`Ctrl`/`Shift`/`Alt`），其余交给 `HotkeyFormatter.KeyName`——
    // 那张表是"键码 → 人读的名字"的唯一出处，面板再抄一份就迟早有一份写错。
    private static string LabelFor(int code) => code switch
    {
        (int)VirtualKey.CONTROL => "Ctrl",
        (int)VirtualKey.SHIFT => "Shift",
        (int)VirtualKey.MENU => "Alt",
        _ => HotkeyFormatter.KeyName(code),
    };
}
