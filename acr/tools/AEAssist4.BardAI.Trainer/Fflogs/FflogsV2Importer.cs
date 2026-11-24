using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一份已缓存的 v2 数据集归一成 <see cref="FflogsReferenceSequence"/>（与 `FflogsSequenceImporter` 同形），
/// 同时逐项写证据等级：动作 = `exact(cast)`，鹰眼 = `exact(buff)`（id 加 1000000），
/// 诗心/歌 = `exact(gauge)` 且量谱主人必须是 `meta.BardActorId`，否则退回 `derived` / `cast`。
/// 不猜：缺 `gaugeupdate`、主人对不上、字段解不出，都如实写进读数。
/// </summary>
public static class FflogsV2Importer
{
    /// <summary>纷乱箭：与鹰眼共用同一条"辉煌箭/影噬箭可用"proc，所以鹰眼发数 = 消费者 − 纷乱箭。</summary>
    public const uint Barrage = 107;

    /// <summary>自动攻击（"Shot"）：缓存的 `cast` 流里有、参考序列里没有；不剔掉会虚增不可重放动作。</summary>
    public const uint AutoAttack = 8;

    /// <summary>一首歌最长 45 秒（量谱 `data1` 高 16 位初值也是 45000）。</summary>
    public const long SongSpanMs = 45_000;

    /// <summary>导入一份数据集。数据退化（没有事件、没有诗人的 cast）当场抛，不静默产出空序列。</summary>
    public static FflogsV2Import Import(FflogsCachedDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        var meta = dataset.Meta;
        var bard = meta.BardActorId;
        if (bard <= 0)
            throw new InvalidDataException(
                $"Dataset {meta.ReportCode} f{meta.FightId} has no bardActorId; run with --actor=<id>.");
        if (dataset.Events.Count == 0)
            throw new InvalidDataException($"Dataset {meta.ReportCode} f{meta.FightId} has no events.");

        var specs = FflogsSequenceImporter.SpecTable();
        var casts = ReadCasts(dataset);
        if (casts.Count == 0)
            throw new InvalidDataException(
                $"Dataset {meta.ReportCode} f{meta.FightId} has no cast events for actor {bard}.");

        var autoAttacks = casts.RemoveAll(static cast => cast.Id == AutoAttack);
        if (casts.Count == 0)
            throw new InvalidDataException(
                $"Dataset {meta.ReportCode} f{meta.FightId} only carries auto-attacks for actor {bard}.");

        var bossActorId = FflogsSequenceImporter.ComputeBossActorId([.. casts.ConvertAll(static cast => cast.Target)], bard);
        var actions = new List<FflogsReferenceSequence.ActionRow>(casts.Count);
        var gcd = 0;
        var ogcd = 0;
        var item = 0;
        var unknown = 0;
        var procCasts = 0;
        var barrageCasts = 0;
        var songs = new List<(long T, string Song)>();
        foreach (var cast in casts)
        {
            var (kind, mapped) = FflogsSequenceImporter.Classify(cast.Id, specs);
            switch (kind)
            {
                case "gcd": gcd++; break;
                case "ogcd": ogcd++; break;
                case "item": item++; break;
                default: unknown++; break;
            }

            if (cast.Id is ProcScriptDeriver.RefulgentArrow or ProcScriptDeriver.Shadowbite)
                procCasts++;
            if (cast.Id == Barrage)
                barrageCasts++;
            if (SongName(cast.Id) is { Length: > 0 } song)
                songs.Add((cast.T, song));

            actions.Add(new FflogsReferenceSequence.ActionRow
            {
                T = cast.T,
                Id = cast.Id,
                Name = cast.Name,
                Kind = kind,
                Mapped = mapped,
                Target = FflogsSequenceImporter.ClassifyTarget(cast.Target, bard, bossActorId, BossActors(dataset)),
                ActorTarget = cast.Target ?? 0,
            });
        }

        var hawksEye = ReadHawksEye(dataset);
        var dotTicks = ReadDotTicks(dataset, bard);
        var deaths = ReadDeaths(dataset, bard);
        var player = string.Empty;
        foreach (var actor in dataset.Actors)
        {
            if (actor.Id == bard)
                player = actor.Name ?? string.Empty;
        }

        var sequence = new FflogsReferenceSequence
        {
            // v2 通道不排名次：0 = "这份数据不是从榜上按名次取的"。
            Rank = 0,
            Player = player,
            Server = string.Empty,
            Patch = 0,
            ReportId = meta.ReportCode,
            FightId = meta.FightId,
            BardActorId = bard,
            BossActorId = bossActorId,
            ADps = 0,
            RDps = 0,
            DurationMs = meta.DurationMs,
            // 老缓存没有 `kill` 键（null）：当 false 处理，不猜成击杀。
            Kill = meta.Kill ?? false,
            Actions = actions,
            DowntimeWindows = [],
            Deaths = deaths,
        };

        var gauge = FflogsV2Gauge.TryRead(dataset);
        // 量谱归属过两道：`data1` 低字节 = 23，且主人就是这份 parse 的诗人（同报告可能有两个 23 号）。
        var ownedGauge = gauge is { OwnerIsBard: true } candidate && GaugeOwnerIsParsedBard(dataset, bard)
            ? candidate
            : null;
        var repertoireFromGauge = ownedGauge is not null;
        var readings = new List<FflogsV2Reading>
        {
            new(
                "actions",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "casts={0} gcd={1} ogcd={2} item={3} unknown={4} songs={5} autoAttacksExcluded={6}",
                    actions.Count, gcd, ogcd, item, unknown, songs.Count, autoAttacks),
                FflogsV2Evidence.ExactCast),
            new(
                "hawks-eye",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "applies={0} refulgent+shadowbite={1} barrage={2} delta={3}",
                    hawksEye.Count, procCasts, barrageCasts, procCasts - barrageCasts - hawksEye.Count),
                FflogsV2Evidence.ExactBuff),
        };

        if (gauge is not null)
        {
            readings.Add(new FflogsV2Reading(
                "gauge-owner",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "gaugeID={0} samples={1} ownerJob={2} bardOwned={3} parsedBardOwner={4}",
                    gauge.GaugeId, gauge.Samples.Count, gauge.OwnerJobId, gauge.OwnerIsBard, ownedGauge is not null),

                gauge.Samples.Count > 0 ? FflogsV2Evidence.ExactGauge : FflogsV2Evidence.Derived));
        }
        else
        {
            // 解不出样本时这一行只是"缺什么"的记录，不能标 `exact(gauge)`。
            readings.Add(new FflogsV2Reading(
                "gauge-owner",
                "no decodable gaugeupdate events in this dataset; gauge-derived fields are unavailable",
                FflogsV2Evidence.Derived));
        }

        if (ownedGauge is not null)
        {
            readings.Add(new FflogsV2Reading(
                "repertoire",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "grants={0} samples={1} dotTicks={2} sampleOffset={3}ms songs={4} placement=derived(slot)",
                    GrantAnchors(ownedGauge).Count,
                    ownedGauge.Samples.Count,
                    dotTicks.Count,
                    SampleOffsetMs(ownedGauge, dotTicks),
                    songs.Count),
                FflogsV2Evidence.ExactGauge));
            readings.Add(new FflogsV2Reading(
                "song",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "maskMatches={0}/{1} from the gauge song field; casts agree",
                    MaskMatches(ownedGauge, songs), ownedGauge.Samples.Count),
                FflogsV2Evidence.ExactGauge));
        }
        else
        {
            var owner = gauge is null
                ? "no gauge"
                : gauge.OwnerIsBard
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "gauge owner is not meta.BardActorId ({0})", bard)
                    : string.Format(CultureInfo.InvariantCulture, "gauge belongs to job {0}", gauge.OwnerJobId);
            readings.Add(new FflogsV2Reading(
                "repertoire",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "assumption={0} reason={1}; script falls back to the derived path",
                    ProcScriptDeriver.RepertoireAssumption, owner),
                FflogsV2Evidence.Derived));
            readings.Add(new FflogsV2Reading(
                "song",
                string.Format(CultureInfo.InvariantCulture, "songs={0} from casts; no song field usable ({1})", songs.Count, owner),
                FflogsV2Evidence.ExactCast));
        }

        return new FflogsV2Import
        {
            Sequence = sequence,
            Readings = readings,
            Gauge = gauge,
            HawksEyeAtMs = hawksEye,
            DotTickAtMs = dotTicks,
            HawksEyeApplies = hawksEye.Count,
            ProcCasts = procCasts,
            BarrageCasts = barrageCasts,
            Songs = songs.Count,
            RepertoireFromGauge = repertoireFromGauge,
        };
    }

    /// <summary>
    /// `actors.json` 里 `subType == "Boss"` 的全部 actor id，供 `ClassifyTarget` 认出第二个 boss。
    /// 空集 = 看过了没有 Boss（非众数敌对目标归 `party`）；`null` = 没有 actor 表的旧调用方。
    /// </summary>
    private static IReadOnlySet<long>? BossActors(FflogsCachedDataset dataset)
    {
        var ids = new HashSet<long>();
        var sawActor = false;
        foreach (var actor in dataset.Actors)
        {
            sawActor = true;
            if (string.Equals(actor.SubType, "Boss", StringComparison.Ordinal))
                ids.Add(actor.Id);
        }

        return sawActor ? ids : null;
    }

    /// <summary>
    /// 量谱主人是不是这份 parse 的诗人：`data1` 低字节只证明"某个 23 号职业拥有它"，
    /// 还要求 actor 表里只有一个 23 号且 id 就是 `meta.BardActorId`。职业 id 在 `gameID` 或 `subType` 都认。
    /// </summary>
    private static bool GaugeOwnerIsParsedBard(FflogsCachedDataset dataset, int bardActorId)
    {
        var count = 0;
        var id = 0L;
        foreach (var actor in dataset.Actors)
        {
            if (actor.GameId != FflogsV2Gauge.BardJobId
                && !string.Equals(actor.SubType, "Bard", StringComparison.Ordinal))
                continue;
            count++;
            id = actor.Id;
        }

        return count == 1 && id == bardActorId;
    }

    /// <summary>诗心发放时刻：量谱层数比上一条样本大的那一刻（PP 清零后的回升也算）。</summary>
    public static List<long> GrantAnchors(FflogsV2Gauge gauge)
    {
        ArgumentNullException.ThrowIfNull(gauge);
        var anchors = new List<long>();
        for (var index = 1; index < gauge.Samples.Count; index++)
        {
            if (gauge.Samples[index].Repertoire > gauge.Samples[index - 1].Repertoire)
                anchors.Add(gauge.Samples[index].RelativeMs);
        }

        return anchors;
    }

    /// <summary>
    /// 发放样本相对前一条 DoT 跳伤害的中位偏移（毫秒；样本不足为 -1）。中位约 1600ms、0~3000ms 都有：
    /// 量谱快照不在跳节拍上，所以发数是读数、落点只能推。
    /// </summary>
    public static long SampleOffsetMs(FflogsV2Gauge gauge, IReadOnlyList<long> dotTicks)
    {
        ArgumentNullException.ThrowIfNull(gauge);
        ArgumentNullException.ThrowIfNull(dotTicks);
        if (dotTicks.Count == 0)
            return -1;

        var offsets = new List<long>();
        foreach (var anchor in GrantAnchors(gauge))
        {
            var previous = -1L;
            foreach (var tick in dotTicks)
            {
                if (tick <= anchor)
                    previous = tick;
                else
                    break;
            }

            if (previous >= 0)
                offsets.Add(anchor - previous);
        }

        if (offsets.Count == 0)
            return -1;

        offsets.Sort();
        return offsets[offsets.Count / 2];
    }

    private static List<(long T, long Id, string Name, long? Target)> ReadCasts(FflogsCachedDataset dataset)
    {
        var start = dataset.Meta.StartTime;
        var bard = dataset.Meta.BardActorId;
        var casts = new List<(long T, long Id, string Name, long? Target)>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Cast, StringComparison.Ordinal) || item.SourceId != bard)
                continue;
            if (item.Ability is not { } ability || ability.Guid <= 0)
                continue;
            casts.Add((item.RelativeMs(start), ability.Guid, ability.Name ?? string.Empty, item.TargetId));
        }

        casts.Sort(static (left, right) => left.T.CompareTo(right.T));
        return casts;
    }

    private static List<long> ReadHawksEye(FflogsCachedDataset dataset)
    {
        var start = dataset.Meta.StartTime;
        var bard = dataset.Meta.BardActorId;
        var applies = new List<long>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.ApplyBuff, StringComparison.Ordinal)
                && !string.Equals(item.Type, FflogsEventType.RefreshBuff, StringComparison.Ordinal))
                continue;
            if (item.SourceId != bard)
                continue;
            if (item.TargetId is { } target && target != bard)
                continue;
            if (!FflogsV2Gauge.IsStatus(item.Ability, 3_861))
                continue;
            applies.Add(item.RelativeMs(start));
        }

        applies.Sort();
        return applies;
    }

    // 两条 DoT 的跳伤害（状态 1200/1201）：同拍事件相差 0~100ms，相邻 1 秒内合并成一拍，
    // 不合并跳数会翻倍、脚本槽号也跟着翻倍。
    private static List<long> ReadDotTicks(FflogsCachedDataset dataset, int bard)
    {
        var start = dataset.Meta.StartTime;
        var raw = new List<long>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Damage, StringComparison.Ordinal) || item.SourceId != bard)
                continue;
            if (!FflogsV2Gauge.IsStatus(item.Ability, 1_201) && !FflogsV2Gauge.IsStatus(item.Ability, 1_200))
                continue;
            raw.Add(item.RelativeMs(start));
        }

        raw.Sort();
        var ticks = new List<long>(raw.Count);
        foreach (var time in raw)
        {
            if (ticks.Count > 0 && time - ticks[^1] < 1_000)
                continue;
            ticks.Add(time);
        }

        return ticks;
    }

    private static List<FflogsParseFile.Death> ReadDeaths(FflogsCachedDataset dataset, int bard)
    {
        var start = dataset.Meta.StartTime;
        var deaths = new List<FflogsParseFile.Death>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Death, StringComparison.Ordinal))
                continue;
            if (item.TargetId != bard && item.SourceId != bard)
                continue;
            deaths.Add(new FflogsParseFile.Death { T = item.RelativeMs(start) });
        }

        return deaths;
    }

    private static string SongName(long actionId) => actionId switch
    {
        ProcScriptDeriver.WanderersMinuet => "WanderersMinuet",
        ProcScriptDeriver.MagesBallad => "MagesBallad",
        ProcScriptDeriver.ArmysPaeon => "ArmysPaeon",
        _ => string.Empty,
    };

    // 量谱歌掩码与 cast 序列逐样本对照：对不上的条数直接暴露"掩码不是歌"这种错读。
    private static int MaskMatches(FflogsV2Gauge gauge, IReadOnlyList<(long T, string Song)> songs)
    {
        if (songs.Count == 0)
            return 0;

        var matches = 0;
        var current = -1;
        foreach (var sample in gauge.Samples)
        {
            while (current + 1 < songs.Count && songs[current + 1].T <= sample.RelativeMs)
                current++;
            if (current < 0)
                continue;
            if (string.Equals(sample.Song, songs[current].Song, StringComparison.Ordinal))
                matches++;
        }

        return matches;
    }
}
