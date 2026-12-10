using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>
/// 多日志副本阶段分析器：
/// <list type="number">
/// <item>单场归一化：识别停手窗口（优先 <c>targetabilityupdate</c>，缺省时合并全队玩家输出间隙去除单人死亡假停手）与伤害事件分类；</item>
/// <item>跨日志方差分析：按 <c>(actionId, occurrence)</c> 对齐并计算 <c>sigma_t</c>、<c>sigma_hp</c> 与 <c>r(t, T_kill)</c>；</item>
/// <item>自动切分血量阈值阶段、双门控阶段 <c>any(hp-below, time)</c>、互斥随机分支（<c>FirstWins</c>）、乱序池（<c>reentrant</c> + 布尔变量收敛）与慢速尾段 <c>skippable</c>；</item>
/// <item>输出完整 schema v4 <c>.encounter.json</c> 及 <c>evidence[]</c> / <c>unresolved[]</c>。</item>
/// </list>
/// </summary>
public static class MultiLogPhaseAnalyzer
{
    private static readonly HashSet<string> TankSubTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Paladin", "Warrior", "DarkKnight", "Gunbreaker", "PLD", "WAR", "DRK", "GNB",
    };

    /// <summary>分析多场战斗日志并生成 schema v4 副本轴结果。</summary>
    public static EncounterGenerationResult Analyze(
        IReadOnlyList<FflogsCachedFightBundle> fights,
        LuminaLookupAdapter? lumina = null,
        EncounterAnalysisOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fights);
        if (fights.Count == 0)
            throw new ArgumentException("At least one fight log is required.", nameof(fights));

        lumina ??= LuminaLookupAdapter.Empty;
        options ??= new EncounterAnalysisOptions();

        var evidence = new List<EncounterEvidenceEntry>();
        var unresolved = new List<EncounterUnresolvedEntry>();

        // 1. 单场归一化。
        var normalized = new List<NormalizedFight>(fights.Count);
        var anyInferredDowntime = false;
        foreach (var fight in fights)
        {
            var norm = NormalizeFight(fight, lumina, options.DowntimeGapThresholdMs);
            if (norm.DowntimeInferredFromPartyGap)
                anyInferredDowntime = true;
            normalized.Add(norm);
        }

        // 确定性排序（按战斗时长升序）。
        normalized.Sort(static (left, right) =>
        {
            var cmp = left.DurationMs.CompareTo(right.DurationMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.ReportCode, right.ReportCode);
            return cmp != 0 ? cmp : left.FightId.CompareTo(right.FightId);
        });

        // 2. 分桶统计（Fast / Median / Slow）。
        AssignBuckets(normalized);
        AddBucketEvidence(normalized, evidence);

        if (anyInferredDowntime)
        {
            unresolved.Add(new EncounterUnresolvedEntry(
                "inferred-downtime",
                "downtime-source",
                "Some logs lack targetabilityupdate events; downtime was inferred from >=4000ms merged all-party attack/damage gaps.",
                "Modelled merged party gaps as untargetable segments."));
        }

        // 3. Boss DataId 与 Target 校验（缺省时诚实记录 unresolved）。
        var targets = BuildTargets(normalized, lumina, unresolved);

        // 4. 跨日志事件对齐与阶段图切分。
        var lengthMs = ComputeConsensusLengthMs(normalized);
        var (globalEvents, phaseGraph, globalSegments) = BuildScheduleStructure(
            normalized, lengthMs, options, evidence, unresolved);

        // 检查是否存在 Unknown 伤害属性事件。
        CollectUnknownDamageUnresolved(globalEvents, phaseGraph, unresolved);

        var schedule = new TimelineSchedule(
            lengthMs,
            globalSegments,
            [],
            targets,
            [],
            globalEvents,
            phaseGraph);

        var first = normalized[0];
        var encounterId = options.EncounterId;
        var title = !string.IsNullOrWhiteSpace(options.Title)
            ? options.Title!
            : first.EncounterName ?? encounterId;

        return new EncounterGenerationResult(
            encounterId,
            title,
            options.TerritoryId,
            options.ContentId,
            options.FflogsEncounterId ?? (first.EncounterId > 0 ? first.EncounterId : null),
            options.ZoneId ?? first.ZoneId,
            options.Patch,
            schedule,
            evidence,
            unresolved);
    }

    /// <summary>将分析结果序列化为可通过 <see cref="TimelineDocumentValidator"/> 校验的 schema v4 <c>.encounter.json</c>。</summary>
    public static string SerializeEncounterJson(EncounterGenerationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", TimelineDocumentValidator.SupportedSchemaVersion);
            writer.WriteString("kind", "encounter");
            writer.WriteString("id", result.EncounterId);
            writer.WriteString("title", result.Title);
            if (result.TerritoryId is { } tid)
                writer.WriteNumber("territoryId", tid);
            if (result.ContentId is { } cid)
                writer.WriteNumber("contentId", cid);
            if (result.FflogsEncounterId is { } eid)
                writer.WriteNumber("encounter", eid);
            if (result.ZoneId is { } zid)
                writer.WriteNumber("zone", zid);
            if (!string.IsNullOrWhiteSpace(result.Patch))
                writer.WriteString("patch", result.Patch);

            WriteSchedule(writer, result.Schedule);

            writer.WriteStartArray("evidence");
            foreach (var ev in result.Evidence)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", ev.Kind);
                writer.WriteString("claim", ev.Claim);
                if (ev.Sources is { Count: > 0 })
                {
                    writer.WriteStartArray("sources");
                    foreach (var s in ev.Sources)
                        writer.WriteStringValue(s);
                    writer.WriteEndArray();
                }
                if (ev.Metrics is { Count: > 0 })
                {
                    writer.WriteStartObject("metrics");
                    foreach (var kv in ev.Metrics.OrderBy(static k => k.Key, StringComparer.Ordinal))
                        writer.WriteNumber(kv.Key, Math.Round(kv.Value, 3));
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("unresolved");
            foreach (var item in result.Unresolved)
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.Id);
                writer.WriteString("kind", item.Kind);
                writer.WriteString("detail", item.Detail);
                if (!string.IsNullOrWhiteSpace(item.CurrentDefault))
                    writer.WriteString("currentDefault", item.CurrentDefault);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static NormalizedFight NormalizeFight(
        FflogsCachedFightBundle fight,
        LuminaLookupAdapter lumina,
        long gapThresholdMs)
    {
        var playerIds = new HashSet<long>();
        var tankIds = new HashSet<long>();
        var enemyActors = new Dictionary<long, FflogsEncounterActor>();

        foreach (var actor in fight.Actors)
        {
            if (string.Equals(actor.Type, "Player", StringComparison.OrdinalIgnoreCase)
                || IsKnownPlayerSubType(actor.SubType))
            {
                playerIds.Add(actor.Id);
                if (!string.IsNullOrWhiteSpace(actor.SubType) && TankSubTypes.Contains(actor.SubType))
                    tankIds.Add(actor.Id);
            }
            else if (string.Equals(actor.Type, "NPC", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(actor.Type, "Boss", StringComparison.OrdinalIgnoreCase))
            {
                enemyActors[actor.Id] = actor;
            }
        }

        // 若未在 Actors 声明中标注 NPC，则从敌对施法事件补充识别 Boss。
        var enemyEventCounts = new Dictionary<long, int>();
        foreach (var ev in fight.Events)
        {
            if (ev.SourceId is { } sid && !playerIds.Contains(sid))
            {
                if (ev.Type is "begincast" or "cast" or "targetabilityupdate")
                    enemyEventCounts[sid] = enemyEventCounts.GetValueOrDefault(sid) + 1;
            }
        }

        long primaryBossId = 0;
        var maxCount = -1;
        foreach (var kv in enemyEventCounts)
        {
            if (kv.Value > maxCount)
            {
                maxCount = kv.Value;
                primaryBossId = kv.Key;
            }
        }

        enemyActors.TryGetValue(primaryBossId, out var primaryBossActor);

        var start = fight.StartTime;
        var durationMs = Math.Max(1_000L, fight.DurationMs);

        // 提取 Boss 血量时间序列。
        var hpSamples = new List<(long OffsetMs, double HpPercent)>();
        foreach (var ev in fight.Events)
        {
            var rel = Math.Clamp(ev.Timestamp - start, 0L, durationMs);
            if (ev.SourceId == primaryBossId && ev.ResolvedSourceHp is { } shp && ev.ResolvedSourceMaxHp is > 0 and var smax)
                hpSamples.Add((rel, Math.Clamp(shp * 100.0 / smax, 0.0, 100.0)));
            else if (ev.TargetId == primaryBossId && ev.ResolvedTargetHp is { } thp && ev.ResolvedTargetMaxHp is > 0 and var tmax)
                hpSamples.Add((rel, Math.Clamp(thp * 100.0 / tmax, 0.0, 100.0)));
        }

        // 停手窗口提取：优先 targetabilityupdate；缺省时合并全队玩家的攻击/伤害时间戳。
        var downtime = ExtractDowntimeWindows(fight, start, durationMs, playerIds, primaryBossId, gapThresholdMs, out var inferred);

        // 事件配对与伤害分类。
        var events = ExtractNormalizedEvents(fight, start, durationMs, playerIds, tankIds, primaryBossId, hpSamples, lumina);

        return new NormalizedFight
        {
            ReportCode = fight.ReportCode,
            FightId = fight.FightId,
            EncounterId = fight.EncounterId,
            EncounterName = fight.EncounterName,
            ZoneId = fight.ZoneId,
            DurationMs = durationMs,
            BucketString = fight.Bucket,
            PrimaryBoss = primaryBossActor,
            DowntimeWindows = downtime,
            DowntimeInferredFromPartyGap = inferred,
            Events = events,
            HpSamples = hpSamples,
        };
    }

    private static List<TimelineInterval> ExtractDowntimeWindows(
        FflogsCachedFightBundle fight,
        long startTime,
        long durationMs,
        HashSet<long> playerIds,
        long primaryBossId,
        long gapThresholdMs,
        out bool inferredFromPartyGap)
    {
        var targetabilityEvents = new List<(long OffsetMs, bool Targetable)>();
        foreach (var ev in fight.Events)
        {
            if (!string.Equals(ev.Type, "targetabilityupdate", StringComparison.OrdinalIgnoreCase))
                continue;
            if (primaryBossId != 0 && ev.SourceId is { } sid && sid != primaryBossId && ev.TargetId != primaryBossId)
                continue;
            if (ev.Targetable is null)
                continue;

            var rel = Math.Clamp(ev.Timestamp - startTime, 0L, durationMs);
            targetabilityEvents.Add((rel, ev.Targetable.Value != 0));
        }

        if (targetabilityEvents.Count > 0)
        {
            inferredFromPartyGap = false;
            var intervals = new List<TimelineInterval>();
            long? downStart = null;
            foreach (var (offset, targetable) in targetabilityEvents)
            {
                if (!targetable && downStart is null)
                    downStart = offset;
                else if (targetable && downStart is { } s)
                {
                    if (offset > s)
                        intervals.Add(new TimelineInterval(s, offset));
                    downStart = null;
                }
            }

            if (downStart is { } tailStart && durationMs > tailStart)
                intervals.Add(new TimelineInterval(tailStart, durationMs));

            return MergeIntervals(intervals);
        }

        // 无 targetabilityupdate：合并所有队伍玩家攻击/造成伤害的时间戳，过滤单人死亡造成的假停手。
        inferredFromPartyGap = true;
        var partyAttackTimes = new List<long>();
        foreach (var ev in fight.Events)
        {
            if (ev.SourceId is not { } sid || !playerIds.Contains(sid))
                continue;
            if (ev.Type is "cast" or "begincast" or "damage" or "calculateddamage")
            {
                var rel = Math.Clamp(ev.Timestamp - startTime, 0L, durationMs);
                partyAttackTimes.Add(rel);
            }
        }

        if (partyAttackTimes.Count < 2)
            return [];

        partyAttackTimes.Sort();
        var merged = new List<TimelineInterval>();
        for (var i = 1; i < partyAttackTimes.Count; i++)
        {
            var prev = partyAttackTimes[i - 1];
            var next = partyAttackTimes[i];
            if (next - prev >= gapThresholdMs)
                merged.Add(new TimelineInterval(prev, next));
        }

        return MergeIntervals(merged);
    }

    private static List<NormalizedEvent> ExtractNormalizedEvents(
        FflogsCachedFightBundle fight,
        long startTime,
        long durationMs,
        HashSet<long> playerIds,
        HashSet<long> tankIds,
        long primaryBossId,
        List<(long OffsetMs, double HpPercent)> hpSamples,
        LuminaLookupAdapter lumina)
    {
        var enemyCasts = new List<FflogsEncounterEvent>();
        var damageToPlayers = new List<FflogsEncounterEvent>();
        var debuffsToPlayers = new List<FflogsEncounterEvent>();

        foreach (var ev in fight.Events)
        {
            var srcIsPlayer = ev.SourceId is { } sid && playerIds.Contains(sid);
            var tgtIsPlayer = ev.TargetId is { } tid && playerIds.Contains(tid);

            if (!srcIsPlayer)
            {
                if (ev.Type is "begincast" or "cast" or "applybuff")
                    enemyCasts.Add(ev);
                if (ev.Type is "damage" or "calculateddamage" && (tgtIsPlayer || playerIds.Count == 0))
                    damageToPlayers.Add(ev);
                if (ev.Type is "applydebuff" && tgtIsPlayer)
                    debuffsToPlayers.Add(ev);
            }
        }

        var consumedDamage = new HashSet<int>();
        var result = new List<NormalizedEvent>();

        // 1. 以 begincast 为锚配对 cast 与后续 damage。
        var beginCasts = enemyCasts.Where(static e => string.Equals(e.Type, "begincast", StringComparison.OrdinalIgnoreCase)).ToList();
        var casts = enemyCasts.Where(static e => string.Equals(e.Type, "cast", StringComparison.OrdinalIgnoreCase)).ToList();
        var consumedCasts = new HashSet<int>();

        for (var bIdx = 0; bIdx < beginCasts.Count; bIdx++)
        {
            var bc = beginCasts[bIdx];
            var actionId = bc.ResolvedAbilityId;
            if (actionId == 0)
                continue;

            var bcRel = Math.Clamp(bc.Timestamp - startTime, 0L, durationMs);

            // 查找同名/同 ID 的下一个 begincast 上界，防止跨波次错配。
            var nextSameBeginTs = long.MaxValue;
            for (var n = bIdx + 1; n < beginCasts.Count; n++)
            {
                if (beginCasts[n].ResolvedAbilityId == actionId)
                {
                    nextSameBeginTs = beginCasts[n].Timestamp;
                    break;
                }
            }

            // 匹配结束读条 cast。
            FflogsEncounterEvent? matchedCast = null;
            for (var cIdx = 0; cIdx < casts.Count; cIdx++)
            {
                if (consumedCasts.Contains(cIdx))
                    continue;
                var c = casts[cIdx];
                if (c.ResolvedAbilityId != actionId)
                    continue;
                if (c.Timestamp >= bc.Timestamp && c.Timestamp <= Math.Min(bc.Timestamp + 15_000, nextSameBeginTs))
                {
                    matchedCast = c;
                    consumedCasts.Add(cIdx);
                    break;
                }
            }

            var castEndTs = matchedCast?.Timestamp ?? bc.Timestamp;
            var damageWindowEnd = Math.Min(castEndTs + 8_000, nextSameBeginTs);

            var hits = new List<FflogsEncounterEvent>();
            for (var dIdx = 0; dIdx < damageToPlayers.Count; dIdx++)
            {
                if (consumedDamage.Contains(dIdx))
                    continue;
                var d = damageToPlayers[dIdx];
                if (d.ResolvedAbilityId != actionId)
                    continue;
                if (d.Timestamp >= bc.Timestamp && d.Timestamp <= damageWindowEnd)
                {
                    hits.Add(d);
                    consumedDamage.Add(dIdx);
                }
            }

            var luminaInfo = lumina.TryGetAction(actionId, out var lInfo) ? lInfo : null;
            var castMs = matchedCast is not null
                ? Math.Max(0L, matchedCast.Timestamp - bc.Timestamp)
                : luminaInfo?.CastMs ?? 0L;
            var impactTs = hits.Count > 0 ? hits[0].Timestamp : castEndTs;
            var impactOffsetMs = Math.Max(0L, impactTs - bc.Timestamp);

            var classified = ClassifyEvent(
                actionId,
                bc.ResolvedAbilityName ?? luminaInfo?.Name,
                bcRel,
                castMs,
                impactOffsetMs,
                hits,
                debuffsToPlayers,
                bc.Timestamp,
                damageWindowEnd,
                tankIds,
                luminaInfo,
                GetBossHpBefore(hpSamples, bcRel),
                bc.ResolvedAbilityType);

            result.Add(classified);
        }

        // 2. 处理无 begincast 的瞬发 cast（仅限技能 ID > 0 且未配对的）。
        for (var cIdx = 0; cIdx < casts.Count; cIdx++)
        {
            if (consumedCasts.Contains(cIdx))
                continue;
            var c = casts[cIdx];
            var actionId = c.ResolvedAbilityId;
            if (actionId == 0)
                continue;

            var cRel = Math.Clamp(c.Timestamp - startTime, 0L, durationMs);
            var hits = new List<FflogsEncounterEvent>();
            for (var dIdx = 0; dIdx < damageToPlayers.Count; dIdx++)
            {
                if (consumedDamage.Contains(dIdx))
                    continue;
                var d = damageToPlayers[dIdx];
                if (d.ResolvedAbilityId != actionId)
                    continue;
                if (d.Timestamp >= c.Timestamp - 100 && d.Timestamp <= c.Timestamp + 6_000)
                {
                    hits.Add(d);
                    consumedDamage.Add(dIdx);
                }
            }

            // 忽略普通平砍（无名称或明确 melee / attack 名称且低伤害单目标、无特殊类型）。
            var name = c.ResolvedAbilityName ?? (lumina.TryGetAction(actionId, out var li) ? li.Name : null);
            if (IsAutoAttack(name, hits))
                continue;

            var luminaInfo = lumina.TryGetAction(actionId, out var lInfo2) ? lInfo2 : null;
            result.Add(ClassifyEvent(
                actionId,
                name,
                cRel,
                luminaInfo?.CastMs ?? 0L,
                hits.Count > 0 ? Math.Max(0L, hits[0].Timestamp - c.Timestamp) : 0L,
                hits,
                debuffsToPlayers,
                c.Timestamp,
                c.Timestamp + 6_000,
                tankIds,
                luminaInfo,
                GetBossHpBefore(hpSamples, cRel),
                c.ResolvedAbilityType));
        }

        // 3. 处理纯伤害事件（无 begincast 也无 cast，例如流血跳伤或环境伤害）。
        for (var dIdx = 0; dIdx < damageToPlayers.Count; dIdx++)
        {
            if (consumedDamage.Contains(dIdx))
                continue;
            var first = damageToPlayers[dIdx];
            var actionId = first.ResolvedAbilityId;
            var luminaInfo = lumina.TryGetAction(actionId, out var lInfo3) ? lInfo3 : null;
            var name = first.ResolvedAbilityName ?? luminaInfo?.Name;

            var cluster = new List<FflogsEncounterEvent> { first };
            consumedDamage.Add(dIdx);

            for (var j = dIdx + 1; j < damageToPlayers.Count; j++)
            {
                if (consumedDamage.Contains(j))
                    continue;
                var next = damageToPlayers[j];
                if (next.ResolvedAbilityId != actionId)
                    continue;
                if (next.Timestamp - cluster[^1].Timestamp <= 3_500)
                {
                    cluster.Add(next);
                    consumedDamage.Add(j);
                }
            }

            if (IsAutoAttack(name, cluster))
                continue;

            var rel = Math.Clamp(first.Timestamp - startTime, 0L, durationMs);
            result.Add(ClassifyEvent(
                actionId,
                name,
                rel,
                luminaInfo?.CastMs ?? 0L,
                0L,
                cluster,
                debuffsToPlayers,
                first.Timestamp,
                cluster[^1].Timestamp + 1_000,
                tankIds,
                luminaInfo,
                GetBossHpBefore(hpSamples, rel),
                first.ResolvedAbilityType));
        }

        result.Sort(static (left, right) => left.OffsetMs.CompareTo(right.OffsetMs));
        return result;
    }

    private static NormalizedEvent ClassifyEvent(
        uint actionId,
        string? name,
        long offsetMs,
        long castMs,
        long impactOffsetMs,
        List<FflogsEncounterEvent> hits,
        List<FflogsEncounterEvent> debuffs,
        long windowStartTs,
        long windowEndTs,
        HashSet<long> tankIds,
        LuminaActionInfo? luminaInfo,
        double? bossHpBefore,
        string? rawAbilityType)
    {
        var distinctTargets = new HashSet<long>();
        var distinctTankTargets = new HashSet<long>();
        var packetIds = new HashSet<long>();
        var hitTimestamps = new List<long>();
        var maxRatio = 0.0;
        var anyKnockback = luminaInfo?.IsKnockback == true;
        var anyBleedTick = luminaInfo?.IsBleed == true;
        string? abilityTypeHint = rawAbilityType;

        foreach (var h in hits)
        {
            if (h.TargetId is { } tid)
            {
                distinctTargets.Add(tid);
                if (tankIds.Contains(tid))
                    distinctTankTargets.Add(tid);
            }

            if (h.PacketId is { } pid && pid > 0)
                packetIds.Add(pid);

            hitTimestamps.Add(h.Timestamp);
            if (h.Knockback == true)
                anyKnockback = true;
            if (h.Tick == true)
                anyBleedTick = true;

            abilityTypeHint ??= h.ResolvedAbilityType;

            var rawDmg = (double)(h.UnmitigatedAmount ?? h.Amount ?? 0L);
            if (h.ResolvedTargetMaxHp is > 0 and var maxHp && rawDmg > 0)
            {
                var ratio = rawDmg / maxHp;
                if (ratio > maxRatio)
                    maxRatio = ratio;
            }
        }

        // 检查关联 debuff 是否为流血。
        var hasBleedDebuff = false;
        foreach (var debuff in debuffs)
        {
            if (debuff.Timestamp < windowStartTs || debuff.Timestamp > windowEndTs)
                continue;
            if (debuff.ResolvedAbilityId == actionId
                || (debuff.ResolvedAbilityName is { } dn && dn.Contains("bleed", StringComparison.OrdinalIgnoreCase)))
            {
                hasBleedDebuff = true;
                break;
            }
        }

        if (!anyKnockback && name is not null &&
            (name.Contains("knockback", StringComparison.OrdinalIgnoreCase)
             || name.Contains("push", StringComparison.OrdinalIgnoreCase)
             || name.Contains("slide", StringComparison.OrdinalIgnoreCase)))
        {
            anyKnockback = true;
        }

        if (!anyBleedTick && name is not null && name.Contains("bleed", StringComparison.OrdinalIgnoreCase))
            anyBleedTick = true;

        // 统计离散伤害波次数（不同 packetId 或时间差 >= 250ms 的波次）。
        hitTimestamps.Sort();
        var waves = hitTimestamps.Count == 0 ? 0 : 1;
        for (var i = 1; i < hitTimestamps.Count; i++)
        {
            if (hitTimestamps[i] - hitTimestamps[i - 1] >= 250)
                waves++;
        }
        var effectiveWaves = Math.Max(waves, packetIds.Count);

        TimelineEncounterEventKind kind;
        if (anyKnockback)
            kind = TimelineEncounterEventKind.Knockback;
        else if (anyBleedTick || (hasBleedDebuff && anyBleedTick))
            kind = TimelineEncounterEventKind.Bleed;
        else if (effectiveWaves >= 3 && distinctTargets.Count >= 2)
            kind = TimelineEncounterEventKind.MultiHit;
        else if (distinctTargets.Count >= 4)
            kind = TimelineEncounterEventKind.Raidwide;
        else if (distinctTargets.Count is 1 or 2 && (distinctTankTargets.Count == distinctTargets.Count || maxRatio > 0.40))
            kind = TimelineEncounterEventKind.TankBuster;
        else if (distinctTargets.Count >= 1 && maxRatio >= 0.15)
            kind = TimelineEncounterEventKind.Raidwide;
        else
            kind = TimelineEncounterEventKind.Mechanic;

        var damageType = luminaInfo is { DamageType: not TimelineDamageType.Unknown }
            ? luminaInfo.DamageType
            : ParseAbilityDamageType(abilityTypeHint);

        TimelineEventSeverity severity;
        if (maxRatio >= 0.95)
            severity = TimelineEventSeverity.Lethal;
        else if (maxRatio >= 0.55)
            severity = TimelineEventSeverity.High;
        else if (maxRatio >= 0.25)
            severity = TimelineEventSeverity.Medium;
        else if (kind == TimelineEncounterEventKind.Knockback)
            severity = TimelineEventSeverity.Medium;
        else
            severity = TimelineEventSeverity.Low;

        return new NormalizedEvent(
            actionId,
            name,
            offsetMs,
            castMs,
            impactOffsetMs,
            kind,
            damageType,
            severity,
            bossHpBefore);
    }

    private static (
        IReadOnlyList<TimelineEncounterEvent> GlobalEvents,
        TimelinePhaseGraph PhaseGraph,
        IReadOnlyList<TimelineSegment> GlobalSegments) BuildScheduleStructure(
        List<NormalizedFight> fights,
        long lengthMs,
        EncounterAnalysisOptions options,
        List<EncounterEvidenceEntry> evidence,
        List<EncounterUnresolvedEntry> unresolved)
    {
        // 为每场日志里的每个事件分配 (ActionId, Occurrence) 键。
        var aligned = AlignEventsAcrossLogs(fights);

        // 提取强共现骨干事件（出现在 >= 75% 日志中，或仅 1 份日志时全部）。
        var minPresence = Math.Max(1, (int)Math.Ceiling(fights.Count * 0.75));
        var backbone = aligned.Where(a => a.Observations.Count >= minPresence).ToList();

        // 计算全局停手共识。
        var consensusDowntime = ComputeConsensusDowntime(fights, lengthMs);

        // 优先检查是否存在明确的阶段切分点 E*（绝对时间发散 sigma_t > 5000ms，重锚后 sigma_t' < 1500ms）。
        var split = DetectPhaseSplit(backbone, fights, options);
        if (split is { } s)
        {
            evidence.Add(s.Evidence);
            return BuildSplitPhaseGraph(fights, aligned, backbone, s, consensusDowntime, lengthMs, options, evidence, unresolved);
        }

        // 检查单一时间轴内部是否存在“互斥随机分支”或“乱序子块池”。
        var branchOrPool = TryBuildDivergentSubPhases(
            "p1", "Phase 1", 0L, fights, aligned, consensusDowntime, lengthMs, options, evidence, unresolved);
        if (branchOrPool is not null)
            return ([], branchOrPool, consensusDowntime);

        // 标准单阶段（或仅有部分未收敛段）：纳入仅在慢速桶出现的尾段机制以标记 skippable。
        var terminalAligned = SelectTerminalEvents(aligned, backbone, fights);
        var phaseEvents = MaterializePhaseEvents(
            "p1",
            baseOffsetMs: 0L,
            terminalAligned,
            fights,
            isTerminalPhase: true,
            options,
            unresolved);

        var syncPoints = BuildSyncPoints(backbone, 0L, options);
        var windows = ProjectWindowsIntoPhase(0L, lengthMs, consensusDowntime);

        var p1 = new TimelinePhase(
            "p1",
            "Phase 1",
            entryTrigger: null,
            windows: windows,
            events: phaseEvents,
            transitions: [],
            syncPoints: syncPoints,
            reentrant: false);

        var graph = new TimelinePhaseGraph("p1", [p1]);
        evidence.Add(new EncounterEvidenceEntry(
            "phase-segmentation",
            $"Single fixed-time phase p1 with {phaseEvents.Count} events and {syncPoints.Count} syncPoints (sigma_t < {options.StableTimeStdDevMs:0}ms).",
            Metrics: new Dictionary<string, double>
            {
                ["eventCount"] = phaseEvents.Count,
                ["syncPointCount"] = syncPoints.Count,
            }));

        return ([], graph, consensusDowntime);
    }

    private static (
        IReadOnlyList<TimelineEncounterEvent> GlobalEvents,
        TimelinePhaseGraph PhaseGraph,
        IReadOnlyList<TimelineSegment> GlobalSegments) BuildSplitPhaseGraph(
        List<NormalizedFight> fights,
        List<AlignedEvent> allAligned,
        List<AlignedEvent> backbone,
        PhaseSplitCandidate split,
        IReadOnlyList<TimelineSegment> consensusDowntime,
        long lengthMs,
        EncounterAnalysisOptions options,
        List<EncounterEvidenceEntry> evidence,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var splitIndex = split.BackboneIndex;
        var p1Backbone = backbone.Take(splitIndex).ToList();
        var p2Backbone = backbone.Skip(splitIndex).ToList();

        var p1EndMedian = p1Backbone.Count > 0 ? (long)Math.Round(Median(p1Backbone[^1].Observations.Select(static o => (double)o.Event.OffsetMs))) + 2_000L : split.MedianAnchorMs;
        var p2AnchorMedian = split.MedianAnchorMs;

        var p1Events = MaterializePhaseEvents("p1", 0L, p1Backbone, fights, isTerminalPhase: false, options, unresolved);
        var p1Sync = BuildSyncPoints(p1Backbone, 0L, options);
        var p1Windows = ProjectWindowsIntoPhase(0L, Math.Max(p1EndMedian, p2AnchorMedian), consensusDowntime);

        // P1 -> P2 转移条件（HP-below + fallback，或 Dual-gated any(hp-below, time)）。
        var p1Transitions = new List<TimelinePhaseTransition>();
        if (split.IsDualGated)
        {
            p1Transitions.Add(new TimelinePhaseTransition(
                "p2",
                TimelinePhaseTrigger.Any([
                    TimelinePhaseTrigger.HpBelow(split.HpThresholdPercent),
                    TimelinePhaseTrigger.Time(split.SlowTimeFallbackMs),
                ]),
                Priority: 10));
        }
        else
        {
            p1Transitions.Add(new TimelinePhaseTransition(
                "p2",
                TimelinePhaseTrigger.HpBelow(split.HpThresholdPercent),
                Priority: 10));
        }

        if (split.AnchorActionId > 0)
        {
            p1Transitions.Add(new TimelinePhaseTransition(
                "p2",
                TimelinePhaseTrigger.AbilityCast(split.AnchorActionId),
                Priority: 5));
        }

        if (split.HasUntargetableTransition)
        {
            p1Transitions.Add(new TimelinePhaseTransition(
                "p2",
                TimelinePhaseTrigger.TargetableChanged(false),
                Priority: 4));
        }

        var p1 = new TimelinePhase("p1", "Phase 1", null, p1Windows, p1Events, p1Transitions, p1Sync);

        // 检查 P2 内部是否还有分支或乱序池。
        var p2AnchorByFight = new Dictionary<int, long>();
        for (var i = 0; i < fights.Count; i++)
        {
            var obs = split.AnchorEvent.Observations.FirstOrDefault(o => o.FightIndex == i);
            p2AnchorByFight[i] = obs is not null ? obs.Event.OffsetMs : p2AnchorMedian;
        }

        var p2FightsShifted = ShiftFightsFromAnchor(fights, p2AnchorByFight);
        var p2AlignedShifted = AlignEventsAcrossLogs(p2FightsShifted);
        var p2Duration = Math.Max(10_000L, lengthMs - p2AnchorMedian);
        var p2Downtime = ProjectWindowsIntoPhase(p2AnchorMedian, lengthMs, consensusDowntime);

        var p2SubGraph = TryBuildDivergentSubPhases(
            "p2", "Phase 2", 0L, p2FightsShifted, p2AlignedShifted,
            p2Downtime.Select(static w => new TimelineSegment(w.OffsetMs, w.OffsetMs + w.DurationMs, w.Window)).ToList(),
            p2Duration, options, evidence, unresolved);

        var phases = new List<TimelinePhase> { p1 };
        if (p2SubGraph is not null)
        {
            phases.AddRange(p2SubGraph.Phases);
        }
        else
        {
            // 按重锚后的相对偏移构建 P2 事件与校准点（纳入慢速尾段）。
            var minPresence = Math.Max(1, (int)Math.Ceiling(p2FightsShifted.Count * 0.75));
            var p2ShiftedBackbone = p2AlignedShifted.Where(a => a.Observations.Count >= minPresence).ToList();
            var p2Terminal = SelectTerminalEvents(p2AlignedShifted, p2ShiftedBackbone, p2FightsShifted);
            var p2Events = MaterializePhaseEvents("p2", 0L, p2Terminal, p2FightsShifted, isTerminalPhase: true, options, unresolved);
            var p2Sync = BuildSyncPoints(p2ShiftedBackbone, 0L, options);

            phases.Add(new TimelinePhase("p2", "Phase 2", null, p2Downtime, p2Events, [], p2Sync));
        }

        return ([], new TimelinePhaseGraph("p1", phases), consensusDowntime);
    }

    private static TimelinePhaseGraph? TryBuildDivergentSubPhases(
        string basePhaseId,
        string basePhaseName,
        long baseStartMs,
        List<NormalizedFight> fights,
        List<AlignedEvent> aligned,
        IReadOnlyList<TimelineSegment> downtime,
        long totalDurationMs,
        EncounterAnalysisOptions options,
        List<EncounterEvidenceEntry> evidence,
        List<EncounterUnresolvedEntry> unresolved)
    {
        if (fights.Count < 2)
            return null;

        // 提取每场日志里用于分支/乱序检测的机制 Cast 序列（去掉极短间隔的纯重复辅助事件，保留核心 ActionId 序列）。
        var logSequences = fights.Select(f => f.Events.Where(static e => e.ActionId > 0).ToList()).ToList();

        // 计算公共前缀长度。
        var prefixCount = 0;
        var minLen = logSequences.Min(static s => s.Count);
        while (prefixCount < minLen)
        {
            var expectedId = logSequences[0][prefixCount].ActionId;
            if (logSequences.All(s => s[prefixCount].ActionId == expectedId))
                prefixCount++;
            else
                break;
        }

        // 计算公共后缀长度（收敛块 C）。
        var suffixCount = 0;
        while (suffixCount < minLen - prefixCount)
        {
            var expectedId = logSequences[0][logSequences[0].Count - 1 - suffixCount].ActionId;
            if (logSequences.All(s => s[s.Count - 1 - suffixCount].ActionId == expectedId))
                suffixCount++;
            else
                break;
        }

        var hasDivergence = logSequences.Any(s => s.Count > prefixCount + suffixCount);
        if (!hasDivergence)
            return null;

        var middleSlices = logSequences
            .Select(s => s.Skip(prefixCount).Take(s.Count - prefixCount - suffixCount).ToList())
            .ToList();

        if (middleSlices.Any(static m => m.Count == 0))
            return null;

        // 1. 先检查“乱序子块池”：(A, B) vs (B, A) 收敛到 C。
        if (TryDetectUnorderedPool(
                basePhaseId, basePhaseName, fights, logSequences, middleSlices, prefixCount, suffixCount,
                downtime, totalDurationMs, evidence, out var poolGraph))
        {
            return poolGraph;
        }

        // 2. 再检查“互斥随机分支”：2–4 个离散簇，各自拥有互斥的首个 actionId。
        if (TryDetectExclusiveBranches(
                basePhaseId, basePhaseName, fights, logSequences, middleSlices, prefixCount, suffixCount,
                downtime, totalDurationMs, evidence, out var branchGraph))
        {
            return branchGraph;
        }

        return null;
    }

    private static bool TryDetectUnorderedPool(
        string basePhaseId,
        string basePhaseName,
        List<NormalizedFight> fights,
        List<List<NormalizedEvent>> logSequences,
        List<List<NormalizedEvent>> middleSlices,
        int prefixCount,
        int suffixCount,
        IReadOnlyList<TimelineSegment> downtime,
        long totalDurationMs,
        List<EncounterEvidenceEntry> evidence,
        out TimelinePhaseGraph graph)
    {
        graph = null!;

        // 所有日志在分歧区间内必须拥有几乎相同的 ActionId 集合（Jaccard >= 0.85），且存在 >= 2 种不同起始 ActionId。
        var firstActions = middleSlices.Select(static m => m[0].ActionId).Distinct().ToList();
        if (firstActions.Count < 2 || firstActions.Count > 4)
            return false;

        var baseSet = middleSlices[0].Select(static e => e.ActionId).ToHashSet();
        foreach (var slice in middleSlices)
        {
            var set = slice.Select(static e => e.ActionId).ToHashSet();
            var union = baseSet.Union(set).Count();
            var inter = baseSet.Intersect(set).Count();
            if (union == 0 || (double)inter / union < 0.85)
                return false;
        }

        // 将日志按起始 ActionId 分簇。
        var clusters = middleSlices
            .Select((slice, idx) => (Idx: idx, Slice: slice))
            .GroupBy(static x => x.Slice[0].ActionId)
            .OrderBy(static g => g.Key)
            .ToList();

        if (clusters.Count != 2)
            return false;

        // 从两个互换序簇中提取子块 A 与子块 B 的 ActionId 集合：
        // 簇 0 的起始前缀到簇 1 首技能首次出现之前，就是子块 A；其余为子块 B。
        var seq0 = clusters[0].First().Slice;
        var leadB = clusters[1].Key;
        var splitPos = seq0.FindIndex(e => e.ActionId == leadB);
        if (splitPos <= 0 || splitPos >= seq0.Count)
            return false;

        var blockAActionIds = seq0.Take(splitPos).Select(static e => e.ActionId).ToHashSet();
        var blockBActionIds = seq0.Skip(splitPos).Select(static e => e.ActionId).ToHashSet();
        if (blockAActionIds.Overlaps(blockBActionIds))
            return false;

        var leadA = seq0[0].ActionId;
        var phases = new List<TimelinePhase>();

        var prefixEvents = BuildMedianEventsForSlice(basePhaseId, logSequences, 0, prefixCount, baseOffsetMs: 0L, fights);
        var hubPhaseId = $"{basePhaseId}_pool";
        var blockAId = $"{basePhaseId}_pool_a";
        var blockBId = $"{basePhaseId}_pool_b";
        var convPhaseId = $"{basePhaseId}_converge";
        var varDoneA = $"done_{blockAId}";
        var varDoneB = $"done_{blockBId}";

        var prefixEndMs = prefixEvents.Count > 0 ? prefixEvents[^1].OffsetMs + Math.Max(1_000L, prefixEvents[^1].CastMs) : 0L;

        // 若有公共前缀阶段，先建初始阶段再切入可重入调度枢纽；否则调度枢纽本身作为起点。
        if (prefixEvents.Count > 0)
        {
            var preTransitions = new List<TimelinePhaseTransition>
            {
                new(blockAId, TimelinePhaseTrigger.AbilityCast(leadA), Priority: 10),
                new(blockBId, TimelinePhaseTrigger.AbilityCast(leadB), Priority: 10),
            };
            phases.Add(new TimelinePhase(
                basePhaseId,
                basePhaseName,
                null,
                ProjectWindowsIntoPhase(0L, prefixEndMs, downtime),
                prefixEvents,
                preTransitions,
                []));
        }

        var doneAllTrigger = TimelinePhaseTrigger.All([
            TimelinePhaseTrigger.Variable(varDoneA, "true"),
            TimelinePhaseTrigger.Variable(varDoneB, "true"),
        ]);

        TimelinePhaseTrigger convTrigger = suffixCount > 0
            ? TimelinePhaseTrigger.Any([doneAllTrigger, TimelinePhaseTrigger.AbilityCast(logSequences[0][^suffixCount].ActionId)])
            : doneAllTrigger;

        phases.Add(new TimelinePhase(
            hubPhaseId,
            $"{basePhaseName} Pool Hub",
            null,
            [],
            [],
            [
                new TimelinePhaseTransition(convPhaseId, convTrigger, Priority: 20),
                new TimelinePhaseTransition(blockAId, TimelinePhaseTrigger.AbilityCast(leadA), Priority: 10),
                new TimelinePhaseTransition(blockBId, TimelinePhaseTrigger.AbilityCast(leadB), Priority: 10),
            ],
            [],
            reentrant: true));

        // 构造 Block A / Block B 的事件列表（按各自首事件归零）。
        var blockAInstances = middleSlices.Select(m => m.Where(e => blockAActionIds.Contains(e.ActionId)).ToList()).ToList();
        var blockBInstances = middleSlices.Select(m => m.Where(e => blockBActionIds.Contains(e.ActionId)).ToList()).ToList();

        var blockAEvents = BuildMedianBlockEvents(blockAId, blockAInstances);
        var blockBEvents = BuildMedianBlockEvents(blockBId, blockBInstances);
        var blockADur = blockAEvents.Count > 0 ? blockAEvents[^1].OffsetMs + Math.Max(1_000L, blockAEvents[^1].CastMs) + 500L : 5_000L;
        var blockBDur = blockBEvents.Count > 0 ? blockBEvents[^1].OffsetMs + Math.Max(1_000L, blockBEvents[^1].CastMs) + 500L : 5_000L;

        phases.Add(new TimelinePhase(
            blockAId,
            $"{basePhaseName} Block A",
            null,
            [],
            blockAEvents,
            [
                new TimelinePhaseTransition(convPhaseId, convTrigger, Priority: 20),
                new TimelinePhaseTransition(blockBId, TimelinePhaseTrigger.AbilityCast(leadB), Priority: 10),
                new TimelinePhaseTransition(hubPhaseId, TimelinePhaseTrigger.Time(blockADur), Priority: 5),
            ],
            []));

        phases.Add(new TimelinePhase(
            blockBId,
            $"{basePhaseName} Block B",
            null,
            [],
            blockBEvents,
            [
                new TimelinePhaseTransition(convPhaseId, convTrigger, Priority: 20),
                new TimelinePhaseTransition(blockAId, TimelinePhaseTrigger.AbilityCast(leadA), Priority: 10),
                new TimelinePhaseTransition(hubPhaseId, TimelinePhaseTrigger.Time(blockBDur), Priority: 5),
            ],
            []));

        // 收敛阶段 C（即便无后缀事件也保留收敛节点以闭环）。
        var suffixEvents = suffixCount > 0
            ? BuildMedianEventsForSlice(convPhaseId, logSequences.Select(s => s.Skip(s.Count - suffixCount).ToList()).ToList(), 0, suffixCount, 0L, fights, resetToFirstEvent: true)
            : [];
        phases.Add(new TimelinePhase(
            convPhaseId,
            $"{basePhaseName} Convergence",
            null,
            [],
            suffixEvents,
            [],
            []));

        var initialId = prefixEvents.Count > 0 ? basePhaseId : hubPhaseId;
        graph = new TimelinePhaseGraph(initialId, phases);

        evidence.Add(new EncounterEvidenceEntry(
            "unordered-pool",
            $"Detected reentrant unordered sub-block pool ({blockAId} <-> {blockBId}) converging to {convPhaseId} using variables [{varDoneA}, {varDoneB}].",
            Sources: fights.Select(static f => $"{f.ReportCode}:{f.FightId}").ToArray()));
        return true;
    }

    private static bool TryDetectExclusiveBranches(
        string basePhaseId,
        string basePhaseName,
        List<NormalizedFight> fights,
        List<List<NormalizedEvent>> logSequences,
        List<List<NormalizedEvent>> middleSlices,
        int prefixCount,
        int suffixCount,
        IReadOnlyList<TimelineSegment> downtime,
        long totalDurationMs,
        List<EncounterEvidenceEntry> evidence,
        out TimelinePhaseGraph graph)
    {
        graph = null!;

        var clusters = middleSlices
            .Select((slice, idx) => (Idx: idx, Slice: slice))
            .GroupBy(static x => x.Slice[0].ActionId)
            .OrderBy(static g => g.Key)
            .ToList();

        if (clusters.Count < 2 || clusters.Count > 4)
            return false;

        // 验证互斥性：每个簇的首技能不出现在其他簇的事件集合中。
        var clusterActionSets = clusters
            .Select(g => g.SelectMany(x => x.Slice.Select(e => e.ActionId)).ToHashSet())
            .ToList();

        for (var i = 0; i < clusters.Count; i++)
        {
            var leadAction = clusters[i].Key;
            for (var j = 0; j < clusters.Count; j++)
            {
                if (i != j && clusterActionSets[j].Contains(leadAction))
                    return false;
            }
        }

        var phases = new List<TimelinePhase>();
        var prefixEvents = BuildMedianEventsForSlice(basePhaseId, logSequences, 0, prefixCount, 0L, fights);
        var prefixEndMs = prefixEvents.Count > 0 ? prefixEvents[^1].OffsetMs + Math.Max(1_000L, prefixEvents[^1].CastMs) : 0L;

        var branchTransitions = new List<TimelinePhaseTransition>();
        var branchPhases = new List<TimelinePhase>();
        var convPhaseId = $"{basePhaseId}_post";
        var hasConvergence = suffixCount > 0;

        for (var c = 0; c < clusters.Count; c++)
        {
            var cluster = clusters[c];
            var leadId = cluster.Key;
            var branchId = $"{basePhaseId}_branch_{c + 1}";
            var leadName = cluster.First().Slice[0].Name ?? $"Branch {c + 1}";

            branchTransitions.Add(new TimelinePhaseTransition(
                branchId,
                TimelinePhaseTrigger.AbilityCast(leadId),
                Priority: 10));

            var branchInstances = cluster.Select(static x => x.Slice).ToList();
            var branchEvents = BuildMedianBlockEvents(branchId, branchInstances);
            var branchDur = branchEvents.Count > 0 ? branchEvents[^1].OffsetMs + Math.Max(1_000L, branchEvents[^1].CastMs) + 500L : 5_000L;

            var postTransitions = new List<TimelinePhaseTransition>();
            if (hasConvergence)
            {
                var convLeadAction = logSequences[0][^suffixCount].ActionId;
                postTransitions.Add(new TimelinePhaseTransition(convPhaseId, TimelinePhaseTrigger.AbilityCast(convLeadAction), Priority: 10));
                postTransitions.Add(new TimelinePhaseTransition(convPhaseId, TimelinePhaseTrigger.Time(branchDur), Priority: 5));
            }

            branchPhases.Add(new TimelinePhase(
                branchId,
                $"{basePhaseName} ({leadName})",
                null,
                [],
                branchEvents,
                postTransitions,
                []));
        }

        phases.Add(new TimelinePhase(
            basePhaseId,
            basePhaseName,
            null,
            ProjectWindowsIntoPhase(0L, prefixEndMs, downtime),
            prefixEvents,
            branchTransitions,
            []));

        phases.AddRange(branchPhases);

        if (hasConvergence)
        {
            var suffixInstances = logSequences.Select(s => s.Skip(s.Count - suffixCount).ToList()).ToList();
            var suffixEvents = BuildMedianBlockEvents(convPhaseId, suffixInstances);
            phases.Add(new TimelinePhase(convPhaseId, $"{basePhaseName} Post", null, [], suffixEvents, [], []));
        }

        graph = new TimelinePhaseGraph(basePhaseId, phases);
        evidence.Add(new EncounterEvidenceEntry(
            "exclusive-branches",
            $"Detected {clusters.Count} mutually exclusive random branches under {basePhaseId} (FirstWins on leading ability-cast).",
            Sources: fights.Select(static f => $"{f.ReportCode}:{f.FightId}").ToArray()));
        return true;
    }

    private static List<TimelineEncounterEvent> BuildMedianEventsForSlice(
        string phaseId,
        List<List<NormalizedEvent>> sequences,
        int startIndex,
        int count,
        long baseOffsetMs,
        List<NormalizedFight> fights,
        bool resetToFirstEvent = false)
    {
        if (count <= 0)
            return [];

        var result = new List<TimelineEncounterEvent>(count);
        var prevOffset = 0L;
        for (var i = 0; i < count; i++)
        {
            var offsets = new List<double>(sequences.Count);
            foreach (var seq in sequences)
            {
                var baseT = resetToFirstEvent ? seq[startIndex].OffsetMs : baseOffsetMs;
                offsets.Add(Math.Max(0L, seq[startIndex + i].OffsetMs - baseT));
            }

            var template = sequences[0][startIndex + i];
            var offsetMs = Math.Max(prevOffset, (long)Math.Round(Median(offsets)));
            prevOffset = offsetMs;

            result.Add(new TimelineEncounterEvent(
                $"{phaseId}_ev_{i + 1}_{template.ActionId}",
                offsetMs,
                template.ActionId,
                template.Name,
                template.CastMs,
                template.ImpactOffsetMs,
                template.Kind,
                template.DamageType,
                template.Severity,
                phaseId,
                skippable: false));
        }

        return result;
    }

    private static List<TimelineEncounterEvent> BuildMedianBlockEvents(
        string phaseId,
        List<List<NormalizedEvent>> blockInstances)
    {
        if (blockInstances.Count == 0 || blockInstances[0].Count == 0)
            return [];

        var count = blockInstances.Min(static b => b.Count);
        var result = new List<TimelineEncounterEvent>(count);
        var prevOffset = 0L;

        for (var i = 0; i < count; i++)
        {
            var offsets = blockInstances.Select(b => (double)Math.Max(0L, b[i].OffsetMs - b[0].OffsetMs)).ToList();
            var offsetMs = Math.Max(prevOffset, (long)Math.Round(Median(offsets)));
            prevOffset = offsetMs;
            var template = blockInstances[0][i];

            result.Add(new TimelineEncounterEvent(
                $"{phaseId}_ev_{i + 1}_{template.ActionId}",
                offsetMs,
                template.ActionId,
                template.Name,
                template.CastMs,
                template.ImpactOffsetMs,
                template.Kind,
                template.DamageType,
                template.Severity,
                phaseId,
                skippable: false));
        }

        return result;
    }

    private static List<AlignedEvent> SelectTerminalEvents(
        List<AlignedEvent> allAligned,
        List<AlignedEvent> backbone,
        List<NormalizedFight> fights)
    {
        var fastExists = fights.Any(static f => f.Bucket == KillTimeBucket.Fast);
        var slowExists = fights.Any(static f => f.Bucket == KillTimeBucket.Slow);
        if (!fastExists || !slowExists)
            return backbone;

        var fastMaxDuration = fights.Where(static f => f.Bucket == KillTimeBucket.Fast).Max(static f => f.DurationMs);
        var included = new HashSet<(uint ActionId, int Occurrence)>(backbone.Select(static b => b.Key));
        var merged = new List<AlignedEvent>(backbone);

        foreach (var candidate in allAligned)
        {
            if (included.Contains(candidate.Key))
                continue;

            var seenInFast = candidate.Observations.Any(o => fights[o.FightIndex].Bucket == KillTimeBucket.Fast);
            var seenInSlow = candidate.Observations.Any(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow);
            if (!seenInFast && seenInSlow && candidate.Observations.Average(static o => o.Event.OffsetMs) >= fastMaxDuration - 2_000L)
            {
                merged.Add(candidate);
                included.Add(candidate.Key);
            }
        }

        return merged;
    }

    private static List<TimelineEncounterEvent> MaterializePhaseEvents(
        string phaseId,
        long baseOffsetMs,
        List<AlignedEvent> alignedEvents,
        List<NormalizedFight> fights,
        bool isTerminalPhase,
        EncounterAnalysisOptions options,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var fastExists = fights.Any(static f => f.Bucket == KillTimeBucket.Fast);
        var slowExists = fights.Any(static f => f.Bucket == KillTimeBucket.Slow);
        var fastMaxDuration = fastExists
            ? fights.Where(static f => f.Bucket == KillTimeBucket.Fast).Max(static f => f.DurationMs)
            : long.MaxValue;

        var items = new List<(AlignedEvent Aligned, long OffsetMs, bool Skippable)>(alignedEvents.Count);
        foreach (var aligned in alignedEvents)
        {
            var relOffsets = aligned.Observations.Select(o => (double)Math.Max(0L, o.Event.OffsetMs - baseOffsetMs)).ToList();
            var medianOffset = (long)Math.Round(Median(relOffsets));
            var stdT = StdDev(relOffsets);

            if (stdT >= options.DivergentTimeStdDevMs)
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"unconverged-{phaseId}-{aligned.Key.ActionId}-{aligned.Key.Occurrence}",
                    "unconverged-timing",
                    $"Event {aligned.Representative.Name ?? aligned.Key.ActionId.ToString(CultureInfo.InvariantCulture)} in {phaseId} has high timing variance sigma_t={stdT:0}ms.",
                    $"Using median offset {medianOffset}ms."));
            }

            var seenInFast = aligned.Observations.Any(o => fights[o.FightIndex].Bucket == KillTimeBucket.Fast);
            var seenInSlow = aligned.Observations.Any(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow);
            var skippable = isTerminalPhase && fastExists && slowExists && !seenInFast && seenInSlow
                && aligned.Observations.Average(static o => o.Event.OffsetMs) >= fastMaxDuration - 2_000L;

            items.Add((aligned, medianOffset, skippable));
        }

        items.Sort(static (left, right) => left.OffsetMs.CompareTo(right.OffsetMs));

        var result = new List<TimelineEncounterEvent>(items.Count);
        var prevOffset = 0L;
        for (var i = 0; i < items.Count; i++)
        {
            var (aligned, offsetMs, skippable) = items[i];
            offsetMs = Math.Max(prevOffset, offsetMs);
            prevOffset = offsetMs;
            var rep = aligned.Representative;

            var id = $"{phaseId}_ev_{i + 1}_{rep.ActionId}";
            result.Add(new TimelineEncounterEvent(
                id,
                offsetMs,
                rep.ActionId,
                rep.Name,
                rep.CastMs,
                rep.ImpactOffsetMs,
                rep.Kind,
                rep.DamageType,
                rep.Severity,
                phaseId,
                skippable));
        }

        return result;
    }

    private static List<TimelinePhaseSyncPoint> BuildSyncPoints(
        List<AlignedEvent> backbone,
        long baseOffsetMs,
        EncounterAnalysisOptions options)
    {
        var syncPoints = new List<TimelinePhaseSyncPoint>();
        var lastSyncOffset = -10_000L;

        foreach (var aligned in backbone)
        {
            if (aligned.Key.ActionId == 0)
                continue;
            var relOffsets = aligned.Observations.Select(o => (double)Math.Max(0L, o.Event.OffsetMs - baseOffsetMs)).ToList();
            if (StdDev(relOffsets) >= options.StableTimeStdDevMs)
                continue;

            var expectedOffset = (long)Math.Round(Median(relOffsets));
            if (expectedOffset - lastSyncOffset < 10_000L)
                continue;

            syncPoints.Add(new TimelinePhaseSyncPoint(
                expectedOffset,
                WindowBeforeMs: 3_000,
                WindowAfterMs: 3_000,
                TimelinePhaseTrigger.AbilityCast(aligned.Key.ActionId)));
            lastSyncOffset = expectedOffset;
        }

        return syncPoints;
    }

    private static PhaseSplitCandidate? DetectPhaseSplit(
        List<AlignedEvent> backbone,
        List<NormalizedFight> fights,
        EncounterAnalysisOptions options)
    {
        if (fights.Count < 2 || backbone.Count < 2)
            return null;

        for (var i = 1; i < backbone.Count; i++)
        {
            var candidate = backbone[i];
            var absTimes = candidate.Observations.Select(static o => (double)o.Event.OffsetMs).ToList();
            var stdAbs = StdDev(absTimes);

            if (stdAbs <= options.DivergentTimeStdDevMs)
                continue;

            // 检查以候选事件 E* 重锚之后，后续骨干事件的时间标准差是否降到 < 1500ms。
            var subsequent = backbone.Skip(i + 1).ToList();
            if (subsequent.Count > 0)
            {
                var reanchoredConverged = true;
                foreach (var sub in subsequent)
                {
                    var deltas = new List<double>();
                    foreach (var obs in sub.Observations)
                    {
                        var anchorObs = candidate.Observations.FirstOrDefault(a => a.FightIndex == obs.FightIndex);
                        if (anchorObs is not null)
                            deltas.Add(obs.Event.OffsetMs - anchorObs.Event.OffsetMs);
                    }

                    if (deltas.Count >= 2 && StdDev(deltas) >= options.StableTimeStdDevMs)
                    {
                        reanchoredConverged = false;
                        break;
                    }
                }

                if (!reanchoredConverged)
                    continue;
            }

            // 计算 E* 之前 Boss 血量统计及 Fast/Slow 分桶收敛度。
            var hpAll = candidate.Observations
                .Where(static o => o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var hpFast = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Fast && o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var timesSlow = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow)
                .Select(static o => (double)o.Event.OffsetMs)
                .ToList();

            var hpSlow = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow && o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var stdHpAll = hpAll.Count >= 2 ? StdDev(hpAll) : double.MaxValue;
            var stdHpFast = hpFast.Count >= 2 ? StdDev(hpFast) : double.MaxValue;
            var stdTimeSlow = timesSlow.Count >= 2 ? StdDev(timesSlow) : double.MaxValue;
            var stdHpSlow = hpSlow.Count >= 2 ? StdDev(hpSlow) : double.MaxValue;

            var killTimes = candidate.Observations.Select(o => (double)fights[o.FightIndex].DurationMs).ToList();
            var corr = PearsonCorrelation(absTimes, killTimes);

            var hasUntargetable = fights.Any(f =>
                f.DowntimeWindows.Any(w => Math.Abs(w.StartMs - (candidate.Observations.FirstOrDefault()?.Event.OffsetMs ?? 0)) <= 5_000));

            if (stdHpAll < options.StableHpStdDevPercent)
            {
                var threshold = ComputeHpThreshold(hpAll);
                return new PhaseSplitCandidate(
                    i,
                    candidate,
                    candidate.Key.ActionId,
                    (long)Math.Round(Median(absTimes)),
                    threshold,
                    IsDualGated: false,
                    SlowTimeFallbackMs: 0,
                    hasUntargetable,
                    new EncounterEvidenceEntry(
                        "phase-split",
                        $"Split at E*={candidate.Representative.Name ?? candidate.Key.ActionId.ToString(CultureInfo.InvariantCulture)}: sigma_t={stdAbs:0}ms, sigma_hp={stdHpAll:0.00}%, hpThreshold={threshold:0.#}%.",
                        Metrics: new Dictionary<string, double>
                        {
                            ["sigmaTimeMs"] = stdAbs,
                            ["sigmaHpPercent"] = stdHpAll,
                            ["corrKillTime"] = corr,
                            ["hpThresholdPercent"] = threshold,
                        }));
            }

            if (stdHpFast < options.StableHpStdDevPercent
                && stdTimeSlow < options.StableTimeStdDevMs
                && stdHpSlow >= options.StableHpStdDevPercent)
            {
                var threshold = ComputeHpThreshold(hpFast);
                var slowTimeMs = (long)Math.Round(Median(timesSlow));
                return new PhaseSplitCandidate(
                    i,
                    candidate,
                    candidate.Key.ActionId,
                    (long)Math.Round(Median(absTimes)),
                    threshold,
                    IsDualGated: true,
                    SlowTimeFallbackMs: slowTimeMs,
                    hasUntargetable,
                    new EncounterEvidenceEntry(
                        "phase-split-dual",
                        $"Dual-gated split at E*: fast bucket converges on HP (sigma_hp_fast={stdHpFast:0.00}%, threshold={threshold:0.#}%), slow bucket converges on time (sigma_t_slow={stdTimeSlow:0}ms, time={slowTimeMs}ms).",
                        Metrics: new Dictionary<string, double>
                        {
                            ["sigmaHpFastPercent"] = stdHpFast,
                            ["sigmaTimeSlowMs"] = stdTimeSlow,
                            ["sigmaHpSlowPercent"] = stdHpSlow,
                            ["hpThresholdPercent"] = threshold,
                            ["slowTimeMs"] = slowTimeMs,
                        }));
            }
        }

        return null;
    }

    private static float ComputeHpThreshold(List<double> observedHp)
    {
        if (observedHp.Count == 0)
            return 70f;
        var mean = observedHp.Average();
        var max = observedHp.Max();
        var rounded = Math.Round(mean);
        if (Math.Abs(mean - rounded) <= 0.6 && max < rounded)
            return (float)Math.Clamp(rounded, 1.0, 99.9);
        return (float)Math.Clamp(Math.Round(max + 0.5, 1), 1.0, 99.9);
    }

    private static List<NormalizedFight> ShiftFightsFromAnchor(
        List<NormalizedFight> fights,
        Dictionary<int, long> anchorByFight)
    {
        var shifted = new List<NormalizedFight>(fights.Count);
        for (var i = 0; i < fights.Count; i++)
        {
            var f = fights[i];
            var anchor = anchorByFight[i];
            var shiftedEvents = f.Events
                .Where(e => e.OffsetMs >= anchor)
                .Select(e => e with { OffsetMs = e.OffsetMs - anchor })
                .ToList();
            var shiftedDowntime = f.DowntimeWindows
                .Where(w => w.EndMs > anchor)
                .Select(w => new TimelineInterval(Math.Max(0L, w.StartMs - anchor), w.EndMs - anchor))
                .ToList();

            shifted.Add(new NormalizedFight
            {
                ReportCode = f.ReportCode,
                FightId = f.FightId,
                EncounterId = f.EncounterId,
                EncounterName = f.EncounterName,
                ZoneId = f.ZoneId,
                DurationMs = Math.Max(1_000L, f.DurationMs - anchor),
                Bucket = f.Bucket,
                PrimaryBoss = f.PrimaryBoss,
                DowntimeWindows = shiftedDowntime,
                DowntimeInferredFromPartyGap = f.DowntimeInferredFromPartyGap,
                Events = shiftedEvents,
                HpSamples = f.HpSamples,
            });
        }
        return shifted;
    }

    private static List<AlignedEvent> AlignEventsAcrossLogs(List<NormalizedFight> fights)
    {
        var map = new Dictionary<(uint ActionId, int Occurrence), AlignedEvent>();
        for (var fIdx = 0; fIdx < fights.Count; fIdx++)
        {
            var occ = new Dictionary<uint, int>();
            var events = fights[fIdx].Events;
            for (var eIdx = 0; eIdx < events.Count; eIdx++)
            {
                var ev = events[eIdx];
                var count = occ.GetValueOrDefault(ev.ActionId) + 1;
                occ[ev.ActionId] = count;

                var key = (ev.ActionId, count);
                if (!map.TryGetValue(key, out var aligned))
                {
                    aligned = new AlignedEvent(key, ev, []);
                    map[key] = aligned;
                }
                aligned.Observations.Add(new EventObservation(fIdx, ev));
            }
        }

        var list = map.Values.ToList();
        list.Sort(static (left, right) =>
        {
            var lm = left.Observations.Average(static o => (double)o.Event.OffsetMs);
            var rm = right.Observations.Average(static o => (double)o.Event.OffsetMs);
            var cmp = lm.CompareTo(rm);
            if (cmp != 0) return cmp;
            cmp = left.Key.ActionId.CompareTo(right.Key.ActionId);
            return cmp != 0 ? cmp : left.Key.Occurrence.CompareTo(right.Key.Occurrence);
        });
        return list;
    }

    private static IReadOnlyList<TimelineSegment> ComputeConsensusDowntime(
        List<NormalizedFight> fights,
        long lengthMs)
    {
        if (fights.Count == 0)
            return [];

        var first = fights[0].DowntimeWindows;
        if (first.Count == 0)
            return [];

        var consensus = new List<TimelineInterval>();
        var minSupport = Math.Max(1, (int)Math.Ceiling(fights.Count * 0.70));

        foreach (var candidate in first)
        {
            var matched = new List<TimelineInterval> { candidate };
            for (var f = 1; f < fights.Count; f++)
            {
                foreach (var other in fights[f].DowntimeWindows)
                {
                    if (Math.Min(candidate.EndMs, other.EndMs) > Math.Max(candidate.StartMs, other.StartMs)
                        || Math.Abs(candidate.StartMs - other.StartMs) <= 4_000)
                    {
                        matched.Add(other);
                        break;
                    }
                }
            }

            if (matched.Count < minSupport)
                continue;

            var startMs = Math.Clamp((long)Math.Round(Median(matched.Select(static m => (double)m.StartMs))), 0L, lengthMs - 1);
            var endMs = Math.Clamp((long)Math.Round(Median(matched.Select(static m => (double)m.EndMs))), startMs + 1, lengthMs);
            consensus.Add(new TimelineInterval(startMs, endMs));
        }

        return MergeIntervals(consensus)
            .Where(i => i.EndMs <= lengthMs && i.EndMs > i.StartMs)
            .Select(static i => new TimelineSegment(i.StartMs, i.EndMs, TimelineWindowFlags.Untargetable))
            .ToArray();
    }

    private static IReadOnlyList<TimelinePhaseScript> ProjectWindowsIntoPhase(
        long phaseStartMs,
        long phaseEndMs,
        IReadOnlyList<TimelineSegment> segments)
    {
        var result = new List<TimelinePhaseScript>();
        foreach (var seg in segments)
        {
            var start = Math.Max(seg.StartMs, phaseStartMs);
            var end = Math.Min(seg.EndMs, phaseEndMs);
            if (end > start)
                result.Add(new TimelinePhaseScript(start - phaseStartMs, end - start, seg.Window));
        }
        return result;
    }

    private static IReadOnlyList<TimelineTarget> BuildTargets(
        List<NormalizedFight> fights,
        LuminaLookupAdapter lumina,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var boss = fights.Select(static f => f.PrimaryBoss).FirstOrDefault(static b => b is not null);
        if (boss is null)
        {
            unresolved.Add(new EncounterUnresolvedEntry(
                "missing-boss-actor",
                "missing-data-id",
                "No primary Boss actor was identified in the sample logs.",
                "Omitted schedule.targets; runtime uses default primary target."));
            return [];
        }

        if (!lumina.TryGetBnpc(boss.GameId, boss.Name, out var bnpcInfo))
        {
            unresolved.Add(new EncounterUnresolvedEntry(
                $"missing-data-id-{boss.GameId}",
                "missing-data-id",
                $"Boss '{boss.Name ?? "Unknown"}' (gameID={boss.GameId}) has no Lumina DataId mapping.",
                "Omitted from schedule.targets rather than guessing DataId=0."));
            return [];
        }

        return
        [
            new TimelineTarget(
                "boss",
                bnpcInfo.DataId,
                TimelineTargetRole.Focus,
                0,
                null,
                [],
                bnpcInfo.BnpcNameId,
                bnpcInfo.Name ?? boss.Name),
        ];
    }

    private static void CollectUnknownDamageUnresolved(
        IReadOnlyList<TimelineEncounterEvent> globalEvents,
        TimelinePhaseGraph graph,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var all = new List<TimelineEncounterEvent>(globalEvents);
        foreach (var phase in graph.Phases)
            all.AddRange(phase.Events);

        var unknownIds = new HashSet<uint>();
        foreach (var ev in all)
        {
            if (ev.Kind is TimelineEncounterEventKind.Raidwide or TimelineEncounterEventKind.TankBuster
                or TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed
                && ev.DamageType == TimelineDamageType.Unknown
                && unknownIds.Add(ev.ActionId))
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"unknown-damage-type-{ev.ActionId}",
                    "unknown-damage-type",
                    $"Action {ev.Name ?? ev.ActionId.ToString(CultureInfo.InvariantCulture)} ({ev.ActionId}) has Unknown damageType without Lumina lookup.",
                    "Marked damageType=Unknown."));
            }
        }
    }

    private static void AssignBuckets(List<NormalizedFight> fights)
    {
        if (fights.Count == 0)
            return;

        // 若调用方已在缓存中标注 Bucket，尊重之。
        if (fights.All(static f => Enum.TryParse<KillTimeBucket>(f.BucketString, ignoreCase: true, out _)))
        {
            foreach (var f in fights)
                f.Bucket = Enum.Parse<KillTimeBucket>(f.BucketString!, ignoreCase: true);
            return;
        }

        if (fights.Count == 1)
        {
            fights[0].Bucket = KillTimeBucket.Median;
            return;
        }

        if (fights.Count == 2)
        {
            fights[0].Bucket = KillTimeBucket.Fast;
            fights[1].Bucket = KillTimeBucket.Slow;
            return;
        }

        for (var i = 0; i < fights.Count; i++)
        {
            var ratio = i / (double)(fights.Count - 1);
            fights[i].Bucket = ratio <= 0.34
                ? KillTimeBucket.Fast
                : ratio >= 0.66
                    ? KillTimeBucket.Slow
                    : KillTimeBucket.Median;
        }
    }

    private static void AddBucketEvidence(List<NormalizedFight> fights, List<EncounterEvidenceEntry> evidence)
    {
        var fast = fights.Where(static f => f.Bucket == KillTimeBucket.Fast).ToList();
        var median = fights.Where(static f => f.Bucket == KillTimeBucket.Median).ToList();
        var slow = fights.Where(static f => f.Bucket == KillTimeBucket.Slow).ToList();

        var metrics = new Dictionary<string, double>
        {
            ["totalFights"] = fights.Count,
            ["fastCount"] = fast.Count,
            ["medianCount"] = median.Count,
            ["slowCount"] = slow.Count,
            ["minDurationMs"] = fights.Min(static f => f.DurationMs),
            ["medianDurationMs"] = Median(fights.Select(static f => (double)f.DurationMs)),
            ["maxDurationMs"] = fights.Max(static f => f.DurationMs),
        };

        evidence.Add(new EncounterEvidenceEntry(
            "fflogs-kill-buckets",
            $"Analyzed {fights.Count} fight logs across kill-time buckets (fast={fast.Count}, median={median.Count}, slow={slow.Count}).",
            fights.Select(static f => $"{f.ReportCode}:{f.FightId}").ToArray(),
            metrics));
    }

    private static long ComputeConsensusLengthMs(List<NormalizedFight> fights)
    {
        var maxKill = fights.Max(static f => f.DurationMs);
        // 向上取整到 1000ms，确保所有事件与段在 lengthMs 范围内。
        return Math.Max(1_000L, ((maxKill + 999L) / 1_000L) * 1_000L);
    }

    private static double? GetBossHpBefore(List<(long OffsetMs, double HpPercent)> samples, long offsetMs)
    {
        double? best = null;
        var bestDist = long.MaxValue;
        for (var i = 0; i < samples.Count; i++)
        {
            var (t, hp) = samples[i];
            if (t <= offsetMs)
            {
                var dist = offsetMs - t;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = hp;
                }
            }
        }

        if (best is not null)
            return best;

        for (var i = 0; i < samples.Count; i++)
        {
            var (t, hp) = samples[i];
            var dist = Math.Abs(t - offsetMs);
            if (dist <= 500 && dist < bestDist)
            {
                bestDist = dist;
                best = hp;
            }
        }

        return best;
    }

    private static bool IsKnownPlayerSubType(string? subType) => subType is not null &&
        (TankSubTypes.Contains(subType)
         || subType.Equals("Bard", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Machinist", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Dancer", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("WhiteMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Scholar", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Astrologian", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Sage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Dragoon", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Monk", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Ninja", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Samurai", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Reaper", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Viper", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("BlackMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Summoner", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("RedMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Pictomancer", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Player", StringComparison.OrdinalIgnoreCase));

    private static bool IsAutoAttack(string? name, List<FflogsEncounterEvent> hits)
    {
        if (string.Equals(name, "attack", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "melee", StringComparison.OrdinalIgnoreCase))
        {
            return hits.Count <= 1;
        }
        return false;
    }

    private static TimelineDamageType ParseAbilityDamageType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return TimelineDamageType.Unknown;
        if (raw.Equals("Physical", StringComparison.OrdinalIgnoreCase) || raw == "1" || raw == "128")
            return TimelineDamageType.Physical;
        if (raw.Equals("Magical", StringComparison.OrdinalIgnoreCase) || raw == "64" || raw == "1024")
            return TimelineDamageType.Magical;
        if (raw.Equals("Darkness", StringComparison.OrdinalIgnoreCase) || raw == "32")
            return TimelineDamageType.Darkness;
        return TimelineDamageType.Unknown;
    }

    private static List<TimelineInterval> MergeIntervals(List<TimelineInterval> intervals)
    {
        if (intervals.Count <= 1)
            return intervals;
        intervals.Sort(static (a, b) => a.StartMs.CompareTo(b.StartMs));
        var merged = new List<TimelineInterval>(intervals.Count) { intervals[0] };
        for (var i = 1; i < intervals.Count; i++)
        {
            var prev = merged[^1];
            var cur = intervals[i];
            if (cur.StartMs <= prev.EndMs)
                merged[^1] = new TimelineInterval(prev.StartMs, Math.Max(prev.EndMs, cur.EndMs));
            else
                merged.Add(cur);
        }
        return merged;
    }

    private static double Median(IEnumerable<double> values)
    {
        var arr = values.OrderBy(static v => v).ToArray();
        if (arr.Length == 0) return 0;
        var mid = arr.Length / 2;
        return arr.Length % 2 == 1 ? arr[mid] : (arr[mid - 1] + arr[mid]) * 0.5;
    }

    private static double StdDev(IReadOnlyList<double> values)
    {
        if (values.Count < 2)
            return 0.0;
        var mean = values.Average();
        var sumSq = 0.0;
        for (var i = 0; i < values.Count; i++)
        {
            var d = values[i] - mean;
            sumSq += d * d;
        }
        return Math.Sqrt(sumSq / values.Count);
    }

    private static double PearsonCorrelation(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        if (x.Count < 2 || x.Count != y.Count)
            return 0.0;
        var mx = x.Average();
        var my = y.Average();
        double num = 0, dx2 = 0, dy2 = 0;
        for (var i = 0; i < x.Count; i++)
        {
            var dx = x[i] - mx;
            var dy = y[i] - my;
            num += dx * dy;
            dx2 += dx * dx;
            dy2 += dy * dy;
        }
        var den = Math.Sqrt(dx2 * dy2);
        return den > 1e-9 ? num / den : 0.0;
    }

    private static void WriteSchedule(Utf8JsonWriter writer, TimelineSchedule schedule)
    {
        writer.WriteStartObject("schedule");
        writer.WriteNumber("lengthMs", schedule.LengthMs);

        writer.WriteStartArray("segments");
        foreach (var seg in schedule.Segments)
        {
            writer.WriteStartObject();
            writer.WriteNumber("startMs", seg.StartMs);
            writer.WriteNumber("endMs", seg.EndMs);
            writer.WriteString("window", FormatWindowFlags(seg.Window));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WriteStartArray("dotBlacklist");
        foreach (var dot in schedule.DotBlacklist)
        {
            writer.WriteStartObject();
            writer.WriteNumber("dataId", dot.DataId);
            if (!string.IsNullOrWhiteSpace(dot.Name))
                writer.WriteString("name", dot.Name);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WriteStartArray("targets");
        foreach (var target in schedule.Targets)
        {
            writer.WriteStartObject();
            writer.WriteString("id", target.Id);
            writer.WriteNumber("dataId", target.DataId);
            if (target.BnpcNameId is { } bnid)
                writer.WriteNumber("bnpcNameId", bnid);
            if (!string.IsNullOrWhiteSpace(target.Name))
                writer.WriteString("name", target.Name);
            writer.WriteString("role", target.Role == TimelineTargetRole.Focus ? "focus" : "aoe");
            writer.WriteNumber("spawnMs", target.SpawnMs);
            if (target.DespawnMs is { } dm)
                writer.WriteNumber("despawnMs", dm);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        if (schedule.Events.Count > 0)
        {
            writer.WriteStartArray("events");
            foreach (var ev in schedule.Events)
                WriteEvent(writer, ev);
            writer.WriteEndArray();
        }

        if (schedule.PhaseGraph is { } graph)
        {
            writer.WriteStartObject("phaseGraph");
            writer.WriteString("initialPhaseId", graph.InitialPhaseId);
            writer.WriteStartArray("phases");
            foreach (var phase in graph.Phases)
            {
                writer.WriteStartObject();
                writer.WriteString("id", phase.Id);
                if (!string.IsNullOrWhiteSpace(phase.Name))
                    writer.WriteString("name", phase.Name);
                if (phase.Reentrant)
                    writer.WriteBoolean("reentrant", true);

                if (phase.Windows.Count > 0)
                {
                    writer.WriteStartArray("windows");
                    foreach (var w in phase.Windows)
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("offsetMs", w.OffsetMs);
                        writer.WriteNumber("durationMs", w.DurationMs);
                        writer.WriteString("window", FormatWindowFlags(w.Window));
                        if (!string.IsNullOrWhiteSpace(w.TargetId))
                            writer.WriteString("targetId", w.TargetId);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }

                if (phase.Events.Count > 0)
                {
                    writer.WriteStartArray("events");
                    foreach (var ev in phase.Events)
                        WriteEvent(writer, ev);
                    writer.WriteEndArray();
                }

                if (phase.Transitions.Count > 0)
                {
                    writer.WriteStartArray("transitions");
                    foreach (var tr in phase.Transitions)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("targetPhaseId", tr.TargetPhaseId);
                        writer.WriteNumber("priority", tr.Priority);
                        writer.WritePropertyName("trigger");
                        WriteTrigger(writer, tr.Trigger);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }

                if (phase.SyncPoints.Count > 0)
                {
                    writer.WriteStartArray("syncPoints");
                    foreach (var sp in phase.SyncPoints)
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("expectedOffsetMs", sp.ExpectedOffsetMs);
                        writer.WriteNumber("windowBeforeMs", sp.WindowBeforeMs);
                        writer.WriteNumber("windowAfterMs", sp.WindowAfterMs);
                        writer.WritePropertyName("trigger");
                        WriteTrigger(writer, sp.Trigger);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteEvent(Utf8JsonWriter writer, TimelineEncounterEvent ev)
    {
        writer.WriteStartObject();
        writer.WriteString("id", ev.Id);
        writer.WriteNumber("offsetMs", ev.OffsetMs);
        writer.WriteNumber("actionId", ev.ActionId);
        if (!string.IsNullOrWhiteSpace(ev.Name))
            writer.WriteString("name", ev.Name);
        writer.WriteNumber("castMs", ev.CastMs);
        writer.WriteNumber("impactOffsetMs", ev.ImpactOffsetMs);
        writer.WriteString("kind", ev.Kind.ToString());
        writer.WriteString("damageType", ev.DamageType.ToString());
        writer.WriteString("severity", ev.Severity.ToString());
        if (ev.Skippable)
            writer.WriteBoolean("skippable", true);
        if (ev.Tags.Count > 0)
        {
            writer.WriteStartArray("tags");
            foreach (var tag in ev.Tags)
                writer.WriteStringValue(tag);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    private static void WriteTrigger(Utf8JsonWriter writer, TimelinePhaseTrigger trigger)
    {
        writer.WriteStartObject();
        switch (trigger.Kind)
        {
            case TimelinePhaseTriggerKind.Time:
                writer.WriteString("kind", "time");
                writer.WriteNumber("atMs", trigger.AtMs);
                break;
            case TimelinePhaseTriggerKind.HpBelow:
                writer.WriteString("kind", "hp-below");
                writer.WriteNumber("hpPercent", trigger.HpPercent);
                if (trigger.EntityDataId is { } edid)
                    writer.WriteNumber("entityDataId", edid);
                if (trigger.BnpcNameId is { } bnid)
                    writer.WriteNumber("bnpcNameId", bnid);
                break;
            case TimelinePhaseTriggerKind.AbilityCast:
                writer.WriteString("kind", "ability-cast");
                writer.WriteNumber("actionId", trigger.ActionId);
                if (trigger.EntityDataId is { } cEdid)
                    writer.WriteNumber("entityDataId", cEdid);
                if (trigger.BnpcNameId is { } cBnid)
                    writer.WriteNumber("bnpcNameId", cBnid);
                break;
            case TimelinePhaseTriggerKind.ActionEffect:
                writer.WriteString("kind", "action-effect");
                writer.WriteNumber("actionId", trigger.ActionId);
                break;
            case TimelinePhaseTriggerKind.TargetableChanged:
                writer.WriteString("kind", "targetable-changed");
                writer.WriteBoolean("targetable", trigger.Targetable);
                break;
            case TimelinePhaseTriggerKind.Variable:
                writer.WriteString("kind", "variable");
                writer.WriteString("variableName", trigger.VariableName);
                writer.WriteString("variableValue", trigger.VariableValue);
                break;
            case TimelinePhaseTriggerKind.Any:
                writer.WriteString("kind", "any");
                writer.WriteStartArray("children");
                foreach (var child in trigger.Children)
                    WriteTrigger(writer, child);
                writer.WriteEndArray();
                break;
            case TimelinePhaseTriggerKind.All:
                writer.WriteString("kind", "all");
                writer.WriteStartArray("children");
                foreach (var child in trigger.Children)
                    WriteTrigger(writer, child);
                writer.WriteEndArray();
                break;
            default:
                throw new InvalidOperationException($"Unsupported trigger kind '{trigger.Kind}'.");
        }
        writer.WriteEndObject();
    }

    private static string FormatWindowFlags(TimelineWindowFlags flags)
    {
        var tokens = new List<string>(4);
        if ((flags & TimelineWindowFlags.Untargetable) != 0) tokens.Add("untargetable");
        if ((flags & TimelineWindowFlags.Invulnerable) != 0) tokens.Add("invulnerable");
        if ((flags & TimelineWindowFlags.ActionLocked) != 0) tokens.Add("action-locked");
        if ((flags & TimelineWindowFlags.PlayerDead) != 0) tokens.Add("player-dead");
        return tokens.Count == 0 ? "untargetable" : string.Join('+', tokens);
    }

    private sealed class NormalizedFight
    {
        public string ReportCode { get; init; } = string.Empty;
        public int FightId { get; init; }
        public int EncounterId { get; init; }
        public string? EncounterName { get; init; }
        public int? ZoneId { get; init; }
        public long DurationMs { get; init; }
        public KillTimeBucket Bucket { get; set; }
        public string? BucketString { get; init; }
        public FflogsEncounterActor? PrimaryBoss { get; init; }
        public List<TimelineInterval> DowntimeWindows { get; init; } = [];
        public bool DowntimeInferredFromPartyGap { get; init; }
        public List<NormalizedEvent> Events { get; init; } = [];
        public List<(long OffsetMs, double HpPercent)> HpSamples { get; init; } = [];
    }

    private sealed record NormalizedEvent(
        uint ActionId,
        string? Name,
        long OffsetMs,
        long CastMs,
        long ImpactOffsetMs,
        TimelineEncounterEventKind Kind,
        TimelineDamageType DamageType,
        TimelineEventSeverity Severity,
        double? BossHpPercentBefore);

    private sealed record EventObservation(int FightIndex, FflogsEncounterEvent? Raw, NormalizedEvent Event)
    {
        public EventObservation(int fightIndex, NormalizedEvent ev) : this(fightIndex, null, ev) { }
    }

    private sealed record AlignedEvent(
        (uint ActionId, int Occurrence) Key,
        NormalizedEvent Representative,
        List<EventObservation> Observations);

    private sealed record PhaseSplitCandidate(
        int BackboneIndex,
        AlignedEvent AnchorEvent,
        uint AnchorActionId,
        long MedianAnchorMs,
        float HpThresholdPercent,
        bool IsDualGated,
        long SlowTimeFallbackMs,
        bool HasUntargetableTransition,
        EncounterEvidenceEntry Evidence);
}
