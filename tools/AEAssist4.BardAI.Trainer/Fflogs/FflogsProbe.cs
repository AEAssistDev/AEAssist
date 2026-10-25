using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 探针：一份已经下载的数据集，回答计划 §6 的未知项。**它不推导脚本、不改数据**，只把
/// "这份数据里到底有什么"摊开——因为现在唯一不可接受的做法是**猜**：猜 gauge 的 id、
/// 猜诗心的节拍相位、猜鹰眼和辉煌箭对不对得上，三者错了都不会报错，只会产出一份看起来正常的
/// 错误脚本。
/// </summary>
public static class FflogsProbe
{
    /// <summary>三首歌的自身状态 id（与模拟器 `SimulatedActionSpec.cs` 同一套数）。</summary>
    private const long WanderersMinuetStatus = 2216;    private const long MagesBalladStatus = 2217;

    private const long ArmysPaeonStatus = 2218;

    /// <summary>鹰眼：**运气**，是脚本真正要装的那一条。</summary>
    private const long HawksEyeStatus = 3861;

    /// <summary>共鸣箭可用：确定性的后果（前面打出了绝峰箭），只做断言。</summary>
    private const long ResonantArrowReadyStatus = 3862;

    /// <summary>光明神的最终乐章层数：同样是确定性的后果。</summary>
    private const long FinaleStacksStatus = 3863;

    /// <summary>爆破箭可用：同样是确定性的后果。</summary>
    private const long BlastArrowReadyStatus = 2692;

    private const long RefulgentArrow = 7_409;

    private const long Shadowbite = 16_494;

    private const long DotTickIntervalMs = 3_000;

    private static readonly (long StatusId, string Name)[] Watched =
    [
        (HawksEyeStatus, "HawksEye"),
        (WanderersMinuetStatus, "WanderersMinuet"),
        (MagesBalladStatus, "MagesBallad"),
        (ArmysPaeonStatus, "ArmysPaeon"),
        (ResonantArrowReadyStatus, "ResonantArrowReady"),
        (FinaleStacksStatus, "FinaleStacks"),
        (BlastArrowReadyStatus, "BlastArrowReady")
    ];

    /// <summary>分析一份数据集。</summary>
    public static FflogsProbeReport Analyze(FflogsCachedDataset dataset, int bardActorId)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        var startTime = dataset.Meta.StartTime;
        var types = new Dictionary<string, int>(StringComparer.Ordinal);
        var gaugeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var gaugeSamples = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var phaseCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var applies = new Dictionary<long, int>();
        var removes = new Dictionary<long, int>();
        var firstApply = new Dictionary<long, long>();
        var bardDamage = 0;
        var refulgents = 0;
        var barrageCasts = 0;
        var shadowbites = 0;
        var dotTicks = new List<long>();

        for (var index = 0; index < dataset.Events.Count; index++)
        {
            var item = dataset.Events[index];
            var type = item.Type ?? "(none)";
            types[type] = types.TryGetValue(type, out var typeCount) ? typeCount + 1 : 1;

            var relative = item.RelativeMs(startTime);

            if (string.Equals(type, FflogsEventType.GaugeUpdate, StringComparison.Ordinal))
            {
                var gaugeId = item.GaugeId ?? "(null)";
                gaugeCounts[gaugeId] = gaugeCounts.TryGetValue(gaugeId, out var gaugeCount) ? gaugeCount + 1 : 1;
                if (!gaugeSamples.TryGetValue(gaugeId, out var samples))
                {
                    samples = [];
                    gaugeSamples[gaugeId] = samples;
                }

                if (samples.Count < 3)
                {
                    samples.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}ms data1={1} data2={2} data3={3} data4={4}",
                        relative, item.Data1 ?? "-", item.Data2 ?? "-", item.Data3 ?? "-", item.Data4 ?? "-"));
                }
            }

            if (item.Ability is not { } ability)
                continue;

            var isApply = string.Equals(type, FflogsEventType.ApplyBuff, StringComparison.Ordinal)
                || string.Equals(type, FflogsEventType.RefreshBuff, StringComparison.Ordinal)
                || string.Equals(type, FflogsEventType.ApplyBuffStack, StringComparison.Ordinal);
            var isRemove = string.Equals(type, FflogsEventType.RemoveBuff, StringComparison.Ordinal)
                || string.Equals(type, FflogsEventType.RemoveBuffStack, StringComparison.Ordinal);

            // **状态 id 在事件里带 +1000000 的偏移**（3861 → 1003861）。第一次实测时按裸 id 找，
            // 于是"鹰眼一次都没出现"——那不是数据没有，是查错了键。这里统一折回裸 id 再入账。
            var statusGuid = ability.Guid >= FflogsV2Gauge.StatusIdOffset
                ? ability.Guid - FflogsV2Gauge.StatusIdOffset
                : ability.Guid;

            if (isApply)
            {
                applies[statusGuid] = applies.TryGetValue(statusGuid, out var applyCount) ? applyCount + 1 : 1;
                if (!firstApply.ContainsKey(statusGuid))
                    firstApply[statusGuid] = relative;
            }
            else if (isRemove)
            {
                removes[statusGuid] = removes.TryGetValue(statusGuid, out var removeCount) ? removeCount + 1 : 1;
            }

            if (string.Equals(type, FflogsEventType.Cast, StringComparison.Ordinal) && item.SourceId == bardActorId)
            {
                if (ability.Guid == RefulgentArrow)
                    refulgents++;
                else if (ability.Guid == Shadowbite)
                    shadowbites++;
                else if (ability.Guid == FflogsV2Importer.Barrage)
                    barrageCasts++;
            }

            if (string.Equals(type, FflogsEventType.Damage, StringComparison.Ordinal) && item.SourceId == bardActorId)
            {
                bardDamage++;
                // 两条 DoT 的跳伤害：状态 1200（烈毒咬箭）/ 1201（狂风蚀箭）的 +1000000 口径。
                if (statusGuid is 1200 or 1201)
                    dotTicks.Add(relative);
            }
        }

        var watch = new List<FflogsProbeStatus>(Watched.Length);
        foreach (var (statusId, name) in Watched)
            watch.Add(ToStatus(statusId, name, applies, removes, firstApply));

        // 相位直方图只从**DoT 跳伤害**算：`gaugeupdate` 的时刻对 3000 取模量不到节拍相位
        // （实测 106 条均匀铺满 0~2999），会给出一个看起来有分布、其实没有意义的图。
        foreach (var tick in dotTicks)
        {
            var bucket = (tick % DotTickIntervalMs / 10 * 10).ToString(CultureInfo.InvariantCulture) + "ms";
            phaseCounts[bucket] = phaseCounts.TryGetValue(bucket, out var phaseCount) ? phaseCount + 1 : 1;
        }

        var gauges = new List<FflogsProbeGauge>(gaugeCounts.Count);
        foreach (var (gaugeId, count) in gaugeCounts)
            gauges.Add(new FflogsProbeGauge(gaugeId, count, gaugeSamples[gaugeId]));
        gauges.Sort(static (left, right) => right.Events.CompareTo(left.Events));

        // 量谱归属：`data1` 最低字节是**量谱主人的职业 id**，这是"这份 gauge 是不是诗人的"唯一硬判据。
        var gauge = FflogsV2Gauge.TryRead(dataset);
        var dotTickPhase = ModePhase(dotTicks);

        return new FflogsProbeReport
        {
            ReportCode = dataset.Meta.ReportCode,
            FightId = dataset.Meta.FightId,
            Realm = dataset.Meta.Realm,
            BardActorId = bardActorId,
            DurationMs = dataset.Meta.DurationMs,
            EventCount = dataset.Events.Count,
            Types = TopCounts(types, int.MaxValue),
            Gauges = gauges,
            Watch = watch,
            TickPhases = TopCounts(phaseCounts, 6),
            GaugeOwnerJobId = gauge?.OwnerJobId ?? 0,
            GaugeOwnedByBard = gauge is { OwnerIsBard: true },
            DotTickPhaseMs = dotTickPhase,
            RepertoireRollPhaseMs = gauge?.RollPhaseMs ?? -1,
            Findings = Findings(dataset, gauges, gauge, watch, refulgents + shadowbites, barrageCasts, bardDamage, dotTickPhase)
        };
    }

    /// <summary>打印用的多行文本（英文：控制台输出不写中文文案）。</summary>
    public static IReadOnlyList<string> Describe(FflogsProbeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var lines = new List<string>
        {
            string.Format(
                CultureInfo.InvariantCulture,
                "probe report={0} fight={1} realm={2} actor={3} duration={4:N0}ms events={5:N0}",
                report.ReportCode, report.FightId, report.Realm, report.BardActorId, report.DurationMs, report.EventCount),
            "event types:"
        };

        foreach (var item in report.Types)
            lines.Add(string.Format(CultureInfo.InvariantCulture, "  {0,-18} {1,8:N0}", item.Label, item.Count));

        lines.Add("gauges:");
        if (report.Gauges.Count == 0)
            lines.Add("  (none)");
        foreach (var gauge in report.Gauges)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture, "  {0,-24} {1,8:N0}", gauge.GaugeId, gauge.Events));
            foreach (var sample in gauge.Samples)
                lines.Add("      " + sample);
        }

        lines.Add("watched statuses:");
        foreach (var item in report.Watch)
        {
            lines.Add(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,-22} id={1,-6} apply={2,5:N0} remove={3,5:N0} first={4}",
                item.Name,
                item.StatusId,
                item.Applies,
                item.Removes,
                item.FirstRelativeMs is { } first ? first.ToString("N0", CultureInfo.InvariantCulture) + "ms" : "-"));
        }

        lines.Add("dot tick phases (DoT tick damage timestamp mod 3000):");
        if (report.TickPhases.Count == 0)
            lines.Add("  (none)");
        foreach (var item in report.TickPhases)
            lines.Add(string.Format(CultureInfo.InvariantCulture, "  {0,-10} {1,8:N0}", item.Label, item.Count));

        lines.Add("gauge ownership / 3s clocks:");
        lines.Add(string.Format(
            CultureInfo.InvariantCulture,
            "  ownerJob={0} bardOwned={1} dotTickPhase={2}ms repertoireRollPhase={3}ms",
            report.GaugeOwnerJobId,
            report.GaugeOwnedByBard,
            report.DotTickPhaseMs.ToString("N0", CultureInfo.InvariantCulture),
            report.RepertoireRollPhaseMs.ToString("N0", CultureInfo.InvariantCulture)));

        lines.Add("findings:");
        foreach (var finding in report.Findings)
            lines.Add("  - " + finding);

        return lines;
    }

    private static FflogsProbeStatus ToStatus(
        long statusId,
        string name,
        Dictionary<long, int> applies,
        Dictionary<long, int> removes,
        Dictionary<long, long> firstApply) =>
        new(
            statusId,
            name,
            applies.TryGetValue(statusId, out var applyCount) ? applyCount : 0,
            removes.TryGetValue(statusId, out var removeCount) ? removeCount : 0,
            firstApply.TryGetValue(statusId, out var first) ? first : null);

    private static List<FflogsProbeCount> TopCounts(Dictionary<string, int> counts, int take)
    {
        var list = new List<FflogsProbeCount>(counts.Count);
        foreach (var (label, count) in counts)
            list.Add(new FflogsProbeCount(label, count));

        list.Sort(static (left, right) => right.Count.CompareTo(left.Count));
        return take < list.Count ? list.GetRange(0, take) : list;
    }

    // 3 秒节拍相位：把一堆时刻对 3000 取模，取出现最多的 10ms 桶（并列取小的，确定性）。
    private static long ModePhase(IReadOnlyList<long> times)
    {
        if (times.Count == 0)
            return -1;

        var buckets = new SortedDictionary<long, int>();
        foreach (var time in times)
        {
            var bucket = time % 3_000 / 10;
            buckets.TryGetValue(bucket, out var count);
            buckets[bucket] = count + 1;
        }

        var best = -1L;
        var bestCount = 0;
        foreach (var (bucket, count) in buckets)
        {
            if (count > bestCount)
            {
                best = bucket;
                bestCount = count;
            }
        }

        return best * 10;
    }

    private static List<string> Findings(
        FflogsCachedDataset dataset,
        IReadOnlyList<FflogsProbeGauge> gauges,
        FflogsV2Gauge? gauge,
        IReadOnlyList<FflogsProbeStatus> watch,
        int refulgentCasts,
        int barrageCasts,
        int bardDamage,
        long dotTickPhase)
    {
        var findings = new List<string>();

        var repertoireGauge = gauges.FirstOrDefault(static item =>
            item.GaugeId.Contains("repertoire", StringComparison.OrdinalIgnoreCase));
        if (gauges.Count == 0)
        {
            findings.Add(
                "No gaugeupdate events in the default event stream. Repertoire cannot be read this way; " +
                "the next attempt is dataType: Resources (classResources) for the bard actor.");
        }
        else if (repertoireGauge is not null)
        {
            findings.Add(
                $"Repertoire gauge found: gaugeID=\"{repertoireGauge.GaugeId}\" events={repertoireGauge.Events}. " +
                "This is the exact per-tick source the script needs; pass --gauge-id with this value.");
        }
        else if (gauge is { OwnerIsBard: true })
        {
            findings.Add(
                $"Gauge \"{gauge.GaugeId}\" belongs to the bard (job 23 in data1 low byte): the song mask " +
                "(data3 high byte) and Repertoire (data2 byte 1) ARE readable here. fflogs-v2-import reads both.");
        }
        else if (gauge is not null)
        {
            findings.Add(
                $"Gauge \"{gauge.GaugeId}\" belongs to job {gauge.OwnerJobId}, i.e. the report uploader, NOT the " +
                "bard (23): the stream carries no song or Repertoire field for the parse subject. Repertoire must " +
                "stay derived; Hawk's Eye is still exact(buff).");
        }
        else
        {
            findings.Add(
                $"Gauge events exist ({gauges.Count} distinct gauge ids) but their payload cannot be decoded. " +
                "Check data1/data3 are hex strings.");
        }

        var hawksEye = watch.First(static item => item.StatusId == HawksEyeStatus);
        findings.Add(hawksEye.Applies == 0
            ? "No applybuff for Hawks Eye (status 3861 / ability 1003861). The hawks-eye script would fall back " +
              "to the derived path."
            : $"Hawks Eye applies={hawksEye.Applies}, Refulgent/Shadowbite casts={refulgentCasts}, " +
              $"Barrage casts={barrageCasts}: " +
              (Math.Abs(hawksEye.Applies - (refulgentCasts - barrageCasts)) <= 1
                  ? "Hawk's Eye plus Barrage covers every proc-consuming cast, so the buff is the exact grant source."
                  : "they do NOT line up even after subtracting Barrage; inspect whether a proc expired unused."));

        findings.Add(
            "Status ids in events carry a +1000000 offset (Hawk's Eye 3861 is ability 1003861, DoT statuses " +
            "1200/1201 are 1001200/1001201). Watching the bare id finds nothing.");

        findings.Add(dotTickPhase < 0
            ? "No DoT tick damage events for the bard actor: the global 3s DoT phase cannot be measured here."
            : $"DoT tick damage phase = {dotTickPhase}ms relative to the fight start (mod 3000, jitter about 20ms).");
        if (gauge is { OwnerIsBard: true })
        {
            findings.Add(
                $"Repertoire roll phase = {gauge.RollPhaseMs}ms from the gauge 3s countdown. It is NOT the same " +
                "clock as the DoT tick damage phase; the world uses one clock for both.");
        }

        findings.Add(bardDamage == 0
            ? "No damage events for the bard actor: pass --actor with the right actor id."
            : $"Bard damage events={bardDamage} (usable for the per-hit potency cross-check).");

        findings.Add(dataset.Events.Count == 0
            ? "Dataset is empty; check the fight id and the realm."
            : $"Dataset spans {dataset.Meta.DurationMs:N0}ms with {dataset.Events.Count:N0} events.");

        return findings;
    }
}
