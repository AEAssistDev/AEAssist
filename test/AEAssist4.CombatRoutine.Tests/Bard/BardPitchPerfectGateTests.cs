using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 诗心层数门只回答"这一发完美音调现在该不该进候选域"（<see cref="BardPitchPerfectGate"/>）。
///
/// <para>
/// 判据是"这首歌被切走之前还落得下下一拍吗"：落得下就等（威力按层数 100 / 220 / 360 分档），
/// 落不下就现在交——那正是"除非要切歌"。第四段是 2026-11-10 补上的：战斗终点比下一拍更近时
/// 也现在交，否则攒下的层数没有第二发兑现，等于把威力扔在场外。
/// </para>
/// </summary>
public class BardPitchPerfectGateTests
{
    private const long NowMs = 100_000;
    private const uint PitchPerfect = 7404;

    /// <summary>满了就该交：上限 3 层（放浪神读事实表）。</summary>
    [Fact]
    public void AFullStackIsAlwaysOffered()
    {
        var state = State(BardSong.WanderersMinuet, 40_000, repertoire: 3);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.PitchPerfect)));
    }

    /// <summary>还来得及再攒一层：下一拍在切歌点之前 ⇒ 等，不进域。</summary>
    [Fact]
    public void ALowStackWaitsForTheNextTickBeforeTheCut()
    {
        var state = State(BardSong.WanderersMinuet, 40_000, repertoire: 1);

        Assert.False(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.PitchPerfect)));
    }

    /// <summary>这首歌已经没有下一拍了（剩余不到一个判定间隔）⇒ 现在交，不要白等。</summary>
    [Fact]
    public void ALowStackIsOfferedWhenTheSongHasNoNextTick()
    {
        var state = State(BardSong.WanderersMinuet, 2_000, repertoire: 1);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.PitchPerfect)));
    }

    /// <summary>战斗终点比下一拍更近 ⇒ 现在交；判据与 `BardRewardModel` 的"越过已知终点算 0"同源。</summary>
    [Fact]
    public void ALowStackIsOfferedWhenCombatEndsBeforeTheNextTick()
    {
        var state = State(BardSong.WanderersMinuet, 40_000, repertoire: 1);
        state.CombatEndMs = NowMs + 500;

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.PitchPerfect)));
    }

    /// <summary>读不到诗心 ⇒ 放行：离线夹具与教师未必填这一格，"缺失"不能当成 0 层。</summary>
    [Fact]
    public void AnUnknownRepertoireIsOffered()
    {
        var state = State(BardSong.WanderersMinuet, 40_000, repertoire: null);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.PitchPerfect)));
    }

    /// <summary>这门只管完美音调：其它动作一律放行，与它无关。</summary>
    [Fact]
    public void TheGateOnlyKnowsPitchPerfect()
    {
        var state = State(BardSong.WanderersMinuet, 40_000, repertoire: 1);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BardAction.HeartbreakShot)));
    }

    private static BardActionSpec Spec(BardAction action)
    {
        var spec = BardActionTable.Find((int)BardActions.Of(action).CanonicalId);
        Assert.NotNull(spec);
        return spec!;
    }

    // 最小状态：一首歌、一个剩余时长、可选的诗心层数。诗心上限从事实表读（贤者是 0）。
    private static PlannerState State(BardSong song, long remainingMs, int? repertoire)
    {
        var state = new PlannerState { NowMs = NowMs, BurstCycleMs = 120_000 };
        state.SetGauge(PlanGaugeField.ActiveSong, (int)song, NowMs, PlanFactStamp.Observed);
        state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, NowMs + remainingMs, PlanFactStamp.Observed);
        if (repertoire is { } stacks)
            state.SetGauge(PlanGaugeField.Repertoire, stacks, NowMs, PlanFactStamp.Observed);
        return state;
    }
}
