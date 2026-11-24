using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// v2 `events.jsonl` 的解码器。只保留轴需要的字段，坏行带行号与来源抛出；
/// 缺 `timestamp` / `type` 视为坏数据，缺其他字段按「没有这个事实」处理。
/// </summary>
public static class BardAxesEventReader
{
    public static IReadOnlyList<BardAxesEvent> Read(IReadOnlyList<string> lines, string origin)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(origin);

        var events = new List<BardAxesEvent>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!root.TryGetProperty("timestamp", out var timestampElement)
                    || timestampElement.ValueKind != JsonValueKind.Number
                    || !timestampElement.TryGetInt64(out var timestamp))
                {
                    throw new InvalidDataException($"{origin} line {index + 1} has no numeric timestamp.");
                }

                var type = root.TryGetProperty("type", out var typeElement)
                    && typeElement.ValueKind == JsonValueKind.String
                    ? typeElement.GetString() ?? string.Empty
                    : string.Empty;
                if (type.Length == 0)
                    throw new InvalidDataException($"{origin} line {index + 1} has no type.");

                var source = FflogsCacheJson.ReadLong(root, "sourceID");
                var target = FflogsCacheJson.ReadLong(root, "targetID");
                var targetable = FflogsCacheJson.ReadLong(root, "targetable");
                var ability = 0u;
                var abilityName = string.Empty;
                if (root.TryGetProperty("ability", out var abilityElement)
                    && abilityElement.ValueKind == JsonValueKind.Object)
                {
                    if (abilityElement.TryGetProperty("guid", out var guidElement)
                        && guidElement.ValueKind == JsonValueKind.Number
                        && guidElement.TryGetUInt32(out var guid))
                    {
                        ability = guid;
                    }

                    if (abilityElement.TryGetProperty("name", out var nameElement)
                        && nameElement.ValueKind == JsonValueKind.String)
                    {
                        abilityName = nameElement.GetString() ?? string.Empty;
                    }
                }

                events.Add(new BardAxesEvent(
                    timestamp, type, source, target, targetable, ability, index, abilityName,
                    FflogsCacheJson.ReadLong(root, "duration")));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{origin} line {index + 1} is not valid JSON.", exception);
            }
        }

        return events;
    }
}
