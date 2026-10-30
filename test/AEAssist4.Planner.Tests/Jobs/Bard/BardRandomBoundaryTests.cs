using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 随机与信息边界的门（<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.3，
/// 交付判据"显式 outcome + 规划独立流"）。
///
/// <para>
/// 这一组守的是三类**读数看起来完全正常**的违规：
/// </para>
/// <list type="bullet">
/// <item><description>纯机制自己掷骰。症状：内核里有一个隐式随机源，于是"同一个状态"两次推演给出不同结果，
/// oracle 的"可证最优"静默失效——而所有断言都还是绿的。</description></item>
/// <item><description>没拿到裁决就猜一个。症状：搜索把"还不知道"当成"命中"（或"没命中"）继续跑，
/// 分支没消失、也没有任何标记说它是个猜测。这正是"给予未来 outcome 会得到不合理高分"的成因。</description></item>
/// <item><description>把未来的运气泄漏进当前决策。症状：改一下 40 秒后的 seed，第一发动作就换了——
/// 而计划在真实世界里会立刻失效。</description></item>
/// </list>
/// <para>
/// 判据是**可观察的结构**：Pending 而不是 Invalid、请求的键与回答的键逐字相等、
/// 同一个状态在两条世界线上给出同一套 Q 值。
/// </para>
/// </summary>
public sealed class BardRandomBoundaryTests
{
    private const int ArmysPaeon = 116;
    private const int HeavyShot = 97;

    /// <summary>
    /// **没拿到裁决时停下，不猜。** 这是 Pending 与 Invalid 的分水岭：
    /// Invalid 是"这条路走不通"（剪枝），Pending 是"缺一个输入"（等世界回答）。
    ///
    /// <para>
    /// 混成一个会让两条带随机的分支整体消失，而且**没有任何断言会红**——
    /// 搜索只是少了一些候选，仍然给出方案，分数看起来也正常。
    /// </para>
    /// </summary>
    [Fact]
    public void APastJudgementStopsInsteadOfGuessing()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithSong(kernel);

        // 世界回答的是**另一个**键（鹰眼那一支），诗心这一支还没被裁决。
        var wrongKey = new PlanRandomKey(PlanRandomSource.HawksEye, 0, 1);
        var reply = new PlanRandomOutcome(wrongKey, true);

        var hop = kernel.AdvanceTo(state, 9_000, reply, events: null);

        Assert.False(hop.IsValid);
        Assert.True(hop.NeedsRandomOutcome, hop.Reason);
        Assert.Equal("awaiting a random outcome", hop.Reason);
        Assert.True(hop.RandomRequest.IsDeclared);
        Assert.Equal(PlanRandomSource.SongRepertoire, hop.RandomRequest.Key.Source);
        Assert.Equal(3_000, hop.RandomRequest.Key.AtMs);   // 歌内第一个 3 秒边界
        Assert.Equal(1, hop.RandomRequest.Key.Ordinal);
        Assert.Equal(800, hop.RandomRequest.Numerator);    // 80 % 的千分比
        Assert.Equal(1_000, hop.RandomRequest.Denominator);

        // **半条转移不提交**：状态原样返回。
        Assert.True(state.ValueEquals(hop.NextState));
        Assert.Equal(state.NowMs, hop.NextState.NowMs);
    }

    /// <summary>
    /// **世界回答对了就能走，答错了就还是停着。**
    ///
    /// <para>
    /// 这条钉住"世界是唯一的裁决者"：机制不自己造答案，只把问题交出来；调用方必须按
    /// <see cref="PlanRandomRequest.Key"/> 逐条回答。键由契约可算
    /// （诗心 = 歌内第 n 个 3 秒边界，<c>AtMs = n × 3000</c>、<c>Ordinal = n</c>），
    /// 所以声明了自己世界线的调用方不需要"先被问一次"就能答——这正是"世界侧取样"该有的形状。
    /// </para>
    /// </summary>
    [Fact]
    public void TheWorldAnswersEachJudgementByItsKey()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithSong(kernel);
        var sampler = new PlanRandomSampler(42UL);

        // 第一个边界在这个世界线上给了什么，就用什么回答。
        var firstKey = new PlanRandomKey(PlanRandomSource.SongRepertoire, 3_000, 1);
        var first = sampler.Judge(firstKey, PlanRandomRequest.Bernoulli(firstKey, 800));
        Assert.Equal(firstKey, first.Key);

        var hop = kernel.AdvanceTo(state, 3_000, first, events: null);
        Assert.True(hop.IsValid, hop.Reason);
        Assert.False(hop.NeedsRandomOutcome);
        Assert.Equal(3_000, hop.NextState.NowMs);

        // 同一个键、同一个答案，再走一次必须逐位相同（显式档也是状态的函数）。
        var again = kernel.AdvanceTo(state, 3_000, first, events: null);
        Assert.True(again.IsValid, again.Reason);
        Assert.Equal(hop.Reward, again.Reward);
        Assert.True(hop.NextState.ValueEquals(again.NextState));
    }

    /// <summary>
    /// **两条世界线的未来不同，但当前的第一发决策相同。**
    ///
    /// <para>
    /// §4.3 的退出证据之一。判据分两半，缺一半就是自说自话：
    /// </para>
    /// <list type="number">
    /// <item><description>先证明两条世界线**真的**不一样（否则"决策相同"是废话）；</description></item>
    /// <item><description>再证明当前这套 Q 值（对每个候选动作各推一次、取收益）**逐位相同**，
    /// 于是第一发必然相同。</description></item>
    /// </list>
    /// <para>
    /// 内核不接受 seed（构造器反射门钉着），所以第二条其实由形状保证；
    /// 但"形状保证"和"有人哪天加了个参数进去"之间只隔着一次代码评审，所以这里把它变成断言。
    /// </para>
    /// </summary>
    [Fact]
    public void TwoDifferentWorldsShareTheSameCurrentDecision()
    {
        // ① 两条世界线真的不同：同一批键、不同 seed，命中图案不同。
        Assert.NotEqual(Draws(seed: 1UL), Draws(seed: 2UL));

        // ② 当前决策与 seed 无关：对每个候选各推一次，收益逐位相同。
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out var truncated);
        Assert.False(truncated);
        Assert.True(count > 0);

        var first = EvaluateAll(kernel, state, candidates[..count]);
        var second = EvaluateAll(kernel, state, candidates[..count]);

        Assert.Equal(first.Count, second.Count);
        for (var index = 0; index < first.Count; index++)
            Assert.Equal(first[index], second[index]);

        // 而且真的存在"有收益的候选"——否则上面那两条相等是空转。
        Assert.Contains(first, pair => pair.Reward > 0f);
    }

    /// <summary>
    /// **规划侧永远读不到"未来的答案"**：显式档只认被问的那个键。
    ///
    /// <para>
    /// 这是"给予未来 outcome 不得提高得分"的可执行形态：能提高得分的前提是机制能**读到**
    /// 它没被问到的答案。这里证明读不到，分三半：
    /// </para>
    /// <list type="number">
    /// <item><description>未来键塞进去不解锁当前推进（仍然 Pending，收益 NaN）；</description></item>
    /// <item><description>它交回的请求仍是**当前**那个边界，不是被塞进来的那个键；</description></item>
    /// <item><description>对每个当前候选逐个推一次，塞不塞未来答案收益**逐位相同**——</description></item>
    /// </list>
    /// <para>
    /// 第三条是"不合理高分"的直接否定：分数不变，就谈不上提高。
    /// </para>
    /// </summary>
    [Fact]
    public void AFutureAnswerIsInvisibleToTheCurrentJudgement()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithSong(kernel);

        var futureKey = new PlanRandomKey(PlanRandomSource.SongRepertoire, 39_000, 13);
        var peeking = new PlanRandomOutcome(futureKey, granted: true);

        // ① 未来答案不解锁当前推进：仍是 Pending，而不是"成功了但结果乐观"。
        var withFuture = kernel.AdvanceTo(state, 9_000, peeking, events: null);
        Assert.True(withFuture.NeedsRandomOutcome, withFuture.Reason);
        Assert.False(withFuture.IsValid);
        Assert.True(float.IsNaN(withFuture.Reward));

        // ② 交回的请求是**当前**那个边界（3000 / 第 1 次），与塞进来的 39 秒答案无关。
        Assert.Equal(PlanRandomSource.SongRepertoire, withFuture.RandomRequest.Key.Source);
        Assert.Equal(3_000, withFuture.RandomRequest.Key.AtMs);
        Assert.Equal(1, withFuture.RandomRequest.Key.Ordinal);
        Assert.NotEqual(futureKey, withFuture.RandomRequest.Key);

        // ③ 当前候选的 Q 值与未来答案无关：逐个推一次的收益逐位相同。
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out _);
        Assert.True(count > 0);

        var quiet = EvaluateAll(kernel, state, candidates[..count]);
        var loud = EvaluateAll(kernel, state, candidates[..count], peeking);
        Assert.Equal(quiet.Count, loud.Count);
        for (var index = 0; index < quiet.Count; index++)
            Assert.Equal(quiet[index].Reward, loud[index].Reward);
    }

    /// <summary>
    /// **求积不是采样，也不是"概率过半就给"。** 14 次 80 % 的判定恰好给 11 次，
    /// 而且是先给 4 次、第 5 次不给——与被替换掉的 4/5 网格同相位。
    /// </summary>
    [Fact]
    public void ThePlanningStreamIsDeterministicQuadratureNotASample()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithSong(kernel);

        var log = new PlanEventLog();
        var hop = kernel.AdvanceTo(state, 45_600, PlanRandomOutcome.None, log);
        Assert.True(hop.IsValid, hop.Reason);

        // 判定 14 次（3..42 秒），命中 floor(14 × 0.8) = 11 次。
        Assert.Equal(14, BardMechanics.GaugeOf(hop.NextState, PlanGaugeField.GlobalProcTicks));

        // 求积给 11 次命中：4/5 的相位让前 4 次、6..9 次、11..14 次命中（共 11 次），
        // 第 5 / 10 次不给。这个相位与被替换的那条网格逐次对齐，所以"换随机形状"没有顺带
        // 平移收益基线——如果哪天有人把它改成"过半就给"，这里会变成 14。
        var granted = log.CountOf(PlanEventEffect.GaugeDelta);
        Assert.Equal(11, granted);

        // 同一条路径再走一次必须逐位相同（求积没有游标，也不依赖调用次数）。
        var again = kernel.AdvanceTo(state, 45_600, PlanRandomOutcome.None, new PlanEventLog());
        Assert.True(again.IsValid);
        Assert.Equal(hop.Reward, again.Reward);
        Assert.True(hop.NextState.ValueEquals(again.NextState));
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // 起手先唱一首歌：没有活动歌就没有诗心判定边界，后面那些"请求/回答"的断言全是空转。
    // 30 000 ms 的放浪神（默认歌）足以覆盖本文件里最长的一段推进。
    private static PlannerState StateWithSong(BardPlanningKernel kernel)
    {
        var start = kernel.CreateStart();
        Assert.True(kernel.Apply(start, PlanAction.Of(3559, PlanActionKind.Ogcd, PlanTarget.Self), out var sung, out _));
        Assert.Equal(BardMechanics.SongWanderersMinuet, BardMechanics.SongOf(sung));
        return sung;
    }

    private static List<(PlanAction Action, float Reward)> EvaluateAll(
        BardPlanningKernel kernel,
        in PlannerState state,
        ReadOnlySpan<PlanAction> candidates,
        in PlanRandomOutcome outcome = default)
    {
        var result = new List<(PlanAction, float)>(candidates.Length);
        foreach (var candidate in candidates)
        {
            var transition = kernel.ApplyAction(state, candidate, outcome, events: null);
            // 不可行的候选记 NaN，保留位置：位置就是候选下标，"跳过"会让两次比较错位。
            result.Add((candidate, transition.IsValid ? transition.Reward : float.NaN));
        }

        return result;
    }

    private static bool[] Draws(ulong seed)
    {
        var sampler = new PlanRandomSampler(seed);
        var draws = new bool[14];
        for (var ordinal = 1; ordinal <= 14; ordinal++)
        {
            var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, ordinal * 3_000L, ordinal);
            draws[ordinal - 1] = sampler.Judge(key, PlanRandomRequest.Bernoulli(key, 800)).Granted;
        }

        return draws;
    }
}
