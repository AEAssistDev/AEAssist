using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **累计拆账的门**（P0.5）：整条轨迹的 <c>Direct + Dot + Party</c> 必须逐段、逐条地与内核
/// 自己算的 <c>RewardOfTransition</c> 对齐，未归因必须为 0。
///
/// <para>
/// 为什么单段等式不够：单段拆账（<see cref="BardRewardTests"/> 里那三条）只保证"这一段三段和
/// == 这一段总数"。它抓不到**区间端点重叠**——每一段都对得上，加起来却多记了一笔。
/// 实测就是这么发生的：首步用固定 6 秒窗、续跑又从生效时刻起算，两条 DoT 跳被记了两遍，
/// 于是"贪心续跑"看起来比"最优"还高。这个类型的存在理由就是把总数也变成逐段可查的等式。
/// </para>
/// </summary>
public sealed class PlanCumulativeLedgerTests
{
    private const int CausticBite = 7_406;

    /// <summary>
    /// **同一条轨迹上，逐段残差与整条未归因都必须为 0。**
    ///
    /// <para>
    /// 轨迹取自 <see cref="PlanOracle.Solve"/>：那是唯一一条同时含推进步与动作步、并且真的会
    /// 跨过 DoT 跳的路径。只有它能把"推进步的被动收益记进了动作段"这类错账暴露出来。
    /// </para>
    /// </summary>
    [Fact]
    public void CumulativeSplitReconcilesWithTheKernelOnAWholeTrajectory()
    {
        const long horizonMs = 30_000;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = EngagedStart(kernel, out var engagedAtMs);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var plan = PlanOracle.Solve(kernel, start, horizonMs, new PlanOracleLimits(4, 4, 400_000), buffer);
        Assert.Equal(PlanResultStatus.Feasible, plan.Status);
        Assert.True(plan.Reward.HasScore);
        Assert.True(plan.Steps.Length > 0, "the fixture must produce a trajectory with steps");

        var ledger = PlanCumulativeLedger.TryAccumulate(
            kernel,
            kernel.RewardSplitOfTransition,
            start,
            plan.Steps.Span,
            horizonMs);

        Assert.True(ledger.IsUsable, "the ledger must be readable on a plain bard fixture");
        Assert.Equal(plan.Steps.Length, ledger.Steps.Count);

        // 三段都要真的被走到：只要有一格恒为 0，那个判据就只剩两格在说话。
        Assert.True(ledger.Direct > 0f, $"no direct segment ({ledger.Direct})");
        Assert.True(ledger.Dot > 0f, $"no DoT segment ({ledger.Dot})");

        // **这是判据本体**：内核记进来的每一分钱都必须有归属。
        Assert.Equal(0f, ledger.Unattributed, 2);
        Assert.True(ledger.StepsAligned, $"step {ledger.FirstMisalignedIndex} does not reconcile");
        Assert.Equal(0f, ledger.StepAlignmentTotal, 2);

        // 与独立重放器同口径的总分必须一致到浮点尾差：两个实现不该给出两个不同的"这条轨迹值多少"。
        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, plan.Steps.Span, horizonMs, out var replay),
            "the independent replayer must accept the oracle's own trajectory");
        Assert.Equal(replay.Score, ledger.EstimatedTotal, 2);
        Assert.Equal(replay.Cumulative, ledger.ReferenceTotal, 2);

        // 起点之后确实取到了 DoT：否则上面那条 `Dot > 0` 会被末端 HorizonScore 单独满足。
        Assert.True(engagedAtMs > 0);
    }

    /// <summary>
    /// **负向对照：漏掉一段必须被抓到。**
    ///
    /// <para>
    /// 这条是"删掉判据会不会变红"的答案。一个只会说"对上了"的检查与恒真断言同形；
    /// 这里给一个**故意错**的拆账读数（把 DoT 段丢掉），断言它必须在**第一步**就被抓出来。
    /// </para>
    /// </summary>
    [Fact]
    public void CumulativeSplitReportsTheFirstStepThatDoesNotReconcile()
    {
        const long horizonMs = 15_000;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = EngagedStart(kernel, out _);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var plan = PlanOracle.Solve(kernel, start, horizonMs, new PlanOracleLimits(2, 2, 200_000), buffer);
        Assert.True(plan.Steps.Length > 0);

        // 丢掉 `Dot` 的拆账：三段和会比内核总数少掉每一跳的被动收益。
        var ledger = PlanCumulativeLedger.TryAccumulate(
            kernel,
            DropDot,
            start,
            plan.Steps.Span,
            horizonMs);

        Assert.True(ledger.IsUsable);
        Assert.False(ledger.StepsAligned);
        Assert.True(ledger.FirstMisalignedIndex >= 0);
        Assert.True(ledger.Unattributed > 0f, "dropping the DoT segment must leave money unattributed");

        // **方向也要钉住**：丢掉 DoT 段 ⇒ 每段的三段和**小于**内核总数 ⇒ 残差为负。
        // 只断言"不为 0"会让"多记一笔"与"少记一笔"同形，而它们的排查方向相反。
        Assert.True(ledger.StepAlignmentTotal < 0f, $"expected a negative residual, got {ledger.StepAlignmentTotal}");
        Assert.Equal(-ledger.Unattributed, ledger.StepAlignmentTotal, 2);
    }

    /// <summary>把 DoT 段丢掉（负向对照用）；其余两段照抄内核。</summary>
    private static PlanRewardSplit DropDot(
        in PlannerState before,
        in PlanAction action,
        long fromMs,
        long toMs)
    {
        var split = BardRewardModel.TransitionRewardSplit(
            before,
            action.IsWait ? PlanAction.Wait(fromMs) : action,
            fromMs,
            toMs);
        return new PlanRewardSplit(split.Direct, 0f, split.Party);
    }

    /// <summary>
    /// 交战夹具：有目标、已经唱了歌、挂上了烈毒咬。用内核**自己的** <see cref="IPlanningKernel.Apply"/>
    /// 把这三步走出来，而不是手搓状态——手搓的状态一旦与内核的结算口径漂开，测的就是测试自己。
    /// </summary>
    private static PlannerState EngagedStart(BardPlanningKernel kernel, out long engagedAtMs)
    {
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7u, 1));

        // 唱歌（oGCD，目标是自己），然后给目标挂 DoT。
        Assert.True(
            kernel.Apply(state, PlanAction.Of(114, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _),
            "mages ballad must be applicable from a cold start");

        var target = PlanTarget.EnemyOf(7u, 1);
        Assert.True(
            kernel.Apply(state, PlanAction.Of(CausticBite, PlanActionKind.Gcd, target), out state, out _),
            "caustic bite must be applicable on the engaged fixture");

        // 推过两跳（3 s / 6 s），让状态里已经有账面 DoT。
        var advanced = kernel.AdvanceTo(state, 9_000, source: null, events: null);
        Assert.True(advanced.IsValid, advanced.Reason);
        engagedAtMs = advanced.NextState.NowMs;
        return advanced.NextState;
    }
}
