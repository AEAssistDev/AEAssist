using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AEAssist4.DutyFlow;

/// <summary>录制数据转流程的生成选项。</summary>
public sealed class DutyFlowRecordingImportOptions
{
    public DutyEntryMode? EntryMode { get; set; }
    public float RouteStepYalms { get; set; } = 8f;
    public float TeleportDistanceYalms { get; set; } = 12f;
}

/// <summary>录制数据转流程的生成报告。</summary>
public sealed class DutyFlowRecordingImportReport
{
    public int Samples { get; internal set; }
    public int RouteNodes { get; internal set; }
    public int RouteWaypoints { get; internal set; }
    public int Interactables { get; internal set; }
    public int Transitions { get; internal set; }
    public int BossNodes { get; internal set; }
    public int ManualMarks { get; internal set; }
    public int BossArenaManualRequired { get; internal set; }
    public int EmittedNodes { get; internal set; }
    public List<string> Warnings { get; } = [];
    public DutyFlowValidationResult Validation { get; internal set; } = null!;
}

/// <summary>录制数据转流程的结果。</summary>
public readonly record struct DutyFlowRecordingImportResult(
    DutyFlowDocument Document, DutyFlowRecordingImportReport Report);

/// <summary>把原始录制数据转换为可编辑的 DutyFlow 草稿。</summary>
public sealed class DutyFlowRecordingImporter
{
    public DutyFlowRecordingImportResult Import(string json, DutyFlowRecordingImportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        DutyFlowRecordingDocument? recording;
        try
        {
            recording = JsonSerializer.Deserialize(json, DutyFlowJsonContext.Default.DutyFlowRecordingDocument);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid recording JSON: {ex.Message}", ex);
        }

        return Import(recording ?? throw new InvalidDataException("Recording is null."), options);
    }

    public DutyFlowRecordingImportResult Import(DutyFlowRecordingDocument recording,
        DutyFlowRecordingImportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(recording);
        if (recording.SchemaVersion != DutyFlowRecordingDocument.CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported recording SchemaVersion {recording.SchemaVersion}.");
        if (recording.TerritoryId == 0)
            throw new InvalidDataException("Recording TerritoryId must be positive.");
        if (recording.Samples is not { Count: > 0 })
            throw new InvalidDataException("Recording contains no samples.");
        if (recording.Samples.Any(s => s is null) || recording.Events is null || recording.Events.Any(e => e is null))
            throw new InvalidDataException("Recording contains a null sample or event list entry.");

        options ??= new();
        if (!float.IsFinite(options.RouteStepYalms) || options.RouteStepYalms <= 0 ||
            !float.IsFinite(options.TeleportDistanceYalms) || options.TeleportDistanceYalms <= 0)
            throw new ArgumentException("Route step and teleport distance must be finite and positive.", nameof(options));

        var mode = options.EntryMode;
        var document = new DutyFlowDocument
        {
            TerritoryId = recording.TerritoryId,
            ContentFinderConditionId = recording.ContentFinderConditionId,
            DutyKey = recording.DutyKey,
            DisplayName = recording.DisplayName,
            MinLevel = recording.MinLevel,
            PartySize = recording.PartySize,
            SupportsTrust = mode is null ? recording.SupportsTrust : mode == DutyEntryMode.Trust,
            SupportsDutySupport = mode is null ? recording.SupportsDutySupport : mode == DutyEntryMode.DutySupport,
            SupportsDutyFinder = mode is null ? recording.SupportsDutyFinder : true
        };
        var report = new DutyFlowRecordingImportReport { Samples = recording.Samples.Count };
        var bosses = new HashSet<uint>();
        var route = new List<DutyFlowVector3>();
        DutyFlowVector3? lastTarget = null;
        DutyFlowRecordingSample? previous = null;
        var samples = recording.Samples.OrderBy(s => s.ElapsedMs).ToArray();
        var index = 0;

        // Process transitions before a landing sample stamped in the same frame.
        foreach (var evt in recording.Events.OrderBy(e => e.ElapsedMs))
        {
            while (index < samples.Length && samples[index].ElapsedMs < evt.ElapsedMs)
                AppendSample(samples[index++]);

            FlushRoute();
            var kind = evt.Kind switch
            {
                DutyFlowRecordingEventKind.InteractObject when evt.InteractableKind == DutyInteractableKind.Shortcut
                    => DutyFlowNodeKind.Shortcut,
                DutyFlowRecordingEventKind.InteractObject => DutyFlowNodeKind.Interactable,
                DutyFlowRecordingEventKind.ManualMark => evt.NodeKind ?? DutyFlowNodeKind.PullAnchor,
                DutyFlowRecordingEventKind.BossEngaged or DutyFlowRecordingEventKind.BossDefeated
                    => DutyFlowNodeKind.BossArena,
                DutyFlowRecordingEventKind.Transition when evt.NodeKind == DutyFlowNodeKind.Shortcut
                    => DutyFlowNodeKind.Shortcut,
                DutyFlowRecordingEventKind.Transition => DutyFlowNodeKind.Transition,
                _ => throw new InvalidDataException($"Unknown recording event kind {evt.Kind}.")
            };
            if (evt.Kind == DutyFlowRecordingEventKind.ManualMark)
                report.ManualMarks++;
            if (kind == DutyFlowNodeKind.BossArena && evt.DataId != 0 && !bosses.Add(evt.DataId))
                continue;

            var node = new DutyFlowNode
            {
                Id = $"record-event-{document.Nodes.Count + 1}",
                Kind = kind,
                Position = evt.Position,
                Label = evt.Label,
                DataId = evt.DataId,
                RequiresYesNo = evt.RequiresYesNo,
                InteractableKind = evt.InteractableKind ?? DutyInteractableKind.Generic
            };
            switch (kind)
            {
                case DutyFlowNodeKind.PullAnchor:
                    node.ToleranceYalms = 2.5f;
                    node.ClearRadiusYalms = 1f;
                    report.RouteNodes++;
                    break;
                case DutyFlowNodeKind.BossArena:
                    node.PrimaryBossDataId = evt.DataId;
                    node.WaitForParty = true;
                    node.ArenaBounds = null;
                    report.BossNodes++;
                    report.BossArenaManualRequired++;
                    report.Warnings.Add($"{node.Id}: configure boss arena bounds manually in Studio.");
                    break;
                case DutyFlowNodeKind.Wait:
                    node.WaitCondition = DutyFlowWaitCondition.OutOfCombat;
                    node.WaitTimeoutSec = 10f;
                    break;
                case DutyFlowNodeKind.Interactable:
                    report.Interactables++;
                    break;
                case DutyFlowNodeKind.Transition:
                case DutyFlowNodeKind.Shortcut:
                    node.ExpectedDestination = evt.Destination ?? samples.ElementAtOrDefault(index)?.Position;
                    if (node.ExpectedDestination is null)
                        report.Warnings.Add($"{node.Id}: transition has no destination or following sample.");
                    previous = null;
                    report.Transitions++;
                    break;
            }
            document.Nodes.Add(node);
            lastTarget = node.ExpectedDestination ?? node.Position;
        }
        while (index < samples.Length)
            AppendSample(samples[index++]);
        FlushRoute();
        report.EmittedNodes = document.Nodes.Count;
        report.Validation = DutyFlowValidator.Validate(document);
        return new(document, report);

        void AppendSample(DutyFlowRecordingSample sample)
        {
            if (previous is not null &&
                ((previous.TerritoryId != 0 && sample.TerritoryId != 0 && previous.TerritoryId != sample.TerritoryId) ||
                 Distance(previous.Position, sample.Position) >= options.TeleportDistanceYalms))
            {
                FlushRoute();
                document.Nodes.Add(new DutyFlowNode
                {
                    Id = $"record-jump-{document.Nodes.Count + 1}",
                    Kind = DutyFlowNodeKind.Transition,
                    Position = previous.Position,
                    ExpectedDestination = sample.Position
                });
                report.Transitions++;
                lastTarget = sample.Position;
            }
            previous = sample;
            if (route.Count == 0 || !route[^1].Equals(sample.Position))
                route.Add(sample.Position);
        }

        void FlushRoute()
        {
            if (route.Count == 0)
                return;

            var end = route[^1];
            var waypoints = new List<DutyFlowVector3>();
            var anchor = lastTarget ?? route[0];
            for (var i = 0; i < route.Count - 1; i++)
            {
                if (Distance(anchor, route[i]) < options.RouteStepYalms)
                    continue;
                anchor = route[i];
                waypoints.Add(anchor);
            }
            if (waypoints.Count > 0 && Distance(waypoints[^1], end) < 1f)
                waypoints.RemoveAt(waypoints.Count - 1);
            route.Clear();
            if (waypoints.Count == 0 && lastTarget is { } target && target.Equals(end))
                return;

            document.Nodes.Add(new DutyFlowNode
            {
                Id = $"record-route-{++report.RouteNodes}",
                Kind = DutyFlowNodeKind.PullAnchor,
                Position = end,
                Waypoints = [.. waypoints],
                ToleranceYalms = 2.5f,
                ClearRadiusYalms = 1f
            });
            report.RouteWaypoints += waypoints.Count;
            lastTarget = end;
        }
    }

    private static float Distance(DutyFlowVector3 a, DutyFlowVector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}
