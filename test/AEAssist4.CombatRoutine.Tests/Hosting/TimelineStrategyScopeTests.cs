using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 按帧验证策略作用域的生命周期、执行确认与多实例机制目标判定。
public sealed class TimelineStrategyScopeTests
{
    private static readonly ActionCatalogKey Key = new("test.burst");

    [Fact]
    public void TimeoutBeatsAChildDueOnTheSameFrameAndContinuesOutsideTheScopeOnce()
    {
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, true, [new TimelineDelayNode(500), Command("expired")]),
            Command("outside")
        ]));

        Assert.Empty(Tick(timeline, 100));
        Assert.Empty(Tick(timeline, 599));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Equal(["outside"], Tick(timeline, 600));
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 900));
        Assert.Equal(1, timeline.ScopeTimeouts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PhaseTransitionAbandonsOnlyPhaseBoundWork(bool bound)
    {
        var graph = new TimelinePhaseGraph("p1", [
            new TimelinePhase("p1", null, null, [], [], [new("p2", TimelinePhaseTrigger.Time(200))], []),
            new TimelinePhase("p2", null, null, [], [], [], [])
        ]);
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(1000, true, bound, [new TimelineDelayNode(300), Command("inside")]),
            Command("outside")
        ]), new TimelineSchedule(2000, [], [], [], [], [], graph));

        Assert.Empty(Tick(timeline, 100));
        Assert.True(timeline.ScopeHoldsBurst);
        var transition = Tick(timeline, 300);
        Assert.Equal("p2", timeline.PhaseState.PhaseId);
        Assert.Equal(!bound, timeline.ScopeHoldsBurst);
        if (bound)
        {
            Assert.Equal(["outside"], transition);
            Assert.Empty(Tick(timeline, 400));
        }
        else
        {
            Assert.Empty(transition);
            Assert.Equal(["inside", "outside"], Tick(timeline, 400));
        }
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Equal(0, timeline.ScopeTimeouts);
        Assert.Equal(bound ? 1 : 0, timeline.PhaseBoundScopeExits);
    }

    [Fact]
    public void ReentrantSelfTransitionEndsAPhaseBoundScopeWhileThePhaseIdStaysTheSame()
    {
        // p1 reentrant 自转移：PhaseId 不变，但 TransitionCount 递增——当前可证明的阶段代次判据。
        var graph = new TimelinePhaseGraph("p1", [
            new TimelinePhase("p1", null, null, [], [], [new("p1", TimelinePhaseTrigger.Time(200))], [], reentrant: true)
        ]);
        var timeline = Load(new TimelineSequenceNode([
            // 超时与自转移落在同一帧：阶段代次判据先判定，同一作用域只记一次 phaseBound 退出。
            new TimelineScopeNode(200, true, true, [new TimelineDelayNode(1000), Command("inside")]),
            Command("outside")
        ]), new TimelineSchedule(2000, [], [], [], [], [], graph));

        Assert.Empty(Tick(timeline, 100));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 250));
        Assert.Equal("p1", timeline.PhaseState.PhaseId);
        Assert.Equal(0, timeline.PhaseState.TransitionCount);

        Assert.Equal(["outside"], Tick(timeline, 300));
        Assert.Equal("p1", timeline.PhaseState.PhaseId);
        Assert.Equal(1, timeline.PhaseState.TransitionCount);
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Equal(1, timeline.PhaseBoundScopeExits);
        Assert.Equal(0, timeline.ScopeTimeouts);

        // 已结束的作用域不重复计数；新 run 从零开始。
        Assert.Empty(Tick(timeline, 400));
        Assert.Equal(1, timeline.PhaseBoundScopeExits);
        timeline.Tick(default);
        Assert.Equal(0, timeline.PhaseBoundScopeExits);
    }

    [Fact]
    public void PhaseBoundTimeoutRemainsAScopeTimeoutInsteadOfAPhaseBoundExit()
    {
        var graph = new TimelinePhaseGraph("p1", [
            new TimelinePhase("p1", null, null, [], [], [], [])
        ]);
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, true, [new TimelineDelayNode(1000), Command("inside")]),
            Command("outside")
        ]), new TimelineSchedule(2000, [], [], [], [], [], graph));

        Assert.Empty(Tick(timeline, 100));
        Assert.Empty(Tick(timeline, 599));
        Assert.Equal(0, timeline.PhaseBoundScopeExits);
        Assert.Equal(["outside"], Tick(timeline, 600));

        // 阶段代次未变，结束原因是超时：只进 ScopeTimeouts，不进 PhaseBoundScopeExits。
        Assert.Equal(1, timeline.ScopeTimeouts);
        Assert.Equal(0, timeline.PhaseBoundScopeExits);
    }

    [Fact]
    public void CountdownStartsTheTimelineButThePhaseClockWaitsForCombat()
    {
        var graph = new TimelinePhaseGraph("p1", [
            new TimelinePhase("p1", null, null, [], [], [new("p2", TimelinePhaseTrigger.Time(100))], []),
            new TimelinePhase("p2", null, null, [], [], [], [])
        ]);
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(2000, true, true, [new TimelineDelayNode(1000), Command("inside")]),
            Command("outside")
        ]), new TimelineSchedule(3000, [], [], [], [], [], graph));

        // 倒计时期间时间轴已在运行，但阶段图停在初始阶段、elapsed 恒为 0：
        // phaseBound 拿不到代次变化，只保留超时/完成两条终态。
        Assert.Empty(TickCountdown(timeline, 100, 5000));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Equal("p1", timeline.PhaseState.PhaseId);
        Assert.Equal(0, timeline.PhaseState.PhaseElapsedMs);
        Assert.Empty(TickCountdown(timeline, 250, 4850));
        Assert.Equal(0, timeline.PhaseState.PhaseElapsedMs);
        Assert.Equal(0, timeline.PhaseBoundScopeExits);

        // 进战斗的那一帧阶段时钟从 0 起算；倒计时耗时不计入阶段 elapsed。
        Assert.Empty(Tick(timeline, 300));
        Assert.Equal("p1", timeline.PhaseState.PhaseId);
        Assert.Equal(0, timeline.PhaseState.TransitionCount);
        Assert.Empty(Tick(timeline, 399));
        Assert.Equal(0, timeline.PhaseState.TransitionCount);

        Assert.Equal(["outside"], Tick(timeline, 400));
        Assert.Equal("p2", timeline.PhaseState.PhaseId);
        Assert.Equal(1, timeline.PhaseState.TransitionCount);
        Assert.Equal(1, timeline.PhaseBoundScopeExits);
        Assert.Equal(0, timeline.ScopeTimeouts);
    }

    [Fact]
    public void CountdownTimeCountsAgainstTheScopeDeadline()
    {
        // 当前契约：scope 的 deadline 按时间轴运行时间（含倒计时）计，而不是从进战斗起算。
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, true, [new TimelineDelayNode(1000), Command("inside")]),
            Command("outside")
        ]));

        Assert.Empty(TickCountdown(timeline, 100, 5000));
        Assert.Empty(Tick(timeline, 300));
        Assert.Equal(0, timeline.PhaseBoundScopeExits);
        Assert.Equal(["outside"], Tick(timeline, 600));
        Assert.Equal(1, timeline.ScopeTimeouts);
        Assert.Equal(0, timeline.PhaseBoundScopeExits);
    }

    [Fact]
    public void PhaseBoundScopeWithoutAPhaseGraphHasNoGenerationCriterion()
    {
        // JSON 装载期会拒绝 phaseBound 且无配套 phaseGraph 的职业轴；这里锁定解释器直接发布时的退化行为：
        // 没有代次可观测，phaseBound 只能按完成或超时结束。
        var completed = Load(new TimelineSequenceNode([
            new TimelineScopeNode(1000, true, true, [new TimelineDelayNode(300), Command("inside")]),
            Command("outside")
        ]));
        Assert.Empty(Tick(completed, 100));
        Assert.Null(completed.PhaseState.PhaseId);
        Assert.Equal(["inside", "outside"], Tick(completed, 400));
        Assert.Equal(0, completed.PhaseBoundScopeExits);
        Assert.Equal(0, completed.ScopeTimeouts);

        var timedOut = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, true, [new TimelineDelayNode(1000), Command("inside")]),
            Command("outside")
        ]));
        Assert.Empty(Tick(timedOut, 100));
        Assert.Equal(["outside"], Tick(timedOut, 600));
        Assert.Null(timedOut.PhaseState.PhaseId);
        Assert.Equal(1, timedOut.ScopeTimeouts);
        Assert.Equal(0, timedOut.PhaseBoundScopeExits);
    }

    [Fact]
    public void FirstWinsDropsOnlyTheLosingHoldOnTheWinningFrame()
    {
        var race = new TimelineParallelNode(TimelineParallelMode.FirstWins, [
            new TimelineScopeNode(1000, true, false, [new TimelineDelayNode(700), Command("lost")]),
            new TimelineDelayNode(100)
        ]);
        var timeline = Load(new TimelineParallelNode(TimelineParallelMode.WaitAll, [
            new TimelineScopeNode(1000, true, false, [new TimelineDelayNode(200), Command("sibling")]),
            new TimelineSequenceNode([race, Command("won")])
        ]));

        Assert.Empty(Tick(timeline, 100));
        Assert.Equal(["won"], Tick(timeline, 200));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Equal(["sibling"], Tick(timeline, 300));
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 800));

        var isolated = Load(race);
        Assert.Empty(Tick(isolated, 100));
        Assert.True(isolated.ScopeHoldsBurst);
        Assert.Empty(Tick(isolated, 200));
        Assert.False(isolated.ScopeHoldsBurst);
    }

    [Fact]
    public void WipeReleasesTheHoldAndTheNextPullGetsAFreshDeadlineAndHistoryBoundary()
    {
        var timeline = Load(new TimelineScopeNode(500, true, true, [new TimelineConfirmedNode(Key), Command("done")]));
        Assert.Empty(Tick(timeline, 100));
        Assert.True(timeline.ScopeHoldsBurst);
        timeline.SetPaused(true);
        timeline.Tick(new CombatFrame { Encounter = new() { InCombat = false } });
        Assert.False(timeline.ScopeHoldsBurst);
        timeline.SetPaused(false);

        var old = Submitted(1, 100);
        Assert.Empty(Tick(timeline, 800, old));
        Assert.Empty(Tick(timeline, 900, old, Confirmed(old, 2, 900)));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 1300));
        Assert.Equal(1, timeline.ScopeTimeouts);
        timeline.Tick(default);
        Assert.Equal(0, timeline.ScopeTimeouts);
    }

    [Fact]
    public void OnlyAFreshMatchingSubmissionAndConfirmationReleaseTheHold()
    {
        var timeline = Load(new TimelineScopeNode(1000, true, false, [
            Command("request"), new TimelineConfirmedNode(Key), Command("done")
        ]));
        var old = Submitted(1, 100);
        Assert.Equal(["request"], Tick(timeline, 100, old));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 110, old, Confirmed(old, 2, 110)));
        var stale = Submitted(3, 99);
        Assert.Empty(Tick(timeline, 120, stale, Confirmed(stale, 4, 120)));
        var other = Submitted(5, 130) with { ActorObjectId = 2 };
        Assert.Empty(Tick(timeline, 140, other, Confirmed(other, 6, 140)));
        var unrelated = Submitted(7, 150) with { ActionKey = new("test.other") };
        Assert.Empty(Tick(timeline, 160, unrelated, Confirmed(unrelated, 8, 160)));
        var rejected = Submitted(9, 170);
        Assert.Empty(Tick(timeline, 180, rejected, Confirmed(rejected, 10, 180) with { State = ExecutionHistoryState.Rejected }));

        var current = Submitted(11, 190);
        Assert.Empty(Tick(timeline, 190, current));
        Assert.Empty(Tick(timeline, 200, current, Confirmed(rejected, 12, 200)));
        Assert.True(timeline.ScopeHoldsBurst);
        Assert.Equal(0, timeline.Confirmations);
        var confirmed = Confirmed(current, 13, 210);
        Assert.Equal(["done"], Tick(timeline, 210, current, confirmed));
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Empty(Tick(timeline, 220, current, confirmed));
        Assert.Equal(1, timeline.Confirmations);
        timeline.Tick(default);
        Assert.Equal(0, timeline.Confirmations);
    }

    [Fact]
    public void TruncationCoveringTheWaitReportsUndecidableInsteadOfAnUnconfirmedCommand()
    {
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, false, [Command("request"), new TimelineConfirmedNode(Key)]),
            Command("outside")
        ]));

        Assert.Equal(["request"], Tick(timeline, 100));
        Assert.True(timeline.ScopeHoldsBurst);

        // 等待起点是 100；截断水位已推进到 150，窗口内的记录可能已被挤出，缺失确认不可判定。
        Assert.Empty(Tick(timeline, 200, cutoffMs: 150));
        Assert.Equal(0, timeline.Confirmations);
        Assert.Equal(0, timeline.UnconfirmedCommands);
        Assert.Equal(1, timeline.UndecidableConfirmations);

        // 同一次等待持续不可判定，不逐帧重复计数。
        Assert.Empty(Tick(timeline, 300, cutoffMs: 250));
        Assert.Equal(1, timeline.UndecidableConfirmations);

        // 超时仍结束作用域，但确认归入不可判定，不再被当成普通未确认命令。
        Assert.Equal(["outside"], Tick(timeline, 600, cutoffMs: 250));
        Assert.False(timeline.ScopeHoldsBurst);
        Assert.Equal(1, timeline.ScopeTimeouts);
        Assert.Equal(0, timeline.UnconfirmedCommands);
        Assert.Equal(1, timeline.UndecidableConfirmations);
    }

    [Theory]
    [InlineData(99L, false)]
    [InlineData(100L, true)]
    [InlineData(150L, true)]
    public void CutoffCoveringTheWaitStartDecidesWhetherTheWaitIsUndecidable(long cutoffMs, bool undecidable)
    {
        var timeline = Load(new TimelineScopeNode(500, true, false, [new TimelineConfirmedNode(Key)]));
        Assert.Empty(Tick(timeline, 100));
        Assert.Empty(Tick(timeline, 200, cutoffMs: cutoffMs));
        Assert.Equal(undecidable ? 1 : 0, timeline.UndecidableConfirmations);
    }

    [Fact]
    public void TruncationDoesNotOverrideASuccessfulConfirmationWhoseAttemptIsRetained()
    {
        var timeline = Load(new TimelineScopeNode(1000, true, false, [
            Command("request"), new TimelineConfirmedNode(Key), Command("done")
        ]));
        var started = Submitted(1, 150);
        var confirmed = Confirmed(started, 2, 160);

        Assert.Equal(["request"], Tick(timeline, 100));
        // 截断水位 140 已覆盖等待起点 100，但同一 attempt 的提交与确认都还在历史里，成功仍可证明。
        Assert.Equal(["done"], Tick(timeline, 200, 140, started, confirmed));
        Assert.Equal(1, timeline.Confirmations);
        Assert.Equal(0, timeline.UndecidableConfirmations);
        Assert.Equal(0, timeline.UnconfirmedCommands);
        Assert.False(timeline.ScopeHoldsBurst);
    }

    [Fact]
    public void ALaterVerifiableConfirmationClearsTheEarlierUndecidableCount()
    {
        var timeline = Load(new TimelineScopeNode(1000, true, false, [
            Command("request"), new TimelineConfirmedNode(Key), Command("done")
        ]));

        Assert.Equal(["request"], Tick(timeline, 100));
        // 这一帧历史为空且截断水位已覆盖等待起点：先记一次不可判定。
        Assert.Empty(Tick(timeline, 200, cutoffMs: 150));
        Assert.Equal(1, timeline.UndecidableConfirmations);

        // 之后同一 attempt 的提交与确认都可查到：确认成立，撤销之前的不可判定，两个桶互斥。
        var started = Submitted(1, 150);
        var confirmed = Confirmed(started, 2, 210);
        Assert.Equal(["done"], Tick(timeline, 210, cutoffMs: 150, started, confirmed));
        Assert.Equal(1, timeline.Confirmations);
        Assert.Equal(0, timeline.UndecidableConfirmations);
        Assert.Equal(0, timeline.UnconfirmedCommands);
        Assert.False(timeline.ScopeHoldsBurst);
    }

    [Fact]
    public void TruncationBeforeTheWaitWindowKeepsTheOrdinaryUnconfirmedOutcome()
    {
        var timeline = Load(new TimelineSequenceNode([
            new TimelineScopeNode(500, true, false, [Command("request"), new TimelineConfirmedNode(Key)]),
            Command("outside")
        ]));

        Assert.Equal(["request"], Tick(timeline, 100));
        // 截断水位 80 早于等待起点 100：等待窗口完整保留，未确认是确定结论。
        Assert.Empty(Tick(timeline, 300, cutoffMs: 80));
        Assert.Equal(0, timeline.UndecidableConfirmations);
        Assert.Equal(["outside"], Tick(timeline, 600, cutoffMs: 80));
        Assert.Equal(1, timeline.ScopeTimeouts);
        Assert.Equal(1, timeline.UnconfirmedCommands);
        Assert.Equal(0, timeline.UndecidableConfirmations);
    }

    [Fact]
    public void AnyTargetableChecksEveryMatchingInstanceAndDoesNotTreatMissingDataAsFalse()
    {
        var condition = new TimelineEntityCondition(TimelineEntityFact.AnyTargetable, TimelineCompareOperator.Equal, 1, DataId: 19292);
        var other = new EntitySnapshot { ObjectId = 10, DataId = 1, IsTargetable = true };
        var first = new EntitySnapshot { ObjectId = 11, DataId = 19292, IsTargetable = false };
        var second = first with { ObjectId = 12, IsTargetable = null };
        TimelineTruth Check(params EntitySnapshot[] entities) =>
            TimelineConditionEvaluator.Evaluate(condition, new CombatFrame { Entities = entities });

        Assert.Equal(TimelineTruth.Unknown, Check());
        Assert.Equal(TimelineTruth.Unknown, Check(other));
        Assert.Equal(TimelineTruth.False, Check(other, first));
        Assert.Equal(TimelineTruth.Unknown, Check(first, second));
        Assert.Equal(TimelineTruth.True, Check(first, second with { IsTargetable = true }));
        Assert.Equal(TimelineTruth.True, Check(second, first with { IsTargetable = true }));
    }

    private static TimelineActionNode Command(string name) => new([new NamedCommandInvocationAction(name)]);

    private static TimelineInterpreter Load(TimelineNode root, TimelineSchedule? schedule = null)
    {
        var owner = PackageSessionKey.Create("strategy");
        var timeline = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, timeline.Publish(new TimelinePublication(owner, root, [], schedule), owner));
        return timeline;
    }

    private static string[] Tick(TimelineInterpreter timeline, long nowMs, params ExecutionHistoryEntry[] entries) =>
        Tick(timeline, nowMs, 0, entries);

    private static string[] Tick(TimelineInterpreter timeline, long nowMs, long cutoffMs, params ExecutionHistoryEntry[] entries)
    {
        timeline.Tick(new CombatFrame
        {
            Header = new(nowMs, 1, 1),
            Player = new() { ObjectId = 1, InCombat = true },
            Encounter = new() { InCombat = true },
            ExecutionHistory = new(entries, cutoffMs)
        });
        return timeline.DrainDispatched().ToArray().Cast<NamedCommandInvocationAction>().Select(action => action.Name).ToArray();
    }

    private static string[] TickCountdown(TimelineInterpreter timeline, long nowMs, long remainingMs)
    {
        timeline.Tick(new CombatFrame
        {
            Header = new(nowMs, 1, 1),
            Player = new() { ObjectId = 1, InCombat = false },
            Encounter = new() { InCombat = false, CountdownRemainingMs = remainingMs },
        });
        return timeline.DrainDispatched().ToArray().Cast<NamedCommandInvocationAction>().Select(action => action.Name).ToArray();
    }

    private static ExecutionHistoryEntry Submitted(long sequence, long nowMs) =>
        new(sequence, new AttemptId(1, sequence), null, Key, 123, 1, null, null, nowMs,
            ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted);

    private static ExecutionHistoryEntry Confirmed(ExecutionHistoryEntry start, long sequence, long nowMs) =>
        start with { Sequence = sequence, OccurredAtMs = nowMs, State = ExecutionHistoryState.Confirmed, Evidence = ExecutionEvidenceKind.ActionEffect };
}
