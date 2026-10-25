using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键冲突提示的判据：**同一个 chord 的两条都要标出来**，而且是"提示"不是"拦截"。
//
// 为什么只提示：硬拒绝会让"先把 A 改成 B、再把 B 改成 C"这种换键顺序变得不可能——中间那一步永远撞车。
// 为什么禁用的也要算：按启用与否过滤会把冲突藏起来，用户看到的是"某天某个热键突然没反应"
// （同一个键位上真正派发哪一条由优先级与声明序决定），而界面上看不出原因。
public sealed class HotkeyConflictsTests
{
    [Fact]
    public void TwoHotkeysOnTheSameChordAreBothReported()
    {
        var conflicts = HotkeyConflicts.Find(new Dictionary<string, HotkeyChord>
        {
            ["a"] = new(VirtualKeys.VK_J, Control: true),
            ["b"] = new(VirtualKeys.VK_J, Control: true),
            ["c"] = new(VirtualKeys.VK_K),
        });

        // 两条都要标：只标一条等于没说，用户不知道该动哪一个。
        Assert.Contains("a", conflicts);
        Assert.Contains("b", conflicts);
        Assert.DoesNotContain("c", conflicts);
        Assert.Equal(2, conflicts.Count);
    }

    [Fact]
    public void DifferentModifiersAreNotAConflict()
    {
        // 修饰键不同就是不同的和弦：Ctrl+J 与 Shift+J 可以同时存在，按得出来也分得清。
        var conflicts = HotkeyConflicts.Find(new Dictionary<string, HotkeyChord>
        {
            ["plain"] = new(VirtualKeys.VK_J),
            ["ctrl"] = new(VirtualKeys.VK_J, Control: true),
            ["shift"] = new(VirtualKeys.VK_J, Shift: true),
            ["ctrl-shift"] = new(VirtualKeys.VK_J, Control: true, Shift: true),
        });

        Assert.Empty(conflicts);
    }

    [Fact]
    public async Task DisabledHotkeysStillConflict()
    {
        // 走真会话：判据必须是"当前生效的键位"，而且**不读启用状态**。
        using var directory = new TemporaryDirectory();
        var ui = new RotationUiService();
        await using var session = ui.CreateSession(new(new("package"), new("rotation")),
            PackageSessionKey.Create("conflicts"), directory.Path, Definition(), new HashSet<string> { "first", "second" });

        // 第二条改成与第一条同键位，并且禁用掉。
        Assert.True(session.SetHotkey("second", enabled: false, new HotkeyChord(VirtualKeys.VK_J, Control: true)));

        var conflicts = HotkeyConflicts.Find(session.Definition.Hotkeys, session);
        Assert.Contains("first", conflicts);
        Assert.Contains("second", conflicts);
    }

    [Fact]
    public void UnboundHotkeysAreNotAConflict()
    {
        // 没设主键的两条不是"共用一个和弦"，而是"都还没设"：把它们标成冲突就是一条永远消不掉的警告。
        var conflicts = HotkeyConflicts.Find(new Dictionary<string, HotkeyChord>
        {
            ["a"] = default,
            ["b"] = default,
        });

        Assert.Empty(conflicts);
    }

    // 两条 Command 档热键（查不出控件，所以都出现在热键页上）。
    private static RotationUi Definition() =>
        new([], [], [
            new("first", "demo.first", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "first")),
            new("second", "demo.second", new(VirtualKeys.VK_K), new(BindingKind.Command, "second"))]);

}
