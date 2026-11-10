using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌的等价威力（§7 Step 1）钉三件事，任何一件写错都会让"把切歌下放给 L1"变成系统性错误：
///
/// <list type="number">
///   <item><b>拍数按 3 秒边界数</b>：42.0 秒还剩 14 拍、41.9 秒只剩 13 拍、唱满 45 秒与 43 秒切
///         拍数相同（都 14）——45.0 秒那一拍不存在。</item>
///   <item><b>每拍价值是期望值</b>：灵魂之声 5 层 × 7 威力 = 35 是地板，三条歌各自的加成再乘 80 %；
///         放浪神的完美音调按边际档位（满层只剩灵魂之声）。</item>
///   <item><b>差值只对歌有反应</b>：换歌 = 新歌剩余拍 − 旧歌剩余拍；同一首歌只是时间流逝时，
///         只有跨过判定边界才会掉价——所以 GCD / oGCD / 药水的 <c>Delta</c> 恒为 0，
///         可以无条件加进 <see cref="BardExpectedGain"/>。</item>
/// </list>
/// </summary>
public class BardSongValueTests
{
    private const int NoSong = 0;

    private static readonly PlanTargetId EnemyIdentity = PlanTargetId.For(400UL, 1);

    // 14 拍的上界来自 45 秒歌的判定边界 3/6/…/42；42.0 秒切歌仍吃第 14 拍，
    // 41.9 秒切只剩 13 拍，而唱满 45 秒不会多出第 15 拍。
    [Theory]
    [InlineData(0, 45_000, 14)]
    [InlineData(0, 42_000, 14)]
    [InlineData(0, 41_900, 13)]
    [InlineData(0, 0, 0)]
    [InlineData(3_000, 42_000, 13)]
    [InlineData(44_000, 1_000, 0)]
    public void TickCountFollowsTheThreeSecondBoundaries(long elapsedMs, long remainingMs, int expected)
    {
        Assert.Equal(expected, BardSongValue.Ticks(elapsedMs, remainingMs));
    }

    // 唱满整首歌与在 43 秒切歌的拍数必须相同：差的是"下一首复唱有没有转好"，不是拍数。
    [Fact]
    public void FullLengthAndEarlyCutCarryTheSameTicks()
    {
        Assert.Equal(
            BardSongValue.Ticks(0, BardJobFacts.SongDurationMs),
            BardSongValue.Ticks(2_000, BardJobFacts.SongDurationMs - 2_000));
        Assert.Equal(14, BardSongValue.Ticks(0, BardJobFacts.SongDurationMs));
    }

    // 灵魂之声 5 层 × 7 威力 = 35 是地板（贤者）：0.8 × (35 + 90) = 100；
    // 放浪神 0 层完美音调 = 100，所以 0.8 × (35 + 100) = 108。
    [Fact]
    public void PerTickPutsTheSoulVoiceFloorUnderEverySong()
    {
        var state = Singing(BardSong.WanderersMinuet, 45_000, repertoire: 0);

        Assert.Equal(100f, BardSongValue.PerTick(BardMechanics.SongMagesBallad, in state), 3);
        Assert.Equal(108f, BardSongValue.PerTick(BardMechanics.SongWanderersMinuet, in state), 3);
        Assert.Equal(0f, BardSongValue.PerTick(NoSong, in state));
    }

    // 满层完美音调再加一拍不涨威力，放浪神那一拍只剩灵魂之声 0.8 × 35 = 28。
    [Fact]
    public void MinuetAtItsCeilingIsWorthOnlySoulVoice()
    {
        var state = Singing(BardSong.WanderersMinuet, 45_000, repertoire: 3);
        Assert.Equal(28f, BardSongValue.PerTick(BardMechanics.SongWanderersMinuet, in state), 3);
    }

    // 军神的加速折价远低于另外两首（1 %/层、只持续一拍）：它值钱在 Muse 的 10 秒，
    // 不在诗心判定的那 3 秒，所以这里是"大于 0、小于贤者"。
    [Fact]
    public void PaeonTicksAreTheCheapestOfTheThree()
    {
        var state = Singing(BardSong.ArmysPaeon, 45_000, repertoire: 0);
        var paeon = BardSongValue.PerTick(BardMechanics.SongArmysPaeon, in state);
        Assert.True(paeon > 0f, $"paeon tick must be positive, got {paeon}");
        Assert.True(paeon < BardSongValue.PerTick(BardMechanics.SongMagesBallad, in state));
    }

    // 歌的价值只属于正在唱的那一首：别的歌读出来是 0，没在唱也是 0。
    [Fact]
    public void ValueBelongsToTheSongThatIsPlaying()
    {
        var minuet = Singing(BardSong.WanderersMinuet, 45_000, repertoire: 0);

        Assert.Equal(14 * 108f, BardSongValue.Of(BardMechanics.SongWanderersMinuet, in minuet), 2);
        Assert.Equal(0f, BardSongValue.Of(BardMechanics.SongMagesBallad, in minuet));

        var silent = default(PlannerState);
        Assert.Equal(0f, BardSongValue.Of(BardMechanics.SongWanderersMinuet, in silent));
    }

    // 同一首歌只是走过不到一拍的时间，价值不变；跨过一拍边界才掉一拍。
    [Fact]
    public void DeltaOnlyMovesWhenATickBoundaryIsCrossed()
    {
        var start = Singing(BardSong.WanderersMinuet, 45_000, repertoire: 0);
        Assert.Equal(0f, BardSongValue.Delta(in start, in start));

        var insideFirstTick = Singing(BardSong.WanderersMinuet, 44_500, repertoire: 0);
        Assert.Equal(0f, BardSongValue.Delta(in start, in insideFirstTick));

        var afterFirstTick = Singing(BardSong.WanderersMinuet, 42_000, repertoire: 0);
        Assert.Equal(-108f, BardSongValue.Delta(in start, in afterFirstTick), 2);
    }

    // 换歌的对照项是"旧歌剩余拍"：同剩余、同诗心时换成贤者，一次掉 13 × (108 − 100) = 104。
    [Fact]
    public void SwappingSongsPrintsTheDifferenceOfRemainingTicks()
    {
        var minuet = Singing(BardSong.WanderersMinuet, 42_000, repertoire: 0);
        var ballad = Singing(BardSong.MagesBallad, 42_000, repertoire: 0);

        Assert.Equal(-104f, BardSongValue.Delta(in minuet, in ballad), 2);
        Assert.Equal(104f, BardSongValue.Delta(in ballad, in minuet), 2);
    }

    // **换歌会把诗心清零**（`BardMechanics.SingSong` 的 `SetGauge(Repertoire, 0)`），
    // 于是身上那几层完美音调再也打不出来。这笔存量必须计入换歌的代价，否则
    // "带两层诗心切歌"与"空手切歌"同价——用户 2026-11-09 指出的正是这一点。
    //
    // 对照必须只动**诗心**一项：贤者每拍价值与层数无关（`BalladRepertoirePotency` 是常量），
    // 所以"贤者 → 放浪神"这一对是干净的单变量实验。换用放浪神当起始歌就测不出这件事了——
    // 放浪神的每拍价值随层数涨（`PitchPerfectMarginal`），差值里会混进拍价。
    [Theory]
    [InlineData(1, 100f)]
    [InlineData(2, 220f)]
    [InlineData(3, 360f)]
    [InlineData(4, 360f)]
    public void SwitchingSongsPaysForTheRepertoireItDestroys(int repertoire, float lostPotency)
    {
        var empty = Singing(BardSong.MagesBallad, 42_000, repertoire: 0);
        var loaded = Singing(BardSong.MagesBallad, 42_000, repertoire);
        var target = Singing(BardSong.WanderersMinuet, 42_000, repertoire: 0);

        var withStock = BardSongValue.Delta(in loaded, in target);
        var withoutStock = BardSongValue.Delta(in empty, in target);

        Assert.Equal(-lostPotency, withStock - withoutStock, 2);
    }

    // **军神切出去会发 Muse**（78 级特性，用户 2026-11-09 转述）：军神还在唱、身上还有诗心时
    // 切到贤者/放浪神，按切之前的层数给 10 秒 1/2/4/12 % 加速。这一笔是换歌才有的**收入**。
    //
    // 军神的每拍价值本身也随层数变，所以这里把三笔账拆开看：
    // 拍价差（用 `PerTick` 显式扣掉）+ 诗心清算 + Muse。剩下的必须只是那 10 秒加速。
    [Fact]
    public void LeavingPaeonPaysForTheMuseItGrants()
    {
        var empty = Singing(BardSong.ArmysPaeon, 42_000, repertoire: 0);
        var loaded = Singing(BardSong.ArmysPaeon, 42_000, repertoire: 3);
        var target = Singing(BardSong.MagesBallad, 42_000, repertoire: 0);

        var ticks = BardSongValue.Ticks(3_000, 42_000);
        var tickGap = ticks * (BardSongValue.PerTick(BardMechanics.SongArmysPaeon, in loaded)
                               - BardSongValue.PerTick(BardMechanics.SongArmysPaeon, in empty));

        var stock = BardSongValue.Delta(in loaded, in target)
                    - BardSongValue.Delta(in empty, in target)
                    + tickGap;

        // 三层 = 4 % Muse：10 000 × (1/2400 − 1/2500) × 220 ≈ 36.7 威力。
        Assert.Equal(-360f + 36.7f, stock, 1);
    }

    // 军神**自然到期**只存 Ethos、不发 Muse（`BardMechanics.ExpireSong`），所以"没在唱军神"时
    // 换歌不该凭空多出加速那笔钱。
    [Fact]
    public void MuseIsOnlyGrantedWhenPaeonIsStillPlaying()
    {
        var expired = Singing(BardSong.ArmysPaeon, 0, repertoire: 3);
        var silent = Singing(BardSong.None, 0, repertoire: 3);
        var target = Singing(BardSong.MagesBallad, 42_000, repertoire: 0);

        // 歌已经到期（剩余 0）⇒ 没有诗心可清算，也没有 Muse。
        Assert.Equal(
            BardSongValue.Delta(in silent, in target),
            BardSongValue.Delta(in expired, in target), 2);
    }

    // 歌是唯一在这里有价钱的零直伤动作：L1 给唱贤者的价钱必须逐位等于 Delta，
    // 否则"歌有价钱"这件事只存在于注释里。
    [Fact]
    public void ExpectedGainCarriesTheSongPrice()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = Singing(BardSong.WanderersMinuet, 30_000, repertoire: 1);
        var action = PlanAction.Of(CanonicalIdOf(BardAction.MagesBallad), PlanActionKind.Ogcd, PlanTarget.Self);

        Assert.True(kernel.Apply(state, action, out var after, out _));
        var gain = BardExpectedGain.Of(kernel, state, action);

        Assert.True(float.IsFinite(gain), "song gain must stay finite");
        Assert.Equal(BardSongValue.Delta(state, after), gain, 3);
    }

    // 非歌动作的 Delta 恒 0：加进 BardExpectedGain 之后 GCD 的价钱一位都不许动。
    [Fact]
    public void NonSongActionsCarryNoSongPrice()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = Singing(BardSong.WanderersMinuet, 30_000, repertoire: 2);
        var action = PlanAction.Of(CanonicalIdOf(BardAction.BurstShot), PlanActionKind.Gcd, PlanTarget.Self);

        Assert.True(kernel.Apply(state, action, out var after, out _));
        Assert.Equal(0f, BardSongValue.Delta(state, after));
    }

    private static int CanonicalIdOf(BardAction action) => (int)BardActions.Of(action).CanonicalId;

    // 一个正在唱某首歌的状态：GCD 就绪、120 秒战斗、一个可打敌人。
    private static PlannerState Singing(BardSong song, long remainingMs, int repertoire)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.GcdRemainingMs = 0;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = EnemyIdentity,
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            DistanceMilliYalms = 0,
            EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs,
            Stamp = PlanFactStamp.Observed,
        };
        state.EnemyCount = 1;

        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)song, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, repertoire, 0, PlanFactStamp.Observed));
        return state;
    }
}
