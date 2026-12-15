using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Samurai.SamuraiGaugeModel;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist4.Jobs.Samurai;

/// <summary>转发宿主已采样的武士量谱，并提供探针、上限与时间轴读数。</summary>
public sealed class SamuraiJobClient : IJobClient
{
    public IReadOnlyList<JobGaugeBound> GaugeBounds { get; } =
    [
        new(SimulatedGaugeFieldId.Kenki, "kenki", KenkiCap),
        new(SimulatedGaugeFieldId.Meditation, "meditation", MeditationCap),
        new(SimulatedGaugeFieldId.Sen, "sen", 7),
        new(SimulatedGaugeFieldId.Kaeshi, "kaeshi", 4)
    ];

    public IReadOnlyList<JobStatsDebugField> StatsDebugFields { get; } =
    [
        new("kenki", payload => payload.Samurai?.Kenki),
        new("meditation", payload => payload.Samurai?.MeditationStacks),
        new("sen", payload => payload.Samurai is { } g ? (byte)g.Sen : null),
        new("kaeshi", payload => payload.Samurai is { } g ? (byte)g.Kaeshi : null)
    ];

    public IReadOnlyList<string> TimelineGaugeFields { get; } =
        ["kenki", "meditation", "sen", "kaeshi"];

    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = new(JobGaugeKind.Samurai, 1, null) { Samurai = source.Samurai };
        return true;
    }

    public IJobProbeTracker CreateProbeTracker() => new SamuraiProbeTracker();

    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        if (gauge.Kind != JobGaugeKind.Samurai || gauge.Samurai is not { } reading)
            return false;

        foreach (var metadata in Fields)
        {
            if (!string.Equals(field, metadata.Name, StringComparison.Ordinal))
                continue;
            value = Read(reading, metadata.Slot);
            return true;
        }

        return false;
    }
}
