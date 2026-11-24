using AEAssist.ACR.BardAI;
using AEAssist4;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;
using AEAssist4.Simulator;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟器里「按得出热键」的无头等价物：键盘这一半不需要窗口，`MockKeyState` 就是模拟器驱动的那个替身。
//
// 进 `[Collection("CoreLogger Dalamud sink")]` 与 `ProductionAcceptanceTests` 一样：这里建真
// `RotationUiService` 会话，动的是进程级 UI 服务状态，与其它类并行会撞上。
[Collection("CoreLogger Dalamud sink")]
public sealed class OverlaySimulatorWiringTests
{
    // 链是完整的，只少了 `ImGui.GetIO().WantTextInput` 那一句：`MockKeyState` → 采集循环
    // （`DalamudKeyStateHotkeyInput.CollectPressedKeys`，生产同一个函数）→ 会话的门与 1 秒防抖
    // → 绑定派发。`CaptureCore` 就是生产 `Capture` 去掉那一句 ImGui 之后的全部。
    [Fact]
    public async Task MockKeyStateDrivesHotkeyDispatch()
    {
        using var directory = new TemporaryDirectory();
        var ui = new RotationUiService();
        await using var session = ui.CreateSession(
            new(new("package"), new("rotation")),
            PackageSessionKey.Create("simulator-keyboard"),
            directory.Path,
            new([], [], [
                new("debug-log", "debug-log", new(VirtualKeys.VK_L, Control: true, Shift: true),
                    new(BindingKind.Command, "debug-log"), CombatOnly: false)]),
            new HashSet<string> { "debug-log" });
        ui.SetCurrent(session);

        var keys = new MockKeyState();
        keys.Set(VirtualKey.CONTROL, true);
        keys.Set(VirtualKey.SHIFT, true);
        keys.Set(VirtualKey.L, true);

        var dispatcher = new RecordingDispatcher();
        var hotkeys = new CombatRoutineHotkeys(ui, dispatcher, new KeyStateInput(keys), new HotkeyCapture());

        hotkeys.Process(enabled: true, paused: false, stopped: false, inCombat: false, monotonicMs: 1_000);

        var dispatched = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(("debug-log", "debug-log"), dispatched);
    }

    // 生产输入源去掉 `ImGui.GetIO()` 那一句之后的形状，真的读一台 `MockKeyState`。
    private sealed class KeyStateInput(MockKeyState keys) : ICombatHotkeyInput
    {
        // 与生产一样复用同一个集合（每帧采样，不能每帧新建 HashSet）。
        private readonly HashSet<int> _pressed = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            DalamudKeyStateHotkeyInput.CaptureCore(keys, _pressed, isTyping: false, isPaused, inCombat);
    }

}
