using AEAssist.ACR.BardAI.Ai;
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
}
