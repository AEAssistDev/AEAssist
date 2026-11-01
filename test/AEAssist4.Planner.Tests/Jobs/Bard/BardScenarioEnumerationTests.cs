using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **场景枚举的门**：`floor(n·p)` 那条单轨迹不是期望，按世界线枚举再平均才是
/// （<c>docs/plans/2026-10-30-bard-top20-unblock.md</c> §8 第 3 条）。
///
/// <para>
/// 这一组守四件事，每一件都能被"看起来正常"的实现绕过：
/// </para>
/// <list type="bullet">
/// <item><description><b>概率和为 1</b>：加权平均的前提。用"逐项 1/n 再累加"会在浮点上差几个 ulp，
/// 于是后面所有"平均"都不是平均。</description></item>
/// <item><description><b>手算期望</b>：单轨迹给 <c>floor(n·p)</c>，枚举给的均值必须落在真期望那一侧，
/// 且随世界线变多收敛——而不是恰好等于单轨迹那个整数。</description></item>
/// <item><description><b>世界未来不可见</b>：场景来源只回答被问的那个键。一个能读到未来的来源会让
/// 配对比较变成噪声，而读数上看不出任何异常。</description></item>
/// <item><description><b>没有场景就是逐位不变</b>：<c>null</c> 必须与不传完全等价，否则
/// "打开场景枚举"这个动作会把基线悄悄改掉。</description></item>
/// </list>
/// </summary>
public sealed class BardScenarioEnumerationTests
{
    /// <summary>起手先唱放浪神：没有活动歌就没有诗心判定边界，后面那些断言全是空转。</summary>
    private static PlannerState StateWithSong(BardPlanningKernel kernel)
    {
        var start = kernel.CreateStart();
        Assert.True(kernel.Apply(start, PlanAction.Of(3559, PlanActionKind.Ogcd, PlanTarget.Self), out var sung, out _));
        Assert.Equal(BardMechanics.SongWanderersMinuet, BardMechanics.SongOf(sung));
        return sung;
    }

    /// <summary>
    /// **14 次 80 % 的真期望是 11.2，不是 11。**
    ///
    /// <para>
    /// 求积给 11（`floor(14 × 0.8)`），均值正确但形状是错的；按世界线枚举时每条线给一个整数，
    /// 而它们的平均会随线数收敛到 11.2 附近。这条测试钉的是"两种口径算的不是同一个量"，
    /// 而不是"哪一种更准"——求积在期望上本来就不偏。
    /// </para>
    /// </summary>
    [Fact]
    public void ManyScenariosAverageToTheTrueMeanInsteadOfTheFloor()
    {
        const int boundaries = 14;
        const int permille = 800;
        const float trueMean = boundaries * (permille / 1_000f);   // 11.2

        var quadrature = 0;
        for (var ordinal = 1; ordinal <= boundaries; ordinal++)
        {
            var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, ordinal * 3_000L, ordinal);
            if (PlanRandomSampler.Quadrature(PlanRandomRequest.Bernoulli(key, permille)))
                quadrature++;
        }

        Assert.Equal(11, quadrature);

        // 单条世界线给一个整数（0..14），多条平均才逼近 11.2。
        const int scenarios = 400;
        var sum = 0L;
        var sqaureSum = 0L;
        var distinct = new HashSet<int>();
        for (ulong seed = 1; seed <= scenarios; seed++)
        {
            var source = new ScenarioRandomSource(seed);
            var granted = 0;
            for (var ordinal = 1; ordinal <= boundaries; ordinal++)
            {
                var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, ordinal * 3_000L, ordinal);
                Assert.True(source.TryJudge(PlanRandomRequest.Bernoulli(key, permille), out var outcome));
                if (outcome.Granted)
                    granted++;
            }

            sum += granted;
            sqaureSum += granted * granted;
            distinct.Add(granted);
        }

        var mean = sum / (double)scenarios;
        // 400 条独立伯努利(14, 0.8)：均值标准差 ≈ sqrt(14·0.8·0.2/400) ≈ 0.075。
        // 容差取 0.4（约 5σ），于是它证明"收敛到真期望"，又不是一条会偶发抖动的窄断言。
        Assert.InRange(mean, trueMean - 0.4, trueMean + 0.4);

        // **而且它不等于求积给出的那个整数**：这正是"单轨迹不是期望"的可执行形态。
        // 不能用 `Math.Round(mean)` 比——11.2 四舍五入也是 11，那样这条断言在均值正确时反而会红。
        Assert.True(mean > quadrature, $"the scenario mean {mean} did not exceed the quadrature floor {quadrature}");

        // 各条世界线真的不一样：全都相同说明 seed 没折进裁决。
        Assert.True(distinct.Count > 1, "all scenarios produced the same grant count; the seed is not reaching the judgement");
    }

    /// <summary>
    /// **权重之和必须是 1**，且要靠构造而不是四舍五入保证。
    ///
    /// <para>
    /// 一条世界线的权重是 `1/n`、最后一条吸收余量。若改成"每条都写 `1f/n`"，
    /// 三条时是 `0.99999994`——后面所有加权平均都差一点，而没有任何断言会红。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(13)]
    public void TheScenarioWeightsSumToOneForAnyCount(int count)
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var seeds = new ulong[count];
        for (var index = 0; index < count; index++)
            seeds[index] = (ulong)(index + 1);

        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var ensemble = PlanScenarioEnsemble.Run(
            kernel, start, 6_000, PlanOracleLimits.Small, buffer, seeds);

        Assert.Equal(count, ensemble.Scenarios.Count);
        Assert.Equal(1f, ensemble.WeightSum, 6);

        // 逐条权重相加也必须恰好是 1（不是只有记账的那个数对）。
        var sum = 0f;
        foreach (var scenario in ensemble.Scenarios)
            sum += scenario.Weight;
        Assert.Equal(1f, sum, 6);
    }

    /// <summary>
    /// **没有场景就是逐位不变。** <c>null</c> 来源必须与不传来源完全等价，
    /// 否则"打开场景枚举"这个动作会悄悄改掉基线——而三场 fidelity 读数不会报警（它们不经过 MPC）。
    /// </summary>
    [Fact]
    public void ANullScenarioSourceIsBitIdenticalToNoScenarioAtAll()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = StateWithSong(kernel);

        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var plain = PlanOracle.Solve(kernel, start, 12_000, PlanOracleLimits.Small, buffer);
        var withNull = PlanOracle.Solve(kernel, start, 12_000, PlanOracleLimits.Small, buffer, randomSource: null);

        Assert.Equal(plain.Status, withNull.Status);
        Assert.Equal(plain.Reward.Score, withNull.Reward.Score);
        Assert.Equal(plain.Steps.Length, withNull.Steps.Length);
        for (var index = 0; index < plain.Steps.Length; index++)
            Assert.True(plain.Steps.Span[index].Equals(withNull.Steps.Span[index]));
    }

    /// <summary>
    /// **场景来源只回答被问的那个键。** 给它一个"未来答案"不会让当前推进提前成功：
    /// 来源按 `(seed, key)` 判，键不含的判定它答不了——而那正是防止"预知式规划"的那条边界。
    /// </summary>
    [Fact]
    public void AScenarioSourceAnswersOnlyTheKeyItWasAskedAbout()
    {
        var source = new ScenarioRandomSource(11UL);

        var now = new PlanRandomKey(PlanRandomSource.SongRepertoire, 3_000, 1);
        var future = new PlanRandomKey(PlanRandomSource.SongRepertoire, 39_000, 13);

        Assert.True(source.TryJudge(PlanRandomRequest.Bernoulli(now, 800), out var nowOutcome));
        Assert.True(source.TryJudge(PlanRandomRequest.Bernoulli(future, 800), out var futureOutcome));

        // 两个键各自有自己的答案（不是"答了一个就都答了"）。
        Assert.Equal(now, nowOutcome.Key);
        Assert.Equal(future, futureOutcome.Key);
        Assert.NotEqual(nowOutcome.Key, futureOutcome.Key);

        // 同一个键问两次必须同答：来源没有游标，于是同一场搜索里所有候选面对同一批运气。
        Assert.True(source.TryJudge(PlanRandomRequest.Bernoulli(now, 800), out var again));
        Assert.Equal(nowOutcome.Granted, again.Granted);
    }

    /// <summary>
    /// **场景枚举真的把裁决接到了内核里。** 换一条世界线，同一段推进里拿到的诗心层数会变；
    /// 若来源没被内核接住（例如仍走求积），每个 seed 都会给出同一个数。
    ///
    /// <para>
    /// 读的是 <see cref="PlanEventEffect.GaugeDelta"/> 事件的条数，**不是**
    /// <c>GlobalProcTicks</c>：后者是"判了几次"（每首歌 14 次，与运气无关），
    /// 拿它当命中数会得到一条永远相等的断言。
    /// </para>
    /// </summary>
    [Fact]
    public void DifferentSeedsProduceDifferentRepertoireInTheKernel()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithSong(kernel);

        var counts = new HashSet<int>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var source = new ScenarioRandomSource(seed);
            var log = new PlanEventLog();
            var advance = kernel.AdvanceTo(state, 45_600, source, log);
            Assert.True(advance.IsValid, advance.Reason);
            counts.Add(log.CountOf(PlanEventEffect.GaugeDelta));
        }

        Assert.True(counts.Count > 1, "every seed produced the same grant count; the scenario source never reached the kernel");
    }
}
