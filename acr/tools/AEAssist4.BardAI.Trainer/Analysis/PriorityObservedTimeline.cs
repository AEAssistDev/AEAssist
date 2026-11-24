using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 从世界的状态时间轴（<see cref="SimulatedCombatWorld.StatusTimeline"/>）整理出来的状态窗口表。
/// 它回答模型自己看不见的问题：某条 DoT 在某一跳时挂在哪些宿主身上（模型的 时间轴 没有目标列）。
/// 同一个形状也用来给 buff 窗口对账（`125`/`141`/`2216`/`2217`/`2218`/`2964` 的起止时刻）。
/// </summary>
internal sealed class PriorityObservedTimeline
{
    // 状态 id → 该状态的所有窗口（同一状态可以在不同宿主上各有一段）。
    private readonly Dictionary<uint, List<PriorityStatusWindow>> _windows;

    // 状态 id → 宿主 object id → 该宿主上的窗口。
    private readonly Dictionary<(uint StatusId, ulong Target), List<PriorityStatusWindow>> _byTarget;

    private PriorityObservedTimeline(
        Dictionary<uint, List<PriorityStatusWindow>> windows,
        Dictionary<(uint StatusId, ulong Target), List<PriorityStatusWindow>> byTarget,
        long endMs)
    {
        _windows = windows;
        _byTarget = byTarget;
        EndMs = endMs;
    }

    /// <summary>观测窗口的观察终点（超过它的窗口被截断到这里）。</summary>
    public long EndMs { get; }

    /// <summary>从状态时间轴整理一次。</summary>
    /// <param name="events">世界记录的状态变化序列（按时刻升序）。</param>
    /// <param name="endMs">观察终点：仍然挂着的窗口截断到这里。</param>
    public static PriorityObservedTimeline From(IReadOnlyList<DiagnosticStatusEvent> events, long endMs)
    {
        ArgumentNullException.ThrowIfNull(events);

        var windows = new Dictionary<uint, List<PriorityStatusWindow>>();
        var byTarget = new Dictionary<(uint, ulong), List<PriorityStatusWindow>>();
        var open = new Dictionary<(uint StatusId, ulong Target), int>();

        for (var index = 0; index < events.Count; index++)
        {
            var change = events[index];
            var key = (change.StatusId, change.TargetObjectId);
            if (change.Change == DiagnosticStatusChange.Removed || change.RemainingMs is null)
            {
                Close(key, change.AtMs);
                continue;
            }

            // Applied / Refreshed 都会把上一段结束在这一刻，再开一段新的。
            Close(key, change.AtMs);
            var window = new PriorityStatusWindow(change.StatusId, change.AtMs, change.AtMs + change.RemainingMs.Value);
            if (!windows.TryGetValue(change.StatusId, out var list))
            {
                list = [];
                windows[change.StatusId] = list;
            }

            list.Add(window);
            if (!byTarget.TryGetValue(key, out var targetList))
            {
                targetList = [];
                byTarget[key] = targetList;
            }

            targetList.Add(window);
            open[key] = targetList.Count - 1;
        }

        // 观察终点还挂着的窗口：截断到终点，而不是当成无限长。
        foreach (var pair in open)
        {
            var list = byTarget[pair.Key];
            var window = list[pair.Value];
            if (window.EndMs > endMs)
                list[pair.Value] = window with { EndMs = endMs };
        }

        var result = new PriorityObservedTimeline(windows, byTarget, endMs);
        Truncate(windows, endMs);
        return result;

        void Close((uint StatusId, ulong Target) target, long atMs)
        {
            if (!open.Remove(target, out var slot))
                return;
            var list = byTarget[target];
            var window = list[slot];
            if (atMs < window.EndMs)
                list[slot] = window with { EndMs = Math.Max(window.StartMs, atMs) };
        }
    }

    /// <summary>这个状态的所有窗口（所有宿主）。</summary>
    public IReadOnlyList<PriorityStatusWindow> Windows(uint statusId) =>
        _windows.TryGetValue(statusId, out var list) ? list : [];

    /// <summary>这个状态在某个宿主上的窗口。</summary>
    public IReadOnlyList<PriorityStatusWindow> Windows(uint statusId, ulong target) =>
        _byTarget.TryGetValue((statusId, target), out var list) ? list : [];

    /// <summary>
    /// 这一刻除 <paramref name="excludeTarget"/>（主目标）之外，还有哪些宿主身上挂着这个状态（每段窗口一条）。
    /// 窗口的起点同时是那一份快照的施加时刻（<see cref="PriorityObservedDamage"/> 按它复算乘区）。
    /// </summary>
    public IReadOnlyList<PriorityStatusWindow> ExtraWindows(uint statusId, long atMs, ulong excludeTarget)
    {
        List<PriorityStatusWindow>? found = null;
        foreach (var pair in _byTarget)
        {
            if (pair.Key.StatusId != statusId || pair.Key.Target == excludeTarget)
                continue;
            var list = pair.Value;
            for (var index = 0; index < list.Count; index++)
            {
                if (!list[index].IsActiveAt(atMs))
                    continue;
                (found ??= []).Add(list[index]);
                break;
            }
        }

        return found ?? (IReadOnlyList<PriorityStatusWindow>)[];
    }

    // 窗口已经按时刻推进，重叠段不会出现（刷新先关旧段）；终点截断对两张表都要做一遍。
    private static void Truncate(Dictionary<uint, List<PriorityStatusWindow>> windows, long endMs)
    {
        foreach (var list in windows.Values)
        {
            for (var index = 0; index < list.Count; index++)
            {
                var window = list[index];
                if (window.EndMs > endMs)
                    list[index] = window with { EndMs = Math.Max(window.StartMs, endMs) };
            }
        }
    }
}
