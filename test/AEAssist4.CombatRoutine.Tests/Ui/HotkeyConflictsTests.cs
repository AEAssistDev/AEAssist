using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键冲突提示判据：同键位仅提示不拦截（允许中间换键步骤），且包含已禁用的绑定。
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
        // 走真会话：判据必须是"当前生效的键位"，而且不读启用状态。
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

    [Fact]
    public void FindPeersMapsConflictingHotkeysAndExcludesUnbound()
    {
        var peers = HotkeyConflicts.FindPeers(new Dictionary<string, HotkeyChord>
        {
            ["a"] = new(VirtualKeys.VK_J, Control: true),
            ["b"] = new(VirtualKeys.VK_J, Control: true),
            ["c"] = new(VirtualKeys.VK_K),
            ["d"] = default,
            ["e"] = default,
        });

        Assert.Equal(["b"], peers["a"]);
        Assert.Equal(["a"], peers["b"]);
        Assert.False(peers.ContainsKey("c"));
        Assert.False(peers.ContainsKey("d"));
        Assert.False(peers.ContainsKey("e"));
    }

    [Fact]
    public void FormatConflictLabelsResolvesLocalizedPeerNames()
    {
        var hotkeys = new RotationHotkey[]
        {
            new("first", "demo.first.label", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "first")),
            new("second", "demo.second.label", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "second")),
        };

        var formatted = AcrHubWindow.FormatConflictLabels(hotkeys, ["second"], key => $"loc:{key}");
        Assert.Equal("loc:demo.second.label", formatted);
    }

    // 两条 Command 档热键（查不出控件，所以都出现在热键页上）。
    private static RotationUi Definition() =>
        new([], [], [
            new("first", "demo.first", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "first")),
            new("second", "demo.second", new(VirtualKeys.VK_K), new(BindingKind.Command, "second"))]);

}
