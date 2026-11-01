using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Scheduling;

/// <summary>
/// **三时刻链的中段在宿主侧真的落地了**（P2-WP5 的宿主侧缺口）。
///
/// <para>
/// 链路是「提交 → 生效 → 确认」，而在此之前**中段是缺的**：
/// <see cref="ExecutionHistoryEntry.OccurredAtMs"/> 是"这条记录生成的时刻"，
/// 它随记录种类变（提交那条是提交时刻、确认那条是确认时刻），所以不能当生效时刻用。
/// 于是规划侧只能把它猜成提交时刻或者留未知，而两者都不是事实。
/// </para>
/// <para>
/// 这一组直接驱动 <see cref="AttemptLedger"/>（它没有环境依赖），
/// 钉住"动作事件到达那条边上生效时刻真的被填了"。
/// </para>
/// </summary>
public sealed class AttemptLedgerTests
{
    private const long Epoch = 1;
    private const ulong ActorObjectId = 7;

    /// <summary>
    /// **动作事件到达 ⇒ 该条目生效时刻非未知；提交那条边仍是未知。**
    ///
    /// <para>
    /// 两侧都要：只测"事件后非未知"，一个"永远填同一个数"的实现也能过；
    /// 只测"提交时未知"，一个"永远未知"的实现也能过。
    /// </para>
    /// <para>
    /// 判据用**事件批的窗口终点**：那是"效果已经发生"的最早可观测时刻，
    /// 也是 `Correlate` 能拿到的最准的生效时刻。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionEffectAndCastStartedAreDifferentEdges()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        // 两个入口都要调：`Add` 把 attempt 放进匹配表（`Correlate` 从那里找），
        // `RecordSubmitted` 写历史。只调后者会让 `Correlate` 永远匹配不到——
        // 而那在读数上表现为"生效时刻还是未知"，看起来像缺陷其实是用错了 API。
        var attempt = Attempt(actualId: 100);
        ledger.Add(attempt);
        ledger.RecordSubmitted(attempt, occurredAtMs: 1_000);

        // ① 提交那条边：生效时刻必须**未知**（效果还没发生）。
        var submittedEntry = Last(ledger.Snapshot().Entries.Span);
        Assert.Equal(ExecutionHistoryEntry.UnknownEffectiveAtMs, submittedEntry.EffectiveAtMs);
        Assert.Equal(1_000, submittedEntry.OccurredAtMs);

        // ② 让动作事件到达（同 epoch、同 actor、同 action id）。
        const long eventWindowEndMs = 1_400;
        ledger.Correlate(Batch(actionId: 100, sequence: 10, windowEndMs: eventWindowEndMs, error: ErrorCode.None), Epoch, static (_, _, _) => { });

        var confirmedEntry = Last(ledger.Snapshot().Entries.Span);

        // **生效时刻就是事件批的窗口终点**，不再是哨兵值。
        Assert.Equal(eventWindowEndMs, confirmedEntry.EffectiveAtMs);
        Assert.NotEqual(ExecutionHistoryEntry.UnknownEffectiveAtMs, confirmedEntry.EffectiveAtMs);
    }

    /// <summary>
    /// **拒绝证据不填生效时刻。**
    ///
    /// <para>
    /// 反例护栏：被宿主拒绝的动作**没有发生**，如果它也填一个生效时刻，
    /// 规划侧会把"没打出去的那一发"当成已经生效——那是最坏的一类假事实。
    /// </para>
    /// </summary>
    [Fact]
    public void RejectionDoesNotClaimAnEffectiveInstant()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var attempt = Attempt(actualId: 200);
        ledger.Add(attempt);
        ledger.RecordSubmitted(attempt, occurredAtMs: 1_000);

        ledger.Correlate(Batch(actionId: 200, sequence: 11, windowEndMs: 1_400, error: ErrorCode.ActionUnavailable), Epoch, static (_, _, _) => { });

        var rejected = Last(ledger.Snapshot().Entries.Span);
        Assert.Equal(ExecutionHistoryEntry.UnknownEffectiveAtMs, rejected.EffectiveAtMs);
    }

    /// <summary>
    /// **终态事实不丢信息：`RecentActionUse.Find` 选中哪一条，生效时刻都在**（计划 §5.4 的第二个宿主回归）。
    ///
    /// <para>
    /// 缺陷形态：`Transition` 在改状态那一刻已经写下一条带 `EffectiveAtMs` 的终态记录，
    /// 而编排层随后又用 `RecordTerminal` 补写第二条（带请求绑定、但**不带生效时刻**）。
    /// 两条同 attempt、同终态、`Sequence` 不同 ⇒ `RecentActionUse.Find` 只取 `Sequence` 更大的那条，
    /// 于是恰好吃到丢掉生效时刻的那一条——"效果何时发生"在最需要它的地方消失。
    /// </para>
    /// <para>
    /// 两条记录**不合并**：它们各自携带的事实不同源（前者是效果发生时刻，后者的 `OccurredAtMs`
    /// 是结算时刻，分离结算那条路径上正是 `_settleAtMs`）。判据是"生效时刻在两条上一致且非未知"，
    /// 以及"请求绑定只在补写那条上"——合并会把其中一栏变成猜的。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryTerminalFactOfOneAttemptKeepsItsEffectiveInstant()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var attempt = Attempt(actualId: 300);
        ledger.Add(attempt);
        ledger.RecordSubmitted(attempt, occurredAtMs: 1_000);
        const long eventWindowEndMs = 1_400;
        var requestId = new RequestId(1);

        ledger.Correlate(Batch(actionId: 300, sequence: 12, windowEndMs: eventWindowEndMs, error: ErrorCode.None), Epoch, static (_, _, _) => { });
        // 编排层随后补写终态（请求绑定在这一步才拿得到）。
        ledger.RecordTerminal(ledger.Attempts[0], requestId, occurredAtMs: 1_450, ActionAttemptState.Confirmed);

        var history = ledger.Snapshot();
        var terminals = Terminals(history.Entries.Span, attempt.Id);
        Assert.Equal(2, terminals.Count);
        // **判据**：每一条终态都带着同一个生效时刻，没有一条把它丢掉。
        Assert.All(terminals, entry => Assert.Equal(eventWindowEndMs, entry.EffectiveAtMs));
        // 请求绑定只落在补写的那一条上；`Transition` 那条本来就没有绑定可言。
        Assert.Contains(terminals, entry => entry.RequestId == requestId);
        // 补写那条的生成时刻仍是结算时刻，没有因为继承生效时刻而被改写。
        Assert.Contains(terminals, entry => entry.OccurredAtMs == 1_450);

        // 真正被消费的入口：`Find` 取 Sequence 更大的那条 —— 它必须仍然说得出生效时刻。
        var recent = RecentActionUse.Find(history, attempt.ActionKey, sinceMs: 0);
        Assert.NotNull(recent.Confirmed);
        Assert.Equal(eventWindowEndMs, recent.Confirmed!.Value.EffectiveAtMs);
    }

    /// <summary>
    /// **双目标同技能混合成败不串单**（计划 §5.4 的第一个宿主回归）。
    ///
    /// <para>
    /// 缺陷形态：匹配条件里 `attempt.TargetObjectId is null || item.TargetObjectId is null || 相等`
    /// 是一个通配——同 batch 里针对 A 目标的失败事件可以去结算那条打给 B 目标的 attempt。
    /// </para>
    /// <para>
    /// 反过来也不能一律拒绝：`null` 有时是**合法缺信息**（地面目标、宿主解析不出 ObjectId），
    /// 所以"至少一侧缺目标"的候选在**唯一**时仍要采纳。两条断言一起才钉住了这个策略。
    /// </para>
    /// </summary>
    [Fact]
    public void ARejectionForOneTargetDoesNotSettleTheAttemptOnAnotherTarget()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var onA = Attempt(actualId: 400) with { Id = new AttemptId(Epoch, 1), TargetObjectId = 11 };
        var onB = Attempt(actualId: 400) with { Id = new AttemptId(Epoch, 2), TargetObjectId = 12 };
        ledger.Add(onA);
        ledger.Add(onB);
        ledger.RecordSubmitted(onA, occurredAtMs: 1_000);
        ledger.RecordSubmitted(onB, occurredAtMs: 1_000);

        // 事件只指向 11（A）：A 被拒，B 必须仍然在途。
        ledger.Correlate(Batch(actionId: 400, sequence: 20, windowEndMs: 1_400, error: ErrorCode.ActionUnavailable, target: 11), Epoch, static (_, _, _) => { });

        Assert.Equal(ActionAttemptState.Rejected, ledger.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, ledger.Attempts[1].State);
    }

    /// <summary>
    /// 缺目标的 attempt 在**唯一**时仍可被匹配（`null` 是合法缺信息），两个以上则不猜。
    /// </summary>
    [Fact]
    public void AMissingTargetStillMatchesWhenItIsTheOnlyCandidate()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var unique = Attempt(actualId: 500) with { Id = new AttemptId(Epoch, 1), TargetObjectId = null };
        ledger.Add(unique);
        ledger.RecordSubmitted(unique, occurredAtMs: 1_000);
        ledger.Correlate(Batch(actionId: 500, sequence: 30, windowEndMs: 1_400, error: ErrorCode.None, target: 11), Epoch, static (_, _, _) => { });
        Assert.Equal(ActionAttemptState.Confirmed, ledger.Attempts[0].State);

        // 两个都缺目标：无法归因，谁都不许被结算。
        var ambiguous = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var first = Attempt(actualId: 600) with { Id = new AttemptId(Epoch, 1), TargetObjectId = null };
        var second = Attempt(actualId: 600) with { Id = new AttemptId(Epoch, 2), TargetObjectId = null };
        ambiguous.Add(first);
        ambiguous.Add(second);
        ambiguous.RecordSubmitted(first, occurredAtMs: 1_000);
        ambiguous.RecordSubmitted(second, occurredAtMs: 1_000);
        ambiguous.Correlate(Batch(actionId: 600, sequence: 40, windowEndMs: 1_400, error: ErrorCode.None, target: 11), Epoch, static (_, _, _) => { });
        Assert.Equal(ActionAttemptState.Submitted, ambiguous.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, ambiguous.Attempts[1].State);
    }

    /// <summary>
    /// **一发成功提交只关联一个 <see cref="AttemptId"/>，终态重复到达不会再记一条**（计划 §6 验收 1 的第五句）。
    ///
    /// <para>
    /// 判据分两半，缺一半就能被一个错实现蒙过去：
    /// ① 提交边**恰好一条**——一个"每次结算都顺手补写一条 Submitted"的实现会在这里露馅；
    /// ② 终态重复到达**不新增**——一个"每次事件都追加一条终态"的实现只在第二半露馅。
    /// </para>
    /// <para>
    /// ② 用的是**新 sequence** 的确认事件，而不是重发同一个 batch：`Correlate` 自己有一层
    /// `_consumedEvents` 去重，重发同一 sequence 会被那层挡掉，于是"状态机只结算一次"这个
    /// 真正要钉的守卫根本没被走到——那条测试会在它坏掉时仍然绿。
    /// 沿超时与取消两条边各补一次，是因为它们各有独立的循环，不会被确认那条覆盖。
    /// </para>
    /// </summary>
    [Fact]
    public void ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce()
    {
        var ledger = new AttemptLedger(attemptCapacity: 8, historyCapacity: 32, log: static _ => { });
        var attempt = Attempt(actualId: 700);
        ledger.Add(attempt);
        ledger.RecordSubmitted(attempt, occurredAtMs: 1_000);

        // ① 提交边：一条历史、一个计数。
        Assert.Equal(1L, ledger.SubmittedCount);
        Assert.Equal(1, Count(ledger.Snapshot().Entries.Span, attempt.Id, ExecutionHistoryState.Submitted));

        // ② 确认边：`Transition` 写一条、编排层补写一条（两条携带的事实不同源，见上一条测试）。
        ledger.Correlate(Batch(actionId: 700, sequence: 50, windowEndMs: 1_400, error: ErrorCode.None), Epoch, static (_, _, _) => { });
        ledger.RecordTerminal(ledger.Attempts[0], requestId: new RequestId(9), occurredAtMs: 1_450, ActionAttemptState.Confirmed);
        Assert.Equal(2, Terminals(ledger.Snapshot().Entries.Span, attempt.Id).Count);

        // ③ 终态重复到达：三条边都不许再写。
        ledger.Correlate(Batch(actionId: 700, sequence: 51, windowEndMs: 1_600, error: ErrorCode.None), Epoch, static (_, _, _) => { });
        ledger.Expire(nowMs: 10_000, static (_, _, _) => { });
        ledger.CancelSubmitted(static (_, _, _) => { });

        var history = ledger.Snapshot().Entries.Span;
        Assert.Equal(ActionAttemptState.Confirmed, ledger.Attempts[0].State);
        Assert.Equal(1, Count(history, attempt.Id, ExecutionHistoryState.Submitted));
        Assert.Equal(2, Terminals(history, attempt.Id).Count);
        // 提交计数是"提交过几发"，重复结算不许把它抬高。
        Assert.Equal(1L, ledger.SubmittedCount);
    }

    private static int Count(ReadOnlySpan<ExecutionHistoryEntry> entries, AttemptId id, ExecutionHistoryState state)
    {
        var found = 0;
        foreach (var entry in entries)
            if (entry.AttemptId == id && entry.State == state)
                found++;
        return found;
    }

    private static List<ExecutionHistoryEntry> Terminals(ReadOnlySpan<ExecutionHistoryEntry> entries, AttemptId id)
    {
        var found = new List<ExecutionHistoryEntry>();
        foreach (var entry in entries)
            if (entry.AttemptId == id && entry.State != ExecutionHistoryState.Submitted)
                found.Add(entry);
        return found;
    }

    private static CombatEventBatch Batch(uint actionId, ulong sequence, long windowEndMs, ErrorCode error, ulong target = ActorObjectId) =>
        new(
            WindowStartMs: windowEndMs - 200,
            WindowEndMs: windowEndMs,
            Loss: new EventLoss(EventLossKind.Complete, null),
            Events: new[]
            {
                new CombatEvent(
                    Kind: CombatEventKind.ActionEffect,
                    ActorObjectId: ActorObjectId,
                    ActionId: actionId,
                    ObservedAtMs: windowEndMs,
                    SourceOrdinal: 1,
                    SourceSequence: sequence,
                    TargetObjectId: target,
                    ErrorCode: error)
            });

    private static ExecutionHistoryEntry Last(ReadOnlySpan<ExecutionHistoryEntry> entries)
    {
        Assert.NotEqual(0, entries.Length);
        return entries[^1];
    }

    private static ActionAttempt Attempt(uint actualId) =>
        new(
            Id: new AttemptId(Epoch, 1),
            ActorId: ActorObjectId,
            ActionKey: new ActionCatalogKey("test-action"),
            ActionKind: ActionKind.Gcd,
            ActualId: actualId,
            Lane: ActionLane.Gcd,
            TargetObjectId: ActorObjectId,
            SubmittedAfterEventSequence: 0,
            DeadlineMs: 5_000,
            State: ActionAttemptState.Submitted);
}
