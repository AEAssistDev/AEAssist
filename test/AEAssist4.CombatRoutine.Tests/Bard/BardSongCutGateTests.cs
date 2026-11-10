using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 切歌门只回答"现在允不允许换一首"（`BardSongCutGate`），切哪一首由位与 `BardSongValue.Delta` 决定。
///
/// <para>
/// 这里钉的是<b>切点提前一点进候选域</b>（`WeaveLeadMs = 800`）：歌是 oGCD，只有织入槽还开着的那几帧
/// 才交得出去；宿主在"GCD 已就绪、正等下一发 GCD"那一段会把 oGCD 车道关掉（起手契约要求如此），
/// 所以正好落在那一段的切点要等到自然到期之后才补唱——一整首白丢。提前 800 毫秒让切点落回
/// 上一个 GCD 的织入窗，又不至于像早先的 2 500 那样把歌本身压短 2 秒多（实测 40.8 秒对 42.2 秒）。
/// </para>
/// </summary>
public class BardSongCutGateTests
{
    private const long NowMs = 100_000;

    /// <summary>
    /// 贤者按 120 秒周期只唱 43 秒（提前量 2 秒），加上 800 毫秒的织入提前量后是 2.8 秒。
    /// </summary>
    [Theory]
    [InlineData(3_100L, false)]
    [InlineData(2_900L, false)]
    [InlineData(2_700L, true)]
    [InlineData(2_000L, true)]
    [InlineData(0L, true)]
    public void TheCutPointOpensInsideTheWeaveWindowWithoutEatingTheSong(long remainingMs, bool offer)
    {
        var state = StateWithSong(BardSong.MagesBallad, remainingMs);

        Assert.Equal(offer, BardSongCutGate.ShouldOffer(in state, Song(BardAction.MagesBallad)));
    }

    /// <summary>
    /// 军神按布局切得早（提前量 11 秒），提前量同样叠在它自己的切点上，不会把贤者那一档的判据带过来。
    /// </summary>
    [Theory]
    [InlineData(11_900L, false)]
    [InlineData(11_700L, true)]
    public void EachSongKeepsItsOwnCutLead(long remainingMs, bool offer)
    {
        var state = StateWithSong(BardSong.ArmysPaeon, remainingMs);

        Assert.Equal(offer, BardSongCutGate.ShouldOffer(in state, Song(BardAction.ArmysPaeon)));
    }

    /// <summary>
    /// 没在唱的时候任何一首都可以起头——规则只约束"还在跳的歌别被扔掉"。
    /// </summary>
    [Fact]
    public void WithNoSongAnySongMayStart()
    {
        var state = StateWithSong(BardSong.None, 0);

        Assert.True(BardSongCutGate.ShouldOffer(in state, Song(BardAction.MagesBallad)));
    }

    private static BardActionSpec Song(BardAction action)
    {
        var spec = BardActionTable.Find((int)BardActions.Of(action).CanonicalId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState StateWithSong(BardSong song, long remainingMs)
    {
        var state = new PlannerState { NowMs = NowMs, BurstCycleMs = 120_000 };
        state.SetGauge(PlanGaugeField.ActiveSong, (int)song, NowMs, PlanFactStamp.Observed);
        state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, NowMs + remainingMs, PlanFactStamp.Observed);
        return state;
    }
}
