using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests.Feedback;

/// <summary>
/// 执行反馈夹具：**提交 / 生效 / 确认 / 拒绝 / 超时**五条边，以及"不许重复补招"。
///
/// <para>
/// 这是 P0 里唯一直接对抗一类真机上很贵的缺陷的地方：本地确认晚到 → 以为没打出去 → 再补一发，
/// 结果同一发技能真的被打了两次、资源被错误恢复。夹具把五种边各自摆出来，
/// 断言 <see cref="PlanExecutionLedger.CanResubmit"/> 在每种情形下的回答**不同**——
/// 回答相同就说明这些边被当成了一件事。
/// </para>
/// <para>
/// ledger 不读时钟：所有时刻由夹具传入，与内核同一纪律。这样这里的断言是确定性的，
/// 不依赖宿主帧率。
/// </para>
/// </summary>
public sealed class ExecutionFeedbackTests
{
    private static PlanAction Action42() => PlanAction.Of(42, PlanActionKind.Gcd, PlanTarget.Self);

    /// <summary>没有记录时可以提交。</summary>
    [Fact]
    public void NoHistoryAllowsSubmission()
    {
        var ledger = new PlanExecutionLedger();
        Assert.Equal(PlanResubmitDecision.Allowed, ledger.CanResubmit(42));
    }

    /// <summary>已提交未生效 → 拒绝重复提交（还在悬空期，再发可能变成两发）。</summary>
    [Fact]
    public void SubmittedButNotEffectiveBlocksResubmission()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), attemptId: 1, submittedAtMs: 1_000));

        Assert.Equal(PlanResubmitDecision.BlockedByInFlight, ledger.CanResubmit(42));
        Assert.Equal(1, ledger.Count);
    }

    /// <summary>
    /// **核心用例**：已生效但确认晚到 → 仍然拒绝重复提交。
    /// 这正是"确认晚到不得触发重复补招"。
    /// </summary>
    [Fact]
    public void EffectiveButUnconfirmedBlocksResubmission()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnEffective(Action42(), 1, submittedAtMs: 1_000, effectiveAtMs: 1_050));

        Assert.Equal(PlanResubmitDecision.BlockedByInFlight, ledger.CanResubmit(42));

        // 三条边时刻各不相同：提交 1000、生效 1050、确认 1400。这就是"三个时刻分开存"的意义。
        var last = ledger.Records[^1];
        Assert.Equal(1_000, last.SubmittedAtMs);
        Assert.Equal(1_050, last.EffectiveAtMs);
        Assert.Equal(PlannerClock.UnknownMs, last.ObservedConfirmedAtMs);
    }

    /// <summary>确认之后拒绝重复提交（它真的打出去了，再发就是双发）。</summary>
    [Fact]
    public void ConfirmedBlocksResubmission()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnEffective(Action42(), 1, 1_000, 1_050));
        ledger.Record(PlanExecutionRecord.OnConfirmed(Action42(), 1, 1_000, 1_050, 1_400));

        Assert.Equal(PlanResubmitDecision.BlockedByConfirmed, ledger.CanResubmit(42));
        Assert.Equal(1_400, ledger.Records[^1].ObservedConfirmedAtMs);
    }

    /// <summary>宿主明确拒绝 → 允许重试（上一次确实没发生）。</summary>
    [Fact]
    public void RejectionAllowsRetry()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnRejected(Action42(), 1, 1_000, "InvalidTarget"));

        Assert.Equal(PlanResubmitDecision.AllowedAfterRejection, ledger.CanResubmit(42));
    }

    /// <summary>
    /// 超时 → 允许，但必须走**显式重试**这一档：无从判断到底发生了没有，
    /// 所以要区别于"干净地可以提交"。这个区别就是"不许偷偷再发"的落地形状。
    /// </summary>
    [Fact]
    public void TimeoutAllowsExplicitRetryOnly()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnTimedOut(Action42(), 1, 1_000));

        Assert.Equal(PlanResubmitDecision.AllowedAfterTimeoutRetry, ledger.CanResubmit(42));
        Assert.NotEqual(PlanResubmitDecision.Allowed, ledger.CanResubmit(42));
    }

    /// <summary>五条边给出的回答**两两不同**（除"提交"与"生效未确认"外，它们都算在途）：这是它们没被混同的证据。</summary>
    [Fact]
    public void FiveEdgesYieldDistinctDecisions()
    {
        var decisions = new List<PlanResubmitDecision>();

        var submitted = new PlanExecutionLedger();
        submitted.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        decisions.Add(submitted.CanResubmit(42));

        var effective = new PlanExecutionLedger();
        effective.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        effective.Record(PlanExecutionRecord.OnEffective(Action42(), 1, 1_000, 1_050));
        decisions.Add(effective.CanResubmit(42));

        var confirmed = new PlanExecutionLedger();
        confirmed.Record(PlanExecutionRecord.OnConfirmed(Action42(), 1, 1_000, 1_050, 1_400));
        decisions.Add(confirmed.CanResubmit(42));

        var rejected = new PlanExecutionLedger();
        rejected.Record(PlanExecutionRecord.OnRejected(Action42(), 1, 1_000, "InvalidTarget"));
        decisions.Add(rejected.CanResubmit(42));

        var timedOut = new PlanExecutionLedger();
        timedOut.Record(PlanExecutionRecord.OnTimedOut(Action42(), 1, 1_000));
        decisions.Add(timedOut.CanResubmit(42));

        // 五档回答全在，且"在途"那两档确实是同一个结论（这正是正确的合并：都还没结论）。
        Assert.Contains(PlanResubmitDecision.BlockedByInFlight, decisions);
        Assert.Contains(PlanResubmitDecision.BlockedByConfirmed, decisions);
        Assert.Contains(PlanResubmitDecision.AllowedAfterRejection, decisions);
        Assert.Contains(PlanResubmitDecision.AllowedAfterTimeoutRetry, decisions);
        Assert.Equal(2, decisions.Count(decision => decision == PlanResubmitDecision.BlockedByInFlight));
    }

    /// <summary>不同动作互不影响：一个在途不影响另一个可以提交。</summary>
    [Fact]
    public void InFlightActionDoesNotBlockOthers()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));

        Assert.Equal(PlanResubmitDecision.BlockedByInFlight, ledger.CanResubmit(42));
        Assert.Equal(PlanResubmitDecision.Allowed, ledger.CanResubmit(43));
    }

    /// <summary>同一条边记两次必须抛：重复记说明调用方把两个来源当成一件事，是 bug 而不是噪声。</summary>
    [Fact]
    public void DuplicateEdgeIsRejected()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));

        Assert.Throws<InvalidOperationException>(() =>
            ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000)));

        // 同一尝试的不同边是正常的。
        ledger.Record(PlanExecutionRecord.OnEffective(Action42(), 1, 1_000, 1_050));
        Assert.Equal(2, ledger.Count);
    }

    /// <summary>ledger 能折成状态里的在途槽位，且保住了状态机阶段（Submitted / Effective 分开）。</summary>
    [Fact]
    public void LedgerCopiesInFlightIntoState()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnEffective(Action42(), 2, 1_100, 1_150));

        var state = default(PlannerState);
        ledger.CopyInFlightTo(ref state);

        Assert.Equal(2, state.InFlightCount);
        Assert.Equal(PlanInFlightState.Submitted, state.InFlight[0].State);
        Assert.Equal(PlanInFlightState.Effective, state.InFlight[1].State);
        Assert.True(state.InFlight[1].HasBecomeEffective);
        Assert.False(state.InFlight[1].IsConfirmed);
        Assert.Equal(1, state.UnsettledCount);
    }

    /// <summary>已确认/拒绝/超时的不进在途表：它们已经有结论了。</summary>
    [Fact]
    public void SettledEdgesDoNotBecomeInFlight()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnConfirmed(Action42(), 1, 1_000, 1_050, 1_400));
        ledger.Record(PlanExecutionRecord.OnRejected(Action42(), 2, 2_000, "InvalidTarget"));
        ledger.Record(PlanExecutionRecord.OnTimedOut(Action42(), 3, 3_000));

        var state = default(PlannerState);
        ledger.CopyInFlightTo(ref state);

        Assert.Equal(0, state.InFlightCount);
        Assert.False(state.HasInFlight);
    }

    /// <summary>重置清空 ledger（换了一份新的记录，不是遗忘证据）。</summary>
    [Fact]
    public void ResetClearsLedger()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        Assert.Equal(1, ledger.Count);

        ledger.Reset();
        Assert.Equal(0, ledger.Count);
        Assert.Equal(PlanResubmitDecision.Allowed, ledger.CanResubmit(42));
    }

    /// <summary>超时记录不带生效/确认时刻：无从判断就不填一个"大概"的值。</summary>
    [Fact]
    public void TimeoutRecordKeepsInstantsUnknown()
    {
        var record = PlanExecutionRecord.OnTimedOut(Action42(), 1, 1_000);

        Assert.Equal(PlannerClock.UnknownMs, record.EffectiveAtMs);
        Assert.Equal(PlannerClock.UnknownMs, record.ObservedConfirmedAtMs);
        Assert.Equal(1_000, record.SubmittedAtMs);
    }

    /// <summary>五条边的枚举就是五种事实，不多不少。</summary>
    [Fact]
    public void ExactlyFiveEdgesExist()
    {
        var edges = Enum.GetValues<PlanExecutionEdge>();
        Assert.Equal(5, edges.Length);
        Assert.Contains(PlanExecutionEdge.Submitted, edges);
        Assert.Contains(PlanExecutionEdge.Effective, edges);
        Assert.Contains(PlanExecutionEdge.Confirmed, edges);
        Assert.Contains(PlanExecutionEdge.Rejected, edges);
        Assert.Contains(PlanExecutionEdge.TimedOut, edges);
    }

    /// <summary>
    /// **回归（fix 14a）**：**旧的**拒绝/超时不得清掉**新的**悬空提交。
    ///
    /// <para>
    /// 场景：尝试 1 被拒绝 → 重试（尝试 2 已提交，尚未生效）。此时正确回答是"在途，别再发"。
    /// 修复前的实现把整个 actionId 的历史摊平成一个布尔集合，于是"有过一次拒绝"会把
    /// "现在有一次悬空提交"压掉，回答变成"可以提交"——结果是同一发技能被重复提交。
    /// 分类必须**只看最新的那次尝试**。
    /// </para>
    /// </summary>
    [Fact]
    public void OldRejectionDoesNotClearNewerPendingSubmission()
    {
        var ledger = new PlanExecutionLedger();
        // 尝试 1：提交后被拒绝。
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), attemptId: 1, submittedAtMs: 1_000));
        ledger.Record(PlanExecutionRecord.OnRejected(Action42(), attemptId: 1, submittedAtMs: 1_000, "InvalidTarget"));
        // 尝试 2：重试已提交，还没生效。
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), attemptId: 2, submittedAtMs: 2_000));

        // 最新尝试（2）在悬空期 → 必须拦。
        Assert.Equal(PlanResubmitDecision.BlockedByInFlight, ledger.CanResubmit(42));
        Assert.Equal(2, ledger.FindLatestAttempt(42));
    }

    /// <summary>
    /// **回归（fix 14b）**：旧的确认不得**永久**锁死这个动作。
    ///
    /// <para>
    /// 场景：尝试 1 确认成功；之后（例如时限到了、需要重新打）尝试 2 被拒绝。
    /// 此时最新尝试的结论是"拒绝，可以重试"，回答应当是
    /// <see cref="PlanResubmitDecision.AllowedAfterRejection"/>。
    /// 修复前的实现里 <c>hasConfirmed</c> 从不清零，于是"曾经确认过一次"让这个
    /// actionId 永远返回"已确认，不许提交"——一个不可恢复的死锁。
    /// </para>
    /// </summary>
    [Fact]
    public void OldConfirmationDoesNotBlockForeverAfterANewerRejection()
    {
        var ledger = new PlanExecutionLedger();
        // 尝试 1：完整走完，确认成功。
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 1, 1_000));
        ledger.Record(PlanExecutionRecord.OnEffective(Action42(), 1, 1_000, 1_050));
        ledger.Record(PlanExecutionRecord.OnConfirmed(Action42(), 1, 1_000, 1_050, 1_400));
        Assert.Equal(PlanResubmitDecision.BlockedByConfirmed, ledger.CanResubmit(42));

        // 尝试 2：新一轮尝试被拒绝 → 结论只看这一次。
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), 2, 5_000));
        ledger.Record(PlanExecutionRecord.OnRejected(Action42(), 2, 5_000, "InvalidTarget"));

        Assert.Equal(PlanResubmitDecision.AllowedAfterRejection, ledger.CanResubmit(42));

        // 再发一次（尝试 3）成功后，又回到"已确认，不许重复"——结论始终跟着最新尝试走。
        ledger.Record(PlanExecutionRecord.OnConfirmed(Action42(), 3, 6_000, 6_050, 6_400));
        Assert.Equal(PlanResubmitDecision.BlockedByConfirmed, ledger.CanResubmit(42));
    }

    /// <summary>
    /// **回归（fix 14a 的另一半）**：旧的超时同样不得清掉新的悬空提交。
    /// 超时是最容易漏的那一种，因为它的记录里两个时刻都是未知。
    /// </summary>
    [Fact]
    public void OldTimeoutDoesNotClearNewerPendingSubmission()
    {
        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnTimedOut(Action42(), attemptId: 1, submittedAtMs: 1_000));
        ledger.Record(PlanExecutionRecord.OnSubmitted(Action42(), attemptId: 2, submittedAtMs: 2_000));

        Assert.Equal(PlanResubmitDecision.BlockedByInFlight, ledger.CanResubmit(42));
    }
}
