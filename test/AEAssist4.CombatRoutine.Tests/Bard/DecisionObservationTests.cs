using System.Numerics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M1：观察层的三个新事实——schema 版本、在途动作、帧新鲜度。
// 它们只读帧：包看不到墙钟，也看不到模拟器的技能表，所以这里量的是"投影是否忠实"。
public class DecisionObservationTests
{
    [Fact]
    public void PendingCountsOnlyUnsettledAttempts()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History(
            Entry(1, ExecutionHistoryState.Submitted),
            Entry(2, ExecutionHistoryState.Submitted),
            Entry(3, ExecutionHistoryState.Confirmed))));

        Assert.Equal(2, observation.PendingActions);
        Assert.False(observation.PendingUnknown);
        Assert.Equal(1, BardObservation.ObservationSchemaVersion);
    }

    /// <summary>
    /// **同一次尝试的终态折叠掉它自己的 `Submitted`**（计划 §5.5 的第一条）。
    ///
    /// <para>
    /// 历史是追加式的：`Submitted` 之后确认时再追加一条 `Confirmed`，旧的那条不删。
    /// 直接数 `Submitted` 条数的实现会把「提交 + 已确认」永久算成 1 个在途——
    /// 真机形态是只涨不落，依赖它的插槽判断越打越保守。
    /// </para>
    /// </summary>
    [Fact]
    public void AConfirmedAttemptIsNoLongerPending()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History(
            Entry(1, ExecutionHistoryState.Submitted),
            Entry(1, ExecutionHistoryState.Confirmed))));

        Assert.Equal(0, observation.PendingActions);
    }

    /// <summary>被拒绝/超时/取消同样结束在途，不能因为终态不是确认就继续算在途。</summary>
    [Fact]
    public void EveryTerminalStateEndsTheInFlightAttempt()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History(
            Entry(1, ExecutionHistoryState.Submitted),
            Entry(2, ExecutionHistoryState.Submitted),
            Entry(3, ExecutionHistoryState.Submitted),
            Entry(1, ExecutionHistoryState.Rejected),
            Entry(2, ExecutionHistoryState.TimedOut),
            Entry(3, ExecutionHistoryState.Cancelled))));

        Assert.Equal(0, observation.PendingActions);
    }

    /// <summary>同一尝试重复写了两条 `Submitted` 时只算一次，不能重复计数。</summary>
    [Fact]
    public void ADuplicateSubmittedForOneAttemptCountsOnce()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History(
            Entry(1, ExecutionHistoryState.Submitted),
            Entry(1, ExecutionHistoryState.Submitted),
            Entry(2, ExecutionHistoryState.Submitted),
            Entry(2, ExecutionHistoryState.Confirmed))));

        Assert.Equal(1, observation.PendingActions);
    }

    [Fact]
    public void TruncatedHistoryMarksTheCountAsALowerBound()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History(Entry(1, ExecutionHistoryState.Submitted)) with { CutoffMs = 500 }));

        Assert.Equal(1, observation.PendingActions);
        Assert.True(observation.PendingUnknown);
    }

    [Fact]
    public void FreshnessIsTheFrameGapNotAWallClock()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, History()));
        Assert.Equal(0, observation.FreshnessMs); // 第一帧没有"上一帧"

        observation.Refresh(Frame(1_250, History()));
        Assert.Equal(250, observation.FreshnessMs);

        observation.Refresh(Frame(1_250, History()));
        Assert.Equal(250, observation.FreshnessMs); // 同刻重复求值是 no-op，不刷新成 0
    }

    [Fact]
    public void ResetClearsTheProjection()
    {
        var observation = new BardObservation();
        observation.Refresh(Frame(1_000, History(Entry(1, ExecutionHistoryState.Submitted))));

        observation.Reset();

        Assert.Equal(0, observation.PendingActions);
        Assert.False(observation.PendingUnknown);
        Assert.Equal(0, observation.FreshnessMs);
    }

    private static ExecutionHistoryEntry Entry(long sequence, ExecutionHistoryState state) => new(
        sequence,
        new AttemptId(1, sequence),
        null,
        new ActionCatalogKey("test"),
        10,
        1,
        2,
        null,
        sequence,
        state,
        ExecutionEvidenceKind.RequestAccepted);

    private static ExecutionHistory History(params ExecutionHistoryEntry[] entries) => new(entries);

    private static CombatFrame Frame(long nowMs, ExecutionHistory history) => new(
        new CombatFrameHeader(nowMs, 1, 1),
        new PlayerSnapshot(
            1, JobId.Bard, 100, Vector3.Zero, 0, 100, 100, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 2),
        new CurrentTargetSnapshot(2),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        new EncounterSnapshot(
            InCombat: true,
            CombatElapsedMs: null,
            CountdownRemainingMs: null,
            TerritoryId: 1,
            ContentId: 1,
            DutyState.InProgress,
            WeatherId: 1,
            IsPvp: false,
            IsHighEndDuty: true,
            IsLevelSynced: false,
            SyncedLevel: null),
        default,
        default,
        history,
        default,
        default,
        default);
}

