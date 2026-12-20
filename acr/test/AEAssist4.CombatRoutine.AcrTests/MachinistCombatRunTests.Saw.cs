using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Simulation;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>飞锯的合法出手时点、团辅顺延和转场回归。</summary>
public sealed partial class MachinistCombatRunTests
{
    // 独立 CD 已进客户端排队窗也可能晚于这一拍。整备不能让填充停到未来的飞锯转好。
    [Theory]
    [InlineData(400, 400, false, ChainSaw)]
    [InlineData(400, 401, false, HeatedSplitShot)]
    [InlineData(0, 300, false, HeatedSplitShot)]
    [InlineData(400, 1_710, true, HeatedSplitShot)]
    public void SawNeverHoldsTheGcdForItsOwnRecast(int gcdMs, int sawMs, bool reassembled, uint expected)
    {
        InMachinistRotation((rotation, gcdKey, _) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is ChainSaw or SplitShot,
                s => s.CanonicalId == ChainSaw
                    ? s with { IsUsable = sawMs <= 450, CooldownRemainingMs = sawMs }
                    : s);
            var frame = SingleTargetFrame(319_800, gcdMs, states, 0);
            if (reassembled)
            {
                var player = frame.Player.ObjectId;
                frame = frame with { Statuses = new[] { new StatusSnapshot(player, Reassembled, player, 4_000, 1) } };
            }
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, gcdKey, 1);
            Assert.Equal(ResolverOutcome.Execute, result.Outcome);
            Assert.Equal(expected, states.Single(x => x.ActionKey == result.Intent.ActionKey).ResolvedId);
        });
    }

    // 团辅 2 秒后开。若下拍要打锚，或推迟后在停手前少一轮锯／掘地，就用本拍启动复唱。
    [Theory]
    [InlineData(90_000, 12_000, true, HeatedSplitShot)]
    [InlineData(90_000, 2_500, true, ChainSaw)]
    [InlineData(90_000, 12_000, false, ChainSaw)]
    [InlineData(61_000, 12_000, true, ChainSaw)]
    [InlineData(63_500, 12_000, true, ChainSaw)]
    [InlineData(66_000, 12_000, true, HeatedSplitShot)]
    [InlineData(90_000, 12_000, true, ChainSaw, 4_900)]
    public void SawDefersForSupportOnlyWithASafeNextSlot(
        int uptimeMs, int anchorMs, bool filler, uint expected, int fullMetalMs = 0)
    {
        const int at = 123_000;
        var timeline = new TimelineSchedule(250_000,
            [new TimelineSegment(at + uptimeMs, at + uptimeMs + 10_000, TimelineWindowFlags.Untargetable)],
            [], [], [new TimelineBurstWindow(125_000, 145_000, TimelineBurstMode.Allowed)]);
        InMachinistRotation((rotation, gcdKey, _) =>
        {
            foreach (var gcdMs in new[] { 400, 0 })
            {
                var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                    id => id is ChainSaw or HotShot || (id == SplitShot && filler) || (id == FullMetalField && fullMetalMs > 0),
                    s => s.CanonicalId == HotShot
                        ? s with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = gcdMs + anchorMs }
                        : s);
                var frame = SingleTargetFrame(at - gcdMs, gcdMs, states, 0) with { Party = BuildMachinistBardParty() };
                if (fullMetalMs > 0)
                {
                    var player = frame.Player.ObjectId;
                    frame = frame with
                    {
                        Statuses = new[] { new StatusSnapshot(player, FullMetalMachinist, player, gcdMs + fullMetalMs, 1) }
                    };
                }
                rotation.OnUpdate(frame, 1);
                var result = rotation.Resolve(frame, gcdKey, 1);
                Assert.Equal(ResolverOutcome.Execute, result.Outcome);
                Assert.Equal(expected, states.Single(x => x.ActionKey == result.Intent.ActionKey).ResolvedId);
            }
        }, timeline);
    }

    // 剩 61 秒时晚一拍会少打一发锯，满钻同样少一发时仍按原顺序。剩 63.5 秒则只有掘地会少一发。
    [Theory]
    [InlineData(61_000, HotShot, ChainSaw)]
    [InlineData(61_000, Drill, Drill)]
    [InlineData(63_500, Drill, ChainSaw)]
    [InlineData(66_000, Drill, Drill)]
    [InlineData(66_000, HotShot, AirAnchor)]
    public void SawProtectsAnExtraCastBeforeDowntime(int uptimeMs, uint otherTool, uint expected)
    {
        InMachinistRotation((rotation, gcdKey, _) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is ChainSaw or SplitShot || id == otherTool,
                s => s.CanonicalId == Drill ? s with { CurrentCharges = 2, MaximumCharges = 2 } : s);
            var frame = SingleTargetFrame(100_000, 400, states, 0) with
            {
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = uptimeMs + 400 },
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, gcdKey, 1);
            Assert.Equal(ResolverOutcome.Execute, result.Outcome);
            Assert.Equal(expected, states.Single(x => x.ActionKey == result.Intent.ActionKey).ResolvedId);
        });
    }

    // 第 3、4 场回场分别距飞锯转好约 20.63、23.86 秒。五发过热占三个普通 GCD 的时间。
    [Theory]
    [InlineData(300_763, 20_625, false)]
    [InlineData(297_699, 23_860, true)]
    public void SawReturnsOnFirstFreeGcdAfterTheIntermission(int startMs, int remainingMs, bool wildfire)
    {
        var trace = Run(29_000, enableBurst: true, stepMs: 25, prepare: world =>
        {
            world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = startMs });
            world.SetGauge(new JobGaugePayload(JobGaugeKind.Machinist, 1, null)
            {
                Machinist = new MachinistGauge { Heat = HeatCost }
            });
            world.PutOnRecast(SplitShot, BaseGcdMs);
            world.PutOnRecast(ChainSaw, ChainSawRecastMs - remainingMs);
            world.PutOnRecast(Wildfire, wildfire ? BurstRecastMs : 0);
            foreach (var id in new[] { BarrelStabilizer, GaussRound, Ricochet })
                world.PutOnRecast(id, 0);
        }, onFrame: (world, elapsed) => world.SetEncounter(world.Encounter with { CombatElapsedMs = startMs + elapsed }));
        var gcds = trace.Where(x => x.Kind == SimulatedActionKind.Gcd).ToArray();
        Assert.Equal(AirAnchor, gcds[0].Id);
        Assert.InRange(gcds[0].Ms, 0, 25);
        var saw = Assert.Single(gcds, x => x.Id == ChainSaw);
        Assert.Equal(5, gcds.Count(x => x.Id == BlazingShot && x.Ms < saw.Ms));
        Assert.InRange(saw.Ms, remainingMs, remainingMs + BaseGcdMs - 1);
        Assert.Equal(ChainSaw, gcds.First(x => x.Ms >= remainingMs).Id);
        Assert.Equal(Excavator, gcds.First(x => x.Ms > saw.Ms).Id);
        foreach (var (previous, next) in gcds.Zip(gcds.Skip(1)))
        {
            var duration = previous.Id == BlazingShot ? BlazingGcdMs : BaseGcdMs;
            Assert.InRange(next.Ms - previous.Ms, duration, duration + 25);
        }
    }
}
