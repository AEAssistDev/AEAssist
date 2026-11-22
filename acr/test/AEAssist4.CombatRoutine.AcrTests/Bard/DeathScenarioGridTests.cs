using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// T9：死亡做成**场景族的轴**，不是策略面的旋钮。
//
// 这一组钉三件事：
// 1. 网格覆盖 `recovery.md` 点名的三个关键采样点（窗口内剩 15 秒复活 / 窗口前 10 秒复活 /
//    贤者刚落地就死），并且三个点带关键点权重、其余格带普通权重；
// 2. 死亡只经 `FightSchedule` 的 `PlayerDead` 段注入——每格恰好一段，孪生一段都没有，
//    其余段（免疫 / 不可选中填充窗）与孪生逐位相同；这条就是"不新增搜索维度"的可测形式；
// 3. 孪生只覆盖网格格，既有三条死亡轴没有孪生（它们的轴本身就是死亡轴）。
public class DeathScenarioGridTests
{
    [Fact]
    public void GridCoversTheThreeKeySamplingPoints()
    {
        var keyPoints = DeathScenarioGrid.Cells.Where(cell => cell.KeyPoint.Length > 0).ToArray();

        Assert.Equal(3, keyPoints.Length);
        Assert.Equal(
            ["death-kp-window-tail", "death-kp-window-before", "death-kp-mages-landed"],
            keyPoints.Select(cell => cell.Name));
        Assert.Equal(
            [DeathScenarioGrid.WindowTail, DeathScenarioGrid.WindowBefore, DeathScenarioGrid.MagesLanded],
            keyPoints.Select(cell => cell.KeyPoint));

        // 复活边：10 秒（窗口内剩 15 秒）/ 115 秒（第二个窗口 125 秒前 10 秒）/ 51.3 秒（贤者落地 43.3 秒后死 8 秒）。
        Assert.Equal([10_000L, 115_000L, 51_300L], keyPoints.Select(cell => cell.ResurrectedAtMs));
        // 关键点权重与 `WindowedWeight` 同值；其余格是普通权重。
        Assert.All(DeathScenarioGrid.Cells.Where(cell => cell.KeyPoint.Length > 0),
            cell => Assert.Equal(DeathScenarioGrid.KeyPointWeight, cell.Weight));
        Assert.All(DeathScenarioGrid.Cells.Where(cell => cell.KeyPoint.Length == 0),
            cell => Assert.Equal(DeathScenarioGrid.GridWeight, cell.Weight));
    }

    [Fact]
    public void EveryCellInjectsDeathOnlyAsAPlayerDeadSegment()
    {
        foreach (var cell in DeathScenarioGrid.Cells)
        {
            var schedule = Assert.IsType<FightSchedule>(cell.Scenario.Schedule);
            var death = Assert.Single(schedule.Segments, segment => (segment.Window & FightWindow.PlayerDead) != 0);
            Assert.Equal(cell.DeathAtMs, death.StartMs);
            Assert.Equal(cell.DeathAtMs + cell.DeathWindowMs, death.EndMs);

            // 孪生：同一条轴、同一长度，只少了死亡段；填充窗与基轴一致（死亡段会把它压住的填充窗裁开，
            // 所以死亡轴里的非死亡段是"基轴段被死亡窗裁过的那几段"，不逐位等于孪生）。
            Assert.DoesNotContain(cell.Twin.Segments, segment => (segment.Window & FightWindow.PlayerDead) != 0);
            Assert.Equal(cell.LengthMs, cell.Twin.LengthMs);
            Assert.Equal(cell.LengthMs, cell.Scenario.DurationMs);
            foreach (var filler in schedule.Segments.Where(segment => (segment.Window & FightWindow.PlayerDead) == 0))
            {
                // 裁过的填充段整段落在死亡窗之外。
                Assert.True(
                    filler.EndMs <= cell.DeathAtMs || filler.StartMs >= cell.DeathAtMs + cell.DeathWindowMs,
                    filler + " overlaps the death window of " + cell.Name);
                // 且它一定是孪生里同 Window 那一段的子集。
                Assert.Contains(cell.Twin.Segments, twinSegment =>
                    twinSegment.Window == filler.Window
                    && twinSegment.StartMs <= filler.StartMs
                    && twinSegment.EndMs >= filler.EndMs);
            }
        }
    }

    [Fact]
    public void EveryCellReachesTheEvalSuiteThroughTheDeathFamily()
    {
        var suite = EpisodeScenarios.Death().Select(scenario => scenario.Name).ToArray();

        foreach (var cell in DeathScenarioGrid.Cells)
        {
            Assert.Contains(cell.Name, suite);
            // `FitnessWeight` 落进场景本体，`EpisodeScenarios.Weight` 照它取值。
            Assert.Equal(cell.Weight, cell.Scenario.FitnessWeight);
            Assert.Equal(cell.Weight, EpisodeScenarios.Weight(cell.Scenario));
        }

        Assert.Equal(DeathScenarioGrid.Cells.Count, DeathScenarioGrid.Cells.Select(cell => cell.Name).Distinct().Count());
        // 长度轴至少两条（150 秒与 240 秒），死亡时长至少有 3 / 8 / 20 秒三档。
        Assert.Contains(DeathScenarioGrid.Cells, cell => cell.LengthMs == DeathScenarioGrid.ShortAxisMs);
        Assert.Contains(DeathScenarioGrid.Cells, cell => cell.LengthMs == DeathScenarioGrid.LongAxisMs);
        var windows = DeathScenarioGrid.Cells.Select(cell => cell.DeathWindowMs).ToHashSet();
        Assert.Contains(3_000, windows);
        Assert.Contains(8_000, windows);
        Assert.Contains(20_000, windows);
    }

    [Fact]
    public void TwinOfOnlyCoversTheGridCells()
    {
        var cell = DeathScenarioGrid.Cells[0];
        var twin = DeathScenarioGrid.TwinOf(cell.Scenario);

        Assert.NotNull(twin);
        Assert.Equal(cell.Name + "-twin", twin!.Value.Name);
        Assert.Same(cell.Twin, twin.Value.Schedule);
        // 既有三条死亡轴没有同轴孪生：损失口径只覆盖网格，报告里的 `cells=` 就是按这一条算的。
        Assert.Null(DeathScenarioGrid.TwinOf(EpisodeScenarios.Death()[0]));
    }
}
