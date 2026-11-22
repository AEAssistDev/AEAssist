using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌轴余量（<see cref="BardSongCycle.DefaultCycleSlackMs"/>）从常量走到**排班表**的那一段：
/// 出场默认带余量、余量 0 回到旧轴、换余量只动歌轴，以及最要紧的一条——
/// **爆发网格不许跟着余量漂**（它跟队伍支援窗的 120 秒走）。
///
/// <para>
/// 为什么这条要单独钉：`BardScheduler.BurstAnchorFor` 与 `RestartBurstAt` 里的 120 000 是
/// 队伍支援窗周期（<c>PartyBuffCycleMs</c>），而歌轴周期现在是 121 500。两者混用的话，
/// 每一圈爆发都会往外漂 1 500 毫秒，而读数上只表现为"团辅交晚了"，很难与"爆发窗相位变了"区分。
/// </para>
/// </summary>
public class BardSongCycleSlackTests
{
    [Fact]
    public void TheProductionPlanCarriesTheSlackOnTheArmysLead()
    {
        var axis = SchedulePlan.Default.SongAxis;

        Assert.Equal(3, axis.Count);
        Assert.Equal(BardActions.Of(BardAction.WanderersMinuet).CanonicalId, axis[0].ActionId);
        Assert.Equal(BardActions.Of(BardAction.MagesBallad).CanonicalId, axis[1].ActionId);
        Assert.Equal(BardActions.Of(BardAction.ArmysPaeon).CanonicalId, axis[2].ActionId);

        // 余量只落在军神段：两首团辅歌的提前量不变，军神从 11 000 缩到 9 500。
        Assert.Equal(2_000, axis[0].CutLeadMs);
        Assert.Equal(2_000, axis[1].CutLeadMs);
        Assert.Equal(9_500, axis[2].CutLeadMs);
        Assert.Equal(11_000 - BardSongCycle.DefaultCycleSlackMs, axis[2].CutLeadMs);

        // 排班表自己反推出的余量就是常量：让位记账的预算从这里取，不另存一份。
        Assert.Equal(BardSongCycle.DefaultCycleSlackMs, SchedulePlan.Default.SongCycleSlackMs);
        Assert.Equal(0, SchedulePlan.Default.WithSongCycleSlack(0).SongCycleSlackMs);
        Assert.Equal(2_500, SchedulePlan.Default.WithSongCycleSlack(2_500).SongCycleSlackMs);
    }

    [Fact]
    public void ZeroSlackRebuildsTheOldSongAxisBitForBit()
    {
        var zero = SchedulePlan.SongAxisFor(0);

        Assert.Equal(3, zero.Count);
        Assert.Equal((3_559u, 2_000L), (zero[0].ActionId, zero[0].CutLeadMs));
        Assert.Equal((114u, 2_000L), (zero[1].ActionId, zero[1].CutLeadMs));
        Assert.Equal((116u, 11_000L), (zero[2].ActionId, zero[2].CutLeadMs));

        // 与旧排班表逐项相同：这条是"slack=0 ⇒ 今天的行为"在**数据层**的对照断言。
        var legacy = SchedulePlan.Default with
        {
            SongAxis =
            [
                new SongAxisStep(3_559, 2_000),
                new SongAxisStep(114, 2_000),
                new SongAxisStep(116, 11_000),
            ],
        };
        Assert.Equal(legacy.SongAxis, SchedulePlan.Default.WithSongCycleSlack(0).SongAxis);
    }

    [Fact]
    public void WithSongCycleSlackTouchesNothingButTheSongAxis()
    {
        var tuned = SchedulePlan.Default.WithSongCycleSlack(4_000);

        Assert.Equal(SchedulePlan.Default.BurstHead, tuned.BurstHead);
        Assert.Equal(SchedulePlan.Default.ApexHold, tuned.ApexHold);
        Assert.Equal(SchedulePlan.Default.BurstHeadHold, tuned.BurstHeadHold);
        Assert.Equal(SchedulePlan.Default.WindowTailDot, tuned.WindowTailDot);
        Assert.Equal(7_000, tuned.SongAxis[2].CutLeadMs);
        Assert.Equal(43_000 + 43_000 + (120_000 + 4_000 - 86_000), BardSongCycle.LayoutFor(0, 4_000).TotalMs);
    }

    /// <summary>
    /// 爆发网格不随歌轴余量漂：两条 scheduler 只在歌轴上差 1 500 毫秒，
    /// 到 122 500 毫秒（第二圈刚开始）时窗头锚点必须**是同一个数**，
    /// 且等于 `第一拍 + 窗头偏移 + 120 000`——不是 `+ 121 500`。
    ///
    /// <para>
    /// 122 500 是这条判据唯一有区分度的探针：按队伍窗的 120 000 算，它落在第 1 圈
    /// （`(122 500 − 2 500) / 120 000 = 1`），锚点推到 125 000；若被歌轴的 121 500 污染，
    /// 同一时刻只算到第 0 圈，锚点掉回 5 000。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBurstGridDoesNotFollowTheSongSlack()
    {
        const long firstBeatMs = 2_500;
        const long secondCycleAtMs = 122_500;

        var noSlack = AnchorAfterTwoCycles(SchedulePlan.Default.WithSongCycleSlack(0), firstBeatMs, secondCycleAtMs);
        var withSlack = AnchorAfterTwoCycles(
            SchedulePlan.Default.WithSongCycleSlack(BardSongCycle.DefaultCycleSlackMs), firstBeatMs, secondCycleAtMs);

        // 队伍支援窗周期 120 000 + 窗头相对第一拍的 2 500：锚点 = 125 000。
        Assert.Equal(firstBeatMs + 2_500 + BardScheduler.PartyBuffCycleMs, noSlack);
        Assert.Equal(noSlack, withSlack);

        // 若被 121 500 污染，第二圈会被判成"还在第一圈"，锚点掉回 5 000。
        Assert.NotEqual(firstBeatMs + 2_500, withSlack);
    }

    [Fact]
    public void TheFingerprintFollowsTheSlack()
    {
        var tunedText = ScheduleFingerprint.CanonicalText(SchedulePlan.Default, BardPolicyParameters.Default);
        Assert.Contains("song 116 9500\n", tunedText, StringComparison.Ordinal);

        var zeroText = ScheduleFingerprint.CanonicalText(
            SchedulePlan.Default.WithSongCycleSlack(0), BardPolicyParameters.Default);
        Assert.Contains("song 116 11000\n", zeroText, StringComparison.Ordinal);
        Assert.DoesNotContain("song 116 9500\n", zeroText, StringComparison.Ordinal);

        Assert.NotEqual(
            ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default),
            ScheduleFingerprint.Of(SchedulePlan.Default.WithSongCycleSlack(0), BardPolicyParameters.Default));
    }

    // 走两圈：先在放浪神（轴首曲）锚一次第一拍，再在第二圈的轴首曲上重锚爆发窗头。
    private static long AnchorAfterTwoCycles(SchedulePlan plan, long firstBeatMs, long secondCycleAtMs)
    {
        var kernel = new BardPlanningKernel(150_000);
        var state = kernel.CreateStart();
        state.NowMs = 0;
        BardMechanics.SingSong(ref state, BardMechanics.SongWanderersMinuet, 0);

        var scheduler = new BardScheduler(plan, BardPolicyParameters.Default);
        scheduler.Observe(in state);
        scheduler.AnchorAtCombatFirstBeat(in state, firstBeatMs);
        Assert.Equal(firstBeatMs + 2_500, scheduler.BurstAnchorMs);

        // 中间切到贤者（不是轴首曲，不重锚），再在第二圈回到放浪神。
        state.NowMs = secondCycleAtMs - 40_000;
        BardMechanics.SingSong(ref state, BardMechanics.SongMagesBallad, 0);
        scheduler.Observe(in state);
        Assert.Equal(firstBeatMs + 2_500, scheduler.BurstAnchorMs);

        state.NowMs = secondCycleAtMs;
        BardMechanics.SingSong(ref state, BardMechanics.SongWanderersMinuet, 0);
        scheduler.Observe(in state);
        return scheduler.BurstAnchorMs;
    }
}