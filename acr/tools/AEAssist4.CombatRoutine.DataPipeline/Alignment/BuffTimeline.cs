namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 某个 buff 挂在诗人身上的区间表。`applybuff`/`refreshbuff` 开或续（按 duration 给出截止），`removebuff` 收；
/// 没有 removebuff 时按 duration 截止，二者都没有则截到战斗结束。
/// </summary>
public sealed class BuffTimeline
{
    private readonly List<(long Start, long End)> _intervals;

    private BuffTimeline(List<(long Start, long End)> intervals) => _intervals = intervals;

    /// <summary>区间（半开，毫秒绝对时刻）。</summary>
    public IReadOnlyList<(long Start, long End)> Intervals => _intervals;

    /// <summary>按 buff id 与诗人 id 建表；只认 `targetID == bardId` 的事件（自身状态）。</summary>
    public static BuffTimeline Build(IReadOnlyList<AlignmentEvent> events, uint guid, int bardId, long endMs)
    {
        ArgumentNullException.ThrowIfNull(events);
        var intervals = new List<(long Start, long End)>();
        long? open = null;
        var expectedEnd = long.MaxValue;
        var self = (ulong)bardId;
        foreach (var item in events
            .Where(e => e.Guid == guid && e.Target == self)
            .OrderBy(e => e.Timestamp)
            .ThenBy(e => e.Order))
        {
            switch (item.Type)
            {
                case "applybuff":
                case "refreshbuff":
                    if (open is { } expiredStart && expectedEnd <= item.Timestamp)
                    {
                        intervals.Add((expiredStart, expectedEnd));
                        open = null;
                    }

                    open ??= item.Timestamp;
                    expectedEnd = item.Duration is { } duration ? item.Timestamp + duration : long.MaxValue;
                    break;
                case "removebuff":
                    if (open is { } removedStart)
                    {
                        intervals.Add((removedStart, Math.Min(item.Timestamp, expectedEnd)));
                        open = null;
                    }

                    break;
            }
        }

        if (open is { } last)
            intervals.Add((last, Math.Min(endMs, expectedEnd)));
        return new BuffTimeline(intervals);
    }

    /// <summary>`ms` 时刻是否落在某个区间内（半开）。</summary>
    public bool ActiveAt(long ms)
    {
        foreach (var interval in _intervals)
        {
            if (ms >= interval.Start && ms < interval.End)
                return true;
        }

        return false;
    }
}
