using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Simulation;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>实机野火冷却、免费超荷与过热尾发事件顺序的回归。</summary>
public sealed partial class MachinistCombatRunTests
{
    // 第六场 06:29.238，野火还差约 902 ms，免费超荷约剩 1615 ms。
    [Theory]
    [InlineData(902, 55, true, false)]
    [InlineData(null, 100, true, false)]
    [InlineData(0, 100, true, false)]
    [InlineData(1, 100, true, false)]
    [InlineData(7_499, 100, true, false)]
    [InlineData(7_500, 100, true, false)]
    [InlineData(7_501, 100, true, true)]
    [InlineData(902, 55, false, true)]
    public void ExpiringFreeHeatRespectsRawWildfireCooldown(int? cooldownMs, byte heat, bool unlocked, bool expectHeat)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire,
                state => state.CanonicalId == Wildfire
                    ? state with
                    {
                        IsUnlocked = unlocked, IsUsable = false, IsOffCooldown = cooldownMs is null or 0,
                        CooldownRemainingMs = cooldownMs,
                    }
                    : state);
            var player = SimulatedPlayer.Default.ObjectId;
            var frame = SingleTargetFrame(389_238, 2_048, states, heat) with
            {
                Statuses = new[] { new StatusSnapshot(player, Hypercharged, player, 1_615, 0) },
            };
            Assert.True(frame.ExecutionWindow.CanSubmitOgcd);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (expectHeat)
                Assert.Equal(MachinistActions.Hypercharge.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        });
    }

    // 野火占晚插时，免费超荷须撑过下一发战技的锁；连击产热可在这段时间补足 50 热。
    [Theory]
    [InlineData(20, 992, 559, false)]
    [InlineData(40, 992, 559, false)]
    [InlineData(45, 992, 559, true)]
    [InlineData(45, 992, 559, false, true)]
    [InlineData(50, 992, 559, true)]
    [InlineData(55, 992, 559, true)]
    [InlineData(20, 992, 1_591, false)]
    [InlineData(20, 992, 1_592, false)]
    [InlineData(20, 992, 1_593, true)]
    [InlineData(20, 1_600, 599, false)]
    [InlineData(20, 1_600, 600, false)]
    [InlineData(20, 1_600, 601, true)]
    [InlineData(20, 1_600, 608, false, false, 16)]
    [InlineData(20, 1_600, 609, true, false, 16)]
    [InlineData(20, 1_600, 609, false, false, 16, 350)]
    public void WildfireRequiresHeatAtTheNextHyperchargeWeave(byte heat, int gcdMs, int freeMs, bool wildfire,
        bool drillReady = false, int sampleMs = 0, int latencyMs = 80)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire || (drillReady && id == Drill),
                state => state.CanonicalId == Drill
                    ? state with { CurrentCharges = 2, MaximumCharges = 2 }
                    : state);
            var player = SimulatedPlayer.Default.ObjectId;
            var frame = SingleTargetFrame(390_294, gcdMs, states, heat);
            frame = frame with
            {
                Statuses = new[] { new StatusSnapshot(player, Hypercharged, player, freeMs, 0) },
                ExecutionWindow = frame.ExecutionWindow with
                {
                    WeaveLockBudgetMs = 600, EstimatedLatencyMs = latencyMs, SafetyMarginMs = 100,
                },
            };
            Assert.True(frame.ExecutionWindow.CanSubmitOgcd);
            if (sampleMs > 0)
                rotation.OnUpdate(SingleTargetFrame(390_294 - sampleMs, gcdMs + sampleMs, states, heat), 1);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (wildfire)
                Assert.Equal(MachinistActions.Wildfire.Key, result.Intent.ActionKey);
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        });
    }

    [Fact]
    public void WildfirePairsAfterExpiringFreeHeatWithoutLosingAnyOfTheSixWeaponskills()
    {
        var trace = Run(13_000, enableBurst: true, stepMs: 16, prepare: world =>
        {
            PrepareBurstWeave(world);
            var player = world.Player.ObjectId;
            world.SetGauge(new JobGaugePayload(JobGaugeKind.Machinist, 1, null)
            {
                Machinist = new MachinistGauge { Heat = 55 },
            });
            world.SetStatuses([new StatusSnapshot(player, Hypercharged, player, 1_615, 0)]);
            world.PutOnRecast(Wildfire, BurstRecastMs - 902);
            world.PutOnRecast(SplitShot, BaseGcdMs - 2_048);
        });
        var wildfire = Assert.Single(trace, x => x.Id == Wildfire);
        var heat = trace.First(x => x.Id == Hypercharge);
        Assert.InRange(wildfire.Ms, 902, 2_048 + BaseGcdMs);
        Assert.True(wildfire.Ms < heat.Ms);
        var hits = trace.Where(x => x.Kind == SimulatedActionKind.Gcd
            && x.Ms > wildfire.Ms && x.Ms < wildfire.Ms + WildfireDurationMs).ToArray();
        Assert.Equal(6, hits.Length);
        Assert.Equal(5, hits.Count(x => x.Id == BlazingShot));
    }

    // 时间轴延后爆发，两个充能技清层后约 2100 ms 才能开独立超荷。
    [Theory]
    [InlineData(9_600, false)]
    [InlineData(9_601, true)]
    public void ChargeDrainUsesRawWildfireCooldownAfterBothWeaveLocks(int cooldownMs, bool expectDrain)
    {
        var timeline = new TimelineSchedule(240_000, [], [], [],
            [new TimelineBurstWindow(140_000, 180_000, TimelineBurstMode.Allowed)]);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is Hypercharge or HeatBlast or SplitShot or Wildfire or GaussRound or Ricochet,
                state => state.CanonicalId switch
                {
                    GaussRound or Ricochet => state with { CurrentCharges = 2, MaximumCharges = 3, NextChargeRemainingMs = 22_000 },
                    Wildfire => state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = cooldownMs },
                    _ => state,
                });
            var frame = SingleTargetFrame(113_200, 900, states, GaugeMax);
            frame = frame with
            {
                Party = BuildMachinistBardParty(),
                ExecutionWindow = frame.ExecutionWindow with
                {
                    ConfirmedWeaveCount = 1, RemainingWeaveCapacity = 1, WeaveLockBudgetMs = 600,
                },
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (expectDrain)
                Assert.Contains(result.Intent.ActionKey, new[] { MachinistActions.Gauss.Key, MachinistActions.Ricochet.Key });
            else
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        }, timeline);
    }

    // 第六场 00:16.865 第四发确认比过热降到一层晚约 52 ms。以动作尝试区分确认和新提交。
    [Theory]
    [InlineData(52)]
    [InlineData(0)]
    [InlineData(-52)]
    public void LastHeatShotDistinguishesFourthConfirmationFromFifthSubmission(int confirmationOffsetMs)
    {
        InMachinistRotation((rotation, gcdKey, _) =>
        {
            var player = SimulatedPlayer.Default.ObjectId;
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries, id => id is HeatBlast or Drill or SplitShot);
            CombatFrame At(long nowMs, byte stacks, params ExecutionHistoryEntry[] history) =>
                SingleTargetFrame(nowMs, 420, states, 0, gcdDurationMs: BlazingGcdMs) with
                {
                    Statuses = new[] { new StatusSnapshot(player, OverheatedStatus, player, 3_200, stacks) },
                    JobGauge = new JobGaugePayload(JobGaugeKind.Machinist, 1, null)
                    {
                        Machinist = new MachinistGauge(0, 0, true, false, 3_200, 0, 0),
                    },
                    ExecutionHistory = new ExecutionHistory(history),
                };
            ExecutionHistoryEntry Submitted(long sequence, long atMs) =>
                new(sequence, new AttemptId(1, sequence), null, MachinistActions.HeatShot.Key,
                    BlazingShot, player, DummyId, null, atMs, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted);

            var fourth = Submitted(4, 16_200);
            var confirmed = Confirmed(5, MachinistActions.HeatShot, DummyId, 16_813 + confirmationOffsetMs)
                with { AttemptId = fourth.AttemptId, ActualId = BlazingShot };
            rotation.OnUpdate(At(16_300, 2, fourth), 1);
            if (confirmationOffsetMs < 0)
                rotation.OnUpdate(At(16_761, 2, fourth, confirmed), 1);
            if (confirmationOffsetMs > 0)
                rotation.OnUpdate(At(16_813, 1, fourth), 1);
            rotation.OnUpdate(At(16_813 + Math.Max(0, confirmationOffsetMs), 1, fourth, confirmed), 1);

            var next = At(17_794, 1, fourth, confirmed);
            rotation.OnUpdate(next, 1);
            Assert.Equal(MachinistActions.HeatShot.Key, rotation.Resolve(next, gcdKey, 1).Intent.ActionKey);
            var pending = At(17_840, 1, fourth, confirmed, Submitted(6, 17_794));
            rotation.OnUpdate(pending, 1);
            Assert.NotEqual(MachinistActions.HeatShot.Key, rotation.Resolve(pending, gcdKey, 1).Intent.ActionKey);
        });
    }
}
