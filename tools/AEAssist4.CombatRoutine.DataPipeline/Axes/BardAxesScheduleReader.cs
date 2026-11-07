using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 读 `test/AEAssist4.Simulation/Schedules/*.json`（schema 2，`schedule.segments`）与
/// `artifacts/fflogs/schedules/*-draft.json`（schema 1，顶层 `segments`）。
/// 格式错误当场抛 `InvalidDataException`，不返回半份文件。
/// </summary>
public static class BardAxesScheduleReader
{
    /// <summary>读一份人工轴。文件不存在或结构不对由调用方转成退出码 2。</summary>
    public static BardAxesScheduleAxis Read(string path, string source)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(source);

        if (!File.Exists(path))
            throw new InvalidDataException($"axis file not found: {source}");

        using var document = Parse(path, source);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{source}: root must be an object.");

        var schedule = root.TryGetProperty("schedule", out var scheduleElement)
            && scheduleElement.ValueKind == JsonValueKind.Object
                ? scheduleElement
                : root;

        var lengthMs = ReadLong(schedule, "lengthMs", source, required: false) ?? 0;
        var untargetable = ReadUntargetable(schedule, source);
        var targetable = ReadTargetable(schedule, source);
        return new BardAxesScheduleAxis(source, lengthMs, untargetable, targetable);
    }

    /// <summary>草稿不存在时返回 null；存在则按同一套段规则读。</summary>
    public static BardAxesScheduleAxis? ReadDraftOrNull(string path, string source) =>
        File.Exists(path) ? Read(path, source) : null;

    private static List<BardAxesSpan> ReadUntargetable(JsonElement schedule, string source)
    {
        var spans = new List<BardAxesSpan>();
        if (!schedule.TryGetProperty("segments", out var segments)
            || segments.ValueKind == JsonValueKind.Null)
        {
            return spans;
        }

        if (segments.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{source}: segments must be an array.");

        foreach (var segment in segments.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{source}: every segment must be an object.");
            var start = ReadLong(segment, "startMs", source, required: true)!.Value;
            var end = ReadLong(segment, "endMs", source, required: true)!.Value;
            if (start < 0 || end <= start)
                throw new InvalidDataException($"{source}: segment [{start},{end}) is not a positive interval.");
            var window = segment.TryGetProperty("window", out var windowElement)
                && windowElement.ValueKind == JsonValueKind.String
                    ? windowElement.GetString() ?? string.Empty
                    : string.Empty;
            if (window.Contains("untargetable", StringComparison.Ordinal))
                spans.Add(new BardAxesSpan(start, end));
        }

        return Sort(spans);
    }

    private static List<BardAxesSpan> ReadTargetable(JsonElement schedule, string source)
    {
        var spans = new List<BardAxesSpan>();
        if (!schedule.TryGetProperty("targets", out var targets)
            || targets.ValueKind == JsonValueKind.Null)
        {
            return spans;
        }

        if (targets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{source}: targets must be an array.");

        foreach (var target in targets.EnumerateArray())
        {
            if (target.ValueKind != JsonValueKind.Object
                || !target.TryGetProperty("targetable", out var ranges)
                || ranges.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (ranges.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{source}: targetable must be an array of [start,end] pairs.");

            foreach (var range in ranges.EnumerateArray())
            {
                if (range.ValueKind != JsonValueKind.Array || range.GetArrayLength() != 2)
                    throw new InvalidDataException($"{source}: targetable entry must be a [start,end] pair.");
                var startElement = range[0];
                var endElement = range[1];
                if (startElement.ValueKind != JsonValueKind.Number
                    || !startElement.TryGetInt64(out var start)
                    || endElement.ValueKind != JsonValueKind.Number
                    || !endElement.TryGetInt64(out var end)
                    || start < 0
                    || end <= start)
                {
                    throw new InvalidDataException($"{source}: targetable entry is not a positive interval.");
                }

                spans.Add(new BardAxesSpan(start, end));
            }
        }

        return Sort(spans);
    }

    private static JsonDocument Parse(string path, string source)
    {
        try
        {
            return JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: not valid JSON.", exception);
        }
        catch (IOException exception)
        {
            throw new InvalidDataException($"{source}: could not be read ({exception.Message}).", exception);
        }
    }

    private static long? ReadLong(JsonElement element, string name, string source, bool required)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
                throw new InvalidDataException($"{source}: missing '{name}'.");
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number))
            throw new InvalidDataException($"{source}: '{name}' must be an integer.");
        return number;
    }

    private static List<BardAxesSpan> Sort(List<BardAxesSpan> spans)
    {
        spans.Sort(static (left, right) =>
        {
            var start = left.StartMs.CompareTo(right.StartMs);
            return start != 0 ? start : left.EndMs.CompareTo(right.EndMs);
        });
        return spans;
    }
}
