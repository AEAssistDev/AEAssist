using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 布局存档 reconcile 测试：保留用户顺序、显隐、位置、锁定、透明度与每行个数，
// 静默移除已删除键、追加新键到末尾，并为新声明窗格按默认位置纵向排布（宽高由内容自适应）。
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

    // 用户的顺序与 hidden 列表是用户改过的东西，一律不动。
    [Fact]
    public void TheUsersOrderAndHiddenListSurvive()
    {
        var stored = Layout(Pane("p1", order: ["c", "b", "a"], hidden: ["b"]));
        var declared = new[] { Pane("p1", items: ["a", "b", "c"]) };

        var pane = Assert.Single(OverlayLayoutReconcile.Apply(stored, declared, Owner).Panes);

        Assert.Equal(["c", "b", "a"], pane.Order);
        Assert.Equal(["b"], pane.Hidden);
    }

    // 新窗格按声明默认值初始化，并纵向排在已有窗格下方避免在原点重叠。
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
        // 新窗格的每行个数来自它自己的声明，不是第一个窗格的。
        Assert.Equal(2, second.PerRow);
        // 首次出现全可见、不锁、透明背景（快捷栏默认只显示图标）。
        Assert.True(second.Visible);
        Assert.False(second.Locked);
        Assert.Equal(OverlayLayoutLimits.DefaultPaneAlpha, second.Alpha, 3);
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

    // 越界数值在读取时 clamp 至 `OverlayLayoutLimits` 区间，避免单个损坏字段重置整份布局。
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
        Assert.Equal(0.99, pane.Alpha, 3);         // 已在 0.0..1.0 里：不动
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
        Assert.Equal(OverlayLayoutLimits.DefaultPaneAlpha, pane.Alpha, 3);
        Assert.Equal(["a", "b"], pane.Order);
        Assert.Empty(pane.Hidden);
        // 第一个窗格落在默认原点；其余窗格按 `OverlayGrid.BelowPane` 往下排。
        Assert.Equal(OverlayLayoutLimits.DefaultOriginX, pane.X);
        Assert.Equal(OverlayLayoutLimits.DefaultOriginY, pane.Y);
    }

    // 空窗格不能被移除：用户把所有项隐藏后仍需通过该窗格所在节重新打开。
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

    [Fact]
    public void V2LayoutAutomaticallyUpgradesToV4WithDefaults()
    {
        var v2 = new OverlayLayout(
            SchemaVersion: 2,
            Owner,
            Revision: 12,
            [Pane("p1", order: ["b", "a"], x: 240, y: 180, perRow: 3, alpha: 0.75, locked: true)],
            [0.9, 0.2, 0.3],
            Clickthrough: true);

        var declared = new[] { Pane("p1", items: ["a", "b"]) };
        var upgraded = OverlayLayoutReconcile.Apply(v2, declared, Owner);

        Assert.Equal(4, upgraded.SchemaVersion);
        Assert.Equal(12, upgraded.Revision);
        Assert.True(upgraded.Clickthrough);
        Assert.Equal([0.9, 0.2, 0.3], upgraded.AccentColor);
        Assert.Equal(OverlayLayoutLimits.DefaultIconSize, upgraded.IconSize);
        Assert.Equal(OverlayLayoutLimits.DefaultPillHeight, upgraded.PillHeight);
        Assert.Equal(OverlayLayoutLimits.DefaultItemSpacing, upgraded.ItemSpacing);
        Assert.True(upgraded.HideTitleWhenLocked);
        Assert.False(upgraded.HubOpen);
        Assert.Empty(upgraded.StandalonePanels);

        var pane = Assert.Single(upgraded.Panes);
        Assert.Equal(240f, pane.X);
        Assert.Equal(180f, pane.Y);
        Assert.Equal(3, pane.PerRow);
        Assert.Equal(0.75, pane.Alpha, 3);
        Assert.True(pane.Locked);
        Assert.Equal(["b", "a"], pane.Order);
    }

    // v3 的“默认不透明”窗格升级到 v4 后改为透明背景；用户显式调过的 alpha 原样保留。
    [Fact]
    public void V3OpaquePanesMigrateToTransparentAndUserAlphaIsKept()
    {
        var v3 = new OverlayLayout(
            SchemaVersion: 3,
            Owner,
            Revision: 7,
            [Pane("p1", order: ["a"], alpha: 1.0), Pane("p2", order: ["b"], alpha: 0.6)],
            [0.2, 0.4, 0.6],
            Clickthrough: false);

        var reconciled = OverlayLayoutReconcile.Apply(
            v3,
            [Pane("p1", items: ["a"]), Pane("p2", items: ["b"])],
            Owner);

        Assert.Equal(0.0, reconciled.Panes[0].Alpha, 3);
        Assert.Equal(0.6, reconciled.Panes[1].Alpha, 3);
    }

    [Fact]
    public void V4OutOfRangeDimensionsAreClamped()
    {
        var stored = Layout(Pane("p1", order: ["a"])) with
        {
            IconSize = 999f,
            PillHeight = 5f,
            ItemSpacing = float.NaN,
        };

        var reconciled = OverlayLayoutReconcile.Apply(stored, [Pane("p1", items: ["a"])], Owner);

        Assert.Equal(OverlayLayoutLimits.MaxIconSize, reconciled.IconSize);
        Assert.Equal(OverlayLayoutLimits.MinPillHeight, reconciled.PillHeight);
        Assert.Equal(OverlayLayoutLimits.MinItemSpacing, reconciled.ItemSpacing);
    }

    [Fact]
    public void StandalonePanelsReconcilePreservesUserChangesAddsNewAndDropsRemoved()
    {
        var stored = Layout(Pane("p1", order: ["a"])) with
        {
            StandalonePanels =
            [
                new("panel.keep", PoppedOut: true, Visible: false, X: 510, Y: 220, Alpha: 0.8, Locked: true),
                new("panel.removed", PoppedOut: true, Visible: true, X: 100, Y: 100, Alpha: 1.0, Locked: false),
            ],
        };
        var declaredPanels = new StandalonePanelDescriptor[]
        {
            new("panel.keep", "title.keep", DefaultOpen: true, DefaultPoppedOut: false),
            new("panel.added", "title.added", DefaultOpen: true, DefaultPoppedOut: true),
        };

        var reconciled = OverlayLayoutReconcile.Apply(stored, [Pane("p1", items: ["a"])], Owner, declaredPanels);

        Assert.Equal(2, reconciled.StandalonePanels.Count);
        var kept = reconciled.StandalonePanels[0];
        Assert.Equal("panel.keep", kept.PanelKey);
        Assert.True(kept.PoppedOut);
        Assert.False(kept.Visible);
        Assert.Equal(510f, kept.X);
        Assert.Equal(220f, kept.Y);
        Assert.Equal(0.8, kept.Alpha, 3);
        Assert.True(kept.Locked);

        var added = reconciled.StandalonePanels[1];
        Assert.Equal("panel.added", added.PanelKey);
        Assert.True(added.PoppedOut);
        Assert.True(added.Visible);
        Assert.Equal(OverlayLayoutLimits.DefaultPanelAlpha, added.Alpha, 3);
    }

    [Fact]
    public void OverlayLayoutEditHandlesV4StyleHubAndStandalonePanels()
    {
        var initial = OverlayLayoutReconcile.Apply(null, [Pane("p1", items: ["a"])], Owner,
            [new StandalonePanelDescriptor("debug", "title.debug", DefaultOpen: true, DefaultPoppedOut: false)]);

        // 无变化返回原实例，避免冗余落盘。
        Assert.Same(initial, OverlayLayoutEdit.SetIconSize(initial, initial.IconSize));
        Assert.Same(initial, OverlayLayoutEdit.SetPillHeight(initial, initial.PillHeight));
        Assert.Same(initial, OverlayLayoutEdit.SetItemSpacing(initial, initial.ItemSpacing));
        Assert.Same(initial, OverlayLayoutEdit.SetHideTitleWhenLocked(initial, initial.HideTitleWhenLocked));
        Assert.Same(initial, OverlayLayoutEdit.SetHubOpen(initial, initial.HubOpen));
        Assert.Same(initial, OverlayLayoutEdit.UpdateStandalonePanel(initial, "missing", p => p with { Locked = true }));

        var edited = OverlayLayoutEdit.SetIconSize(initial, 100f);
        Assert.Equal(OverlayLayoutLimits.MaxIconSize, edited.IconSize);
        edited = OverlayLayoutEdit.SetPillHeight(edited, 10f);
        Assert.Equal(OverlayLayoutLimits.MinPillHeight, edited.PillHeight);
        edited = OverlayLayoutEdit.SetItemSpacing(edited, 50f);
        Assert.Equal(OverlayLayoutLimits.MaxItemSpacing, edited.ItemSpacing);
        edited = OverlayLayoutEdit.SetHideTitleWhenLocked(edited, false);
        Assert.False(edited.HideTitleWhenLocked);
        edited = OverlayLayoutEdit.SetHubOpen(edited, true);
        Assert.True(edited.HubOpen);
        edited = OverlayLayoutEdit.SetAccentColor(edited, 2.0, -1.0, 0.5);
        Assert.Equal([1.0, 0.0, 0.5], edited.AccentColor);
        edited = OverlayLayoutEdit.SetAllAlpha(edited, 0.5);
        Assert.Equal(0.5, edited.Panes[0].Alpha, 3);

        var popped = OverlayLayoutEdit.ToggleStandalonePanelPopout(edited, "debug");
        Assert.True(popped.StandalonePanels[0].PoppedOut);
        Assert.True(popped.StandalonePanels[0].Visible);

        var reset = OverlayLayoutEdit.ResetStyle(popped);
        Assert.Equal(OverlayLayoutLimits.DefaultIconSize, reset.IconSize);
        Assert.Equal(OverlayLayoutLimits.DefaultPillHeight, reset.PillHeight);
        Assert.Equal(OverlayLayoutLimits.DefaultItemSpacing, reset.ItemSpacing);
        Assert.True(reset.HideTitleWhenLocked);
        Assert.False(reset.Clickthrough);
        Assert.Equal(OverlayLayoutLimits.DefaultPaneAlpha, reset.Panes[0].Alpha, 3);
        Assert.Equal(OverlayLayoutLimits.DefaultAccentColor(), reset.AccentColor);
        // ResetStyle 不应改变 HubOpen 或 StandalonePanels 弹出态。
        Assert.True(reset.HubOpen);
        Assert.True(reset.StandalonePanels[0].PoppedOut);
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
