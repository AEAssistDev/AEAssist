using System.Text.Json;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 把应对轴的爆发时段贴回副本轴快照。
///
/// <para>
/// 副本轴（schema 3）只描述 Boss 与怪物的事实；"什么时候开爆发"是角色行为，
/// 落盘在应对轴里。加载方读完两份文件后调 <see cref="Bind(TimelineSchedule, BardResponse, string)"/>
/// 合出一份内存快照，于是每个消费方（`CombatTimeline`、`BardTimeline`、指纹）都还看到同一份时间轴。
/// 应对轴本体也留在快照上（<see cref="TimelineSchedule.Response"/>），包靠它拿排班与两个容差。
/// </para>
/// </summary>
public static class TimelineResponseWindows
{
    /// <summary>应对轴窗口 → 快照窗口。应对轴只声明"这里该爆发"，所以一律 <see cref="TimelineBurstMode.Allowed"/>。</summary>
    /// <param name="response">解析好的应对轴。</param>
    public static IReadOnlyList<TimelineBurstWindow> Of(BardResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.BurstWindows.Count == 0)
            return [];

        var windows = new TimelineBurstWindow[response.BurstWindows.Count];
        for (var index = 0; index < windows.Length; index++)
        {
            var window = response.BurstWindows[index];
            windows[index] = new TimelineBurstWindow(window.StartMs, window.EndMs, TimelineBurstMode.Allowed);
        }

        return windows;
    }

    /// <summary>读一段应对轴 JSON。格式错、未知字段、版本不对都抛 <see cref="FormatException"/>。</summary>
    /// <param name="json">应对轴文件的全文。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static BardResponse Read(string json, string origin)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        return BardResponseReader.Read(document.RootElement, origin);
    }

    /// <summary>
    /// 把应对轴贴回副本轴。对应关系由副本轴指纹保证：应对轴认的是它被解出来的那张轴，
    /// 换了轴就必须重解，否则直接拒绝（宁可不爆发，也不要按错的窗开）。
    /// </summary>
    /// <param name="schedule">从副本轴文件读出来的快照（此时还没有爆发时段）。</param>
    /// <param name="response">解析好的应对轴。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static TimelineSchedule Bind(TimelineSchedule schedule, BardResponse response, string origin)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(response);

        var expected = BardResponseHash.Of(schedule);
        if (!string.Equals(response.ScheduleHash, expected, StringComparison.Ordinal))
        {
            throw new FormatException(
                $"Response {origin} was solved for schedule {response.ScheduleHash}, but this timeline hashes to {expected}. Re-run `solve response` for it.");
        }

        return schedule.WithBurstWindows(Of(response)).WithResponse(response);
    }

    /// <summary>读一段应对轴 JSON 并贴回副本轴；等价于 <see cref="Read"/> 后调 <see cref="Bind(TimelineSchedule, BardResponse, string)"/>。</summary>
    /// <param name="schedule">从副本轴文件读出来的快照（此时还没有爆发时段）。</param>
    /// <param name="json">应对轴文件的全文。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static TimelineSchedule Bind(TimelineSchedule schedule, string json, string origin) =>
        Bind(schedule, Read(json, origin), origin);
}
