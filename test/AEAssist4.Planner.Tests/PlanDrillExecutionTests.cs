using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **真实演练**：不是查表，而是**真的造一个方案、真的改变世界、真的让重检器跑一遍**，
/// 再断言它的裁决与 <see cref="PlanDrill"/> 说的处置**一致**。
///
/// <para>
/// 这组测试补的是上一版的根本缺陷：`PlanDrill.Classify` 是"观测 → 枚举"的纯函数，
/// 而 `ResponseOf` 是"枚举 → 枚举"。**两者都是查表**，
/// 所以"演练过了"在那里等于"查表查对了"，并没有任何东西被真的执行过。
/// </para>
/// <para>
/// 一条真实的演练必须有三段：**建方案 → 改世界 → 重检**。第三段是关键：
/// 它必须由 <see cref="PlanRecheck"/>、<see cref="PlanExecutionLedger"/>、
/// <see cref="PlanDeploymentGate"/> 这些**既有执行路径**给出裁决，
/// 而不是由我新写的分类器自证。
/// </para>
/// </summary>
public sealed class PlanDrillExecutionTests
{
    private static PlannerState Start(out BardPlanningKernel kernel, PlanConstraintSet? constraints = null)
    {
        kernel = new BardPlanningKernel(60_000, constraints: constraints);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **控制变化是一个真实演练**：控制面变了 ⇒ 约束版本变 ⇒ 重检判定整份方案作废。
    /// </summary>
    [Fact]
    public void AControlChangeMakesTheRecheckerDiscardThePlan()
    {
        var start = Start(out var plainKernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var plan = PlanOracle.Solve(plainKernel, start, start.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        Assert.True(plan.OptimalityProven);

        // 世界变了：控制面**加了一条约束**（空集不算变化——它的 ConstraintVersion 也是 0，
        // 与"没有约束"无法区分；这一点是我第一次写这条测试时踩到的）。
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            3562, 0, 30_000, "drill: the control panel banned this action"));
        Assert.True(constraints.ConstraintVersion > 0, "the constraint set must actually carry a version");
        var start2 = Start(out var constrainedKernel, constraints);

        var recheck = PlanRecheck.Check(
            constrainedKernel,
            plan.Steps.Span,
            planVersions: start.Versions,
            current: start2.Versions.WithConstraints(constraints),
            ledger: null,
            start: start2,
            horizonMs: start2.NowMs + 1_800);

        Assert.False(recheck.IsReusable);
        Assert.Equal(PlanRecheckReason.VersionChanged, recheck.Reason);

        // PlanDrill 对"控制变化"说的处置正是"作废重算"——两者一致。
        var drill = PlanDrill.Classify(new PlanDrillObservation(
            ObservedAtMs: 1_000, NowMs: 1_000, AllowedLagMs: 100,
            ActionArrivedLate: false, SubmissionRejected: false,
            ControlChangedSincePlan: true, ModelLoadRefused: false));

        Assert.Equal(PlanDrillKind.ControlChanged, drill);
        Assert.Equal(PlanDrillResponse.DiscardPlanAndReplan, PlanDrill.ResponseOf(drill));
    }

    /// <summary>
    /// **状态滞后 / 晚到的真实后果**：起点时钟推后 ⇒ 方案的推进步落在过去 ⇒ 重检拒绝。
    /// </summary>
    [Fact]
    public void AStaleTimeAnchorMakesTheRecheckerRejectThePlan()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var plan = PlanOracle.Solve(kernel, start, start.NowMs + 12_000, PlanOracleLimits.Small, buffer);
        Assert.NotEmpty(plan.Steps.ToArray());

        // 世界推进了：起点时钟推后，方案的首个推进步就落在过去。
        var later = start;
        later.NowMs = start.NowMs + 2_000;

        var recheck = PlanRecheck.Check(
            kernel,
            plan.Steps.Span,
            planVersions: start.Versions,
            current: start.Versions,
            ledger: null,
            start: later,
            horizonMs: later.NowMs + 12_000);

        Assert.False(
            recheck.IsReusable,
            "a plan whose advance steps are already in the past must not be reusable");
        Assert.NotEqual(PlanRecheckReason.None, recheck.Reason);
    }

    /// <summary>
    /// **提交失败是一个真实演练**：ledger 里已有一次提交未生效，重检器必须拒绝重复提交。
    /// </summary>
    [Fact]
    public void AnInFlightSubmissionMakesTheRecheckerRefuseADuplicate()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var plan = PlanOracle.Solve(kernel, start, start.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        var steps = plan.Steps.ToArray();
        var actionIndex = Array.FindIndex(steps, step => !step.IsAdvance);
        Assert.True(actionIndex >= 0, "the plan must contain an action step");

        // 记录一次"已提交、未生效"。
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(steps[actionIndex].Action, attemptId: 1, submittedAtMs: start.NowMs));

        var recheck = PlanRecheck.Check(
            kernel,
            steps,
            planVersions: start.Versions,
            current: start.Versions,
            ledger: ledger,
            start: start,
            horizonMs: start.NowMs + 1_800);

        Assert.False(recheck.IsReusable);
        Assert.Equal(PlanRecheckReason.InFlight, recheck.Reason);
    }

    /// <summary>
    /// **模型拒载的真实演练**：产物哈希不匹配时部署门拒绝，而**规划仍然可用**。
    /// </summary>
    [Fact]
    public void AfterAModelIsRefusedPlanningStillWorks()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var expected = PlannerArtifactHeader.Create(
            factsHash: new string('a', 64),
            mechanicsHash: new string('b', 64),
            modelHash: new string('c', 64),
            policyHash: new string('d', 64));
        var tampered = expected with { ModelHash = new string('e', 64) };

        Assert.False(expected.MatchesExactly(tampered));

        // 产物头被篡改 ⇒ 部署门必须拒绝，无论质量门是否通过。
        var gate = new PlanDeploymentGate(
            Header: tampered,
            QualityEvaluated: true,
            QualityPassed: true,
            QualitySummary: "drill");

        var verdict = gate.Evaluate(expected);
        Assert.Equal(PlanDeploymentVerdict.ArtifactMismatch, verdict);
        Assert.False(gate.CanDeploy(expected));

        // **关键**：拒载之后规划本身仍然可用（这就是 `PlanWithoutModel` 的含义）。
        var plan = PlanOracle.Solve(kernel, start, start.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        Assert.True(plan.OptimalityProven);
        Assert.NotEmpty(plan.Steps.ToArray());

        Assert.Equal(PlanDrillResponse.PlanWithoutModel, PlanDrill.ResponseOf(PlanDrillKind.ModelRefused));
    }
}
