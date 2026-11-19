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
    // 模拟器的一次 `NotifyDraw()` 必须把生产窗口与浮层渲染器都画一遍。
    //
    // 判据落在订阅表上，而不是"真去 invoke 一次"：无头进程里没有 ImGui context，两个订阅者
    // 都要碰 ImGui（那是进程级访问违例——实测真 invoke 会让整个测试进程以 0xC0000005 崩掉，
    // xUnit 报 catastrophic）。所以这里钉三件事：
    //   ①生产窗口是从 `CoreEntry` 同一条路径注册进来的（主窗口 + 设置窗口，经 `IWindowHost`）；
    //   ②窗口宿主在 `IUiBuilder.Draw` 的订阅表上；
    //   ③浮层渲染器也在表上。
    // "模拟器真的每帧喊了 `NotifyDraw`"由下一条 IL 断言负责，两半合起来才是完整链条。
    //
    // 顺带钉住 `IWindowHost` 这个替换点是真的可替换：容器里解析到的必须是本测试塞进去的那一个，
    // 而不是 `DalamudWindowHost`（它一画就永久阻塞，因为 `WindowSystem.Draw()` 在宿主进程外不返回）。
    [Fact]
    public void NotifyDrawReachesTheWindowsAndTheOverlayRenderer()
    {
        var controller = new BardScenarioController();
        var host = new MockDalamudHost(controller.World);
        var windowHost = new MockWindowHost();
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            overrides.AddSingleton(controller.World);
            SimulatorEnvironment.Apply(overrides, controller.World);
            // 无头进程里没有 ImGui context，而生产输入源每帧要读一次 `ImGui.GetIO()`。
            // 这条测试不驱动输入，换成"什么都没按"的替身只是为了让容器能安全地每帧跑。
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
            // 模拟器里换窗口壳的那一行（`SimulatorWindow` 的覆盖回调）。
            overrides.AddSingleton<IWindowHost>(windowHost);
        });

        Assert.Same(windowHost, App.Resolve<IWindowHost>());
        // 生产窗口由 `CoreEntry` 注册，注册顺序就是它 Add 的顺序。窗口类型是宿主内部的（AEAS0005
        // 要求 `internal sealed`），这里只按类型名钉身份，不把宿主 UI 类型提成公开面。
        Assert.Collection(windowHost.Windows,
            window => Assert.Equal("MainWindow", window.GetType().Name),
            window => Assert.Equal("ConfigWindow", window.GetType().Name));

        var renderer = App.Resolve<RotationOverlayRenderer>();
        var uiBuilder = Assert.IsType<MockUiBuilder>(App.Resolve<IUiBuilder>());

        Assert.True(uiBuilder.HasDrawSubscriber(windowHost.Draw),
            "窗口壳宿主没有挂在 IUiBuilder.Draw 上：一次 NotifyDraw 里就没有任何生产窗口被画出来。");
        Assert.True(uiBuilder.HasDrawSubscriber(renderer.Draw),
            "浮层渲染器没有挂在 IUiBuilder.Draw 上：CoreEntry 的那两行 += 有一行不见了，"
            + "于是模拟器喊 NotifyDraw 也画不出浮层。");
        // 两个订阅者 = 窗口壳宿主（主窗口 + 设置窗口）+ 浮层渲染器。
        Assert.True(uiBuilder.DrawSubscriberCount >= 2,
            $"IUiBuilder.Draw 上只有 {uiBuilder.DrawSubscriberCount} 个订阅者；"
            + "窗口宿主与浮层渲染器都该挂在同一个事件上。");
    }

    // 模拟器只走一条订阅路径：不手画生产窗口、也不直接调渲染器。
    //
    // 为什么这条必须存在：既手画 `MainWindow`/`ConfigWindow` 又调 `NotifyDraw()` 的时候，
    // 同一帧会把同一批窗口画两遍——ImGui 的 ID 撞在一起、位置被两份 `SetNextWindowPos` 轮流抢，
    // 而界面看起来可能只是"有点抖"。没有异常、没有日志，只有这条 IL 断言拦得住。
    [Fact]
    public void TheSimulatorDrawsThroughTheSingleSubscriptionPath()
    {
        var onRender = typeof(SimulatorWindow).GetMethod(
            "OnRenderFrame", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onRender);
        var calls = IlReferenceScan.CalledMethods(onRender!);

        Assert.Contains(calls, call => call.DeclaringType == typeof(MockUiBuilder) && call.Name == nameof(MockUiBuilder.NotifyDraw));
        Assert.DoesNotContain(calls, call => call.DeclaringType?.Name == "MainWindow");
        Assert.DoesNotContain(calls, call => call.DeclaringType?.Name == "ConfigWindow");
        Assert.DoesNotContain(calls, call => call.DeclaringType == typeof(RotationOverlayRenderer));
    }

    // 模拟器那块"键盘"面板必须覆盖 BardAI 声明的每一条热键：每个主键、每个修饰键都在它的
    // toggle 列表里。
    //
    // 漏一个的症状是"某个热键在模拟器里按不出来"，而面板上看不出少了什么——那正好把模拟器
    // 最该证明的一件事（按一下会怎样）变得不可验证。声明面是 BardAI 的 `RotationUi.Hotkeys`，
    // 所以包加一条热键时这条会红一次，逼着面板跟着补。
    [Fact]
    public void TheSimulatorKeyboardCanPressEveryAiHotkey()
    {
        var offered = MockKeyboardPanel.Keys.ToHashSet();
        Assert.NotEmpty(offered);

        foreach (var hotkey in BardAiSettings.Ui.Hotkeys)
        {
            var chord = hotkey.DefaultChord;
            Assert.Contains(chord.KeyCode, offered);
            if (chord.Control)
                Assert.Contains((int)VirtualKey.CONTROL, offered);
            if (chord.Shift)
                Assert.Contains((int)VirtualKey.SHIFT, offered);
            if (chord.Alt)
                Assert.Contains((int)VirtualKey.MENU, offered);
        }
    }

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
