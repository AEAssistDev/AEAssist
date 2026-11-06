using System.Globalization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份 v2 数据集的**唯一事件流消费者**：把事件读成 <see cref="BardReferenceKpiFacts"/>。
///
/// 口径（逐条与 <c>docs/contracts/brd-kpi-v1.md</c> 的「参考侧输入（A5）」一节对应）：
///   * 动作：只认 `sourceID == meta.bardActorId` 的 `cast`，种类由
///     <see cref="FflogsSequenceImporter.Classify"/> 判（gcd / ogcd / item / unknown）；
///     item / unknown（含自动攻击 8、爆发药、冲刺之外的道具）**不进轨迹、不进 GCD 计数**；
///     映射不到 <see cref="BardAction"/> 的 cast（例如诗人表外的 7557 速行）也不进。
///   * buff：`targetID == 诗人` 的 applybuff / refreshbuff 开段、removebuff 收口；没有 removebuff 时用
///     事件带的 `duration`（缺失才回落到常量，并记读数）。被新的 apply / refresh 覆盖时旧段在那一刻关闭。
///   * DoT：`sourceID == 诗人` 的 applydebuff / refreshdebuff / removedebuff，对象必须是本场的 boss；
///     施加用 `时刻 + duration`（缺失 45 000）；多个 boss 上的段合并成"任一 boss 身上有"。
///   * 被迫空转：先按"没有任何 boss 可选中"取合并区间，再要求**这段时间诗人一个 GCD 都没打**——
///     只满足前者的是"boss 撤退、adds 可打"，玩家照常输出，不算停手（契约文档里写明这一条）。
///
/// **不猜**：拿不到输入就写 <see cref="BardReferenceKpiFacts.SkippedReason"/>；读到的每个数都带一条
/// <see cref="FflogsV2Reading"/>（含证据等级）。同一份数据集读两次逐字段相同。
/// </summary>
internal static class BardReferenceKpiFactReader
{
    /// <summary>两条 DoT 的一跳间隔（毫秒）：45 秒 15 跳。</summary>
    private const long DotTickMs = BardKpiDotConstants.DotDurationMs / 15;

    /// <summary>估复唱至少要多少个 GCD 间隔样本；少于它就不出报告（估不出来不能编一个）。</summary>
    internal const int MinGcdIntervalSamples = 10;

    /// <summary>爆发 buff 的事件投影差样本下限：少于它就不校正（记 samples 说明）。</summary>
    internal const int MinBurstLagSamples = 3;

    /// <summary>投影差样本的接受范围（绝对值，毫秒）：0.5–1.3 s 是实测区间，超过就不是同一次施法。</summary>
    internal const long MinBurstLagMs = 1_500;

    /// <summary>正常 GCD 间隔的接受范围（毫秒）：范围外的间隔是停手 / 首尾空白，不参与中位数。</summary>
    internal const long MinGcdIntervalMs = 1_500;

    /// <summary>正常 GCD 间隔的接受上界（毫秒）。</summary>
    internal const long MaxGcdIntervalMs = 3_500;

    /// <summary>中位数夹取的上下限（毫秒）：再快 / 再慢都不像一个单位 GCD。</summary>
    internal const long MinGcdRecastMs = 1_800;

    /// <summary>中位数夹取的上限（毫秒）。</summary>
    internal const long MaxGcdRecastMs = 2_800;

    /// <summary>把一份数据集读成事实。<paramref name="identityDetail"/> 是定位器的身份校验读数（ASCII）。</summary>
    /// <param name="dataset">已经读进内存的数据集（meta / actors / events）。</param>
    /// <param name="sequence">榜上的那一行（提供 rank / player / 榜上的动作序列）。</param>
    /// <param name="identityDetail">"这份缓存就是这条 parse"的证据（缓存相对路径 + 命中率）。</param>
    public static BardReferenceKpiFacts Read(
        FflogsCachedDataset dataset,
        FflogsReferenceSequence sequence,
        string identityDetail)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(sequence);

        var meta = dataset.Meta;
        var bard = meta.BardActorId;
        var duration = meta.DurationMs;
        var start = meta.StartTime;
        var readings = new List<FflogsV2Reading>(8);

        var trace = ReadTrace(dataset, out var castEvents, out var gcdCount);
        var gcdTimes = new List<long>(gcdCount);
        for (var index = 0; index < trace.Count; index++)
        {
            if (trace[index].IsGcd)
                gcdTimes.Add(trace[index].AtMs);
        }

        var intervalSamples = GcdIntervals(gcdTimes, out var medianRecast, out var longIntervals);
        var recast = intervalSamples > 0
            ? Math.Clamp(medianRecast, MinGcdRecastMs, MaxGcdRecastMs)
            : 0L;

        var bosses = BossActors(dataset);
        var untargetable = UntargetableWindows(dataset.Events, bosses, start, duration, out var openEnded);
        var forcedIdle = new List<BardReferenceKpiSpan>();
        var withCastsWindows = 0;
        var withCastsMs = 0L;
        var idleWindows = 0;
        var idleMs = 0L;
        var untargetableMs = 0L;
        for (var index = 0; index < untargetable.Count; index++)
        {
            var window = untargetable[index];
            untargetableMs += window.LengthMs;
            if (ContainsGcd(gcdTimes, window))
            {
                withCastsWindows++;
                withCastsMs += window.LengthMs;
                continue;
            }

            idleWindows++;
            idleMs += window.LengthMs;
            forcedIdle.Add(window);
        }

        var forcedSpans = Quantize(forcedIdle, duration);
        var totalForcedMs = 0L;
        for (var index = 0; index < forcedSpans.Count; index++)
            totalForcedMs += forcedSpans[index].LengthMs;

        // 爆发 buff 的施加事件比触发它的 cast 晚 0.5–1.3 s：窗口边界要按 cast 的时钟投影回去，
        // 否则整窗后移、窗内 GCD 多算一发（逐 buff 用 apply − 最近一次对应 cast 的中位差）。
        var ragingLag = ReadBurstLag(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.RagingStrikes,
            CastTimes(trace, BardAction.RagingStrikes), out var ragingLagSamples);
        var battleVoiceLag = ReadBurstLag(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.BattleVoice,
            CastTimes(trace, BardAction.BattleVoice), out var battleVoiceLagSamples);
        var radiantLag = ReadBurstLag(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.RadiantFinale,
            CastTimes(trace, BardAction.RadiantFinale), out var radiantLagSamples);

        var raging = ReadSelfBuff(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.RagingStrikes,
            BardReferenceKpiStatusIds.BurstBuffDurationFallbackMs, duration, ragingLag, out var ragingFallbacks);
        var battleVoice = ReadSelfBuff(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.BattleVoice,
            BardReferenceKpiStatusIds.BurstBuffDurationFallbackMs, duration, battleVoiceLag, out var battleVoiceFallbacks);
        var radiantFinale = ReadSelfBuff(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.RadiantFinale,
            BardReferenceKpiStatusIds.BurstBuffDurationFallbackMs, duration, radiantLag, out var radiantFinaleFallbacks);
        var hawksEye = ReadSelfBuff(
            dataset.Events, start, bard, BardReferenceKpiStatusIds.HawksEye,
            BardReferenceKpiStatusIds.HawksEyeDurationFallbackMs, duration, 0L, out var hawksEyeFallbacks);

        // 两条 DoT 分开读。**帧上的剩余只跟"主目标"**（本场施加次数最多的那个 boss）：
        // 双目标场次里两个 boss 交替续 DoT，若把两边的施加都摊进帧，另一边的施加会被算成
        // "提前刷新"（`dot-clip-per-min` 在 m2s 上会虚高 4 倍）。覆盖率仍按"任一 boss 身上有"算（并集，不看诗人有没有 GCD）。
        var causticByActor = ReadDotSpansByActor(
            dataset.Events, start, bard, bosses, BardReferenceKpiStatusIds.CausticBite, out var causticFallbacks, out var causticSnapshotFallbacks);
        var stormByActor = ReadDotSpansByActor(
            dataset.Events, start, bard, bosses, BardReferenceKpiStatusIds.Stormbite, out var stormFallbacks, out var stormSnapshotFallbacks);
        var caustic = PrimarySpans(causticByActor, out var causticBoss);
        var storm = PrimarySpans(stormByActor, out var stormBoss);

        // DoT 挂不住的原因是"boss 不在了"，不是"诗人闲着"：覆盖率与分母都扣**不可选中**的并集。
        // `forcedIdle`（不可选中 ∧ 诗人零 GCD）只服务 abc / idle 两条，别混用。
        var causticCoveredMs = CoveredMs(causticByActor, duration, untargetable);
        var stormCoveredMs = CoveredMs(stormByActor, duration, untargetable);
        var dotUptime = DotUptime(
            duration,
            untargetableMs,
            causticCoveredMs,
            stormCoveredMs,
            out var maxTicks,
            out var causticTicks,
            out var stormTicks);

        var deaths = CountBardDeaths(dataset.Events, bard);

        readings.Add(new FflogsV2Reading(
            "identity",
            identityDetail,
            FflogsV2Evidence.Derived));
        readings.Add(new FflogsV2Reading(
            "actions",
            string.Format(
                CultureInfo.InvariantCulture,
                "bardCasts={0} trace={1} gcd={2} ogcd={3} excludedUnmapped={4}",
                castEvents, trace.Count, gcdCount, trace.Count - gcdCount, castEvents - trace.Count),
            FflogsV2Evidence.ExactCast));
        readings.Add(new FflogsV2Reading(
            "recast",
            string.Format(
                CultureInfo.InvariantCulture,
                "gcdIntervals={0} median={1}ms longIntervals={2} perFramePair=true",
                intervalSamples, recast, longIntervals),
            FflogsV2Evidence.Derived));
        readings.Add(new FflogsV2Reading(
            "buffs",
            string.Format(
                CultureInfo.InvariantCulture,
                "raging={0} battleVoice={1} radiantFinale={2} hawksEye={3} durationFallbacks={4} "
                + "burstLag raging={5} battleVoice={6} radiant={7} samples={8}/{9}/{10}",
                raging.Count, battleVoice.Count, radiantFinale.Count, hawksEye.Count,
                ragingFallbacks + battleVoiceFallbacks + radiantFinaleFallbacks + hawksEyeFallbacks,
                ragingLag, battleVoiceLag, radiantLag,
                ragingLagSamples, battleVoiceLagSamples, radiantLagSamples),
            FflogsV2Evidence.ExactBuff));
        readings.Add(new FflogsV2Reading(
            "dot",
            string.Format(
                CultureInfo.InvariantCulture,
                "caustic={0} storm={1} causticBoss={2} stormBoss={3} causticCoveredMs={4} stormCoveredMs={5} "
                + "causticTicks={6}/{7} stormTicks={8}/{7} activeForDotMs={9} uptime={10} durationFallbacks={11} "
                + "snapshotFallbacks={12}",
                caustic.Count, storm.Count, causticBoss, stormBoss, causticCoveredMs, stormCoveredMs,
                causticTicks, maxTicks, stormTicks,
                Math.Max(0L, duration - untargetableMs), dotUptime.ToString("0.###", CultureInfo.InvariantCulture),
                causticFallbacks + stormFallbacks,
                causticSnapshotFallbacks + stormSnapshotFallbacks),
            FflogsV2Evidence.ExactBuff));
        readings.Add(new FflogsV2Reading(
            "boss-targetability",
            string.Format(
                CultureInfo.InvariantCulture,
                "bosses={0} untargetableWindows={1} untargetableMs={2} openEnded={3} "
                + "untargetable-with-casts windows={4} ms={5} untargetable-idle windows={6} ms={7}",
                bosses.Count, untargetable.Count, untargetableMs, openEnded,
                withCastsWindows, withCastsMs, idleWindows, idleMs),
            FflogsV2Evidence.Derived));
        readings.Add(new FflogsV2Reading(
            "kill",
            string.Format(
                CultureInfo.InvariantCulture,
                "kill={0} deaths={1}",
                meta.Kill is { } kill ? (kill ? "true" : "false") : "unknown",
                deaths),
            FflogsV2Evidence.ExactCast));

        var skipped = SkipReason(castEvents, bard, meta, deaths, gcdCount, intervalSamples);
        return new BardReferenceKpiFacts
        {
            ReportCode = meta.ReportCode,
            FightId = meta.FightId,
            Rank = sequence.Rank,
            Player = sequence.Player,
            DurationMs = duration,
            FightName = meta.FightName ?? string.Empty,
            BardActorId = bard,
            Trace = trace,
            GcdCastCount = gcdCount,
            GcdCastAtMs = gcdTimes,
            GcdRecastMs = recast,
            Raging = raging,
            BattleVoice = battleVoice,
            RadiantFinale = radiantFinale,
            HawksEye = hawksEye,
            Caustic = caustic,
            Storm = storm,
            ForcedIdle = forcedSpans,
            Untargetable = untargetable,
            DotUptime = dotUptime,
            Readings = readings,
            SkippedReason = skipped,
        };
    }

    // 跳过条件逐条写清（顺序固定，便于对照）：没有 cast / 非击杀 / 诗人死过 / 没有能映射的 GCD /
    // GCD 间隔样本不足。任何一个成立都不出报告——不补 0，也不"估一个看起来合理"的复唱。
    private static string? SkipReason(
        int castEvents,
        int bard,
        FflogsDatasetMeta meta,
        int deaths,
        int gcdCount,
        int intervalSamples)
    {
        if (castEvents == 0)
            return string.Create(CultureInfo.InvariantCulture, $"no cast events for bardActorId={bard}");
        if (meta.Kill is false)
            return "reference parse is not a kill (kill=false)";
        if (deaths > 0)
            return string.Create(CultureInfo.InvariantCulture, $"the bard died in this fight (deaths={deaths})");
        if (gcdCount == 0)
            return "no GCD cast maps to the bard action table";
        if (intervalSamples < MinGcdIntervalSamples)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"fewer than {MinGcdIntervalSamples} GCD intervals ({intervalSamples}); the reference recast is not estimable");
        }

        return null;
    }

    // 诗人自己的 cast → 轨迹。种类按模拟器技能表判（与 v2 导入同一套判据），映射不上的不进来。
    private static List<EpisodeTrace> ReadTrace(FflogsCachedDataset dataset, out int castEvents, out int gcdCount)
    {
        var meta = dataset.Meta;
        var bard = meta.BardActorId;
        var specs = FflogsSequenceImporter.SpecTable();
        var trace = new List<EpisodeTrace>(512);
        castEvents = 0;
        gcdCount = 0;
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Cast, StringComparison.Ordinal) || item.SourceId != bard)
                continue;
            if (item.Ability is not { } ability || ability.Guid <= 0)
                continue;
            castEvents++;
            var (kind, _) = FflogsSequenceImporter.Classify(ability.Guid, specs);
            if (kind is not ("gcd" or "ogcd"))
                continue;
            if (!BardActions.TryFindByCanonicalId((uint)ability.Guid, out _))
                continue;
            var isGcd = string.Equals(kind, "gcd", StringComparison.Ordinal);
            if (isGcd)
                gcdCount++;
            trace.Add(new EpisodeTrace(item.RelativeMs(meta.StartTime), (uint)ability.Guid, isGcd));
        }

        // 事件流按时间升序，但同刻多发的顺序取决于上传端；按 (时刻, id) 排一次，两次读同一份数据才逐位相同。
        trace.Sort(static (left, right) =>
            left.AtMs != right.AtMs ? left.AtMs.CompareTo(right.AtMs) : left.ActionId.CompareTo(right.ActionId));
        return trace;
    }

    // 正常 GCD 间隔的样本数、中位数与"范围外的间隔"个数。中位数只在有样本时有意义。
    private static int GcdIntervals(IReadOnlyList<long> gcdTimes, out long median, out int longIntervals)
    {
        var samples = new List<long>(gcdTimes.Count);
        longIntervals = 0;
        for (var index = 1; index < gcdTimes.Count; index++)
        {
            var gap = gcdTimes[index] - gcdTimes[index - 1];
            if (gap <= 0)
                continue;
            if (gap is < MinGcdIntervalMs or > MaxGcdIntervalMs)
            {
                longIntervals++;
                continue;
            }

            samples.Add(gap);
        }

        if (samples.Count == 0)
        {
            median = 0L;
            return 0;
        }

        samples.Sort();
        median = samples.Count % 2 == 1
            ? samples[samples.Count / 2]
            : (samples[(samples.Count / 2) - 1] + samples[samples.Count / 2]) / 2;
        return samples.Count;
    }

    // 本场出现在事件里的 boss actor（按 id 升序）。**必须按"出现过"再筛一次**：`actors.json` 是整份报告的，
    // 一份报告里的其它 boss（别的 fight）从不出现，把它们算进来会让"全部可选中"永远成立、停手恒 0。
    private static List<long> BossActors(FflogsCachedDataset dataset)
    {
        var declared = new SortedSet<long>();
        foreach (var actor in dataset.Actors)
        {
            if (string.Equals(actor.SubType, "Boss", StringComparison.Ordinal))
                declared.Add(actor.Id);
        }

        var present = new SortedSet<long>();
        if (declared.Count > 0)
        {
            foreach (var item in dataset.Events)
            {
                if (item.SourceId is { } source && declared.Contains(source))
                    present.Add(source);
                if (item.TargetId is { } target && declared.Contains(target))
                    present.Add(target);
            }
        }

        return [.. present];
    }

    // 没有任何 boss 可选中的区间。第一个 targetabilityupdate 之前按"可选中"处理；
    // 有 0 没有 1 的（开区间）收到战斗结束，并让调用方记一条 openEnded 读数。
    private static List<BardReferenceKpiSpan> UntargetableWindows(
        IReadOnlyList<FflogsEvent> events,
        IReadOnlyList<long> bosses,
        long fightStart,
        long duration,
        out int openEnded)
    {
        openEnded = 0;
        var windows = new List<BardReferenceKpiSpan>();
        if (bosses.Count == 0)
            return windows;

        var states = new bool[bosses.Count];
        Array.Fill(states, true);
        var targetableCount = bosses.Count;
        long? startedAt = null;
        foreach (var item in events)
        {
            if (!string.Equals(item.Type, FflogsEventType.TargetabilityUpdate, StringComparison.Ordinal))
                continue;
            if (item.Targetable is not { } flag)
                continue;
            var actor = item.TargetId ?? item.SourceId;
            if (actor is not { } id)
                continue;
            var index = IndexOfBoss(bosses, id);
            if (index < 0)
                continue;

            var targetable = flag != 0;
            if (states[index] == targetable)
                continue;
            states[index] = targetable;
            targetableCount += targetable ? 1 : -1;
            var relative = item.RelativeMs(fightStart);
            if (targetableCount == 0)
            {
                startedAt ??= relative;
            }
            else if (startedAt is { } from)
            {
                AddSpan(windows, from, relative, duration);
                startedAt = null;
            }
        }

        if (startedAt is { } open)
        {
            AddSpan(windows, open, duration, duration);
            openEnded = 1;
        }

        return Merge(windows);
    }

    // boss 表只有几个元素，线性查找比建索引更省事（每条 targetabilityupdate 一次）。
    private static int IndexOfBoss(IReadOnlyList<long> bosses, long actorId)
    {
        for (var index = 0; index < bosses.Count; index++)
        {
            if (bosses[index] == actorId)
                return index;
        }

        return -1;
    }

    // 区间里有没有诗人的 GCD。GCD 时刻升序，二分查找即可（区间内至少一发就算"能打"）。
    private static bool ContainsGcd(IReadOnlyList<long> gcdTimes, in BardReferenceKpiSpan window)
    {
        var low = 0;
        var high = gcdTimes.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (gcdTimes[middle] < window.StartMs)
                low = middle + 1;
            else
                high = middle;
        }

        return low < gcdTimes.Count && gcdTimes[low] < window.EndMs;
    }

    // 把区间对到 100 ms 网格上再合并：起点向下取整、终点向上取整（宁多算不少算），
    // 相邻 / 重叠的段合并——帧是 100 ms 一格，零碎段会让 ForcedIdleMs 的差分抖。
    private static List<BardReferenceKpiSpan> Quantize(IReadOnlyList<BardReferenceKpiSpan> spans, long duration)
    {
        var aligned = new List<BardReferenceKpiSpan>(spans.Count);
        for (var index = 0; index < spans.Count; index++)
        {
            var span = spans[index];
            var start = Math.Max(0L, span.StartMs / 100 * 100);
            var end = Math.Min(duration, ((span.EndMs + 99) / 100) * 100);
            if (end <= start)
                continue;
            aligned.Add(new BardReferenceKpiSpan(start, end));
        }

        return Merge(aligned);
    }

    // 某个动作在轨迹里的施放时刻（升序）。爆发 buff 的投影差要用它当锚。
    private static List<long> CastTimes(IReadOnlyList<EpisodeTrace> trace, BardAction action)
    {
        var canonical = BardActions.Of(action).CanonicalId;
        var times = new List<long>();
        for (var index = 0; index < trace.Count; index++)
        {
            if (trace[index].ActionId == canonical)
                times.Add(trace[index].AtMs);
        }

        return times;
    }

    // buff 施加事件相对触发它的 cast 的中位投影差（毫秒）。只取 |lag| ≤ 1500 ms 的样本；
    // 样本 < 3 时返回 0（不猜），由读数里的 samples 说明为什么没校正。
    private static long ReadBurstLag(
        IReadOnlyList<FflogsEvent> events,
        long fightStart,
        int bard,
        long statusGuid,
        IReadOnlyList<long> castTimes,
        out int samples)
    {
        samples = 0;
        if (castTimes.Count == 0)
            return 0L;

        var lags = new List<long>();
        foreach (var item in events)
        {
            if (item.Ability is not { } ability || ability.Guid != statusGuid)
                continue;
            if (item.TargetId != bard)
                continue;
            if (!string.Equals(item.Type, FflogsEventType.ApplyBuff, StringComparison.Ordinal)
                && !string.Equals(item.Type, FflogsEventType.RefreshBuff, StringComparison.Ordinal))
            {
                continue;
            }

            var atMs = item.RelativeMs(fightStart);
            var previous = LastAtOrBefore(castTimes, atMs);
            if (previous is not { } castAtMs)
                continue;
            var lag = atMs - castAtMs;
            if (lag is < -MinBurstLagMs or > MinBurstLagMs)
                continue;
            lags.Add(lag);
        }

        samples = lags.Count;
        if (samples < MinBurstLagSamples)
            return 0L;
        lags.Sort();
        return samples % 2 == 1 ? lags[samples / 2] : (lags[(samples / 2) - 1] + lags[samples / 2]) / 2;
    }

    // 升序时刻表里 <= atMs 的最后一个（没有时 null）。
    private static long? LastAtOrBefore(IReadOnlyList<long> times, long atMs)
    {
        var low = 0;
        var high = times.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (times[middle] <= atMs)
                low = middle + 1;
            else
                high = middle;
        }

        return low == 0 ? null : times[low - 1];
    }

    // 自身 buff 的覆盖段：apply / refresh 开段、removebuff 收口；没有 removebuff 时按 duration 到期。
    // `lagMs` 是本 buff 的"施加事件相对触发 cast"的中位投影差：整段前后一起平移，
    // 让窗口边界回到 cast 的时钟上（GCD 用的是 cast 时刻，不校正就会多算窗内一发）。
    private static List<BardReferenceKpiSpan> ReadSelfBuff(
        IReadOnlyList<FflogsEvent> events,
        long fightStart,
        int bard,
        long statusGuid,
        long fallbackDurationMs,
        long duration,
        long lagMs,
        out int fallbackCount)
    {
        var raw = new List<BardReferenceKpiSpan>();
        fallbackCount = 0;
        var isOpen = false;
        var openStart = 0L;
        var openEnd = 0L;
        foreach (var item in events)
        {
            if (item.Ability is not { } ability || ability.Guid != statusGuid)
                continue;
            if (item.TargetId != bard)
                continue;

            if (string.Equals(item.Type, FflogsEventType.ApplyBuff, StringComparison.Ordinal)
                || string.Equals(item.Type, FflogsEventType.RefreshBuff, StringComparison.Ordinal))
            {
                var atMs = item.RelativeMs(fightStart);
                if (isOpen)
                    AddSpan(raw, openStart - lagMs, Math.Min(openEnd, atMs) - lagMs, duration);
                var length = item.Duration is > 0 ? item.Duration.Value : fallbackDurationMs;
                if (item.Duration is not > 0)
                    fallbackCount++;
                isOpen = true;
                openStart = atMs;
                openEnd = atMs + length;
                continue;
            }

            if (!string.Equals(item.Type, FflogsEventType.RemoveBuff, StringComparison.Ordinal) || !isOpen)
                continue;
            AddSpan(raw, openStart - lagMs, item.RelativeMs(fightStart) - lagMs, duration);
            isOpen = false;
        }

        if (isOpen)
            AddSpan(raw, openStart - lagMs, Math.Min(openEnd, duration) - lagMs, duration);
        return Merge(raw);
    }

    // DoT 的覆盖段：对象必须是本场的 boss，按 actor 分开存。每次 apply / refresh 都是一段**新的**施加
    // （按自己的 duration 走到期，不被下一次刷新截断——截断会让"刷新前还剩多少"恒等于 100 ms，
    // 裁剪变假 0；**也不夹到战斗结束**：最后 45 s 里的刷新要能被看见，覆盖率那边自己会夹）。
    // `removedebuff` 只把**当前那一段**提前收口。每段附带自己的快照倍率（取自这段的跳伤 `multiplier`）。
    private static SortedDictionary<long, List<BardReferenceKpiDotSpan>> ReadDotSpansByActor(
        IReadOnlyList<FflogsEvent> events,
        long fightStart,
        int bard,
        IReadOnlyList<long> bosses,
        long statusGuid,
        out int fallbackCount,
        out int snapshotFallbacks)
    {
        var byActor = new SortedDictionary<long, List<BardReferenceKpiDotSpan>>();
        fallbackCount = 0;
        snapshotFallbacks = 0;
        if (bosses.Count == 0)
            return byActor;

        var bossSet = new HashSet<long>(bosses);
        var open = new Dictionary<long, int>();
        var rawSpans = new Dictionary<long, List<BardReferenceKpiSpan>>();
        foreach (var item in events)
        {
            if (item.Ability is not { } ability || ability.Guid != statusGuid)
                continue;
            if (item.SourceId != bard)
                continue;
            if (item.TargetId is not { } target || !bossSet.Contains(target))
                continue;

            if (string.Equals(item.Type, FflogsEventType.ApplyDebuff, StringComparison.Ordinal)
                || string.Equals(item.Type, FflogsEventType.RefreshDebuff, StringComparison.Ordinal))
            {
                var atMs = item.RelativeMs(fightStart);
                var length = item.Duration is > 0 ? item.Duration.Value : BardKpiDotConstants.DotDurationMs;
                if (item.Duration is not > 0)
                    fallbackCount++;
                if (!rawSpans.TryGetValue(target, out var spans))
                {
                    spans = [];
                    rawSpans[target] = spans;
                }

                spans.Add(new BardReferenceKpiSpan(Math.Max(0L, atMs), Math.Max(0L, atMs + length)));
                open[target] = spans.Count - 1;
                continue;
            }

            if (!string.Equals(item.Type, FflogsEventType.RemoveDebuff, StringComparison.Ordinal)
                || !open.TryGetValue(target, out var current))
            {
                continue;
            }

            var spansOfTarget = rawSpans[target];
            var span = spansOfTarget[current];
            var removedAt = Math.Min(span.EndMs, item.RelativeMs(fightStart));
            spansOfTarget[current] = span with { EndMs = Math.Max(span.StartMs, removedAt) };
            open.Remove(target);
        }

        // 跳伤：同一条 DoT、同一个目标上的 `damage` 事件带 `multiplier`。同一段内恒定，切段点与 apply 对齐，
        // 所以它是快照倍率；取 [施加, 施加+3 s] 内的中位数（优先），否则整段中位数，再否则 1.0 并计数。
        var ticks = ReadDotTicks(events, fightStart, bard, statusGuid, bossSet);
        foreach (var pair in rawSpans)
        {
            List<(long AtMs, float Multiplier)>? actorTicks = null;
            ticks.TryGetValue(pair.Key, out actorTicks);
            var spans = pair.Value;
            spans.RemoveAll(static span => !span.IsValid);
            spans.Sort(static (left, right) => left.StartMs != right.StartMs
                ? left.StartMs.CompareTo(right.StartMs)
                : left.EndMs.CompareTo(right.EndMs));
            var dots = new List<BardReferenceKpiDotSpan>(spans.Count);
            for (var index = 0; index < spans.Count; index++)
            {
                var multiplier = SnapshotMultiplier(actorTicks, spans[index], out var fallback);
                if (fallback)
                    snapshotFallbacks++;
                dots.Add(new BardReferenceKpiDotSpan(spans[index], multiplier));
            }

            byActor[pair.Key] = dots;
        }

        return byActor;
    }

    // 一条 DoT 在每个目标上的跳伤：`damage` 的 `multiplier`（取不到倍率的跳伤不进表）。
    private static Dictionary<long, List<(long AtMs, float Multiplier)>> ReadDotTicks(
        IReadOnlyList<FflogsEvent> events,
        long fightStart,
        int bard,
        long statusGuid,
        IReadOnlySet<long> bosses)
    {
        var ticks = new Dictionary<long, List<(long AtMs, float Multiplier)>>();
        foreach (var item in events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Damage, StringComparison.Ordinal)
                && !string.Equals(item.Type, FflogsEventType.CalculatedDamage, StringComparison.Ordinal))
            {
                continue;
            }

            if (item.Ability is not { } ability || ability.Guid != statusGuid)
                continue;
            if (item.SourceId != bard)
                continue;
            if (item.TargetId is not { } target || !bosses.Contains(target))
                continue;
            if (item.Multiplier is not { } multiplier || !double.IsFinite(multiplier) || multiplier <= 0d)
                continue;

            if (!ticks.TryGetValue(target, out var list))
            {
                list = [];
                ticks[target] = list;
            }

            list.Add((item.RelativeMs(fightStart), (float)multiplier));
        }

        foreach (var list in ticks.Values)
            list.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        return ticks;
    }

    // 一段施加的快照倍率：优先取施加后 3 秒内的跳伤中位数，其次整段中位数，都没有则 1.0（fallback = true）。
    private static float SnapshotMultiplier(
        List<(long AtMs, float Multiplier)>? ticks,
        in BardReferenceKpiSpan span,
        out bool fallback)
    {
        fallback = false;
        if (ticks is null || ticks.Count == 0)
        {
            fallback = true;
            return 1f;
        }

        var early = new List<float>();
        var all = new List<float>();
        for (var index = 0; index < ticks.Count; index++)
        {
            var tick = ticks[index];
            if (tick.AtMs < span.StartMs || tick.AtMs >= span.EndMs)
                continue;
            all.Add(tick.Multiplier);
            if (tick.AtMs < span.StartMs + DotTickMs)
                early.Add(tick.Multiplier);
        }

        var source = early.Count > 0 ? early : all;
        if (source.Count == 0)
        {
            fallback = true;
            return 1f;
        }

        source.Sort();
        return source.Count % 2 == 1
            ? source[source.Count / 2]
            : (source[(source.Count / 2) - 1] + source[source.Count / 2]) / 2f;
    }

    // 主目标 = 施加次数最多的那个 boss（并列取 id 小的；`SortedDictionary` 的枚举顺序就是升序）。
    // 帧上的 DoT 剩余只跟它：世界的帧行也只带当前目标，双目标交替续 DoT 不能算成提前刷新。
    private static List<BardReferenceKpiDotSpan> PrimarySpans(
        SortedDictionary<long, List<BardReferenceKpiDotSpan>> byActor,
        out long bossActorId)
    {
        bossActorId = 0L;
        var best = -1;
        foreach (var pair in byActor)
        {
            if (pair.Value.Count <= best)
                continue;
            best = pair.Value.Count;
            bossActorId = pair.Key;
        }

        var primary = new List<BardReferenceKpiDotSpan>();
        if (bossActorId != 0L && byActor.TryGetValue(bossActorId, out var spans))
            primary.AddRange(spans);
        return primary;
    }

    // DoT 覆盖率：Σ(覆盖跳数 × tick 威力) / Σ(理论满跳 × tick 威力)，跳数 = floor(毫秒 / 3 000)。
    // 分子与分母都扣**不可选中**的并集（boss 不在时 DoT 也不可能跳）：只扣被迫空转会把
    // "boss 撤退、诗人在打 adds" 那段算成漏挂。可折算时长不足一跳时返回 0 并记读数。
    private static double DotUptime(
        long duration,
        long untargetableMs,
        long causticCoveredMs,
        long stormCoveredMs,
        out int maxTicks,
        out int causticTicks,
        out int stormTicks)
    {
        maxTicks = (int)(Math.Max(0L, duration - untargetableMs) / DotTickMs);
        causticTicks = (int)(causticCoveredMs / DotTickMs);
        stormTicks = (int)(stormCoveredMs / DotTickMs);
        if (maxTicks <= 0)
            return 0d;

        var numerator = (causticTicks * (double)BardDotValuation.CausticTickPotency)
                        + (stormTicks * (double)BardDotValuation.StormTickPotency);
        var denominator = maxTicks
                          * ((double)BardDotValuation.CausticTickPotency + BardDotValuation.StormTickPotency);
        return denominator <= 0d ? 0d : numerator / denominator;
    }

    // 覆盖毫秒 = 所有 boss 上各段的**并集**长度（多目标时"任一 boss 身上有"只算一次），
    // 再减去**不可选中**段（boss 不在时那段覆盖不算数）。两边的段都已按起点升序、互不重叠。
    private static long CoveredMs(
        SortedDictionary<long, List<BardReferenceKpiDotSpan>> byActor,
        long duration,
        IReadOnlyList<BardReferenceKpiSpan> untargetable)
    {
        var all = new List<BardReferenceKpiSpan>();
        foreach (var spans in byActor.Values)
        {
            for (var index = 0; index < spans.Count; index++)
                all.Add(spans[index].Span);
        }
        if (all.Count == 0)
            return 0L;
        all.Sort(static (left, right) => left.StartMs != right.StartMs
            ? left.StartMs.CompareTo(right.StartMs)
            : left.EndMs.CompareTo(right.EndMs));

        var union = new List<BardReferenceKpiSpan>(all.Count);
        for (var index = 0; index < all.Count; index++)
        {
            var span = all[index];
            var start = Math.Max(0L, span.StartMs);
            var end = Math.Min(duration, span.EndMs);
            if (end <= start)
                continue;
            if (union.Count == 0 || start > union[^1].EndMs)
            {
                union.Add(new BardReferenceKpiSpan(start, end));
                continue;
            }

            if (end > union[^1].EndMs)
                union[^1] = union[^1] with { EndMs = end };
        }

        var total = 0L;
        for (var index = 0; index < union.Count; index++)
            total += union[index].LengthMs;
        total -= OverlapMs(union, untargetable);
        return Math.Max(0L, total);
    }

    // 两个互不重叠、按起点升序的段列表的交集长度（two-pointer）。
    private static long OverlapMs(
        IReadOnlyList<BardReferenceKpiSpan> left,
        IReadOnlyList<BardReferenceKpiSpan> right)
    {
        var total = 0L;
        var i = 0;
        var j = 0;
        while (i < left.Count && j < right.Count)
        {
            var start = Math.Max(left[i].StartMs, right[j].StartMs);
            var end = Math.Min(left[i].EndMs, right[j].EndMs);
            if (end > start)
                total += end - start;
            if (left[i].EndMs < right[j].EndMs)
                i++;
            else
                j++;
        }

        return total;
    }

    // 诗人自己的死亡事件：与 v2 导入同一判据（target 或 source 是诗人）。
    private static int CountBardDeaths(IReadOnlyList<FflogsEvent> events, int bard)
    {
        var count = 0;
        foreach (var item in events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Death, StringComparison.Ordinal))
                continue;
            if (item.TargetId != bard && item.SourceId != bard)
                continue;
            count++;
        }

        return count;
    }

    // 加入一段：裁到 [0, duration]，零长度 / 反向段直接丢。
    private static void AddSpan(List<BardReferenceKpiSpan> spans, long startMs, long endMs, long duration)
    {
        var start = Math.Max(0L, startMs);
        var end = Math.Min(duration, endMs);
        if (end <= start)
            return;
        spans.Add(new BardReferenceKpiSpan(start, end));
    }

    // 按起点排序后合并重叠 / 相邻段（相邻合并是为了让 Contains 不出现"两段之间掉一毫秒"的假间隙）。
    private static List<BardReferenceKpiSpan> Merge(List<BardReferenceKpiSpan> spans)
    {
        if (spans.Count < 2)
            return spans;

        spans.Sort(static (left, right) => left.StartMs != right.StartMs
            ? left.StartMs.CompareTo(right.StartMs)
            : left.EndMs.CompareTo(right.EndMs));
        var merged = new List<BardReferenceKpiSpan>(spans.Count);
        for (var index = 0; index < spans.Count; index++)
        {
            var span = spans[index];
            if (merged.Count == 0 || span.StartMs > merged[^1].EndMs)
            {
                merged.Add(span);
                continue;
            }

            if (span.EndMs > merged[^1].EndMs)
                merged[^1] = merged[^1] with { EndMs = span.EndMs };
        }

        return merged;
    }
}
