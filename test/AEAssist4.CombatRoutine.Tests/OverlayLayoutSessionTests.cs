using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 布局存档接进会话的那一半：第五个 `AtomicJsonStore` 真的能写出去、也真的能读回来。
//
// 这几条不是"再测一遍 reconcile"——它们盯的是 `IReadOnlyList<string>` 这类集合经过
// `System.Text.Json` 往返之后还是不是同一个东西。读不回来的失败形态特别隐蔽：加载走"文件坏了"
// 那条路退到默认值，用户看到的是**布局被重置**，没有任何异常、日志或测试会红。
public sealed class OverlayLayoutSessionTests
{
    // 用户在设置页改过的东西（位置、每行个数、藏起来的项、主色、穿透、透明度）必须跨一次重载还在。
    [Fact]
    public async Task ALayoutSurvivesAReload()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();

        var session = service.CreateSession(Identity, PackageSessionKey.Create("overlay-layout"), directory.Path, Definition(), new HashSet<string>());
        try
        {
            var edited = OverlayLayoutEdit.Update(session.OverlayLayout, "pane.a",
                pane => pane with { X = 320, Y = 48, PerRow = 2, Hidden = ["a"] });
            edited = OverlayLayoutEdit.SetAllAlpha(edited, 0.6);
            edited = edited with { AccentColor = [0.1, 0.2, 0.3], Clickthrough = true };
            Assert.True(session.ApplyOverlayLayout(edited));
        }
        finally
        {
            await session.DisposeAsync();
        }

        await using var reloaded = service.CreateSession(Identity, PackageSessionKey.Create("overlay-layout"), directory.Path, Definition(), new HashSet<string>());
        var layout = await WaitForLayout(reloaded, candidate => Math.Abs(candidate.AccentColor[0] - 0.1) < 1e-9);

        Assert.True(layout.Clickthrough);
        var pane = layout.Panes[0];
        Assert.Equal("pane.a", pane.PaneKey);
        Assert.Equal(320f, pane.X);
        Assert.Equal(48f, pane.Y);
        Assert.Equal(2, pane.PerRow);
        Assert.Equal(0.6, pane.Alpha, 3);
        // 集合字段是往返里最容易丢的那一类：丢了几条、顺序变了、或者变成 null。
        Assert.Equal(["a", "b"], pane.Order);
        Assert.Equal(["a"], pane.Hidden);
        // 第二格没被改过，但它也得跟着全局透明度一起变。
        Assert.Equal(0.6, layout.Panes[1].Alpha, 3);
        Assert.Empty(layout.Panes[1].Hidden);
    }

    // 没有布局文件、也没有旧值可迁：每格按声明默认值出现（全可见、不锁、不透明），
    // 且第二格的位置不与第一格重叠。
    [Fact]
    public async Task AFreshDirectoryStartsFromThePaneDefaults()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        await using var session = service.CreateSession(Identity, PackageSessionKey.Create("overlay-fresh"), directory.Path, Definition(), new HashSet<string>());

        var layout = session.OverlayLayout;

        Assert.Equal(2, layout.Panes.Count);
        Assert.All(layout.Panes, pane =>
        {
            Assert.True(pane.Visible);
            Assert.False(pane.Locked);
            Assert.Equal(OverlayLayoutLimits.DefaultPaneAlpha, pane.Alpha, 3);
        });
        Assert.False(layout.Clickthrough);
        // 第二格往下排（尺寸自适应之后判据是纵向错开，不再是比较 X）。
        Assert.NotEqual(layout.Panes[0].Y, layout.Panes[1].Y);
    }

    // 会话**真的**走了合成，而不是"`SynthesizePanes` 自己有一条单测，所以它一定被调用"。
    //
    // 这一条只能钉在会话层：函数层的网（`OverlayPaneContractTests.EmptyPanesSynthesizeTwoPanes`）直接调
    // `SynthesizePanes`，所以它对"构造函数里那一行有没有接线"完全瞎——把 `Panes = SynthesizePanes(Definition)`
    // 换成 `Panes = Definition.Panes`，函数单测照样全绿，而线上"不声明窗格的 ACR"从此一格浮层都没有
    // （浮层开着、界面上一片空白，正是用户抱怨过的那个形态）。变异法实测见 task-9-11-report.md 的 fix round 1。
    [Fact]
    public async Task ASessionWithoutDeclaredPanesSynthesizesTheTwoDefaultPanes()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        await using var session = service.CreateSession(
            Identity,
            PackageSessionKey.Create("overlay-synthesized"),
            directory.Path,
            DefinitionWithoutPanes(),
            new HashSet<string> { "command" });

        Assert.Equal(2, session.Panes.Count);
        var controls = session.Panes[0];
        var hotkeys = session.Panes[1];

        Assert.Equal(RotationUiService.SynthesizedControlsPaneKey, controls.Key);
        Assert.Equal(RotationUiService.SynthesizedHotkeysPaneKey, hotkeys.Key);
        Assert.Equal(OverlayPaneKind.Controls, controls.Kind);
        Assert.Equal(OverlayPaneKind.Hotkeys, hotkeys.Kind);
        // Controls 窗**只**收 Toggle：同一声明里的 Slider 与 Button 一个都不许出现。
        Assert.Equal(["a", "b"], controls.ItemKeys);
        // Hotkeys 窗收全部热键，顺序即声明序。
        Assert.Equal(["fire", "burst"], hotkeys.ItemKeys);
        // 合成出来的那两格才是浮层真正要画的东西：布局里也必须是这两格（不是一份没人用的声明）。
        Assert.Equal(2, session.OverlayLayout.Panes.Count);
        Assert.Equal(controls.Key, session.OverlayLayout.Panes[0].PaneKey);
        Assert.Equal(hotkeys.Key, session.OverlayLayout.Panes[1].PaneKey);
    }

    // 反向那一条：声明了窗格的会话**原样**用作者那两份——不合成、也不追加。
    // 两条一起才钉住"合成只在空的时候发生"；单有上面那条的话，一个"永远合成并接在作者窗格后面"的
    // 实现也能让它全绿，而那种实现会让作者声明的窗格在浮层上出现两遍。
    [Fact]
    public async Task ASessionWithDeclaredPanesUsesThemVerbatim()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        await using var session = service.CreateSession(
            Identity,
            PackageSessionKey.Create("overlay-declared"),
            directory.Path,
            Definition(),
            new HashSet<string>());

        Assert.Equal(2, session.Panes.Count);
        Assert.Equal("pane.a", session.Panes[0].Key);
        Assert.Equal("pane.b", session.Panes[1].Key);
        Assert.NotEqual(RotationUiService.SynthesizedControlsPaneKey, session.Panes[0].Key);
        Assert.NotEqual(RotationUiService.SynthesizedHotkeysPaneKey, session.Panes[1].Key);
        // 作者写的东西逐项原样在（标题、类别、项表），合成没有改动它们。
        Assert.Equal("pane.a.title", session.Panes[0].TitleKey);
        Assert.Equal(string.Empty, session.Panes[1].TitleKey);
        Assert.Equal(OverlayPaneKind.Controls, session.Panes[0].Kind);
        Assert.Equal(["a", "b"], session.Panes[0].ItemKeys);
        Assert.Equal(["b"], session.Panes[1].ItemKeys);
        Assert.Equal(2, session.OverlayLayout.Panes.Count);
    }

    private static readonly RotationIdentity Identity = new(new PackageId("package"), new RotationId("rotation"));

    // 两份窗格、两个开关。窗格是具名 init，所以这里也只能写在对象初始化器里（与作者侧写法一致）。
    private static RotationUi Definition()
        => new(
            [
                new("a", "a", UiControlKind.Toggle, SettingValue.FromBool(true)),
                new("b", "b", UiControlKind.Toggle, SettingValue.FromBool(false)),
            ],
            [],
            [])
        {
            Panes =
            [
                new OverlayPane("pane.a", "pane.a.title", OverlayPaneKind.Controls, ["a", "b"]),
                new OverlayPane("pane.b", string.Empty, OverlayPaneKind.Controls, ["b"]),
            ],
        };

    // 一份**不声明**窗格的 `RotationUi`：两个 Toggle、一个 Slider、一个 Button、两个热键。
    // Slider 与 Button 是故意放的——合成窗只收 `Toggle`，它们出现在 `ItemKeys` 里就说明判据松了。
    // 位置参数顺序是 (Controls, Settings, Hotkeys)，别按"控件/热键"的直觉写。
    private static RotationUi DefinitionWithoutPanes()
        => new(
            [
                new("a", "a", UiControlKind.Toggle, SettingValue.FromBool(true)),
                new("b", "b", UiControlKind.Toggle, SettingValue.FromBool(false)),
                new("potency", "potency", UiControlKind.Slider, SettingValue.FromFiniteDouble(5), Minimum: 0, Maximum: 10),
                new("run", "run", UiControlKind.Button, Binding: new(BindingKind.Command, "command")),
            ],
            [],
            [
                new("fire", "fire", new HotkeyChord(66), new Binding(BindingKind.Command, "command")),
                new("burst", "burst", new HotkeyChord(70), new Binding(BindingKind.Command, "command")),
            ]);

    // 加载是异步的（`AtomicJsonStore.LoadAsync`），第一帧 `PublishFrame` 通常还没落地。
    // 等到判据成立或者超时——超时就拿最后一份快照去断言，失败消息里看得出是"没读回来"。
    private static async Task<OverlayLayout> WaitForLayout(IRotationUiSession session, Func<OverlayLayout, bool> reached)
    {
        var layout = session.OverlayLayout;
        for (var attempt = 0; attempt < 200 && !reached(layout); attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            session.PublishFrame();
            layout = session.OverlayLayout;
        }
        return layout;
    }

}
