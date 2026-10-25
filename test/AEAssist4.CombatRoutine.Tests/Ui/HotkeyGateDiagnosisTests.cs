using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 被门挡住的热键必须留下一条能回答"为什么"的文本。
//
// 四条各钉一件事实：门全开时不许报（否则这条日志没有意义）、停手时要把**被挡下的那个键位**
// 一起说出来（"我按了 Ctrl+J 没反应"要能对上手里那个键）、**没人按键时也不许报**（门关着是常态，
// 暂停一下就是十几秒；没人按键还刷日志等于把日志变成噪声，而这条日志的价值全在"我按了、它没响"
// 的那一刻）、战斗外按住仅战斗热键也要报（那是第二道门，靠 `_suppressedKeys` 生效，不在六个布尔量里）。
public sealed class HotkeyGateDiagnosisTests
{
    [Fact]
    public void NoBlockerMeansNoLine()
    {
        // 门全开 + 真按着热键 + 战斗中：什么都不该报。这一条同时说明前两条不是"恒返回文本"。
        var input = Open(inCombat: true) with { PressedKeys = Held(VirtualKeys.VK_J), Control = true };
        Assert.Null(HotkeyGateDiagnosis.Describe(input, inCombat: true, Hotkeys(combatOnly: false)));
    }

    [Fact]
    public void StoppedIsReportedWithTheBlockedChord()
    {
        var input = Open(inCombat: true) with { IsStopped = true, PressedKeys = Held(VirtualKeys.VK_J), Control = true };
        var line = HotkeyGateDiagnosis.Describe(input, inCombat: true, Hotkeys(combatOnly: false));

        Assert.NotNull(line);
        // 格式固定、便于 grep：六个布尔量全写出来，被拦的那一个是 `stopped=True`。
        Assert.StartsWith("hotkey gate:", line);
        Assert.Contains("stopped=True", line);
        Assert.Contains("enabled=True", line);
        Assert.Contains("combat=True", line);
        // `blocked=` 后面是**键位**而不是热键 key：用户手里按的是键，不是内部标识。
        Assert.Contains("blocked=Ctrl+J", line);
        Assert.Contains("held=1", line);
    }

    [Fact]
    public void NothingHeldMeansNoLine()
    {
        // 门在拦（停手），但一个热键键位都没按住：不报。门关着是常态。
        var input = Open(inCombat: true) with { IsStopped = true };
        Assert.Null(HotkeyGateDiagnosis.Describe(input, inCombat: true, Hotkeys(combatOnly: false)));
    }

    [Fact]
    public void CombatOnlyHotkeysOutsideCombatAreReported()
    {
        // 第二道门：CombatOnly 的热键在战斗外一律不派发，六个布尔量里没有它，所以必须单独报。
        var input = Open(inCombat: false) with { PressedKeys = Held(VirtualKeys.VK_J), Control = true };
        var line = HotkeyGateDiagnosis.Describe(input, inCombat: false, Hotkeys(combatOnly: true));

        Assert.NotNull(line);
        Assert.Contains("combat=False", line);
        Assert.Contains("blocked=Ctrl+J", line);
    }

    // 六个布尔量全放行的一帧（焦点恒真：后台窗口收不到键盘消息，那条判据在生产里已经是常量）。
    private static HostInputState Open(bool inCombat) => new(
        IsFocused: true,
        IsTyping: false,
        IsPaused: false,
        InCombat: inCombat,
        PressedKeys: new HashSet<int>(),
        Control: false,
        Shift: false,
        Alt: false);

    private static IReadOnlySet<int> Held(params int[] keys) => keys.ToHashSet();

    // 生效的热键列表只放一条 Ctrl+J。`Describe` 的判据是"键位被按住"（门挡住的是所有键位，
    // 与修饰键是否匹配无关），所以输入的三个修饰键量不必跟着声明走。
    private static IReadOnlyList<(string Key, HotkeyChord Chord, bool CombatOnly)> Hotkeys(bool combatOnly)
        => [("command", new HotkeyChord(VirtualKeys.VK_J, Control: true), combatOnly)];
}
