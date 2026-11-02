using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **真正的 <c>V</c>**：<see cref="BardExactValue.ReturnToGo"/> 用小视域 oracle 的已证最优值
/// 充当 return-to-go，并在这里被两条契约硬要求检验。
///
/// <para>
/// 为什么这组测试是 P4 的前置：P4 第一条是"先实现正确 <c>V</c>/优势标签与表示，再选择函数类"。
/// 在此之前 <see cref="BardPlanningKernel.EstimateReturnToGo"/> 对**所有**非末端状态返回 `NaN`，
/// 于是六格课程上的 `IsValueEstimate` 全为假——标签只是"这条轨迹已经赚到的"，
/// 拿它训练等于让模型复述累计奖励。
/// </para>
/// <para>
/// 契约（`planner-v1.md`）给出两条可机械检查的判据，缺一不可：
/// </para>
/// <list type="number">
/// <item><description><b>Bellman 自洽（水平）</b>：`V(s) = max_a [ r(s,a) + V(s') ]`。</description></item>
/// <item><description><b>单步差（斜率）</b>：沿最优轨迹 `V(s) − V(s') = r`。</description></item>
/// </list>
/// <para>
/// 第 2 条单独不够：形如 `V + c` 的错标签能过它（常数在减法里抵消），只有第 1 条能揭发。
/// </para>
/// </summary>
public sealed class BardExactValueTests
{
    // 小视域：oracle 在这些档位上实测全部自证最优（h=600/1200/1800 分别 88/4216/182099 节点）。
    private static readonly long[] ProvableHorizons = [600, 1_200, 1_800];

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **Bellman 自洽**：`V(s)` 必须等于"任选一发合法动作 + 从那个状态继续"的最大值。
    ///
    /// <para>
    /// 这是"正确 <c>V</c>"的定义本身。一个只在末尾多加了常数、或把累计奖励当 V 的实现，
    /// 会在这条上露出差距，而在单步差上不会。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(1800)]
    public void ValueSatisfiesTheBellmanEquation(long horizonMs)
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;
        var horizon = start.NowMs + horizonMs;

        var value = BardExactValue.ReturnToGo(kernel, start, horizon, limits, buffer);
        Assert.False(float.IsNaN(value), $"h={horizonMs}: V must be computable at a provable horizon");

        var best = float.NegativeInfinity;
        var bestAction = -1;
        var expansions = 0;
        var candidateCount = kernel.CandidateActions(start, buffer, out var truncated);
        Assert.False(truncated, "the candidate buffer must not truncate, or the max is taken over a subset");

        for (var index = 0; index < candidateCount; index++)
        {
            var action = buffer[index];
            if (!kernel.Apply(start, action, out var next, out var effectiveAtMs))
                continue;

            var reward = kernel.RewardOfTransition(start, action, next, start.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                continue;

            var nextValue = BardExactValue.ReturnToGo(kernel, next, horizon, limits, buffer);
            if (float.IsNaN(nextValue))
                continue;

            expansions++;
            if (reward + nextValue > best)
            {
                best = reward + nextValue;
                bestAction = action.ActionId;
            }
        }

        Assert.True(expansions > 0, $"h={horizonMs}: the fixture needs at least one expandable successor");
        Assert.InRange(best - value, -0.01f, 0.01f);

        // **Bellman 的两侧都已成立还不够——两侧可能同时被同一个常数偏移污染。**
        //
        // 我实测过这个漏洞：把实现改成 `return Score + 100f`，
        // 上面那条 `best - value` **仍然为 0**（两边都 +100），6 条测试全绿。
        // 那正是契约警告的形状：`V + c` 在减法里抵消。
        //
        // 所以还要把 `value` 钉到**一个不经过被测函数的**独立读数上：
        // oracle 自己报的 `Reward.Score`。它是同一道题的解，
        // 但走的是 `PlanOracle.Solve` 的出口，不经过 `BardExactValue`。
        var independent = PlanOracle.Solve(kernel, start, horizon, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, independent.Status);
        Assert.True(independent.OptimalityProven);
        Assert.InRange(value - independent.Reward.Score, -0.01f, 0.01f);

        Assert.True(bestAction >= 0);
    }

    /// <summary>
    /// **单步差**：沿最优轨迹相邻两步，`V(s) − V(s')` 必须等于那一步的收益。
    ///
    /// <para>
    /// 它钉的是**斜率**。与 Bellman 那条一起用，才能同时挡住"加了个常数"与"整体缩放"。
    /// </para>
    /// </summary>
    [Fact]
    public void ValueDecreasesByExactlyTheStepReward()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;
        var horizon = start.NowMs + 1_800;

        // 取最优方案的前两步：先解一次，再按方案走。
        var result = PlanOracle.Solve(kernel, start, horizon, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.OptimalityProven);

        var state = start;
        var checkedSteps = 0;
        foreach (var step in result.Steps.ToArray())
        {
            if (state.NowMs >= horizon)
                break;

            // **推进步必须真的推进状态**。这里原来写的是 `if (step.IsAdvance ...) continue;`，
            // 也就是把推进步整个跳过、状态停在原地，然后拿"本该在 t=600ms 才打的那一发"去
            // 在 t=0 上结算 —— 于是量出来的从来不是"方案里那一步"，而是"同一发在更早时刻"。
            //
            // 织入槽判据（`!spec.IsGcd && state.IsGcdReady && state.GcdDurationMs > 0`）落地之前，
            // 那种错位的动作**恰好**还是合法的，两条路径的差只在收益相减时抵消掉，所以差值仍是
            // 0.01 以内；判据落地之后，错位的那一发变成"GCD 就绪时的 oGCD"，而规划器在方案里
            // 那个位置放的是**别的**动作（`3562` 而不是 `3558`，差 180 = 侧风诱导箭与九天的威力差），
            // 于是 V 的差与这一步的收益对不上。
            //
            // 教训：轨迹回放类断言里"跳过不结算的步"等于换了一条轨迹去量；该推就得推。
            if (step.IsAdvance)
            {
                var advanced = kernel.AdvanceTo(state, step.AdvancedToMs, PlanRandomOutcome.None, events: null);
                if (!advanced.IsValid)
                    break;
                state = advanced.NextState;
                continue;
            }

            if (!kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
                continue;

            var reward = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                continue;

            var before = BardExactValue.ReturnToGo(kernel, state, horizon, limits, buffer);
            var after = BardExactValue.ReturnToGo(kernel, next, horizon, limits, buffer);
            if (float.IsNaN(before) || float.IsNaN(after))
                break;

            Assert.InRange(before - after - reward, -0.01f, 0.01f);
            checkedSteps++;
            state = next;

            if (checkedSteps >= 2)
                break;
        }

        Assert.True(checkedSteps > 0, "the fixture must yield at least one checkable optimal step");
    }

    /// <summary>
    /// **它与内核那个 `NaN` 是不同的东西，且这一点必须可分辨。**
    ///
    /// <para>
    /// `BardPlanningKernel.EstimateReturnToGo` 对所有非末端状态返回 `NaN`（那是诚实但无用的答案）；
    /// <see cref="BardExactValue.ReturnToGo"/> 在小视域上给出真值。
    /// 这条钉住"两者确实不同"，防止将来有人把内核那个 `NaN` 换成 0 或反过来，
    /// 让这层区分静默消失。
    /// </para>
    /// <para>
    /// 同时守住反向：**大视域上它仍然返回 `NaN`**——不能因为"能算小视域"就假装能算大视域。
    /// </para>
    /// </summary>
    [Fact]
    public void ItIsARealValueOnProvableHorizonsAndNaNBeyondThem()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // ① 小视域：真值，而内核那个仍是 NaN（两者是不同层次的答案）。
        var provable = BardExactValue.ReturnToGo(kernel, start, start.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        Assert.False(float.IsNaN(provable));
        Assert.True(provable > 0f, "a real V on the bard domain must be positive");
        Assert.True(
            float.IsNaN(kernel.EstimateReturnToGo(start, start.NowMs + 1_800)),
            "the kernel's own EstimateReturnToGo is still NaN here; BardExactValue is the layer that computes it");

        // ② 大视域：oracle 证不出最优 ⇒ 必须回到 NaN，而不是给一个"看起来像 V"的数。
        //    h=12 000 在实测中 proven=0（见 PlanCurriculum 的注释与 teacher-labels 的读数）。
        Assert.True(
            float.IsNaN(BardExactValue.ReturnToGo(kernel, start, start.NowMs + 12_000, PlanOracleLimits.Small, buffer)),
            "beyond the provable horizon it must return NaN, not a plausible-looking number");
    }

    /// <summary>
    /// **可用边界的成因是预算，不是问题不可解**——这条把成因钉住，防止下一步选错方向。
    ///
    /// <para>
    /// 实测（`PlanOracleLimits.Small`，500 000 节点）：
    /// </para>
    /// <code>
    /// h= 1800: proven=True   nodes=182099  budgetReached=False  V=1040.00
    /// h= 2000: proven=False  nodes=500004  budgetReached=True   V=NaN
    /// </code>
    /// <para>
    /// 把"预算不够"误读成"没有精确 V"，会让人去设计近似估值；
    /// 而它实际上说明**该做的是更好的搜索或更大的预算**。
    /// 判据：越界的那一档必须 `BudgetReached == true`（是预算挡住），
    /// 而**不是** `Feasible == false`（问题无解）。
    /// </para>
    /// </summary>
    [Fact]
    public void BeyondTheBoundaryTheCauseIsTheBudgetNotTheProblem()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;

        // 边界内侧：已证最优，且**没有**触顶。
        var inside = PlanOracle.Solve(kernel, start, start.NowMs + 1_800, limits, buffer);
        Assert.True(inside.OptimalityProven);
        Assert.False(inside.Statistics.BudgetReached);
        Assert.False(float.IsNaN(BardExactValue.ReturnToGo(kernel, start, start.NowMs + 1_800, limits, buffer)));

        // 边界外侧：**仍然是 Feasible**（有解，问题可解），但因为触顶而证不出最优。
        var outside = PlanOracle.Solve(kernel, start, start.NowMs + 2_000, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, outside.Status);
        Assert.False(outside.OptimalityProven, "h=2000 must not be proven under the small budget");
        Assert.True(
            outside.Statistics.BudgetReached,
            "the boundary must be caused by the node budget, not by infeasibility or a shallow cap");
        Assert.True(float.IsNaN(BardExactValue.ReturnToGo(kernel, start, start.NowMs + 2_000, limits, buffer)));
    }

    /// <summary>
    /// **V 在整个可达状态集上都算得出，而且它真的有分辨力**——这是 P4 就绪的判据。
    ///
    /// <para>
    /// P4 要拿 V 当训练目标，前提有两条，缺一不可：
    /// </para>
    /// <list type="number">
    /// <item><description>**覆盖**：不能只有起点算得出。一个只在起点可用的 V 训不出东西。</description></item>
    /// <item><description>**分辨力**：不同的状态要给出不同的 V。若所有状态都映射到同一个数，
    /// 那它是个常数，模型学它等于学"平均值"。</description></item>
    /// </list>
    /// <para>
    /// 实测（视域 = 每个状态自己的 `NowMs + 1200`，即**绝对时刻**且保持相同剩余窗口）：
    /// 采样 99 个可达状态，**全部**算得出 V，落在 **9 个不同取值**上
    /// （260/400/640/660/675/680/685/700/1040）。所以两条都成立。
    /// </para>
    /// <para>
    /// 注意这里必须按状态自己的 `NowMs` 加窗口。我第一次写死 `seed.NowMs + 1200`，
    /// 深度 2 的状态 `NowMs = 2500` 已经越过那个时刻，`PlanOracle.Solve` 直接抛
    /// "horizon must be at or after now"——正是这个仓踩过五次的相对/绝对混用。
    /// </para>
    /// </summary>
    [Fact]
    public void TheValueIsComputableAndInformativeAcrossReachableStates()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;

        // 采两层的可达状态。
        var states = new List<PlannerState> { start };
        var firstRow = new List<PlannerState>();
        var firstCount = kernel.CandidateActions(start, buffer, out _);
        for (var index = 0; index < firstCount; index++)
        {
            if (kernel.Apply(start, buffer[index], out var next, out _))
                firstRow.Add(next);
        }

        states.AddRange(firstRow);
        foreach (var parent in firstRow)
        {
            var count = kernel.CandidateActions(parent, buffer, out _);
            for (var index = 0; index < count; index++)
            {
                if (kernel.Apply(parent, buffer[index], out var next, out _))
                    states.Add(next);
            }
        }

        Assert.True(states.Count > 50, $"the fixture needs a broad state set, got {states.Count}");

        var values = new HashSet<float>();
        var computed = 0;
        foreach (var state in states)
        {
            // **绝对时刻**：每个状态各自保留相同的剩余窗口。
            var value = BardExactValue.ReturnToGo(kernel, state, state.NowMs + 1_200, limits, buffer);
            if (float.IsNaN(value))
                continue;
            computed++;
            values.Add(value);
        }

        // ① 覆盖：绝大多数可达状态都要算得出。
        Assert.True(
            computed >= states.Count * 9 / 10,
            $"V must be computable on the reachable set, computed only {computed}/{states.Count}");

        // ② 分辨力：不能塌成一个常数。
        Assert.True(
            values.Count >= 5,
            $"V must distinguish states, but all computed values collapsed to {values.Count} distinct value(s)");
    }

    /// <summary>
    /// **小视域的真值随视域单调不减**——多打一会儿不可能更差。
    ///
    /// <para>
    /// 这条挡的是"把某个常数当 V"：若实现返回常数，三个视域会给出同一个值。
    /// 它也顺带证明真值确实随视域变化，而不是偶尔相等。
    /// </para>
    /// </summary>
    [Fact]
    public void TheValueGrowsWithTheHorizon()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var values = new float[ProvableHorizons.Length];
        for (var index = 0; index < ProvableHorizons.Length; index++)
        {
            values[index] = BardExactValue.ReturnToGo(
                kernel, start, start.NowMs + ProvableHorizons[index], PlanOracleLimits.Small, buffer);
            Assert.False(float.IsNaN(values[index]), $"h={ProvableHorizons[index]} must be provable");
        }

        for (var index = 1; index < values.Length; index++)
        {
            Assert.True(
                values[index] > values[index - 1],
                $"V must strictly grow with the horizon: h={ProvableHorizons[index - 1]} -> {values[index - 1]}, "
                + $"h={ProvableHorizons[index]} -> {values[index]}");
        }
    }
}
