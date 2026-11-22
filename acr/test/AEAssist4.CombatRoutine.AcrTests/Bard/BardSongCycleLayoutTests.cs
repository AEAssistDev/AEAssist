using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌轴不能是一条固定 43/43/34：周期由**相邻两个爆发窗起点的间隔**决定。
///
/// <para>
/// 举例：第二轮是第 130 秒才进入爆发，歌轴就是 43-43-44；第 140 秒才开始，
/// 歌轴就是 45-45-45，还会留几秒空窗期。三首歌合计最多
/// 135 秒，所以周期 &gt; 135 秒时多余的部分只能是空窗，不是"再多唱一会儿"。
/// </para>
/// <para>
/// 判据取两侧：周期明确给出时按周期排；周期未知（0）时与旧的 120 秒行为逐位一致——木桩、
/// 离线标签、教师这些没有时间轴的路径不能因为这条改动换一条时间轴。
/// </para>
/// </summary>
public class BardSongCycleLayoutTests
{
    [Fact]
    public void TheLayoutFollowsTheBurstDeadline()
    {
        // 120 秒：旧的 43/43/34，逐位不变。
        var cycle120 = BardSongCycle.LayoutFor(120_000);
        Assert.Equal((43_000L, 43_000L, 34_000L), (cycle120.WanderersMs, cycle120.MagesMs, cycle120.ArmysMs));
        Assert.Equal(0, cycle120.GapMs);

        // 130 秒：军神吃掉多出来的 10 秒 ⇒ 43-43-44，仍然没有空窗。
        var cycle130 = BardSongCycle.LayoutFor(130_000);
        Assert.Equal((43_000L, 43_000L, 44_000L), (cycle130.WanderersMs, cycle130.MagesMs, cycle130.ArmysMs));
        Assert.Equal(0, cycle130.GapMs);

        // 140 秒：三首都唱满 45 秒（135 秒），剩下的 5 秒是无歌空窗。
        var cycle140 = BardSongCycle.LayoutFor(140_000);
        Assert.Equal((45_000L, 45_000L, 45_000L), (cycle140.WanderersMs, cycle140.MagesMs, cycle140.ArmysMs));
        Assert.Equal(5_000, cycle140.GapMs);

        // 150 秒：三首满 + 15 秒空窗。
        Assert.Equal(15_000, BardSongCycle.LayoutFor(150_000).GapMs);

        // 0 = 不知道 ⇒ 退回 120 秒的复唱周期。
        Assert.Equal(cycle120, BardSongCycle.LayoutFor(0));
        Assert.Equal(cycle120, BardSongCycle.LayoutFor(-1));
    }

    [Fact]
    public void TheCutLeadShrinksWhenTheBurstComesLater()
    {
        // 120 秒周期：放浪神/贤者提前 2 秒切，军神提前 11 秒切。
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.WanderersMinuet));
        Assert.Equal(11_000, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon));

        // 130 秒周期：军神唱 44 秒 ⇒ 只提前 1 秒；130 秒周期里放浪神仍是 43 秒。
        Assert.Equal(1_000, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon, 130_000));
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.WanderersMinuet, 130_000));

        // 140 秒周期：三首都唱满 45 秒 ⇒ 提前量为 0（"到点即切"退化成"到期才切"）。
        Assert.Equal(0, BardSongCycle.CutLeadMs(BardSong.WanderersMinuet, 140_000));
        Assert.Equal(0, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon, 140_000));
    }

    /// <summary>
    /// 余量 0 必须与旧的 43/43/34 逐位一致：它是"切点与复唱就绪结构性重合"的那一版，
    /// 所有不开余量的路径（离线标签、教师、死亡恢复网格）都还指着这组数。
    /// </summary>
    [Fact]
    public void ZeroSlackIsTheOldLayoutBitForBit()
    {
        foreach (var cycle in new long[] { 0, -1, 120_000, 130_000, 140_000, 150_000 })
        {
            var zero = BardSongCycle.LayoutFor(cycle, slackMs: 0);
            Assert.Equal(BardSongCycle.LayoutFor(cycle), zero);
            Assert.Equal(0, zero.SlackMs);
            Assert.Equal(zero.CycleMs, zero.PeriodMs);
            Assert.Equal(zero.TotalMs + zero.GapMs, zero.PeriodMs);
        }

        // 旧的三个数字：120 秒周期 = 43/43/34，军神提前 11 秒切。
        Assert.Equal((43_000L, 43_000L, 34_000L),
            (BardSongCycle.LayoutFor(0, 0).WanderersMs,
             BardSongCycle.LayoutFor(0, 0).MagesMs,
             BardSongCycle.LayoutFor(0, 0).ArmysMs));
        Assert.Equal(34_000, BardSongCycle.CutDurationMs(BardSong.ArmysPaeon, 0, 0));
        Assert.Equal(11_000, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon, 0, 0));
    }

    /// <summary>
    /// 三首歌的"复唱就绪 → 切进去"余量都恰好等于 slack：这是买余量的**全部目的**，
    /// 也是"三段怎么分都不影响余量"的那条推导（周期 − 120 秒 = slack，三首同一个周期）。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1_000)]
    [InlineData(2_500)]
    [InlineData(3_500)]
    [InlineData(5_000)]
    public void EverySongKeepsAtLeastTheSlackBeforeItsRecast(long slackMs)
    {
        var layout = BardSongCycle.LayoutFor(0, slackMs);

        Assert.Equal(slackMs, layout.SlackMs);
        Assert.Equal(BardSongCycle.CycleMs + slackMs, layout.PeriodMs);
        Assert.True(layout.RecastMarginMs >= slackMs);

        // 每首自己的余量 = 它下一次轮回到自己的时刻 − 自己的复唱就绪时刻：
        // 前者的间隔是**周期**（不是 120 秒），后者恒是 120 秒，所以三首一样多。
        foreach (var offset in new[] { 0L, layout.WanderersMs, layout.WanderersMs + layout.MagesMs })
        {
            var nextTurnAt = offset + layout.PeriodMs;
            var recastReadyAt = offset + BardSongCycle.CycleMs;
            Assert.Equal(slackMs, nextTurnAt - recastReadyAt);
        }
    }

    /// <summary>出厂余量 1 500 ⇒ 43/43/35.5，总计 121.5 秒，军神的切点提前量从 11 秒缩到 9.5 秒。</summary>
    [Fact]
    public void TheDefaultSlackBuysOneAndAHalfSecondsOnTheArmysSegment()
    {
        var layout = BardSongCycle.LayoutFor(0, BardSongCycle.DefaultCycleSlackMs);

        Assert.Equal(1_500, BardSongCycle.DefaultCycleSlackMs);
        Assert.Equal((43_000L, 43_000L, 35_500L), (layout.WanderersMs, layout.MagesMs, layout.ArmysMs));
        Assert.Equal(121_500, layout.TotalMs);
        Assert.Equal(121_500, layout.PeriodMs);
        Assert.Equal(0, layout.GapMs);

        // 余量只落在军神段：两首团辅歌的时长与切点一个字都没动。
        Assert.Equal(43_000, BardSongCycle.CutDurationMs(BardSong.WanderersMinuet, 0, 1_500));
        Assert.Equal(43_000, BardSongCycle.CutDurationMs(BardSong.MagesBallad, 0, 1_500));
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.WanderersMinuet, 0, 1_500));
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.MagesBallad, 0, 1_500));
        Assert.Equal(9_500, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon, 0, 1_500));
    }

    /// <summary>余量夹在 0..5 000：负值当 0（旧行为），过大值截到上限（再多就只剩空窗）。</summary>
    [Fact]
    public void TheSlackIsClampedToTheAllowedRange()
    {
        Assert.Equal(0, BardSongCycle.LayoutFor(0, -7_000).SlackMs);
        Assert.Equal(BardSongCycle.MaxCycleSlackMs, BardSongCycle.LayoutFor(0, 99_000).SlackMs);
    }

    [Fact]
    public void TheTimelineBurstWindowsBecomeTheCycleLength()
    {
        // 0 秒开爆发、130 秒再开 ⇒ 周期 130 秒。这就是用户举例的那种副本。
        TimelineBurstWindow[] periodic =
        [
            new(0, 30_000, TimelineBurstMode.Allowed),
            new(130_000, 160_000, TimelineBurstMode.Allowed),
        ];

        Assert.True(BardSongCycle.TryCycleFromBurstWindows(periodic, 10_000, out var cycle));
        Assert.Equal(130_000, cycle);

        // 只声明了一次爆发 ⇒ 还没有第二个起点，推不出来（调用方退回 120 秒），不编造。
        TimelineBurstWindow[] once = [new(0, 30_000, TimelineBurstMode.Allowed)];
        Assert.False(BardSongCycle.TryCycleFromBurstWindows(once, 10_000, out _));

        // `Forbidden` 段的起点不是爆发点：0 与 140 两个 Allowed 起点 ⇒ 周期 140 秒。
        TimelineBurstWindow[] withForbidden =
        [
            new(0, 30_000, TimelineBurstMode.Allowed),
            new(100_000, 130_000, TimelineBurstMode.Forbidden),
            new(140_000, 170_000, TimelineBurstMode.Allowed),
        ];

        Assert.True(BardSongCycle.TryCycleFromBurstWindows(withForbidden, 10_000, out var forbiddenCycle));
        Assert.Equal(140_000, forbiddenCycle);

        // 间隔离谱（漏了一条爆发窗）⇒ 不采用，退回 120 秒。
        TimelineBurstWindow[] broken =
        [
            new(0, 30_000, TimelineBurstMode.Allowed),
            new(700_000, 730_000, TimelineBurstMode.Allowed),
        ];
        Assert.False(BardSongCycle.TryCycleFromBurstWindows(broken, 10_000, out _));
    }

    /// <summary>
    /// 投影层要把时间轴的周期间隔写进状态：歌轴的门在候选域里读 `state.BurstCycleMs`，
    /// 状态里没有它，上面那些算术一条也不会生效。
    /// </summary>
    [Fact]
    public void TheProjectorReadsTheBurstCycleFromTheTimeline()
    {
        var harness = new HeadlessCombatHarness { NowMs = 10_000 };
        var observation = new BardObservation
        {
            Timeline = new BardTimeline(
                [],
                fightEndMs: null,
                targets: null,
                dotBlacklist: null,
                burstWindows:
                [
                    new TimelineBurstWindow(0, 30_000, TimelineBurstMode.Allowed),
                    new TimelineBurstWindow(130_000, 160_000, TimelineBurstMode.Allowed),
                ]),
        };

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(150_000);
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(130_000, state.BurstCycleMs);

        // 没有时间轴时必须是 0（不是 120 秒）：0 才表示"退回复唱周期"，写死 120 秒会让
        // "时间轴缺席"和"时间轴说 120 秒"变成同一件事。
        observation.Timeline = BardTimeline.Empty;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));
        Assert.Equal(0, state.BurstCycleMs);
    }
}
