using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>按宿主当前帧的爆发许可、下窗预告和窗尾余量安排野火与充能。</summary>
public sealed partial class MachinistCombatRunTests
{
    // 静态表允许开爆发，实时压爆发直到下一窗。只为有预告且在 20 秒内的野火留热。
    [Theory]
    [InlineData(9_000, 10_000, false)]
    [InlineData(14_000, 15_000, false)]
    [InlineData(15_000, 10_000, false)]
    [InlineData(14_000, 20_000, false)]
    [InlineData(14_000, 20_001, true)]
    [InlineData(14_000, long.MaxValue, true)]
    [InlineData(7_500, long.MaxValue, false)]
    [InlineData(0, long.MaxValue, false)]
    public void LiveBurstReservesHeatForUpcomingWildfire(int cooldownMs, long nextWindowMs, bool useHeat)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(100_000, 180_000, TimelineBurstMode.Allowed)]);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Forbidden, 0, nextWindowMs));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire,
                state => state.CanonicalId == Wildfire && cooldownMs > 0
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = cooldownMs }
                    : state);
            var frame = SingleTargetFrame(110_000, 1_600, states, HeatCost) with { Party = BuildMachinistBardParty() };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (useHeat)
                Assert.Equal(MachinistActions.Hypercharge.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }

    // 下次允许爆发前还能转好超荷，满热时支付一次后仍有足够的热量配对野火。
    [Fact]
    public void LiveBurstSpendsCappedHeatThenPairsAtTheNextWindow()
    {
        var schedule = new TimelineSchedule(540_000, [], [], [], []);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Forbidden, 0, 82_500));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire);
            var before = SingleTargetFrame(291_090, 1_765, states, 95);
            rotation.OnUpdate(before, 1);
            Assert.Equal(ResolverOutcome.NoDecision, rotation.Resolve(before, ogcdKey, 1).Outcome);

            timeline.BurstState = new(true, TimelineBurstPolicy.Forbidden, 0, 80_000);
            var capped = SingleTargetFrame(293_590, 1_765, states, 100, gcdCycle: 11);
            rotation.OnUpdate(capped, 1);
            Assert.Equal(MachinistActions.Hypercharge.Key, rotation.Resolve(capped, ogcdKey, 1).Intent.ActionKey);

            timeline.BurstState = new(true, TimelineBurstPolicy.Allowed, 15_000, 0, 0);
            var opened = SingleTargetFrame(373_590, 900, states, 50, gcdCycle: 45);
            rotation.OnUpdate(opened, 1);
            Assert.Equal(MachinistActions.Wildfire.Key, rotation.Resolve(opened, ogcdKey, 1).Intent.ActionKey);

            timeline.BurstState = new(true, TimelineBurstPolicy.Allowed, 13_500, 0, 1_500);
            var pair = SingleTargetFrame(375_090, 1_900, states, 50, gcdCycle: 46) with
            {
                ExecutionHistory = new ExecutionHistory(new[] { Confirmed(1, MachinistActions.Wildfire, DummyId, 373_590) }),
            };
            rotation.OnUpdate(pair, 1);
            Assert.Equal(MachinistActions.Hypercharge.Key, rotation.Resolve(pair, ogcdKey, 1).Intent.ActionKey);
        }, timeline);
    }

    // 16 ms 采样下，10 秒复唱连同 180 ms 余量要等到 10,192 ms。
    // 一插清层后再等下一拍，另计 912 ms 战技和 608 ms 动作锁。
    [Theory]
    [InlineData(10_191, false, false)]
    [InlineData(10_192, false, true)]
    [InlineData(11_711, true, false)]
    [InlineData(11_712, true, true)]
    [InlineData(long.MaxValue, false, false)]
    [InlineData(80_000, false, false, 1)]
    [InlineData(80_000, false, true, 0, 1_615)]
    [InlineData(80_000, false, false, 0, 0, 3_000)]
    public void LiveBurstSpendsCappedHeatOnlyWhenReadyAgainByTheNextWindow(
        long nextMs, bool drain, bool spend, int wildfireMs = 0, int freeMs = 0, int sawMs = 0)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [], []);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Forbidden, 0, nextMs));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire
                    || (drain && id == GaussRound) || (sawMs > 0 && id == ChainSaw),
                state => state.CanonicalId switch
                {
                    GaussRound => state with { CurrentCharges = 2, MaximumCharges = 3, NextChargeRemainingMs = 22_000 },
                    Wildfire when wildfireMs > 0 => state with
                    {
                        IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = wildfireMs,
                    },
                    ChainSaw => state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = sawMs },
                    _ => state,
                });
            var frame = SingleTargetFrame(110_000, 900, states, 100);
            var player = frame.Player.ObjectId;
            frame = frame with
            {
                Party = BuildMachinistBardParty(),
                Statuses = freeMs == 0 ? default : new[] { new StatusSnapshot(player, Hypercharged, player, freeMs, 0) },
                ExecutionWindow = frame.ExecutionWindow with
                {
                    WeaveLockBudgetMs = 600, EstimatedLatencyMs = 80, SafetyMarginMs = 100,
                },
            };
            rotation.OnUpdate(SingleTargetFrame(109_984, 916, states, 100), 1);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (spend)
                Assert.Equal(drain ? MachinistActions.Gauss.Key : MachinistActions.Hypercharge.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }

    // 野火在两窗之间转好，按实际能出手的下一窗留热。
    [Theory]
    [InlineData(11_000, false)]
    [InlineData(20_000, false)]
    [InlineData(20_001, true)]
    public void LiveBurstPoolsHeatWhenWildfireRecoversBetweenWindows(int nextMs, bool spend)
    {
        const int now = 110_000;
        var schedule = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(now + nextMs, now + 26_000, TimelineBurstMode.Allowed),
             new TimelineBurstWindow(100_000, now + 3_000, TimelineBurstMode.Allowed)]);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire,
                state => state.CanonicalId == Wildfire
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = 9_000 }
                    : state);
            var frame = SingleTargetFrame(now, 1_600, states, HeatCost) with { Party = BuildMachinistBardParty() };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (spend)
                Assert.Equal(MachinistActions.Hypercharge.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, 3_000, 0, 10_000)));
    }

    // 允许窗不足以等到双插末尾时，先交野火。窗口足够则仍可等到晚插。
    [Theory]
    [InlineData(250, true)]
    [InlineData(1_000, false)]
    public void LiveBurstKeepsWildfireInsideTheCurrentWindow(int remainingMs, bool immediate)
    {
        var schedule = new TimelineSchedule(60_000, [], [], [],
            [new TimelineBurstWindow(0, 60_000, TimelineBurstMode.Allowed)]);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, remainingMs, 0, 1_500));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Wildfire or Hypercharge or HeatBlast or SplitShot);
            for (var elapsed = 0; elapsed < remainingMs; elapsed += 16)
            {
                timeline.BurstState = new(true, TimelineBurstPolicy.Allowed, remainingMs - elapsed, 0, 1_500 + elapsed);
                var frame = SingleTargetFrame(1_500 + elapsed, 1_800 - elapsed, states, HeatCost, gcdCycle: 3);
                rotation.OnUpdate(frame, 1);
                var result = rotation.Resolve(frame, ogcdKey, 1);
                if (result.Outcome == ResolverOutcome.NoDecision)
                    continue;
                Assert.Equal(MachinistActions.Wildfire.Key, result.Intent.ActionKey);
                Assert.Equal(immediate, elapsed == 0);
                return;
            }
            Assert.Fail("Wildfire missed the live burst window.");
        }, timeline);
    }

    // 先召人偶防溢电或使用枪管时，野火最早要等 800 ms 才能在后半窗插入。
    [Theory]
    [InlineData(800, true, true)]
    [InlineData(801, true, false)]
    [InlineData(800, false, true)]
    [InlineData(801, false, false)]
    public void LiveBurstKeepsTheLastWildfireWeaveAheadOfQueenOrBarrel(int remainingMs, bool queen, bool wildfire)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(100_000, 180_000, TimelineBurstMode.Allowed)]);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, remainingMs, 0, 20_000));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Wildfire or Hypercharge or HeatBlast or SplitShot or CleanShot
                    || id == (queen ? RookAutoturret : BarrelStabilizer));
            var frame = SingleTargetFrame(120_000, 1_800, states, HeatCost);
            frame = frame with
            {
                Player = frame.Player with { Combo = new ComboSnapshot(HeatedSlugShot, 20_000) },
                JobGauge = new JobGaugePayload(JobGaugeKind.Machinist, 1, null)
                {
                    Machinist = new MachinistGauge { Battery = GaugeMax, Heat = HeatCost }
                },
                ExecutionWindow = frame.ExecutionWindow with { WeaveLockBudgetMs = 600 }
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            var other = queen ? MachinistActions.Robot : MachinistActions.Barrel;
            Assert.Equal(wildfire ? MachinistActions.Wildfire.Key : other.Key, result.Intent.ActionKey);
        }, timeline);
    }

    // 第二次野火在 257,804 ms 转好。若再等一拍就会错过窗口或无法结算，应立即开野火。
    [Theory]
    [InlineData(258_300, 540_000, true)]
    [InlineData(258_300, 540_000, true, GaussRound)]
    [InlineData(258_300, 540_000, true, BarrelStabilizer)]
    [InlineData(270_000, 269_000, true)]
    [InlineData(270_000, 540_000, false)]
    public void DrillPlanDoesNotSpendTheNextWildfireForOneCharge(
        int nextEndMs, int fightEndMs, bool fireNow, uint other = 0)
    {
        var schedule = new TimelineSchedule(fightEndMs, [], [], [], [
            new TimelineBurstWindow(126_600, 141_700, TimelineBurstMode.Allowed),
            new TimelineBurstWindow(253_212, nextEndMs, TimelineBurstMode.Allowed),
        ]);
        AssertDrillDeferral(new MachinistLiveTimeline(schedule), fireNow, other);
    }

    // 第二轮两种时序都能打。第三轮只够早开的野火，除非第二轮开窗时两者都已转好。
    [Theory]
    [InlineData(253_212, 378_300, true)]
    [InlineData(253_212, 381_204, true)]
    [InlineData(253_212, 381_205, false)]
    [InlineData(259_000, 379_000, false)]
    [InlineData(259_000, 379_001, true)]
    [InlineData(262_000, 382_100, false)]
    public void DrillPlanChecksLaterWindowsUntilTheRecastsCoincide(int secondStartMs, int thirdEndMs, bool fireNow)
    {
        var schedule = new TimelineSchedule(540_000, [], [], [], [
            new TimelineBurstWindow(373_000, thirdEndMs, TimelineBurstMode.Allowed),
            new TimelineBurstWindow(126_600, 141_700, TimelineBurstMode.Allowed),
            new TimelineBurstWindow(secondStartMs, 270_000, TimelineBurstMode.Allowed),
        ]);
        AssertDrillDeferral(new MachinistLiveTimeline(schedule), fireNow);
    }

    [Fact]
    public void DrillPlanRespectsAFutureHoldEvenWithoutExplicitOpenWindows()
    {
        var schedule = new TimelineSchedule(540_000, [], [], [], [
            new TimelineBurstWindow(378_300, 390_000, TimelineBurstMode.Forbidden),
        ]);
        AssertDrillDeferral(new MachinistLiveTimeline(schedule), fireNow: true);
    }

    [Fact]
    public void DrillPlanKeepsWildfireWhenNextPhaseTimingIsUnknown()
    {
        var graph = new TimelinePhaseGraph("p3", [new TimelinePhase("p3", null, null, [], [], [], [])]);
        var schedule = new TimelineSchedule(540_000, [], [], [], [], [], graph);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, 5_000, 0, 10_000));
        AssertDrillDeferral(timeline, fireNow: true);
    }

    private static void AssertDrillDeferral(ICombatTimeline timeline, bool fireNow, uint other = 0)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Wildfire or Hypercharge or HeatBlast or Drill or SplitShot || id == other,
                state => state.CanonicalId switch
                {
                    Drill => state with { CurrentCharges = 1, MaximumCharges = 2, NextChargeRemainingMs = 4_900 },
                    GaussRound => state with { CurrentCharges = 3, MaximumCharges = 3 },
                    _ => state,
                });
            var frame = SingleTargetFrame(137_804, 900, states, HeatCost);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (fireNow)
                Assert.Equal(MachinistActions.Wildfire.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }

    // 本拍还剩 900 ms，先钻头再晚插野火要看 3.4 秒后的许可，窗口右端点已禁止爆发。
    [Theory]
    [InlineData(500, true)]
    [InlineData(3_400, true)]
    [InlineData(3_401, false)]
    [InlineData(6_000, false)]
    public void LiveBurstOnlyDefersWildfireForDrillWhenThePairStillFits(int remainingMs, bool useWildfire)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(100_000, 180_000, TimelineBurstMode.Allowed)]);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, remainingMs, 0, 20_000));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Wildfire or Hypercharge or HeatBlast or Drill or SplitShot,
                state => state.CanonicalId == Drill
                    ? state with { CurrentCharges = 1, MaximumCharges = 2, NextChargeRemainingMs = 4_900 }
                    : state);
            var frame = SingleTargetFrame(120_000, 900, states, HeatCost);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (useWildfire)
                Assert.Equal(MachinistActions.Wildfire.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }

    // GCD 在 400 ms 后执行。若到时已关窗，钻头可以留给下一拍的易伤，不用为野火腾出整段过热。
    [Theory]
    [InlineData(400, false)]
    [InlineData(401, true)]
    public void LiveBurstChecksWildfirePermissionAtTheQueuedWeaponskill(int remainingMs, bool drill)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(100_000, 180_000, TimelineBurstMode.Allowed)]);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Allowed, remainingMs, 0, 20_000));
        InMachinistRotation((rotation, gcdKey, _) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Wildfire or Hypercharge or HeatBlast or Drill or SplitShot,
                state => state.CanonicalId == Drill
                    ? state with { CurrentCharges = 1, MaximumCharges = 2, NextChargeRemainingMs = 6_400 }
                    : state);
            var frame = SingleTargetFrame(120_000, 400, states, HeatCost) with
            {
                WorldHints = new WorldHints { IsAvailable = true, NextVulnerableInMs = 2_900, NextVulnerableEndInMs = 22_900 }
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, gcdKey, 1);
            Assert.Equal(drill ? MachinistActions.Drill.Key : MachinistActions.Split.Key, result.Intent.ActionKey);
        }, timeline);
    }

    [Theory]
    [InlineData(35_000, false)]
    [InlineData(45_001, true)]
    public void LiveBurstPoolsTheLastChargeForAnnouncedSupport(int nextWindowMs, bool spend)
    {
        var schedule = new TimelineSchedule(240_000, [], [], [], []);
        var timeline = new MachinistLiveTimeline(schedule, new(true, TimelineBurstPolicy.Forbidden, 0, nextWindowMs));
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is GaussRound or SplitShot,
                state => state.CanonicalId == GaussRound
                    ? state with { CurrentCharges = 1, MaximumCharges = 3, NextChargeRemainingMs = 22_000 }
                    : state);
            var frame = SingleTargetFrame(110_000, 1_600, states, 0);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (spend)
                Assert.Equal(MachinistActions.Gauss.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }
}
