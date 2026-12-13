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

    private static string[] Tick(TimelineInterpreter timeline, long nowMs, params ExecutionHistoryEntry[] entries)
    {
        timeline.Tick(new CombatFrame
        {
            Header = new(nowMs, 1, 1),
            Player = new() { ObjectId = 1, InCombat = true },
            Encounter = new() { InCombat = true },
            ExecutionHistory = new(entries)
        });
        return timeline.DrainDispatched().ToArray().Cast<NamedCommandInvocationAction>().Select(action => action.Name).ToArray();
    }

    private static ExecutionHistoryEntry Submitted(long sequence, long nowMs) =>
        new(sequence, new AttemptId(1, sequence), null, Key, 123, 1, null, null, nowMs,
            ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted);

    private static ExecutionHistoryEntry Confirmed(ExecutionHistoryEntry start, long sequence, long nowMs) =>
        start with { Sequence = sequence, OccurredAtMs = nowMs, State = ExecutionHistoryState.Confirmed, Evidence = ExecutionEvidenceKind.ActionEffect };
}
