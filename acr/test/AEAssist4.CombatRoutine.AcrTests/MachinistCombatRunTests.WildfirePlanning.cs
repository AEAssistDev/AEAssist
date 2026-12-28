using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>按实际动作请求验证野火留位、工具衔接和跨轮次数。</summary>
public sealed partial class MachinistCombatRunTests
{
    // 首窗相差 1 ms，第二窗不变。跨拍清层可能错过下一轮，同拍双插有余量时仍可先用双将。
    [Theory]
    [InlineData(141_188, 259_500, 16, Wildfire)]
    [InlineData(141_189, 259_500, 16, Wildfire)]
    [InlineData(141_700, 259_500, 33, Wildfire)]
    [InlineData(141_700, 259_500, 60, Wildfire)]
    [InlineData(141_700, 265_500, 16, DoubleCheck)]
    [InlineData(141_700, 259_500, 16, Wildfire, 11_000)]
    [InlineData(141_700, 265_500, 16, DoubleCheck, 11_000)]
    [InlineData(143_000, 259_500, 16, DoubleCheck, 4_900, 1_800)]
    [InlineData(143_000, 259_500, 16, DoubleCheck, 4_900, 1_500)]
    [InlineData(143_000, 259_500, 16, Wildfire, 4_900, 1_400)]
    [InlineData(143_000, 259_500, 16, DoubleCheck, 11_000, 1_800)]
    public void WildfirePlanningKeepsBothBurstsWhenDrillAndDoubleCheckCompete(
        int firstEndMs, int secondEndMs, int stepMs, uint firstAction, int drillCapMs = 4_900, int gcdMs = 900)
    {
        const int startMs = 137_804;
        const int secondStartMs = 253_212;
        var schedule = new TimelineSchedule(540_000, [], [], [], [
            new TimelineBurstWindow(126_600, firstEndMs, TimelineBurstMode.Allowed),
            new TimelineBurstWindow(secondStartMs, secondEndMs, TimelineBurstMode.Allowed),
        ]);
        var trace = Run(134_000, true, stepMs: stepMs, timeline: schedule, prepare: world =>
        {
            PrepareBurstWeave(world);
            world.PutOnRecast(Drill, 2 * DrillRecastMs - drillCapMs);
            world.PutOnRecast(GaussRound, 3 * ChargeShotRecastMs);
            world.PutOnRecast(AirAnchor, 11_000);
            world.PutOnRecast(ChainSaw, 11_000);
            world.PutOnRecast(BarrelStabilizer, 11_000);
            world.PutOnRecast(SplitShot, BaseGcdMs - gcdMs);
        }, onFrame: (world, ms) => world.SetEncounter(world.Encounter with { CombatElapsedMs = startMs + ms }));

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(" ", trace
            .Where(x => x.Ms < 13_000 || x.Ms > 115_000).Select(x => $"{x.Id}@{x.Ms}")));
        var fires = trace.Where(x => x.Id == Wildfire).ToArray();
        Assert.Equal(2, fires.Length);
        Assert.InRange(startMs + fires[0].Ms, startMs, firstEndMs - 1);
        Assert.InRange(startMs + fires[1].Ms, secondStartMs, secondEndMs - 1);
        Assert.Equal(firstAction, trace[0].Id);
        Assert.True(trace.First(x => x.Id == Drill).Ms < drillCapMs);
        foreach (var fire in fires)
            AssertFullWildfire(trace, fire.Ms);
    }

    private static void AssertFullWildfire((long Ms, uint Id, SimulatedActionKind Kind)[] trace, long startMs)
    {
        var hits = trace.Where(x => x.Kind == SimulatedActionKind.Gcd
            && x.Ms > startMs && x.Ms < startMs + WildfireDurationMs).ToArray();
        Assert.Equal(6, hits.Length);
        Assert.True(hits[^1].Ms + 200 < startMs + WildfireDurationMs);
        Assert.Equal(5, hits.Count(x => x.Id == BlazingShot));
        Assert.Single(trace, x => x.Id == Hypercharge && x.Ms > startMs && x.Ms < startMs + WildfireDurationMs);
    }
}
