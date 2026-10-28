using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **反例回灌**（P4 第 4 条）：挑出"选错且代价显著"的样本，按后悔值排序。
///
/// <para>
/// 计划 §10.4 要求状态分布"有针对性的反例"，并"候选探索不能永久由当前模型封死"。
/// 这组测试钉住三件事：
/// </para>
/// <list type="number">
/// <item><description>真实域上确实存在大后悔值的反例（实测 260）；</description></item>
/// <item><description>后悔值小的"选错"**不算**反例——否则预算花在噪声上；</description></item>
/// <item><description>排序按后悔值降序，读不出的排最后（不占据采集队列头）。</description></item>
/// </list>
/// </summary>
public sealed class PlanCounterExampleTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>给一个状态的全部候选打优势标签。</summary>
    private static PlanAdvantageLabel[] LabelAll(
        IPlanningKernel kernel,
        in PlannerState state,
        Span<PlanAction> buffer,
        out float value)
    {
        var horizon = state.NowMs + 1_200;
        value = BardExactValue.ReturnToGo(kernel, state, horizon, PlanOracleLimits.Small, buffer);
        var count = kernel.CandidateActions(state, buffer, out _);
        var labels = new List<PlanAdvantageLabel>();
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(state, buffer[index], out var next, out var effectiveAtMs))
                continue;
            labels.Add(new PlanAdvantageLabel(
                StateKey: state.ComputeCheapKey(),
                AtMs: state.NowMs,
                ActionId: buffer[index].ActionId,
                ActionKind: buffer[index].Kind,
                Target: buffer[index].Target,
                Reward: kernel.RewardOfTransition(state, buffer[index], next, state.NowMs, effectiveAtMs),
                NextValue: BardExactValue.ReturnToGo(
                    kernel, next, state.NowMs + 1_200, PlanOracleLimits.Small, buffer),
                Value: value));
        }

        return labels.ToArray();
    }

    /// <summary>
    /// **真实域上存在代价显著的反例**：最强的那个约 260。
    ///
    /// <para>
    /// 判据两侧：反例必须存在（否则"回灌"无事可做），且最强反例的后悔值必须**显著**
    /// （不是 0.2 那种噪声）。实测最优 `3558`(`A=0.00`)、最差 `101`(`A=-260.00`)。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealDomainContainsCostlyCounterExamples()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var labels = LabelAll(kernel, start, buffer, out var value);
        Assert.False(float.IsNaN(value), "the fixture needs a computable V");

        var destination = new PlanCounterExample[PlanCapacity.CandidateActions];
        var count = PlanCounterExampleMiner.Mine(labels, minRegret: 1f, destination, out var truncated);
        Assert.False(truncated, "the buffer must hold every counter-example in this fixture");
        Assert.True(count > 0, "the real domain must contain mischoices worth feeding back");

        PlanCounterExampleMiner.SortByRegretDescending(destination.AsSpan(0, count));
        var worst = destination[0];

        Assert.True(worst.IsUsable);
        Assert.True(worst.IsMischoice);
        // 实测最强反例的后悔值是 260；给一个宽区间避免夹具微调就红。
        Assert.InRange(worst.Regret, 50f, 1000f);
        // 被选的确实更差。
        Assert.True(worst.ChosenAdvantage < worst.BestAdvantage);
    }

    /// <summary>
    /// **后悔值小的"选错"不算反例**——阈值真的在起作用。
    ///
    /// <para>
    /// 用一个极高的阈值跑同一批标签：反例数必须变成 0。
    /// 若实现忽略阈值，这条会红。它挡的是"把每个非最优选择都当反例"，
    /// 那会让回灌预算摊在几乎正确的选择上。
    /// </para>
    /// </summary>
    [Fact]
    public void AHighThresholdFiltersOutCheapMischoices()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var labels = LabelAll(kernel, start, buffer, out _);

        var destination = new PlanCounterExample[PlanCapacity.CandidateActions];
        var low = PlanCounterExampleMiner.Mine(labels, minRegret: 1f, destination, out _);
        var high = PlanCounterExampleMiner.Mine(labels, minRegret: 10_000f, destination, out _);

        Assert.True(low > 0);
        Assert.Equal(0, high);
    }

    /// <summary>
    /// **阈值必须为正**：0 会让"每个非最优选择都是反例"，负值更荒谬。
    /// </summary>
    [Fact]
    public void ANonPositiveThresholdIsRejected()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var labels = LabelAll(kernel, start, buffer, out _);
        var destination = new PlanCounterExample[PlanCapacity.CandidateActions];

        Assert.Throws<ArgumentOutOfRangeException>(
            () => PlanCounterExampleMiner.Mine(labels, minRegret: 0f, destination, out _));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PlanCounterExampleMiner.Mine(labels, minRegret: -5f, destination, out _));
    }

    /// <summary>
    /// **排序按后悔值降序，且 NaN 排最后。**
    ///
    /// <para>
    /// 采集顺序就是回灌顺序，"错得最狠的先采"是这条流水线的意义所在。
    /// 读不出的反例不该占据队列头——否则第一轮预算会花在测不出来的样本上。
    /// </para>
    /// </summary>
    [Fact]
    public void SortingPutsTheWorstFirstAndUnknownLast()
    {
        var examples = new[]
        {
            new PlanCounterExample(1, 0, 10, 20, -1f, 0f, PlanTarget.Self),   // regret 1
            new PlanCounterExample(1, 0, 11, 20, -50f, 0f, PlanTarget.Self),  // regret 50
            new PlanCounterExample(1, 0, 12, 20, float.NaN, 0f, PlanTarget.Self), // unknown
            new PlanCounterExample(1, 0, 13, 20, -5f, 0f, PlanTarget.Self)    // regret 5
        };

        PlanCounterExampleMiner.SortByRegretDescending(examples);

        Assert.Equal(11, examples[0].ChosenActionId);
        Assert.Equal(13, examples[1].ChosenActionId);
        Assert.Equal(10, examples[2].ChosenActionId);
        // NaN 的最后。
        Assert.Equal(12, examples[3].ChosenActionId);
    }

    /// <summary>
    /// **被选的就是最优时不算反例**——否则每个状态都会产出"反例"，回灌失去意义。
    /// </summary>
    [Fact]
    public void ChoosingTheOptimalActionIsNotACounterExample()
    {
        // 优势定义是 A = r + V(s') − V(s)；这里 V(s)=660。
        // 最优动作取到 A=0（即 r + V(s') = 660），被选动作取到 A=-260（r + V(s') = 400）。
        var optimal = new PlanAdvantageLabel(
            StateKey: 7, AtMs: 0, ActionId: 3558, ActionKind: PlanActionKind.Gcd,
            Target: PlanTarget.Self, Reward: 0f, NextValue: 660f, Value: 660f);
        var worse = optimal with { ActionId = 101, Reward = 0f, NextValue = 400f };

        var destination = new PlanCounterExample[4];
        var count = PlanCounterExampleMiner.Mine([optimal, worse], minRegret: 1f, destination, out _);

        // 只有一个反例：被选的 101（后悔 260）。3558 是最优，不是反例。
        Assert.Equal(1, count);
        Assert.Equal(101, destination[0].ChosenActionId);
        Assert.Equal(3558, destination[0].BestActionId);
        Assert.Equal(260f, destination[0].Regret, 3);
    }

    /// <summary>
    /// **截断必须可观测**：缓冲装不下时的条数不能自称"只有这么多反例"。
    /// </summary>
    [Fact]
    public void TruncationIsReportedRatherThanHidden()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var labels = LabelAll(kernel, start, buffer, out _);

        var tiny = new PlanCounterExample[1];
        var count = PlanCounterExampleMiner.Mine(labels, minRegret: 1f, tiny, out var truncated);

        Assert.Equal(1, count);
        Assert.True(truncated, "an undersized buffer must report truncation, not silently report one example");
    }
}
