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
    public const uint StatusGuidOffset = FidelityReplayFacts.StatusGuidOffset;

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
        var buffEvents = new List<(long AtMs, uint StatusId, string Type, long PacketId)>();
        // 直伤：**不分「关键 / 非关键」**，世界打过的每一条都收进来，分类在报告层按动作表做。
        // 与 DoT 分开两本账，是因为 DoT 那本要按 (状态, 目标) 开会话窗口，直伤不需要。
        var damageEvents = new List<FidelityLogDamage>();
        var autoAttacks = new List<long>();
        var unmodelled = new SortedDictionary<uint, (int Applied, int Refreshed)>();
        var deaths = new List<FidelityLogDeath>();
        // grant 流的**原始观测**：只收"这个世界建模为脚本化 proc 的状态"的每次 apply/refresh。
        // 先全部收下来，循环结束后再做 packet join——关联必须与事件到达顺序无关，边读边 join
        // 会让"原因 cast 出现在 apply 之后"（实测 379 条鹰眼、80 条 BlastReady 就是同毫秒先出现）
        // 永远 join 不上。
        var rawGrants = new List<(long AtMs, uint StatusId, long PacketId, uint ExtraActionId)>();
        // 诗人自己的 cast 事件（逐条原始身份）：行级对账表用，见 `FidelityLogCast`。
        var casts = new List<FidelityLogCast>();
        var targetabilityUpdates = new List<FidelityTargetabilityUpdate>();
        // grant 的**事件身份**去重。§5.2 ① 要求"稳定去重"：同一份 `events.jsonl` 被分页
        // 抓取时，边界附近的事件可能整行重复出现两次。重复行不是"又发了一次 proc"——
        // 不去重会让 `matched` 凭空多出一条，而读数上看起来只是"覆盖率变高了"。
        // 键取事件的完整身份（时刻 / 状态 / 类型 / 目标 / 包号 / 效果动作），**不能只取时刻+状态**：
        // 同一毫秒内两条真正不同的 apply（不同包号）是合法事件，压掉就把真的吞了。
        var grantKeys = new HashSet<string>(StringComparer.Ordinal);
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
                    // 第一遍只建索引：诗人自己投出的 `cast` 按 `packetID` 记下时刻与动作 id。
                    // 不按事件顺序 join——原因事件可能在 apply 之后到达（同毫秒排序先给 buff，
                    // 实测 379 条鹰眼、80 条 BlastReady 就是这样）。
                    if (TryReadInt64(item, "packetID", out var castPacket)
                        && TryReadInt64(item, "sourceID", out var castSource) && castSource == bard
                        && item.TryGetProperty("ability", out var castAbility)
                        && castAbility.TryGetProperty("guid", out var castGuid)
                        && castGuid.ValueKind == JsonValueKind.Number)
                    {
                        var castAtMs = ReadRelativeMs(item, located.StartTime, fightEndMs);
                        castByPacket[castPacket] = (castAtMs, castGuid.GetUInt32());
                        // 行级对账表要的原始身份：包号能指回同一个包里的 apply/damage 事件，
                        // 行号能指回原始文件里的那一行。两者都不是参考序列能推出来的东西。
                        TryReadInt64(item, "targetID", out var castTarget);
                        casts.Add(new FidelityLogCast(castGuid.GetUInt32(), castAtMs, castPacket, castTarget, lineNumber));
                    }

                    continue;
                }

                // `targetabilityupdate` 没有 ability 字段，而且 source == target（actor 自报的可选中变化），
                // 所以必须在能力字段检查与诗人 source 过滤**之前**处理：按诗人过滤会把另一个 boss 的
                // 升空事件整批丢掉，而"另一个 boss 此刻还能不能打"正是这条事件要回答的问题。
                if (type == "targetabilityupdate")
                {
                    if (TryReadInt64(item, "targetID", out var targetableActor)
                        && item.TryGetProperty("targetable", out var targetableElement)
                        && targetableElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        targetabilityUpdates.Add(new FidelityTargetabilityUpdate(
                            targetableActor,
                            ReadRelativeMs(item, located.StartTime, fightEndMs),
                            targetableElement.GetBoolean()));
                    }

                    continue;
                }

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

                        // 包号一并带上：FFLogs 对 AoE 按目标各记一条 `damage`（同包号、不同 targetID），
                        // 而世界一次结算只出一条。没有包号就分不出"一次发动命中三次"和"打了三次"，
                        // `critical-mapping` 的分母会系统性偏大（§57）。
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
                            // 区间的动作锚点：**只认包级证据**（`packetID` 直接指向产生这一发的
                            // `cast` 事件）。包号在这里只**记下**，解析推迟到整个文件读完——
                            // 原因 `cast` 可能出现在 `applybuff` 之后（同毫秒排序先给 buff，
                            // 实测 379 条鹰眼、80 条 BlastReady 就是这样），边读边查会漏掉它们。
                            var packet = TryReadInt64(item, "packetID", out var anchorPacket) ? anchorPacket : 0L;
                            buffEvents.Add((atMs, status, type, packet));

                            // grant 流：**每条 apply/refresh 各记一条**，不并进持续区间。
                            // 合并后的 on 区间只能回答"这条 buff 什么时候挂着"，回答不了
                            // "发过几次"——三次发放合成一段区间就是三份证据，不是一份。
                            if (type is "applybuff" or "refreshbuff"
                                && ProcScriptStatuses.Contains(status))
                            {
                                // 事件身份去重，见 `grantKeys` 的注释。重复行必须**完全**一致才算重复：
                                // 同刻不同包号是两条真事件，不能压成一条。
                                var identity = string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"{atMs}:{status}:{type}:{(hasTarget ? targetId : 0)}:{packet}:{ReadExtraAbilityGuid(item)}");
                                if (grantKeys.Add(identity))
                                {
                                    rawGrants.Add((atMs, status, packet, ReadExtraAbilityGuid(item)));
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

        return new FidelityLogData(true, null, windows, dotTicks, intervals, unmodelledRows,
            ReadBossActors(located.Directory), deaths, damageEvents, autoAttacks, grants, grantDiagnostics)
        {
            Casts = casts,
            TargetabilityUpdates = targetabilityUpdates,
            ActorGameIds = ReadActorGameIds(located.Directory),
        };
    }

    // actor id → gameID（DataId）。时间轴文件按 gameID 声明目标，日志与本表按 actor id 说话，
    // 缺了这张表两边就接不上（见 `FidelityLogData.ActorGameIds`）。
    private static IReadOnlyDictionary<long, uint> ReadActorGameIds(string directory)
    {
        var path = Path.Combine(directory, "actors.json");
        if (!File.Exists(path))
            return new Dictionary<long, uint>();
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return new Dictionary<long, uint>();
            var map = new Dictionary<long, uint>();
            foreach (var actor in document.RootElement.EnumerateArray())
            {
                if (!TryReadInt64(actor, "id", out var id))
                    continue;
                if (!actor.TryGetProperty("gameID", out var gameId) || gameId.ValueKind != JsonValueKind.Number)
                    continue;
                if (gameId.TryGetUInt32(out var value) && value != 0)
                    map[id] = value;
            }

            return map;
        }
        catch (JsonException)
        {
            return new Dictionary<long, uint>();
        }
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
    //
    // **区间的动作锚点只认包级证据**（旧版在这里算 `FindAnchor`，即"同一施加动作、1000 ms 内
    // 向前找最近一发"）。那个锚点是时间无关的近似：它假设"apply 之后回看 1 秒内那一发就是原因"，
    // 会把找不到原因的事件也凑一个原因出来。现在锚点来自 `packetID` → 那条 `cast` 事件的时刻，
    // 而解析必须**整个文件读完之后**做：原因 `cast` 晚于 `applybuff` 是常态（同毫秒排序先给 buff，
    // 实测 379 条鹰眼、80 条 BlastReady 就是这样），边读边查会把它们全判成"没有包级证据"。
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

    // 这个世界建模为**脚本化 proc** 的状态（`Proc != None`），从技能表推，不抄 id 表。
    // grant 流只收这些：别的自身 buff（爆发药、歌）没有"这一次发没发"的概念，
    // 收进来只会让"发过几次"变成一个没有语义的数。
    private static readonly System.Collections.Frozen.FrozenSet<uint> ProcScriptStatuses =
        BuildProcScriptStatuses();

    private static System.Collections.Frozen.FrozenSet<uint> BuildProcScriptStatuses()
    {
        var ids = new HashSet<uint>();
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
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

    // 一条 apply/refresh 的 `extraAbility.guid`：**这一发是谁打出来的**，日志自己给的。没有则 0。
    private static uint ReadExtraAbilityGuid(JsonElement item)
    {
        if (!item.TryGetProperty("extraAbility", out var extra) || extra.ValueKind != JsonValueKind.Object)
            return 0;
        return extra.TryGetProperty("guid", out var guid) && guid.ValueKind == JsonValueKind.Number
            ? guid.GetUInt32()
            : 0;
    }

    // **双遍 packet join**：把每条 grant 观测关联到产生它的那个动作。
    //
    // 两路**互相独立**的证据，必须都对上才算 `PacketExact`：
    //   ① `extraAbility.guid` —— 日志在 apply/refresh 事件里直接写出"这是哪个动作的效果"；
    //   ② `packetID` join 到的 `cast` —— 同一个包里的施法事件，给出时刻与动作 id。
    // 实测 91 份缓存、3829 条 `1003861` grant：两路**全部存在**，且 1464 条能与 cast join 的有
    // 1464 条 `extraAbility.guid` 与 cast 完全一致（0 分歧）。所以两路同时可用时，一致是常态、
    // 不一致就是真歧义，必须报出来而不是挑一个。
    //
    // 一行多段伤害、同毫秒事件乱序、分页边界都不影响：这条链只按 packet 与动作 id 对账，
    // 不按"离谁最近"。这正是旧 `FindAnchor`（1000 ms 内向前找最近一发）做不到的事——
    // 它会为找不到原因的事件也凑一个原因出来。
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
                // 只有 `extraAbility` 没有可 join 的 cast：动作可信，时刻只能退回施加时刻
                // （不是"最近的一发 cast"——回退到猜测会把单路证据包装成精确）。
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

            // 原因动作必须**真的声明了这个状态**：否则日志说"X 发的"，而世界不会在 X 上发，
            // 这条 grant 挂不上。降成单路证据而不是静默计入发数——发数没变，但"这条归因可靠吗"
            // 的答案变了，报告必须看得见。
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
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
        {
            map[spec.ActionId] = spec;
            if (spec.CanonicalId != 0)
                map.TryAdd(spec.CanonicalId, spec);
        }

        return map;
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

