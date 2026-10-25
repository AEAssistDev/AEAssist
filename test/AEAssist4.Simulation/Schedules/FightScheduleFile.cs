using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 一份 **boss 时间轴文件**（`Schedules/*.json`）的契约类型：实战标定出来的轴是**数据**，不是代码——
/// 一个 boss 一份 JSON，随源码走（与 `Profiles/` 的机制 profile 同一套做法：严格解析、带证据、
/// 测试钉住 shipped 文件）。格式契约见 `docs/contracts/fight-schedule.md`。
///
/// 校验规则（全部当场抛 <see cref="InvalidDataException"/>，不返回半份文件）：
/// * `id` 必填，kebab-case（`[a-z0-9]+(-[a-z0-9]+)*`）——它同时是文件名与 `FightSchedules.Resolve` 的键；
/// * `schemaVersion` 必须是 <see cref="CurrentSchemaVersion"/>；
/// * `schedule.lengthMs` 必填且 &gt; 0（总长是战斗数据，"未声明"不是合法状态——那会退回按窗口猜）；
/// * `schedule.segments` 可空数组（= 全程可打），每段 `startMs ≥ 0`、`endMs > startMs`、
///   `window` 是 `untargetable|invulnerable|action-locked|player-dead` 的 `+` 组合；
///   升序/不重叠/`lengthMs ≥` 最后一段由 `TimelineScheduleReader` 与 `FightSchedule` 复核；
/// * `schedule.dotBlacklist` / `schedule.targets` / `schedule.burstWindows` 可选，校验规则见
///   `TimelineScheduleReader`；最多两个同时存活的 `focus` 目标；
/// * `evidence` 必填且**至少一条**：没有标定证据的轴不配进这个目录（demo 场留在代码里）；
///   `kind` ∈ <see cref="EvidenceKinds"/>（比 profile 多一个 `fflogs`：日志标定是本格式的主证据源）；
/// * `unresolved` 必填（可以为空）：形状与语义同机制 profile 的未确认项——**不阻断使用**
///   （研究口径的时间轴本来就是"当前最好的已知"），但必须写出来。
/// </summary>
public sealed class FightScheduleFile
{
    /// <summary>本构建读写的 schema 版本。</summary>
    public const int CurrentSchemaVersion = 2;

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

    /// <summary>从磁盘读一份轴文件；任何格式问题都抛，不返回半份。</summary>
    public static FightScheduleFile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>从 JSON 文本解析；`origin` 只出现在错误信息里（测试用内存文本）。</summary>
    public static FightScheduleFile Parse(string json, string origin = "<inline>")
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
            EnsureOnlyProperties(root, origin, "id", "schemaVersion", "title", "encounter", "zone", "patch", "schedule", "evidence", "unresolved");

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
            }
            catch (FormatException exception)
            {
                throw new InvalidDataException($"Fight schedule {origin} has an invalid schedule: {exception.Message}", exception);
            }

            FightSchedule schedule;
            try
            {
                // 升序、不重叠、lengthMs ≥ 最后一段：复用战斗数据自己的不变量，不另写一份。
                schedule = new FightSchedule(timeline);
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

    // id 同时是文件名与 Resolve 的键：只收 kebab-case，Resolve 的小写化才不会改变它。
    private static void ValidateId(string id, string origin)
    {
        var previousDash = true; // 空串、首尾连字符都借这一位判掉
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

    private static long RequiredLong(JsonElement root, string name, string origin)
    {
        var element = RequiredProperty(root, name, origin);
        if (!element.TryGetInt64(out var value))
            throw new InvalidDataException($"Fight schedule {origin} field '{name}' must be an integer.");
        return value;
    }

    private static JsonElement RequiredProperty(JsonElement root, string name, string origin) =>
        root.TryGetProperty(name, out var element)
            ? element
            : throw new InvalidDataException($"Fight schedule {origin} is missing required field '{name}'.");
}
