using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

// MultiLogPhaseAnalyzer 的单场归一化：停手窗口识别与伤害事件抽取、分类。
public static partial class MultiLogPhaseAnalyzer
{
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
                || string.Equals(actor.Type, "Pet", StringComparison.OrdinalIgnoreCase)
                || IsKnownPlayerSubType(actor.SubType))
            {
                // 玩家召唤物（仙子、宝石兽、巴哈姆特等）的技能属于玩家侧，不能当作 Boss 机制。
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

        // 主 Boss 判定：优先 FFLogs 标注 subType=Boss 的演员。同一场战斗里可能同时存在同名分身、
        // 召唤物或被复用的 NPC 条目，只按事件数量投票会选中错的演员，导致整场血量曲线失真。
        long primaryBossId = 0;
        var maxCount = -1;
        foreach (var kv in enemyEventCounts)
        {
            if (!enemyActors.TryGetValue(kv.Key, out var candidate)
                || !string.Equals(candidate.SubType, "Boss", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (kv.Value > maxCount)
            {
                maxCount = kv.Value;
                primaryBossId = kv.Key;
            }
        }

        if (primaryBossId == 0)
        {
            foreach (var kv in enemyEventCounts)
            {
                if (kv.Value > maxCount)
                {
                    maxCount = kv.Value;
                    primaryBossId = kv.Key;
                }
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
                luminaInfo?.Name ?? bc.ResolvedAbilityName,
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

            result.Add(classified with { CastStarted = true });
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
            var name = (lumina.TryGetAction(actionId, out var li) ? li.Name : null) ?? c.ResolvedAbilityName;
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
            var name = luminaInfo?.Name ?? first.ResolvedAbilityName;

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

        result.Sort(static (left, right) =>
        {
            var cmp = left.OffsetMs.CompareTo(right.OffsetMs);
            return cmp != 0 ? cmp : left.ActionId.CompareTo(right.ActionId);
        });
        return DeduplicateMirroredCasts(result);
    }

    // 同一战斗里可能存在与 Boss 同名、由 Boss 本体驱动的镜像 NPC；它们会把同一次机制重复上报。
    // 时间线事件不含施法者信息，同一技能在 ±50ms 内只保留一条，避免 occurrence 计数被重复项撑爆。
    private static List<NormalizedEvent> DeduplicateMirroredCasts(List<NormalizedEvent> events)
    {
        var result = new List<NormalizedEvent>(events.Count);
        foreach (var item in events)
        {
            var duplicate = false;
            for (var i = result.Count - 1; i >= 0; i--)
            {
                var previous = result[i];
                if (previous.OffsetMs < item.OffsetMs - 50)
                    break;

                if (previous.ActionId == item.ActionId)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                result.Add(item);
        }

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
}
