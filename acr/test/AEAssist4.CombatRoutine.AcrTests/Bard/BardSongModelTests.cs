using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌的机制模型钉四件事：各歌持续时间是属性（放浪神/贤者 43 秒、军神 34 秒，120 秒周期）；
/// 每拍价值默认 放浪神 &gt; 贤者 &gt; 军神，诗心满层时翻到放浪神最弱；
/// coda 阶梯 480 / +100 / +300 合计等于 1 100 − 220；FFLogs 的形状是默认 放浪神 → 贤者 → 军神、空档后回到放浪神起头。
/// </summary>
public class BardSongModelTests
{
    private static readonly PlanTargetId EnemyIdentity = PlanTargetId.For(400UL, 1);

    // 一个没有正在唱的歌的状态（起手或空档后）：诗心层数可指定，coda 三段可指定。
    private static PlannerState Idle(int repertoire = 0, int codas = 0)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.CombatEndMs = 120_000;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = EnemyIdentity,
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed,
        };
        state.EnemyCount = 1;
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, 0, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, 0, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, repertoire, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.CodaMage, codas >= 1 ? 1 : 0, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.CodaArmy, codas >= 2 ? 1 : 0, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.CodaWanderer, codas >= 3 ? 1 : 0, 0, PlanFactStamp.Observed));
        return state;
    }

    private static PlannerState Singing(BardSong song, long remainingMs, int repertoire)
    {
        var state = Idle(repertoire);
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)song, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, 0, PlanFactStamp.Observed));
        return state;
    }

    [Fact]
    public void TenureLengthsComeFromTheLayout()
    {
        Assert.Equal(43_000, BardSongModel.TenureMs(BardSongModel.WanderersMinuet));
        Assert.Equal(43_000, BardSongModel.TenureMs(BardSongModel.MagesBallad));
        Assert.Equal(34_000, BardSongModel.TenureMs(BardSongModel.ArmysPaeon));
        Assert.Equal(0, BardSongModel.TenureMs(0));
    }

    [Fact]
    public void DefaultRepertoireRanksMinuetFirst()
    {
        var state = Idle();
        var minuet = BardSongModel.TenureValue(BardSongModel.WanderersMinuet, 0, BardSongModel.TenureMs(BardSongModel.WanderersMinuet), in state);
        var ballad = BardSongModel.TenureValue(BardSongModel.MagesBallad, 0, BardSongModel.TenureMs(BardSongModel.MagesBallad), in state);
        var paeon = BardSongModel.TenureValue(BardSongModel.ArmysPaeon, 0, BardSongModel.TenureMs(BardSongModel.ArmysPaeon), in state);

        Assert.True(minuet > ballad, $"minuet={minuet} ballad={ballad}");
        Assert.True(ballad > paeon, $"ballad={ballad} paeon={paeon}");
    }

    [Fact]
    public void FullRepertoireMakesMinuetTheWeakestAndThePlanTurnsBalladFirst()
    {
        // 诗心满层时完美音调的边际是 0（只剩灵魂之声那 35 点），放浪神从 108/拍掉到 28/拍；
        // 模型必须自己翻掉"放浪神永远第一"的假设。
        var state = Idle(repertoire: 3);
        var minuet = BardSongValue.PerTick(BardSongModel.WanderersMinuet, in state);
        var ballad = BardSongValue.PerTick(BardSongModel.MagesBallad, in state);
        var paeon = BardSongValue.PerTick(BardSongModel.ArmysPaeon, in state);

        Assert.True(ballad > paeon, $"ballad={ballad} paeon={paeon}");
        Assert.True(paeon > minuet, $"paeon={paeon} minuet={minuet}");
        Assert.Equal(BardSongModel.MagesBallad, BardSongModel.PlanCycle(in state)[0]);
    }

    [Fact]
    public void CodaMarginalsAddUpToTheEncoreLadder()
    {
        Assert.Equal(1_100f - 220f, BardSongModel.CodaMarginal(0) + BardSongModel.CodaMarginal(1) + BardSongModel.CodaMarginal(2));
        Assert.Equal(480f, BardSongModel.CodaMarginal(0));
        Assert.Equal(100f, BardSongModel.CodaMarginal(1));
        Assert.Equal(300f, BardSongModel.CodaMarginal(2));
        Assert.Equal(0f, BardSongModel.CodaMarginal(3));
    }

    [Fact]
    public void CodasHeldSumsTheThreeSlots()
    {
        Assert.Equal(0, BardSongModel.CodasHeld(Idle(codas: 0)));
        Assert.Equal(2, BardSongModel.CodasHeld(Idle(codas: 2)));
        Assert.Equal(3, BardSongModel.CodasHeld(Idle(codas: 3)));
    }

    [Fact]
    public void TheDefaultCycleIsMinuetBalladPaeon()
    {
        // FFLogs 三个参考集各 20 份 parse：首曲全是放浪神，三连次序全是 放浪神 → 贤者 → 军神。
        Assert.Equal(
            [BardSongModel.WanderersMinuet, BardSongModel.MagesBallad, BardSongModel.ArmysPaeon],
            BardSongModel.PlanCycle(Idle()));
    }

    [Fact]
    public void AfterAGapWithNoSongWeRestartOnMinuet()
    {
        // 53 秒不可选中之后，参考侧也是回到放浪神重新起头。
        Assert.Equal(BardSongModel.WanderersMinuet, BardSongModel.NextSong(Idle()));
    }

    [Fact]
    public void WhileSingingTheNextSongFollowsTheCycleSoTheRecastCanKeepUp()
    {
        Assert.Equal(BardSongModel.MagesBallad, BardSongModel.NextSong(Singing(BardSong.WanderersMinuet, 20_000, 0)));
        Assert.Equal(BardSongModel.ArmysPaeon, BardSongModel.NextSong(Singing(BardSong.MagesBallad, 20_000, 0)));
        Assert.Equal(BardSongModel.WanderersMinuet, BardSongModel.NextSong(Singing(BardSong.ArmysPaeon, 20_000, 0)));
    }

    [Fact]
    public void TicksInsideThePartyWindowAreWorthMore()
    {
        // 第 2–8 拍（6–24 秒）落在 [5,25) 的增伤窗里；同样 14 拍挪到窗外（43 秒起）就没有这份加成。
        var state = Idle();
        var inside = BardSongModel.TenureValue(BardSongModel.WanderersMinuet, 0, 43_000, in state);
        var outside = BardSongModel.TenureValue(BardSongModel.WanderersMinuet, 43_000, 43_000, in state);
        var flat = 14 * BardSongValue.PerTick(BardSongModel.WanderersMinuet, in state);

        Assert.True(inside > flat, $"inside={inside} flat={flat}");
        Assert.Equal(flat, outside, 3);
    }
}
