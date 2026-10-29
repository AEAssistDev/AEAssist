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

        // **如实说明这条覆盖什么。** 评审指出：我原先只断言"不可复用 + 有理由"，
        // 而实测（把理由钉死）它得到的是 `StepNoLongerLegal`——
        // 因为时钟推后 2s 会让首个动作的 GCD 槽仍在运行，**与推进步无关**。
        //
        // 所以这条测的是"时钟推后之后旧方案确实不再可用"，而**不是**"推进步被重新导出"。
        // 后者需要一个能让 `AdvanceToNextEvent` 失败的状态，而实测它在
        // now=0 / now=12000 / now=59000 三种情况下都成功——**我没有构造出来**。
        // 因此晚到演练**没有真正演练推进步**，这一点记在这里，不靠断言掩饰。
        Assert.False(
            recheck.IsReusable,
            "a plan built at an earlier clock must not be reusable after the clock moves");
        Assert.Equal(PlanRecheckReason.StepNoLongerLegal, recheck.Reason);
        Assert.True(recheck.StepIndex >= 0, "the rejection must name the step that is no longer legal");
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

    /// <summary>
    /// **真实裁决经过桥接，而不是两条平行断言。**
    ///
    /// <para>
    /// 评审指出 `efede58` 的根本问题：测试驱动了 `PlanRecheck`，然后**在同一个测试体里**
    /// 单独断言枚举值——那是"两个断言用 and 连起来"，不是一条路径。
    /// `PlanDrill.FromRecheckAssumingTheVersionChangeWasControl` 补上了那条缺失的生产代码线。
    /// </para>
    /// <para>
    /// 判据：把**真实**的 `PlanRecheckResult` 交给桥接，断言它推出来的类别，
    /// 再断言该类别对应的处置。三段连成一条链，而不是各说各话。
    /// </para>
    /// </summary>
    [Fact]
    public void ARealRecheckVerdictIsBridgedIntoADrillKind()
    {
        var start = Start(out var plainKernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var plan = PlanOracle.Solve(plainKernel, start, start.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        Assert.True(plan.OptimalityProven);

        // 世界变了：真的加一条约束。
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            3562, 0, 30_000, "drill"));
        var start2 = Start(out var constrainedKernel, constraints);

        var recheck = PlanRecheck.Check(
            constrainedKernel,
            plan.Steps.Span,
            planVersions: start.Versions,
            current: start2.Versions.WithConstraints(constraints),
            ledger: null,
            start: start2,
            horizonMs: start2.NowMs + 1_800);

        // **一段链**：真实裁决 → 桥接 → 类别 → 处置。
        Assert.Equal(PlanRecheckReason.VersionChanged, recheck.Reason);
        var kind = PlanDrill.FromRecheckAssumingTheVersionChangeWasControl(recheck);
        Assert.Equal(PlanDrillKind.ControlChanged, kind);
        Assert.Equal(PlanDrillResponse.DiscardPlanAndReplan, PlanDrill.ResponseOf(kind));

        // 可复用的裁决必须折成 `None`，不能凭空造出一个演练。
        var reusable = PlanRecheck.Check(
            plainKernel,
            plan.Steps.Span,
            planVersions: start.Versions,
            current: start.Versions,
            ledger: null,
            start: start,
            horizonMs: start.NowMs + 1_800);
        Assert.True(reusable.IsReusable);
        Assert.Equal(PlanDrillKind.None, PlanDrill.FromRecheckAssumingTheVersionChangeWasControl(reusable));
    }
}
