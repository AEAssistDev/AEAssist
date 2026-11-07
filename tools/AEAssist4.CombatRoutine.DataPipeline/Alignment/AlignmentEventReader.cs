using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>把 v2 `events.jsonl` 行读成 <see cref="AlignmentEvent"/>；只取对齐读数需要的字段，坏行抛 <see cref="InvalidDataException"/>。</summary>
public static class AlignmentEventReader
{
    /// <summary>逐行解析；`Order` 为文件内行号，用于同一时刻的稳定排序。</summary>
    public static IReadOnlyList<AlignmentEvent> Read(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var events = new List<AlignmentEvent>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            try
            {
                using var document = JsonDocument.Parse(lines[index]);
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
                    index));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"alignment event line {index + 1} is not valid JSON.", exception);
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
