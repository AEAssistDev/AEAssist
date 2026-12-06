using System.Text.Json;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 把应对轴的通用信封（爆发时段 + 原始载荷）贴回副本轴快照（职业无关）。
///
/// <para>
/// 副本轴（schema 3）只描述 Boss 与怪物的事实；爆发时段与职业专属排班住在应对轴文件里。
/// 宿主加载方调用 <see cref="Bind(TimelineSchedule, string, string)"/> 核对副本轴哈希、提取通用爆发时段
/// 并附带原始 <see cref="TimelineResponsePayload"/>；职业专属字段由对应职业包自行解析。
/// </para>
/// </summary>
public static class TimelineResponseWindows
{
    /// <summary>唯一接受的应对轴信封版本。</summary>
    public const int SchemaVersion = 1;

    /// <summary>
    /// 读一段应对轴 JSON 信封并贴回副本轴：核对副本轴内容哈希，提取 <c>burstWindows</c>，
    /// 并将原始 JSON 与哈希挂到 <see cref="TimelineSchedule.ResponsePayload"/>。
    /// </summary>
    /// <param name="schedule">从副本轴文件读出的快照；爆发时段由本次调用写入。</param>
    /// <param name="json">应对轴文件的全文。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static TimelineSchedule Bind(TimelineSchedule schedule, string json, string origin)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"Response {origin} is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Response {origin} must be a JSON object.");

            var version = RequiredInt(root, "schemaVersion", origin);
            if (version != SchemaVersion)
                throw new FormatException($"Response {origin} declares schemaVersion={version}; only {SchemaVersion} is read.");

            var scheduleHash = RequiredString(root, "scheduleHash", origin);
            var lengthMs = RequiredLong(root, "lengthMs", origin);
            if (lengthMs <= 0)
                throw new FormatException($"Response {origin} has lengthMs={lengthMs}; it must be positive.");

            var expected = TimelineScheduleHash.Of(schedule);
            if (!string.Equals(scheduleHash, expected, StringComparison.Ordinal))
            {
                throw new FormatException(
                    $"Response {origin} was solved for schedule {scheduleHash}, but this timeline hashes to {expected}. Re-run `solve response` for it.");
            }

            var windows = ReadBurstWindows(root, lengthMs, origin);
            var payload = new TimelineResponsePayload(json, scheduleHash, origin);
            return schedule.WithBurstWindows(windows).WithResponsePayload(payload);
        }
    }

    private static IReadOnlyList<TimelineBurstWindow> ReadBurstWindows(JsonElement root, long lengthMs, string origin)
    {
        if (!root.TryGetProperty("burstWindows", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Response {origin} field 'burstWindows' must be an array.");

        var windows = new List<TimelineBurstWindow>(element.GetArrayLength());
        var previousEnd = 0L;
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Response {origin} has a non-object 'burstWindows' entry.");

            var startMs = RequiredLong(entry, "startMs", origin);
            var endMs = RequiredLong(entry, "endMs", origin);
            if (startMs < 0)
                throw new FormatException($"Response {origin} has a 'burstWindows' entry starting at {startMs}ms (negative).");
            if (endMs <= startMs)
                throw new FormatException($"Response {origin} has an empty or inverted 'burstWindows' interval [{startMs},{endMs}).");
            if (startMs < previousEnd)
                throw new FormatException($"Response {origin} has overlapping or unsorted 'burstWindows' entries at {startMs}ms.");
            if (endMs > lengthMs)
                throw new FormatException($"Response {origin} has a 'burstWindows' interval ending at {endMs}ms past lengthMs={lengthMs}.");

            previousEnd = endMs;
            windows.Add(new TimelineBurstWindow(startMs, endMs, TimelineBurstMode.Allowed));
        }

        return windows;
    }

    private static string RequiredString(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new FormatException($"Response {origin} field '{name}' must be a string.");
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException($"Response {origin} field '{name}' must not be empty.");
        return text;
    }

    private static long RequiredLong(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var parsed))
            throw new FormatException($"Response {origin} field '{name}' must be an integer.");
        return parsed;
    }

    private static int RequiredInt(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
            throw new FormatException($"Response {origin} field '{name}' must be an integer.");
        return parsed;
    }
}
