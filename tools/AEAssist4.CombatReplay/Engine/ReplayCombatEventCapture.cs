using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatReplay.Engine;

/// <summary>
/// Feeds replay events to simulated frames and the generic hazard sensor.
/// </summary>
internal sealed class ReplayCombatEventCapture : IMemApiCombatEventCapture
{
    private readonly Queue<CombatEvent> _pending = new(64);
    private readonly Queue<ExtendedCombatEvent> _extendedPending = new(32);
    private ulong _captureSequence;
    private long _lastPendingObservedAtMs;
    private bool _started;

    public bool IsActionEffectHookActive => _started;

    public void Start() => _started = true;

    public void Stop()
    {
        _started = false;
        _pending.Clear();
        _extendedPending.Clear();
    }

    public void EnqueueFrameEvents(IReadOnlyList<CombatEvent> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            // The publisher sorts by time first. Only pending events can overtake each other.
            _lastPendingObservedAtMs = _pending.Count == 0
                ? ev.ObservedAtMs
                : Math.Max(_lastPendingObservedAtMs, ev.ObservedAtMs);
            _pending.Enqueue(ev with { ObservedAtMs = _lastPendingObservedAtMs, SourceSequence = ++_captureSequence });
        }
    }

    /// <summary>向扩展原生事件队列追加本帧扩展事件（如 DirectorUpdate / TargetVfx / SystemLogMessage）。</summary>
    public void EnqueueExtendedEvents(ReadOnlySpan<ExtendedCombatEvent> events)
    {
        for (var i = 0; i < events.Length; i++)
            _extendedPending.Enqueue(events[i]);
    }

    public int CopyPendingEvents(Span<CombatEvent> destination, out bool overflowed)
    {
        overflowed = _pending.Count > destination.Length;
        var count = 0;
        foreach (var ev in _pending)
        {
            if (count >= destination.Length)
                break;
            destination[count++] = ev;
        }

        return count;
    }

    public void AdvancePublished(int count)
    {
        for (var i = 0; i < count && _pending.Count > 0; i++)
            _pending.Dequeue();
    }

    /// <inheritdoc />
    public int DrainExtendedEvents(Span<ExtendedCombatEvent> destination)
    {
        var count = 0;
        while (count < destination.Length && _extendedPending.Count > 0)
            destination[count++] = _extendedPending.Dequeue();
        return count;
    }
}
