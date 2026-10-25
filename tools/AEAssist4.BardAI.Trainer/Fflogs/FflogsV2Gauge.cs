using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份数据集里的 `gaugeupdate` 流，**已经解码成可读字段**（2026-10-22 实测，见
/// `artifacts/reports/fflogs-v2/a5-findings.md`）。
///
/// 三条硬事实决定这个类型长什么样：
///   1. **一个报告只有一份量谱，而且它属于"上传者"，不一定属于诗人**。6 份实测里 4 份的上传者是
///      枪刃/武僧/黑骑/学者。所以 `data1` 最低字节先读出**职业 id**（37 = 枪刃、20 = 武僧、23 = 诗人），
///      它就是"这份量谱是谁的"的判据 —— 比"事件密度像不像诗人"可靠得多。
///   2. `gaugeID` 是**按报告分配的**不透明串（同一报告 CN/www 一致，不同报告不同），不能写死。
///      一份报告里还**可能有多个** `gaugeID`（上传者与队友各一份），只能取"出现次数最多的那个"，
///      并且**只保留这个 id 的样本**：先定 id 再解码，否则别的量谱会混进 `OwnerJobId` 与发放锚点。
///   3. 诗人量谱的四个 data 字段是**按位打包**的，逐字段语义只在诗人自己上传时才有意义：
///      `data1 = (歌剩余毫秒 &lt;&lt; 16) | 职业 id`、`data2 = (灵魂之声 &lt;&lt; 24) | (诗心 &lt;&lt; 16) | 3 秒节拍剩余`、
///      `data3 = (歌掩码 &lt;&lt; 8) | 未解字段`、`data4 = 0`。
///      **歌掩码低半字节**就是 xivanalysis 那套 `0x5 贤者 / 0xA 军神 / 0xF 放浪神 / 0xC 不在唱`；
///      高位的 0x10/0x20/0x40 只在换歌那一两秒内出现，语义未定。
/// </summary>
public sealed class FflogsV2Gauge
{
    /// <summary>诗人（Bard）的 `classJob` id。</summary>
    public const int BardJobId = 23;

    /// <summary>
    /// 状态 id 在 FFLogs 事件里的偏移：`applybuff` 的 `ability.guid` 是**状态 id + 1000000**
    /// （鹰眼 3861 → 1003861，战斗之声 141 → 1000141，DoT 状态 1200/1201 → 1001200/1001201）。
    /// </summary>
    public const int StatusIdOffset = 1_000_000;

    /// <summary>诗人全局诗心判定节拍（毫秒）：`data2` 低 16 位是这条节拍的倒计时。</summary>
    public const int RollIntervalMs = 3_000;

    /// <summary>一首歌的满时长（毫秒）：`data1` 高 16 位在唱歌那一刻正好是它。</summary>
    public const int SongFullMs = 45_000;

    // 相位取整粒度：实测同一份数据里推出来的节拍时刻抖动可达 50ms，还有个别样本迟到几百毫秒，
    // 所以 10ms 桶会把真相位切碎（众数落到噪声上）；100ms 桶之后众数稳定。
    private const int PhaseBucketMs = 100;

    private FflogsV2Gauge(string gaugeId, IReadOnlyList<Sample> samples, int events)
    {
        GaugeId = gaugeId;
        Samples = samples;
        Events = events;
    }

    /// <summary>这份数据里的 `gaugeID` 原文（按报告变，不能跨报告硬编码）。</summary>
    public string GaugeId { get; }

    /// <summary>按时间升序的样本，**只含被选中的 <see cref="GaugeId"/>**（同一时刻多条时保持原始顺序）。</summary>
    public IReadOnlyList<Sample> Samples { get; }

    /// <summary>这份数据里 `gaugeupdate` 事件的总条数（含其他 `gaugeID` 与解不出的样本）。</summary>
    public int Events { get; }

    /// <summary>量谱主人的职业 id（`data1` 最低字节；多值时取出现最多的那个）。</summary>
    public int OwnerJobId => Mode(Samples, static sample => sample.JobId);

    /// <summary>
    /// 量谱主人的职业是不是诗人（`data1` 最低字节 = 23）。这**不等于**"它是这份 parse 的诗人"：
    /// 同一份报告里可能有两个诗人，还得对 actor 表（见 `FflogsV2Importer`）。不是诗人时，
    /// `Repertoire`/`SoulVoice` 一个字都不能读。
    /// </summary>
    public bool OwnerIsBard => OwnerJobId == BardJobId;

    /// <summary>
    /// 诗心**发放时刻**在 3 秒节拍上的相位（0 ~ 2999 毫秒）。只有 <see cref="OwnerIsBard"/> 为真时才有意义；
    /// 取不到返回 -1。**只做诊断**：样本时刻带客户端日志抖动（相邻发放间隔稳定 ~2990ms，但整体相位不可靠），
    /// 逐跳落点因此不靠这条相位，见 `FflogsV2ProcScript`。
    ///
    /// 估计方法：**发放时刻**（诗心层数或灵魂之声比上一条样本大）才是真正的节拍时刻，先取它们的相位众数；
    /// 样本不足时才退回量谱里那条 3 秒倒计时。倒计时单用不可靠：同一份数据里它会给出第二个
    /// 更"高频"的相位（实测 1860ms 比真相位 1300ms 还多）。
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

    /// <summary>
    /// 读一份数据集的量谱流；**一条 `gaugeupdate` 都没有时返回 null**（"没有"和"有但不认识"必须分得开）。
    /// </summary>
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
    /// 一条解码后的量谱样本。**只在诗人自己上传时**后四个字段可信；其余职业只有
    /// <see cref="JobId"/> 有实证。
    /// </summary>
    /// <param name="RelativeMs">相对战斗起点的毫秒。</param>
    /// <param name="JobId">量谱主人的职业 id（`data1` 最低字节）。</param>
    /// <param name="SongRemainingMs">当前歌剩余毫秒（唱歌那一刻是 45000，随后递减）。</param>
    /// <param name="SoulVoice">灵魂之声 0~100。</param>
    /// <param name="Repertoire">诗心层数（放浪神 0~3、军神 0~4、贤者恒 0）。</param>
    /// <param name="RollRemainingMs">3 秒诗心判定节拍的剩余毫秒。</param>
    /// <param name="SongMask">歌掩码（低半字节 0x5/0xA/0xF/0xC）。</param>
    /// <param name="Tail">`data3` 最低字节：只观测到在 Radiant Finale 那一发从 0 变 1 再变 3，语义未定。</param>
    /// <param name="Data4">`data4` 原值：实测恒 0。</param>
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

        /// <summary>`data3` 最低字节（语义未定）。</summary>
        public int Tail { get; init; }

        /// <summary>`data4` 原值（实测恒 0）。</summary>
        public long Data4 { get; init; }

        /// <summary>这一条样本对应的歌名（ASCII）；认不出是空串。</summary>
        public string Song => SongOf(SongMask);
    }
}
