using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Jobs;

namespace AEAssist4.CombatRoutine;

/// <summary>HUD facts sampled before borrowed combat buffers are returned.</summary>
[Service]
public sealed class CompactCapsuleFrameState(
    Configuration configuration,
    IClock clock,
    CombatTimelineService? timeline = null,
    ICombatFrameTargetSelector? selector = null) : ICombatFrameConsumer
{
    internal readonly record struct GaugeReading(string Field, int Value, int Maximum);
    internal readonly record struct Mechanic(TimelineEncounterEvent Event, long RemainingMs);
    internal readonly record struct TargetHints(int ExcludedSecondaries, ulong ForcedTargetId);

    private long? _sampleMs;

    internal CompactCapsuleSettings Fields => configuration.StatusCapsule?.CompactFields ?? CompactCapsuleSettings.Default;
    internal GaugeReading? Gauge { get; private set; }
    internal Mechanic? Next { get; private set; }
    internal TargetHints Targets { get; private set; }
    internal bool IsFresh => _sampleMs is { } sample && clock.ElapsedMs - sample is >= 0 and <= 1500;

    public void OnFrameUnavailable()
    {
        _sampleMs = null;
        Gauge = null;
        Next = null;
        Targets = default;
    }

    public void OnCombatFrame(in CombatFrame frame, bool isCombatPaused, bool isCombatStopped)
    {
        OnFrameUnavailable();
        if (configuration.StatusCapsule is not { Visible: true, Compact: true }
            || frame.Player.ObjectId == 0 || frame.Encounter.IsPvp == true)
            return;

        var fields = Fields;
        _sampleMs = clock.ElapsedMs;
        if (fields.ShowGauge)
            Gauge = ReadGauge(in frame);
        if (frame.Encounter.InCombat != true || frame.Player.IsDead == true)
            return;
        if (fields.ShowNextMechanic && timeline?.Current is { } schedule && frame.Encounter.CombatElapsedMs is >= 0 and { } elapsed)
            Next = NextMechanic(schedule.Events, timeline.PhaseState, elapsed);
        if (fields.ShowTargetHints)
            Targets = ReadTargetHints(in frame, selector);
    }

    internal static GaugeReading? ReadGauge(in CombatFrame frame)
    {
        if (frame.JobGauge is not { } gauge || !gauge.HasSlotForKind || frame.Player.JobId is not { } job
            || JobCatalog.For(job) is not { } definition || definition.GaugeKind != gauge.Kind)
            return null;

        var bounds = definition.Client.GaugeBounds;
        for (var i = 0; i < bounds.Count; i++)
        {
            var bound = bounds[i];
            if (bound.Max <= 1)
                continue;
            long value;
            if (bound.FieldId != SimulatedGaugeFieldId.None && definition.World.TryReadGaugeField(in gauge, bound.FieldId, out var raw))
                value = raw;
            else if (!definition.Client.TryReadTimelineField(in gauge, bound.Field, out value))
                continue;
            if (value >= 0 && value <= bound.Max)
                return new GaugeReading(bound.Field, (int)value, bound.Max);
        }
        return null;
    }

    internal static Mechanic? NextMechanic(IReadOnlyList<TimelineEncounterEvent> events, TimelinePhaseState phase, long elapsed)
    {
        Mechanic? next = null;
        for (var i = 0; i < events.Count; i++)
        {
            var candidate = events[i];
            var phaseBound = !string.IsNullOrEmpty(candidate.PhaseId);
            if (phaseBound && !string.Equals(candidate.PhaseId, phase.PhaseId, StringComparison.Ordinal))
                continue;
            var now = phaseBound ? phase.PhaseElapsedMs : elapsed;
            if (now < 0 || candidate.OffsetMs <= now)
                continue;
            var remaining = candidate.OffsetMs - now;
            if (!next.HasValue || remaining < next.Value.RemainingMs)
                next = new Mechanic(candidate, remaining);
        }
        return next;
    }

    internal static TargetHints ReadTargetHints(in CombatFrame frame, ICombatFrameTargetSelector? selector)
    {
        var current = frame.CurrentTarget.ObjectId.GetValueOrDefault();
        var forced = selector?.PendingForcedTargetId ?? 0;
        var excluded = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsHostile != true || entity.ObjectId == 0 || entity.ObjectId == current
                || entity.IsDead == true || entity.IsTargetable == false || entity.CurrentHp == 0)
                continue;
            if (entity.IsInvincible || selector?.IsDamageExcluded(in frame, in entity) == true)
                excluded++;
        }
        return new TargetHints(excluded, forced == current ? 0 : forced);
    }
}
