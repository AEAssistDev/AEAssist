using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P6 歌轴：43 / 43 / 34 现在是**算出来的**——两首团辅歌各让出 `LeadMs`，军神段吃周期剩余。
// 43/43/34 只作为周期常量配错时的保底。
public class BardSongScheduleTests
{
    [Fact]
    public void TheThreeCutDurationsFillThe120SecondCycle()
    {
        Assert.Equal(BardSongSchedule.CycleMs,
            BardSongSchedule.WanderersCutMs + BardSongSchedule.MagesCutMs + BardSongSchedule.ArmysCutMs);
        Assert.Equal(43_000, BardSongSchedule.CutDurationMs(BardSong.WanderersMinuet));
        Assert.Equal(43_000, BardSongSchedule.CutDurationMs(BardSong.MagesBallad));
        Assert.Equal(34_000, BardSongSchedule.CutDurationMs(BardSong.ArmysPaeon));
        Assert.Equal(0, BardSongSchedule.CutDurationMs(BardSong.None));
    }

    // 计算式：团辅歌的切歌时长 = 歌长 − 提前量；提前量 = 歌长 − 切歌时长；军神段由周期剩余推出。
    [Fact]
    public void TheCutDurationsAreDerivedFromTheCycle()
    {
        Assert.Equal(BardSongSchedule.SongDurationMs - BardSongSchedule.LeadMs, BardSongSchedule.WanderersCutMs);
        Assert.Equal(BardSongSchedule.SongDurationMs - BardSongSchedule.LeadMs, BardSongSchedule.MagesCutMs);
        Assert.Equal(
            BardSongSchedule.CycleMs - BardSongSchedule.WanderersCutMs - BardSongSchedule.MagesCutMs,
            BardSongSchedule.ArmysCutMs);

        Assert.Equal(2_000, BardSongSchedule.CutLeadMs(BardSong.WanderersMinuet));
        Assert.Equal(2_000, BardSongSchedule.CutLeadMs(BardSong.MagesBallad));
        Assert.Equal(11_000, BardSongSchedule.CutLeadMs(BardSong.ArmysPaeon));
        Assert.Equal(0, BardSongSchedule.CutLeadMs(BardSong.None));

        // 每段都不超过一首歌的自然时长（否则提前量会是负数）。
        foreach (var song in new[] { BardSong.WanderersMinuet, BardSong.MagesBallad, BardSong.ArmysPaeon })
            Assert.InRange(BardSongSchedule.CutDurationMs(song), 1, BardSongSchedule.SongDurationMs);
    }

    [Fact]
    public void TheCycleIsWanderersThenMagesThenArmys()
    {
        var first = BardSongSchedule.Next(BardSong.None);
        var second = BardSongSchedule.Next(first);
        var third = BardSongSchedule.Next(second);
        Assert.Equal(BardSong.WanderersMinuet, first);
        Assert.Equal(BardSong.MagesBallad, second);
        Assert.Equal(BardSong.ArmysPaeon, third);
        Assert.Equal(first, BardSongSchedule.Next(third));
    }

    [Fact]
    public void CutActionsMatchTheSongEnum()
    {
        Assert.Equal(BardAction.WanderersMinuet, BardSongSchedule.Action(BardSong.WanderersMinuet));
        Assert.Equal(BardAction.MagesBallad, BardSongSchedule.Action(BardSong.MagesBallad));
        Assert.Equal(BardAction.ArmysPaeon, BardSongSchedule.Action(BardSong.ArmysPaeon));
    }

    // S2：下一个放浪神（放浪神）窗的兑现点。周期 = 43 + 43 + 34（秒）；贤者起点 43 s，军神起点 86 s。
    [Fact]
    public void CycleOffsetsFollowTheCutDurations()
    {
        Assert.Equal(0, BardSongSchedule.CycleOffsetMs(BardSong.WanderersMinuet));
        Assert.Equal(43_000, BardSongSchedule.CycleOffsetMs(BardSong.MagesBallad));
        Assert.Equal(86_000, BardSongSchedule.CycleOffsetMs(BardSong.ArmysPaeon));
    }

    [Fact]
    public void WanderersJustStartedIsAFullCycleAway()
    {
        Assert.True(BardSongSchedule.TryMsUntilNextWanderers(BardSong.WanderersMinuet, 0, out var msUntil));
        Assert.Equal(BardSongSchedule.CycleMs, msUntil);
    }

    [Fact]
    public void WanderersMidwayLeavesTheRemainderOfTheCycle()
    {
        Assert.True(BardSongSchedule.TryMsUntilNextWanderers(BardSong.WanderersMinuet, 10_000, out var msUntil));
        Assert.Equal(110_000, msUntil);
    }

    [Fact]
    public void MagesAtItsStartIsTwentyFourSecondsAfterWanderersAt43()
    {
        // 贤者起点 43 s 时，距下一次放浪神还有 120 − 43 = 77 s。
        Assert.True(BardSongSchedule.TryMsUntilNextWanderers(BardSong.MagesBallad, 0, out var msUntil));
        Assert.Equal(77_000, msUntil);
    }

    [Fact]
    public void ArmysAtItsStartIsThirtyFourSecondsBeforeWanderers()
    {
        // 军神起点 86 s：距下一次放浪神（120 s）还有 34 s，即军神段的切歌时长。
        Assert.True(BardSongSchedule.TryMsUntilNextWanderers(BardSong.ArmysPaeon, 0, out var msUntil));
        Assert.Equal(34_000, msUntil);
    }

    [Fact]
    public void ArmysCutAtItsEndWrapsToAFullCycle()
    {
        // 军神唱满切歌时长（34 s）时位置 = 86 + 34 = 120 ≡ 0，即刚好是放浪神的起点；
        // 取模后位置回绕到 0，于是返回整整一个周期（严格晚于当前，与 BardEventSchedule 同口径）。
        Assert.True(BardSongSchedule.TryMsUntilNextWanderers(BardSong.ArmysPaeon, 34_000, out var msUntil));
        Assert.Equal(BardSongSchedule.CycleMs, msUntil);
    }

    [Fact]
    public void NoSongHasNoCyclePosition()
    {
        Assert.False(BardSongSchedule.TryMsUntilNextWanderers(BardSong.None, 0, out _));
    }
}

