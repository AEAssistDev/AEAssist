using System.Text.Json;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 把统一文档里的 `schedule` 段解析成 <see cref="TimelineSchedule"/> 纯值。
/// 只读 JSON；不绑定 live actor、不读文件、不依赖 Core 的 timeline 树。
/// </summary>
public static class TimelineScheduleReader
{
    /// <summary>解析一个 `schedule` 对象；任何格式问题都抛 <see cref="FormatException"/>。</summary>
    /// <param name="schedule">`schedule` 段的 JSON 元素。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    /// <param name="allowBurstWindows">
    /// 是否接受 `burstWindows`。默认不接受：副本轴只管 Boss 与怪物的事实，爆发时段是角色行为，
    /// 住在应对轴里（`acr/config/responses/&lt;fight-id&gt;.json`），由加载方
    /// <see cref="TimelineSchedule.WithBurstWindows"/> 贴回快照。
    /// </param>
    public static TimelineSchedule Read(JsonElement schedule, string origin, bool allowBurstWindows = false)
    {
        if (schedule.ValueKind != JsonValueKind.Object)
            throw new FormatException($"Timeline schedule {origin} must be a JSON object.");

        // `phases` 是阶段图的输入（阶段起点 + 阶段内相对偏移），由数据层与模拟世界
        // 展开成绝对 `segments`；这里只容忍这个键，不当作拼错的字段拒绝。
        EnsureOnlyProperties(schedule, origin,
            "lengthMs", "segments", "dotBlacklist", "targets", "burstWindows", "phases");

        if (!allowBurstWindows && schedule.TryGetProperty("burstWindows", out _))
            throw new FormatException(
                $"Timeline schedule {origin} still declares 'burstWindows'. Burst windows are a response, not a fight fact: "
                + "move them to responses/<fight-id>.json next to this file (or acr/config/responses/<fight-id>.json) "
                + "and bump schemaVersion to 3.");

        var lengthMs = RequiredLong(schedule, "lengthMs", origin);
        if (lengthMs <= 0)
            throw new FormatException($"Timeline schedule {origin} has lengthMs={lengthMs}; it must be positive.");

        var segments = ReadSegments(schedule, origin);
        var dotBlacklist = ReadDotBlacklist(schedule, origin);
        var targets = ReadTargets(schedule, origin);
        var burstWindows = allowBurstWindows ? ReadBurstWindows(schedule, origin) : [];

        if (segments.Count > 0 && segments[^1].EndMs > lengthMs)
            throw new FormatException($"Timeline schedule {origin} declares lengthMs={lengthMs} but a segment ends at {segments[^1].EndMs}ms.");
        ValidateAgainstLength(lengthMs, targets, burstWindows, origin);
        ValidateFocusConcurrency(targets, lengthMs, origin);

        try
        {
            return new TimelineSchedule(lengthMs, segments, dotBlacklist, targets, burstWindows);
        }
        catch (ArgumentException exception)
        {
            throw new FormatException($"Timeline schedule {origin} is invalid: {exception.Message}", exception);
        }
    }

    private static IReadOnlyList<TimelineSegment> ReadSegments(JsonElement schedule, string origin)
    {
        if (!schedule.TryGetProperty("segments", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Timeline schedule {origin} field 'segments' must be an array.");

        var segments = new List<TimelineSegment>(element.GetArrayLength());
        var previousEnd = 0L;
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Timeline schedule {origin} has a non-object segment entry.");
            EnsureOnlyProperties(entry, origin, "startMs", "endMs", "window");

            var startMs = RequiredLong(entry, "startMs", origin);
            var endMs = RequiredLong(entry, "endMs", origin);
            if (startMs < 0)
                throw new FormatException($"Timeline schedule {origin} has a segment starting at {startMs}ms (negative).");
            if (endMs <= startMs)
                throw new FormatException($"Timeline schedule {origin} has an empty or inverted segment [{startMs},{endMs}).");
            if (startMs < previousEnd)
                throw new FormatException($"Timeline schedule {origin} has overlapping or unsorted segments at {startMs}ms.");
            previousEnd = endMs;

            segments.Add(new TimelineSegment(startMs, endMs, ParseWindow(RequiredString(entry, "window", origin), origin)));
        }

        return segments;
    }

    private static IReadOnlyList<TimelineDotBlacklistEntry> ReadDotBlacklist(JsonElement schedule, string origin)
    {
        if (!schedule.TryGetProperty("dotBlacklist", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Timeline schedule {origin} field 'dotBlacklist' must be an array.");

        var entries = new List<TimelineDotBlacklistEntry>(element.GetArrayLength());
        var seen = new HashSet<uint>();
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Timeline schedule {origin} has a non-object dotBlacklist entry.");
            EnsureOnlyProperties(entry, origin, "dataId", "name");

            var dataId = RequiredUInt(entry, "dataId", origin);
            if (!seen.Add(dataId))
                throw new FormatException($"Timeline schedule {origin} lists dotBlacklist dataId {dataId} twice.");
            entries.Add(new TimelineDotBlacklistEntry(dataId, OptionalString(entry, "name", origin)));
        }

        return entries;
    }

    private static IReadOnlyList<TimelineTarget> ReadTargets(JsonElement schedule, string origin)
    {
        if (!schedule.TryGetProperty("targets", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Timeline schedule {origin} field 'targets' must be an array.");

        var targets = new List<TimelineTarget>(element.GetArrayLength());
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Timeline schedule {origin} has a non-object target entry.");
            EnsureOnlyProperties(entry, origin,
                "id", "dataId", "bnpcNameId", "name", "role", "spawnMs", "despawnMs", "targetable");

            var id = RequiredString(entry, "id", origin);
            var dataId = RequiredUInt(entry, "dataId", origin);
            var role = ParseRole(RequiredString(entry, "role", origin), origin);
            var spawnMs = RequiredLong(entry, "spawnMs", origin);
            var despawnMs = OptionalLong(entry, "despawnMs", origin);
            var targetable = ReadTargetable(entry, origin);

            try
            {
                var target = new TimelineTarget(
                    id, dataId, role, spawnMs, despawnMs, targetable,
                    OptionalUInt(entry, "bnpcNameId", origin), OptionalString(entry, "name", origin));
                foreach (var interval in target.Targetable)
                {
                    if (interval.StartMs < target.SpawnMs
                        || (target.DespawnMs is { } despawn && interval.EndMs > despawn))
                        throw new ArgumentException($"targetable interval [{interval.StartMs},{interval.EndMs}) is outside the target lifetime.");
                }

                targets.Add(target);
            }
            catch (ArgumentException exception)
            {
                throw new FormatException($"Timeline schedule {origin} target '{id}' is invalid: {exception.Message}", exception);
            }
        }

        return targets;
    }

    private static IReadOnlyList<TimelineInterval> ReadTargetable(JsonElement target, string origin)
    {
        if (!target.TryGetProperty("targetable", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Timeline schedule {origin} target field 'targetable' must be an array.");

        var intervals = new List<TimelineInterval>(element.GetArrayLength());
        var previousEnd = 0L;
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() != 2)
                throw new FormatException($"Timeline schedule {origin} target 'targetable' entries must be [startMs, endMs].");
            if (!entry[0].TryGetInt64(out var startMs) || !entry[1].TryGetInt64(out var endMs))
                throw new FormatException($"Timeline schedule {origin} target 'targetable' entries must be integer pairs.");
            if (startMs < 0 || endMs <= startMs)
                throw new FormatException($"Timeline schedule {origin} has invalid targetable interval [{startMs},{endMs}).");
            if (startMs < previousEnd)
                throw new FormatException($"Timeline schedule {origin} has overlapping or unsorted targetable intervals at {startMs}ms.");
            previousEnd = endMs;
            intervals.Add(new TimelineInterval(startMs, endMs));
        }

        return intervals;
    }

    private static IReadOnlyList<TimelineBurstWindow> ReadBurstWindows(JsonElement schedule, string origin)
    {
        if (!schedule.TryGetProperty("burstWindows", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Timeline schedule {origin} field 'burstWindows' must be an array.");

        var windows = new List<TimelineBurstWindow>(element.GetArrayLength());
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Timeline schedule {origin} has a non-object burstWindows entry.");
            EnsureOnlyProperties(entry, origin, "startMs", "endMs", "mode");

            var startMs = RequiredLong(entry, "startMs", origin);
            var endMs = RequiredLong(entry, "endMs", origin);
            if (startMs < 0 || endMs <= startMs)
                throw new FormatException($"Timeline schedule {origin} has invalid burst window [{startMs},{endMs}).");
            var mode = ParseBurstMode(RequiredString(entry, "mode", origin), origin);
            windows.Add(new TimelineBurstWindow(startMs, endMs, mode));
        }

        return windows;
    }

    private static void ValidateAgainstLength(
        long lengthMs,
        IReadOnlyList<TimelineTarget> targets,
        IReadOnlyList<TimelineBurstWindow> burstWindows,
        string origin)
    {
        foreach (var target in targets)
        {
            if (target.SpawnMs >= lengthMs || (target.DespawnMs is { } despawn && despawn > lengthMs))
                throw new FormatException($"Timeline schedule {origin} target '{target.Id}' falls outside lengthMs={lengthMs}.");
            foreach (var interval in target.Targetable)
            {
                if (interval.EndMs > lengthMs)
                    throw new FormatException($"Timeline schedule {origin} target '{target.Id}' has a targetable interval ending at {interval.EndMs}ms beyond lengthMs={lengthMs}.");
            }
        }

        foreach (var window in burstWindows)
        {
            if (window.EndMs > lengthMs)
                throw new FormatException($"Timeline schedule {origin} has a burst window ending at {window.EndMs}ms beyond lengthMs={lengthMs}.");
        }
    }

    private static void ValidateFocusConcurrency(IReadOnlyList<TimelineTarget> targets, long lengthMs, string origin)
    {
        var events = new List<(long TimeMs, int Delta)>();
        foreach (var target in targets)
        {
            if (target.Role != TimelineTargetRole.Focus)
                continue;

            // 只数“能打”的时段；3 个 focus 同时存活、但任一时刻最多 2 个可选中是合法局面。
            var intervals = target.Targetable.Count > 0
                ? target.Targetable
                : [new TimelineInterval(target.SpawnMs, target.DespawnMs ?? lengthMs)];
            foreach (var interval in intervals)
            {
                events.Add((interval.StartMs, 1));
                events.Add((interval.EndMs, -1));
            }
        }

        events.Sort(static (left, right) =>
            left.TimeMs != right.TimeMs ? left.TimeMs.CompareTo(right.TimeMs) : left.Delta.CompareTo(right.Delta));

        var alive = 0;
        foreach (var (timeMs, delta) in events)
        {
            alive += delta;
            if (alive > 2)
                throw new FormatException($"Timeline schedule {origin} has more than 2 targetable focus targets at {timeMs}ms.");
        }
    }

    private static TimelineWindowFlags ParseWindow(string text, string origin)
    {
        var flags = TimelineWindowFlags.None;
        foreach (var token in text.Split('+', StringSplitOptions.TrimEntries))
        {
            flags |= token switch
            {
                "untargetable" => TimelineWindowFlags.Untargetable,
                "invulnerable" => TimelineWindowFlags.Invulnerable,
                "action-locked" => TimelineWindowFlags.ActionLocked,
                "player-dead" => TimelineWindowFlags.PlayerDead,
                _ => throw new FormatException(
                    $"Timeline schedule {origin} has window '{text}'; expected tokens untargetable|invulnerable|action-locked|player-dead joined by '+'."),
            };
        }

        if (flags == TimelineWindowFlags.None)
            throw new FormatException($"Timeline schedule {origin} has window '{text}'; a segment must declare at least one window flag.");
        return flags;
    }

    private static TimelineTargetRole ParseRole(string text, string origin) => text switch
    {
        "focus" => TimelineTargetRole.Focus,
        "aoe" => TimelineTargetRole.Aoe,
        _ => throw new FormatException($"Timeline schedule {origin} has target role '{text}'; expected focus|aoe."),
    };

    private static TimelineBurstMode ParseBurstMode(string text, string origin) => text switch
    {
        "allowed" => TimelineBurstMode.Allowed,
        "forbidden" => TimelineBurstMode.Forbidden,
        _ => throw new FormatException($"Timeline schedule {origin} has burst mode '{text}'; expected allowed|forbidden."),
    };

    private static void EnsureOnlyProperties(JsonElement element, string origin, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new FormatException($"Timeline schedule {origin} has unknown field '{property.Name}'.");
        }
    }

    private static JsonElement RequiredProperty(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value))
            throw new FormatException($"Timeline schedule {origin} is missing required field '{name}'.");
        return value;
    }

    private static string RequiredString(JsonElement element, string name, string origin)
    {
        var value = RequiredProperty(element, name, origin);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be a non-empty string.");
        return value.GetString()!;
    }

    private static string? OptionalString(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be a non-empty string or null.");
        return value.GetString();
    }

    private static long RequiredLong(JsonElement element, string name, string origin)
    {
        var value = RequiredProperty(element, name, origin);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result))
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be an integer.");
        return result;
    }

    private static long? OptionalLong(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result))
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be an integer or null.");
        return result;
    }

    private static uint RequiredUInt(JsonElement element, string name, string origin)
    {
        var value = RequiredProperty(element, name, origin);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt32(out var result) || result == 0)
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be a positive integer.");
        return result;
    }

    private static uint? OptionalUInt(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt32(out var result) || result == 0)
            throw new FormatException($"Timeline schedule {origin} field '{name}' must be a positive integer or null.");
        return result;
    }
}
