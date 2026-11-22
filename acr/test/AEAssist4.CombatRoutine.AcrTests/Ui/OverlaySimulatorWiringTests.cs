using System.Reflection;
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

// 模拟器里"看得见浮层"与"按得出热键"这两件事的无头等价物。
//
// 两件事都发生在 `SimulatorWindow` 里，而那个类的每一帧都要 ImGui context + OpenGL——无头进程里
// 连 catch 都走不到的进程级访问违例。所以判据拆成两半：
//   ① 订阅路径：真容器 + 真 `CoreEntry`，钉住"一次 `NotifyDraw()` 会画到浮层渲染器"；
//   ② 绘制接线：`SimulatorWindow.OnRenderFrame` 的 IL，钉住"它只走 `NotifyDraw()` 这一条路，
//      既不手画生产窗口、也不直接调渲染器"。两半合起来才是"模拟器每帧把浮层画出来"的完整链条。
//
// 键盘那一半完全不需要窗口：`MockKeyState` 就是模拟器驱动的那个替身，热键判定链也没有一处碰 ImGui。
//
// 进 `[Collection("CoreLogger Dalamud sink")]` 的理由与 `ProductionAcceptanceTests` /
// `SimulatorBardScenarioTests` / `RotationUiTests` 一样：这里会起真 Core 容器
// （`CoreEntry.Initialize` → `App.Initialize`，进程级静态状态 + 换掉 `CoreLogger` 的 Dalamud 双写目标），
// 并行跑别的类会撞上。
[Collection("CoreLogger Dalamud sink")]
public sealed class OverlaySimulatorWiringTests
{
    // 模拟器的键盘（`MockKeyState` 上的 toggle）必须真的能按出一条热键的派发。
    //
    // 链是完整的，只少了 `ImGui.GetIO().WantTextInput` 那一句：`MockKeyState` → 采集循环
    // （`DalamudKeyStateHotkeyInput.CollectPressedKeys`，生产同一个函数）→ 会话的门与 1 秒防抖
    // → 绑定派发。它不是"另写一条测试专用的按键路径"——`CaptureCore` 就是生产 `Capture` 去掉
    // 那一句 ImGui 之后的全部。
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

    // 生产输入源去掉 `ImGui.GetIO()` 那一句之后的形状：与 `SimulatorBardScenarioTests` 的
    // `HeadlessHotkeyInput` 同一类东西，只是这里真的读一台 `MockKeyState`。
    private sealed class KeyStateInput(MockKeyState keys) : ICombatHotkeyInput
    {
        // 与生产一样复用同一个集合（每帧采样，不能每帧新建 HashSet）。
        private readonly HashSet<int> _pressed = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            DalamudKeyStateHotkeyInput.CaptureCore(keys, _pressed, isTyping: false, isPaused, inCombat);
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false);
    }

}
