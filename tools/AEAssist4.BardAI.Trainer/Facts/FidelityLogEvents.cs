using System.Globalization;
using System.Text.Json;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 读一条 parse 的 v2 事件缓存，抽出 B6 要用的四组日志事实：DoT 施加区间、DoT 跳、诗人自身 buff
/// 区间、世界未建模的自施 buff。
///
/// 缓存目录**按诗人 actor 命中**：`artifacts/fflogs/*` 下同名报告可能有几份缓存（不同诗人 actor 各抓过一份），
/// 只按报告 code 取第一份会把别人的事件当成这名诗人的。所以候选按目录名 ordinal 升序试，
/// `meta.json` 的 `bardActorId` 与参考序列一致才用；都不一致就报"没有这份 actor 的缓存"，
/// 由报告把这条 parse 从 DoT/buff 分母里排除（不补 0）。
///
/// 逐行 `JsonDocument` 读，不反序列化整条事件：`events.jsonl` 一份近 10 MB，其中 `auras` /
/// `resources` 这些字段 B6 一个都不用。
/// </summary>
public static class FidelityLogEvents
{
    /// <summary>FFLogs v2 的状态 id 口径：`ability.guid` = 1_000_000 + 状态 id。</summary>
    public const uint StatusGuidOffset = 1_000_000;

    /// <summary>读一条 parse 的日志事实；缺缓存/坏行/actor 不符都不抛，返回 `EventsAvailable=false`。</summary>
    public static FidelityLogData Load(string repositoryRoot, FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(repositoryRoot);
        ArgumentNullException.ThrowIfNull(parse);
        var located = Locate(repositoryRoot, parse.ReportId, parse.FightId, parse.BardActorId);
        if (located.Directory is null)
            return FidelityLogData.Unavailable(located.Reason ?? "no v2 event cache");

        var eventsPath = Path.Combine(located.Directory, "events.jsonl");
        var fightEndMs = parse.DurationMs;
        var bard = parse.BardActorId;

        // DoT 施加：按文件顺序收，最后按 (时刻, 文件序) 稳定排序。
        var dotApplies = new List<(long AtMs, uint StatusId, long TargetId)>();
        var dotRemovals = new List<(long AtMs, uint StatusId, long TargetId)>();
        var dotTicks = new List<FidelityLogTick>();
        var tickKeys = new HashSet<string>(StringComparer.Ordinal);
        var buffEvents = new List<(long AtMs, uint StatusId, string Type)>();
        // 直伤：**不分「关键 / 非关键」**，世界打过的每一条都收进来，分类在报告层按动作表做。
        // 与 DoT 分开两本账，是因为 DoT 那本要按 (状态, 目标) 开会话窗口，直伤不需要。
        var damageEvents = new List<FidelityLogDamage>();
        var autoAttacks = new List<long>();
        var unmodelled = new SortedDictionary<uint, (int Applied, int Refreshed)>();
        var deaths = new List<FidelityLogDeath>();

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
                if (type is not ("applydebuff" or "refreshdebuff" or "removedebuff" or "damage" or "applybuff"
                    or "refreshbuff" or "removebuff" or "death"))
                    continue;

                // death 记的是**目标**的死亡，不在诗人的 sourceID 上；把它一并按诗人过滤会让
                // `dotExtraTicks.targetDead` 结构性恒为 0。只对死亡事件豁免 source 过滤（日志侧诊断）。
                if (type == "death")
                {
                    if (TryReadInt64(item, "targetID", out var deadTarget))
                    {
                        deaths.Add(new FidelityLogDeath(deadTarget, ReadRelativeMs(item, located.StartTime, fightEndMs)));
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
                var atMs = ReadRelativeMs(item, located.StartTime, fightEndMs);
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
                            // 去重键与旧口径一致：时刻 / 状态 / 目标。
                            var key = string.Create(
                                CultureInfo.InvariantCulture, $"{atMs}:{status}:{(hasTarget ? targetId : 0)}");
                            if (tickKeys.Add(key))
                                dotTicks.Add(new FidelityLogTick(status, hasTarget ? targetId : 0, atMs));
                            break;
                        }

                        // 直伤：**不复用上面那条 `status`**（走了 `>= StatusGuidOffset` 的减法）。
                        // DoT 与直伤在日志里共用 `damage` 类型，靠 guid 是否 >= 1_000_000 分两类；
                        // 直伤的 guid 就是动作 id，原样留着才对得上世界的 `SourceId`。
                        if (FidelityLogData.IsAutoAttack(guid))
                        {
                            autoAttacks.Add(atMs);
                            break;
                        }

                        damageEvents.Add(new FidelityLogDamage(guid, atMs));
                        break;
                    }

                    default:
                    {
                        if (!hasTarget || targetId != bard)
                            break;
                        if (FidelityLogData.IsModelledBuff(status))
                        {
                            buffEvents.Add((atMs, status, type));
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
        var intervals = BuildBuffIntervals(buffEvents, parse.Actions, fightEndMs, out var procAnchors);
        var unmodelledRows = new List<FidelityUnmodelledBuff>(unmodelled.Count);
        foreach (var (statusId, counts) in unmodelled)
            unmodelledRows.Add(new FidelityUnmodelledBuff(statusId, counts.Applied, counts.Refreshed));

        damageEvents.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        autoAttacks.Sort();

        return new FidelityLogData(true, null, windows, dotTicks, intervals, unmodelledRows,
            ReadBossActors(located.Directory), deaths, damageEvents, autoAttacks, procAnchors);
    }

    // 相对时刻：与导入器同一条口径（`timestamp - meta.startTime`）。缺 timestamp 的行按 0 处理
    // （导入器早已把这类行判成坏数据；这里只是不让它把整条 parse 变成不可测）。
    private static long ReadRelativeMs(JsonElement item, long startTime, long fightEndMs)
    {
        if (!TryReadInt64(item, "timestamp", out var timestamp))
            return 0;
        var relative = timestamp - startTime;
        // 事件可能落在 fight 窗口之外（多抓了一小段）：截到 [0, fightEnd]，窗口与区间都按同一段算。
        return Math.Clamp(relative, 0, fightEndMs);
    }

    private static bool TryReadInt64(JsonElement item, string name, out long value)
    {
        value = 0;
        return item.TryGetProperty(name, out var element)
               && element.ValueKind == JsonValueKind.Number
               && element.TryGetInt64(out value);
    }

    // 每个施加/刷新事件在 (状态, 目标) 上开一个窗口，窗口在下面三者里最早的那一刻关闭：
    //   ① 同一状态、同一目标的下一次施加/刷新；② 同一状态、同一目标的 `removedebuff`
    //   （目标死亡 / 消失 / 驱散——阶段切换时 Boss 会换一个 actor，旧 actor 的 DoT 到此为止）；
    //   ③ 战斗结束。
    // 只看 ①③ 会把"Boss 走了之后"的时间也算进窗口：世界那侧的 DoT 还在主目标上跳，
    // 于是凭空多出几十跳（m2s 的 coverage-excess 主要就是这条）。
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

    // buff 区间：applybuff / refreshbuff 打开或延长，removebuff 或战斗结束关闭。
    // **refresh 也算打开**：有些日志里诗人自己的歌 buff 只有 refreshbuff（首次 apply 在战斗开始前，
    // 或那次自施没被记录），只认 applybuff 会把整段 on 区间漏掉。
    // 合并后每个状态在每个 on 段里只有**一条**区间——刷新不切段。
    // 同时给每个 applybuff 区间算**动作锚点**：在同一施加动作、1000 ms 内向前找最近的一发 cast。
    // 日志的 applybuff 比 cast 晚约一个动画锁（实测 141 的 p50 = −624 ms），门必须按 cast 比。
    private static List<FidelityBuffInterval> BuildBuffIntervals(
        List<(long AtMs, uint StatusId, string Type)> events,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> casts,
        long fightEndMs,
        out List<FidelityProcAnchor> procAnchors)
    {
        procAnchors = [];
        var ordered = events
            .Select((entry, index) => (entry.AtMs, entry.StatusId, entry.Type, index))
            .OrderBy(entry => entry.AtMs)
            .ThenBy(entry => entry.index)
            .ToArray();
        var open = new Dictionary<uint, (long StartMs, bool Observed, long? AnchorMs)>();
        var intervals = new List<FidelityBuffInterval>();
        foreach (var entry in ordered)
        {
            switch (entry.Type)
            {
                case "applybuff":
                    if (!open.ContainsKey(entry.StatusId))
                    {
                        var anchor = FindAnchor(entry.StatusId, entry.AtMs, casts);
                        open[entry.StatusId] = (entry.AtMs, true, anchor);
                        // 逐发接缝要的是"哪个动作的哪一发"：锚点只在这一条链上算过，别处再算一次
                        // 就会和 <see cref="FidelityBuffInterval.AnchoredStartMs"/> 悄悄分叉。
                        if (anchor is { } anchoredAt)
                            procAnchors.Add(new FidelityProcAnchor(entry.StatusId, anchoredAt));
                    }

                    break;

                case "refreshbuff":
                    // 只在"没有开着的区间"时开：这时真正的 apply 没被记录，起点是下界而不是读数。
                    if (!open.ContainsKey(entry.StatusId))
                        open[entry.StatusId] = (entry.AtMs, false, null);
                    break;

                case "removebuff":
                    if (open.Remove(entry.StatusId, out var state) && entry.AtMs > state.StartMs)
                    {
                        intervals.Add(new FidelityBuffInterval(entry.StatusId, state.StartMs, entry.AtMs,
                            state.Observed, state.AnchorMs));
                    }

                    break;
            }
        }

        foreach (var (statusId, state) in open)
        {
            if (fightEndMs > state.StartMs)
            {
                intervals.Add(new FidelityBuffInterval(statusId, state.StartMs, fightEndMs, state.Observed,
                    state.AnchorMs));
            }
        }

        intervals.Sort(static (left, right) =>
        {
            var byTime = left.StartMs.CompareTo(right.StartMs);
            return byTime != 0 ? byTime : left.StatusId.CompareTo(right.StatusId);
        });
        return intervals;
    }

    // 施加某状态的动作 id（从技能表的 AppliedStatuses 推，不在这里抄一份 id 表）。
    private static readonly IReadOnlyDictionary<uint, IReadOnlyList<uint>> BuffApplierActions = BuildBuffAppliers();

    private static IReadOnlyDictionary<uint, IReadOnlyList<uint>> BuildBuffAppliers()
    {
        var map = new Dictionary<uint, SortedSet<uint>>();
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
        {
            if (spec.AppliedStatuses is not { } statuses)
                continue;
            for (var index = 0; index < statuses.Count; index++)
            {
                var status = statuses[index];
                if (status.Side != SimulatedStatusSide.Self)
                    continue;
                if (!map.TryGetValue(status.StatusId, out var ids))
                {
                    ids = [];
                    map[status.StatusId] = ids;
                }

                ids.Add(spec.ActionId);
                if (spec.CanonicalId != 0)
                    ids.Add(spec.CanonicalId);
            }
        }

        var result = new Dictionary<uint, IReadOnlyList<uint>>(map.Count);
        foreach (var (statusId, ids) in map)
            result[statusId] = [.. ids];
        return result;
    }

    // 同一个施加动作、1000 ms 内向前找最近的一发 cast；找不到返回 null（区间标 unanchored）。
    private static long? FindAnchor(
        uint statusId,
        long applyMs,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> casts)
    {
        if (!BuffApplierActions.TryGetValue(statusId, out var actionIds))
            return null;
        var best = -1L;
        for (var index = 0; index < casts.Count; index++)
        {
            var cast = casts[index];
            if (cast.T > applyMs || applyMs - cast.T > 1_000 || cast.T <= best)
                continue;
            if (cast.Id is <= 0 or > uint.MaxValue)
                continue;
            if (!actionIds.Contains((uint)cast.Id))
                continue;
            best = cast.T;
        }

        return best < 0 ? null : best;
    }

    // actors.json 里 subType = Boss 的 actor：m1s/m2s 的"第二个 Boss actor"（阶段切换）与 add 要分开报。
    private static IReadOnlyList<long> ReadBossActors(string directory)
    {
        var path = Path.Combine(directory, "actors.json");
        if (!File.Exists(path))
            return [];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return [];
            var ids = new List<long>();
            foreach (var actor in document.RootElement.EnumerateArray())
            {
                if (!TryReadInt64(actor, "id", out var id))
                    continue;
                if (!actor.TryGetProperty("subType", out var subType) || subType.ValueKind != JsonValueKind.String)
                    continue;
                if (!string.Equals(subType.GetString(), "Boss", StringComparison.Ordinal))
                    continue;
                ids.Add(id);
            }

            ids.Sort();
            return ids;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // 在 artifacts/fflogs/* 下找这份报告/战斗的缓存，且 meta 里的诗人 actor 必须与参考序列一致。
    private static Located Locate(string repositoryRoot, string reportId, int fightId, int bardActorId)
    {
        var fflogsRoot = Path.Combine(repositoryRoot, "artifacts", "fflogs");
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

