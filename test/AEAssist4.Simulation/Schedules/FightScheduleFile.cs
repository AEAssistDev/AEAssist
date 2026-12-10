using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 一份 boss 时间轴文件（`Schedules/*.json`）的契约类型（schema v4）。
/// </summary>
public sealed class FightScheduleFile
{
    /// <summary>本构建读写的 schema 版本（直切 v4）。</summary>
    public const int CurrentSchemaVersion = 4;

    /// <summary>合法的证据类别（`fflogs` = 日志标定，其余与机制 profile 同一套词汇）。</summary>
    public static readonly IReadOnlySet<string> EvidenceKinds =
        new HashSet<string>(StringComparer.Ordinal) { "fflogs", "code", "probe", "external" };

    private FightScheduleFile(
        string id, string? title, int? encounter, int? zone, string? patch,
        long lengthMs, FightSchedule schedule,
        IReadOnlyList<MechanicsEvidence> evidence, IReadOnlyList<MechanicsUnresolved> unresolved)
    {
        Id = id;
        Title = title;
        Encounter = encounter;
        Zone = zone;
        Patch = patch;
        LengthMs = lengthMs;
        Schedule = schedule;
        Evidence = evidence;
        Unresolved = unresolved;
    }

    /// <summary>轴的稳定 id（= 文件名去掉 `.json` = `Resolve` 的键）。</summary>
    public string Id { get; }

    /// <summary>人读的一句话描述；可缺省。</summary>
    public string? Title { get; }

    /// <summary>FFLogs encounterID（rankings 用的那个）；可缺省。</summary>
    public int? Encounter { get; }

    /// <summary>FFLogs zoneID；可缺省。</summary>
    public int? Zone { get; }

    /// <summary>标定时的游戏版本（例如 `7.5`）；可缺省。</summary>
    public string? Patch { get; }

    /// <summary>声明的总长（毫秒，&gt; 0）。</summary>
    public long LengthMs { get; }

    /// <summary>解析并校验完的时间轴本体。</summary>
    public FightSchedule Schedule { get; }

    /// <summary>标定证据（至少一条）。</summary>
    public IReadOnlyList<MechanicsEvidence> Evidence { get; }

    /// <summary>未确认项（可空列表；不阻断使用，但必须可见）。</summary>
    public IReadOnlyList<MechanicsUnresolved> Unresolved { get; }

    /// <summary>共享契约的阶段图；null 表示本轴未声明阶段图。</summary>
    public TimelinePhaseGraph? Phases => Schedule.Timeline.PhaseGraph;

    /// <summary>
    /// 从磁盘读一份轴文件。同目录 `responses/&lt;id&gt;.json` 存在就一并贴回爆发时段：
    /// 副本轴文件只描述 Boss 与怪物，爆发时段来自应对轴，两档一起才是一份完整时间轴。
    /// </summary>
    public static FightScheduleFile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var responsePath = ResponsePath(path);
        var responseJson = File.Exists(responsePath) ? File.ReadAllText(responsePath) : null;
        return Parse(File.ReadAllText(path), path, responseJson, responsePath);
    }

    /// <summary>轴文件旁的应对轴路径：`&lt;dir&gt;/responses/&lt;id&gt;.json`（`id` = 文件名去 `.json`）。</summary>
    /// <param name="axisPath">副本轴文件路径。</param>
    public static string ResponsePath(string axisPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisPath);
        var id = Path.GetFileNameWithoutExtension(axisPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(axisPath)) ?? ".";
        return Path.Combine(directory, "responses", id + ".json");
    }

    /// <summary>从 JSON 文本解析；`origin` 只出现在错误信息里（测试用内存文本）。</summary>
    public static FightScheduleFile Parse(string json, string origin = "<inline>", string? responseJson = null, string? responseOrigin = null)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Fight schedule {origin} is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Fight schedule {origin} must be a JSON object.");
            EnsureOnlyProperties(root, origin,
                "id", "schemaVersion", "kind", "title", "territoryId", "contentId", "encounter", "zone", "patch", "schedule", "layout", "evidence", "unresolved");

            if (root.TryGetProperty("kind", out var kindEl))
            {
                if (kindEl.ValueKind != JsonValueKind.String || kindEl.GetString() != "encounter")
                    throw new InvalidDataException($"Fight schedule {origin} kind must be 'encounter' when specified.");
            }

            var id = RequiredString(root, "id", origin);
            ValidateId(id, origin);
            var schemaVersion = RequiredInt(root, "schemaVersion", origin);
            if (schemaVersion != CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    $"Fight schedule {origin} uses schemaVersion {schemaVersion}; this build reads {CurrentSchemaVersion}.");
            }

            var title = OptionalString(root, "title", origin);
            var encounter = OptionalInt(root, "encounter", origin);
            var zone = OptionalInt(root, "zone", origin);
            var patch = OptionalString(root, "patch", origin);

            TimelineSchedule timeline;
            try
            {
                timeline = TimelineScheduleReader.Read(RequiredProperty(root, "schedule", origin), origin);
                if (responseJson is not null)
                    timeline = TimelineResponseWindows.Bind(timeline, responseJson, responseOrigin ?? origin);
            }
            catch (FormatException exception)
            {
                throw new InvalidDataException($"Fight schedule {origin} has an invalid schedule: {exception.Message}", exception);
            }

            FightSchedule schedule;
            try
            {
                schedule = new FightSchedule(timeline).WithLayout(ParseLayout(root, origin, timeline));
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"Fight schedule {origin} has invalid segments: {exception.Message}", exception);
            }

            var evidence = ParseEvidence(root, origin);
            if (evidence.Count == 0)
                throw new InvalidDataException($"Fight schedule {origin} lists no evidence; a boss timeline without calibration evidence belongs nowhere.");
            var unresolved = ParseUnresolved(root, origin);

            return new FightScheduleFile(id, title, encounter, zone, patch, timeline.LengthMs, schedule, evidence, unresolved);
        }
    }

    private static void ValidateId(string id, string origin)
    {
        var previousDash = true;
        foreach (var character in id)
        {
            var ok = character is (>= 'a' and <= 'z') or (>= '0' and <= '9')
                || (character == '-' && !previousDash);
            if (!ok)
                throw new InvalidDataException($"Fight schedule {origin} has id '{id}'; expected kebab-case [a-z0-9-] (no leading/trailing/double dash).");
            previousDash = character == '-';
        }

        if (id.Length == 0 || previousDash)
            throw new InvalidDataException($"Fight schedule {origin} has id '{id}'; expected kebab-case [a-z0-9-] (no leading/trailing/double dash).");
    }

    private static IReadOnlyList<MechanicsEvidence> ParseEvidence(JsonElement root, string origin)
    {
        var entries = RequiredArray(root, "evidence", origin);
        var evidence = new List<MechanicsEvidence>(entries.GetArrayLength());
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Fight schedule {origin} has a non-object evidence entry.");
            EnsureOnlyProperties(entry, origin, "kind", "reference", "claim");

            var kind = RequiredString(entry, "kind", origin);
            if (!EvidenceKinds.Contains(kind))
                throw new InvalidDataException($"Fight schedule {origin} has evidence kind '{kind}' (expected fflogs|code|probe|external).");

            evidence.Add(new MechanicsEvidence(kind, RequiredString(entry, "reference", origin), RequiredString(entry, "claim", origin)));
        }

        return evidence;
    }

    private static FightScheduleLayout? ParseLayout(JsonElement root, string origin, TimelineSchedule timeline)
    {
        if (!root.TryGetProperty("layout", out var layout))
            return null;
        if (layout.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Fight schedule {origin} has a non-object layout.");
        EnsureOnlyProperties(layout, origin, "dummyHost", "tracks");

        var knownIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in timeline.Targets)
            knownIds.Add(target.Id);

        var dummyHost = OptionalString(layout, "dummyHost", origin);
        if (dummyHost is not null && !knownIds.Contains(dummyHost))
            throw new InvalidDataException($"Fight schedule {origin} layout.dummyHost '{dummyHost}' is not a declared target id.");

        var tracks = new Dictionary<string, IReadOnlyList<TargetKeyframe>>(StringComparer.Ordinal);
        foreach (var entry in RequiredArray(layout, "tracks", origin).EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Fight schedule {origin} has a non-object layout track.");
            EnsureOnlyProperties(entry, origin, "targetId", "keyframes");

            var targetId = RequiredString(entry, "targetId", origin);
            if (!knownIds.Contains(targetId))
                throw new InvalidDataException($"Fight schedule {origin} layout track '{targetId}' is not a declared target id.");
            if (tracks.ContainsKey(targetId))
                throw new InvalidDataException($"Fight schedule {origin} layout lists a track for '{targetId}' twice.");

            var frames = new List<TargetKeyframe>();
            foreach (var frame in RequiredArray(entry, "keyframes", origin).EnumerateArray())
            {
                if (frame.ValueKind != JsonValueKind.Array || frame.GetArrayLength() != 3
                    || frame.EnumerateArray().Any(static item => item.ValueKind != JsonValueKind.Number)
                    || !frame[0].TryGetInt64(out var atMs))
                {
                    throw new InvalidDataException(
                        $"Fight schedule {origin} layout track '{targetId}' has a keyframe that is not [atMs, x, z] numbers.");
                }

                frames.Add(new TargetKeyframe(atMs, (float)frame[1].GetDouble(), (float)frame[2].GetDouble()));
            }

            tracks[targetId] = frames;
        }

        try
        {
            return new FightScheduleLayout(tracks, dummyHost);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException($"Fight schedule {origin} has an invalid layout: {exception.Message}", exception);
        }
    }

    private static IReadOnlyList<MechanicsUnresolved> ParseUnresolved(JsonElement root, string origin)
    {
        var entries = RequiredArray(root, "unresolved", origin);
        var unresolved = new List<MechanicsUnresolved>(entries.GetArrayLength());
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Fight schedule {origin} has a non-object unresolved entry.");
            EnsureOnlyProperties(entry, origin, "id", "question", "currentDefault", "probe");

            var id = RequiredString(entry, "id", origin);
            if (!ids.Add(id))
                throw new InvalidDataException($"Fight schedule {origin} lists unresolved item '{id}' twice.");
            unresolved.Add(new MechanicsUnresolved(
                id, RequiredString(entry, "question", origin),
                RequiredString(entry, "currentDefault", origin), RequiredString(entry, "probe", origin)));
        }

        return unresolved;
    }

    private static void EnsureOnlyProperties(JsonElement element, string origin, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new InvalidDataException($"Fight schedule {origin} has unknown field '{property.Name}'.");
        }
    }

    private static JsonElement RequiredArray(JsonElement root, string name, string origin)
    {
        var element = RequiredProperty(root, name, origin);
        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be an array.");
        return element;
    }

    private static string RequiredString(JsonElement root, string name, string origin)
    {
        var element = RequiredProperty(root, name, origin);
        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be a string.");
        var value = element.GetString()!;
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must not be empty.");
        return value;
    }

    private static string? OptionalString(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element))
            return null;
        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be a string when present.");
        return element.GetString();
    }

    private static int RequiredInt(JsonElement root, string name, string origin)
    {
        var element = RequiredProperty(root, name, origin);
        if (!element.TryGetInt32(out var value))
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be a 32-bit integer.");
        return value;
    }

    private static int? OptionalInt(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element))
            return null;
        if (!element.TryGetInt32(out var value))
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be a 32-bit integer when present.");
        return value;
    }

    private static JsonElement RequiredProperty(JsonElement root, string name, string origin) =>
        root.TryGetProperty(name, out var element)
            ? element
            : throw new InvalidDataException($"Fight schedule {origin} is missing required field '{name}'.");
}
