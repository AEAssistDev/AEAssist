using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Game.ClientState.Keys;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键输入源现在读的是 Dalamud 的键盘状态：采到的每个数**原生就是 Win32 虚键码**。
//
// 这张网盯的是输入源本身，不是热键判定：旧实现采 ImGui 的具名键号（`ImGuiKey.J = 555`），
// 再靠一张表翻回作者声明的 `VirtualKeys`（`VK_J = 0x4A`）；换成 `IKeyState` 之后那条翻译
// 路径整个消失，集合里"键号 = 虚键码"是输入源的定义而不是一次转换的结果。
public sealed class KeyStateHotkeyInputTests
{
    // 按下一个字母键，集合里必须是虚键码（74），而不是 ImGui 的具名键号（555）。
    // 555 在这里不是随便取的数：它是 `ImGuiKey.J` 的实测值，也就是"两个域"那件事故的现场。
    [Fact]
    public void PressedKeysAreVirtualKeyCodes()
    {
        var keys = new MockKeyState();
        keys[VirtualKey.J] = true;
        var pressed = new HashSet<int>();

        DalamudKeyStateHotkeyInput.CollectPressedKeys(keys, pressed);

        Assert.Equal([VirtualKeys.VK_J], pressed.ToArray());
        Assert.DoesNotContain(555, pressed);
    }

    // 同一个集合每帧复用，所以采集必须先清空：不清的话松开的键会永远留在集合里，
    // 热键表现为"按一下就按住不放"。
    [Fact]
    public void TheSetIsClearedEveryFrame()
    {
        var keys = new MockKeyState();
        var pressed = new HashSet<int>();
        keys[VirtualKey.J] = true;
        DalamudKeyStateHotkeyInput.CollectPressedKeys(keys, pressed);
        Assert.Contains(VirtualKeys.VK_J, pressed);

        keys[VirtualKey.J] = false;
        DalamudKeyStateHotkeyInput.CollectPressedKeys(keys, pressed);

        Assert.Empty(pressed);
    }

    // 修饰键在采集层**不过滤**：集合的语义是"虚键码 → 按住"，修饰键也是按住的键。
    // 过滤发生在下游——`MatchesHeld` 要求 `chord.Control == input.Control` 等三项同时成立
    // （`src/AEAssist4/Modules/CombatRoutine/Ui/RotationUiService.cs:435`），
    // 所以"只按住 Ctrl"这一帧里，一条 `Control: false` 的普通键位永远匹配不上。
    [Fact]
    public void ModifierKeysAreReportedButNotTreatedAsHotkeys()
    {
        var keys = new MockKeyState();
        keys[VirtualKey.CONTROL] = true;
        var pressed = new HashSet<int>();

        DalamudKeyStateHotkeyInput.CollectPressedKeys(keys, pressed);

        Assert.Equal([0x11], pressed.ToArray());
        var state = DalamudKeyStateHotkeyInput.CaptureCore(keys, pressed, isTyping: false, isPaused: false, inCombat: true);
        Assert.True(state.Control);
        Assert.False(state.Shift);
        Assert.False(state.Alt);
    }

    // 三个修饰键布尔量必须从同一个键盘状态取（左右两侧任一都算），不能再读 `io.KeyCtrl` 那一路：
    // 两个来源就会在录制/派发之间打架。顺带钉住 `IsFocused` 恒真——后台窗口收不到键盘消息，
    // "键按下了"这个事实本身就证明了前台。
    [Fact]
    public void ModifiersComeFromTheKeyboardStateOnEitherSide()
    {
        var keys = new MockKeyState();
        var pressed = new HashSet<int>();

        var idle = DalamudKeyStateHotkeyInput.CaptureCore(keys, pressed, isTyping: false, isPaused: false, inCombat: false);
        Assert.False(idle.Control);
        Assert.False(idle.Shift);
        Assert.False(idle.Alt);
        Assert.True(idle.IsFocused);

        keys[VirtualKey.LCONTROL] = true;
        keys[VirtualKey.RSHIFT] = true;
        keys[VirtualKey.RMENU] = true;
        var held = DalamudKeyStateHotkeyInput.CaptureCore(keys, pressed, isTyping: false, isPaused: false, inCombat: true);

        Assert.True(held.Control);
        Assert.True(held.Shift);
        Assert.True(held.Alt);
    }
}
