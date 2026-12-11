using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟世界中的倒计时随 `Advance` 推进时间，使起手倒计时锚点在离线模拟中按真实时间触发。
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
