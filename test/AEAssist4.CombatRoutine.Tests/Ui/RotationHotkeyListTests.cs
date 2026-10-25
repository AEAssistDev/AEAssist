using System.Reflection;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// "剩下的热键"那一栏：面板读的是**当前生效**的 override，并且真的接在生产代码上。
//
// 这里能断言的面只有两处：`ReadHotkey`（走真会话，纯读）与 `DrawHotkeyPage` 的 IL
// （ImGui 在没有 context 的无头进程里是进程级访问违例，连 catch 都走不到，所以只能钉接线）。
public sealed class RotationHotkeyListTests
{
    [Fact]
    public async Task ReadingAHotkeyReturnsTheOverrideNotTheDeclaredDefault()
    {
        // 面板画的是 ReadHotkey 的结果。若它读声明里的默认键，用户改完界面不跟着变——
        // 而"改了没反应"在界面上没有任何提示，只能靠这条测试发现。
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        await using var session = service.CreateSession(new(new("package"), new("rotation")),
            PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });

        var declared = session.Definition.Hotkeys.Single(hotkey => hotkey.Key == "command").DefaultChord;
        Assert.Equal(declared, session.ReadHotkey("command").Chord);

        Assert.True(session.SetHotkey("command", enabled: false, new HotkeyChord(VirtualKeys.VK_K, Shift: true)));
        Assert.Equal((false, new HotkeyChord(VirtualKeys.VK_K, Shift: true)), session.ReadHotkey("command"));
        Assert.Equal((false, default(HotkeyChord)), session.ReadHotkey("missing"));
    }

    // 那一栏的标题真的出自生产代码吗，而且是从用户面走得到的吗。删掉 `DrawHotkeyPage`、换掉标题键、
    // 或者把 `DrawUser` 里的调用删掉，这条都会红。
    // 说清楚它证明什么：用户面 → 这段绘制 → 这条 loc 键三节链条在 IL 里成立；
    // "真的画出了像素"本仓没有任何测试能证明（没有 ImGui context 时那次调用是进程级访问违例）。
    //
    // Task 7 重写了这一页的正文，所以这条跟着改成钉三件事——**页面被调到 + 标题本地化 + 每行有键位**，
    // 而不是退化成"这个函数被调用过"：`HotkeyFormatter.Format`（每行的键位）、`ReadHotkey`（读的是当前
    // 生效的键位而不是声明默认值）、`SetHotkey`（勾选框与录制都写回会话）三个调用目标各钉一处。
    [Fact]
    public void TheHotkeySectionIsReachedFromTheUserPageAndDrawsTheLocalizedTitle()
    {
        var draw = typeof(RotationPanel).GetMethod("DrawHotkeyPage", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(draw);

        var literals = IlReferenceScan.StringLiterals(draw!);
        Assert.Contains("combat.rotation_hotkeys", literals);
        // 录制中那一行的状态文案与冲突提示也接在同一段绘制里。
        Assert.Contains("combat.hotkey_recording", literals);
        Assert.Contains("combat.hotkey_conflict", literals);

        var calls = IlReferenceScan.CalledMethods(draw!);
        Assert.Contains(calls, call => call.DeclaringType == typeof(HotkeyFormatter) && call.Name == "Format");
        Assert.Contains(calls, call => call.Name == "ReadHotkey");
        Assert.Contains(calls, call => call.Name == "SetHotkey");

        var user = typeof(RotationPanel).GetMethod("DrawUser", BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(user);
        Assert.Contains(draw!, IlReferenceScan.CalledMethods(user!));
    }

    // 两份内置表都得有这条键：`App.Loc` 查不到时原样返回 key，只加一份会让另一种语言的界面
    // 把 `combat.rotation_hotkeys` 这串裸键画给用户。
    [Fact]
    public void TheHotkeySectionTitleIsLocalizedInBothBuiltInTables()
    {
        var assembly = typeof(RotationUiService).Assembly;
        foreach (var file in new[] { "en.json", "zh-cn.json" })
        {
            using var stream = assembly.GetManifestResourceStream(ResourcePaths.LocPrefix + file);
            Assert.NotNull(stream);
            using var table = JsonDocument.Parse(stream);
            var value = table.RootElement.GetProperty("combat.rotation_hotkeys").GetString();
            Assert.False(string.IsNullOrWhiteSpace(value), $"{file}: combat.rotation_hotkeys 是空值");
        }
    }

    // 迷你声明面：一条 Command 档热键（查不出控件，所以它属于"剩下的热键"那一栏）。
    private static RotationUi Definition() =>
        new([new("enabled", "demo.enabled", UiControlKind.Toggle, SettingValue.FromBool(true))],
            [new("mode", "demo.mode", UiControlKind.Select, SettingValue.FromOptionKey("a"), [new("a", "demo.a")])],
            [new("command", "demo.command", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "command"), Priority: 5)]);

}
