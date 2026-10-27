using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **提交前的复检**（P2-WP5）：版本复检 / 逐步复检 / 在途不复招 / 推进步重导。
///
/// <para>
/// 四件事在契约里是同一段话（<c>planner-acceptance-v1.md:62-64</c>），
/// 但在实现前**一件都没有生产调用者**：`PlanStateVersions.CanReusePlanWith` 全仓只有测试在调。
/// 于是"复用上一次的方案"这件事要么没发生，要么发生在没人检查版本的情况下——
/// 后者更糟，因为它的症状是"打了个过期的方案"。
/// </para>
/// <para>
/// 这一组守两层复检各自抓不同的东西：
/// </para>
/// <list type="bullet">
/// <item><description><b>版本复检</b>："世界变了没有"；</description></item>
/// <item><description><b>逐步复检</b>："这一步此刻还合不合法"。</description></item>
/// </list>
/// <para>只做前者会漏"版本没变但那条约束刚好现在生效"；只做后者会漏"整份方案基于旧世界设计"。</para>
/// </summary>
public sealed class PlanRecheckTests
{
    private const int HeavyShot = 97;

    /// <summary>
    /// **只改约束版本 ⇒ 必须"需重规划"，不许复用。**
    ///
    /// <para>
    /// 这是四件事里最要紧的一件：约束变了而方案照用，打出来的是一份违反当前约束的计划。
    /// 而 <c>CanReusePlanWith</c> 在实现前**没有任何生产调用者**——所以这条在接进来之前是红的。
    /// </para>
    /// <para>
    /// 手算：方案生成时是 <c>Initial</c>，当前是 <c>Initial.WithConstraints(另一个集合)</c> ⇒
    /// <see cref="PlanRecheckReason.VersionChanged"/>，且 `StepIndex = -1`（不是某一步的错）。
    /// </para>
    /// </summary>
    [Fact]
    public void VersionChangeForcesReplanInsteadOfReuse()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var plan = PlanWithOneAction(kernel, start);

        var planVersions = start.Versions;
        // **必须用一个非空约束集**：`WithConstraints(空集)` 的版本分量仍是 0
        // （空集的哈希是 0），于是 `CanReusePlanWith` 会正确地返回"可复用"。
        // 用空集测"版本变了"会得到一个假红。
        var changed = new PlanConstraintSet();
        changed.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            HeavyShot, 0, 30_000, "测试：一条能让版本真正变化的约束"));
        var current = planVersions.WithConstraints(changed);
        Assert.False(planVersions.CanReusePlanWith(current), "fixture: the constraint version must actually change");

        var result = PlanRecheck.Check(kernel, plan, planVersions, current, null, start, 30_000);

        Assert.False(result.IsReusable);
        Assert.Equal(PlanRecheckReason.VersionChanged, result.Reason);
        // 版本类不是"某一步的错"。
        Assert.Equal(-1, result.StepIndex);

        // 版本没变 ⇒ 可复用。
        var same = PlanRecheck.Check(kernel, plan, planVersions, planVersions, null, start, 30_000);
        Assert.True(same.IsReusable);
        Assert.Equal(PlanRecheckReason.None, same.Reason);
    }

    /// <summary>
    /// **每一步都被逐个复检：全真才算可复用。**
    ///
    /// <para>
    /// 判据是"把每一步按顺序喂回 <see cref="IPlanningKernel.IsLegal"/>，全真"——
    /// 而整体合法**不等于**每一步在它自己那一刻合法。
    /// </para>
    /// <para>
    /// 这里用一条**一动作方案**做正例，再用一条**动作被当前的约束禁掉**的方案做反例：
    /// 后者版本仍可复用（版本没变），所以必须由逐步复检抓住。
    /// 这条正是"两层复检各抓不同东西"的证据。
    /// </para>
    /// </summary>
    [Fact]
    public void StepsAreRevalidatedIndividually()
    {
        // 正例：一步重射，此刻合法。
        var plain = new BardPlanningKernel(30_000);
        var start = plain.CreateStart();
        var plan = PlanWithOneAction(plain, start);
        var versions = start.Versions;
        Assert.True(PlanRecheck.Check(plain, plan, versions, versions, null, start, 30_000).IsReusable);

        // 反例：同一份方案，但在**带禁令的内核**上复检。
        // 版本刻意保持相同（同一个 `versions`），所以版本复检会放行——只有逐步复检能抓住它。
        // 禁令要精准打在**方案第一步真的是那个动作**上，所以从方案里取 id，而不是假设是重射。
        var firstActionId = FirstActionId(plan);
        var banned = new PlanConstraintSet();
        banned.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            firstActionId, 0, 30_000, "测试：禁掉方案的第一步"));
        var constrained = new BardPlanningKernel(30_000, constraints: banned);

        var result = PlanRecheck.Check(constrained, plan, versions, versions, null, start, 30_000);

        Assert.False(result.IsReusable);
        Assert.Equal(PlanRecheckReason.StepNoLongerLegal, result.Reason);
        Assert.Equal(0, result.StepIndex);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    /// <summary>
    /// **已提交未生效的动作 ⇒ 复检拒绝再次提交（不重复补招）。**
    ///
    /// <para>
    /// 这条接的是 `PlanExecutionLedger.CanResubmit`——它已经钉住了五种边界，
    /// 但从没被接进复检。没接的后果是"重复补招"：同一发在途时又排一次，实际打成两发。
    /// </para>
    /// <para>
    /// 三格都要：<b>在途</b>拒绝、<b>已确认</b>拒绝（理由不同）、<b>被宿主拒绝后</b>允许重试。
    /// 只测一格的话，把五档压成一档的实现也能过。
    /// </para>
    /// </summary>
    [Fact]
    public void InFlightActionBlocksResubmissionWithoutADuplicate()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var plan = PlanWithOneAction(kernel, start);
        var versions = start.Versions;

        // ① 没有ledger ⇒ 不做这一项检查，可复用。
        Assert.True(PlanRecheck.Check(kernel, plan, versions, versions, null, start, 30_000).IsReusable);

        // ledger要记**方案第一步真的是那个动作**，所以从方案里取 id。
        var firstActionId = FirstActionId(plan);

        // ② 在途 ⇒ 拒绝，理由是在途。
        var inFlight = new PlanExecutionLedger();
        inFlight.Record(PlanExecutionRecord.OnSubmitted(Action(firstActionId), attemptId: 1, submittedAtMs: 0));
        var blocked = PlanRecheck.Check(kernel, plan, versions, versions, inFlight, start, 30_000);
        Assert.False(blocked.IsReusable);
        Assert.Equal(PlanRecheckReason.InFlight, blocked.Reason);
        Assert.Equal(0, blocked.StepIndex);

        // ③ 已确认 ⇒ 也拒绝，但**理由不同**（处置不同：在途要等，已确认要重排）。
        var confirmed = new PlanExecutionLedger();
        confirmed.Record(PlanExecutionRecord.OnSubmitted(Action(firstActionId), attemptId: 1, submittedAtMs: 0));
        confirmed.Record(PlanExecutionRecord.OnConfirmed(
            Action(firstActionId), attemptId: 1, submittedAtMs: 0, effectiveAtMs: 100, observedConfirmedAtMs: 200));
        var already = PlanRecheck.Check(kernel, plan, versions, versions, confirmed, start, 30_000);
        Assert.False(already.IsReusable);
        Assert.Equal(PlanRecheckReason.AlreadyConfirmed, already.Reason);

        // ④ 被宿主拒绝 ⇒ 允许重试（重试是合理的，不该被前一次失败卡住）。
        var rejected = new PlanExecutionLedger();
        rejected.Record(PlanExecutionRecord.OnSubmitted(Action(firstActionId), attemptId: 1, submittedAtMs: 0));
        rejected.Record(PlanExecutionRecord.OnRejected(Action(firstActionId), attemptId: 1, submittedAtMs: 0, detail: "test"));
        Assert.True(PlanRecheck.Check(kernel, plan, versions, versions, rejected, start, 30_000).IsReusable);
    }

    /// <summary>
    /// **空方案是可复用的**（没有东西会过期）。
    ///
    /// <para>反例护栏：把"没方案"读成"不可复用"会让每一个空计划都触发一次重规划。</para>
    /// </summary>
    [Fact]
    public void AnEmptyPlanIsReusable()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var versions = start.Versions;

        var result = PlanRecheck.Check(kernel, ReadOnlySpan<PlanStep>.Empty, versions, versions, null, start, 30_000);
        Assert.True(result.IsReusable);
        Assert.Equal(PlanRecheckReason.None, result.Reason);
    }

    /// <summary>
    /// **等待步用 `AdvanceToNextEvent` 重新导出那一时刻，不信方案里记的那个。**
    ///
    /// <para>
    /// 世界变了之后"下一个事件在哪一刻"会变。信旧时刻的实现在这里会放行一条已经不对的等待步。
    /// 判据两侧：重新导出的事件时刻覆盖方案记的时刻 ⇒ 可复用；
    /// 移到了方案记的时刻**之后** ⇒ 不可复用（<see cref="PlanRecheckReason.AdvanceInstantMoved"/>）。
    /// </para>
    /// </summary>
    [Fact]
    public void WaitStepsAreReDerivedFromTheKernel()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();

        // 起点 GCD 就绪、无在途 ⇒ 下一个事件是较晚的某个（例如战斗终点）。
        Assert.True(kernel.AdvanceToNextEvent(start, 30_000, out var advanced, out var atMs));
        Assert.True(atMs.DueAtMs > start.NowMs);

        // 方案里的等待步**刻意记一个很早的时刻**：重新导出的事件时刻在它之后 ⇒ 不可复用。
        var tooEarly = new[] { PlanStep.Advance(start.NowMs + 1) };
        var moved = PlanRecheck.Check(
            kernel, tooEarly.AsSpan(), start.Versions, start.Versions, null, start, 30_000);
        Assert.False(moved.IsReusable);
        Assert.Equal(PlanRecheckReason.AdvanceInstantMoved, moved.Reason);
        Assert.Equal(0, moved.StepIndex);

        // 记的与重新导出的一致 ⇒ 可复用。
        var covers = new[] { PlanStep.Advance(atMs.DueAtMs) };
        var ok = PlanRecheck.Check(kernel, covers.AsSpan(), start.Versions, start.Versions, null, start, 30_000);
        Assert.True(ok.IsReusable);

        // **记的时刻比重新导出的更晚 ⇒ 也必须拒。**
        //
        // 这一格是评审抓到的缺口：判据原本写的是 `>`（只拒"更晚"... 反了——只拒"更早"），
        // 于是"方案记 `Advance(30000)`、而此刻下一个事件是 2500"会被判**可复用**，
        // 而后面的每一步都会在 2500 那一刻被复检：与方案设计的 30000 相差 27 500 ms，
        // 且 `PlanRecheckResult` 里没有任何字段能说明这件事。
        var tooLate = new[] { PlanStep.Advance(atMs.DueAtMs + 10_000) };
        var late = PlanRecheck.Check(kernel, tooLate.AsSpan(), start.Versions, start.Versions, null, start, 30_000);
        Assert.False(late.IsReusable, "a plan that recorded a later instant than the world now has must not be reusable");
        Assert.Equal(PlanRecheckReason.AdvanceInstantMoved, late.Reason);
        Assert.Equal(0, late.StepIndex);
    }

    // 从内核造一条"一个重射"的方案步；不在测试里手写 PlanStep 的构造细节。
    private static PlanAction Action(int actionId) => PlanAction.Of(actionId, PlanActionKind.Gcd, PlanTarget.Self);

    // 方案的第一步**不一定**是重射：oracle 会先排 oGCD。所以判据要从方案里取 id，
    // 而不是在测试里假设一个。假设错了会得到一个"看起来在测别的东西"的假红。
    private static int FirstActionId(ReadOnlySpan<PlanStep> plan)
    {
        for (var index = 0; index < plan.Length; index++)
        {
            if (plan[index].IsAction)
                return plan[index].Action.ActionId;
        }

        throw new InvalidOperationException("the fixture needs a plan with at least one action step");
    }

    private static PlanStep[] PlanWithOneAction(IPlanningKernel kernel, in PlannerState start)
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, start, 30_000, PlanOracleLimits.SingleAction, buffer);
        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.NotEmpty(result.Steps.ToArray());
        return result.Steps.ToArray();
    }
}
