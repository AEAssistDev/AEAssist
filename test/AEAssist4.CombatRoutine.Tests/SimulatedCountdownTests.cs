using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 世界里的倒计时是**时间**，不是场景常量。
//
// 这条是"模拟器里也能看倒计时 15 秒开"的地基：场景只铺一个初值，之后 `Advance` 推它。
// 之前世界不动 `CountdownRemainingMs`，于是模拟器里的倒计时永远停在铺进去的那个数——
// 起手的倒计时锚点（`countdown: 1_500`）一次都到不了，`--ai-run` 的倒计时阶段只看得到"归零那一帧"。
public class SimulatedCountdownTests
{
    [Fact]
    public void TheCountdownTicksDownWithAdvanceAndStopsAtZero()
    {
        var world = new SimulatedCombatWorld();
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { InCombat = false, CountdownRemainingMs = 15_000 });

        Assert.Equal(15_000, world.Encounter.CountdownRemainingMs);

        world.Advance(1_000);
        Assert.Equal(14_000, world.Encounter.CountdownRemainingMs);

        // 跨过零点：停在 0，不变成负数（"倒计时消失"是宿主/场景的事，世界不替它决定那一刻）。
        world.Advance(20_000);
        Assert.Equal(0, world.Encounter.CountdownRemainingMs);

        // 再推也不会回到正数——倒计时不是循环的。
        world.Advance(5_000);
        Assert.Equal(0, world.Encounter.CountdownRemainingMs);
    }

    // 没有倒计时（null）时 `Advance` 不该凭空造一个 0 出来：0 与 null 是两件事
    //（"刚归零" vs "这一场没有倒计时"），起手的锚点只在有倒计时的那一侧成立。
    [Fact]
    public void WithoutACountdownAdvanceLeavesItNull()
    {
        var world = new SimulatedCombatWorld();
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { CountdownRemainingMs = null });

        world.Advance(10_000);
        Assert.Null(world.Encounter.CountdownRemainingMs);
    }
}
