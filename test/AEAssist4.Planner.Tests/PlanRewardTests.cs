using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 收益的**四量分字段**（<c>docs/contracts/planner-v1.md</c> "收益与标签"）：
/// <see cref="PlanRewardBreakdown.CumulativeReward"/>、<see cref="PlanRewardBreakdown.HorizonScore"/>、
/// <see cref="PlanRewardBreakdown.TerminalValue"/>、<see cref="PlanRewardBreakdown.ReturnToGo"/>。
///
/// <para>
/// 单位只有一个：**浮点收益**。契约的老版本把"回本时刻"（毫秒）塞进收益拆解里，
/// 那是一个量纲错误——毫秒和收益相加会让"总分"变成两个不可比单位之和，
/// 而"这个方案好不好"就再也没法只看一个数。回本点如果需要，是**独立的诊断字段**
/// （时刻），不是收益的一个分量，所以这里刻意不提供它。
/// </para>
/// <para>
/// 分开记的真正考验是**标签算术** <c>ReturnToGo(s) − ReturnToGo(s') = r</c>：
/// 只有末端估值独立成字段、且不混进累积收益时，这个等式才可能成立。
/// 最后一个测试用两发玩具方案把这个等式钉死。
/// </para>
/// </summary>
public sealed class PlanRewardTests
{
    /// <summary>总分 = 累积收益 + 视界分 + 末端估值，**不含**训练标签（标签是起点属性，不是增量）。</summary>
    [Fact]
    public void ScoreSumsThreeQuantitiesAndExcludesReturnToGo()
    {
        var reward = new PlanRewardBreakdown(
            CumulativeReward: 120f,
            HorizonScore: 30f,
            TerminalValue: 5f,
            ReturnToGo: 900f);

        Assert.Equal(155f, reward.Score, 4);
        Assert.True(reward.HasScore);
        Assert.True(reward.HasTerminalValue);
        Assert.True(reward.HasReturnToGo);
        Assert.Equal(900f, reward.ReturnToGo, 4);
    }

    /// <summary>训练标签未知时是 NaN，不是 0（0 会被读成"确实没有未来了"）。</summary>
    [Fact]
    public void UnknownReturnToGoIsNaNNotZero()
    {
        var reward = new PlanRewardBreakdown(10f, 0f, 0f, float.NaN);

        Assert.False(reward.HasReturnToGo);
        Assert.True(float.IsNaN(reward.ReturnToGo));
        Assert.NotEqual(0f, reward.ReturnToGo);
        // 标签缺席不影响总分：总分只由三个收益量构成。
        Assert.True(reward.HasScore);
        Assert.Equal(10f, reward.Score, 4);
    }

    /// <summary>末端估值未知时总分**整体不可读**：三个量里缺一个，和就没有意义。</summary>
    [Fact]
    public void UnknownTerminalValueMakesScoreUnreadable()
    {
        var reward = new PlanRewardBreakdown(10f, 2f, float.NaN, 10f);

        Assert.False(reward.HasTerminalValue);
        Assert.False(reward.HasScore);
        Assert.True(float.IsNaN(reward.Score));
    }

    /// <summary>
    /// 累加：三个收益量相加，**训练标签置 NaN**。
    ///
    /// <para>
    /// 标签是"从某个起点出发还能拿多少"，两个不同起点的标签相加没有意义
    /// （第二个起点的标签已经包含了第一个起点走完之后的世界）。把标签也相加是一个很容易犯、
    /// 又很难在数值上看出来的错——所以这里把它钉成 NaN。
    /// </para>
    /// </summary>
    [Fact]
    public void PlusSumsRewardsAndInvalidatesReturnToGo()
    {
        var left = new PlanRewardBreakdown(10f, 1f, 2f, 30f);
        var right = new PlanRewardBreakdown(20f, 2f, 3f, 40f);

        var sum = left.Plus(right);
        Assert.Equal(30f, sum.CumulativeReward, 4);
        Assert.Equal(3f, sum.HorizonScore, 4);
        Assert.Equal(5f, sum.TerminalValue, 4);
        // 总分 = 30 + 3 + 5 = 38。
        Assert.Equal(38f, sum.Score, 4);
        Assert.False(sum.HasReturnToGo);
        Assert.True(float.IsNaN(sum.ReturnToGo));
    }

    /// <summary>加权是可配置的策略，不是常量：权重由调用方给，测试只验证算术。
    /// **末端估值不参与加权**：它不是"这一步的收益"，加权它等于把截断补偿重复计一次。</summary>
    [Fact]
    public void WeightedUsesCallerSuppliedWeightsAndLeavesTerminalValueOut()
    {
        var reward = new PlanRewardBreakdown(100f, 40f, 7f, float.NaN);

        Assert.Equal(100f, reward.Weighted(1f, 0f), 4);
        Assert.Equal(140f, reward.Weighted(1f, 1f), 4);
        Assert.Equal(180f, reward.Weighted(1f, 2f), 4);
    }

    /// <summary>
    /// **冻结的标签算术**：<c>ReturnToGo(s) − ReturnToGo(s') = r</c>。
    ///
    /// <para>
    /// 两发玩具方案：动作 2 收益 200，GCD 2500ms，视界 10 秒。手算（全部由玩具机制的解析式给出，
    /// 不跑第二个搜索）：
    /// </para>
    /// <list type="bullet">
    /// <item><description>起点 <c>NowMs = 0</c>、GCD 已就绪：可打时刻是 <c>[0, 2500, 5000, 7500]</c> 共 4 发
    /// → <c>ReturnToGo(s0) = 4 × 200 = 800</c>。</description></item>
    /// <item><description>打完第一发后 <c>s1.NowMs = 2500</c>：可打时刻是 <c>[2500, 5000, 7500]</c> 共 3 发
    /// → <c>ReturnToGo(s1) = 3 × 200 = 600</c>。</description></item>
    /// <item><description>再打完第二发后 <c>s2.NowMs = 5000</c>：<c>[5000, 7500]</c> 共 2 发 → <c>400</c>。</description></item>
    /// <item><description>每一步的差值都等于该步收益：<c>800 − 600 = 200</c>、<c>600 − 400 = 200</c>。</description></item>
    /// </list>
    /// <para>
    /// 这个等式只在"末端估值独立成字段、不混进累积收益"时成立：若把末端估值并进累积收益，
    /// 差值会随截断位置而变，标签就不再是<b>可加的</b>增量。
    /// 也正因为如此，等式只对<b>最优续解</b>成立——标签是价值函数，不是"随便走一步的收益"。
    /// </para>
    /// </summary>
    [Fact]
    public void ReturnToGoDifferenceEqualsStepRewardOnTwoStepToyPlan()
    {
        const long horizonMs = 10_000;
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Gcd, GcdMs = 2_500, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Kind = PlanActionKind.Gcd, GcdMs = 2_500, Potency = 200f }
            ],
            horizonMs);

        var state0 = kernel.CreateStart();
        var best = PlanAction.Of(2, PlanActionKind.Gcd, PlanTarget.Self);

        Assert.True(kernel.Apply(state0, best, out var state1, out var effective1));
        Assert.True(kernel.Apply(state1, best, out var state2, out var effective2));

        // 手算的四个读数（见方法注释）。
        Assert.Equal(800f, kernel.EstimateReturnToGo(state0, horizonMs), 4);
        Assert.Equal(600f, kernel.EstimateReturnToGo(state1, horizonMs), 4);
        Assert.Equal(400f, kernel.EstimateReturnToGo(state2, horizonMs), 4);

        var reward1 = kernel.RewardOfTransition(state0, best, state1, state0.NowMs, effective1);
        var reward2 = kernel.RewardOfTransition(state1, best, state2, state1.NowMs, effective2);
        Assert.Equal(200f, reward1, 4);
        Assert.Equal(200f, reward2, 4);

        // 冻结的标签算术，容差 1e-4f（契约给的容差）。
        Assert.Equal(reward1, kernel.EstimateReturnToGo(state0, horizonMs) - kernel.EstimateReturnToGo(state1, horizonMs), 1e-4f);
        Assert.Equal(reward2, kernel.EstimateReturnToGo(state1, horizonMs) - kernel.EstimateReturnToGo(state2, horizonMs), 1e-4f);
    }

    /// <summary>
    /// **Bellman 自洽：标签必须是价值函数，不是"还能打几下 × 单发威力"的替代量。**
    ///
    /// <para>
    /// 契约（<c>planner-v1.md</c> "收益与标签"）要求两条恒等式**都**成立：
    /// 单步差 <c>R(s) − R(s') = r</c>（钉斜率）与
    /// <c>R(s) = max over a [ r(s,a) + R(s') ]</c>（钉水平）。
    /// 前者单独可以被错标签满足——形如 <c>R + c</c> 的常数偏移在减法里抵消、在 <c>max</c> 里不抵消。
    /// </para>
    /// <para>
    /// 夹具刻意取**窗口前**那个状态（<c>Now = 2500</c>），不取起点：起点上两种标签碰巧一致，
    /// 而临近爆发窗的状态正是"替代量漏掉窗口倍率"暴露的地方。动作 2 在窗口 <c>[2500,5000)</c> 内 ×3，
    /// 且它在枚举顺序里**排在后面**——若实现只试第一个候选就返回，这里立刻红。
    /// </para>
    /// <para>手算：<c>R(2500) = max(动作1: 100 + 0, 动作2: 300 + 0) = 300</c>，不是 100。</para>
    /// </summary>
    [Fact]
    public void ReturnToGoSatisfiesBellmanConsistencyAtPreWindowState()
    {
        const long horizonMs = 5_000;
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs);

        var start = kernel.CreateStart();
        Assert.True(kernel.Apply(start, PlanAction.Wait(2_500), out var preWindow, out _));
        Assert.Equal(2_500, preWindow.NowMs);

        // 手算绝对值（钉水平）：窗口内打动作 2 = 100 × 3 = 300。
        Assert.Equal(300f, kernel.EstimateReturnToGo(preWindow, horizonMs), 1e-4f);

        // Bellman 自洽：对**合法域**取 max，且最优的那个不是枚举里的第一个。
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(preWindow, candidates, out _);
        var best = float.NegativeInfinity;
        var bestActionId = 0;
        for (var index = 0; index < count; index++)
        {
            var action = candidates[index];
            if (!kernel.IsLegal(preWindow, action, out _))
                continue;
            if (!kernel.Apply(preWindow, action, out var next, out var effectiveAtMs))
                continue;
            var successor = kernel.EstimateReturnToGo(next, horizonMs);
            if (float.IsNegativeInfinity(successor))
                continue;
            var value = kernel.RewardOfTransition(preWindow, action, next, preWindow.NowMs, effectiveAtMs) + successor;
            if (value > best)
            {
                best = value;
                bestActionId = action.ActionId;
            }
        }

        Assert.Equal(best, kernel.EstimateReturnToGo(preWindow, horizonMs), 1e-4f);
        // 最优续解确实是"窗口里打动作 2"，不是枚举排第一的动作 1。
        Assert.Equal(2, bestActionId);
    }

    /// <summary>截断补偿与训练标签是两个独立量：树里末端估值可以非零而标签仍未知（反之亦然）。</summary>
    [Fact]
    public void TerminalValueAndReturnToGoAreIndependentFields()
    {
        var withTerminalOnly = new PlanRewardBreakdown(1f, 0f, 50f, float.NaN);
        var withLabelOnly = new PlanRewardBreakdown(1f, 0f, float.NaN, 70f);

        Assert.True(withTerminalOnly.HasTerminalValue);
        Assert.False(withTerminalOnly.HasReturnToGo);
        Assert.False(withLabelOnly.HasTerminalValue);
        Assert.True(withLabelOnly.HasReturnToGo);
        Assert.NotEqual(withTerminalOnly, withLabelOnly);
    }

    /// <summary>
    /// 证据等级四档有序：<see cref="PlanEvidenceLevel.Oracle"/> 最强，
    /// 且"模型给出的"绝不等于"可证最优"。
    /// </summary>
    [Fact]
    public void EvidenceLevelsAreOrderedAndDistinct()
    {
        Assert.True(PlanEvidenceLevel.Oracle < PlanEvidenceLevel.HighBudgetTeacher);
        Assert.True(PlanEvidenceLevel.HighBudgetTeacher < PlanEvidenceLevel.Model);
        Assert.True(PlanEvidenceLevel.Model < PlanEvidenceLevel.Heuristic);
        Assert.NotEqual(PlanEvidenceLevel.Oracle, PlanEvidenceLevel.Model);
        Assert.Equal(4, Enum.GetValues<PlanEvidenceLevel>().Length);
    }
}
