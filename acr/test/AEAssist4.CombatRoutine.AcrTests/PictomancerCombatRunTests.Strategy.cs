using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Pictomancer;
using AEAssist4.Simulation;
using Xunit;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证绘灵策略在时间轴窗口、临期预备抢救、双目标顺劈与低等级同步下的决策契约。</summary>
public sealed partial class PictomancerCombatRunTests
{
    [Fact]
    public void TimelineFightEndSkipsLateMotifsAndDumpsInstantHits()
    {
        var timeline = new TimelineSchedule(4_500, [], [], [], []);
        var attempts = Run(100, enemyCount: 1, duration: 4_500, timeline: timeline, prepare: world =>
        {
            world.SetGauge(new(JobGaugeKind.Pictomancer, 1, null)
            {
                Pictomancer = new(0, 2, PictomancerCanvasFlags.Pom, PictomancerCreatureFlags.MadeenPortrait)
            });
            world.SetStatuses([new(world.Player.ObjectId, Monochrome, world.Player.ObjectId, int.MaxValue, 1)]);
        });

        var ids = attempts.Select(x => x.ActualId).ToArray();
        Assert.Contains(34663u, ids);
        Assert.Contains(34677u, ids);
        Assert.Contains(34670u, ids);
        Assert.DoesNotContain(34669u, ids);
        Assert.DoesNotContain(34668u, ids);
        Assert.DoesNotContain(34665u, ids);
    }

    [Fact]
    public void TimelineBurstWindowsHoldStarryMuseUntilAllowedWindow()
    {
        var timeline = new TimelineSchedule(
            40_000,
            [],
            [],
            [],
            [new TimelineBurstWindow(12_000, 35_000, TimelineBurstMode.Allowed)]);
        var attempts = Run(100, enemyCount: 1, duration: 20_000, timeline: timeline, prepare: world =>
        {
            world.SetGauge(new(JobGaugeKind.Pictomancer, 1, null)
            {
                Pictomancer = new(0, 0,
                    PictomancerCanvasFlags.Pom | PictomancerCanvasFlags.Weapon | PictomancerCanvasFlags.Landscape,
                    PictomancerCreatureFlags.None)
            });
        });

        var starry = Assert.Single(attempts, x => x.ActualId == 34675);
        Assert.InRange(starry.SubmittedAtMs, 12_000, 16_000);
    }

    [Fact]
    public void TimelineDowntimeHoldsStarryMuseUntilAfterBossReturns()
    {
        var timeline = new TimelineSchedule(
            40_000,
            [new TimelineSegment(8_000, 18_000, TimelineWindowFlags.Untargetable)],
            [],
            [],
            []);
        var attempts = Run(100, enemyCount: 1, duration: 25_000, timeline: timeline, prepare: world =>
        {
            world.SetSchedule(new FightSchedule(timeline));
            world.SetGauge(new(JobGaugeKind.Pictomancer, 1, null)
            {
                Pictomancer = new(0, 0,
                    PictomancerCanvasFlags.Pom | PictomancerCanvasFlags.Weapon | PictomancerCanvasFlags.Landscape,
                    PictomancerCreatureFlags.None)
            });
        });

        var starry = Assert.Single(attempts, x => x.ActualId == 34675);
        Assert.InRange(starry.SubmittedAtMs, 18_000, 23_000);
    }

    [Theory]
    [InlineData(PrismReady, 34681u)]
    [InlineData(RainbowReady, 34688u)]
    public void UrgentProcRescuePrioritizesExpiringProcBeforeSubtractiveFiller(uint readyStatus, uint expectedGcdId)
    {
        var attempts = Run(100, enemyCount: 1, duration: 2_500, prepare: world =>
        {
            world.SetStatuses([
                new(world.Player.ObjectId, Subtractive, world.Player.ObjectId, int.MaxValue, 3),
                new(world.Player.ObjectId, readyStatus, world.Player.ObjectId, 3_000, 1)
            ]);
        });

        var firstGcd = attempts.First(x => x.ActionKind == ActionKind.Gcd);
        Assert.Equal(expectedGcdId, firstGcd.ActualId);
    }

    [Theory]
    [InlineData(1_200, 34680u)]
    [InlineData(15_000, 34650u)]
    public void StarryKeepsAcceleratedSpellsFirstUnlessTheFinalHammerWouldExpire(int hammerMs, uint expected)
    {
        var attempts = Run(100, enemyCount: 1, duration: 2_400, prepare: world =>
        {
            var self = world.Player.ObjectId;
            world.SetStatuses([
                new(self, Starry, self, 18_000, 1),
                new(self, Inspiration, self, 18_000, 1),
                new(self, Hyperphantasia, self, 18_000, 5),
                new(self, Hammer, self, hammerMs, 1)
            ]);
        });

        Assert.Equal(expected, attempts.First(x => x.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Theory]
    [InlineData(false, 34662u)]
    [InlineData(true, 34650u)]
    public void TwoTargetCleaveUsesHolyWhenPaintIsAbundantAndRespectsAoeSwitch(bool disableAoe, uint expectedFirstGcd)
    {
        var attempts = Run(100, enemyCount: 2, duration: 2_500, disableAoe: disableAoe, prepare: world =>
        {
            world.SetGauge(new(JobGaugeKind.Pictomancer, 1, null)
            {
                Pictomancer = new(0, 2,
                    PictomancerCanvasFlags.Pom | PictomancerCanvasFlags.Weapon | PictomancerCanvasFlags.Landscape,
                    PictomancerCreatureFlags.None)
            });
        });

        var firstGcd = attempts.First(x => x.ActionKind == ActionKind.Gcd);
        Assert.Equal(expectedFirstGcd, firstGcd.ActualId);
    }
}
