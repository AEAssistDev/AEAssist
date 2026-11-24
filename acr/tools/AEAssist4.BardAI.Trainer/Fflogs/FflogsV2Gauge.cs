using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份数据集里的 `gaugeupdate` 流，已解码成可读字段：`data1` 低字节 = 职业 id（23 = 诗人），
/// `data1` 高 16 位 = 歌剩余毫秒，`data2 = 灵魂之声 &lt;&lt; 24 | 诗心 &lt;&lt; 16 | 3 秒节拍剩余`，
/// `data3 = 歌掩码 &lt;&lt; 8 | 未解字段`（低半字节 0x5 贤者 / 0xA 军神 / 0xF 放浪神 / 0xC 不在唱），`data4 = 0`。
/// `gaugeID` 按报告分配，一份报告可能有多个，只取出现最多的那个，且先定 id 再解码。
/// </summary>
public sealed class FflogsV2Gauge
{
    /// <summary>诗人（Bard）的 `classJob` id。</summary>
    public const int BardJobId = 23;

    /// <summary>状态 id 在事件里的偏移：`applybuff` 的 `ability.guid` 是状态 id + 1000000（鹰眼 3861 → 1003861）。</summary>
    public const int StatusIdOffset = 1_000_000;

    /// <summary>诗人全局诗心判定节拍（毫秒）：`data2` 低 16 位是这条节拍的倒计时。</summary>
    public const int RollIntervalMs = 3_000;

    // 相位取整粒度：实测节拍时刻的抖动可达几十毫秒，10ms 桶会把真相位切碎，100ms 桶的众数才稳定。
    private const int PhaseBucketMs = 100;

    private FflogsV2Gauge(string gaugeId, IReadOnlyList<Sample> samples, int events)
    {
        GaugeId = gaugeId;
        Samples = samples;
        Events = events;
    }

    /// <summary>这份数据里的 `gaugeID` 原文（按报告变，不能跨报告硬编码）。</summary>
    public string GaugeId { get; }

    /// <summary>按时间升序的样本，只含被选中的 <see cref="GaugeId"/>（同一时刻多条时保持原始顺序）。</summary>
    public IReadOnlyList<Sample> Samples { get; }

    /// <summary>这份数据里 `gaugeupdate` 事件的总条数（含其他 `gaugeID` 与解不出的样本）。</summary>
    public int Events { get; }

    /// <summary>量谱主人的职业 id（`data1` 最低字节；多值时取出现最多的那个）。</summary>
    public int OwnerJobId => Mode(Samples, static sample => sample.JobId);

    /// <summary>
    /// 量谱主人是不是诗人（`data1` 最低字节 = 23）。这不等于"它是这份 parse 的诗人"（同一报告可能有两个诗人，
    /// 还得对 actor 表）；不是诗人时 `Repertoire` / `SoulVoice` 一个字都不能读。
    /// </summary>
    public bool OwnerIsBard => OwnerJobId == BardJobId;

    /// <summary>
    /// 诗心发放时刻在 3 秒节拍上的相位（0 ~ 2999 毫秒），取不到返回 -1；只在 <see cref="OwnerIsBard"/> 时才有意义。
    /// 只做诊断，逐跳落点不靠它（见 `FflogsV2ProcScript`）。发放时刻先取相位众数，样本不足才退回量谱的 3 秒倒计时。
    /// </summary>
    public long RollPhaseMs
    {
        get
        {
            if (!OwnerIsBard || Samples.Count < 2)
                return -1;

            var anchors = new List<long>(Samples.Count);
            for (var index = 1; index < Samples.Count; index++)
            {
                var previous = Samples[index - 1];
                var current = Samples[index];
                if (current.Repertoire > previous.Repertoire || current.SoulVoice > previous.SoulVoice)
                    anchors.Add(current.RelativeMs);
            }

            var phase = ModePhase(anchors);
            if (phase >= 0)
                return phase;

            var derived = new List<long>(Samples.Count);
            foreach (var sample in Samples)
            {
                if (sample.RollRemainingMs <= 0 || sample.RollRemainingMs > RollIntervalMs)
                    continue;
                var tick = sample.RelativeMs - (RollIntervalMs - sample.RollRemainingMs);
                if (tick >= 0)
                    derived.Add(tick);
            }

            return ModePhase(derived);
        }
    }

    /// <summary>把一串"节拍时刻"折成相位：对 3000 取模、按 100ms 分桶取众数（并列取小的）。</summary>
    public static long ModePhase(IReadOnlyList<long> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (times.Count == 0)
            return -1;

        var buckets = new SortedDictionary<long, int>();
        foreach (var time in times)
        {
            var bucket = time % RollIntervalMs / PhaseBucketMs;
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

        return best * PhaseBucketMs;
    }

    /// <summary>读数据集的量谱流；一条 `gaugeupdate` 都没有时返回 null（"没有"与"有但不认识"必须分得开）。</summary>
    public static FflogsV2Gauge? TryRead(FflogsCachedDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        var startTime = dataset.Meta.StartTime;
        var gaugeIds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var events = 0;
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.GaugeUpdate, StringComparison.Ordinal))
                continue;

            events++;
            var gaugeId = item.GaugeId ?? string.Empty;
            gaugeIds.TryGetValue(gaugeId, out var gaugeCount);
            gaugeIds[gaugeId] = gaugeCount + 1;
        }

        if (events == 0)
            return null;

        // 取出现最多的那个 id；并列取字典序小的（确定性）。
        var chosen = string.Empty;
        var chosenCount = -1;
        foreach (var (gaugeId, count) in gaugeIds)
        {
            if (count > chosenCount)
            {
                chosen = gaugeId;
                chosenCount = count;
            }
        }

        // 第二遍只解码被选中的 id。先定 id 再解码，别的量谱才进不了 `OwnerJobId`、发放锚点与相位。
        var samples = new List<Sample>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.GaugeUpdate, StringComparison.Ordinal))
                continue;
            if (!string.Equals(item.GaugeId ?? string.Empty, chosen, StringComparison.Ordinal))
                continue;
            if (TryDecode(item, startTime, out var sample))
                samples.Add(sample);
        }

        samples.Sort(static (left, right) => left.RelativeMs.CompareTo(right.RelativeMs));
        return new FflogsV2Gauge(chosen, samples, events);
    }

    /// <summary>解一条 `gaugeupdate`。字段缺/不是十六进制时返回 false，而不是抛。</summary>
    public static bool TryDecode(FflogsEvent item, long startTime, out Sample sample)
    {
        ArgumentNullException.ThrowIfNull(item);

        sample = default!;
        if (!TryParseHex(item.Data1, out var data1) || !TryParseHex(item.Data2, out var data2))
            return false;
        TryParseHex(item.Data3, out var data3);
        TryParseHex(item.Data4, out var data4);

        sample = new Sample
        {
            RelativeMs = item.RelativeMs(startTime),
            JobId = (int)(data1 & 0xFF),
            SongRemainingMs = (int)((data1 >> 16) & 0xFFFF),
            SoulVoice = (int)((data2 >> 24) & 0xFF),
            Repertoire = (int)((data2 >> 16) & 0xFF),
            RollRemainingMs = (int)(data2 & 0xFFFF),
            SongMask = (int)((data3 >> 8) & 0xFF),
            Tail = (int)(data3 & 0xFF),
            Data4 = data4,
        };

        return true;
    }

    /// <summary>歌掩码 → 歌名（ASCII，控制台/报告都直接打印）。不在唱或认不出时返回空串。</summary>
    public static string SongOf(int songMask) => (songMask & 0x0F) switch
    {
        0x05 => "MagesBallad",
        0x0A => "ArmysPaeon",
        0x0F => "WanderersMinuet",
        _ => string.Empty,
    };

    /// <summary>歌名 → 诗人量谱对该歌的诗心上限（贤者不显示层数，因此是 0）。</summary>
    public static int MaxRepertoireOf(string song) => song switch
    {
        "WanderersMinuet" => 3,
        "ArmysPaeon" => 4,
        _ => 0,
    };

    /// <summary>状态 id 的两种写法：原文与 FFLogs 的 `+1000000` 口径。</summary>
    public static bool IsStatus(FflogsAbility? ability, int statusId) =>
        ability is { } value && (value.Guid == statusId || value.Guid == statusId + (long)StatusIdOffset);

    private static bool TryParseHex(string? text, out long value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text))
            return false;

        return long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static int Mode(IReadOnlyList<Sample> samples, Func<Sample, int> selector)
    {
        if (samples.Count == 0)
            return 0;

        var counts = new SortedDictionary<int, int>();
        foreach (var sample in samples)
        {
            var key = selector(sample);
            counts.TryGetValue(key, out var count);
            counts[key] = count + 1;
        }

        var best = 0;
        var bestCount = -1;
        foreach (var (key, count) in counts)
        {
            if (count > bestCount)
            {
                best = key;
                bestCount = count;
            }
        }

        return best;
    }

    /// <summary>
    /// 一条解码后的量谱样本。只在诗人自己上传时后四个字段可信；其余职业只有 <see cref="JobId"/> 有实证。
    /// SoulVoice 0~100；Repertoire 放浪神 0~3、军神 0~4、贤者恒 0；`Tail` 只在 Radiant Finale 那一发动过，语义未定。
    /// </summary>
    public sealed record Sample
    {
        /// <summary>相对战斗起点的毫秒。</summary>
        public long RelativeMs { get; init; }

        /// <summary>量谱主人的职业 id。</summary>
        public int JobId { get; init; }

        /// <summary>当前歌剩余毫秒。</summary>
        public int SongRemainingMs { get; init; }

        /// <summary>灵魂之声 0~100。</summary>
        public int SoulVoice { get; init; }

        /// <summary>诗心层数。</summary>
        public int Repertoire { get; init; }

        /// <summary>3 秒诗心判定节拍的剩余毫秒。</summary>
        public int RollRemainingMs { get; init; }

        /// <summary>歌掩码。</summary>
        public int SongMask { get; init; }

        public int Tail { get; init; }

        public long Data4 { get; init; }

        /// <summary>这一条样本对应的歌名（ASCII）；认不出是空串。</summary>
        public string Song => SongOf(SongMask);
    }
}
