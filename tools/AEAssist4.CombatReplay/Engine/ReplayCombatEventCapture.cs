using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatReplay.Engine;

/// <summary>
/// Supplies pending events to the generic hazard sensor. Simulated combat frames read from the world.
/// </summary>
internal sealed class ReplayCombatEventCapture : IMemApiCombatEventCapture
{
    private readonly Queue<CombatEvent> _pending = new(64);
    private readonly Queue<ExtendedCombatEvent> _extendedPending = new(32);
    private bool _started;

    public bool IsActionEffectHookActive => _started;

    public void Start() => _started = true;

    public void Stop()
    {
        _started = false;
        _pending.Clear();
        _extendedPending.Clear();
    }

    public void EnqueueFrameEvent(CombatEvent ev) => _pending.Enqueue(ev);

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
