using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 布局存档的 reconcile：把"磁盘上那一份"与"作者今天声明的窗格"对起来。
//
// 这组是本次最重要的网，因为它管的是**两件互相拉扯的事**：
// ①用户的改动必须原样保留（顺序、显隐、位置、锁定、透明度、每行个数）；
// ②声明变了的那些键必须静默地进出（新键追加到末尾、删掉的键消失）。
// 两边任何一头越界都没有第二道网：写错的形态不是崩溃，是"用户某天发现自己的浮层顺序乱了"
// 或者"新加的那个开关永远不出现"，而界面、日志、声明面测试一律不响。
//
// 判据的形状照 spec §6.4：存档里有、声明里没有的窗格 → 丢弃；声明里有、存档里没有的窗格 →
// 用 `OverlayPane` 的默认值新建，位置排在已有窗格下方（避免全部叠在原点）。
// 窗格尺寸不在存档里：它由内容决定（`AlwaysAutoResize`），所以这里没有宽高可 reconcile。
public sealed class OverlayLayoutReconcileTests
{
    // 新加的键不能插在中间：用户的顺序是他自己排的，宿主只往后追加。
    [Fact]
    public void AnAddedItemIsAppendedInDeclarationOrder()
    {
        var stored = Layout(Pane("p1", order: ["b", "a"]));
        var declared = new[] { Pane("p1", items: ["a", "b", "c"]) };

        var reconciled = OverlayLayoutReconcile.Apply(stored, declared, Owner);

        // 用户把 b 挪到 a 前面过，所以这里断的是"追加"而不是"等于声明序"。
        Assert.Equal(["b", "a", "c"], Assert.Single(reconciled.Panes).Order);
    }

    // 删掉的项要静默消失，而且不许把剩下的顺序挤动。
    [Fact]
    public void ARemovedItemDisappearsWithoutMovingTheRest()
    {
        var stored = Layout(Pane("p1", order: ["c", "a", "b"], hidden: ["b"]));
        var declared = new[] { Pane("p1", items: ["a", "c"]) };

        var pane = Assert.Single(OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes);

        Assert.Equal(["c", "a"], pane.Order);
        // `b` 已经不在声明里了，它在 hidden 里留着只会让"哪天 b 回来"这个假设变成幽灵状态。
        Assert.Empty(pane.Hidden);
    }

    // 用户的顺序与 hidden 列表是**用户改过的东西**，一律不动。
    [Fact]
    public void TheUsersOrderAndHiddenListSurvive()
    {
        var stored = Layout(Pane("p1", order: ["c", "b", "a"], hidden: ["b"]));
        var declared = new[] { Pane("p1", items: ["a", "b", "c"]) };

        var pane = Assert.Single(OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes);

        Assert.Equal(["c", "b", "a"], pane.Order);
        Assert.Equal(["b"], pane.Hidden);
    }

    // 新窗格拿声明里的默认值，并且**位置不能与已有的重叠**——全部落在原点的话，
    // 用户看到的是"只有一个窗格"（另一个被盖住了），而没有任何东西提示这件事。
    // 尺寸自适应之后"不重叠"的判据只能是"排到上一个下方 + 同一列"。
    [Fact]
    public void ANewPaneGetsDefaultsAndAPositionThatDoesNotOverlap()
    {
        var stored = Layout(Pane("p1", order: ["a"], x: 300, y: 120));
        var declared = new[]
        {
            Pane("p1", items: ["a"], perRow: 4),
            Pane("p2", items: ["x", "y"], perRow: 2),
        };

        var reconciled = OverlayLayoutReconcile.Apply(stored, declared, Owner);
        Assert.Equal(2, reconciled.Panes.Count);
        var first = reconciled.Panes[0];
        var second = reconciled.Panes[1];

        Assert.Equal("p2", second.PaneKey);
        // 用户对 p1 做过的改动一个都没被抹掉。
        Assert.Equal(300f, first.X);
        Assert.Equal(120f, first.Y);
        // 新窗格的每行个数来自**它自己的**声明，不是第一个窗格的。
        Assert.Equal(2, second.PerRow);
        // 首次出现全可见、不锁、不透明（spec §6.8②：上一轮的头号故障就是没人能看见它）。
        Assert.True(second.Visible);
        Assert.False(second.Locked);
        Assert.Equal(1.0, second.Alpha, 3);
        Assert.Equal(["x", "y"], second.Order);
        Assert.Empty(second.Hidden);

        Assert.Equal(OverlayGrid.BelowPane(first), new Vector2(second.X, second.Y));
    }

    // 作者删掉一个窗格（或改了 paneKey）之后，存档里那一份要跟着消失，否则它永远占着一份布局。
    [Fact]
    public void ARemovedPaneIsDropped()
    {
        var stored = Layout(Pane("p1", order: ["a"]), Pane("gone", order: ["x"]));
        var declared = new[] { Pane("p1", items: ["a"]) };

        Assert.Equal(["p1"], OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes.Select(pane => pane.PaneKey));
    }

    // 越界数值在**读取**时 clamp，不抛、也不退回默认：一个被手改坏的文件不该让你丢掉整份布局，
    // 而"退回默认"会把用户调好的其它字段一起抹掉。区间来自 spec §6.4。
    [Fact]
    public void OutOfRangeNumbersAreClampedNotRejected()
    {
        var stored = Layout(Pane(
            "p1",
            order: ["a"],
            perRow: 0,
            alpha: 0.99));
        var declared = new[] { Pane("p1", items: ["a"]) };

        var pane = Assert.Single(OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes);

        Assert.Equal(1, pane.PerRow);              // < 1 → 1
        Assert.Equal(0.99, pane.Alpha, 3);         // 已在 0.2..1.0 里：不动
    }

    // 首次加载（磁盘上什么都没有）：每个声明的窗格都要有一份默认布局，不是空列表。
    [Fact]
    public void NullStoredLayoutYieldsDefaults()
    {
        var declared = new[] { Pane("p1", items: ["a", "b"]) };

        var layout = OverlayLayoutReconcile.Apply(null, declared, Owner);

        Assert.Equal(OverlayLayoutLimits.SchemaVersion, layout.SchemaVersion);
        Assert.Equal(Owner, layout.Owner);
        Assert.Equal(0, layout.Revision);
        Assert.False(layout.Clickthrough);
        // 主色是布局文件的顶层字段（per-ACR），没存过就得有一个能看的默认值。
        Assert.Equal(3, layout.AccentColor.Length);

        var pane = Assert.Single(layout.Panes);
        Assert.Equal("p1", pane.PaneKey);
        Assert.True(pane.Visible);
        Assert.False(pane.Locked);
        Assert.Equal(1.0, pane.Alpha, 3);
        Assert.Equal(["a", "b"], pane.Order);
        Assert.Empty(pane.Hidden);
        // 第一个窗格落在默认原点；后来者按 `OverlayGrid.BelowPane` 往下排。
        Assert.Equal(OverlayLayoutLimits.DefaultOriginX, pane.X);
        Assert.Equal(OverlayLayoutLimits.DefaultOriginY, pane.Y);
    }

    // 空窗格**不能消失**：用户把每一项都藏起来是他自己的选择，而窗格一旦消失他就再也找不到
    // 把它打开的那个开关（浮层页按窗格一节一节画，没有窗格就没有那一节）。
    [Fact]
    public void APaneWithNoVisibleItemsIsStillKept()
    {
        var stored = Layout(Pane("p1", order: ["a"], hidden: ["a"]));
        var declared = new[] { Pane("p1", items: ["a"]) };

        var pane = Assert.Single(OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes);

        Assert.Equal("p1", pane.PaneKey);
        Assert.Equal(["a"], pane.Order);
        Assert.Equal(["a"], pane.Hidden);
    }

    private static readonly SettingsOwner Owner = new(new RotationIdentity(new PackageId("package"), new RotationId("rotation")));

    private static OverlayPane Pane(string key, string[] items, int perRow = 4)
        => new(key, key + ".title", OverlayPaneKind.Controls, items, perRow);

    private static OverlayPaneLayout Pane(
        string key,
        string[] order,
        string[]? hidden = null,
        float x = 40,
        float y = 40,
        int perRow = 4,
        double alpha = 1.0,
        bool visible = true,
        bool locked = false)
        => new(key, visible, x, y, perRow, alpha, locked, order, hidden ?? []);

    private static OverlayLayout Layout(params OverlayPaneLayout[] panes)
        => new(OverlayLayoutLimits.SchemaVersion, Owner, 7, panes, [0.2, 0.4, 0.6], false);
}
