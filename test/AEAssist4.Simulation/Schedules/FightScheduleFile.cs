using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 一份 boss 时间轴文件（`Schedules/*.json`）的契约类型：实战标定出来的轴是数据，不是代码——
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
/// * `schedule.dotBlacklist` / `schedule.targets` 可选，校验规则见
///   `TimelineScheduleReader`；最多两个同时存活的 `focus` 目标；
///   爆发时段**不在**这里（schema 3 起：它是角色行为），住在同目录 `responses/&lt;id&gt;.json`；
/// * `evidence` 必填且至少一条：没有标定证据的轴不配进这个目录（demo 场留在代码里）；
///   `kind` ∈ <see cref="EvidenceKinds"/>（比 profile 多一个 `fflogs`：日志标定是本格式的主证据源）；
/// * `unresolved` 必填（可以为空）：形状与语义同机制 profile 的未确认项——不阻断使用
///   （研究口径的时间轴本来就是"当前最好的已知"），但必须写出来。
/// </summary>
public sealed class FightScheduleFile
{
    /// <summary>本构建读写的 schema 版本。</summary>
    /// <remarks>
    /// schema 3 把 `burstWindows` 摘出副本轴——"什么时候开爆发"是角色行为，不是 Boss 与怪物的事实。
    /// 它现在住在应对轴 `acr/config/responses/&lt;fight-id&gt;.json`（契约见 `bard-response-v1`），
    /// 由 <see cref="Load"/> 读同目录 `responses/` 里的那一份贴回快照：
    /// 文件分两档，内存里仍是一份完整时间轴。
    /// </remarks>
    public const int CurrentSchemaVersion = 3;

    /// <summary>合法的证据类别（`fflogs` = 日志标定，其余与机制 profile 同一套词汇）。</summary>
    public static readonly IReadOnlySet<string> EvidenceKinds =
        new HashSet<string>(StringComparer.Ordinal) { "fflogs", "code", "probe", "external" };

    private FightScheduleFile(
        string id, string? title, int? encounter, int? zone, string? patch,
        long lengthMs, FightSchedule schedule,
        IReadOnlyList<MechanicsEvidence> evidence, IReadOnlyList<MechanicsUnresolved> unresolved,
        FightPhaseGraph? phases = null)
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
        Phases = phases;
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

    /// <summary>
    /// 阶段图：可选。它让"血量轴"可以被表达——阶段起点是血量跌破 / 读条 /
    /// 刷怪 / 台词，阶段内的窗口是相对该阶段起点的偏移。
    ///
    /// <para>
    /// 它与 <see cref="Schedule"/> 的关系：<see cref="Schedule"/> 是"这次标定（某个击杀速度）下
    /// 展开好的绝对段"，世界与策略直接用那一份；阶段图是写轴的人的输入，
    /// 要换成另一个击杀速度时重新给一份 <see cref="FightPhaseResolution"/> 再展开，不必改文件。
    /// </para>
    /// <para>
    /// null = 这份轴不是阶段化的（绝大多数时间轴副本都是这种情况）。
    /// </para>
    /// </summary>
    public FightPhaseGraph? Phases { get; }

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
    /// <param name="json">副本轴 JSON 全文（schema 3，不含 `burstWindows`）。</param>
    /// <param name="origin">错误信息里的来源。</param>
    /// <param name="responseJson">应对轴 JSON 全文；null = 这份轴没有应对轴，爆发时段为空。</param>
    /// <param name="responseOrigin">应对轴在错误信息里的来源。</param>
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
            EnsureOnlyProperties(root, origin, "id", "schemaVersion", "title", "encounter", "zone", "patch", "schedule", "layout", "evidence", "unresolved");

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
                // 爆发时段不在副本轴里：由应对轴贴回（`BardResponseHash` 已核对是同一张轴）。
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
                // 升序、不重叠、lengthMs ≥ 最后一段：复用战斗数据自己的不变量，不另写一份。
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

            // 阶段图：可选。有它的时候 `schedule.segments` 是"这次标定的那一刻"，
            // 消费方可以改用阶段图 + 一份解析展开——见 `FightScheduleFile.Phases`。
            var phases = ParsePhases(root, origin);

            return new FightScheduleFile(id, title, encounter, zone, patch, timeline.LengthMs, schedule, evidence, unresolved, phases);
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

    /// <summary>
    /// 解析可选的 `schedule.phases`。
    ///
    /// <para>
    /// 形状（全部字段都写清，缺一个就抛——半张阶段图会让展开少掉整段窗口）：
    /// </para>
    /// <code>
    /// "phases": [
    ///   { "name": "phase-1", "trigger": { "kind": "time", "atMs": 0 },
    ///     "scripts": [ { "offsetMs": 0, "durationMs": 8000, "window": "untargetable" } ] }
    /// ]
    /// </code>
    /// <para>
    /// `trigger.kind` ∈ `time|hp-below|ability-cast|actor-spawn|voice-line`，
    /// 各自带 `atMs` / `hpPercent` / `actionId` / `nameId` / `text`。
    /// 只收该类触发真正用到的那一个键：多写一个键等于"以为填了另一类"，
    /// 而展开时那一类不会被读到。
    /// </para>
    /// </summary>
    private static FightPhaseGraph? ParsePhases(JsonElement root, string origin)
    {
        if (!root.TryGetProperty("schedule", out var schedule) || schedule.ValueKind != JsonValueKind.Object)
            return null;
        if (!schedule.TryGetProperty("phases", out var phases))
            return null;
        if (phases.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Fight schedule {origin} has a non-array schedule.phases.");

        var parsed = new List<FightPhase>(phases.GetArrayLength());
        foreach (var entry in phases.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Fight schedule {origin} has a non-object phase entry.");
            EnsureOnlyProperties(entry, origin, "name", "trigger", "scripts");

            var name = RequiredString(entry, "name", origin);
            var trigger = ParsePhaseTrigger(RequiredProperty(entry, "trigger", origin), origin, name);

            var scriptEntries = RequiredArray(entry, "scripts", origin);
            var scripts = new List<FightPhaseScript>(scriptEntries.GetArrayLength());
            foreach (var scriptEntry in scriptEntries.EnumerateArray())
            {
                if (scriptEntry.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"Fight schedule {origin} phase '{name}' has a non-object script entry.");
                EnsureOnlyProperties(scriptEntry, origin, "offsetMs", "durationMs", "window", "targetId");
                scripts.Add(new FightPhaseScript(
                    RequiredLong(scriptEntry, "offsetMs", origin),
                    RequiredLong(scriptEntry, "durationMs", origin),
                    ParseWindow(RequiredString(scriptEntry, "window", origin), origin),
                    OptionalString(scriptEntry, "targetId", origin)));
            }

            parsed.Add(new FightPhase(name, trigger, scripts));
        }

        return parsed.Count == 0 ? null : new FightPhaseGraph(parsed);
    }

    private static FightPhaseTrigger ParsePhaseTrigger(JsonElement trigger, string origin, string phaseName)
    {
        if (trigger.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Fight schedule {origin} phase '{phaseName}' has a non-object trigger.");

        var kind = RequiredString(trigger, "kind", origin);
        switch (kind)
        {
            case "time":
                EnsureOnlyProperties(trigger, origin, "kind", "atMs");
                return FightPhaseTrigger.Time(RequiredLong(trigger, "atMs", origin));
            case "hp-below":
                EnsureOnlyProperties(trigger, origin, "kind", "hpPercent");
                try
                {
                    return FightPhaseTrigger.HpBelow(RequiredFloat(trigger, "hpPercent", origin));
                }
                catch (ArgumentOutOfRangeException exception)
                {
                    throw new InvalidDataException(
                        $"Fight schedule {origin} phase '{phaseName}' has an invalid hpPercent: {exception.Message}", exception);
                }

            case "ability-cast":
                EnsureOnlyProperties(trigger, origin, "kind", "actionId");
                return FightPhaseTrigger.AbilityCast((uint)RequiredLong(trigger, "actionId", origin));
            case "actor-spawn":
                EnsureOnlyProperties(trigger, origin, "kind", "nameId");
                return FightPhaseTrigger.ActorSpawn((uint)RequiredLong(trigger, "nameId", origin));
            case "voice-line":
                EnsureOnlyProperties(trigger, origin, "kind", "text");
                return FightPhaseTrigger.VoiceLine(RequiredString(trigger, "text", origin));
            default:
                throw new InvalidDataException(
                    $"Fight schedule {origin} phase '{phaseName}' has trigger kind '{kind}' "
                    + "(expected time|hp-below|ability-cast|actor-spawn|voice-line).");
        }
    }

    /// <summary>
    /// 解析可选的根级 `layout`（站位表，Simulation 侧数据，不进 Contracts）。
    ///
    /// <para>形状：</para>
    /// <code>
    /// "layout": {
    ///   "dummyHost": "red-hot",
    ///   "tracks": [ { "targetId": "deep-blue", "keyframes": [[90000, 0, 0], [100000, 6.8, 0]] } ]
    /// }
    /// </code>
    /// <para>
    /// `keyframes` 每项 `[atMs, x, z]`，时刻严格升序；`targetId` 与 `dummyHost` 必须是 `schedule.targets` 里声明过的 id
    /// （站位表指向一个不存在的目标，等于以为摆了位置其实没人读）。
    /// </para>
    /// </summary>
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

    private static FightWindow ParseWindow(string text, string origin)
    {
        var flags = FightWindow.None;
        foreach (var token in text.Split('+', StringSplitOptions.TrimEntries))
        {
            flags |= token switch
            {
                "untargetable" => FightWindow.Untargetable,
                "invulnerable" => FightWindow.Invulnerable,
                "action-locked" => FightWindow.ActionLocked,
                "player-dead" => FightWindow.PlayerDead,
                _ => throw new InvalidDataException(
                    $"Fight schedule {origin} has window '{text}'; expected tokens untargetable|invulnerable|action-locked|player-dead joined by '+'."),
            };
        }

        if (flags == FightWindow.None)
            throw new InvalidDataException($"Fight schedule {origin} has window '{text}'; a script must declare at least one window flag.");
        return flags;
    }

    private static float RequiredFloat(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
            throw new InvalidDataException($"Fight schedule {origin} needs numeric '{name}'.");
        return (float)value.GetDouble();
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
