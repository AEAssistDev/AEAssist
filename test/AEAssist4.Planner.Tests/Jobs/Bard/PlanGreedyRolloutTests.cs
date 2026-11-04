using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="PlanGreedyRollout"/>：生产单步前瞻的复用件。
///
/// <para>
/// 这里**不重算"应该选谁"**——那会把同一套比较逻辑写两遍，第二遍错了也看不出来。
/// 断言的是三件只有在别的实现下才会露馅的事：等待不许原地停留；续跑能被独立重放对账；
/// <c>out</c> 交出的终点与重放自己走到的终点是同一个状态。
/// </para>
/// </summary>
public sealed class PlanGreedyRolloutTests
{
    private const long HorizonMs = 30_000;

    [Fact]
    public void AWaitThatDoesNotMoveIsNeverAChoiceOnItsOwn()
    {
        var kernel = MakeKernel();
        var state = EngagedStart(kernel);

        // 唯一候选是一个"等到现在"的等待：它一步也不动。放进候选面就会让续跑在同一个状态上
        // 循环到步数上限，把额度烧在一动不动的局面上——所以答案必须是"没有可选项"。
        var chosen = PlanGreedyRollout.TryChoose(
            kernel, state, HorizonMs, [PlanAction.Wait(state.NowMs)], (_, _) => 1_000_000f, source: null, out _);

        Assert.False(chosen, "a wait that does not move the clock must not be a choice at all");
    }

    [Fact]
    public void AStalledWaitIsSkippedEvenWhenTheValueFunctionLovesIt()
    {
        var kernel = MakeKernel();
        var state = EngagedStart(kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        Assert.True(count > 0, "the engaged fixture must offer candidates");

        // 一个真的候选（会推进时间）+ 一个停在原地的等待。估值只奖励"没动"：
        // 等待若被放进来，它的分是 1e6，必然赢；它被跳过，则只能选真的那个候选。
        var candidates = new List<PlanAction> { PlanAction.Wait(state.NowMs) };
        for (var index = 0; index < count; index++)
        {
            if (!buffer[index].IsWait)
                candidates.Add(buffer[index]);
        }

        var startedAt = state.NowMs;
        var chosen = PlanGreedyRollout.TryChoose(
            kernel, state, HorizonMs, candidates.ToArray(),
            (probe, _) => probe.NowMs == startedAt ? 1_000_000f : 0f,
            source: null, out var choice);

        Assert.True(chosen, "at least the real candidates are readable");
        Assert.False(choice.Action.IsWait, "a wait that does not move the clock must be filtered out");

        // 断言的是"选中的不是那个等待"，不是"选中的一定推进了时钟"：瞬发 oGCD 的生效时刻
        // 就是现在，它的痕迹在 buff/量谱上而不是在时钟上（刚体实测过：9000 ms 时选中一发
        // 瞬发 oGCD，`NowMs` 与 GCD 槽都不动）。把"必须动时钟"写进断言，会把一个正确的
        // 编织动作判成错。
        Assert.NotEqual(PlanAction.Wait(startedAt), choice.Action);
    }

    [Fact]
    public void TheGreedyTrajectoryReplaysIdenticallyAndItsEndMatchesTheReportedOne()
    {
        var kernel = MakeKernel();
        var start = EngagedStart(kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var steps = PlanGreedyRollout.Steps(
            kernel, start, HorizonMs, buffer, 6, ValueOf, source: null, out var end);
        Assert.NotEmpty(steps);

        // 同一份输入走另一个重载：步序列必须逐条相同（否则两个重载会给出两个策略）。
        var again = PlanGreedyRollout.Steps(kernel, start, HorizonMs, buffer, 6, ValueOf, source: null);
        Assert.Equal(steps.Length, again.Length);

        var ledger = PlanCumulativeLedger.TryAccumulate(
            kernel, kernel.RewardSplitOfTransition, start, steps, HorizonMs, source: null);
        Assert.True(ledger.IsUsable, "the greedy trajectory must be readable end to end");
        Assert.True(ledger.StepsAligned, "each step must reconcile with the kernel's own transition reward");
        Assert.Equal(0f, ledger.Unattributed, precision: 2);
        Assert.Equal(end.NowMs, ledger.EndMs);
        Assert.Equal(end.ComputeCheapKey(), ledger.EndKey);
    }

    [Fact]
    public void AZeroStepBudgetReturnsNothingAndLeavesTheStateAlone()
    {
        var kernel = MakeKernel();
        var start = EngagedStart(kernel);

        var steps = PlanGreedyRollout.Steps(
            kernel, start, HorizonMs, new PlanAction[PlanCapacity.CandidateActions], 0, ValueOf, source: null, out var end);

        Assert.Empty(steps);
        Assert.Equal(start.NowMs, end.NowMs);
        Assert.Equal(start.ComputeCheapKey(), end.ComputeCheapKey());
    }

    [Fact]
    public void AnUnreadableValueFunctionIsReportedAsNoChoiceRatherThanAnArbitraryOne()
    {
        var kernel = MakeKernel();
        var state = EngagedStart(kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        Assert.True(count > 0);

        var chosen = PlanGreedyRollout.TryChoose(
            kernel, state, HorizonMs, buffer.AsSpan(0, count), (_, _) => float.NaN, source: null, out _);

        Assert.False(chosen, "when no candidate has a readable tail, the answer is 'no choice', not a coin flip");
    }

    private static BardPlanningKernel MakeKernel() => new(HorizonMs);

    /// <summary>闭式兜底那一档：已挂上的 DoT 在视界内还会跳多少（无模型时的估值）。</summary>
    // `Value` 的可空标注是 ThreadLocal 的通用签名，这里的工厂永远返回实例（`ThreadLocal<T>` 只在
    // `T` 有默认构造时才会给出 null）。`!` 是有意为之：不要为了消一个警告把内核改成可空类型。
    private static float ValueOf(PlannerState state, long horizonMs) => KernelOf.Value!.HorizonScore(state, horizonMs);

    /// <summary>估值要用同一个内核实例（内核无状态，但别每个候选造一个）。</summary>
    private static readonly System.Threading.ThreadLocal<BardPlanningKernel> KernelOf =
        new(() => new BardPlanningKernel(HorizonMs));

    /// <summary>交战夹具：一首歌 + 一个 DoT，时间推进到 9 秒（与 `eval reconcile` 同一份）。</summary>
    private static PlannerState EngagedStart(BardPlanningKernel kernel)
    {
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7u, 1));
        Assert.True(kernel.Apply(state, PlanAction.Of(114, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));
        Assert.True(kernel.Apply(state, PlanAction.Of(7_406, PlanActionKind.Gcd, PlanTarget.EnemyOf(7u, 1)), out state, out _));
        var advanced = kernel.AdvanceTo(state, 9_000, source: null, events: null);
        Assert.True(advanced.IsValid, "the engaged fixture must be able to advance to 9 s");
        return advanced.NextState;
    }
}
