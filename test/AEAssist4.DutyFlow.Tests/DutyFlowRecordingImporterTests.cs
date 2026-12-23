using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>录制数据转流程的纯库行为测试。</summary>
public sealed class DutyFlowRecordingImporterTests
{
    private static DutyFlowRecordingDocument Recording() => new()
    {
        TerritoryId = 42,
        ContentFinderConditionId = 7,
        DisplayName = "Test",
        DutyKey = "test",
        SupportsTrust = true,
        Samples = Enumerable.Range(0, 13).Select(i => new DutyFlowRecordingSample
        {
            ElapsedMs = i * 100,
            TerritoryId = 42,
            Position = new DutyFlowVector3(i * 2, 1, 3)
        }).ToList()
    };

    [Fact]
    public void CompressesSortedSamplesAndPreservesEndpoint()
    {
        var recording = Recording();
        recording.Samples.Reverse();
        var result = new DutyFlowRecordingImporter().Import(recording);
        var route = Assert.Single(result.Document.Nodes);
        Assert.Equal(DutyFlowNodeKind.PullAnchor, route.Kind);
        Assert.Equal(24f, route.Position.X);
        Assert.Equal(new[] { 8f, 16f }, route.Waypoints.Select(p => p.X).ToArray());
        Assert.Equal(2, result.Report.RouteWaypoints);
        Assert.True(result.Document.SupportsTrust);
    }

    [Fact]
    public void JsonRoundTripPreservesInteractionAndManualMarkInTimeOrder()
    {
        var recording = Recording();
        recording.Events.Add(new()
        {
            ElapsedMs = 850, Kind = DutyFlowRecordingEventKind.ManualMark,
            NodeKind = DutyFlowNodeKind.Wait, Label = "Pause", Position = new(17, 1, 3)
        });
        recording.Events.Add(new()
        {
            ElapsedMs = 450, Kind = DutyFlowRecordingEventKind.InteractObject,
            DataId = 99, RequiresYesNo = true, Label = "Door", Position = new(9, 1, 3)
        });
        var json = JsonSerializer.Serialize(recording, DutyFlowJsonContext.Default.DutyFlowRecordingDocument);
        var result = new DutyFlowRecordingImporter().Import(json, new() { EntryMode = DutyEntryMode.DutySupport });
        Assert.False(result.Document.SupportsTrust);
        Assert.True(result.Document.SupportsDutySupport);
        var events = result.Document.Nodes.Where(n => n.Kind != DutyFlowNodeKind.PullAnchor).ToArray();
        Assert.Equal(2, events.Length);
        Assert.Equal(DutyFlowNodeKind.Interactable, events[0].Kind);
        Assert.Equal(99u, events[0].DataId);
        Assert.True(events[0].RequiresYesNo);
        Assert.Equal("Door", events[0].Label);
        Assert.Equal(DutyFlowNodeKind.Wait, events[1].Kind);
        Assert.Equal("Pause", events[1].Label);
        Assert.Equal(1, result.Report.ManualMarks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TransitionUsesDestinationOrNextSample(bool explicitDestination)
    {
        var recording = Recording();
        var destination = new DutyFlowVector3(100, 5, 2);
        recording.Events.Add(new()
        {
            ElapsedMs = 1200, Kind = DutyFlowRecordingEventKind.Transition,
            Position = new(22, 1, 3), Destination = explicitDestination ? destination : null
        });
        recording.Samples[^1].Position = destination;
        var result = new DutyFlowRecordingImporter().Import(recording);
        var transition = Assert.Single(result.Document.Nodes, n => n.Kind == DutyFlowNodeKind.Transition);
        Assert.Equal(destination, transition.ExpectedDestination);
        Assert.Equal(1, result.Report.Transitions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BossNeedsManualBoundsEvenWhenOnlyDefeatWasRecorded(bool engaged)
    {
        var recording = Recording();
        if (engaged)
            recording.Events.Add(new() { Kind = DutyFlowRecordingEventKind.BossEngaged, DataId = 77, ElapsedMs = 200 });
        recording.Events.Add(new() { Kind = DutyFlowRecordingEventKind.BossDefeated, DataId = 77, ElapsedMs = 900 });
        var result = new DutyFlowRecordingImporter().Import(recording);
        var boss = Assert.Single(result.Document.Nodes, n => n.Kind == DutyFlowNodeKind.BossArena);
        Assert.Null(boss.ArenaBounds);
        Assert.True(boss.WaitForParty);
        Assert.Equal(77u, boss.PrimaryBossDataId);
        Assert.Equal(1, result.Report.BossArenaManualRequired);
        Assert.NotEmpty(result.Report.Warnings);
        Assert.NotNull(result.Report.Validation);
    }

    [Fact]
    public void RejectsInvalidRecordingsWithContext()
    {
        var importer = new DutyFlowRecordingImporter();
        Assert.ThrowsAny<ArgumentException>(() => importer.Import(" "));
        Assert.Throws<InvalidDataException>(() => importer.Import("{"));
        var recording = Recording();
        recording.SchemaVersion = 2;
        Assert.Contains("SchemaVersion", Assert.Throws<InvalidDataException>(() => importer.Import(recording)).Message);
        recording.SchemaVersion = 1;
        recording.TerritoryId = 0;
        Assert.Contains("TerritoryId", Assert.Throws<InvalidDataException>(() => importer.Import(recording)).Message);
        recording.TerritoryId = 42;
        recording.Samples.Clear();
        Assert.Contains("samples", Assert.Throws<InvalidDataException>(() => importer.Import(recording)).Message);
    }
}
