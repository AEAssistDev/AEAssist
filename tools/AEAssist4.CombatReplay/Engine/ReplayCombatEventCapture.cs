using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatReplay.Engine;

/// <summary>
/// Supplies pending events to the generic hazard sensor. Simulated combat frames read from the world.
/// </summary>
internal sealed class ReplayCombatEventCapture : IMemApiCombatEventCapture
{
    private readonly Queue<CombatEvent> _pending = new(64);
    private bool _started;

    public bool IsActionEffectHookActive => _started;

    public void Start() => _started = true;

    public void Stop()
    {
        _started = false;
        _pending.Clear();
    }

    public void EnqueueFrameEvent(CombatEvent ev) => _pending.Enqueue(ev);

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
}
