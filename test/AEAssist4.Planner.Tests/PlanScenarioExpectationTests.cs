using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **场景枚举的手算期望门**（<c>docs/plans/2026-10-30-bard-top20-unblock.md</c> §8 第 3 条）：
/// "正式 teacher/MPC 须枚举小分支或独立场景采样，并验证概率和为 1、**手算期望**与世界未来不可见"。
///
/// <para>
/// 这里用一个能一眼算出答案的玩具：一发动作，50 % 给 100 分、50 % 给 0 分。
/// 真期望是 50；`floor(n·p)` 求积在第一档给 **0**（`floor(1×0.5)=0`，不大于 `floor(0×0.5)=0`），
/// 于是两条口径在同一个问题上给出 0 与 50 两个答案——而**两者都能自圆其说**，
/// 只有把期望写下来才能分辨。
/// </para>
/// <para>
/// 这个夹具故意不读任何世界事实：它要证明的是"加权这一步算对了"，
/// 而不是"诗人打得好"。用真内核做这件事会让失败同时有十几种解释。
/// </para>
/// </summary>
public sealed class PlanScenarioExpectationTests
{
    private const int ActionId = 7_409;
    private const int GrantPermille = 500;
    private const float GrantReward = 100f;
    private const long ActionAdvanceMs = 2_000;

    /// <summary>
    /// **手算：50 次命中 × 100 分 ÷ 100 条世界线 = 50。**
    ///
    /// <para>
    /// 求积给 0（第一档不命中），枚举给 50——这两个数的差就是"单轨迹冒充期望"的代价。
    /// 容差 3 分（≈ 6σ，σ = 100/√(4·100) = 5）足以证明收敛，又不至于偶发抖动。
    /// </para>
    /// </summary>
    [Fact]
    public void TheScenarioMeanMatchesTheHandComputedExpectation()
    {
        const int scenarios = 1_000;
        var seeds = new ulong[scenarios];
        for (var index = 0; index < scenarios; index++)
            seeds[index] = (ulong)(index + 1);

        var kernel = new ChanceKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];

        var ensemble = PlanScenarioEnsemble.Run(
            kernel, start, 2_000, PlanOracleLimits.Small, buffer, seeds);

        // 手算的真期望：P(命中) × 命中收益 = 0.5 × 100 = 50。
        const float expected = GrantPermille / 1_000f * GrantReward;
        // σ(均值) = 50/√1000 ≈ 1.6；容差 5 约 3σ，证明收敛又不至于偶发抖动。
        Assert.InRange(ensemble.MeanScore, expected - 5f, expected + 5f);

        // 每条世界线只可能给出 0 或 100：场景确实分成了两堆，不是同一条轨迹复制了 100 次。
        var distinct = new HashSet<float>();
        foreach (var scenario in ensemble.Scenarios)
            distinct.Add(scenario.Plan.Reward.Score);
        Assert.Equal(2, distinct.Count);
        Assert.Contains(0f, distinct);
        Assert.Contains(GrantReward, distinct);

        // 权重之和按构造恰好是 1（逐项 1/n 再累加会差几个 ulp）。
        Assert.Equal(1f, ensemble.WeightSum, 6);
    }

    /// <summary>
    /// **求积在同一道题上给的是 0，不是 50。** 这条钉的是"两条口径算的不是同一个量"：
    /// 若哪天有人把 `Quadrature` 换回采样、或把枚举换成求积，两条读数会撞在一起。
    /// </summary>
    [Fact]
    public void TheQuadratureAnswersZeroWhereTheExpectationIsFifty()
    {
        var kernel = new ChanceKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];

        var quadrature = PlanOracle.Solve(kernel, start, 2_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, quadrature.Status);
        Assert.Equal(0f, quadrature.Reward.Score, 3);
    }

    /// <summary>
    /// **单条世界线的答案就是那一条世界线的结果**，不是期望。
    ///
    /// <para>
    /// 这与"权重和是 1"互补：一条世界线的 `MeanScore` 必须**恰好**是 0 或 100，
    /// 而不是 50。若单条也给 50，说明枚举根本没在换世界线，只是在算求积。
    /// </para>
    /// </summary>
    [Fact]
    public void ASingleScenarioReportsThatScenarioNotTheAverage()
    {
        var kernel = new ChanceKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        ulong[] seeds = [17UL];

        var one = PlanScenarioEnsemble.Run(kernel, start, 2_000, PlanOracleLimits.Small, buffer, seeds);

        Assert.Equal(1f, one.WeightSum, 6);
        // 单点估不出方差：按定义是 NaN，不是 0（0 会被读成"稳定"）。
        Assert.True(float.IsNaN(one.Variance), "a single scenario has no variance; NaN is not 0");
        var score = one.MeanScore;
        Assert.True(score == 0f || score == GrantReward, $"a single scenario must report 0 or {GrantReward}, not {score}");
    }

    /// <summary>
    /// **收敛：均值靠向真期望，均值的标准误随 N 变小。**
    ///
    /// <para>
    /// 计划 §8 第 3 条把"N 的收敛依据"列为欠账，因为此前所有读数都只报"跑了多少条"。
    /// 这条测试把"跑多少条才够"变成可判的：同一组种子按 16 / 64 / 256 三段取前缀。
    /// </para>
    /// <para>
    /// **判据落在 `Variance / N` 上而不是 `Variance` 上**，因为这两件事含义不同：
    /// `PlanScenarioEnsemble.Variance` 是**单条场景收益的分布方差**（50/50 的 0 与 100 ⇒ 恒为 2500），
    /// 它**不随 N 缩小**，缩小的只是均值的标准误。第一版把判据写成"方差单调不增"，
    /// 读数直接给出 `variance 2500.0002 after 256 scenarios is still large`——
    /// 那是判据写错了，不是实现错了：方差该收敛到 2500，收敛到 0 反而说明夹具退化了。
    /// </para>
    /// <para>
    /// 所以这里的判据是三条：① 三段均值都在真期望附近（容差按 6σ 给）；② 分布方差稳定在
    /// 理论值 2500 附近（它**不该**被 N 影响）；③ 标准误 `√(Variance/N)` 单调下降——
    /// 第三条才是"跑多少条才够"的那个数。
    /// </para>
    /// </summary>
    [Fact]
    public void TheMeanConvergesAndTheStandardErrorShrinksAsScenariosGrow()
    {
        var kernel = new ChanceKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];

        // 伯努利 50 %、收益 0/100 ⇒ 单条场景的分布方差理论值是 p(1-p)·100² = 2 500。
        const float expectedSpread = 2_500f;

        var previousStandardError = float.PositiveInfinity;
        foreach (var count in new[] { 16, 64, 256 })
        {
            var seeds = new ulong[count];
            for (var index = 0; index < count; index++)
                seeds[index] = (ulong)(index + 1);

            var ensemble = PlanScenarioEnsemble.Run(kernel, start, 2_000, PlanOracleLimits.Small, buffer, seeds);

            Assert.Equal(1f, ensemble.WeightSum, 6);
            Assert.Equal(count, ensemble.ScoredCount);

            // ① 三段都落在真期望附近。容差按 6σ 给（σ = 100/√N）：N=16 时 σ=25、容差 150；
            //    N=256 时 σ=6.25、容差 37.5。宽到不会偶发红，又窄到能拦住"根本没收敛"。
            var tolerance = 6f * (GrantReward / MathF.Sqrt(count));
            Assert.InRange(ensemble.MeanScore, GrantReward * 0.5f - tolerance, GrantReward * 0.5f + tolerance);

            // ② 分布方差可读，且与 N 无关（它估的是收益分布本身，不是均值）。
            Assert.False(float.IsNaN(ensemble.Variance), $"variance went unreadable at N={count}");
            Assert.InRange(ensemble.Variance, expectedSpread * 0.5f, expectedSpread * 2f);

            // ③ 标准误必须下降——这才是"跑多少条才够"的数。
            var standardError = MathF.Sqrt(ensemble.Variance / count);
            Assert.True(
                standardError < previousStandardError,
                $"standard error {standardError} did not shrink from {previousStandardError} at N={count}");
            previousStandardError = standardError;
        }

        // 256 条之后标准误 ≈ √(2500/256) = 3.1 分（收益 0–100 的量程上 3 %）。
        // 这是"再多跑意义有限"的量化依据：要到 1 分需要 ≈ 2 500 条。
        Assert.True(previousStandardError < 4f, $"standard error {previousStandardError} after 256 scenarios is still large");
    }

    /// <summary>
    /// **同一个种子必须给出同一个答案。** 枚举的价值全在这里：种子固定 ⇒ 结果可复现，
    /// 于是"这次比上次好"是一次真实的变化，而不是又抽了一次签。
    /// </summary>
    [Fact]
    public void TheSameSeedProducesTheSameScenarioTwice()    {
        var kernel = new ChanceKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        ulong[] seeds = [3UL, 5UL, 8UL];

        var first = PlanScenarioEnsemble.Run(kernel, start, 2_000, PlanOracleLimits.Small, buffer, seeds);
        var second = PlanScenarioEnsemble.Run(kernel, start, 2_000, PlanOracleLimits.Small, buffer, seeds);

        Assert.Equal(first.MeanScore, second.MeanScore);
        Assert.Equal(first.Variance, second.Variance);
        for (var index = 0; index < first.Scenarios.Count; index++)
        {
            Assert.Equal(first.Scenarios[index].Seed, second.Scenarios[index].Seed);
            Assert.Equal(first.Scenarios[index].Plan.Reward.Score, second.Scenarios[index].Plan.Reward.Score);
        }
    }

    /// <summary>
    /// **答回来的键必须对上被问的键**，否则那一答不算数。
    ///
    /// <para>
    /// 这是"世界未来不可见"在场景枚举路径上的唯一执行点——而且它在
    /// <see cref="PlanEventEmitter"/> 里，不在来源里：一个实现得"很配合"的来源
    /// （例如缓存最近一次请求、或按 seed 而不是 (seed, key) 取值）会答出一个未来的判定，
    /// 照单全收就等于让当前决策读到未来的运气，而读数上只会显示"分数略高"，
    /// 三场 fidelity 也不报警（它们不经过 MPC）。
    /// </para>
    /// <para>
    /// 判据分两半：第一半证明这个坏来源确实在"答错"，第二半证明发射器**没有**采用它，
    /// 而是退回求积（第一档不命中）。
    /// </para>
    /// <para>
    /// 注意这条测试打的是发射器而不是内核：`BardPlanningKernel` 的随机判定全部经
    /// `PlanEventEmitter` 裁决，校验点在那一层。自己直接调 `IPlanRandomSource` 的内核
    /// （例如本文件的 `ChanceKernel`）绕过了它，那是该内核自己的责任。
    /// </para>
    /// </summary>
    [Fact]
    public void ASourceThatAnswersTheWrongKeyIsNotBelieved()
    {
        var asked = new PlanRandomKey(PlanRandomSource.HawksEye, 2_000, 1);
        var request = PlanRandomRequest.Bernoulli(asked, GrantPermille);

        // ① 这个来源对每个请求都答"未来那一刻命中"——它就是那种会预知未来的实现。
        var peeking = new FutureAnsweringSource();
        Assert.True(peeking.TryJudge(request, out var wrong));
        Assert.Equal(FutureAnsweringSource.FutureKey, wrong.Key);
        Assert.True(wrong.Granted);

        // ② 发射器不信它：裁决退回求积（这一档 `floor(1×0.5)=0` 不大于 `floor(0×0.5)=0` ⇒ 不命中），
        //    并且答案的键是被问的那个，不是来源塞回来的那个。
        var emitter = new PlanEventEmitter(sink: null, epoch: 0, peeking);
        Assert.True(emitter.TryJudge(request, out var judged));
        Assert.Equal(asked, judged.Key);
        Assert.False(judged.Granted);
        Assert.False(emitter.Stopped);
    }

    /// <summary>
    /// 一个**故意答错键**的场景来源：不论被问什么，都回答"未来那一刻命中"。
    ///
    /// <para>
    /// 现实中它不会有这么露骨的名字，但形状很常见——例如实现里缓存"最近一次请求"、
    /// 或按 (seed) 而不是 (seed, key) 取值。
    /// </para>
    /// </summary>
    private sealed class FutureAnsweringSource : IPlanRandomSource
    {
        public static readonly PlanRandomKey FutureKey =
            new(PlanRandomSource.HawksEye, 99_000, 7);

        public bool TryJudge(in PlanRandomRequest request, out PlanRandomOutcome outcome)
        {
            _ = request;
            outcome = new PlanRandomOutcome(FutureKey, granted: true);
            return true;
        }
    }

    /// <summary>
    /// 一发动作、一个 50 % 的机会节点，收益直接由裁决决定。
    ///
    /// <para>
    /// 判定的键取 <c>(动作 id, 落地时刻)</c>：它不含"现在是第几条世界线"，
    /// 于是同一场搜索里两个候选面对同一批运气（配对比较），
    /// 而不同 seed 面对不同的运气（场景枚举）。
    /// </para>
    /// </summary>
    private sealed class ChanceKernel : IPlanningKernel
    {
        private const long HorizonMs = 2_000;

        public PlannerState CreateStart()
        {
            var state = default(PlannerState);
            state.NowMs = 0;
            state.GcdDurationMs = 2_500;
            state.GcdRemainingMs = 0;
            state.Hp = 100_000;
            state.MaxHp = 100_000;
            state.CombatEndMs = PlannerClock.UnknownMs;
            state.Versions = PlanStateVersions.Initial;
            return state;
        }

        public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
        {
            if (action.IsWait)
            {
                var legal = action.WaitUntilMs > state.NowMs;
                reason = legal ? null : "wait must move forward";
                return legal;
            }

            if (action.ActionId != (uint)ActionId)
            {
                reason = "unknown action";
                return false;
            }

            reason = null;
            return true;
        }

        public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
        {
            truncated = false;
            if (destination.IsEmpty)
                return 0;

            destination[0] = PlanAction.Of(ActionId, PlanActionKind.Gcd, PlanTarget.Self);
            var count = 1;

            if (count < destination.Length)
            {
                var until = state.NowMs + ActionAdvanceMs;
                if (until <= HorizonMs)
                    destination[count++] = PlanAction.Wait(until);
            }

            return count;
        }

        // 无场景那条：走求积（与 `BardPlanningKernel` 同一分工）。
        public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
        {
            nextState = state;
            effectiveAtMs = state.NowMs;

            if (action.IsWait)
            {
                nextState.AdvanceTo(action.WaitUntilMs);
                effectiveAtMs = action.WaitUntilMs;
                return true;
            }

            if (action.ActionId != (uint)ActionId)
                return false;

            var target = Math.Min(state.NowMs + ActionAdvanceMs, HorizonMs);
            nextState.AdvanceTo(target);
            effectiveAtMs = target;

            // 求积：第一档判不命中（`floor(1×0.5)=0` 不大于 `floor(0×0.5)=0`）。
            var key = new PlanRandomKey(PlanRandomSource.HawksEye, effectiveAtMs, 1);
            nextState.Mp = PlanRandomSampler.Quadrature(PlanRandomRequest.Bernoulli(key, GrantPermille)) ? 1u : 0u;
            return true;
        }

        public bool Apply(
            in PlannerState state,
            in PlanAction action,
            IPlanRandomSource? source,
            out PlannerState nextState,
            out long effectiveAtMs)
        {
            if (source is null)
                return Apply(state, action, out nextState, out effectiveAtMs);

            nextState = state;
            effectiveAtMs = state.NowMs;

            if (action.IsWait)
            {
                nextState.AdvanceTo(action.WaitUntilMs);
                effectiveAtMs = action.WaitUntilMs;
                return true;
            }

            if (action.ActionId != (uint)ActionId)
                return false;

            var target = Math.Min(state.NowMs + ActionAdvanceMs, HorizonMs);
            nextState.AdvanceTo(target);
            effectiveAtMs = target;

            var key = new PlanRandomKey(PlanRandomSource.HawksEye, effectiveAtMs, 1);
            if (!source.TryJudge(PlanRandomRequest.Bernoulli(key, GrantPermille), out var outcome))
                return false;

            nextState.Mp = outcome.Granted ? 1u : 0u;
            return true;
        }

        public float RewardOfTransition(
            in PlannerState before,
            in PlanAction action,
            in PlannerState after,
            long fromMs,
            long toMs)
        {
            if (!action.HasAction || action.ActionId != (uint)ActionId)
                return 0f;

            return after.Mp != 0 ? GrantReward : 0f;
        }

        public float HorizonScore(in PlannerState state, long horizonMs) => 0f;

        public bool IsTerminal(in PlannerState state, long horizonMs) => state.NowMs >= horizonMs;

        public bool AdvanceToNextEvent(
            in PlannerState state,
            long horizonMs,
            out PlannerState nextState,
            out PlanEventKey atMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        public float EstimateTerminalValue(in PlannerState state, long horizonMs) => 0f;

        public float EstimateReturnToGo(in PlannerState state, long horizonMs) => 0f;
    }
}
