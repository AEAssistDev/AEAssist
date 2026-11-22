using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 完美音调（PP）攒层：默认开启的职业机制。喂一份投影后的规划状态，断言它吐出的"这一帧扣不扣住 PP"判决，
/// 以及这条判决在真实 oGCD 候选域里的结果（被 <c>HeuristicPrune</c> 剔掉 / 不动它）。
///
/// <para>
/// 判据里的每个量都从职业事实表读：档位曲线（100/220/360）、层数上限（放浪神 3 / 军神 4 / 贤者 0）、
/// 一次诗心判定的间隔（3 秒）。所以测试用 <c>ArmysPaeon</c> 与 <c>MagesBallad</c> 反过来钉住
/// 「到顶」不是写死的 3，而是由 <c>PitchPerfectPotency</c> 与 <c>MaxRepertoireFor</c> 共同算出。
/// </para>
/// </summary>
public sealed class PitchPerfectHoldRuleTests
{
    // 歌的值是量谱枚举，不是动作 id。这里写字面量避开两份同名 BardSong 类型的 CS0433。
    private const int NoSong = 0;
    private const int MagesBallad = 1;
    private const int ArmysPaeon = 2;
    private const int WanderersMinuet = 3;

    private const int SongProcIntervalMs = 3_000;
    private const int LongSongRemainingMs = 20_000;

    private static readonly PlanTargetId EnemyIdentity = PlanTargetId.For(400UL, 1);

    /// <summary>
    /// 六条出口逐位钉住：没歌 / 没诗心 / 到顶 / 歌快结束 / 目标不可打一律放行，只有"还能再涨一档"才扣住。
    /// </summary>
    [Theory]
    // 没有歌：没有诗心来源，攒着必然白攒。
    [InlineData(NoSong, LongSongRemainingMs, 2, 1, true, false)]
    // 0 层：这一发本来也打不出来，不放行没有意义。
    [InlineData(WanderersMinuet, LongSongRemainingMs, 0, 1, true, false)]
    // 放浪神到顶（cap 3，再判定也停在 3 层）：360 → 360，扣住只是在等溢出。
    [InlineData(WanderersMinuet, LongSongRemainingMs, 3, 1, true, false)]
    // 军神 3 层：上限是 4，但档位曲线在 3 层就饱和（360 → 360），同样必交。
    // 这条钉住"到顶"取自威力曲线而不是写死的层数 3。
    [InlineData(ArmysPaeon, LongSongRemainingMs, 3, 1, true, false)]
    // 军神 2 层：上限 4、3 层还有 360，还能涨一档 → 扣住。
    [InlineData(ArmysPaeon, LongSongRemainingMs, 2, 1, true, true)]
    // 贤者不给存层（cap 0）：任何层数都到顶，必交。
    [InlineData(MagesBallad, LongSongRemainingMs, 1, 1, true, false)]
    // 歌只剩一个判定周期（含边界）：下一次判定之后没有兑现窗口，切歌会清层 → 必交。
    [InlineData(WanderersMinuet, SongProcIntervalMs, 2, 1, true, false)]
    [InlineData(WanderersMinuet, SongProcIntervalMs - 1, 2, 1, true, false)]
    // 刚过边界一毫秒：还有窗口，照常扣。
    [InlineData(WanderersMinuet, SongProcIntervalMs + 1, 2, 1, true, true)]
    // 没有目标 / 目标不可选中：兑现不了伤害，攒层等于把这一发留到切歌被清掉。
    [InlineData(WanderersMinuet, LongSongRemainingMs, 2, 0, true, false)]
    [InlineData(WanderersMinuet, LongSongRemainingMs, 2, 1, false, false)]
    // 放浪神 1 层 / 2 层：再攒一层分别涨到 220 / 360，正常扣住。
    [InlineData(WanderersMinuet, LongSongRemainingMs, 1, 1, true, true)]
    [InlineData(WanderersMinuet, LongSongRemainingMs, 2, 1, true, true)]
    public void ShouldHoldFollowsTheTierCurve(
        int song,
        int songRemainingMs,
        int stacks,
        int enemyCount,
        bool targetable,
        bool expected)
    {
        var state = Singing(song, songRemainingMs, stacks, enemyCount, targetable);

        Assert.Equal(expected, PitchPerfectHoldRule.ShouldHold(in state));
    }

    /// <summary>
    /// 机制是默认生效、接在真实候选域上的：能涨一档时，oGCD 域里不许出现 PP，
    /// 审计里要落一条干净的 <c>HeuristicPrune</c>；而且它先被 <c>Offered</c> 记过一次，
    /// 说明是判据把它剔掉的、不是机制合法性挡掉的。
    /// </summary>
    [Fact]
    public void HoldingKeepsPitchPerfectOutOfTheOgcdCandidateDomain()
    {
        var (count, buffer, audit) = CollectOgcd(repertoire: 2, remainingMs: LongSongRemainingMs);

        Assert.Equal(1, audit.Offered(BardAction.PitchPerfect));
        Assert.Equal(
            1,
            audit.Rejected(BardAction.PitchPerfect, BardCandidateRejection.HeuristicPrune));
        Assert.DoesNotContain(buffer[..count], candidate => candidate.Catalog == BardAction.PitchPerfect);
    }

    /// <summary>
    /// 到顶必交：同样一份状态只把诗心改成 3 层，攒层判据不再触发，PP 回到 oGCD 域里。
    /// 这条与上面那条是同一处决策面的两侧，钉住"扣住"与"放行"是同一个开关、不靠外部配置。
    /// </summary>
    [Fact]
    public void AtTheTierCapPitchPerfectIsBackInTheOgcdCandidateDomain()
    {
        var (count, buffer, audit) = CollectOgcd(repertoire: 3, remainingMs: LongSongRemainingMs);

        Assert.Equal(1, audit.Offered(BardAction.PitchPerfect));
        Assert.Equal(
            0,
            audit.Rejected(BardAction.PitchPerfect, BardCandidateRejection.HeuristicPrune));
        Assert.Contains(buffer[..count], candidate => candidate.Catalog == BardAction.PitchPerfect);
    }

    /// <summary>
    /// 攒层只作用于 oGCD 车道：GCD 域本来就没有 PP，判据不该在那里制造任何拒绝。
    /// </summary>
    [Fact]
    public void TheGcdLaneIsNotTouchedByTheHoldRule()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = SingingState(kernel, repertoire: 2, remainingMs: LongSongRemainingMs);
        var audit = new BardDecisionAudit();
        var scope = new BardConstraintScope(null, null, BardConstraintProfile.Default, audit);
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];

        GreedyCandidates.Collect(kernel, in state, PlanActionKind.Gcd, in scope, buffer, out _);

        Assert.Equal(
            0,
            audit.Rejected(BardAction.PitchPerfect, BardCandidateRejection.HeuristicPrune));
    }

    // 一份"正在唱放浪神、手里有诗心、目标可打"的投影状态：判据读的三个量都在。
    private static PlannerState Singing(
        int song,
        int songRemainingMs,
        int stacks,
        int enemyCount,
        bool targetable)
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
            IsTargetable = targetable,
            Stamp = PlanFactStamp.Observed,
        };
        state.EnemyCount = enemyCount;
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, song, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, songRemainingMs, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, stacks, 0, PlanFactStamp.Observed));
        return state;
    }

    // 走真实内核起点（复唱组已充能）+ SingSong，让 PP 在机制上合法，才能观察"被判据剔掉"。
    private static PlannerState SingingState(BardPlanningKernel kernel, int repertoire, int remainingMs)
    {
        var state = kernel.CreateStart();
        BardMechanics.SingSong(ref state, WanderersMinuet, 0);
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, remainingMs, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, repertoire, 0, PlanFactStamp.Observed));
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
        return state;
    }

    private static (int Count, GreedyCandidate[] Buffer, BardDecisionAudit Audit) CollectOgcd(
        int repertoire,
        int remainingMs)
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = SingingState(kernel, repertoire, remainingMs);
        var audit = new BardDecisionAudit();
        var scope = new BardConstraintScope(null, null, BardConstraintProfile.Default, audit);
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];

        var count = GreedyCandidates.Collect(
            kernel, in state, PlanActionKind.Ogcd, in scope, buffer, out _);

        return (count, buffer, audit);
    }
}
