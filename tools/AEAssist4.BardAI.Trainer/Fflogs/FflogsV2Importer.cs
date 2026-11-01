using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一份**已缓存的 v2 数据集**归一成训练器既有的参考循环形状（<see cref="FflogsReferenceSequence"/>，
/// 与 `FflogsSequenceImporter` 的行**完全同形**，所以重放/评测/草稿一行都不用改），同时把每条读数
/// 的证据等级写成 <see cref="FflogsV2Reading"/>。
///
/// 与 v1 导入的分工：v1 只吃 `casts`，v2 多出 `applybuff` / `damage` / `gaugeupdate`。
/// 三者能钉住的东西不一样，所以这里**逐项标等级**而不是给整份数据一个总等级：
///   * 动作序列 = `exact(cast)`；
///   * 鹰眼 = `exact(buff)`（状态 id 要加 1000000，见 <see cref="FflogsV2Gauge.StatusIdOffset"/>）；
///   * 诗心/歌掩码 = `exact(gauge)`，**但只有量谱属于诗人自己时**：`data1` 低字节 = 23 只证明
///     "某个 23 号职业的角色拥有它"，还必须**这个角色就是 `meta.BardActorId`**（报告里唯一的 23 号
///     职业 actor 且 id 对得上）；
///   * 量谱属于别人（或 actor 表对不上）时诗心退回 `derived`（`repertoire:full`，与 v1 同一条假设），
///     歌改从 `cast` 读。
///
/// **不猜**：这份数据没有 `gaugeupdate`、量谱主人不是诗人（`data1` 最低字节 ≠ 23）、量谱的主人对不上
/// `meta.BardActorId`、或字段解不出来，都如实写进读数，而不是产出一份看起来正常的空脚本。
/// </summary>
public static class FflogsV2Importer
{
    /// <summary>纷乱箭：与鹰眼共用同一条"辉煌箭/影噬箭可用"proc，所以鹰眼发数 = 消费者 − 纷乱箭。</summary>
    public const uint Barrage = 107;

    /// <summary>
    /// 自动攻击（"Shot"）。**v2 的 `cast` 流里混着它，v1 的 `casts` 里没有**：
    /// 同一条 parse（rank 1）v1 是 290 条，v2 原始 418 条，差 128 条正好是自动攻击。
    /// 不剔掉的话重放会把它记成 130 条不可重放动作，提交率的账直接失真。
    /// </summary>
    public const uint AutoAttack = 8;

    /// <summary>一首歌最长 45 秒（`data1` 高 16 位的初值也是 45000，两边互相印证）。</summary>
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
        // 量谱归属要过两道：`data1` 低字节 = 23（量谱是诗人的），以及**这份量谱的主人就是这份 parse 的诗人**。
        // 第二道不能省：同一份报告里可能有两个 23 号职业，`OwnerIsBard` 只证明"某个诗人"拥有它。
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
                // 有事件但一条都解不出来时，这一行同样只是"缺什么"的记录。
                gauge.Samples.Count > 0 ? FflogsV2Evidence.ExactGauge : FflogsV2Evidence.Derived));
        }
        else
        {
            // 一条都没解码出来时这一行只能算"缺什么"的记录，不能标 `exact(gauge)`。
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
    /// `actors.json` 里 `subType == "Boss"` 的全部 actor id。
    ///
    /// <para>
    /// 存在的理由：计划 §5.6 把"日志的 `party` 分不出第二 boss 与小怪"记成双目标重放的前置问题，
    /// 但**那份清单一直都在**（`FidelityLogEvents.ReadBossActors` 早就在读它）。这里把它接进
    /// `ClassifyTarget`，让参考序列自己就能说出"这一发打在第二个 boss 上"。
    /// 实测 m2s 21 份 parse 的 8303 次施法里，另外那个 boss 占 27.7 %——不是噪声。
    /// </para>
    /// <para>
    /// 空集与 `null` 的区别：空集 = "看过了，没有 Boss"（此时 `ClassifyTarget` 会把所有非众数
    /// 敌对目标归 `party`，这是对的）；`null` 只用于**没有 actor 表**的旧调用方。
    /// </para>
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
    /// 量谱的主人是不是**这份 parse 的诗人**。`data1` 低字节只说明"某个 23 号职业的角色拥有它"，
    /// 所以还要求 actor 表里只有一个 23 号职业，且它的 id 就是 `meta.BardActorId`。
    ///
    /// 实测 v2 的玩家 `gameID` 是 1000000 + actor id、职业写在 `subType`（"Bard"）；而类型注释与合成
    /// 数据把职业 id 放在 `gameID`，所以两种写法都认。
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

    /// <summary>
    /// 诗心**发放时刻**（量谱里层数比上一条样本大的那一刻；PP 清零之后的回升也算一次）。
    /// 这是"发了几层"的读数；"落在第几跳"不是（见 `FflogsV2ProcScript` 的落点说明）。
    /// </summary>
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
    /// 发放样本相对**前一条 DoT 跳伤害**的中位偏移（毫秒；没有足够样本时 -1）。
    /// 实测中位约 1600ms 且 0~3000ms 都有——这就是"发数是读数、落点只能推"的直接原因：
    /// 量谱快照的时刻不在跳节拍上。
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

    // 两条 DoT 的跳伤害：状态 1200（烈毒咬箭）/ 1201（狂风蚀箭）的 +1000000 口径。
    // 两条 DoT 在**同一拍**跳（实测同一跳的两条事件相差 0~100ms），所以相邻 1 秒内的合并成一拍；
    // 不合并的话跳数会翻倍，逐首脚本的槽号也就跟着翻倍。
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

    private static List<FflogsParseFile.Death> ReadDeaths(FflogsCachedDataset dataset, int bard)    {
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
