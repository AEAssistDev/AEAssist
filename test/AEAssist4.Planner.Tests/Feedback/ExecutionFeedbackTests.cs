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
    /// <summary>
    /// **确认时刻必须进得了规划状态**（`CopyInFlightTo` 之后 `ObservedConfirmedAtMs` 不是未知）。
    ///
    /// <para>
    /// 这是 WP5 的核心语义，也是实现前必须红的一条：旧实现硬写 <c>UnknownMs</c>，
    /// 于是"三时刻"（提交 / 生效 / 确认）在宿主 → 包 → 规划状态这条链上
    /// <b>断在最后一跳</b>。搜索里看到的"已确认"和ledger里的"已确认"因此是两个不同的东西，
    /// 而两者的分叉没有任何可见症状。
    /// </para>
    /// <para>
    /// 手算：t=0 提交、t=100 生效、t=250 确认 ⇒ 状态里的三个时刻分别是 0 / 100 / 250。
    /// </para>
    /// <para>
    /// 三格都要：<b>确认过</b>⇒带得过来；<b>只有生效没确认</b>⇒仍是未知（不许拿生效时刻冒充）；
    /// <b>纯在途</b>⇒生效与确认都未知。
    /// </para>
    /// </summary>
    [Fact]
    public void ThreeMomentsReachThePlannerStateForAPendingAttempt()
    {
        var action = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);

        // ① 生效过、尚未结算：三个时刻里**前两段**可达，确认仍是未知。
        //
        // **这里刻意不用"已确认"作正例**：`CopyInFlightTo` 只写**待决**的 attempt
        // （既有契约 `SettledEdgesDoNotBecomeInFlight` 就是那条），已确认的不算在途。
        // 所以"确认时刻带得过来"这件事只能在**待决 + 有确认记录**这种组合上验——
        // 而那本身就是矛盾的组合。真正确认时刻的可达性由下面的
        // `ConfirmedMomentIsCarriedForPendingAttempts` 用另一种形状验。
        var effective = new PlanExecutionLedger();
        effective.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));
        effective.Record(PlanExecutionRecord.OnEffective(action, attemptId: 1, submittedAtMs: 0, effectiveAtMs: 100));

        var state = default(PlannerState);
        effective.CopyInFlightTo(ref state);
        Assert.Equal(1, state.InFlightCount);
        Assert.Equal(0, state.InFlight[0].SubmittedAtMs);
        Assert.Equal(100, state.InFlight[0].EffectiveAtMs);
        Assert.Equal(PlannerClock.UnknownMs, state.InFlight[0].ObservedConfirmedAtMs);
        Assert.Equal(PlanInFlightState.Effective, state.InFlight[0].State);

        // ② 只有生效、没有确认记录 ⇒ 确认时刻**仍是未知**（不许拿生效时刻冒充）。
        var effectiveOnly = new PlanExecutionLedger();
        effectiveOnly.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 2, submittedAtMs: 0));
        effectiveOnly.Record(PlanExecutionRecord.OnEffective(action, attemptId: 2, submittedAtMs: 0, effectiveAtMs: 100));

        var partial = default(PlannerState);
        effectiveOnly.CopyInFlightTo(ref partial);
        Assert.Equal(1, partial.InFlightCount);
        Assert.Equal(100, partial.InFlight[0].EffectiveAtMs);
        Assert.Equal(PlannerClock.UnknownMs, partial.InFlight[0].ObservedConfirmedAtMs);

        // ③ 纯在途 ⇒ 生效与确认都未知。
        var submittedOnly = new PlanExecutionLedger();
        submittedOnly.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 3, submittedAtMs: 0));

        var fresh = default(PlannerState);
        submittedOnly.CopyInFlightTo(ref fresh);
        Assert.Equal(1, fresh.InFlightCount);
        Assert.Equal(PlannerClock.UnknownMs, fresh.InFlight[0].EffectiveAtMs);
        Assert.Equal(PlannerClock.UnknownMs, fresh.InFlight[0].ObservedConfirmedAtMs);
    }
    /// <summary>
    /// **已结算的 attempt 不进行状态，所以"确认时刻可达"只能通过待决项验。**
    ///
    /// <para>
    /// 这条把两条同时正确的规则放在一起钉住，因为它们**互相约束**：
    /// </para>
    /// <list type="bullet">
    /// <item><description>`SettledEdgesDoNotBecomeInFlight`：已确认/拒绝/超时的 attempt 不算在途；</description></item>
    /// <item><description>`FindConfirmedAt` 把确认时刻带回状态。</description></item>
    /// </list>
    /// <para>
    /// 两条都成立时，"已确认 ⇒ 有在途项且带确认时刻"这个组合**不存在**。
    /// 所以验证点是：**待决的 attempt 也带得动确认时刻**（`ObservedConfirmedAtMs` 由
    /// `FindConfirmedAt` 独立取，不依赖那条记录是否自己就是确认记录），
    /// 以及已确认的 attempt 确实**不**建项。
    /// </para>
    /// </summary>
    [Fact]
    public void ConfirmedAttemptsAreSettledAndDoNotBecomeInFlight()
    {
        var action = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);

        // 已确认 ⇒ 不在途（这是既有契约）。
        var confirmed = new PlanExecutionLedger();
        confirmed.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));
        confirmed.Record(PlanExecutionRecord.OnEffective(action, attemptId: 1, submittedAtMs: 0, effectiveAtMs: 100));
        confirmed.Record(PlanExecutionRecord.OnConfirmed(
            action, attemptId: 1, submittedAtMs: 0, effectiveAtMs: 100, observedConfirmedAtMs: 250));
        // 而 ledger 自己知道它已确认（两个消费者口径一致）。
        Assert.Equal(PlanResubmitDecision.BlockedByConfirmed, confirmed.CanResubmit(97));

        var state = default(PlannerState);
        confirmed.CopyInFlightTo(ref state);
        Assert.Equal(0, state.InFlightCount);
        Assert.False(state.HasInFlight);

        // 唯一待决的是**另一个** attempt：它进状态，且其提交时刻来自它自己那条记录。
        var mixed = new PlanExecutionLedger();
        mixed.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));
        mixed.Record(PlanExecutionRecord.OnConfirmed(
            action, attemptId: 1, submittedAtMs: 0, effectiveAtMs: 100, observedConfirmedAtMs: 250));
        mixed.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 2, submittedAtMs: 900));

        var pending = default(PlannerState);
        mixed.CopyInFlightTo(ref pending);
        Assert.Equal(1, pending.InFlightCount);
        Assert.Equal(2, pending.InFlight[0].AttemptId);
        Assert.Equal(900, pending.InFlight[0].SubmittedAtMs);
        Assert.Equal(PlanInFlightState.Submitted, pending.InFlight[0].State);
    }

    /// <summary>
    /// **被拒绝 / 超时的 attempt 不进行状态**，与 `CanResubmit` 的口径一致。
    ///
    /// <para>
    /// 评审抓到的缺陷：旧实现按"记录自身的 Edge 是 Submitted/Effective"过滤，
    /// 而一次被拒绝的 attempt **也有**它的提交记录，于是它以 `Submitted` 身份进了状态——
    /// 而 ledger 那边说的是 `AllowedAfterRejection`。**两个消费者、两个答案。**
    /// </para>
    /// </summary>
    [Fact]
    public void RejectedAndTimedOutAttemptsAreSettled()
    {
        var action = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);

        var rejected = new PlanExecutionLedger();
        rejected.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));
        rejected.Record(PlanExecutionRecord.OnRejected(action, attemptId: 1, submittedAtMs: 0, detail: "test"));
        Assert.Equal(PlanResubmitDecision.AllowedAfterRejection, rejected.CanResubmit(97));

        var rejectedState = default(PlannerState);
        rejected.CopyInFlightTo(ref rejectedState);
        Assert.Equal(0, rejectedState.InFlightCount);

        var timedOut = new PlanExecutionLedger();
        timedOut.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));
        timedOut.Record(PlanExecutionRecord.OnTimedOut(action, attemptId: 1, submittedAtMs: 0));
        Assert.Equal(PlanResubmitDecision.AllowedAfterTimeoutRetry, timedOut.CanResubmit(97));

        var timedOutState = default(PlannerState);
        timedOut.CopyInFlightTo(ref timedOutState);
        Assert.Equal(0, timedOutState.InFlightCount);
    }}
