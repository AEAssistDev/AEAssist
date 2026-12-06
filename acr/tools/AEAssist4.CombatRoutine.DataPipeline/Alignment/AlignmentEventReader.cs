using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>把 v2 `events.jsonl` 行读成 <see cref="AlignmentEvent"/>；只取对齐读数需要的字段，坏行抛 <see cref="InvalidDataException"/>。</summary>
public static class AlignmentEventReader
{
    /// <summary>逐行解析内存中的事件行集合；`Order` 为文件内行号，用于同一时刻的稳定排序。</summary>
    public static IReadOnlyList<AlignmentEvent> Read(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Read((IEnumerable<string>)lines);
    }

    /// <summary>流式逐行解析事件行序列（配合 <see cref="File.ReadLines(string)"/> 避免大数组 LOH 分配）。</summary>
    public static IReadOnlyList<AlignmentEvent> Read(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var events = lines is ICollection<string> collection
            ? new List<AlignmentEvent>(collection.Count)
            : new List<AlignmentEvent>();
        var index = 0;
        foreach (var line in lines)
        {
            var order = index++;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                events.Add(new AlignmentEvent(
                    ReadLong(root, "timestamp") ?? 0,
                    ReadString(root, "type"),
                    (int)(ReadLong(root, "sourceID") ?? 0),
                    ReadULong(root, "targetID"),
                    ReadGuid(root),
                    ReadDouble(root, "multiplier"),
                    ReadLong(root, "amount"),
                    ReadLong(root, "duration"),
                    order));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"alignment event line {order + 1} is not valid JSON.", exception);
            }
        }

        return events;
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    private static long? ReadLong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value)
            ? value
            : null;

    private static ulong? ReadULong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetUInt64(out var value)
            ? value
            : null;

    private static double? ReadDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value)
            ? value
            : null;

    private static uint ReadGuid(JsonElement root) =>
        root.TryGetProperty("ability", out var ability) && ability.ValueKind == JsonValueKind.Object
        && ability.TryGetProperty("guid", out var guid) && guid.ValueKind == JsonValueKind.Number && guid.TryGetUInt32(out var value)
            ? value
            : 0u;
}
