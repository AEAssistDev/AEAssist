using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// episode 跑道上的验收锚：`lindwurm` 单副本，四个爆发窗与每窗碎心箭发数必须是 3,2,1,2。
/// 跑的是生产策略的 episode 跑道（`BardPolicy.Create()` 经 `BardEpisodeRunner`），读数口径是整场 49 发 /
/// 窗内 3,2,1,2；fflogs 重放跑道（<see cref="ReplayInventoryProbe"/> + `RoutineHost`）是另一套读数，
/// 那里的策略出口是即时收益贪心，发数与窗沿都和这条不同，不能拿一条的数字判另一条。
/// 窗由账自己从团辅施放时刻推出，不读战斗轴——`lindwurm` 的轴里本来也没有 `burstWindows`。
/// </summary>
public class WindowInventoryEpisodeTests
{
    // 碎心箭的规范动作 id（与 `GeneratedFacts` 同一份）。
    private const uint HeartbreakGameId = 36_975u;

    // 研究口径 + 宿主的 boss 轴目录：`EpisodeScenarios.Selection()` 里的 `Windowed` 要求
    // 宿主先 `LoadDirectory`（与 `BurstWindowUtilizationTests` 同一套前置）。
    static WindowInventoryEpisodeTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
    }

    [Fact]
    public void LindwurmEpisode_ProducesFourWindowsAndHeartbreakShotsPassTheAcceptanceAnchor()
    {
        var scenario = EpisodeScenarios.Selection().Single(candidate => candidate.Name == "lindwurm");
        var ledger = EpisodeInventoryProbe.Run(scenario);

        Assert.True(ledger.IsReadable);
        Assert.Equal(4, ledger.WindowCount);

        // 窗区间逐位钉死：这是"团辅实际落地的时刻并集连通分量"推出来的，
        // 与战斗轴无关，也是这个功能能被对拍的那一部分。
        Assert.Equal(
            [(1_200L, 25_600L), (125_200L, 148_000L), (245_300L, 268_100L), (366_000L, 388_200L)],
            ledger.Windows.Select(window => (window.StartMs, window.EndMs)).ToArray());

        // 验收锚：每窗碎心箭发数 3,2,2,1（窗内合计 8）。窗沿跟着团辅落地时刻走，歌轴钉成硬 120 秒之后
        // 第三、四窗各前移约 2.4 秒，第二、三窗之间那一发因此从「第三窗尾」挪到「第三窗内」，合计不变。
        Assert.Equal(
            [3L, 2L, 2L, 1L],
            ledger.Windows.Select(window => window.RowOf("heartbreak-shot").UsedInside).ToArray());

        // 窗内 8 发、整场 49 发：与背景里那份实测读数一致。
        Assert.Equal(8, ledger.Windows.Sum(window => window.RowOf("heartbreak-shot").UsedInside));
        Assert.Equal(49, ledger.Casts.Count(cast => cast.GameId == HeartbreakGameId));

        // 第一窗是开打时攒满的 3 层：没有缺口，也不可咎责。
        var first = ledger.Windows[0].RowOf("heartbreak-shot");
        Assert.Equal(3, first.Arrived);
        Assert.Equal(InventoryRowKind.Full, first.Kind);
        Assert.False(first.IsAttributable);

        // 后面三窗窗头都不到 3 层，而窗间观测到的增量加起来够攒满（不是复唱约束），
        // 所以这三段缺口归"选择"：可咎责。
        for (var index = 1; index < ledger.WindowCount; index++)
        {
            var row = ledger.Windows[index].RowOf("heartbreak-shot");
            Assert.True(
                row.CapacityLowerBound >= row.Cap,
                $"window {index}: capacityLowerBound={row.CapacityLowerBound} should reach cap={row.Cap}");
            Assert.True(row.Headroom is > 0, $"window {index} should be short of heartbreak charges");
            Assert.Equal(InventoryRowKind.Headroom, row.Kind);
            Assert.True(row.IsAttributable);
        }

        // 账的自洽是可信前提：任何一行都不许出现"花掉的比长出来的多"或"到手超过上限"。
        foreach (var window in ledger.Windows)
        {
            foreach (var row in window.Rows)
                Assert.False(row.Inconsistent, $"window {window.Index} '{row.Key}' is inconsistent");
        }
    }

    [Fact]
    public void LindwurmSecondWindow_EmpyrealArrowSpendingProvesTheChargeCameBack()
    {
        // 回归（高危）：第二窗（w1）九天连箭窗头 0 发（cap=1），窗间却打出去 6 发。那 6 发都是充能刚好转好
        // 就放行的：充能取的是结算之前的读数，每一发都在转好那一刻留下一次 0 → 1 的增量（6 发 ⇒
        // increments = 6）；在结算之后采样则前后两帧都只剩 0，增量读成 0、这一行被读成 regen-capped
        // （复唱约束、不可咎责）。窗间打出 6 发本身就证明至少长出来 6 层，必须翻成 headroom（可咎责）。
        var scenario = EpisodeScenarios.Selection().Single(candidate => candidate.Name == "lindwurm");
        var ledger = EpisodeInventoryProbe.Run(scenario);

        var window = ledger.Windows[1];
        Assert.Equal(125_200, window.StartMs);

        var row = window.RowOf("empyreal-arrow");
        Assert.Equal(0, row.Arrived);
        Assert.Equal(1, row.Cap);
        Assert.Equal(6, row.Increments);
        Assert.Equal(6, row.SpentOutside);
        Assert.Equal(6, row.CapacityLowerBound);
        Assert.Equal(InventoryRowKind.Headroom, row.Kind);
        Assert.True(row.IsAttributable);
        Assert.False(row.IsRegenCapped);
        Assert.False(row.Inconsistent);
    }

    [Fact]
    public void LindwurmEpisode_EveryChargeCastReadsAtLeastOneChargeBeforeItSpends()
    {
        // 不变量：0 层打不出一发充能动作，所以按「消费之前」采样时任何一发充能动作读到的层数都必须 ≥ 1。
        // 在动作结算之后的帧上采样时，`selection/free` 的 19–20 发碎心箭里有 17–18 发读到 c = 0——按 0 层
        // 算宽度，攒层区就被读成最宽的 cap × per = 45000 ms。
        var scenario = EpisodeScenarios.Selection().Single(candidate => candidate.Name == "lindwurm");
        var ledger = EpisodeInventoryProbe.Run(scenario);

        var chargeCasts = 0;
        foreach (var resource in InventoryResourceTable.All)
        {
            if (resource.Accounting != InventoryAccounting.Charges)
                continue;

            foreach (var cast in ledger.Casts)
            {
                if (!resource.ConsumerGameIds.Contains(cast.GameId))
                    continue;

                var reading = ledger.ReadingAt(resource.Slot, resource.Cap, cast.AtMs)
                    ?? throw new InvalidOperationException(
                        $"{resource.Key} cast at {cast.AtMs} ms has no inventory sample to read c from");
                Assert.True(
                    reading.Value >= 1,
                    $"{resource.Key} cast at {cast.AtMs} ms read c = {reading.Value} before it spent: "
                    + "a charge action cannot be cast from an empty pool");
                Assert.True(
                    reading.Value <= reading.Cap,
                    $"{resource.Key} read c = {reading.Value} above cap {reading.Cap} at {cast.AtMs} ms");
                chargeCasts++;
            }
        }

        // 整场 49 发碎心箭必须都进过这条检查（不是空循环通过）。
        Assert.True(chargeCasts >= 49, $"expected the 49 heartbreak shots to be checked, checked {chargeCasts}");
    }
}
