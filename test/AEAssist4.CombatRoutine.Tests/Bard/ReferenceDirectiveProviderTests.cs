using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.TwoLayer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// G1（参考推导 Directive）的门：位推导必须只看"参考此刻打哪一发"，游标只前进、错过要计数。
///
/// <para>
/// 这些用例不跑世界：G1 的输入是参考序列与一个 <see cref="PlannerState"/>，输出是位图，
/// 所以三件事可以在毫秒级钉住——Fire 组会被点亮、一条参考动作只被消费一次、错过的行记进
/// <see cref="ReferenceDirectiveProvider.Missed"/>。闭环读数由 `eval two-layer --directive=g1` 负责。
/// </para>
/// </summary>
public sealed class ReferenceDirectiveProviderTests
{
    private const int BurstShot = 16495;
    private const int WanderersMinuet = 3559;
    private const int IronJaws = 3560;

    private static readonly PlanTargetId EnemyIdentity = PlanTargetId.For(400UL, 1);

    /// <summary>
    /// 参考动作属于 Fire 组（歌）时，该组必须被点亮，L1 于是只能先把歌打出去。
    /// 歌在目录里是 oGCD 车道（复唱按歌轴走），参考序列把它标成 `ogcd`，两边同车道。
    /// </summary>
    [Fact]
    public void FireGroupReferenceTurnsItsBitOn()
    {
        var provider = new ReferenceDirectiveProvider(Parse((0, WanderersMinuet, "ogcd")));

        var directive = provider.For(State(0), PlanActionKind.Ogcd);

        Assert.True(directive.Has(BardDirectiveGroup.SongMinuet));
        Assert.Equal(1, provider.Derived);
        Assert.Equal(0, provider.Missed);
    }

    /// <summary>一条参考动作最多被消费一次：同一决策点再问一次，游标已经走过它。</summary>
    [Fact]
    public void EachReferenceRowIsConsumedOnce()
    {
        var provider = new ReferenceDirectiveProvider(Parse((1_000, BurstShot, "gcd"), (6_000, BurstShot, "gcd")));

        Assert.True(provider.For(State(1_000), PlanActionKind.Gcd).Has(BardDirectiveGroup.SongMinuet) is false);
        var second = provider.For(State(1_000), PlanActionKind.Gcd);

        Assert.Equal(BardDirective.ReleaseEverything, second);
        Assert.Equal(1, provider.Derived);
    }

    /// <summary>落在错过容差之前（900 ms）的参考动作被跳过，并计进 Missed。</summary>
    [Fact]
    public void RowsBehindTheCursorAreCountedAsMissed()
    {
        var provider = new ReferenceDirectiveProvider(Parse((1_000, BurstShot, "gcd")));

        var directive = provider.For(State(5_000), PlanActionKind.Gcd);

        Assert.Equal(BardDirective.ReleaseEverything, directive);
        Assert.Equal(1, provider.Missed);
        Assert.Equal(0, provider.Derived);
    }

    /// <summary>车道要对：oGCD 的参考行不能被拿去做 GCD 的推导（这里两条行都在窗口内）。</summary>
    [Fact]
    public void LaneMismatchFallsBackToReleaseEverything()
    {
        var provider = new ReferenceDirectiveProvider(Parse((0, IronJaws, "ogcd")));

        var directive = provider.For(State(0), PlanActionKind.Gcd);

        Assert.Equal(BardDirective.ReleaseEverything, directive);
    }

    /// <summary>表外动作与道具行在归一化时就被丢掉，不能变成"参考打了一发不存在的技能"。</summary>
    [Fact]
    public void UnknownAndItemRowsAreIgnoredAtConstruction()
    {
        var provider = new ReferenceDirectiveProvider(Parse((0, 99, "gcd"), (100, 34603667, "item")));

        var directive = provider.For(State(0), PlanActionKind.Gcd);

        Assert.Equal(BardDirective.ReleaseEverything, directive);
        Assert.Equal(0, provider.Derived);
        Assert.Equal(0, provider.Missed);
    }

    private static FflogsReferenceSequence Parse(params (long T, int Id, string Kind)[] rows)
    {
        var sequence = new FflogsReferenceSequence { DurationMs = 120_000, Rank = 1 };
        foreach (var row in rows)
        {
            sequence.Actions.Add(new FflogsReferenceSequence.ActionRow
            {
                T = row.T,
                Id = row.Id,
                Kind = row.Kind,
                Mapped = true,
                Target = "boss",
            });
        }

        return sequence;
    }

    private static PlannerState State(long nowMs)
    {
        var state = default(PlannerState);
        state.NowMs = nowMs;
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
        return state;
    }
}

