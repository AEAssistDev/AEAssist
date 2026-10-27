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

    private static CombatEventBatch Batch(uint actionId, ulong sequence, long windowEndMs, ErrorCode error) =>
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
                    TargetObjectId: ActorObjectId,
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
