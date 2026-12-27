using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

public sealed class HuntHostTests
{
    private static readonly EntitySnapshot Mark = new()
    {
        ObjectId = 42, DataId = 0x416E, BattleNpcNameId = 13157, Category = CombatEntityCategory.Hostile,
        IsHostile = true, InCombat = true, CurrentHp = 50_000, IsTargetable = true,
        PositionYalms = new Vector3(10, 0, 20), IsCasting = true, CastActionId = 39099, CastRemainingMs = 2800
    };

    private static CombatFrame Frame(EntitySnapshot actor, params CombatEvent[] events) => new()
    {
        Header = new CombatFrameHeader(1000, 1187, 1),
        Player = new PlayerSnapshot(1, JobId.BlackMage, 100, Vector3.Zero, 0, 100, 100, 100, 100, InCombat: true),
        Encounter = new EncounterSnapshot { TerritoryId = 1187 },
        CurrentTarget = new(actor.ObjectId),
        Entities = new[] { actor },
        Events = new CombatEventBatch(990, 1000, new EventLoss(EventLossKind.Complete, null), events)
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void JoinsSpinshockWithOneActiveConeAndTwoForecasts(bool castEvent, bool statusEvent)
    {
        using var host = new EncounterHost(new Configuration());
        var sink = new EncounterMechanicSink();
        var events = new List<CombatEvent>();
        if (statusEvent) events.Add(new(CombatEventKind.StatusApplied, 42, 3979, 1000, 1, 1, TargetObjectId: 42));
        if (castEvent) events.Add(new(CombatEventKind.CastStarted, 42, 39099, 1000, 1, 2));
        var frame = Frame(Mark, events.ToArray()) with
        {
            Statuses = new[] { new StatusSnapshot(42, 3979, 42, 12000, 3) { ExtraParam = 3 } }
        };
        sink.BeginFrame(1f);
        Assert.True(host.EvaluateFrame(frame, 1, 1, sink));
        Assert.True(host.HasActiveEncounterEngine);
        Assert.False(host.IsCustomScriptActive);
        Assert.Equal(1, sink.Hazards.Length);
        Assert.Equal(39099u, sink.HazardMeta[0].ActionId);
        Assert.Equal(2, sink.FutureHazardCount);
        sink.BeginFrame(2);
        var next = frame with { Header = new(2000, 1187, 1), Events = default, CurrentTarget = new(88) };
        Assert.True(host.EvaluateFrame(next, 2, 1, sink));
        Assert.Equal(2, sink.FutureHazardCount);
        sink.BeginFrame(3);
        Assert.False(host.EvaluateFrame(next with { Player = frame.Player with { InCombat = false } }, 3, 1, sink));
        Assert.False(host.HasActiveEncounterEngine);
        Assert.Null(host.ActiveDutyKey);
        Assert.Equal(0, sink.Hazards.Length);
    }

    [Fact]
    public void SpinshockUsesInitialStatusEvenWhenTheCastIsPublishedFirst()
    {
        using var host = new EncounterHost(new Configuration());
        var sink = new EncounterMechanicSink();
        var frame = Frame(Mark,
            new CombatEvent(CombatEventKind.CastStarted, 42, 39099, 1000, 3, 1),
            new CombatEvent(CombatEventKind.StatusApplied, 42, 3979, 1000, 3, 2, TargetObjectId: 42)) with
        {
            Statuses = new[] { new StatusSnapshot(42, 3979, 42, 12000, 3) { ExtraParam = 3 } }
        };
        sink.BeginFrame(1);
        Assert.True(host.EvaluateFrame(frame, 1, 1, sink));
        Assert.Equal(2, sink.FutureHazardCount);
    }

    [Fact]
    public void LateCastAndStatusEventsDoNotRestartOrRearmRecoveredSpinshock()
    {
        using var host = new EncounterHost(new Configuration());
        var sink = new EncounterMechanicSink();
        var first = Frame(Mark) with
        {
            Statuses = new[] { new StatusSnapshot(42, 3979, 42, 12000, 3) { ExtraParam = 3 } }
        };
        sink.BeginFrame(1);
        Assert.True(host.EvaluateFrame(first, 1, 1, sink));
        Assert.Equal(2, sink.FutureHazardCount);
        var delayed = Frame(Mark with { CastRemainingMs = 2784 },
            new CombatEvent(CombatEventKind.CastStarted, 42, 39099, 1001, 3, 1),
            new CombatEvent(CombatEventKind.StatusApplied, 42, 3979, 1002, 3, 2, TargetObjectId: 42)) with
        {
            Header = new(1016, 1187, 1), Statuses = first.Statuses
        };
        sink.BeginFrame(1.016f);
        Assert.True(host.EvaluateFrame(delayed, 1.016f, 1, sink));
        Assert.Equal(2, sink.FutureHazardCount);
        var restart = Frame(Mark,
            new CombatEvent(CombatEventKind.CastCancelled, 42, 39099, 1100, 3, 3),
            new CombatEvent(CombatEventKind.CastStarted, 42, 39099, 1200, 3, 4)) with { Header = new(1200, 1187, 1) };
        sink.BeginFrame(1.2f);
        Assert.True(host.EvaluateFrame(restart, 1.2f, 1, sink));
        Assert.Equal(1, sink.Hazards.Length);
        Assert.Equal(0, sink.FutureHazardCount);
    }

    [Fact]
    public void ChangingMarksDropsPreviousWavesAndKeepsTheCorrectPrimaryActor()
    {
        using var host = new EncounterHost(new Configuration());
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(1);
        Assert.True(host.EvaluateFrame(Frame(Mark), 1, 1, sink));
        var other = Mark with
        {
            ObjectId = 99, DataId = 0x3671, BattleNpcNameId = 10628, IsCasting = false,
            CastActionId = null, CastRemainingMs = null, CurrentTargetObjectId = 55
        };
        var next = Frame(other) with
        {
            Header = new(2000, 1187, 1),
            Entities = new[] { Mark with { IsBoss = true, IsCasting = false, CurrentTargetObjectId = 1 }, other }
        };
        sink.BeginFrame(2);
        Assert.True(host.EvaluateFrame(next, 2, 1, sink));
        Assert.False(sink.ContainsOwnedActionId(39099));
        Assert.Equal(1, sink.Hazards.Length);
        Assert.Equal(27711u, sink.HazardMeta[0].ActionId);
        Assert.Equal(0, sink.FutureHazardCount);
    }
}
