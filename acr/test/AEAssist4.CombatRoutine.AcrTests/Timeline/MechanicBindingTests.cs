using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Job;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// 机制语义锚点解析回归测试：阶段候选来源、序号定位、同时间不可区分、归属矛盾、
/// 全局事件 ID 重复与审计报告（引用 → 事件 ID/时刻/缺口）的业务行为。
/// </summary>
public sealed class MechanicBindingTests
{
    [Fact]
    public void ResolveSelectsOccurrenceByTimeAcrossPhaseNodeAndTaggedTopLevelEvents()
    {
        var schedule = Schedule(
            [Hit("top-late", 9000, phaseId: "p1"), Hit("untagged", 500)],
            Phase("p1", Hit("node-early", 1000), Hit("node-mid", 5000)),
            Phase("p2", Hit("other-phase", 2000)));

        Assert.Equal("node-early", MechanicBinding.Resolve(schedule, "p1", 10, 1).Id);
        Assert.Equal("node-mid", MechanicBinding.Resolve(schedule, "p1", 10, 2).Id);
        Assert.Equal("top-late", MechanicBinding.Resolve(schedule, "p1", 10, 3).Id);

        var ambiguous = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10));
        Assert.Equal(MechanicBindingFailureKind.Ambiguous, ambiguous.Failure);
        Assert.Contains("occurrence", ambiguous.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveWithUniqueCandidateNeedsNoOccurrence()
    {
        var schedule = Schedule([], Phase("p1", Hit("only", 1000)));

        Assert.Equal("only", MechanicBinding.Resolve(schedule, "p1", 10).Id);
        Assert.Equal("only", MechanicBinding.Resolve(schedule, "p1", 10, 1).Id);
    }

    [Fact]
    public void ActionIdVariantsBindToOneSemanticEventAndCountOnce()
    {
        var variant = Hit("variant", 1000) with { ActionIds = [11] };
        var schedule = Schedule([], Phase("p1", variant));

        Assert.Same(variant, MechanicBinding.Resolve(schedule, "p1", 10));
        Assert.Same(variant, MechanicBinding.Resolve(schedule, "p1", 11));
        Assert.Single(MechanicBinding.EnumerateCandidates(schedule, "p1", 10));
        Assert.Single(MechanicBinding.EnumerateCandidates(schedule, "p1", 11));
        Assert.Equal(2, MechanicBinding.Audit(schedule).ResolvableCount);
    }

    [Fact]
    public void AuditRejectsVariantIdClaimedByTwoSemanticEvents()
    {
        var first = Hit("first", 1000) with { ActionIds = [11] };
        var second = Hit("second", 1000, actionId: 11);
        var schedule = Schedule([], Phase("p1", first, second));

        var audit = MechanicBinding.Audit(schedule);

        Assert.Equal(2, audit.UnresolvableCount);
        Assert.All(audit.References.Where(static entry => entry.Reference.ActionId == 11), static entry =>
        {
            Assert.False(entry.IsResolvable);
            Assert.Equal(MechanicBindingFailureKind.SameTimeIndistinguishable, entry.Failure);
        });
    }

    [Fact]
    public void ResolveRejectsUnknownPhaseMissingActionAndNoPhaseGraph()
    {
        var schedule = Schedule([], Phase("p1", Hit("only", 1000)));

        var unknownPhase = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "ghost", 10));
        Assert.Equal(MechanicBindingFailureKind.NoValidPhase, unknownPhase.Failure);
        Assert.Contains("ghost", unknownPhase.Message, StringComparison.Ordinal);

        var missing = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 99));
        Assert.Equal(MechanicBindingFailureKind.Missing, missing.Failure);

        var noGraph = new TimelineSchedule(300_000, [], [], [], [], [Hit("tagged", 1000, phaseId: "p1")]);
        var noPhase = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(noGraph, "p1", 10));
        Assert.Equal(MechanicBindingFailureKind.NoValidPhase, noPhase.Failure);
    }

    [Fact]
    public void ResolveRejectsInvalidAndOutOfRangeOccurrence()
    {
        var schedule = Schedule([], Phase("p1", Hit("first", 1000), Hit("second", 2000)));

        var zero = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10, 0));
        Assert.Equal(MechanicBindingFailureKind.InvalidOccurrence, zero.Failure);

        var negative = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10, -3));
        Assert.Equal(MechanicBindingFailureKind.InvalidOccurrence, negative.Failure);

        var beyond = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10, 3));
        Assert.Equal(MechanicBindingFailureKind.OccurrenceOutOfRange, beyond.Failure);
        Assert.Contains("3", beyond.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveRejectsCandidatesWhoseTimesAreIndistinguishable()
    {
        var schedule = Schedule(
            [],
            Phase("p1", Hit("twin-a", 4000, impactOffsetMs: 1000), Hit("twin-b", 4000, impactOffsetMs: 1000)));

        foreach (var occurrence in new[] { 1, 2 })
        {
            var exception = Assert.Throws<MechanicBindingException>(
                () => MechanicBinding.Resolve(schedule, "p1", 10, occurrence));
            Assert.Equal(MechanicBindingFailureKind.SameTimeIndistinguishable, exception.Failure);
            Assert.Contains("twin-a", exception.Message, StringComparison.Ordinal);
            Assert.Contains("twin-b", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ResolveDistinguishesCandidatesWithSameOffsetButDifferentImpactTime()
    {
        var schedule = Schedule(
            [],
            Phase("p1", Hit("late-impact", 4000, impactOffsetMs: 2000), Hit("instant-impact", 4000)));

        Assert.Equal("instant-impact", MechanicBinding.Resolve(schedule, "p1", 10, 1).Id);
        Assert.Equal("late-impact", MechanicBinding.Resolve(schedule, "p1", 10, 2).Id);
    }

    [Fact]
    public void ResolveRejectsContradictoryPhaseAttributionOfSameAction()
    {
        var schedule = Schedule(
            [],
            Phase("p1", Hit("ok", 1000, actionId: 11), Hit("misplaced", 2000, phaseId: "p2")));

        Assert.Equal("ok", MechanicBinding.Resolve(schedule, "p1", 11).Id);

        var exception = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10));
        Assert.Equal(MechanicBindingFailureKind.UnsafeMatch, exception.Failure);
        Assert.Contains("misplaced", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveRejectsDuplicateEventIdAcrossScheduleAndPhaseGraph()
    {
        var schedule = Schedule(
            [Hit("dup", 1000, phaseId: "p1")],
            Phase("p1", Hit("dup", 2000)));

        var exception = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 10, 1));
        Assert.Equal(MechanicBindingFailureKind.UnsafeMatch, exception.Failure);
        Assert.Contains("dup", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveRejectsActionIdZero()
    {
        var schedule = Schedule([], Phase("p1", Hit("no-action", 1000, actionId: 0)));

        var exception = Assert.Throws<MechanicBindingException>(() => MechanicBinding.Resolve(schedule, "p1", 0));
        Assert.Equal(MechanicBindingFailureKind.InvalidActionId, exception.Failure);
    }

    [Fact]
    public void EnumerateCandidatesReturnsResolutionOrderAndRejectsUnknownPhase()
    {
        var schedule = Schedule(
            [Hit("top-late", 7000, phaseId: "p1")],
            Phase("p1", Hit("same-offset-a", 3000, impactOffsetMs: 2000), Hit("same-offset-b", 3000),
                Hit("early", 1000)));

        var candidates = MechanicBinding.EnumerateCandidates(schedule, "p1", 10);
        Assert.Equal(
            new[] { "early", "same-offset-b", "same-offset-a", "top-late" },
            candidates.Select(static ev => ev.Id));

        var exception = Assert.Throws<MechanicBindingException>(
            () => MechanicBinding.EnumerateCandidates(schedule, "ghost", 10));
        Assert.Equal(MechanicBindingFailureKind.NoValidPhase, exception.Failure);
    }

    [Fact]
    public void AuditMapsEveryOccurrenceToEventIdAndTimeAndListsGaps()
    {
        var schedule = Schedule(
            [Hit("top", 4000, actionId: 20, phaseId: "p1")],
            Phase("p1", Hit("a1", 1000), Hit("a2", 3000), Hit("no-action", 100, actionId: 0)),
            Phase("p2", Hit("b1", 2000)));

        var audit = MechanicBinding.Audit(schedule);

        Assert.Equal(4, audit.ResolvableCount);
        Assert.Equal(0, audit.UnresolvableCount);
        Assert.Collection(
            audit.References,
            entry =>
            {
                Assert.Equal(new MechanicBindingReference("p1", 10, 1), entry.Reference);
                Assert.Equal("a1", entry.EventId);
                Assert.Equal(1000, entry.OffsetMs);
                Assert.Equal(1000, entry.ImpactAtMs);
                Assert.True(entry.IsResolvable);
            },
            entry => Assert.Equal(("p1:10#2", "a2", 3000L), (entry.Reference.ToString(), entry.EventId, entry.OffsetMs)),
            entry => Assert.Equal(("p1:20#1", "top", 4000L), (entry.Reference.ToString(), entry.EventId, entry.OffsetMs)),
            entry => Assert.Equal(("p2:10#1", "b1", 2000L), (entry.Reference.ToString(), entry.EventId, entry.OffsetMs)));

        var gap = Assert.Single(audit.Gaps);
        Assert.Equal("no-action", gap.EventId);
        Assert.Equal(MechanicBindingFailureKind.InvalidActionId, gap.Failure);
        Assert.Equal("p1", gap.PhaseId);
    }

    [Fact]
    public void AuditMarksSameTimeAndContradictoryEntriesUnresolvable()
    {
        var schedule = Schedule(
            [],
            Phase("p1", Hit("twin-a", 1000), Hit("twin-b", 1000), Hit("misplaced", 5000, actionId: 11, phaseId: "p2")));

        var audit = MechanicBinding.Audit(schedule);

        Assert.Equal(2, audit.UnresolvableCount);
        Assert.All(audit.References, static entry =>
        {
            Assert.False(entry.IsResolvable);
            Assert.Equal(MechanicBindingFailureKind.SameTimeIndistinguishable, entry.Failure);
            Assert.Equal(1000, entry.OffsetMs);
        });

        var gap = Assert.Single(audit.Gaps);
        Assert.Equal("misplaced", gap.EventId);
        Assert.Equal(MechanicBindingFailureKind.UnsafeMatch, gap.Failure);
    }

    [Fact]
    public void AuditReportsTopLevelEventsForUnknownOrMissingPhases()
    {
        var schedule = Schedule(
            [Hit("orphan", 1000, phaseId: "ghost"), Hit("untagged", 2000)],
            Phase("p1"));

        var audit = MechanicBinding.Audit(schedule);
        Assert.Empty(audit.References);
        var gap = Assert.Single(audit.Gaps);
        Assert.Equal("orphan", gap.EventId);
        Assert.Equal("ghost", gap.PhaseId);
        Assert.Equal(MechanicBindingFailureKind.NoValidPhase, gap.Failure);

        var noGraph = new TimelineSchedule(300_000, [], [], [], [],
            [Hit("tagged", 1000, phaseId: "p1"), Hit("untagged", 2000)]);

        var noGraphAudit = MechanicBinding.Audit(noGraph);
        Assert.Empty(noGraphAudit.References);
        var noGraphGap = Assert.Single(noGraphAudit.Gaps);
        Assert.Equal("tagged", noGraphGap.EventId);
        Assert.Equal(MechanicBindingFailureKind.NoValidPhase, noGraphGap.Failure);
    }

    [Fact]
    public void AuditSerializesAsFlatReportWithoutRepeatingEventGraph()
    {
        var schedule = Schedule(
            [Hit("top", 4000, phaseId: "p1")],
            Phase("p1", Hit("hit", 1000)));

        var audit = MechanicBinding.Audit(schedule);
        var json = JsonSerializer.Serialize(audit);

        Assert.Contains("\"references\"", json, StringComparison.Ordinal);
        Assert.Contains("\"resolvableCount\":2", json, StringComparison.Ordinal);
        Assert.Contains("\"eventId\":\"hit\"", json, StringComparison.Ordinal);
        Assert.Contains("\"impactAtMs\":1000", json, StringComparison.Ordinal);
        Assert.DoesNotContain("phaseGraph", json, StringComparison.Ordinal);
        Assert.DoesNotContain("segments", json, StringComparison.Ordinal);
        Assert.DoesNotContain("windows", json, StringComparison.Ordinal);
    }

    [Fact]
    public void MechanicBindingExceptionIsCatchableAsFormatException()
    {
        var schedule = Schedule([], Phase("p1"));

        var exception = Record.Exception(() => MechanicBinding.Resolve(schedule, "p1", 10));

        var bindingException = Assert.IsType<MechanicBindingException>(exception);
        Assert.IsAssignableFrom<FormatException>(bindingException);
        Assert.Equal(MechanicBindingFailureKind.Missing, bindingException.Failure);
    }

    private static TimelineSchedule Schedule(
        IReadOnlyList<TimelineEncounterEvent> topLevel,
        params TimelinePhase[] phases) =>
        new(300_000, [], [], [], [], topLevel, new TimelinePhaseGraph(phases[0].Id, phases));

    private static TimelinePhase Phase(string id, params TimelineEncounterEvent[] events) =>
        new(id, null, null, [], events, [], []);

    private static TimelineEncounterEvent Hit(
        string id,
        long offsetMs,
        uint actionId = 10,
        string? phaseId = null,
        long castMs = 0,
        long impactOffsetMs = 0) =>
        new(
            id,
            offsetMs,
            actionId,
            id,
            castMs,
            impactOffsetMs,
            TimelineEncounterEventKind.Raidwide,
            TimelineDamageType.Magical,
            TimelineEventSeverity.High,
            phaseId);
}
