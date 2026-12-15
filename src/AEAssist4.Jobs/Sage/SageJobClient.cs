using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageGaugeModel;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist4.Jobs.Sage;

/// <summary>将客户端已充能蛇胆时间转为剩余毫秒，并提供调试与时间轴量谱字段读数。</summary>
internal sealed class SageJobClient : IJobClient
{
    public IReadOnlyList<JobGaugeBound> GaugeBounds { get; } =
    [
        new(SimulatedGaugeFieldId.Addersgall, "addersgall", AddersgallCap),
        new(SimulatedGaugeFieldId.Addersting, "addersting", AdderstingCap),
        new(SimulatedGaugeFieldId.Eukrasia, "eukrasia", 1),
        new(SimulatedGaugeFieldId.AddersgallRemainingMs, "addersgallTimerMs", (int)AddersgallIntervalMs)
    ];

    public IReadOnlyList<JobStatsDebugField> StatsDebugFields { get; } =
    [
        new("addersgall", payload => payload.Sage?.Addersgall),
        new("addersting", payload => payload.Sage?.Addersting),
        new("eukrasia", payload => payload.Sage?.Eukrasia),
        new("addersgallTimerMs", payload => payload.Sage?.AddersgallRemainingMs)
    ];

    public IReadOnlyList<string> TimelineGaugeFields { get; } =
        ["addersgall", "addersting", "eukrasia", "addersgallTimerMs"];

    public uint? RaiseActionId => 24287u;

    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        var raw = source.Sage;
        var remaining = raw.Addersgall >= AddersgallCap
            ? 0
            : AddersgallIntervalMs - Math.Clamp(raw.AddersgallRemainingMs, 0, AddersgallIntervalMs);
        payload = new(JobGaugeKind.Sage, 1, null)
        {
            Sage = raw with { AddersgallRemainingMs = remaining }
        };
        return true;
    }

    public IJobProbeTracker CreateProbeTracker() => new SageProbeTracker();

    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        if (gauge.Kind != JobGaugeKind.Sage || gauge.Sage is not { } reading)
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
