using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 迷宫内普通拉怪同样满足副本绑定和进战条件，不能据此认定首领战。
public sealed class DungeonBossBattleTests
{
    [Fact]
    public void DungeonPullRequiresBossEvidenceAndRetainsItOnlyForCurrentFight()
    {
        static bool Frame(bool previous, bool boss = false, bool combat = true, bool zoning = false) =>
            MemApiCombatFrameSnapshotSource.ResolveBossBattle(true, combat, combat, zoning, ref previous, boss);

        var trash = Frame(false);
        Assert.False(trash);
        var boss = Frame(trash, boss: true);
        Assert.True(boss);
        var transition = Frame(boss);
        Assert.True(transition);
        Assert.False(Frame(transition, zoning: true));
        var ended = Frame(transition, combat: false);
        Assert.False(ended);
        Assert.False(Frame(ended));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void OtherContentPreservesDutySignal(bool? dungeon)
    {
        var active = false;
        Assert.True(MemApiCombatFrameSnapshotSource.ResolveBossBattle(dungeon, true, true, false, ref active, false));
        Assert.False(active);
        Assert.False(MemApiCombatFrameSnapshotSource.ResolveBossBattle(dungeon, false, true, false, ref active, true));
    }
}
