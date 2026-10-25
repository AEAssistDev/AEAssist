using AEAssist4.CombatRoutine.Ui;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 有序列表的移动语义。判据是"越界一律不动"，而不是"尽量纠正"——
// 界面上按钮的可用性由同一个判据决定，两边必须同源，否则会出现"按钮亮着但点了没反应"。
public sealed class OrderedListEditTests
{
    private static readonly string[] Items = ["wanderer", "mage", "army"];

    [Fact]
    public void MovingUpSwapsWithThePreviousItem() => Assert.Equal(["mage", "wanderer", "army"], OrderedListEdit.Move(Items, 1, 0));

    [Fact]
    public void MovingDownSwapsWithTheNextItem() => Assert.Equal(["wanderer", "army", "mage"], OrderedListEdit.Move(Items, 1, 2));

    [Fact]
    public void ARemovalKeepsTheRemainingOrder() => Assert.Equal(["wanderer", "army"], OrderedListEdit.Remove(Items, 1));

    [Theory]
    [InlineData(0, -1)]   // 第一项再上移：算出来是 -1，**不是**移除
    [InlineData(2, 3)]    // 最后一项再下移
    [InlineData(3, 2)]    // from 越界
    [InlineData(-1, 0)]   // from 负数
    [InlineData(1, 1)]    // 原地
    [InlineData(0, 2)]    // 跨项移动（只做相邻交换）
    public void IllegalMovesReturnNullSoNothingChanges(int from, int to) => Assert.Null(OrderedListEdit.Move(Items, from, to));

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void RemovingAnOutOfRangeIndexChangesNothing(int index) => Assert.Null(OrderedListEdit.Remove(Items, index));
}
