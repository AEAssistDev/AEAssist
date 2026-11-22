using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 复活后的歌复唱网格：判据是纯算术（就绪时刻 × 歌段长度 × 团辅窗网格），所以这里直接摆数字，
// 不打一场去凑时机。歌段长度一律走 `BardSongCycle`（120 秒周期 = 43/43/34），不写死。
public class RecoverySongGridTests
{
    // 网格：团辅窗头在 5 秒 + 120 秒整数倍。复活在 55 秒、下一个窗头 125 秒时
    // `NextPartyBuffMs` 正好是 70 000（与观测层的 `PartyBuffPhase` 同一口径）。
    private const long NowMs = 55_000;
    private const long NextPartyBuffMs = 70_000;
    private const long WmTargetMs = 125_000;

    [Fact]
    public void ThreeSongsOnCooldownReportTheForcedHole()
    {
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 65_850),
            Mages(cooldownMs: 60_000),
            Armys(cooldownMs: 20_000));

        Assert.True(plan.NoLegalSong);
        Assert.Equal(0, plan.LegalCount);
        Assert.Equal(BardSong.None, plan.FirstSong);
        // 空档 = 复活边到最早一首就绪（军神还差 20 秒）：这段没歌是被迫的，必须读出来。
        Assert.Equal(20_000, plan.SongHoleMs);
        Assert.Equal(WmTargetMs, plan.WmTargetMs);
        Assert.Null(plan.WmAlignErrMs);
    }

    [Fact]
    public void OnlyArmysPaeonLegalKeepsTheResurrectionCycleAndReportsTheHole()
    {
        // design §8 的那一格：放浪神 120.85 秒才就绪、贤者 112 秒、军神现在就能唱。
        // 军神 55→89 秒，之后只能空等到 120.85 秒 —— 空档 31.85 秒。
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 65_850),
            Mages(cooldownMs: 57_000),
            Armys());

        Assert.False(plan.NoLegalSong);
        Assert.Equal(1, plan.LegalCount);
        Assert.Equal(BardSong.ArmysPaeon, plan.FirstSong);
        Assert.Equal(WmTargetMs, plan.WmTargetMs);
        Assert.Equal(31_850, plan.SongHoleMs);
        // 这个摆位差 4.15 秒，超出 1 GCD：不当成"对齐"，等 WM 真落地时只记读数、不改锚点。
        Assert.Null(plan.WmAlignErrMs);
        Assert.False(plan.HasWmAlign);
    }

    [Fact]
    public void OnlyArmysPaeonLegalButWithinOneGcdIsAnAlignedPlan()
    {
        // 同一形态，把 WM 就绪提前到 124 秒：军神 55→89、WM 124 秒落地，离 125 秒只差 1 秒。
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 69_000),
            Mages(cooldownMs: 60_000),
            Armys());

        Assert.Equal(BardSong.ArmysPaeon, plan.FirstSong);
        // 网格目标仍是 125 秒；WM 自己 124 秒就就绪、军神 55→89 秒结束，于是它落在 124 秒，
        // 误差 −1 000（|误差| ≤ 1 GCD ⇒ 这一窗算对齐，落地时会把锚点重设到 125 秒）。
        Assert.Equal(WmTargetMs, plan.WmTargetMs);
        // 空档 = 军神唱完（89 秒）等到 WM 就绪（124 秒）的那段。
        Assert.Equal(35_000, plan.SongHoleMs);
    }

    [Fact]
    public void MagesBalladFirstWhenItIsTheClosestToTheGrid()
    {
        // 复活在 50 秒、下一个窗头 125 秒；放浪神与贤者都就绪、军神还在复唱（还差 30 秒）。
        // 直接唱 WM 落在 50 秒（差 −75 秒），先唱贤者落在 93 秒（差 −32 秒）——贤者更近。
        var plan = BardRecoverySongGrid.Solve(
            50_000,
            75_000,
            Wanderers(),
            Mages(),
            Armys(cooldownMs: 30_000));

        Assert.Equal(2, plan.LegalCount);
        Assert.Equal(BardSong.MagesBallad, plan.FirstSong);
        Assert.Equal(125_000, plan.WmTargetMs);
        Assert.Equal(0, plan.SongHoleMs);
    }

    [Fact]
    public void WmTargetNeverLandsBeforeWmItselfIsReady()
    {
        // WM 复唱到 300 秒才结束：网格点往后推到同一网格上的第一个 ≥ 300 秒的点（365 秒），
        // 而不是贴着就绪时刻——贴上去就不再是团辅窗网格了。
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 245_000),
            Mages(cooldownMs: 245_000),
            Armys(cooldownMs: 245_000));

        Assert.Equal(300_000, NowMs + 245_000);
        Assert.Equal(365_000, plan.WmTargetMs);
        // 网格本身：团辅窗头落在 5 秒 + 120 秒整数倍上。
        Assert.Equal(5_000, plan.WmTargetMs % BardSongCycle.CycleMs);
    }

    [Fact]
    public void AlignmentToleranceSeparatesAlignedLandingsFromMissedOnes()
    {
        // T2 的唯一判据：落地误差 1 GCD 以内才重锚（对齐），否则只记读数、保复唱节奏（不对齐）。
        var aligned = BardRecoverySongPlan.None with
        {
            FirstSong = BardSong.WanderersMinuet,
            WmTargetMs = WmTargetMs,
            WmAlignErrMs = -BardRecoverySongPlan.AlignToleranceMs,
        };
        var missed = aligned with { WmAlignErrMs = -4_000 };

        Assert.True(aligned.HasWmAlign);
        Assert.True(aligned.WmAligned);
        Assert.True(missed.HasWmAlign);
        Assert.False(missed.WmAligned);
    }

    [Fact]
    public void AlignToleranceIsExactlyOneGcdSlot()
    {
        // 判据里的 2500 是 1 个 GCD 槽的**字面副本**（Runtime 层看不见 `GeneratedFacts`）；
        // 这条测试就是那份副本与事实表之间的锚，槽宽一改这里先红。
        Assert.Equal(GeneratedFacts.GcdSlotMs, BardRecoverySongPlan.AlignToleranceMs);
        Assert.Equal(BardSongCycle.CycleMs, BardObservation.PartyBuffCycleMs);
    }

    [Fact]
    public void SongAlreadySingingWithAtLeastOneGcdLeftIsKept()
    {
        // T1 精化：复活当帧贤者还在唱、还剩 33 秒（≥ 1 GCD）——不改选，也不切。
        // 歌单只回答"这首唱完之后唱哪首"，所以这里连 WM 网格都不该把正在响的那首拽下来。
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 65_850),
            Mages(),
            Armys(),
            BardSong.MagesBallad,
            33_300);

        Assert.True(plan.KeptSong);
        Assert.Equal(33_300, plan.KeptSongRemainingMs);
        Assert.Equal(BardSong.MagesBallad, plan.FirstSong);
        // 维持当前歌时没有"第一首唱完到下一首"的接缝：空档读 0（这一段本来就是连续的）。
        Assert.Equal(0, plan.SongHoleMs);
        Assert.Equal(WmTargetMs, plan.WmTargetMs);
    }

    [Fact]
    public void SongOnAirWithLessThanOneGcdLeftIsReselected()
    {
        // 只剩 2 秒（< 1 GCD）：维持与改选在节奏上是同一件事，仍按网格重挑。
        var plan = BardRecoverySongGrid.Solve(
            NowMs,
            NextPartyBuffMs,
            Wanderers(cooldownMs: 65_850),
            Mages(),
            Armys(),
            BardSong.MagesBallad,
            2_000);

        Assert.False(plan.KeptSong);
        Assert.NotEqual(BardSong.MagesBallad, plan.FirstSong);
    }

    private static BardActionView Wanderers(long cooldownMs = 0) => View(cooldownMs);

    private static BardActionView Mages(long cooldownMs = 0) => View(cooldownMs);

    private static BardActionView Armys(long cooldownMs = 0) => View(cooldownMs);

    private static BardActionView View(long cooldownMs) =>
        new(cooldownMs <= 0, cooldownMs, 0, 0);
}
