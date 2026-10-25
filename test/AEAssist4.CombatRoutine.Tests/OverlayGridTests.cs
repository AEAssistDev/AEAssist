using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 浮层网格的两个纯函数：一行摆几个、下一个窗格摆在哪。
//
// 之所以把这两件事抽出来：ImGui 的调用本身在无头进程里连 catch 都走不到（没有 context 就是
// 进程级访问违例），所以"网格算错了吗"与"新窗格叠在别人身上了吗"只能由纯函数这一半来钉。
// 用户在界面上看到的症状是"列歪了"与"我新加的窗格不见了"——两种都不会报错、也没有日志。
public sealed class OverlayGridTests
{
    // 行数 = ceil(项数 / 每行)，列数 = min(每行, 项数) 且至少 1。
    // 0 项仍然返回 1 列：调用方拿它去算占位宽度，返回 0 就是除零。
    [Theory]
    [InlineData(0, 4, 0, 1)]
    [InlineData(1, 4, 1, 1)]
    [InlineData(4, 4, 1, 4)]
    [InlineData(5, 4, 2, 4)]
    [InlineData(9, 3, 3, 3)]
    public void SplitCountsRowsAndColumns(int itemCount, int perRow, int expectedRows, int expectedColumns)
    {
        var (rows, columns) = OverlayGrid.Split(itemCount, perRow);

        Assert.Equal(expectedRows, rows);
        Assert.Equal(expectedColumns, columns);
    }

    // 一格都没有时，新窗格落在主窗口**右侧**（不是压在面板上，也不是原点）。
    [Fact]
    public void TheFirstPaneGoesToTheRightOfTheMainWindow()
    {
        var mainPosition = new Vector2(200, 120);
        var mainSize = new Vector2(600, 400);

        var position = OverlayGrid.NextPanePosition([], mainPosition, mainSize);

        Assert.True(position.X >= mainPosition.X + mainSize.X, $"pane {position} is not right of the main window");
        Assert.Equal(mainPosition.Y, position.Y);
    }

    // 已经有两个窗格时，下一个要排到最后一个**下方**，且同一列——窗格尺寸自适应之后宿主拿不到
    // 上一格这一帧的真实高度，所以判据是"按估算高度往下走 + 不动 X"，而不是"矩形不相交"。
    // 叠在一起的表现是"只有一个窗格"，而没有任何东西提示另一个被盖住了。
    [Fact]
    public void TheNextPaneIsStackedBelowTheLastOne()
    {
        OverlayPaneLayout[] placed =
        [
            Pane("p1", 100, 100),
            Pane("p2", 316, 100),
        ];

        var position = OverlayGrid.NextPanePosition(placed, new Vector2(0, 0), new Vector2(100, 100));

        var last = placed[^1];
        Assert.Equal(last.X, position.X);
        Assert.True(position.Y > last.Y + OverlayLayoutLimits.PaneGap, $"pane {position} did not move below {last.Y}");
        Assert.Equal(OverlayGrid.BelowPane(last), position);
        // 估算高度随项数增长：一格八项必须比一格两项排得更低。
        Assert.True(OverlayGrid.EstimateHeight(Pane("dense", 0, 0, items: 8)) > OverlayGrid.EstimateHeight(Pane("sparse", 0, 0, items: 2)));
    }

    private static OverlayPaneLayout Pane(string key, float x, float y, int items = 2)
        => new(key, true, x, y, 4, 1.0, false, [.. Enumerable.Range(0, items).Select(index => $"{key}.item{index}")], []);
}
