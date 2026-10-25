using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 浮层设置页的编辑动作：改一个窗格、全部显隐、重置位置。
//
// 这三件事都是**纯函数**，理由与 `DefaultsReset` / `OrderedListEdit` 那两个一样：
// "按钮点了到底改了什么"在无头进程里没法从 ImGui 观察（没有 context 就是进程级访问违例），
// 所以钉行为的网只能是纯函数这一半。
//
// 另一半是"只改被点名的那一格"：设置页按窗格一节一节画，任何一处"顺手改了全部"在界面上
// 完全看不出来——用户只会觉得"我改 A，B 也跟着变了"，然后再也调不回来。
public sealed class OverlayLayoutEditTests
{
    [Fact]
    public void UpdateTouchesOnlyTheNamedPane()
    {
        var layout = Layout(Pane("p1", x: 10), Pane("p2", x: 20));

        var edited = OverlayLayoutEdit.Update(layout, "p2", pane => pane with { Locked = true, X = 99 });

        Assert.Equal(10f, edited.Panes[0].X);
        Assert.False(edited.Panes[0].Locked);
        Assert.Equal(99f, edited.Panes[1].X);
        Assert.True(edited.Panes[1].Locked);
        // 顶层字段与另一格原样不动。
        Assert.Equal(layout.AccentColor, edited.AccentColor);
        Assert.False(edited.Clickthrough);
    }

    [Fact]
    public void SetAllVisibleFlipsEveryPane()
    {
        var layout = Layout(Pane("p1", visible: true), Pane("p2", visible: false));

        var hidden = OverlayLayoutEdit.SetAllVisible(layout, false);
        Assert.All(hidden.Panes, pane => Assert.False(pane.Visible));

        var shown = OverlayLayoutEdit.SetAllVisible(hidden, true);
        Assert.All(shown.Panes, pane => Assert.True(pane.Visible));
    }

    // 全局那一节的"不透明度"滑杆一次改所有窗格：它是 per-ACR 的全局外观，存档里却是每格一份
    // （透明度确实可以逐格调）。全局滑杆是"一次改全部"，不是第二份权威。
    [Fact]
    public void SetAllAlphaChangesEveryPane()
    {
        var layout = Layout(Pane("p1"), Pane("p2"));

        var edited = OverlayLayoutEdit.SetAllAlpha(layout, 0.6);

        Assert.All(edited.Panes, pane => Assert.Equal(0.6, pane.Alpha, 3));
        // 越界的值走与 reconcile 同一个区间（手改的文件与滑杆的下限是同一条判据）。
        Assert.All(OverlayLayoutEdit.SetAllAlpha(layout, 9).Panes, pane => Assert.Equal(1.0, pane.Alpha, 3));
        Assert.All(OverlayLayoutEdit.SetAllAlpha(layout, -1).Panes, pane => Assert.Equal(0.2, pane.Alpha, 3));
    }

    [Fact]
    public void RecentreOnlyMovesTheNamedPane()
    {
        var layout = Layout(Pane("p1", x: 10, y: 10), Pane("p2", x: 20, y: 20));

        var edited = OverlayLayoutEdit.Recentre(layout, "p1", new Vector2(400, 300));

        Assert.Equal(400f, edited.Panes[0].X);
        Assert.Equal(300f, edited.Panes[0].Y);
        Assert.Equal(20f, edited.Panes[1].X);
        Assert.Equal(20f, edited.Panes[1].Y);
    }

    // 未知的窗格键：一个字段都不许动，而且**那个回调一次都不许被调**——
    // 被调了却丢掉结果的写法看起来一样，直到回调里带副作用（现在的调用方就会顺手算位置）。
    [Fact]
    public void AnUnknownPaneKeyChangesNothing()
    {
        var layout = Layout(Pane("p1", x: 10));

        var edited = OverlayLayoutEdit.Update(layout, "no-such-pane", _ => throw new InvalidOperationException("change must not run"));

        Assert.Same(layout, edited);
        Assert.Same(layout, OverlayLayoutEdit.Recentre(layout, "no-such-pane", new Vector2(1, 2)));
    }

    private static readonly SettingsOwner Owner = new(new RotationIdentity(new PackageId("package"), new RotationId("rotation")));

    private static OverlayPaneLayout Pane(string key, float x = 40, float y = 40, bool visible = true)
        => new(key, visible, x, y, 4, 1.0, false, [key + ".a", key + ".b"], []);

    private static OverlayLayout Layout(params OverlayPaneLayout[] panes)
        => new(OverlayLayoutLimits.SchemaVersion, Owner, 3, panes, [0.2, 0.4, 0.6], false);
}
