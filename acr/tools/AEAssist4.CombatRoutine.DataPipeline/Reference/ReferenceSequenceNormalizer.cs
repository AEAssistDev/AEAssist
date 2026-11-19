using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// 一份 v2 缓存 → 一行 `reference-sequences.jsonl`。这是 `data ingest` 的正文：
/// 只读磁盘、零网络，把 `<report>/f<fight>/{meta,actors,events}` 归一成参考序列。
///
/// <para>
/// 它替代的是手写下载通道里的那一半：`fflogs-v2-import`（Trainer）既下载又归一，
/// 那一步既下载又归一，"已有缓存重新归一"因此要经过带下载器的程序集。本工具只做归一，
/// 判据（kind / target / boss 众数）与 Trainer 侧逐条同源：kind 来自 facts.json（技能表的导出产物），
/// target 的五档规则与 `FflogsSequenceImporter.ClassifyTarget` 一致。
/// </para>
/// <para>
/// 不含：停手窗口（`downtimeWindows` 写空数组，与 v2 通道同口径）、aDPS/rDPS/名次/版本
/// （缓存里没有这些事实，写占位而不是猜）。自动攻击（guid 8）剔除——缓存的 cast 流混着它，
/// 参考序列行里没有这一项，保留会让 GCD 计数与参考侧 KPI 全部失真。
/// </para>
/// </summary>
public static class ReferenceSequenceNormalizer
{
    /// <summary>自动攻击的 guid（缓存 cast 流里混着它；参考序列行里没有这一项）。</summary>
    public const uint AutoAttack = 8;

    /// <summary>
    /// 读一份缓存目录并归一。目录里缺 `meta.json` / `actors.json` / `events.jsonl` 直接抛。
    ///
    /// <para>
    /// <paramref name="actorOverride"/> 非空时覆盖 `meta.json` 的 `bardActorId`。
    /// 这一条不是可选项而是必需：缓存里的 `bardActorId` 是下载那一刻挑的那个诗人，
    /// 而参考集里的身份是榜上那一份；同一场被不同 actor 抓过之后两份就会对不上
    /// （实测 `7wbB8qYNGMHTkWjx f30` 的 meta 写 9，参考集写 241，而 241 才是这份 parse 的诗人）。
    /// 覆盖时只换 actor id，其余事实仍从 meta 读。
    /// </para>
    /// </summary>
    public static ReferenceSequenceRow Normalize(string directory, FactsActionTable table, int? actorOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(table);

        var metaPath = Path.Combine(directory, "meta.json");
        var actorsPath = Path.Combine(directory, "actors.json");
        var eventsPath = Path.Combine(directory, "events.jsonl");
        foreach (var required in new[] { metaPath, actorsPath, eventsPath })
        {
            if (!File.Exists(required))
                throw new InvalidDataException($"v2 cache is incomplete, missing {Path.GetFileName(required)}: {directory}");
        }

        var stored = FflogsCacheReader.ReadMeta(metaPath, metaPath);
        var meta = actorOverride is { } actor && actor != stored.BardActorId
            ? stored with { BardActorId = actor }
            : stored;
        var actors = FflogsCacheReader.ReadActors(actorsPath, actorsPath);
        if (meta.BardActorId <= 0)
        {
            throw new InvalidDataException(
                $"{Relative(directory, metaPath)} has no bardActorId; the cache must record which actor is the bard.");
        }

        var casts = ReadCasts(eventsPath, meta);
        if (casts.Count == 0)
        {
            throw new InvalidDataException(
                $"{Relative(directory, eventsPath)} has no cast events for actor {meta.BardActorId.ToString(CultureInfo.InvariantCulture)}"
                + CandidateBards(eventsPath, actors, meta.BardActorId)
                + "; pass --actor=<id> if the cache was fetched for a different bard.");
        }

        var bossActorId = ComputeBossActorId(casts, meta.BardActorId);
        var bossActors = BossActors(actors);

        var player = string.Empty;
        foreach (var entry in actors)
        {
            if (entry.Id == meta.BardActorId)
                player = entry.Name;
        }

        var actions = new List<ReferenceSequenceRow.ReferenceSequenceAction>(casts.Count);
        foreach (var cast in casts)
        {
            var (kind, mapped) = table.Classify(cast.Id);
            actions.Add(new ReferenceSequenceRow.ReferenceSequenceAction
            {
                T = cast.T,
                Id = cast.Id,
                Name = cast.Name,
                Kind = kind,
                Mapped = mapped,
                Target = ClassifyTarget(cast.Target, meta.BardActorId, bossActorId, bossActors),
                ActorTarget = cast.Target ?? 0,
            });
        }

        return new ReferenceSequenceRow
        {
            // 离线归一不知道榜名次：0 = "不是从榜上按名次取的"（与 v2 通道同口径）。
            Rank = 0,
            Player = player,
            Server = string.Empty,
            Patch = 0,
            ReportId = meta.ReportCode,
            FightId = meta.FightId,
            BardActorId = meta.BardActorId,
            BossActorId = bossActorId,
            ADps = 0,
            RDps = 0,
            DurationMs = meta.DurationMs,
            Kill = meta.Kill,
            Actions = actions,
            DowntimeWindows = [],
            Deaths = ReadDeaths(eventsPath, meta),
        };
    }

    /// <summary>
    /// target actor id → 分类。与 `FflogsSequenceImporter.ClassifyTarget` 逐条同源：
    /// `none` / `self` / `boss`（众数）/ `boss2`（actors.json 里另一个 Boss）/ `party`。
    /// </summary>
    public static string ClassifyTarget(long? target, int bardActorId, int bossActorId, IReadOnlySet<long>? bossActors = null)
    {
        if (target is null or 0)
            return "none";
        if (target == bardActorId)
            return "self";
        if (bossActorId != 0 && target == bossActorId)
            return "boss";
        if (bossActors is not null && bossActors.Contains(target.Value))
            return "boss2";
        return "party";
    }

    /// <summary>boss actor id = 非自施 target 的众数；并列取 id 小的（确定性）。</summary>
    public static int ComputeBossActorId(IReadOnlyList<CastRow> casts, int bardActorId)
    {
        ArgumentNullException.ThrowIfNull(casts);

        var counts = new SortedDictionary<long, int>();
        foreach (var cast in casts)
        {
            if (cast.Target is null or 0 || cast.Target == bardActorId)
                continue;
            counts.TryGetValue(cast.Target.Value, out var count);
            counts[cast.Target.Value] = count + 1;
        }

        var best = 0L;
        var bestCount = 0;
        foreach (var (actorId, count) in counts)
        {
            // SortedDictionary 升序 + 严格大于：并列时天然取 id 小的。
            if (count > bestCount)
            {
                best = actorId;
                bestCount = count;
            }
        }

        return (int)best;
    }

    /// <summary>一次施法（相对毫秒、guid、显示名、原始 target id）。</summary>
    public readonly record struct CastRow(long T, uint Id, string Name, long? Target);

    /// <summary>
    /// 读 `<paramref name="eventsPath"/>` 里属于诗人的 cast。自动攻击与 guid ≤ 0 的行剔除；
    /// 结果按 `t` 稳定排序（同刻保留文件顺序）。
    /// </summary>
    public static List<CastRow> ReadCasts(string eventsPath, FflogsCacheMeta meta)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventsPath);
        ArgumentNullException.ThrowIfNull(meta);

        var casts = new List<CastRow>();
        var index = 0;
        foreach (var line in File.ReadLines(eventsPath))
        {
            index++;
            if (line.Length == 0 || line.IndexOf("cast", StringComparison.Ordinal) < 0)
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!string.Equals(FflogsCacheJson.ReadString(root, "type"), "cast", StringComparison.Ordinal))
                    continue;
                if (FflogsCacheJson.ReadLong(root, "sourceID") != meta.BardActorId)
                    continue;

                var timestamp = FflogsCacheJson.ReadLong(root, "timestamp");
                if (timestamp is null)
                    throw new InvalidDataException($"{eventsPath} line {index} has no numeric timestamp.");

                uint guid = 0;
                if (root.TryGetProperty("ability", out var ability)
                    && ability.ValueKind == JsonValueKind.Object)
                {
                    guid = FflogsCacheJson.ReadUInt(ability, "guid") ?? 0;
                }

                if (guid == 0 || guid == AutoAttack)
                    continue;

                var name = root.TryGetProperty("ability", out var named) && named.ValueKind == JsonValueKind.Object
                    ? FflogsCacheJson.ReadString(named, "name") ?? string.Empty
                    : string.Empty;

                casts.Add(new CastRow(timestamp.Value - meta.StartTime, guid, name, FflogsCacheJson.ReadLong(root, "targetID")));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{eventsPath} line {index} is not valid JSON.", exception);
            }
        }

        // List.Sort 不稳定，但同一份文件的行顺序是确定的，而这里只按时刻排序、同刻在
        // 真实日志里不存在（一个 GCD 里只落一次 cast）——用 OrderBy 保证"同刻保留原序"。
        return [.. casts.OrderBy(static cast => cast.T).ThenBy(static cast => cast.Id)];
    }

    /// <summary>`actors.json` 里 `subType == "Boss"` 的 id 集；空集 = 看过了没有 Boss，null = 没有 actor 表这项事实。</summary>
    public static IReadOnlySet<long>? BossActors(IReadOnlyList<FflogsCacheActor> actors)
    {
        ArgumentNullException.ThrowIfNull(actors);

        var ids = new HashSet<long>();
        foreach (var actor in actors)
        {
            if (string.Equals(actor.SubType, "Boss", StringComparison.Ordinal))
                ids.Add(actor.Id);
        }

        return ids;
    }

    /// <summary>诗人自己的死亡时刻（`targetID` 或 `sourceID` 命中诗人 actor）。</summary>
    public static List<ReferenceSequenceRow.ReferenceSequenceDeath> ReadDeaths(string eventsPath, FflogsCacheMeta meta)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventsPath);
        ArgumentNullException.ThrowIfNull(meta);

        var deaths = new List<ReferenceSequenceRow.ReferenceSequenceDeath>();
        var index = 0;
        foreach (var line in File.ReadLines(eventsPath))
        {
            index++;
            if (line.Length == 0 || line.IndexOf("death", StringComparison.Ordinal) < 0)
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!string.Equals(FflogsCacheJson.ReadString(root, "type"), "death", StringComparison.Ordinal))
                    continue;
                var target = FflogsCacheJson.ReadLong(root, "targetID");
                var source = FflogsCacheJson.ReadLong(root, "sourceID");
                if (target != meta.BardActorId && source != meta.BardActorId)
                    continue;
                var timestamp = FflogsCacheJson.ReadLong(root, "timestamp");
                if (timestamp is null)
                    continue;
                deaths.Add(new ReferenceSequenceRow.ReferenceSequenceDeath { T = timestamp.Value - meta.StartTime });
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{eventsPath} line {index} is not valid JSON.", exception);
            }
        }

        return deaths;
    }

    private static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>
    /// 报错时列出这份缓存里实际有 cast 的诗人，让"该传哪个 --actor"能直接照着填。
    /// 只读一次 events.jsonl 的 cast sourceID，不建整份数据集。
    /// </summary>
    private static string CandidateBards(string eventsPath, IReadOnlyList<FflogsCacheActor> actors, int requested)
    {
        var counts = new Dictionary<long, int>();
        foreach (var line in File.ReadLines(eventsPath))
        {
            if (line.Length == 0 || line.IndexOf("cast", StringComparison.Ordinal) < 0)
                continue;
            if (!line.Contains("\"type\":\"cast\"", StringComparison.Ordinal))
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                var source = FflogsCacheJson.ReadLong(document.RootElement, "sourceID");
                if (source is { } id)
                {
                    counts.TryGetValue(id, out var count);
                    counts[id] = count + 1;
                }
            }
            catch (JsonException)
            {
                // 候选清单是诊断信息：坏行不影响主判定，跳过即可（主读取路径会带行号报错）。
            }
        }

        var bards = new List<string>();
        foreach (var actor in actors)
        {
            if (!string.Equals(actor.SubType, "Bard", StringComparison.Ordinal))
                continue;
            if (!counts.TryGetValue(actor.Id, out var count))
                continue;
            bards.Add($"{actor.Id.ToString(CultureInfo.InvariantCulture)}({actor.Name}, {count.ToString(CultureInfo.InvariantCulture)} casts)");
        }

        if (bards.Count == 0)
            return string.Empty;

        return $"; bard actors with casts in this cache: {string.Join(", ", bards)}"
            + $" (requested {requested.ToString(CultureInfo.InvariantCulture)})";
    }
}
