using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// v2 `events.jsonl` 的解码器。只保留轴需要的字段，坏行带行号与来源抛出；
/// 缺 `timestamp` / `type` 视为坏数据，缺其他字段按「没有这个事实」处理。
/// </summary>
public static class BardAxesEventReader
{
    /// <summary>解码内存中的事件行集合。</summary>
    public static IReadOnlyList<BardAxesEvent> Read(IReadOnlyList<string> lines, string origin)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Read((IEnumerable<string>)lines, origin);
    }

    /// <summary>流式解码事件行序列（配合 <see cref="File.ReadLines(string)"/> 使用，避免大数组 LOH 分配）。</summary>
    public static IReadOnlyList<BardAxesEvent> Read(IEnumerable<string> lines, string origin)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(origin);

        var events = lines is ICollection<string> collection
            ? new List<BardAxesEvent>(collection.Count)
            : new List<BardAxesEvent>();
        var index = 0;
        foreach (var line in lines)
        {
            var order = index++;
            if (string.IsNullOrWhiteSpace(line))
                continue;
            events.Add(ParseLine(line, order, origin));
        }

        return events;
    }

    /// <summary>
    /// 单遍流式读取 `events.jsonl`：同时产出全部 <see cref="BardAxesEvent"/> 与诗人动作身份命中率，
    /// 消除「先扫一遍算命中率、再全量读一遍解码」的双遍重复解析与 LOH 分配。
    /// </summary>
    internal static IReadOnlyList<BardAxesEvent> ReadFileWithIdentity(
        string eventsPath,
        string origin,
        long startTime,
        int bardActorId,
        IReadOnlySet<(long Bucket, uint Ability)> sequenceKeys,
        out double identityHitRate)
    {
        ArgumentNullException.ThrowIfNull(eventsPath);
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(sequenceKeys);

        var events = new List<BardAxesEvent>();
        var matched = new HashSet<(long Bucket, uint Ability)>();
        var index = 0;
        foreach (var line in File.ReadLines(eventsPath))
        {
            var order = index++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var parsed = ParseLine(line, order, origin);
            events.Add(parsed);

            if (parsed.SourceId == bardActorId
                && string.Equals(parsed.Type, BardAxesEventType.Cast, StringComparison.Ordinal))
            {
                var key = (FflogsCacheJson.FloorDiv100(parsed.Timestamp - startTime), parsed.AbilityId);
                if (sequenceKeys.Contains(key))
                    matched.Add(key);
            }
        }

        identityHitRate = sequenceKeys.Count == 0 ? 0d : (double)matched.Count / sequenceKeys.Count;
        return events;
    }

    private static BardAxesEvent ParseLine(string line, int order, string origin)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (!root.TryGetProperty("timestamp", out var timestampElement)
                || timestampElement.ValueKind != JsonValueKind.Number
                || !timestampElement.TryGetInt64(out var timestamp))
            {
                throw new InvalidDataException($"{origin} line {order + 1} has no numeric timestamp.");
            }

            var type = root.TryGetProperty("type", out var typeElement)
                && typeElement.ValueKind == JsonValueKind.String
                ? typeElement.GetString() ?? string.Empty
                : string.Empty;
            if (type.Length == 0)
                throw new InvalidDataException($"{origin} line {order + 1} has no type.");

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

            return new BardAxesEvent(
                timestamp, type, source, target, targetable, ability, order, abilityName,
                FflogsCacheJson.ReadLong(root, "duration"));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin} line {order + 1} is not valid JSON.", exception);
        }
    }
}
