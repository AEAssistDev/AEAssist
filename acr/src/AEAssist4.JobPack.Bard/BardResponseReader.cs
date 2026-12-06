using System.Text.Json;

namespace AEAssist4.JobPack.Bard;

/// <summary>
/// 把 `bard-response-v1` 文档解析成 <see cref="BardResponse"/> 纯值。
/// 只读 JSON；不读文件、不比对副本轴（比对在消费方做），任何格式问题都抛 <see cref="FormatException"/>。
///
/// <para>
/// 严格解析是这一层的全部价值：未知字段一律报错（拼错的字段名不许静默变成默认值），
/// 窗口越界与重叠在解析期就拒，schema 版本只认 <see cref="SchemaVersion"/>。
/// </para>
/// </summary>
public static class BardResponseReader
{
    /// <summary>唯一接受的契约版本。</summary>
    public const int SchemaVersion = 1;

    /// <summary>歌名的闭集；写错就被拒，不做别名兼容。</summary>
    private static readonly string[] SongNames = ["mages-ballad", "armys-paeon", "wanderers-minuet"];

    /// <summary>从原始 JSON 文本解析一份诗人应对轴文档。</summary>
    /// <param name="json">应对轴 JSON 全文。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static BardResponse Read(string json, string origin)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"Bard response {origin} is not valid JSON: {exception.Message}", exception);
        }

        using (document)
            return Read(document.RootElement, origin);
    }

    /// <summary>解析一份应对轴文档。</summary>
    /// <param name="root">文档根 JSON 元素。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static BardResponse Read(JsonElement root, string origin)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException($"Bard response {origin} must be a JSON object.");

        EnsureOnlyProperties(root, origin, "schemaVersion", "fightId", "scheduleHash", "lengthMs",
            "burstWindows", "songAxis", "burstHead", "apexHold", "burstHeadHold", "dotPhaseBlacklist",
            "parameters", "solver");

        var version = RequiredInt(root, "schemaVersion", origin);
        if (version != SchemaVersion)
            throw new FormatException($"Bard response {origin} declares schemaVersion={version}; only {SchemaVersion} is read.");

        var fightId = RequiredString(root, "fightId", origin);
        var scheduleHash = RequiredString(root, "scheduleHash", origin);
        var lengthMs = RequiredLong(root, "lengthMs", origin);
        if (lengthMs <= 0)
            throw new FormatException($"Bard response {origin} has lengthMs={lengthMs}; it must be positive.");

        var burstWindows = ReadWindows(root, lengthMs, origin);
        var dotBlackouts = ReadDotBlackouts(root, lengthMs, origin);

        try
        {
            return new BardResponse(
                version,
                fightId,
                scheduleHash,
                lengthMs,
                burstWindows,
                ReadSongAxis(root, origin),
                ReadBurstHead(root, origin),
                ReadApexHold(root, origin),
                ReadBurstHeadHold(root, origin),
                dotBlackouts,
                ReadParameters(root, origin),
                ReadSolver(root, origin));
        }
        catch (ArgumentException exception)
        {
            throw new FormatException($"Bard response {origin} is invalid: {exception.Message}", exception);
        }
    }

    private static IReadOnlyList<BardResponseWindow> ReadWindows(JsonElement root, long lengthMs, string origin)
    {
        if (!root.TryGetProperty("burstWindows", out var element))
            return [];

        var windows = ReadIntervalObjects(element, "burstWindows", origin,
            (entry, start, end) => new BardResponseWindow(start, end), lengthMs);
        return windows;
    }

    private static IReadOnlyList<BardResponseDotBlackout> ReadDotBlackouts(JsonElement root, long lengthMs, string origin)
    {
        if (!root.TryGetProperty("dotPhaseBlacklist", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Bard response {origin} field 'dotPhaseBlacklist' must be an array.");

        var blackouts = new List<BardResponseDotBlackout>(element.GetArrayLength());
        var previousEnd = 0L;
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Bard response {origin} has a non-object dotPhaseBlacklist entry.");
            EnsureOnlyProperties(entry, origin, "startMs", "endMs", "reason");

            var startMs = RequiredLong(entry, "startMs", origin);
            var endMs = RequiredLong(entry, "endMs", origin);
            var reason = RequiredString(entry, "reason", origin);
            ValidateInterval(startMs, endMs, previousEnd, lengthMs, "dotPhaseBlacklist", origin);
            previousEnd = endMs;
            blackouts.Add(new BardResponseDotBlackout(startMs, endMs, reason));
        }

        return blackouts;
    }

    private static IReadOnlyList<T> ReadIntervalObjects<T>(
        JsonElement element,
        string field,
        string origin,
        Func<JsonElement, long, long, T> factory,
        long lengthMs)
        where T : struct
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Bard response {origin} field '{field}' must be an array.");

        var items = new List<T>(element.GetArrayLength());
        var previousEnd = 0L;
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Bard response {origin} has a non-object '{field}' entry.");
            EnsureOnlyProperties(entry, origin, "startMs", "endMs");

            var startMs = RequiredLong(entry, "startMs", origin);
            var endMs = RequiredLong(entry, "endMs", origin);
            ValidateInterval(startMs, endMs, previousEnd, lengthMs, field, origin);
            previousEnd = endMs;
            items.Add(factory(entry, startMs, endMs));
        }

        return items;
    }

    private static void ValidateInterval(long startMs, long endMs, long previousEnd, long lengthMs, string field, string origin)
    {
        if (startMs < 0)
            throw new FormatException($"Bard response {origin} has a '{field}' entry starting at {startMs}ms (negative).");
        if (endMs <= startMs)
            throw new FormatException($"Bard response {origin} has an empty or inverted '{field}' interval [{startMs},{endMs}).");
        if (startMs < previousEnd)
            throw new FormatException($"Bard response {origin} has overlapping or unsorted '{field}' entries at {startMs}ms.");
        if (endMs > lengthMs)
            throw new FormatException($"Bard response {origin} has a '{field}' interval ending at {endMs}ms past lengthMs={lengthMs}.");
    }

    private static IReadOnlyList<BardResponseSongStep> ReadSongAxis(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("songAxis", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Bard response {origin} field 'songAxis' must be an array.");

        var steps = new List<BardResponseSongStep>(element.GetArrayLength());
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Bard response {origin} has a non-object songAxis entry.");
            EnsureOnlyProperties(entry, origin, "song", "cutLeadMs");

            var song = RequiredString(entry, "song", origin);
            if (!SongNames.Contains(song, StringComparer.Ordinal))
                throw new FormatException($"Bard response {origin} has unknown song '{song}'; expected one of {string.Join(", ", SongNames)}.");

            var cutLeadMs = RequiredInt(entry, "cutLeadMs", origin);
            if (cutLeadMs is < 0 or > 45_000)
                throw new FormatException($"Bard response {origin} has cutLeadMs={cutLeadMs} outside 0..45000.");

            steps.Add(new BardResponseSongStep(song, cutLeadMs));
        }

        return steps;
    }

    private static IReadOnlyList<BardResponseBurstHeadStep> ReadBurstHead(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("burstHead", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Bard response {origin} field 'burstHead' must be an array.");

        var steps = new List<BardResponseBurstHeadStep>(element.GetArrayLength());
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"Bard response {origin} has a non-object burstHead entry.");
            EnsureOnlyProperties(entry, origin, "action", "gcdOffset", "gcdOffsetWhenHeadUnweavable");

            var action = RequiredString(entry, "action", origin);
            var gcdOffset = RequiredInt(entry, "gcdOffset", origin);
            if (gcdOffset is < 0 or > 3)
                throw new FormatException($"Bard response {origin} has gcdOffset={gcdOffset} outside 0..3.");

            int? fallback = null;
            if (entry.TryGetProperty("gcdOffsetWhenHeadUnweavable", out var fallbackElement))
            {
                if (fallbackElement.ValueKind != JsonValueKind.Number || !fallbackElement.TryGetInt32(out var parsed))
                    throw new FormatException($"Bard response {origin} field 'gcdOffsetWhenHeadUnweavable' must be an integer.");
                if (parsed is < 0 or > 3)
                    throw new FormatException($"Bard response {origin} has gcdOffsetWhenHeadUnweavable={parsed} outside 0..3.");
                fallback = parsed;
            }

            steps.Add(new BardResponseBurstHeadStep(action, gcdOffset, fallback));
        }

        return steps;
    }

    private static BardResponseApexHold? ReadApexHold(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("apexHold", out var element) || element.ValueKind == JsonValueKind.Null)
            return null;
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"Bard response {origin} field 'apexHold' must be an object or null.");

        EnsureOnlyProperties(element, origin, "ragingRemainingAtLeastMs", "ragingCooldownBelowMs",
            "ragingRemainingAtLeastMsWhenHeadUnweavable", "ragingCooldownBelowMsWhenHeadUnweavable");

        var remaining = RequiredLong(element, "ragingRemainingAtLeastMs", origin);
        var cooldown = RequiredLong(element, "ragingCooldownBelowMs", origin);
        if (remaining < 0 || cooldown < 0)
            throw new FormatException($"Bard response {origin} has a negative apexHold threshold.");

        long? fallbackRemaining = OptionalLong(element, "ragingRemainingAtLeastMsWhenHeadUnweavable", origin);
        long? fallbackCooldown = OptionalLong(element, "ragingCooldownBelowMsWhenHeadUnweavable", origin);

        return new BardResponseApexHold(remaining, cooldown, fallbackRemaining, fallbackCooldown);
    }

    private static IReadOnlyList<int> ReadBurstHeadHold(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("burstHeadHold", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"Bard response {origin} field 'burstHeadHold' must be an array.");

        var ids = new List<int>(element.GetArrayLength());
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Number || !entry.TryGetInt32(out var id) || id <= 0)
                throw new FormatException($"Bard response {origin} field 'burstHeadHold' must hold positive action ids.");
            if (ids.Contains(id))
                throw new FormatException($"Bard response {origin} lists action {id} twice in 'burstHeadHold'.");
            ids.Add(id);
        }

        return ids;
    }

    private static BardResponseParameters ReadParameters(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("parameters", out var element))
            return new BardResponseParameters(0, 0);
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"Bard response {origin} field 'parameters' must be an object.");

        EnsureOnlyProperties(element, origin, "songCutWeaveLeadMs", "burstStepSkipGraceMs");
        var weave = RequiredInt(element, "songCutWeaveLeadMs", origin);
        var grace = RequiredInt(element, "burstStepSkipGraceMs", origin);
        if (weave is < 0 or > 2_000)
            throw new FormatException($"Bard response {origin} has songCutWeaveLeadMs={weave} outside 0..2000.");
        if (grace is < 0 or > 10_000)
            throw new FormatException($"Bard response {origin} has burstStepSkipGraceMs={grace} outside 0..10000.");

        return new BardResponseParameters(weave, grace);
    }

    private static BardResponseSolver ReadSolver(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("solver", out var element))
            return new BardResponseSolver("unknown", "unknown", 0, "unknown", "unknown", "unknown");
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"Bard response {origin} field 'solver' must be an object.");

        EnsureOnlyProperties(element, origin, "name", "generatedOn", "budget", "fitSet", "selectSet", "verifySet");
        var budget = RequiredInt(element, "budget", origin);
        if (budget < 0)
            throw new FormatException($"Bard response {origin} has a negative solver budget.");

        return new BardResponseSolver(
            RequiredString(element, "name", origin),
            RequiredString(element, "generatedOn", origin),
            budget,
            RequiredString(element, "fitSet", origin),
            RequiredString(element, "selectSet", origin),
            RequiredString(element, "verifySet", origin));
    }

    // ── 解析小工具：与 TimelineScheduleReader 同一套口径（未知字段一律拒） ──

    private static void EnsureOnlyProperties(JsonElement element, string origin, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new FormatException($"Bard response {origin} has unknown field '{property.Name}'.");
        }
    }

    private static string RequiredString(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new FormatException($"Bard response {origin} field '{name}' must be a string.");
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException($"Bard response {origin} field '{name}' must not be empty.");
        return text;
    }

    private static long RequiredLong(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var parsed))
            throw new FormatException($"Bard response {origin} field '{name}' must be an integer.");
        return parsed;
    }

    private static int RequiredInt(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
            throw new FormatException($"Bard response {origin} field '{name}' must be an integer.");
        return parsed;
    }

    private static long? OptionalLong(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var parsed))
            throw new FormatException($"Bard response {origin} field '{name}' must be an integer or null.");
        return parsed;
    }
}
