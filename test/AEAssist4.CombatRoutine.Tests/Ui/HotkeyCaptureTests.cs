using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 按键边沿的唯一采集点：热键页录制时"用户刚按下的那个键"从哪来。
//
// 这里钉五件事：①边沿只在键**按下那一帧**出现一次（按住不放不是新边沿，否则录一次会连着改好几次）；
// ②修饰键不产出边沿（Shift/Ctrl/Alt 是键位的组成部分，不是主键；连左右分体的码一起排除，
// 因为真机按下 Ctrl 时两个码通常同时置位，只排通用码的话录下来的是 `0xA2` 这种按不出来的键位），
// 但**它们会随边沿一起被记下来**——`TakeCapturedChord` 交回的是"按下那一刻"的完整键位；
// ③`TakeCapturedChord` 取走并清空（不取走就会在下一帧重复写同一个键）；
// ④录制期间 `CombatRoutineHotkeys.Process` 一次都不派发——改键时按下的那一下真的打出动作，
// 在副本里是事故，不是不便；
// ⑤录制期间"上一帧集合"照样推进，退出录制那一帧不会把录制时按着的键当成新边沿。
public sealed class HotkeyCaptureTests
{
    [Fact]
    public void TheEdgeIsTheFrameTheKeyGoesDown()
    {
        var capture = new HotkeyCapture();
        capture.Begin("command");

        capture.Observe(Pressed(VirtualKeys.VK_J));
        Assert.Equal(new HotkeyChord(VirtualKeys.VK_J), capture.TakeCapturedChord());

        // 按住不放的第二帧没有边沿：界面上那个按钮背后绑的是"按下"，不是"按着"。
        capture.Observe(Pressed(VirtualKeys.VK_J));
        Assert.Null(capture.TakeCapturedChord());

        // 松开再按，才算新的一次。
        capture.Observe(Pressed());
        Assert.Null(capture.TakeCapturedChord());
        capture.Observe(Pressed(VirtualKeys.VK_J));
        Assert.Equal(new HotkeyChord(VirtualKeys.VK_J), capture.TakeCapturedChord());
    }

    // 通用码（0x10/0x11/0x12）与左右分体的码（0xA0-0xA5）都不是主键。
    [Theory]
    [InlineData(0x10)] // VK_SHIFT
    [InlineData(0x11)] // VK_CONTROL
    [InlineData(0x12)] // VK_MENU（Alt）
    [InlineData(0xA0)] // VK_LSHIFT
    [InlineData(0xA1)] // VK_RSHIFT
    [InlineData(0xA2)] // VK_LCONTROL
    [InlineData(0xA3)] // VK_RCONTROL
    [InlineData(0xA4)] // VK_LMENU
    [InlineData(0xA5)] // VK_RMENU
    public void ModifiersAloneAreNotAnEdge(int modifier)
    {
        var capture = new HotkeyCapture();
        capture.Begin("command");

        capture.Observe(Pressed(modifier));
        Assert.Null(capture.TakeCapturedChord());

        // 录制"只按修饰键"不算一次成功的录制：主键按下时才算。
        // 这里录到的是 "按修饰键 + J"，修饰键作为键位的一部分被带上（不是主键）。
        capture.Observe(Pressed(modifier, VirtualKeys.VK_J));
        Assert.Equal(expected: ModifierOf(modifier) with { KeyCode = VirtualKeys.VK_J }, capture.TakeCapturedChord());
    }

    [Fact]
    public void TheCapturedChordCarriesTheModifiersHeldOnTheEdgeFrame()
    {
        var capture = new HotkeyCapture();
        // 顺序不能反：`Begin` 会清掉录制开始之前的边沿（那个键是用户点按钮之前按下的），
        // 所以"边沿"必须发生在 `Begin` 之后。
        capture.Begin("command");

        capture.Observe(Pressed(0x11, VirtualKeys.VK_J));
        // 边沿之后 Ctrl 松开、J 还按着：不是新边沿，而且交回的仍是**边沿那一帧**的组合。
        // 这条同时钉住"记的是按下那一刻，不是取值那一刻"——取值的键盘状态已经变了。
        capture.Observe(Pressed(VirtualKeys.VK_J));

        Assert.Equal(new HotkeyChord(VirtualKeys.VK_J, Control: true), capture.TakeCapturedChord());

        // Shift/Alt 那一族（左右分体码）同样要带上。
        var second = new HotkeyCapture();
        second.Begin("command");
        second.Observe(Pressed(0xA0, 0xA4, VirtualKeys.VK_K));
        Assert.Equal(new HotkeyChord(VirtualKeys.VK_K, Shift: true, Alt: true), second.TakeCapturedChord());
    }

    [Fact]
    public void TakeConsumesOnlyTheLatest()
    {
        var capture = new HotkeyCapture();
        capture.Begin("command");

        capture.Observe(Pressed(VirtualKeys.VK_J));
        // 同一帧里只多按了一个 K：J 是上一帧就按住的，没有边沿；边沿只有 K。
        capture.Observe(Pressed(VirtualKeys.VK_J, VirtualKeys.VK_K));
        Assert.Equal(new HotkeyChord(VirtualKeys.VK_K), capture.TakeCapturedChord());

        // 取走即清空：同一个边沿不会被写两次。
        Assert.Null(capture.TakeCapturedChord());
    }

    [Fact]
    public async Task RecordingSuppressesDispatch()
    {
        var (ui, session, directory) = Session();
        using var _ = directory;
        await using var __ = session;

        var input = new RecordingInput();
        var dispatcher = new RecordingDispatcher();
        var capture = new HotkeyCapture();
        var hotkeys = new CombatRoutineHotkeys(ui, dispatcher, input, capture);
        ui.SetCurrent(session);

        input.State = State(VirtualKeys.VK_J);
        capture.Begin("command");
        hotkeys.Process(true, false, false, true, 1);

        // 一个键都不许派发：录制期间按下去的那一下不能真的打出动作。
        Assert.Equal(0, dispatcher.Dispatches);
        // 但边沿照采——录制的全部意义就在这里。
        Assert.Equal(new HotkeyChord(VirtualKeys.VK_J), capture.TakeCapturedChord());
    }

    [Fact]
    public async Task TheHeldSetKeepsBeingObservedWhileRecording()
    {
        // `Observe` 必须跑在 `IsRecording` 判断之前。否则录制结束那一帧会把"录制时按着不放的那个键"
        // 当成一次新的按下：一边是采集层合成边沿，一边是会话层合成派发（改键那一下真的打出动作）。
        var (ui, session, directory) = Session();
        using var _ = directory;
        await using var __ = session;

        var input = new RecordingInput();
        var dispatcher = new RecordingDispatcher();
        var capture = new HotkeyCapture();
        var hotkeys = new CombatRoutineHotkeys(ui, dispatcher, input, capture);
        ui.SetCurrent(session);

        input.State = State(VirtualKeys.VK_J);
        capture.Begin("command");
        hotkeys.Process(true, false, false, true, 1);
        capture.TakeCapturedChord();

        // 退出录制，键还按着：不是新边沿，也不是一次新派发。
        capture.Cancel();
        hotkeys.Process(true, false, false, true, 2);
        Assert.Null(capture.TakeCapturedChord());
        Assert.Equal(0, dispatcher.Dispatches);

        // 松手再按才是新的一次。
        input.State = State();
        hotkeys.Process(true, false, false, true, 3);
        input.State = State(VirtualKeys.VK_J);
        hotkeys.Process(true, false, false, true, 4);
        Assert.Equal(1, dispatcher.Dispatches);
    }

    // 修饰键码 → 它对应的 HotkeyChord 布尔位（Theory 里用，九个码的期望值只写一处）。
    private static HotkeyChord ModifierOf(int modifier) => modifier switch
    {
        0x10 or 0xA0 or 0xA1 => new(0, Shift: true),
        0x11 or 0xA2 or 0xA3 => new(0, Control: true),
        _ => new(0, Alt: true),
    };

    private static (RotationUiService Ui, IRotationUiSession Session, TemporaryDirectory Directory) Session()
    {
        var directory = new TemporaryDirectory();
        var ui = new RotationUiService();
        var session = ui.CreateSession(
            new(new("package"), new("rotation")),
            PackageSessionKey.Create("capture"),
            directory.Path,
            new([], [], [new("command", "command", new(VirtualKeys.VK_J), new(BindingKind.Command, "command"))]),
            new HashSet<string> { "command" });
        return (ui, session, directory);
    }

    private static IReadOnlySet<int> Pressed(params int[] keys) => new HashSet<int>(keys);

    private static HostInputState State(int? pressedKey = null) => new(
        IsFocused: true,
        IsTyping: false,
        IsPaused: false,
        InCombat: true,
        PressedKeys: pressedKey is { } key ? Pressed(key) : Pressed(),
        Control: false,
        Shift: false,
        Alt: false);

}
