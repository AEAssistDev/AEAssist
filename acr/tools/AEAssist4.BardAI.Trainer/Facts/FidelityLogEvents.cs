using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 读一条 parse 的 v2 事件缓存，抽出四组日志事实：DoT 施加区间、DoT 跳、诗人自身 buff 区间、
/// 世界未建模的自施 buff。
///
/// 缓存按诗人 actor 命中：同名报告可能有多份缓存（不同诗人 actor 各抓过一份），候选按目录名 ordinal
/// 升序试、`meta.json` 的 `bardActorId` 一致才用；都不一致就报缺缓存，由报告把这条 parse 从
/// DoT/buff 分母里排除（不补 0）。逐行 `JsonDocument` 读：`events.jsonl` 一份近 10 MB，
/// `auras` / `resources` 一个字段都不用。
/// </summary>
public static class FidelityLogEvents
{
    /// <summary>FFLogs v2 的状态 id 口径：`ability.guid` = 1_000_000 + 状态 id。</summary>
    public const uint StatusGuidOffset = FidelityReplayFacts.StatusGuidOffset;

    // 进程内只读缓存：离线搜索与配对评估会在同一批 parse 上反复调用 Load，
    // 键携带规范化路径、actorId、fight 长度与文件大小/修改时间，文件被测试原地覆写时自动失效。
    private static readonly ConcurrentDictionary<LocateCacheKey, CachedLocation> LocateCache = new();
    private static readonly ConcurrentDictionary<LogCacheKey, FidelityLogData> LogCache = new();

    private readonly record struct LocateCacheKey(
        string NormalizedRepositoryRoot,
        string ReportId,
        int FightId,
        int BardActorId);

    private readonly record struct CachedLocation(
        string Directory,
        long StartTime,
        long MetaLength,
        long MetaLastWriteTicks);

    private readonly record struct LogCacheKey(
        string NormalizedEventsPath,
        int BardActorId,
        long FightEndMs,
        long StartTime,
        long EventsLength,
        long EventsLastWriteTicks,
        long ActorsLength,
        long ActorsLastWriteTicks);

    private static (long Length, long LastWriteTicks) StatFile(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1L, 0L);
    }

    /// <summary>读一条 parse 的日志事实；缺缓存/坏行/actor 不符都不抛，返回 `EventsAvailable=false`。</summary>
    public static FidelityLogData Load(string repositoryRoot, FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(repositoryRoot);
        ArgumentNullException.ThrowIfNull(parse);
        var located = Locate(repositoryRoot, parse.ReportId, parse.FightId, parse.BardActorId);
        if (located.Directory is null)
            return FidelityLogData.Unavailable(located.Reason ?? "no v2 event cache");

        var eventsPath = Path.GetFullPath(Path.Combine(located.Directory, "events.jsonl"));
        var actorsPath = Path.Combine(located.Directory, "actors.json");
        var (eventsLength, eventsTicks) = StatFile(eventsPath);
        var (actorsLength, actorsTicks) = StatFile(actorsPath);
        var cacheKey = new LogCacheKey(
            eventsPath,
            parse.BardActorId,
            parse.DurationMs,
            located.StartTime,
            eventsLength,
            eventsTicks,
            actorsLength,
            actorsTicks);

        if (LogCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var loaded = LoadCore(located.Directory, eventsPath, located.StartTime, parse.DurationMs, parse.BardActorId);
        return LogCache.GetOrAdd(cacheKey, loaded);
    }

    private static FidelityLogData LoadCore(
        string directory,
        string eventsPath,
        long startTime,
        long fightEndMs,
        int bard)
    {
        // DoT 施加：按文件顺序收，最后按 (时刻, 文件序) 稳定排序。
        var dotApplies = new List<(long AtMs, uint StatusId, long TargetId)>();
        var dotRemovals = new List<(long AtMs, uint StatusId, long TargetId)>();
        var dotTicks = new List<FidelityLogTick>();
        var tickKeys = new HashSet<(long AtMs, uint StatusId, long TargetId)>();
        var buffEvents = new List<(long AtMs, uint StatusId, string Type, long PacketId)>();
        // 直伤：世界打过的每一条都收，分类在报告层按动作表做；与 DoT 分两本账（DoT 要按 (状态, 目标) 开窗）。
        var damageEvents = new List<FidelityLogDamage>();
        var autoAttacks = new List<long>();
        var unmodelled = new SortedDictionary<uint, (int Applied, int Refreshed)>();
        var deaths = new List<FidelityLogDeath>();
        // grant 的原始观测：只收"世界建模为脚本化 proc 的状态"的 apply/refresh，全部收完再做 packet join
        // ——原因 cast 可能出现在 apply 之后（同毫秒排序先给 buff），边读边 join 永远接不上。
        var rawGrants = new List<(long AtMs, uint StatusId, long PacketId, uint ExtraActionId)>();
        // 诗人自己的 cast 事件（逐条原始身份）：行级对账表用，见 `FidelityLogCast`。
        var casts = new List<FidelityLogCast>();
        var targetabilityUpdates = new List<FidelityTargetabilityUpdate>();
        // grant 的事件身份去重：分页捕获时边界附近可能整行重复，重复行不是"又发了一次 proc"。
        // 键取完整身份（时刻/状态/类型/目标/包号/效果动作）——同刻不同包号是两条真事件。
        var grantKeys = new HashSet<(long AtMs, uint StatusId, bool IsRefresh, long TargetId, long PacketId, uint ExtraActionId)>();
        // packet → (cast 时刻, 动作 id)。第二遍 join 的唯一索引，只收诗人自己投出的 cast。
        var castByPacket = new Dictionary<long, (long AtMs, uint ActionId)>();

        var lineNumber = 0;
        foreach (var line in File.ReadLines(eventsPath))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException exception)
            {
                return FidelityLogData.Unavailable(
                    $"bad event at {Path.GetFileName(eventsPath)}:{lineNumber}: {exception.Message}");
            }

            using (document)
            {
                var item = document.RootElement;
                if (!item.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
                    continue;
                var type = typeElement.GetString();
                if (type == "cast")
                {
                    // 第一遍只建索引：诗人自己投出的 cast 按 `packetID` 记下时刻与动作 id，不按事件顺序 join。
                    if (TryReadInt64(item, "packetID", out var castPacket)
                        && TryReadInt64(item, "sourceID", out var castSource) && castSource == bard
                        && item.TryGetProperty("ability", out var castAbility)
                        && castAbility.TryGetProperty("guid", out var castGuid)
                        && castGuid.ValueKind == JsonValueKind.Number)
                    {
                        var castAtMs = ReadRelativeMs(item, startTime, fightEndMs);
                        castByPacket[castPacket] = (castAtMs, castGuid.GetUInt32());
                        // 行级对账表要的原始身份：包号能指回同一个包里的 apply/damage，行号能指回原文件那一行。
                        TryReadInt64(item, "targetID", out var castTarget);
                        casts.Add(new FidelityLogCast(castGuid.GetUInt32(), castAtMs, castPacket, castTarget, lineNumber));
                    }

                    continue;
                }

                // `targetabilityupdate` 没有 ability 字段且 source == target，必须在能力字段检查与诗人 source
                // 过滤之前处理：按诗人过滤会把另一个 boss 的升空事件整批丢掉。
                if (type == "targetabilityupdate")
                {
                    if (TryReadInt64(item, "targetID", out var targetableActor)
                        && item.TryGetProperty("targetable", out var targetableElement)
                        && targetableElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        targetabilityUpdates.Add(new FidelityTargetabilityUpdate(
                            targetableActor,
                            ReadRelativeMs(item, startTime, fightEndMs),
                            targetableElement.GetBoolean()));
                    }

                    continue;
                }

                if (type is not ("applydebuff" or "refreshdebuff" or "removedebuff" or "damage" or "applybuff"
                    or "refreshbuff" or "removebuff" or "death"))
                    continue;

                // death 记的是目标的死亡，不在诗人的 sourceID 上；按诗人过滤会让 `dotExtraTicks.targetDead`
                // 结构性恒为 0，所以只对死亡事件豁免。
                if (type == "death")
                {
                    if (TryReadInt64(item, "targetID", out var deadTarget))
                    {
                        deaths.Add(new FidelityLogDeath(deadTarget, ReadRelativeMs(item, startTime, fightEndMs)));
                    }

                    continue;
                }

                if (!TryReadInt64(item, "sourceID", out var source) || source != bard)
                    continue;
                if (!item.TryGetProperty("ability", out var ability)
                    || !ability.TryGetProperty("guid", out var guidElement)
                    || guidElement.ValueKind != JsonValueKind.Number)
                    continue;
                var guid = guidElement.GetUInt32();
                var status = guid >= StatusGuidOffset ? guid - StatusGuidOffset : guid;
                var atMs = ReadRelativeMs(item, startTime, fightEndMs);
                var hasTarget = TryReadInt64(item, "targetID", out var targetId);

                switch (type)
                {
                    case "applydebuff":
                    case "refreshdebuff":
                        if (FidelityLogData.IsDot(status))
                            dotApplies.Add((atMs, status, hasTarget ? targetId : 0));
                        break;

                    case "removedebuff":
                        if (FidelityLogData.IsDot(status))
                            dotRemovals.Add((atMs, status, hasTarget ? targetId : 0));
                        break;

                    case "damage":
                    {
                        if (FidelityLogData.IsDot(status))
                        {
                            // 去重键与旧口径一致：时刻 / 状态 / 目标（结构体元组零字符串分配）。
                            var effectiveTarget = hasTarget ? targetId : 0;
                            if (tickKeys.Add((atMs, status, effectiveTarget)))
                                dotTicks.Add(new FidelityLogTick(status, effectiveTarget, atMs));
                            break;
                        }

                        // 直伤不复用上面那条 `status`（已减过 `StatusGuidOffset`）：直伤的 guid 就是动作 id，
                        // 原样留着才对得上世界的 `SourceId`。两者共用 `damage` 类型，靠 guid ≥ 1_000_000 分开。
                        if (FidelityLogData.IsAutoAttack(guid))
                        {
                            autoAttacks.Add(atMs);
                            break;
                        }

                        // 包号一并带上：FFLogs 对 AoE 按目标各记一条 `damage`（同包号、不同 targetID），
                        // 没有包号就分不出"一次发动命中三次"和"打了三次"。
                        var damagePacket = TryReadInt64(item, "packetID", out var damageId) ? damageId : 0L;
                        damageEvents.Add(new FidelityLogDamage(guid, atMs, damagePacket));
                        break;
                    }

                    default:
                    {
                        if (!hasTarget || targetId != bard)
                            break;
                        if (FidelityLogData.IsModelledBuff(status))
                        {
                            // 区间的动作锚点只认包级证据（`packetID` → `cast`），解析推迟到读完整份文件。
                            var packet = TryReadInt64(item, "packetID", out var anchorPacket) ? anchorPacket : 0L;
                            buffEvents.Add((atMs, status, type, packet));

                            // grant 流每条 apply/refresh 各记一条，不并进持续区间：合并后的 on 区间回答不了
                            // "发过几次"——三次发放合成一段区间就是三份证据变成一份。
                            if (type is "applybuff" or "refreshbuff"
                                && ProcScriptStatuses.Contains(status))
                            {
                                // 事件身份去重，见 `grantKeys`；同刻不同包号是两条真事件（结构体元组零字符串分配）。
                                var extraAbilityGuid = ReadExtraAbilityGuid(item);
                                var identity = (atMs, status, type == "refreshbuff", hasTarget ? targetId : 0, packet, extraAbilityGuid);
                                if (grantKeys.Add(identity))
                                {
                                    rawGrants.Add((atMs, status, packet, extraAbilityGuid));
                                }
                            }
                        }
                        else if (type is "applybuff" or "refreshbuff")
                        {
                            var counts = unmodelled.GetValueOrDefault(status);
                            unmodelled[status] = type == "applybuff"
                                ? (counts.Applied + 1, counts.Refreshed)
                                : (counts.Applied, counts.Refreshed + 1);
                        }

                        break;
                    }
                }
            }
        }

        var windows = BuildDotWindows(dotApplies, dotRemovals, fightEndMs);
        dotTicks.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        deaths.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        var grants = BuildProcGrants(rawGrants, castByPacket, out var grantDiagnostics);
        var intervals = BuildBuffIntervals(buffEvents, castByPacket, fightEndMs);
        var unmodelledRows = new List<FidelityUnmodelledBuff>(unmodelled.Count);
        foreach (var (statusId, counts) in unmodelled)
            unmodelledRows.Add(new FidelityUnmodelledBuff(statusId, counts.Applied, counts.Refreshed));

        damageEvents.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        autoAttacks.Sort();

        var (bossActorIds, actorGameIds) = ReadActors(directory);
        return new FidelityLogData(true, null, windows, dotTicks, intervals, unmodelledRows,
            bossActorIds, deaths, damageEvents, autoAttacks, grants, grantDiagnostics)
        {
            Casts = casts,
            TargetabilityUpdates = targetabilityUpdates,
            ActorGameIds = actorGameIds,
        };
    }

    // 单次解析 actors.json，同时产出 Boss actor id 列表与 actor id → gameID（DataId）映射，避免重复读盘与双遍解析。
    private static (IReadOnlyList<long> BossActorIds, IReadOnlyDictionary<long, uint> ActorGameIds) ReadActors(string directory)
    {
        var path = Path.Combine(directory, "actors.json");
        if (!File.Exists(path))
            return ([], EmptyGameIds);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return ([], EmptyGameIds);
            var bossIds = new List<long>();
            var gameIds = new Dictionary<long, uint>();
            foreach (var actor in document.RootElement.EnumerateArray())
            {
                if (!TryReadInt64(actor, "id", out var id))
                    continue;
                if (actor.TryGetProperty("subType", out var subType)
                    && subType.ValueKind == JsonValueKind.String
                    && string.Equals(subType.GetString(), "Boss", StringComparison.Ordinal))
                {
                    bossIds.Add(id);
                }

                if (actor.TryGetProperty("gameID", out var gameId)
                    && gameId.ValueKind == JsonValueKind.Number
                    && gameId.TryGetUInt32(out var value)
                    && value != 0)
                {
                    gameIds[id] = value;
                }
            }

            bossIds.Sort();
            return (bossIds, gameIds);
        }
        catch (JsonException)
        {
            return ([], EmptyGameIds);
        }
    }

    private static readonly IReadOnlyDictionary<long, uint> EmptyGameIds = new Dictionary<long, uint>();

    // 相对时刻：与导入器同一条口径（`timestamp - meta.startTime`），截到 [0, fightEnd]；缺 timestamp 按 0
    // （导入器已把这类行判成坏数据，这里只是不让它把整条 parse 变成不可测）。
    private static long ReadRelativeMs(JsonElement item, long startTime, long fightEndMs)
    {
        if (!TryReadInt64(item, "timestamp", out var timestamp))
            return 0;
        var relative = timestamp - startTime;
        return Math.Clamp(relative, 0, fightEndMs);
    }

    private static bool TryReadInt64(JsonElement item, string name, out long value)
    {
        value = 0;
        return item.TryGetProperty(name, out var element)
               && element.ValueKind == JsonValueKind.Number
               && element.TryGetInt64(out value);
    }

    // 每个施加/刷新在 (状态, 目标) 上开一个窗口，在下面三者里最早的那一刻关闭：① 同状态同目标的下一次
    // 施加/刷新；② 同状态同目标的 `removedebuff`（死亡 / 消失 / 驱散，阶段切换会换 actor）；③ 战斗结束。
    // 只看 ①③ 会把"boss 走了之后"也算进窗口，凭空多出几十跳。
    private static List<FidelityDotWindow> BuildDotWindows(
        List<(long AtMs, uint StatusId, long TargetId)> applies,
        List<(long AtMs, uint StatusId, long TargetId)> removals,
        long fightEndMs)
    {
        var ordered = applies
            .Select((entry, index) => (entry.AtMs, entry.StatusId, entry.TargetId, index))
            .OrderBy(entry => entry.AtMs)
            .ThenBy(entry => entry.index)
            .ToArray();
        var removalOrdered = removals
            .Select((entry, index) => (entry.AtMs, entry.StatusId, entry.TargetId, index))
            .OrderBy(entry => entry.AtMs)
            .ThenBy(entry => entry.index)
            .ToArray();
        var windows = new List<FidelityDotWindow>(ordered.Length);
        for (var index = 0; index < ordered.Length; index++)
        {
            var current = ordered[index];
            var end = fightEndMs;
            for (var next = index + 1; next < ordered.Length; next++)
            {
                if (ordered[next].StatusId != current.StatusId || ordered[next].TargetId != current.TargetId)
                    continue;
                end = Math.Min(ordered[next].AtMs, fightEndMs);
                break;
            }

            for (var removal = 0; removal < removalOrdered.Length; removal++)
            {
                var entry = removalOrdered[removal];
                if (entry.AtMs <= current.AtMs)
                    continue;
                if (entry.StatusId != current.StatusId || entry.TargetId != current.TargetId)
                    continue;
                end = Math.Min(end, entry.AtMs);
                break;
            }

            if (end <= current.AtMs)
                continue;
            windows.Add(new FidelityDotWindow(current.StatusId, current.TargetId, current.AtMs, end));
        }

        return windows;
    }

    // buff 区间：applybuff / refreshbuff 打开或延长，removebuff 或战斗结束关闭；刷新不切段。
    // refresh 也算打开：有些日志里诗人自己的歌 buff 只有 refreshbuff。区间的锚点只认包级证据
    // （`packetID` → `cast` 时刻），不按"同一施加动作、1000 ms 内向前找最近一发"去凑。
    private static List<FidelityBuffInterval> BuildBuffIntervals(
        List<(long AtMs, uint StatusId, string Type, long AnchorMs)> events,
        Dictionary<long, (long AtMs, uint ActionId)> castByPacket,
        long fightEndMs)
    {
        var ordered = events
            .Select((entry, index) => (entry.AtMs, entry.StatusId, entry.Type, entry.AnchorMs, index))
            .OrderBy(entry => entry.AtMs)
            .ThenBy(entry => entry.index)
            .ToArray();
        var open = new Dictionary<uint, (long StartMs, bool Observed, long AnchorMs)>();
        var intervals = new List<FidelityBuffInterval>();
        foreach (var entry in ordered)
        {
            // 包号 → cast 时刻。解析不到就给 null：宁可如实报 `unanchored`，也不拿"最近的一发"顶上。
            long? anchor = entry.AnchorMs != 0 && castByPacket.TryGetValue(entry.AnchorMs, out var cast)
                ? cast.AtMs
                : null;
            switch (entry.Type)
            {
                case "applybuff":
                    if (!open.ContainsKey(entry.StatusId))
                        open[entry.StatusId] = (entry.AtMs, true, anchor ?? 0L);
                    break;

                case "refreshbuff":
                    // 只在"没有开着的区间"时开：这时真正的 apply 没被记录，起点是下界而不是读数。
                    if (!open.ContainsKey(entry.StatusId))
                        open[entry.StatusId] = (entry.AtMs, false, anchor ?? 0L);
                    break;

                case "removebuff":
                    if (open.Remove(entry.StatusId, out var state) && entry.AtMs > state.StartMs)
                    {
                        intervals.Add(new FidelityBuffInterval(entry.StatusId, state.StartMs, entry.AtMs,
                            state.Observed, state.AnchorMs > 0 ? state.AnchorMs : null));
                    }

                    break;
            }
        }

        foreach (var (statusId, state) in open)
        {
            if (fightEndMs > state.StartMs)
                intervals.Add(new FidelityBuffInterval(statusId, state.StartMs, fightEndMs, state.Observed,
                    state.AnchorMs > 0 ? state.AnchorMs : null));
        }

        intervals.Sort(static (left, right) =>
        {
            var byTime = left.StartMs.CompareTo(right.StartMs);
            return byTime != 0 ? byTime : left.StatusId.CompareTo(right.StatusId);
        });
        return intervals;
    }

    // 世界建模为脚本化 proc 的状态（`Proc != None`），从技能表推。grant 流只收这些：别的自身 buff
    // （药、歌）没有"这一次发没发"的概念。
    private static readonly System.Collections.Frozen.FrozenSet<uint> ProcScriptStatuses =
        BuildProcScriptStatuses();

    private static System.Collections.Frozen.FrozenSet<uint> BuildProcScriptStatuses()
    {
        var ids = new HashSet<uint>();
        foreach (var spec in BardActionTable.BardDefaults)
        {
            if (spec.AppliedStatuses is not { } statuses)
                continue;
            for (var index = 0; index < statuses.Count; index++)
            {
                if (statuses[index].Proc != SimulatedProcKind.None)
                    ids.Add(statuses[index].StatusId);
            }
        }

        return System.Collections.Frozen.FrozenSet.ToFrozenSet(ids);
    }

    // 一条 apply/refresh 的 `extraAbility.guid`：这一发是谁打出来的，日志自己给的。没有则 0。
    private static uint ReadExtraAbilityGuid(JsonElement item)
    {
        if (!item.TryGetProperty("extraAbility", out var extra) || extra.ValueKind != JsonValueKind.Object)
            return 0;
        return extra.TryGetProperty("guid", out var guid) && guid.ValueKind == JsonValueKind.Number
            ? guid.GetUInt32()
            : 0;
    }

    // 双遍 packet join：两路互相独立的证据都对上才算 `PacketExact`——
    // ① `extraAbility.guid`（日志直接写出这是哪个动作的效果）；② `packetID` join 到的 `cast`。
    // 两路不一致就是真歧义，必须报出来而不是挑一个；也绝不按"离谁最近"猜一个原因。
    private static List<FidelityProcGrant> BuildProcGrants(
        List<(long AtMs, uint StatusId, long PacketId, uint ExtraActionId)> raw,
        Dictionary<long, (long AtMs, uint ActionId)> castByPacket,
        out FidelityProcGrantDiagnostics diagnostics)
    {
        var grants = new List<FidelityProcGrant>(raw.Count);
        var exact = 0;
        var single = 0;
        var ambiguous = 0;
        var unmatched = 0;

        for (var index = 0; index < raw.Count; index++)
        {
            var entry = raw[index];
            var packetAction = 0u;
            var packetAt = 0L;
            if (entry.PacketId != 0 && castByPacket.TryGetValue(entry.PacketId, out var cast))
            {
                packetAction = cast.ActionId;
                packetAt = cast.AtMs;
            }

            var extraAction = entry.ExtraActionId;

            uint cause;
            FidelityProcAttribution attribution;
            long causeAt;
            if (packetAction != 0 && extraAction != 0)
            {
                if (packetAction == extraAction)
                {
                    cause = extraAction;
                    causeAt = packetAt;
                    attribution = FidelityProcAttribution.PacketExact;
                }
                else
                {
                    // 两路指向不同动作：日志自相矛盾，不得挑一个当成原因。
                    cause = 0;
                    causeAt = 0;
                    attribution = FidelityProcAttribution.Ambiguous;
                }
            }
            else if (packetAction != 0)
            {
                cause = packetAction;
                causeAt = packetAt;
                attribution = FidelityProcAttribution.SingleEvidence;
            }
            else if (extraAction != 0)
            {
                // 只有 `extraAbility` 没有可 join 的 cast：动作可信，时刻只能退回施加时刻（不猜"最近的一发"，
                // 猜会把单路证据包装成精确）。
                cause = extraAction;
                causeAt = entry.AtMs;
                attribution = FidelityProcAttribution.SingleEvidence;
            }
            else
            {
                cause = 0;
                causeAt = 0;
                attribution = FidelityProcAttribution.Unmatched;
            }

            if (attribution is FidelityProcAttribution.Ambiguous or FidelityProcAttribution.Unmatched)
            {
                if (attribution == FidelityProcAttribution.Ambiguous)
                    ambiguous++;
                else
                    unmatched++;
                continue;
            }

            // 原因动作必须真的声明了这个状态，否则这条 grant 世界侧挂不上：降成单路证据而不是静默计入发数，
            // 发数不变但归因可靠性要看得见。
            if (!DeclaresStatus(cause, entry.StatusId))
            {
                single++;
            }
            else if (attribution == FidelityProcAttribution.PacketExact)
            {
                exact++;
            }
            else
            {
                single++;
            }

            grants.Add(new FidelityProcGrant(entry.StatusId, causeAt, cause, attribution));
        }

        grants.Sort(static (left, right) =>
        {
            var byTime = left.CastAtMs.CompareTo(right.CastAtMs);
            return byTime != 0 ? byTime : left.StatusId.CompareTo(right.StatusId);
        });
        diagnostics = new FidelityProcGrantDiagnostics(exact, single, ambiguous, unmatched);
        return grants;
    }

    // 这个动作在技能表里声明了这条状态吗（只在 `AppliedStatuses` 里找，不解释条件）。
    private static bool DeclaresStatus(uint actionId, uint statusId)
    {
        if (!ActionSpecs.TryGetValue(actionId, out var spec) || spec.AppliedStatuses is not { } statuses)
            return false;
        for (var index = 0; index < statuses.Count; index++)
        {
            if (statuses[index].StatusId == statusId)
                return true;
        }

        return false;
    }

    private static readonly IReadOnlyDictionary<uint, SimulatedActionSpec> ActionSpecs = BuildActionSpecs();

    private static IReadOnlyDictionary<uint, SimulatedActionSpec> BuildActionSpecs()
    {
        var map = new Dictionary<uint, SimulatedActionSpec>();
        foreach (var spec in BardActionTable.BardDefaults)
        {
            map[spec.ActionId] = spec;
            if (spec.CanonicalId != 0)
                map.TryAdd(spec.CanonicalId, spec);
        }

        return map;
    }

    // 在 artifacts/fflogs/* 下找这份报告/战斗的缓存，且 meta 里的诗人 actor 必须与参考序列一致。
    // 命中路径缓存时只核对 meta.json 长度/修改时间与 events.jsonl 存在性，避免每次扫目录重读 meta。
    private static Located Locate(string repositoryRoot, string reportId, int fightId, int bardActorId)
    {
        var normalizedRoot = Path.GetFullPath(repositoryRoot);
        var locateKey = new LocateCacheKey(normalizedRoot, reportId, fightId, bardActorId);
        if (LocateCache.TryGetValue(locateKey, out var cached))
        {
            var cachedMeta = Path.Combine(cached.Directory, "meta.json");
            var cachedEvents = Path.Combine(cached.Directory, "events.jsonl");
            var (metaLength, metaTicks) = StatFile(cachedMeta);
            if (metaLength == cached.MetaLength && metaTicks == cached.MetaLastWriteTicks && File.Exists(cachedEvents))
                return new Located(cached.Directory, cached.StartTime, null);
            LocateCache.TryRemove(locateKey, out _);
        }

        var fflogsRoot = Path.Combine(normalizedRoot, "artifacts", "fflogs");
        if (!Directory.Exists(fflogsRoot))
            return new Located(null, 0, "artifacts/fflogs does not exist");

        var candidates = Directory.GetDirectories(fflogsRoot);
        Array.Sort(candidates, StringComparer.Ordinal);
        var sawDirectory = false;
        var sawActorMismatch = 0;
        foreach (var candidate in candidates)
        {
            var directory = Path.Combine(candidate, reportId, "f" + fightId.ToString(CultureInfo.InvariantCulture));
            var metaPath = Path.Combine(directory, "meta.json");
            var eventsPath = Path.Combine(directory, "events.jsonl");
            if (!File.Exists(metaPath) || !File.Exists(eventsPath))
                continue;
            sawDirectory = true;
            var meta = ReadMeta(metaPath);
            if (meta is null)
                continue;
            if (meta.Value.BardActorId != bardActorId)
            {
                sawActorMismatch++;
                continue;
            }

            var (metaLength, metaTicks) = StatFile(metaPath);
            LocateCache[locateKey] = new CachedLocation(directory, meta.Value.StartTime, metaLength, metaTicks);
            return new Located(directory, meta.Value.StartTime, null);
        }

        if (!sawDirectory)
            return new Located(null, 0, $"no v2 event cache for {reportId}/f{fightId}");
        if (sawActorMismatch > 0)
            return new Located(null, 0, $"event cache belongs to another bard actor (wanted {bardActorId})");
        return new Located(null, 0, "event cache has no readable meta.json");
    }

    private static (long StartTime, int BardActorId)? ReadMeta(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (!root.TryGetProperty("startTime", out var start) || start.ValueKind != JsonValueKind.Number)
                return null;
            if (!root.TryGetProperty("bardActorId", out var bard) || bard.ValueKind != JsonValueKind.Number)
                return null;
            return (start.GetInt64(), bard.GetInt32());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private readonly record struct Located(string? Directory, long StartTime, string? Reason);
}
