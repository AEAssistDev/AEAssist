using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Buffs;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 对一份 v2 缓存目录做一次只读扫描：流式读 `events.jsonl` 得到类型计数、时间范围、诗人事件数、
/// 开打前 `combatantinfo` 的属性和 aura 证据，同时算动作序列身份命中率和三个文件的 SHA256。
/// 不读 `.token.json`，不联网，不写任何文件。
/// </summary>
public static class Top20CacheScan
{
    private const string EventsFileName = "events.jsonl";
    private const string ActorsFileName = "actors.json";
    private const string MetaFileName = "meta.json";

    /// <summary>每个 actor 最多记多少条可选中翻转窗口。超出的只计数：窗口表是证据，不是全量日志。</summary>
    private const int TargetableWindowCap = 64;

    /// <summary>
    /// 物品 guid 的分界：技能表全是五位数以下，爆发药都是 34 万级。
    /// 与 Trainer 侧 `FflogsSequenceImporter.ItemGuidFloor` 同一个数——两边各自持有一份是刻意的，
    /// 因为 Data 只许引用 BCL、不能引用 Trainer；差一就会让药水那一维静默变空。
    /// </summary>
    private const uint ItemGuidFloor = 1_000_000;

    /// <summary>扫描一份缓存目录。坏 JSON / 缺事件行带行号与来源抛出。</summary>
    public static Top20CacheScanResult Scan(string corpus, string directory, FflogsReferenceSequence sequence)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(sequence);

        var metaPath = Path.Combine(directory, MetaFileName);
        var actorsPath = Path.Combine(directory, ActorsFileName);
        var eventsPath = Path.Combine(directory, EventsFileName);
        var meta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
        var actors = FflogsCacheReader.ReadActors(actorsPath, Relative(corpus, actorsPath));

        var types = new Dictionary<string, int>(StringComparer.Ordinal);
        var matched = new HashSet<(long Bucket, uint Ability)>();
        var seenActors = new HashSet<long>();
        var lines = 0;
        var firstTimestamp = long.MaxValue;
        var lastTimestamp = long.MinValue;
        var bardCasts = 0;
        var bardDamage = 0;
        var combatantInfo = false;
        long? combatantTimestamp = null;
        SortedDictionary<string, double>? attributes = null;
        var gearItems = 0;
        var prepullAuras = new List<Top20Aura>();

        // 证据收集器：只在扫描时按时间顺序追加，扫描后再定稿。
        // 几何按 actor 聚成包络而不是攒样本——样本量随战斗长度增长，包络只随 actor 数增长。
        var targetability = new List<Top20TargetableChange>();
        var geometry = new Dictionary<long, GeometryAccumulator>();
        var partyBuffs = new List<Top20BuffChange>();
        var itemUses = new List<Top20ItemUse>();
        var deaths = new List<Top20DeathEvent>();
        var teammates = TeammateActorIds(actors, sequence.BardActorId);

        using (var reader = new StreamReader(eventsPath, Encoding.UTF8))
        {
            var origin = Relative(corpus, eventsPath);
            var lineIndex = 0;
            while (reader.ReadLine() is { } line)
            {
                lineIndex++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(line);
                }
                catch (JsonException exception)
                {
                    throw new InvalidDataException($"{origin} line {lineIndex} is not valid JSON.", exception);
                }

                using (document)
                {
                    var root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException($"{origin} line {lineIndex} must be an object.");

                    var type = FflogsCacheJson.ReadString(root, "type");
                    if (string.IsNullOrEmpty(type))
                        throw new InvalidDataException($"{origin} line {lineIndex} has no type.");
                    var timestamp = FflogsCacheJson.ReadLong(root, "timestamp")
                        ?? throw new InvalidDataException($"{origin} line {lineIndex} has no numeric timestamp.");
                    var sourceId = FflogsCacheJson.ReadLong(root, "sourceID");
                    var targetId = FflogsCacheJson.ReadLong(root, "targetID");

                    lines++;
                    types[type] = types.TryGetValue(type, out var count) ? count + 1 : 1;
                    if (timestamp < firstTimestamp)
                        firstTimestamp = timestamp;
                    if (timestamp > lastTimestamp)
                        lastTimestamp = timestamp;
                    if (sourceId is { } source && source > 0)
                        seenActors.Add(source);
                    if (targetId is { } target && target > 0)
                        seenActors.Add(target);

                    if (string.Equals(type, "cast", StringComparison.Ordinal) && sourceId == sequence.BardActorId)
                    {
                        bardCasts++;
                        var ability = ReadAbilityGuid(root);
                        if (ability is { } guid && sequence.ActionKeys.Count > 0)
                        {
                            var bucket = FflogsCacheJson.FloorDiv100(timestamp - meta.StartTime);
                            if (sequence.ActionKeys.Contains((bucket, guid)))
                                matched.Add((bucket, guid));
                        }

                        // 物品使用：guid 高于技能表上限的都是道具（爆发药）。技能表全是五位数以下，
                        // 所以这条判据不是名单而是分界。Trainer 侧 `FflogsSequenceImporter.ItemGuidFloor`
                        // 是同一个数，但本工程只许引用 BCL，只能各写一份并由语料实测对齐。
                        if (ability is { } itemId && itemId >= ItemGuidFloor)
                            itemUses.Add(new Top20ItemUse(timestamp - meta.StartTime, itemId));
                    }
                    else if (string.Equals(type, "damage", StringComparison.Ordinal)
                        && sourceId == sequence.BardActorId)
                    {
                        bardDamage++;
                    }
                    else if (string.Equals(type, "combatantinfo", StringComparison.Ordinal)
                        && sourceId == sequence.BardActorId
                        && !combatantInfo)
                    {
                        combatantInfo = true;
                        combatantTimestamp = timestamp;
                        attributes = ReadAttributes(root);
                        gearItems = ReadGearCount(root);
                        prepullAuras = ReadAuras(root);
                    }
                    else if (string.Equals(type, "targetabilityupdate", StringComparison.Ordinal)
                        && sourceId is { } targetableActor
                        && FflogsCacheJson.ReadBool(root, "targetable") is { } targetable)
                    {
                        if (targetability.Count < TargetableWindowCap)
                            targetability.Add(new Top20TargetableChange(timestamp - meta.StartTime, targetableActor, targetable));
                    }
                    else if (string.Equals(type, "death", StringComparison.Ordinal))
                    {
                        if (targetId is { } deadActor)
                            deaths.Add(new Top20DeathEvent(timestamp - meta.StartTime, deadActor));
                    }
                    else if (BuffKind(type) is { } buffKind
                        && ReadAbilityGuid(root) is { } buffAbility
                        && sourceId is { } buffSource)
                    {
                        // 只收"队友打在诗人自己身上"的那一路。诗人自己的 buff 是决策输出，
                        // 队友的才是环境输入——两者混进同一张表会重复计数。
                        var buffTarget = targetId ?? 0;
                        if (buffTarget == sequence.BardActorId && teammates.Contains(buffSource))
                        {
                            partyBuffs.Add(new Top20BuffChange(
                                buffKind,
                                timestamp - meta.StartTime,
                                buffSource,
                                buffAbility,
                                buffTarget,
                                FflogsCacheJson.ReadLong(root, "duration")));
                        }
                    }

                    // 目标几何：坐标随 `sourceResources` / `targetResources` 一起来，哪一边带就收哪一边。
                    if (sourceId is { } sourceActor
                        && TryReadResources(root, "sourceResources", out var sourcePoint))
                    {
                        Accumulate(geometry, sourceActor, timestamp - meta.StartTime, sourcePoint);
                    }

                    if (targetId is { } geometryTarget
                        && TryReadResources(root, "targetResources", out var targetPoint))
                    {
                        Accumulate(geometry, geometryTarget, timestamp - meta.StartTime, targetPoint);
                    }
                }
            }
        }

        var hitRate = sequence.ActionKeys.Count == 0 ? 0d : (double)matched.Count / sequence.ActionKeys.Count;
        var bossActors = actors
            .Where(actor => string.Equals(actor.SubType, "Boss", StringComparison.Ordinal) && actor.Id > 0)
            .Select(actor => actor.Id)
            .Distinct()
            .Where(seenActors.Contains)
            .Order()
            .ToArray();

        var files = new List<Top20SourceFile>(3)
        {
            Describe(corpus, metaPath),
            Describe(corpus, actorsPath),
            Describe(corpus, eventsPath),
        };

        return new Top20CacheScanResult(
            Relative(corpus, directory),
            meta,
            actors,
            hitRate,
            lines,
            types
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new Top20TypeCount(pair.Key, pair.Value))
                .ToArray(),
            firstTimestamp == long.MaxValue ? 0 : firstTimestamp,
            lastTimestamp == long.MinValue ? 0 : lastTimestamp,
            seenActors.Count,
            bossActors,
            bardCasts,
            bardDamage,
            combatantInfo,
            combatantTimestamp,
            attributes,
            gearItems,
            prepullAuras,
            new Top20EnvironmentEvidence(
                targetability,
                geometry
                    .OrderBy(pair => pair.Key)
                    .Select(pair => pair.Value.ToAggregate(pair.Key))
                    .ToArray(),
                partyBuffs,
                itemUses,
                deaths),
            files);
    }

    /// <summary>把一个文件的相对路径、字节数与 SHA256 记成清单条目。</summary>
    public static Top20SourceFile Describe(string corpus, string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return new Top20SourceFile(
            Relative(corpus, path),
            stream.Length,
            Convert.ToHexStringLower(hash));
    }

    private static string Relative(string corpus, string path) =>
        Path.GetRelativePath(corpus, path).Replace('\\', '/');

    private static uint? ReadAbilityGuid(JsonElement root)
    {
        if (root.TryGetProperty("ability", out var ability)
            && ability.ValueKind == JsonValueKind.Object)
        {
            return FflogsCacheJson.ReadUInt(ability, "guid");
        }

        return null;
    }

    /// <summary>
    /// 认三种 buff 事件。返回 `null` 表示"这不是 buff 事件"，不是"认不出来"——
    /// 认得的类型只有 `applybuff` / `refreshbuff` / `removebuff` 三种，别的类型根本不该进增益表。
    /// </summary>
    private static string? BuffKind(string type) => type switch
    {
        "applybuff" => "apply",
        "refreshbuff" => "refresh",
        "removebuff" => "remove",
        _ => null,
    };

    /// <summary>
    /// 从 `actors.json` 里挑出队友：玩家职业、且不是诗人自己。
    /// 判定走 <see cref="PartyBuffsClassifier.IsPlayerSubType"/>，不另写一份职业名单。
    /// </summary>
    private static HashSet<long> TeammateActorIds(IReadOnlyList<FflogsCacheActor> actors, int bardActorId)
    {
        var ids = new HashSet<long>();
        foreach (var actor in actors)
        {
            if (actor.Id <= 0 || actor.Id == bardActorId)
                continue;
            if (PartyBuffsClassifier.IsPlayerSubType(actor.SubType))
                ids.Add(actor.Id);
        }

        return ids;
    }

    /// <summary>
    /// 读 `sourceResources` / `targetResources` 里的坐标。字段缺失、类型不对、或者压根没有这个对象，
    /// 都返回 false——这里不抛，因为绝大多数事件没有这两个对象，缺它不是坏数据。
    /// </summary>
    private static bool TryReadResources(JsonElement root, string name, out Top20GeometryPoint point)
    {
        point = default;
        if (!root.TryGetProperty(name, out var resources) || resources.ValueKind != JsonValueKind.Object)
            return false;
        if (FflogsCacheJson.ReadDouble(resources, "x") is not { } x
            || FflogsCacheJson.ReadDouble(resources, "y") is not { } y)
        {
            return false;
        }

        point = new Top20GeometryPoint(x, y, FflogsCacheJson.ReadInt(resources, "facing") ?? 0);
        return true;
    }

    private static void Accumulate(
        Dictionary<long, GeometryAccumulator> geometry,
        long actorId,
        long atMs,
        in Top20GeometryPoint point)
    {
        if (!geometry.TryGetValue(actorId, out var accumulator))
        {
            geometry[actorId] = new GeometryAccumulator(point.X, point.Y, point.X, point.Y, point.Facing, point.Facing, atMs, atMs, 1);
            return;
        }

        geometry[actorId] = accumulator with
        {
            MinX = Math.Min(accumulator.MinX, point.X),
            MaxX = Math.Max(accumulator.MaxX, point.X),
            MinY = Math.Min(accumulator.MinY, point.Y),
            MaxY = Math.Max(accumulator.MaxY, point.Y),
            LastFacing = point.Facing,
            LastAtMs = atMs,
            Samples = accumulator.Samples + 1,
        };
    }

    private static SortedDictionary<string, double> ReadAttributes(JsonElement root)
    {
        var names = new[]
        {
            "level",
            "strength",
            "dexterity",
            "vitality",
            "intelligence",
            "mind",
            "piety",
            "attack",
            "directHit",
            "criticalHit",
            "attackMagicPotency",
            "healMagicPotency",
            "determination",
            "skillSpeed",
            "spellSpeed",
            "tenacity",
            "simulatedCrit",
            "simulatedDirectHit",
        };
        var values = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (FflogsCacheJson.ReadDouble(root, name) is { } value)
                values[name] = value;
        }

        return values;
    }

    private static int ReadGearCount(JsonElement root) =>
        root.TryGetProperty("gear", out var gear) && gear.ValueKind == JsonValueKind.Array
            ? gear.GetArrayLength()
            : 0;

    private static List<Top20Aura> ReadAuras(JsonElement root)
    {
        var auras = new List<Top20Aura>();
        if (!root.TryGetProperty("auras", out var array) || array.ValueKind != JsonValueKind.Array)
            return auras;
        foreach (var aura in array.EnumerateArray())
        {
            if (aura.ValueKind != JsonValueKind.Object)
                continue;
            auras.Add(new Top20Aura(
                FflogsCacheJson.ReadLong(aura, "source") ?? 0,
                FflogsCacheJson.ReadUInt(aura, "ability") ?? 0,
                FflogsCacheJson.ReadString(aura, "name") ?? string.Empty,
                FflogsCacheJson.ReadInt(aura, "stacks") ?? 0));
        }

        return auras;
    }
}

/// <summary>一份缓存扫描的结果：身份命中率、事件摘要、`combatantinfo` 证据、环境证据与文件哈希。</summary>
public sealed record Top20CacheScanResult(
    string Directory,
    FflogsCacheMeta Meta,
    IReadOnlyList<FflogsCacheActor> Actors,
    double IdentityHitRate,
    int Lines,
    IReadOnlyList<Top20TypeCount> Types,
    long FirstTimestampMs,
    long LastTimestampMs,
    int ActorCount,
    IReadOnlyList<long> BossActorIds,
    int BardCastEvents,
    int BardDamageEvents,
    bool CombatantInfoPresent,
    long? CombatantInfoTimestamp,
    IReadOnlyDictionary<string, double>? Attributes,
    int GearItemCount,
    IReadOnlyList<Top20Aura> PrepullAuras,
    Top20EnvironmentEvidence Environment,
    IReadOnlyList<Top20SourceFile> Files);

/// <summary>事件 `*Resources` 对象里的一个位置点：坐标 + 朝向（整数度）。</summary>
internal readonly record struct Top20GeometryPoint(double X, double Y, int Facing);

/// <summary>扫描期累积一个 actor 的位置包络；`Samples` 到头来要能说出包络背后有多少个点。</summary>
internal readonly record struct GeometryAccumulator(
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    int FirstFacing,
    int LastFacing,
    long FirstAtMs,
    long LastAtMs,
    int Samples)
{
    public Top20GeometryAggregate ToAggregate(long actorId) =>
        new(actorId, Samples, MinX, MaxX, MinY, MaxY, FirstFacing, LastFacing, FirstAtMs, LastAtMs);
}
