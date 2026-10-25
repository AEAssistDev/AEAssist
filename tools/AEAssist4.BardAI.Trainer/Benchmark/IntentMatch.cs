using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>爆发窗内 / 窗外：**次读数**（时刻配对）按这两桶分开算；主读数是窗内 ordinal 对齐。</summary>
public enum IntentBucket : byte
{
    /// <summary>这一对 GCD 落在**解析侧**某个爆发窗里。</summary>
    InWindow,
    /// <summary>这一对 GCD 不在解析侧任何爆发窗里。</summary>
    OutOfWindow,
}

/// <summary>一条 GCD 记录：时刻、规范动作 id、意图、是否落在**本侧**的某个爆发窗里。</summary>
public readonly record struct IntentGcd(long AtMs, uint CanonicalId, BardIntent Intent, bool InWindow);

/// <summary>
/// 一侧的读数：这一侧实际打出的 GCD（按时间序）+ 这一侧**自己的**爆发窗起点 + 这次运行/记录的视界。
///
/// 两侧窗口数不同时**如实各报各的**，不强行配对：解析有自己的技能速度与停顿，猛者强击的发数
/// 与我们的本来就可能不一样；把第 n 个窗配给第 n 个窗只会造出一个看起来对得很齐的假读数。
/// 主读数只借**解析侧**的窗当区间：区间相同，窗内的第 k 发才有可比对象。
/// </summary>
public sealed record IntentArm(
    IReadOnlyList<IntentGcd> Gcds,
    IReadOnlyList<long> BurstWindowStarts,
    long DurationMs)
{
    /// <summary>
    /// 策略侧：从一次执行的轨迹构造（只取 GCD，oGCD 不进这张表），窗起点取轨迹里的猛者强击。
    /// <paramref name="horizonMs"/> 之外的发不参与比较（这次 episode 只跑到这条 parse 的时长）。
    /// </summary>
    public static IntentArm FromTrace(IReadOnlyList<EpisodeTrace> trace, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var windows = new List<long>(4);
        var raw = new List<(long AtMs, uint CanonicalId)>(trace.Count);
        foreach (var entry in trace)
        {
            if (entry.AtMs < 0 || entry.AtMs >= horizonMs)
                continue;
            // 爆发窗起点 = 猛者强击的每次施放；它是 oGCD，永远不在这张 GCD 表里。
            if (entry.ActionId == IntentMatch.BurstWindowStartCanonicalId)
                windows.Add(entry.AtMs);
            if (entry.IsGcd)
                raw.Add((entry.AtMs, entry.ActionId));
        }

        return Build(raw, windows, horizonMs);
    }

    /// <summary>
    /// 解析侧：**从记录本身**构造——`parse.Actions` 的记录时刻 + 记录 id，不经过重放。
    ///
    /// 为什么不用 `FflogsReplay.Trace`：那条轨迹是**提交成功**的发，时刻是**世界结算时刻**；
    /// 重放会丢掉约 16 % 的 GCD，丢掉一发就把后面每一对都错位，而且"提交时刻"不是"记录时刻"。
    /// 这条读数问的是"记录里怎么打 vs 我们怎么打"，所以解析臂必须用记录自己的时钟。
    /// 窗起点同样取记录里的猛者强击（id=101）：重放丢一发是"这个世界的这一发没打出来"，
    /// 不是"这位玩家没有开爆发"。
    /// </summary>
    public static IntentArm FromRecordedCasts(FflogsReferenceSequence parse, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var windows = new List<long>(4);
        var raw = new List<(long AtMs, uint CanonicalId)>(parse.Actions.Count);
        foreach (var row in parse.Actions)
        {
            if (row.T < 0 || row.T >= horizonMs)
                continue;
            if (row.Id == IntentMatch.BurstWindowStartCanonicalId)
                windows.Add(row.T);
            // `kind=gcd` 是导入器按技能表判的（表外动作记 item/unknown，不会走到这里）；
            // 记录 id 就是游戏 guid，也是意图表里的那个数。
            if (!string.Equals(row.Kind, "gcd", StringComparison.Ordinal))
                continue;
            if (row.Id <= 0 || row.Id > uint.MaxValue)
                continue;
            raw.Add((row.T, (uint)row.Id));
        }

        return Build(raw, windows, horizonMs);
    }

    private static IntentArm Build(List<(long AtMs, uint CanonicalId)> raw, List<long> windows, long horizonMs)
    {
        raw.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        windows.Sort();
        var gcds = new IntentGcd[raw.Count];
        for (var index = 0; index < raw.Count; index++)
        {
            var (atMs, canonicalId) = raw[index];
            gcds[index] = new IntentGcd(
                atMs, canonicalId, BardIntentClass.Classify(canonicalId), WithinAnyWindow(windows, atMs));
        }

        return new IntentArm(gcds, windows, horizonMs);
    }

    private static bool WithinAnyWindow(IReadOnlyList<long> windows, long atMs)
    {
        foreach (var start in windows)
        {
            if (atMs >= start && atMs < start + IntentMatch.BurstWindowMs)
                return true;
        }

        return false;
    }
}

/// <summary>一对按时刻配上的 GCD（解析侧 / 我们侧）。</summary>
public readonly record struct IntentGcdPair(IntentGcd Parse, IntentGcd Ours);

/// <summary>一次时刻配对的账：配上的对 + 两侧各自剩下的未配对数。</summary>
public sealed record IntentPairingResult(
    IReadOnlyList<IntentGcdPair> Pairs,
    int UnpairedParse,
    int UnpairedOurs);

/// <summary>
/// **次读数**：按时刻配对，|Δt| ≤ 容差，先配最近的一对，每条记录最多用一次。
///
/// 为什么它只能是次读数：时刻配对是**贪心全局最近**，两侧节奏一有累计差，越靠后越配不上，
/// 于是配上的是偏向**战斗前段**的子集（早期窗口多、后期窗口少）。所以窗内比较改走
/// <see cref="IntentMatch.Compare"/> 的 ordinal 对齐；这里只留窗外那部分与"整体时刻配对"的对照数字，
/// 并按窗口序号 / 战斗时间十分位报成对率，让残留偏差**看得见**。
///
/// 容差默认 500 ms（见 <see cref="IntentMatch.PairingToleranceMs"/>）：小于一个 GCD 周期，
/// 又不是逐帧对拍。容差不能靠加宽来救：再宽就会把相邻 GCD 配上。
/// </summary>
public static class IntentPairing
{
    /// <summary>配对。<paramref name="parse"/> 与 <paramref name="ours"/> 都必须按 <see cref="IntentGcd.AtMs"/> 升序。</summary>
    public static IntentPairingResult Pair(
        IReadOnlyList<IntentGcd> parse,
        IReadOnlyList<IntentGcd> ours,
        long toleranceMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(ours);
        ArgumentOutOfRangeException.ThrowIfNegative(toleranceMs);

        // 只枚举落在容差内的候选：两侧都按时间序，游标单调前进，候选数 O(n) 而不是 O(n*m)。
        var candidates = new List<Candidate>(parse.Count * 2);
        var cursor = 0;
        for (var parseIndex = 0; parseIndex < parse.Count; parseIndex++)
        {
            var atMs = parse[parseIndex].AtMs;
            while (cursor < ours.Count && ours[cursor].AtMs < atMs - toleranceMs)
                cursor++;
            for (var ourIndex = cursor; ourIndex < ours.Count && ours[ourIndex].AtMs <= atMs + toleranceMs; ourIndex++)
            {
                candidates.Add(new Candidate(
                    Math.Abs(ours[ourIndex].AtMs - atMs), atMs, ours[ourIndex].AtMs, parseIndex, ourIndex));
            }
        }

        // 最近优先；同距时用时刻与下标兜底，保证同输入逐位同输出（不依赖排序稳定性）。
        candidates.Sort(static (left, right) =>
        {
            var byDelta = left.DeltaMs.CompareTo(right.DeltaMs);
            if (byDelta != 0)
                return byDelta;
            var byParseAt = left.ParseAtMs.CompareTo(right.ParseAtMs);
            if (byParseAt != 0)
                return byParseAt;
            var byOurAt = left.OurAtMs.CompareTo(right.OurAtMs);
            if (byOurAt != 0)
                return byOurAt;
            var byParseIndex = left.ParseIndex.CompareTo(right.ParseIndex);
            return byParseIndex != 0 ? byParseIndex : left.OurIndex.CompareTo(right.OurIndex);
        });

        var parseUsed = new bool[parse.Count];
        var ourUsed = new bool[ours.Count];
        var pairs = new List<IntentGcdPair>(Math.Min(parse.Count, ours.Count));
        foreach (var candidate in candidates)
        {
            if (parseUsed[candidate.ParseIndex] || ourUsed[candidate.OurIndex])
                continue;
            parseUsed[candidate.ParseIndex] = true;
            ourUsed[candidate.OurIndex] = true;
            pairs.Add(new IntentGcdPair(parse[candidate.ParseIndex], ours[candidate.OurIndex]));
        }

        // 输出按解析侧时刻排：桶统计与混淆矩阵都与顺序无关，但报告要能直接对着记录看。
        pairs.Sort(static (left, right) =>
        {
            var byParseAt = left.Parse.AtMs.CompareTo(right.Parse.AtMs);
            return byParseAt != 0 ? byParseAt : left.Ours.AtMs.CompareTo(right.Ours.AtMs);
        });

        var unpairedParse = 0;
        foreach (var used in parseUsed)
        {
            if (!used)
                unpairedParse++;
        }

        var unpairedOurs = 0;
        foreach (var used in ourUsed)
        {
            if (!used)
                unpairedOurs++;
        }

        return new IntentPairingResult(pairs, unpairedParse, unpairedOurs);
    }

    // 候选对：只在构造与排序时存在，"离得最近"就是这么定义的。
    private readonly record struct Candidate(
        long DeltaMs,
        long ParseAtMs,
        long OurAtMs,
        int ParseIndex,
        int OurIndex);
}

/// <summary>
/// 一个桶里的**时刻配对**账：对数、一致数、两侧各自的 Burst 发数，以及这一桶的两侧 GCD 总数
/// （成对率的分母）。
///
/// 分母是 <see cref="Pairs"/>：未配上的 GCD 没有可比对象，进分母就成了"因为没打到所以不一致"。
/// 两个 Burst 占比的分母也是 <see cref="Pairs"/>——配对子集里两侧各有同样多的记录，占比才可比。
/// <see cref="PairedRate"/> 是另一件事：配上数 ÷ 这一桶解析侧的全部 GCD，专门用来看配对漏了多少。
/// </summary>
public sealed record IntentBucketStats(
    int Pairs,
    int Matched,
    int ParseBurst,
    int OurBurst,
    int ParseGcds,
    int OurGcds)
{
    /// <summary>空桶（两侧都没有可配对的 GCD，或者这个桶根本不存在）。</summary>
    public static IntentBucketStats Empty { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>一致率 = 配上且意图相同的对数 ÷ 配对数；配对数 0 时返回 0。</summary>
    public double Agreement => Pairs == 0 ? 0d : (double)Matched / Pairs;

    /// <summary>解析侧：配对子集里 Burst 占全部配对数。</summary>
    public double ParseBurstShare => Pairs == 0 ? 0d : (double)ParseBurst / Pairs;

    /// <summary>我们侧：配对子集里 Burst 占全部配对数。</summary>
    public double OurBurstShare => Pairs == 0 ? 0d : (double)OurBurst / Pairs;

    /// <summary>成对率 = 配对数 ÷ 这一桶解析侧的全部 GCD；分母 0 时返回 0。</summary>
    public double PairedRate => ParseGcds == 0 ? 0d : (double)Pairs / ParseGcds;

    /// <summary>两个桶相加（"全部"那一行）。</summary>
    public static IntentBucketStats operator +(IntentBucketStats left, IntentBucketStats right) => new(
        left.Pairs + right.Pairs,
        left.Matched + right.Matched,
        left.ParseBurst + right.ParseBurst,
        left.OurBurst + right.OurBurst,
        left.ParseGcds + right.ParseGcds,
        left.OurGcds + right.OurGcds);
}

/// <summary>
/// 4x4 混淆矩阵（行 = 解析，列 = 我们）。只数**窗内 ordinal 对齐**的发（主读数）：
/// 两侧数量不等时，多出来的那些没有可比较的对象，数进来会让"行和 = 样本数"不再成立。
/// </summary>
public sealed class IntentConfusion
{
    private readonly int[] _cells;

    /// <summary>空矩阵。</summary>
    public IntentConfusion() => _cells = new int[IntentCount * IntentCount];

    /// <summary>意图顺序（矩阵的行列顺序，与 <see cref="BardIntent"/> 的枚举序一致）。</summary>
    public static IReadOnlyList<BardIntent> Intents { get; } = Enum.GetValues<BardIntent>();

    /// <summary>矩阵边长（今天 4）。</summary>
    public static int IntentCount => BardIntentClass.IntentCount;

    /// <summary>一格：解析意图 <paramref name="parse"/> × 我们的意图 <paramref name="ours"/>。</summary>
    public int Cell(BardIntent parse, BardIntent ours) => _cells[Index(parse, ours)];

    /// <summary>记一对（主读数里 ordinal 对齐成功的一发）。</summary>
    public void Add(BardIntent parse, BardIntent ours) => _cells[Index(parse, ours)]++;

    /// <summary>把另一份矩阵并进来（跨 parse 聚合）。</summary>
    public void Merge(IntentConfusion other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var index = 0; index < _cells.Length; index++)
            _cells[index] += other._cells[index];
    }

    /// <summary>行和 = 这一意图在解析侧被对齐出去的 GCD 数。</summary>
    public int RowSum(BardIntent parse)
    {
        var total = 0;
        for (var column = 0; column < IntentCount; column++)
            total += Cell(parse, Intents[column]);
        return total;
    }

    /// <summary>列和 = 这一意图在我们侧被对齐出去的 GCD 数。</summary>
    public int ColumnSum(BardIntent ours)
    {
        var total = 0;
        for (var row = 0; row < IntentCount; row++)
            total += Cell(Intents[row], ours);
        return total;
    }

    /// <summary>全部对齐对数（= 行和之和 = 列和之和）。</summary>
    public int Total
    {
        get
        {
            var total = 0;
            foreach (var cell in _cells)
                total += cell;
            return total;
        }
    }

    /// <summary>行优先的 16 格（只读；JSON 用）。</summary>
    public IReadOnlyList<int> Cells => _cells;

    private static int Index(BardIntent parse, BardIntent ours) => (int)parse * IntentCount + (int)ours;
}

/// <summary>
/// 四类意图的直方图（顺序 = <see cref="BardIntent"/> 的枚举序）。**分母由使用方说清**：
/// 主读数里解析侧的分母是"解析落在解析窗里的 GCD 数"，我们侧的分母是"我们落在**自己的**窗里的 GCD 数"。
/// 两侧不共用一个分母——两条序列的 GCD 数本来就不相等，混用分母会把"少打几发"读成"意图变了"。
/// </summary>
public sealed record IntentMix(int Filler, int Maintain, int Burst, int Defend)
{
    /// <summary>空直方图。</summary>
    public static IntentMix Empty { get; } = new(0, 0, 0, 0);

    /// <summary>四类合计（也就是占比的分母）。</summary>
    public int Total => Filler + Maintain + Burst + Defend;

    /// <summary>某一类的发数。</summary>
    public int Count(BardIntent intent) => intent switch
    {
        BardIntent.Filler => Filler,
        BardIntent.Maintain => Maintain,
        BardIntent.Burst => Burst,
        BardIntent.Defend => Defend,
        _ => throw new ArgumentOutOfRangeException(nameof(intent), intent, null),
    };

    /// <summary>某一类占本直方图的比例；合计 0 时返回 0（不返回 NaN）。</summary>
    public double Share(BardIntent intent) => Total == 0 ? 0d : (double)Count(intent) / Total;

    /// <summary>两份直方图相加。</summary>
    public static IntentMix operator +(IntentMix left, IntentMix right) => new(
        left.Filler + right.Filler,
        left.Maintain + right.Maintain,
        left.Burst + right.Burst,
        left.Defend + right.Defend);

    /// <summary>按下标集合数四类意图。</summary>
    internal static IntentMix Of(IReadOnlyList<IntentGcd> gcds, IReadOnlyList<int> indices)
    {
        ArgumentNullException.ThrowIfNull(gcds);
        ArgumentNullException.ThrowIfNull(indices);
        var filler = 0;
        var maintain = 0;
        var burst = 0;
        var defend = 0;
        foreach (var index in indices)
        {
            switch (gcds[index].Intent)
            {
                case BardIntent.Filler:
                    filler++;
                    break;
                case BardIntent.Maintain:
                    maintain++;
                    break;
                case BardIntent.Burst:
                    burst++;
                    break;
                case BardIntent.Defend:
                    defend++;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(gcds), gcds[index].Intent, null);
            }
        }

        return new IntentMix(filler, maintain, burst, defend);
    }
}

/// <summary>
/// 一条 parse 的**一个**爆发窗里的账。窗区间**只由解析侧的猛者强击定义**
/// （`[ParseStartMs, ParseStartMs + 20 000)`）：主读数的两条序列都取这个区间里的 GCD。
///
/// 我们侧自己的猛者强击只用来算 <see cref="OurStartMs"/> / <see cref="OffsetMs"/>，以及
/// "我们**自己的**窗里有多少发"（<see cref="OurGcdsInOwnWindow"/>）；**两侧窗口不配对**，
/// 也没有"第 k 个窗对第 k 个窗"这回事——我们只借解析侧的窗当区间。
///
/// <see cref="Offset"/> = 两侧起点差 >= 半发 GCD（<see cref="IntentMatch.OffsetToleranceMs"/>），
/// 或者这次运行根本没有猛者强击。这种窗**不进主读数**，但会在合计里逐个数出来，绝不静默丢。
/// </summary>
public sealed record IntentWindowAlignment(
    int Ordinal,
    long ParseStartMs,
    long? OurStartMs,
    long? OffsetMs,
    int ParseGcds,
    int OurGcdsInParseInterval,
    int OurGcdsInOwnWindow,
    int Lcs,
    int PrefixAligned,
    int PrefixMatched,
    int BestLag,
    int BestLagMatched)
{
    /// <summary>这窗被排除出主读数：两侧起点差 >= 半发 GCD，或者这次运行没有猛者强击。</summary>
    public bool Offset => OurStartMs is null
        || OffsetMs is null
        || Math.Abs(OffsetMs.Value) >= IntentMatch.OffsetToleranceMs;

    /// <summary>这窗进了主读数。</summary>
    public bool Headline => !Offset;

    /// <summary>主读数第一口径：L ÷ 解析侧窗内 GCD 数；分母 0 时返回 0。</summary>
    public double LcsOfParse => ParseGcds == 0 ? 0d : (double)Lcs / ParseGcds;

    /// <summary>主读数第二口径：L ÷ max(解析侧, 我们侧) —— 两侧都少打时不会虚高。</summary>
    public double LcsOfMax => Math.Max(ParseGcds, OurGcdsInParseInterval) == 0
        ? 0d
        : (double)Lcs / Math.Max(ParseGcds, OurGcdsInParseInterval);

    /// <summary>**次读数**（prefix ordinal，不是对齐）：公共前缀里的意图一致率。</summary>
    public double PrefixAgreement => PrefixAligned == 0 ? 0d : (double)PrefixMatched / PrefixAligned;

    /// <summary>解析侧自己的窗比我们自己的窗少发（用于看边缘截断，不看解析窗区间里的数）。</summary>
    public bool ParseShort => OurStartMs.HasValue && ParseGcds < OurGcdsInOwnWindow;

    /// <summary>我们自己的窗比解析自己的窗少发（同上：用我们自己的窗，不用解析窗区间里的数）。</summary>
    public bool OurShort => OurStartMs.HasValue && OurGcdsInOwnWindow < ParseGcds;
}

/// <summary>
/// **次读数**（prefix ordinal，不是对齐）里第 k 发上的账：`Windows` = 两侧都至少有 k 发的窗数，
/// `Matched` = 这些窗里第 k 发意图相同的个数。它只作诊断，不能当主读数读。
/// </summary>
public sealed record IntentOrdinalStats(int Ordinal, int Windows, int Matched)
{
    /// <summary>一致率 = 相同数 ÷ 凑够 k 发的窗数；窗数 0 时返回 0。</summary>
    public double Agreement => Windows == 0 ? 0d : (double)Matched / Windows;

    /// <summary>跨 parse 合并同一个 k。</summary>
    public static IntentOrdinalStats operator +(IntentOrdinalStats left, IntentOrdinalStats right) => new(
        left.Ordinal, left.Windows + right.Windows, left.Matched + right.Matched);
}

/// <summary>
/// 一个固定 lag 的诊断账（**不是主读数**）：把解析窗内第 k 发与第 k+lag 发当成一对。
/// `Windows` = 这个 lag 至少有一对可比的窗数；`Pairs` = 可比的槽数；`Matched` = 意图相同的对数。
/// 它是"整条序列是不是只差一个常数位移"的便宜检查，不替代 LCS。
/// </summary>
public sealed record IntentLagStats(int Lag, int Windows, int Pairs, int Matched)
{
    /// <summary>这一 lag 下的一致率；无可比槽时返回 0。</summary>
    public double Agreement => Pairs == 0 ? 0d : (double)Matched / Pairs;

    /// <summary>跨 parse 合并同一个 lag。</summary>
    public static IntentLagStats operator +(IntentLagStats left, IntentLagStats right) => new(
        left.Lag, left.Windows + right.Windows, left.Pairs + right.Pairs, left.Matched + right.Matched);
}

/// <summary>
/// 窗内**主读数**（意图序列的 LCS）与**次读数**（prefix ordinal）的合计账。
///
/// 主读数只看 `HeadlineWindows`：两侧猛者强击起点相差 < 半发 GCD、且这次运行有自己的窗。
/// `OffsetOnlyWindows` / `NoOurWindowWindows` 是被排除的窗数，`Windows` 是两侧之和。
///   * `Lcs` = 逐窗 LCS 长度之和；`Agreement` = Lcs ÷ 解析侧窗内 GCD 数；
///   * `BoundedDenominator` = Σ max(解析发数, 我们发数)，`BoundedAgreement` = Lcs ÷ 它；
///   * `OurInParseInterval` 是主读数的**逐窗比较分母**（我们在解析窗区间里的发数之和），
///     不是"我们一共打了多少发"——后者在 <see cref="IntentMatchReport.OurGcds"/>，按 RunId 只记一次；
///   * `PrefixAligned` / `PrefixMatched` 是次读数，覆盖**全部**解析窗（含 offset 窗）；
///   * `ParseMix` 的分母是 `ParseInWindow`；`OurInParseMix` 是我们在**同一个解析窗区间**里的意图分布
///     （分母 `OurInParseInterval`）——两侧同区间，Maintain 占比才可比；
///   * `OurInOwnWindow` / `OurMix` 是"我们自己的窗"这一侧，
///     逐 parse 比较时是**本条 parse 对上的窗之和**，报表层会按 `(RunId, 窗起点)` 去重后重算。
/// </summary>
public sealed record IntentAlignmentStats(
    int Windows,
    int HeadlineWindows,
    int OffsetOnlyWindows,
    int NoOurWindowWindows,
    int ParseInWindow,
    int OurInParseInterval,
    int Lcs,
    int BoundedDenominator,
    int PrefixAligned,
    int PrefixMatched,
    int ParseShortWindows,
    int OurShortWindows,
    IntentMix ParseMix,
    int OurInOwnWindow,
    IntentMix OurMix,
    IntentMix OurInParseMix)
{
    /// <summary>空合计。</summary>
    public static IntentAlignmentStats Empty { get; } = new(
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, IntentMix.Empty, 0, IntentMix.Empty, IntentMix.Empty);

    /// <summary>被主读数排除的窗数（起点对不上 + 没有我们窗，两者不重叠）。</summary>
    public int OffsetWindows => OffsetOnlyWindows + NoOurWindowWindows;

    /// <summary>主读数第一口径：Lcs ÷ 解析侧窗内 GCD 数；分母 0 时返回 0。</summary>
    public double Agreement => ParseInWindow == 0 ? 0d : (double)Lcs / ParseInWindow;

    /// <summary>主读数第二口径：Lcs ÷ Σ max(两侧发数)；分母 0 时返回 0。</summary>
    public double BoundedAgreement => BoundedDenominator == 0 ? 0d : (double)Lcs / BoundedDenominator;

    /// <summary>**次读数**（prefix ordinal）的一致率。</summary>
    public double PrefixAgreement => PrefixAligned == 0 ? 0d : (double)PrefixMatched / PrefixAligned;

    /// <summary>逐项相加（跨 parse 聚合）。</summary>
    public static IntentAlignmentStats operator +(IntentAlignmentStats left, IntentAlignmentStats right) => new(
        left.Windows + right.Windows,
        left.HeadlineWindows + right.HeadlineWindows,
        left.OffsetOnlyWindows + right.OffsetOnlyWindows,
        left.NoOurWindowWindows + right.NoOurWindowWindows,
        left.ParseInWindow + right.ParseInWindow,
        left.OurInParseInterval + right.OurInParseInterval,
        left.Lcs + right.Lcs,
        left.BoundedDenominator + right.BoundedDenominator,
        left.PrefixAligned + right.PrefixAligned,
        left.PrefixMatched + right.PrefixMatched,
        left.ParseShortWindows + right.ParseShortWindows,
        left.OurShortWindows + right.OurShortWindows,
        left.ParseMix + right.ParseMix,
        left.OurInOwnWindow + right.OurInOwnWindow,
        left.OurMix + right.OurMix,
        left.OurInParseMix + right.OurInParseMix);
}

/// <summary>
/// 主读数（LCS）+ 两个诊断（固定 lag、prefix ordinal）的逐 parse / 合计形状。
/// <see cref="BestLagHistogram"/> 按 lag = -2..+2 的顺序存窗数，只数主读数窗里至少有一对可比的窗。
/// </summary>
public sealed record IntentAlignmentReport(
    IntentAlignmentStats Totals,
    IReadOnlyList<IntentOrdinalStats> PrefixOrdinals,
    IReadOnlyList<IntentLagStats> Lags,
    IReadOnlyList<int> BestLagHistogram)
{
    /// <summary>主读数第一口径的一致率（L ÷ 解析侧窗内 GCD 数）。</summary>
    public double Agreement => Totals.Agreement;

    /// <summary>主读数第二口径的一致率（L ÷ Σ max(两侧发数)）。</summary>
    public double BoundedAgreement => Totals.BoundedAgreement;
}

/// <summary>
/// 一个时间分组里的成对率。分组按**解析侧**的时间属性（第几个爆发窗，或战斗时间十分位）：
///   * `ParseGcds` 是这一组的解析侧全部 GCD，`TimePairedRate` 的分母；
///   * `InWindowParseGcds` 是其中落在解析窗里的发数，`AlignedRate` 的分母。
/// `Aligned` 是 prefix ordinal 诊断（第 k 发对第 k 发），**不是 LCS 主读数**：分组只是把诊断与次读数
/// 放到同一张表里看趋势，主读数仍以 <see cref="IntentAlignmentReport.Totals"/> 为准。
/// </summary>
public sealed record IntentRateGroup(
    string Label,
    int ParseGcds,
    int InWindowParseGcds,
    int Aligned,
    int TimePaired)
{
    /// <summary>prefix ordinal 诊断：这一组里第 k 发对第 k 发对上的比例（分母 = 窗内解析 GCD）。</summary>
    public double AlignedRate => InWindowParseGcds == 0 ? 0d : (double)Aligned / InWindowParseGcds;

    /// <summary>次读数：这一组里被时刻配对上的比例（分母 = 这一组全部解析 GCD）。</summary>
    public double TimePairedRate => ParseGcds == 0 ? 0d : (double)TimePaired / ParseGcds;

    /// <summary>同一标签的两组合并（跨 parse 聚合）。</summary>
    public static IntentRateGroup operator +(IntentRateGroup left, IntentRateGroup right) => new(
        left.Label,
        left.ParseGcds + right.ParseGcds,
        left.InWindowParseGcds + right.InWindowParseGcds,
        left.Aligned + right.Aligned,
        left.TimePaired + right.TimePaired);
}

/// <summary>
/// **次读数**：时刻配对（含窗外）的合计账 + 逐窗序号 / 逐战斗时间十分位的成对率。
/// 成对率是这里的主角：早期窗口的成对率若明显高于后期，说明配对子集偏向战斗前段。
/// </summary>
public sealed record IntentTimePairingReport(
    IntentBucketStats InWindow,
    IntentBucketStats OutOfWindow,
    IntentBucketStats All,
    int UnpairedParse,
    int UnpairedOurs,
    int WindowMismatches,
    IReadOnlyList<IntentRateGroup> ByWindowOrdinal,
    IReadOnlyList<IntentRateGroup> ByTimeDecile)
{
    /// <summary>时刻配对上的对数。</summary>
    public int Paired => All.Pairs;

    /// <summary>时刻配对子集上的一致率。</summary>
    public double Agreement => All.Agreement;
}

/// <summary>
/// 一条 parse 与**它自己那次**策略运行的读数：主读数（窗内 LCS）+ 诊断（lag / prefix ordinal）
/// + 次读数（时刻配对）+ 前缀矩阵 + 两侧总数/未配对数/窗数。
///
/// `ParseGcds` / `OurGcds` 是两条序列的全部 GCD（含未配对），覆盖率由它们算。
/// `WindowMismatches` = 时刻配对上了、但两侧落在不同桶里的对数（窗边缘），它不是错误，
/// 只是提醒"桶归属按解析侧的窗"。
/// </summary>
public sealed record IntentMatchPair(
    IReadOnlyList<IntentWindowAlignment> Windows,
    IntentAlignmentReport Alignment,
    IntentTimePairingReport Pairing,
    IntentConfusion Confusion,
    int ParseGcds,
    int OurGcds,
    int ParseWindows,
    int OurWindows)
{
    /// <summary>主读数第一口径：LCS ÷ 解析侧窗内 GCD 数。</summary>
    public double AlignAgreement => Alignment.Agreement;

    /// <summary>主读数第二口径：LCS ÷ Σ max(两侧发数)。</summary>
    public double BoundedAgreement => Alignment.BoundedAgreement;

    /// <summary>次读数：时刻配对的一致率。</summary>
    public double TimeAgreement => Pairing.Agreement;

    /// <summary>覆盖率 = 我们的 GCD 数 ÷ 解析的 GCD 数（两条序列全部 GCD，不是配对子集）；解析侧为 0 时返回 0。</summary>
    public double Coverage => ParseGcds == 0 ? 0d : (double)OurGcds / ParseGcds;
}

/// <summary>
/// 报告里的一行：一条 parse 的身份 + 它与**自己那次**策略运行的读数。
/// `RunId` 相同的行表示它们用的是**同一次运行**（同一时长 ⇒ 同一条确定性轨迹）；
/// 我们侧的**存量**（GCD 数、窗数、意图直方图）只按 `RunId` 记一次，见 <see cref="IntentRunTotals"/>。
/// </summary>
public sealed record IntentMatchRow(
    int Rank,
    string Player,
    int DurationMs,
    int RunId,
    IntentMatchPair Pair)
{
    /// <summary>这条 parse 的主读数（窗内 LCS，第一口径）。</summary>
    public double AlignAgreement => Pair.AlignAgreement;

    /// <summary>这条 parse 的次读数（时刻配对）。</summary>
    public double TimeAgreement => Pair.TimeAgreement;

    /// <summary>这条 parse 的窗里有多少被主读数排除（起点对不上或没有我们窗）。</summary>
    public int OffsetWindows => Pair.Alignment.Totals.OffsetWindows;
}

/// <summary>一次运行里**一个**自己的爆发窗的账（按窗起点键控）。</summary>
public sealed record IntentRunWindow(long StartMs, int Gcds, IntentMix Mix);

/// <summary>
/// **一次策略运行**（`RunId`）的我们侧存量：GCD 数、自己的窗起点、每个窗的发数与意图直方图。
///
/// 聚合只读这里一次：两条 parse 共用一次运行时，我们侧的数不会按行重复加。解析侧仍然逐 parse 相加。
/// 主读数用 <see cref="WindowAt"/> 取"与这条 parse 的解析窗对应的我们窗"，
/// 再按 `(RunId, 窗起点)` 去重——同一次运行的同一条窗不会因为被两条 parse 对上就数两遍。
/// </summary>
public sealed record IntentRunTotals(
    int RunId,
    IReadOnlyList<long> OurWindowStarts,
    int OurGcds,
    IReadOnlyList<IntentRunWindow> Windows)
{
    /// <summary>我们自己的窗里的 GCD 数（各窗不重叠，直接相加）。</summary>
    public int OurWindowGcds
    {
        get
        {
            var total = 0;
            foreach (var window in Windows)
                total += window.Gcds;
            return total;
        }
    }

    /// <summary>我们自己的窗里的意图直方图。</summary>
    public IntentMix OurWindowMix
    {
        get
        {
            var mix = IntentMix.Empty;
            foreach (var window in Windows)
                mix += window.Mix;
            return mix;
        }
    }

    /// <summary>按窗起点取一个我们窗的账；起点对不上时返回 null。</summary>
    public IntentRunWindow? WindowAt(long startMs)
    {
        foreach (var window in Windows)
        {
            if (window.StartMs == startMs)
                return window;
        }

        return null;
    }

    /// <summary>从一次运行的臂构造（每条运行只调一次）。</summary>
    public static IntentRunTotals FromArm(int runId, IntentArm arm)
    {
        ArgumentNullException.ThrowIfNull(arm);
        var windows = new List<IntentRunWindow>(arm.BurstWindowStarts.Count);
        foreach (var start in arm.BurstWindowStarts)
        {
            var end = start + IntentMatch.BurstWindowMs;
            var indices = new List<int>(16);
            for (var index = 0; index < arm.Gcds.Count; index++)
            {
                var atMs = arm.Gcds[index].AtMs;
                if (atMs >= start && atMs < end)
                    indices.Add(index);
            }

            windows.Add(new IntentRunWindow(start, indices.Count, IntentMix.Of(arm.Gcds, indices)));
        }

        return new IntentRunTotals(runId, arm.BurstWindowStarts, arm.Gcds.Count, windows);
    }
}

/// <summary>
/// 生产行装配的产物：逐 parse 的行 + **按 RunId 键控**的我们侧存量字典 + 覆盖率读数的原始输入。
/// `Aggregate` 只从这里读我们侧的 GCD 数 / 窗数 / 意图直方图，结构上不会按 parse 行重复加。
/// `BuffCoverageRows` 只被报告阶段的 <see cref="BuffCoverage.Aggregate"/> 读；它不进任何决策。
/// </summary>
public sealed record IntentMatchRows(
    IReadOnlyList<IntentMatchRow> Rows,
    IReadOnlyDictionary<int, IntentRunTotals> RunTotals,
    IReadOnlyList<BuffCoverage.RowInput> BuffCoverageRows);

/// <summary>
/// `intent-match` 的读数：两侧的意图一致率（**不是威力比**）+ 逐 parse/合计的 GCD 数、
/// 主读数（窗内 LCS）、两个诊断（lag、prefix ordinal）与次读数（时刻配对）的账、覆盖率 + 前缀矩阵。
/// </summary>
public sealed record IntentMatchReport(
    string Axis,
    string Weights,
    long PairingToleranceMs,
    int Parses,
    int Runs,
    IReadOnlyList<IntentMatchRow> Rows,
    IReadOnlyDictionary<int, IntentRunTotals> RunTotals,
    IntentAlignmentReport Alignment,
    IntentTimePairingReport Pairing,
    IntentConfusion Confusion,
    int ParseGcds,
    int OurGcds,
    BuffCoverage.Report BuffCoverage)
{
    /// <summary>主读数第一口径的一致率（L ÷ 解析侧窗内 GCD 数）。</summary>
    public double AlignAgreement => Alignment.Agreement;

    /// <summary>主读数第二口径的一致率（L ÷ Σ max(两侧发数)）。</summary>
    public double BoundedAgreement => Alignment.BoundedAgreement;

    /// <summary>次读数的一致率（时刻配对）。</summary>
    public double TimeAgreement => Pairing.Agreement;

    /// <summary>合计覆盖率 = 我们按运行去重的 GCD 数 ÷ 解析逐 parse 的 GCD 数（全部 GCD，含未配对）。</summary>
    public double Coverage => ParseGcds == 0 ? 0d : (double)OurGcds / ParseGcds;

    /// <summary>解析侧的爆发窗总数（逐 parse）。</summary>
    public int ParseWindows
    {
        get
        {
            var total = 0;
            foreach (var row in Rows)
                total += row.Pair.ParseWindows;
            return total;
        }
    }

    /// <summary>我们侧的爆发窗总数（每次运行只记一次）。</summary>
    public int OurWindows
    {
        get
        {
            var total = 0;
            foreach (var run in RunTotals.Values)
                total += run.OurWindowStarts.Count;
            return total;
        }
    }

    /// <summary>我们自己的窗里的 GCD 数（每次运行只记一次）。</summary>
    public int OurWindowGcds
    {
        get
        {
            var total = 0;
            foreach (var run in RunTotals.Values)
                total += run.OurWindowGcds;
            return total;
        }
    }

    /// <summary>我们自己的窗里的意图直方图（每次运行只记一次）。</summary>
    public IntentMix OurWindowMix
    {
        get
        {
            var mix = IntentMix.Empty;
            foreach (var run in RunTotals.Values)
                mix += run.OurWindowMix;
            return mix;
        }
    }

    /// <summary>逐 parse 主读数的**未加权**平均（每条 parse 一样重，不按 GCD 数加权）。</summary>
    public double MeanAlignAgreement
    {
        get
        {
            if (Rows.Count == 0)
                return 0d;
            var total = 0d;
            foreach (var row in Rows)
                total += row.AlignAgreement;
            return total / Rows.Count;
        }
    }
}

/// <summary>
/// 意图一致率（P 线的第一条新判据）：把 FFLogs 顶尖 parse 的**意图**与我们策略的意图放在
/// **同一个战斗轴**上比。口径写在 `tools/AEAssist4.BardAI.Trainer/AGENTS.md`：
///
///   * 分类只有一处（<see cref="BardIntentClass"/>），两侧都走它；
///   * 只看 GCD；`Burst` 按动作类别判，窗只用来分桶（解析侧的窗 = 记录里每次猛者强击起的 20 秒）；
///   * 策略**每条 parse 各跑一次**，时长取那条 parse 自己的；同长的 parse 复用同一条确定性轨迹
///     （`RunId` 就是这次运行的编号；我们侧的存量按它只记一次）；
///   * **主读数 = 窗内意图序列的 LCS**：逐解析窗取 `[解析窗起点, +20 000)` 区间里的两条意图序列，
///     报共同子序列长度 L 与 `L / 解析发数`、`L / max(解析发数, 我们发数)`。它不是"第 k 发对第 k 发"：
///     少一发不会把后面整体错位。窗区间**只由解析侧定义**，两侧窗口不配对；
///   * **两个诊断**：固定 lag -2..+2 的一致率（看是不是只差一个常数位移）、prefix ordinal 的逐 k 账
///     （旧的读数，明确标成诊断）；
///   * **次读数 = 时刻配对**（最近优先、|Δt| ≤ <see cref="PairingToleranceMs"/>、每条记录最多用一次），
///     它是贪心全局最近、在累计差下偏向战斗前段，所以只作对照，并按窗口序号 / 十分位报成对率；
///   * 解析臂用**记录自身**的时刻与 id，不用重放的提交轨迹（那是另一个时钟、还少了 ~16 % 的发）；
///   * 我们侧的猛者强击起点只用来做**起点差**检查：`|ourStart - parseStart| >= 半发 GCD` 的窗不进主读数，
///     但逐窗数出来（`offset`），绝不静默丢。
///
/// 这条读数**不是威力比**：它数的是动作类别，不含伤害、不含威力、不含增伤窗口。
/// 报告里这一行必须能在不看代码的情况下读出来。
/// </summary>
public static class IntentMatch
{
    /// <summary>爆发窗长度：与包内 `BardPolicy.BurstWindowMs` 同口径（猛者/战斗之声/光明神都是 20 秒）。</summary>
    public const long BurstWindowMs = 20_000;

    /// <summary>窗起点动作的规范 id：猛者强击（`raging-strikes`，guid 101）。</summary>
    public const uint BurstWindowStartCanonicalId = 101;

    /// <summary>时刻配对的容差（毫秒）：小于一个 GCD 周期，又不是逐帧对拍。**次读数**才用它。</summary>
    public const long PairingToleranceMs = 500;

    /// <summary>
    /// 两侧猛者强击起点差的容忍（毫秒）= 半发 GCD。超过它，这条解析窗的区间里我们的发
    /// 就可能被窗边缘截掉一段，所以整窗不进主读数，只在 offset 账里数出来。
    /// </summary>
    public const long OffsetToleranceMs = 1_250;

    /// <summary>固定 lag 的诊断半径：窗内 GCD 只有 7~9 发，±2 已经能看出"整条只差一个常数位移"。</summary>
    private const int LagRadius = 2;

    /// <summary>lag 诊断的格数（-2..+2）。</summary>
    private const int LagCount = LagRadius * 2 + 1;

    /// <summary>策略侧的臂：一次执行轨迹里的 GCD 与爆发窗。</summary>
    public static IntentArm ArmFromTrace(IReadOnlyList<EpisodeTrace> trace, long horizonMs) =>
        IntentArm.FromTrace(trace, horizonMs);

    /// <summary>解析侧的臂：记录里的施法与窗起点（记录时钟，不经过重放）。</summary>
    public static IntentArm ArmFromRecordedCasts(FflogsReferenceSequence parse, long horizonMs) =>
        IntentArm.FromRecordedCasts(parse, horizonMs);

    /// <summary>
    /// 生产行装配：每条 parse 一行。**时长相同 ⇒ 同一次运行**（同一时长下 episode 是确定的），
    /// 所以轨迹与臂都按时长缓存，`IntentRunTotals` 也按运行只建一次。
    ///
    /// 返回值是一个**结构**：逐 parse 的行 + 按 `RunId` 键控的我们侧存量字典。
    /// `Aggregate` 只从字典读我们侧的 GCD 数 / 窗数 / 意图直方图——同长的两条 parse 不会把
    /// 一次运行数两遍。解析臂在这里从**记录**建，我们臂从缓存的轨迹建，两条时钟各自归位。
    /// </summary>
    public static IntentMatchRows BuildRows(
        IReadOnlyList<FflogsReferenceSequence> parses,
        Func<long, IReadOnlyList<EpisodeTrace>> runForDuration)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(runForDuration);
        var traces = new Dictionary<long, IReadOnlyList<EpisodeTrace>>();
        var coverageCasts = new Dictionary<long, IReadOnlyList<BuffCoverage.Cast>>();
        var arms = new Dictionary<long, IntentArm>();
        var runIdsByDuration = new Dictionary<long, int>();
        var runTotals = new Dictionary<int, IntentRunTotals>();
        var coverageRows = new List<BuffCoverage.RowInput>(parses.Count);
        var rows = new List<IntentMatchRow>(parses.Count);
        foreach (var parse in parses)
        {
            ArgumentNullException.ThrowIfNull(parse);
            // 视界 = 这条 parse 自己的时长：两侧看的是同一个战斗长度，否则覆盖率只是在比"谁跑得久"。
            var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
            if (!traces.TryGetValue(durationMs, out var trace))
            {
                trace = runForDuration(durationMs);
                traces.Add(durationMs, trace);
                coverageCasts.Add(durationMs, BuffCoverage.FromTrace(trace, durationMs));
                arms.Add(durationMs, IntentArm.FromTrace(trace, durationMs));
                var runId = runIdsByDuration.Count;
                runIdsByDuration.Add(durationMs, runId);
                // 我们侧存量在这里只建一次；同一时长后面每一条 parse 都复用这一份。
                runTotals.Add(runId, IntentRunTotals.FromArm(runId, arms[durationMs]));
            }

            var run = runIdsByDuration[durationMs];
            var parseArm = IntentArm.FromRecordedCasts(parse, durationMs);
            rows.Add(new IntentMatchRow(
                parse.Rank,
                parse.Player,
                durationMs,
                run,
                Compare(parseArm, arms[durationMs], PairingToleranceMs)));
            // 覆盖率只在报告阶段读：这里只把两侧的施放表收集起来，不碰决策也不改上面的读数。
            coverageRows.Add(new BuffCoverage.RowInput(
                parse.Rank,
                run,
                durationMs,
                BuffCoverage.FromRecordedCasts(parse, durationMs),
                coverageCasts[durationMs]));
        }

        return new IntentMatchRows(rows, runTotals, coverageRows);
    }

    /// <summary>
    /// 一条 parse 的读数。纯函数：只读两侧的 GCD 记录、窗起点与时长。
    ///
    /// 主读数 = 每个解析窗区间里的意图序列 LCS。窗区间**只由解析侧的猛者强击定义**；
    /// 我们侧的猛者强击起点只用来算起点差与"我们自己窗里有几发"，不做窗配对。
    /// 起点差 >= 半发 GCD（或这次运行没有窗）的解析窗不进主读数，但仍逐窗记录。
    /// 次读数（时刻配对）与两个诊断（lag、prefix ordinal）对全部/主读数窗各按注释里的口径算。
    /// </summary>
    public static IntentMatchPair Compare(IntentArm parse, IntentArm ours, long toleranceMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(ours);

        var confusion = new IntentConfusion();
        var windows = new List<IntentWindowAlignment>(parse.BurstWindowStarts.Count);
        var ordinalWindows = new List<int>(8);
        var ordinalMatched = new List<int>(8);
        var lagPairs = new int[LagCount];
        var lagMatched = new int[LagCount];
        var lagWindowCounts = new int[LagCount];
        var bestLagHistogram = new int[LagCount];
        var parseWindowOf = new int[parse.Gcds.Count];
        Array.Fill(parseWindowOf, -1);

        var prefixAlignedTotal = 0;
        var prefixMatchedTotal = 0;
        var headlineWindows = 0;
        var offsetOnlyWindows = 0;
        var noOurWindowWindows = 0;
        var parseInHeadline = 0;
        var ourInParseHeadline = 0;
        var lcsTotal = 0;
        var boundedDenominator = 0;
        var parseMix = IntentMix.Empty;
        var ourInOwnWindow = 0;
        var ourOwnMix = IntentMix.Empty;
        var ourInParseMix = IntentMix.Empty;
        var parseShortWindows = 0;
        var ourShortWindows = 0;
        var parseGcdsByDecile = new int[10];
        var inWindowByDecile = new int[10];
        var alignedByDecile = new int[10];
        foreach (var gcd in parse.Gcds)
        {
            var decile = DecileOf(gcd.AtMs, parse.DurationMs);
            parseGcdsByDecile[decile]++;
            if (gcd.InWindow)
                inWindowByDecile[decile]++;
        }

        var parseInAllWindows = 0;
        var ourInAllWindows = 0;
        for (var windowIndex = 0; windowIndex < parse.BurstWindowStarts.Count; windowIndex++)
        {
            var start = parse.BurstWindowStarts[windowIndex];
            var end = start + BurstWindowMs;
            var parseIndices = new List<int>(16);
            var ourIndices = new List<int>(16);
            for (var index = 0; index < parse.Gcds.Count; index++)
            {
                // 窗不重叠；这里仍然"先到先得"，重叠的记录不会被数两遍。
                if (parseWindowOf[index] >= 0)
                    continue;
                var atMs = parse.Gcds[index].AtMs;
                if (atMs < start || atMs >= end)
                    continue;
                parseWindowOf[index] = windowIndex;
                parseIndices.Add(index);
            }

            for (var index = 0; index < ours.Gcds.Count; index++)
            {
                var atMs = ours.Gcds[index].AtMs;
                if (atMs >= start && atMs < end)
                    ourIndices.Add(index);
            }

            // 我们侧的窗起点只用来做起点差检查，不参与配对。两侧窗口数可以不同。
            var ourStart = ours.BurstWindowStarts.Count == 0
                ? (long?)null
                : NearestStart(ours.BurstWindowStarts, start);
            var offsetMs = ourStart.HasValue ? ourStart.Value - start : (long?)null;
            var ownIndices = new List<int>(16);
            if (ourStart is { } ownStart)
            {
                var ownEnd = ownStart + BurstWindowMs;
                for (var index = 0; index < ours.Gcds.Count; index++)
                {
                    var atMs = ours.Gcds[index].AtMs;
                    if (atMs >= ownStart && atMs < ownEnd)
                        ownIndices.Add(index);
                }
            }

            // 次读数的诊断（prefix ordinal）：第 k 发对第 k 发，覆盖全部解析窗（含 offset 窗）。
            var prefixAligned = Math.Min(parseIndices.Count, ourIndices.Count);
            while (ordinalWindows.Count < prefixAligned)
            {
                ordinalWindows.Add(0);
                ordinalMatched.Add(0);
            }

            var prefixMatched = 0;
            for (var slot = 0; slot < prefixAligned; slot++)
            {
                var parseGcd = parse.Gcds[parseIndices[slot]];
                var ourGcd = ours.Gcds[ourIndices[slot]];
                if (parseGcd.Intent == ourGcd.Intent)
                {
                    prefixMatched++;
                    ordinalMatched[slot]++;
                }

                ordinalWindows[slot]++;
                confusion.Add(parseGcd.Intent, ourGcd.Intent);
                alignedByDecile[DecileOf(parseGcd.AtMs, parse.DurationMs)]++;
            }

            prefixAlignedTotal += prefixAligned;
            prefixMatchedTotal += prefixMatched;
            parseInAllWindows += parseIndices.Count;
            ourInAllWindows += ourIndices.Count;

            var noOurWindow = !ourStart.HasValue;
            var offsetOnly = ourStart.HasValue
                             && Math.Abs(offsetMs!.Value) >= OffsetToleranceMs;
            if (noOurWindow)
                noOurWindowWindows++;
            else if (offsetOnly)
                offsetOnlyWindows++;
            else
                headlineWindows++;

            // 主读数 = 解析窗区间里的意图序列 LCS。只有 headline 窗进合计。
            var lcs = LongestCommonSubsequence(parse.Gcds, parseIndices, ours.Gcds, ourIndices);
            var bestLag = 0;
            var bestLagMatched = 0;
            var hasComparablePair = false;
            if (!noOurWindow && !offsetOnly)
            {
                lcsTotal += lcs;
                parseInHeadline += parseIndices.Count;
                ourInParseHeadline += ourIndices.Count;
                boundedDenominator += Math.Max(parseIndices.Count, ourIndices.Count);
                parseMix += IntentMix.Of(parse.Gcds, parseIndices);
                ourInOwnWindow += ownIndices.Count;
                ourOwnMix += IntentMix.Of(ours.Gcds, ownIndices);
                // 我们侧落在**解析窗区间**里的意图分布：与 ParseMix 同一个区间，占比才可比。
                ourInParseMix += IntentMix.Of(ours.Gcds, ourIndices);

                // 固定 lag 的诊断：只在主读数窗上算，和 LCS 用同一批窗。
                for (var lag = -LagRadius; lag <= LagRadius; lag++)
                {
                    var (pairs, matched) = LagAgreement(parse, parseIndices, ours, ourIndices, lag);
                    var slot = lag + LagRadius;
                    lagPairs[slot] += pairs;
                    lagMatched[slot] += matched;
                    if (pairs > 0)
                        lagWindowCounts[slot]++;
                    hasComparablePair |= pairs > 0;
                    if (matched > bestLagMatched
                        || (matched == bestLagMatched && Math.Abs(lag) < Math.Abs(bestLag)))
                    {
                        bestLagMatched = matched;
                        bestLag = lag;
                    }
                }
            }

            if (hasComparablePair)
                bestLagHistogram[bestLag + LagRadius]++;

            // "少打"只用**各自窗里**的发数比：用解析窗区间里的我们发数会被窗边缘截断。
            if (ourStart.HasValue)
            {
                if (parseIndices.Count < ownIndices.Count)
                    parseShortWindows++;
                else if (ownIndices.Count < parseIndices.Count)
                    ourShortWindows++;
            }

            windows.Add(new IntentWindowAlignment(
                windowIndex + 1,
                start,
                ourStart,
                offsetMs,
                parseIndices.Count,
                ourIndices.Count,
                ownIndices.Count,
                lcs,
                prefixAligned,
                prefixMatched,
                bestLag,
                bestLagMatched));
        }

        var ordinals = new IntentOrdinalStats[ordinalWindows.Count];
        for (var slot = 0; slot < ordinalWindows.Count; slot++)
            ordinals[slot] = new IntentOrdinalStats(slot + 1, ordinalWindows[slot], ordinalMatched[slot]);

        var lags = new IntentLagStats[LagCount];
        for (var slot = 0; slot < LagCount; slot++)
            lags[slot] = new IntentLagStats(slot - LagRadius, lagWindowCounts[slot], lagPairs[slot], lagMatched[slot]);

        // 次读数：全部 GCD 的时刻配对（含窗内），再按解析侧的窗序号 / 十分位分组成对率。
        var pairing = IntentPairing.Pair(parse.Gcds, ours.Gcds, toleranceMs);
        var inWindowTally = new BucketTally(parseInAllWindows, ourInAllWindows);
        var outOfWindowTally = new BucketTally(
            parse.Gcds.Count - parseInAllWindows, ours.Gcds.Count - ourInAllWindows);
        var timePairedByWindow = new int[windows.Count + 1];
        var timePairedByDecile = new int[10];
        var windowMismatches = 0;
        foreach (var pair in pairing.Pairs)
        {
            (pair.Parse.InWindow ? inWindowTally : outOfWindowTally).Add(pair);
            if (pair.Parse.InWindow != pair.Ours.InWindow)
                windowMismatches++;
            timePairedByWindow[WindowIndexAt(windows, pair.Parse.AtMs) + 1]++;
            timePairedByDecile[DecileOf(pair.Parse.AtMs, parse.DurationMs)]++;
        }

        var byWindowOrdinal = new List<IntentRateGroup>(windows.Count + 1);
        for (var index = 0; index < windows.Count; index++)
        {
            byWindowOrdinal.Add(new IntentRateGroup(
                string.Format(CultureInfo.InvariantCulture, "w{0}", index + 1),
                windows[index].ParseGcds,
                windows[index].ParseGcds,
                windows[index].PrefixAligned,
                timePairedByWindow[index + 1]));
        }

        byWindowOrdinal.Add(new IntentRateGroup(
            "out",
            parse.Gcds.Count - parseInAllWindows,
            0,
            0,
            timePairedByWindow[0]));

        var byTimeDecile = new List<IntentRateGroup>(10);
        for (var decile = 0; decile < 10; decile++)
        {
            byTimeDecile.Add(new IntentRateGroup(
                string.Format(CultureInfo.InvariantCulture, "{0}-{1}%", decile * 10, decile * 10 + 10),
                parseGcdsByDecile[decile],
                inWindowByDecile[decile],
                alignedByDecile[decile],
                timePairedByDecile[decile]));
        }

        return new IntentMatchPair(
            windows,
            new IntentAlignmentReport(
                new IntentAlignmentStats(
                    windows.Count,
                    headlineWindows,
                    offsetOnlyWindows,
                    noOurWindowWindows,
                    parseInHeadline,
                    ourInParseHeadline,
                    lcsTotal,
                    boundedDenominator,
                    prefixAlignedTotal,
                    prefixMatchedTotal,
                    parseShortWindows,
                    ourShortWindows,
                    parseMix,
                    ourInOwnWindow,
                    ourOwnMix,
                    ourInParseMix),
                ordinals,
                lags,
                bestLagHistogram),
            new IntentTimePairingReport(
                inWindowTally.ToStats(),
                outOfWindowTally.ToStats(),
                inWindowTally.ToStats() + outOfWindowTally.ToStats(),
                pairing.UnpairedParse,
                pairing.UnpairedOurs,
                windowMismatches,
                byWindowOrdinal,
                byTimeDecile),
            confusion,
            parse.Gcds.Count,
            ours.Gcds.Count,
            parse.BurstWindowStarts.Count,
            ours.BurstWindowStarts.Count);
    }

    /// <summary>
    /// 把生产行装配合成一份报告。
    ///
    /// **我们侧的存量只按 <see cref="IntentRunTotals"/> 记一次**：`OurGcds`、我们窗里的 GCD 数、
    /// 我们窗的意图直方图都来自 `data.RunTotals`，不按 parse 行相加；同长的两条 parse 共用一次运行时，
    /// 我们侧不会被数两遍。解析侧仍然逐 parse 相加。
    ///
    /// 主读数的**逐窗比较分母**（`OurInParseInterval`、`BoundedDenominator`）是"每一条 parse 窗一次比较"，
    /// 天然随 parse 走——两条 parse 配同一条运行是两次不同的比较，LCS 也不同，不能去重。
    /// 我们侧"自己的窗里有几发 / 什么意图"则在 `(RunId, 窗起点)` 上去重后重算。
    /// </summary>
    public static IntentMatchReport Aggregate(
        string axis,
        string weights,
        long pairingToleranceMs,
        IntentMatchRows data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var rows = data.Rows;
        var alignment = IntentAlignmentStats.Empty;
        var ordinalByIndex = new SortedDictionary<int, IntentOrdinalStats>();
        var lagByIndex = new SortedDictionary<int, IntentLagStats>();
        var bestLagHistogram = new int[LagCount];
        var inWindow = IntentBucketStats.Empty;
        var outOfWindow = IntentBucketStats.Empty;
        var confusion = new IntentConfusion();
        var parseGcds = 0;
        var unpairedParse = 0;
        var unpairedOurs = 0;
        var windowMismatches = 0;
        var byWindowOrdinal = new List<IntentRateGroup>();
        var byTimeDecile = new List<IntentRateGroup>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            var totals = row.Pair.Alignment.Totals;
            alignment += totals;
            foreach (var ordinal in row.Pair.Alignment.PrefixOrdinals)
            {
                ordinalByIndex[ordinal.Ordinal] = ordinalByIndex.TryGetValue(ordinal.Ordinal, out var existing)
                    ? existing + ordinal
                    : ordinal;
            }

            foreach (var lag in row.Pair.Alignment.Lags)
            {
                lagByIndex[lag.Lag] = lagByIndex.TryGetValue(lag.Lag, out var existing)
                    ? existing + lag
                    : lag;
            }

            for (var slot = 0; slot < LagCount; slot++)
                bestLagHistogram[slot] += row.Pair.Alignment.BestLagHistogram[slot];

            inWindow += row.Pair.Pairing.InWindow;
            outOfWindow += row.Pair.Pairing.OutOfWindow;
            confusion.Merge(row.Pair.Confusion);
            parseGcds += row.Pair.ParseGcds;
            unpairedParse += row.Pair.Pairing.UnpairedParse;
            unpairedOurs += row.Pair.Pairing.UnpairedOurs;
            windowMismatches += row.Pair.Pairing.WindowMismatches;
            MergeRateGroups(byWindowOrdinal, row.Pair.Pairing.ByWindowOrdinal);
            MergeRateGroups(byTimeDecile, row.Pair.Pairing.ByTimeDecile);
        }

        // 我们侧存量：按 RunId 只加一次。
        var ourGcds = 0;
        foreach (var run in data.RunTotals.Values)
            ourGcds += run.OurGcds;

        // 我们侧"自己的窗"（主读数窗）：按 (RunId, 窗起点) 去重，同一窗被两条 parse 对上只算一次。
        var ourInOwnWindow = 0;
        var ourMix = IntentMix.Empty;
        var seenOurWindows = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var window in row.Pair.Windows)
            {
                if (!window.Headline || window.OurStartMs is not { } ourStart)
                    continue;
                if (!data.RunTotals.TryGetValue(row.RunId, out var run))
                    continue;
                // 值元组的哈希是确定的；用字符串键是为了不受 HashCode 随机化的影响（只跨进程展示，不跨进程比较）。
                var key = string.Format(
                    CultureInfo.InvariantCulture, "{0}:{1}", row.RunId, ourStart);
                if (!seenOurWindows.Add(key))
                    continue;
                var own = run.WindowAt(ourStart);
                if (own is null)
                    continue;
                ourInOwnWindow += own.Gcds;
                ourMix += own.Mix;
            }
        }

        alignment = alignment with { OurInOwnWindow = ourInOwnWindow, OurMix = ourMix };

        // 窗序号排序：w1..wN 按数字，`out` 永远最后（不同 parse 的窗数可能不同）。
        byWindowOrdinal.Sort(static (left, right) => WindowOrder(left.Label).CompareTo(WindowOrder(right.Label)));
        var ordinals = new List<IntentOrdinalStats>(ordinalByIndex.Count);
        foreach (var entry in ordinalByIndex)
            ordinals.Add(entry.Value);
        var lags = new List<IntentLagStats>(lagByIndex.Count);
        foreach (var entry in lagByIndex)
            lags.Add(entry.Value);

        // 覆盖率读数：只读聚合，解析侧逐 parse、我们侧按 RunId 只算一次；不参与下面任何一行读数。
        var coverage = BuffCoverage.Aggregate(data.BuffCoverageRows);

        return new IntentMatchReport(
            axis,
            weights,
            pairingToleranceMs,
            rows.Count,
            data.RunTotals.Count,
            rows,
            data.RunTotals,
            new IntentAlignmentReport(alignment, ordinals, lags, bestLagHistogram),
            new IntentTimePairingReport(
                inWindow,
                outOfWindow,
                inWindow + outOfWindow,
                unpairedParse,
                unpairedOurs,
                windowMismatches,
                byWindowOrdinal,
                byTimeDecile),
            confusion,
            parseGcds,
            ourGcds,
            coverage);
    }

    /// <summary>给人看的那张表（ASCII；数字一律按 <see cref="CultureInfo.InvariantCulture"/> 格式化）。</summary>
    public static string Describe(IntentMatchReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var totals = report.Alignment.Totals;
        var builder = new StringBuilder(8_192);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "intent-match axis={0} parses={1} weights={2}",
            report.Axis, report.Parses, report.Weights));
        builder.AppendLine("  note: intent-level agreement only, NOT a potency ratio (no damage, no potency in this table).");
        builder.AppendLine("  arms: parse = recorded casts (record clock: recorded cast times + recorded ids).");
        builder.AppendLine("        ours  = policy run per distinct parse duration (sim clock: world submission times + our ids).");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  runs: policyRuns={0} distinctRuns={1} (cached by duration: same duration => one deterministic trace; never multiplied across parses)",
            report.Parses, report.Runs));
        // 覆盖率是独立读数：不解释上面的意图一致率，也不被上面的数字解释。
        builder.Append(BuffCoverage.Describe(report.BuffCoverage));
        builder.AppendLine("  PRIMARY: LCS over the intent sequence of the two sides inside each parse's raging-strikes window interval.");
        builder.AppendLine("           the interval belongs to the parse; our own raging-strikes starts only feed the offset check.");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  windows: parse={0} our={1} (each is {2} ms from a raging-strikes cast; ours counted once per run)",
            report.ParseWindows, report.OurWindows, BurstWindowMs));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  headline windows: {0} of {1} (excluded: |ourStart-parseStart| >= {2} ms = {3}; our run has no window = {4})",
            totals.HeadlineWindows,
            totals.Windows,
            OffsetToleranceMs,
            totals.OffsetOnlyWindows,
            totals.NoOurWindowWindows));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  primary totals: parseGcdInWindow={0} ourGcdInParseInterval={1} ourGcdInOwnWindow={2} (own window once per run)"
            + " lcs={3} agreement=L/parse={4} bounded=L/max={5} (max denominator={6})",
            totals.ParseInWindow,
            totals.OurInParseInterval,
            totals.OurInOwnWindow,
            totals.Lcs,
            Pct(totals.Agreement),
            Pct(totals.BoundedAgreement),
            totals.BoundedDenominator));
        builder.AppendLine("  intent mix on the primary set (parse vs our side over the SAME parse window interval; own = our own window):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-9} {1,7} {2,10} {3,10} {4,15} {5,8} {6,12}",
            "intent", "parse", "parseShare", "ourInParse", "ourInParseShare", "ourOwn", "ourOwnShare"));
        AppendMix(builder, totals);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  windows with fewer GCDs (each side's own window): parse short={0} our short={1}",
            totals.ParseShortWindows,
            totals.OurShortWindows));
        builder.AppendLine("  SECONDARY DIAGNOSTIC: prefix ordinal, NOT alignment (k-th GCD vs k-th GCD; all parse windows, offset included):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,4}{1,9}{2,9}{3,9}",
            "k", "windows", "matched", "agree"));
        foreach (var ordinal in report.Alignment.PrefixOrdinals)
        {
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,4}{1,9}{2,9}{3,9}",
                ordinal.Ordinal, ordinal.Windows, ordinal.Matched, Pct(ordinal.Agreement)));
        }

        builder.AppendLine("  DIAGNOSTIC: constant-lag agreement on the primary set (parse slot k vs our slot k+lag):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,5}{1,9}{2,9}{3,9}{4,9}",
            "lag", "windows", "pairs", "matched", "agree"));
        foreach (var lag in report.Alignment.Lags)
        {
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,5}{1,9}{2,9}{3,9}{4,9}",
                lag.Lag, lag.Windows, lag.Pairs, lag.Matched, Pct(lag.Agreement)));
        }

        builder.Append("  best-lag histogram (primary windows):");
        for (var slot = 0; slot < report.Alignment.BestLagHistogram.Count; slot++)
            builder.Append(string.Format(CultureInfo.InvariantCulture, " {0}={1}", slot - 2, report.Alignment.BestLagHistogram[slot]));
        builder.AppendLine();

        builder.AppendLine("  per run (our own raging-strikes starts; our side counted once, never per parse row):");
        foreach (var run in report.RunTotals.OrderBy(static entry => entry.Key))
        {
            var totalsForRun = run.Value;
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  run={0} starts={1} ourGcd={2} ourWindowGcd={3} windowMix={4}",
                run.Key,
                string.Join(",", totalsForRun.OurWindowStarts.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
                totalsForRun.OurGcds,
                totalsForRun.OurWindowGcds,
                MixSummary(totalsForRun.OurWindowMix)));
        }

        builder.AppendLine("  SECONDARY: nearest-timestamp pairing, each record used at most once (biased toward the early fight; never read alone).");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  pairing: |dt| <= {0} ms; unpaired parse={1} ours={2}",
            report.PairingToleranceMs, report.Pairing.UnpairedParse, report.Pairing.UnpairedOurs));
        builder.AppendLine("  secondary buckets (time pairing; denominator = parse GCDs in that bucket):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-6}{1,7}{2,8}{3,8}{4,9}{5,11}{6,11}{7,9}{8,11}{9,9}",
            "bucket", "pairs", "matched", "agree", "parseGcd", "pairedRate", "parseBurst", "ourBurst",
            "parseShare", "ourShare"));
        AppendBucket(builder, "in", report.Pairing.InWindow);
        AppendBucket(builder, "out", report.Pairing.OutOfWindow);
        AppendBucket(builder, "all", report.Pairing.All);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  coverage (full runs, not the paired subset): parseGcd={0} ourGcd={1} = {2}",
            report.ParseGcds, report.OurGcds, Pct(report.Coverage)));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  window mismatch: {0} time-paired GCDs are in-window on one side and out-of-window on the other",
            report.Pairing.WindowMismatches));

        builder.AppendLine("  paired rate by window ordinal (secondary = time pairing; prefix = prefix-ordinal diagnostic):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-7}{1,9}{2,9}{3,9}{4,12}{5,11}{6,11}",
            "group", "parseGcd", "inWindow", "prefix", "prefixRate", "timePaired", "pairedRate"));
        foreach (var group in report.Pairing.ByWindowOrdinal)
            AppendRateGroup(builder, group);

        builder.AppendLine("  paired rate by fight-time decile (parse side; secondary = time pairing, prefix = prefix-ordinal diagnostic):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-7}{1,9}{2,9}{3,9}{4,12}{5,11}{6,11}",
            "decile", "parseGcd", "inWindow", "prefix", "prefixRate", "timePaired", "pairedRate"));
        foreach (var group in report.Pairing.ByTimeDecile)
            AppendRateGroup(builder, group);

        AppendRows(builder, report);
        AppendConfusion(builder, report.Confusion);
        return builder.ToString().TrimEnd();
    }

    /// <summary>写 JSON（默认落 `artifacts/reports/intent-match/&lt;axis&gt;.json`）。</summary>
    public static void WriteJson(IntentMatchReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var totals = report.Alignment.Totals;
        var payload = new Dictionary<string, object?>
        {
            ["command"] = "intent-match",
            ["axis"] = report.Axis,
            ["weights"] = report.Weights,
            ["parses"] = report.Parses,
            ["runs"] = new Dictionary<string, object?>
            {
                ["policyRuns"] = report.Parses,
                ["distinct"] = report.Runs,
                ["note"] = "runs are cached by parse duration; a cached run is genuinely reused (same duration => same deterministic trace)",
            },
            // 两个时钟各写一句：解析臂用记录时刻，我们臂用世界提交时刻，别让读 JSON 的人当成同一个钟。
            ["arms"] = new Dictionary<string, object?>
            {
                ["parse"] = "recorded casts: recorded times + recorded ids (record clock)",
                ["ours"] = "policy run: world submission times + our ids (sim clock)",
            },
            // 主读数写 **LCS**，不是 ordinal：ordinal 只作为诊断写在 `primary.prefixOrdinals` 里。
            ["note"] = "intent-level agreement, not a potency ratio",
            ["primary"] = new Dictionary<string, object?>
            {
                ["rule"] = "LCS of the intent sequence of both sides inside each parse's raging-strikes window interval (NOT ordinal alignment)",
                ["windowMs"] = BurstWindowMs,
                ["bucketOwner"] = "parse arm",
                ["offsetToleranceMs"] = OffsetToleranceMs,
                ["windows"] = new Dictionary<string, object?>
                {
                    ["parse"] = report.ParseWindows,
                    ["ours"] = report.OurWindows,
                    ["countedOncePerSide"] = true,
                },
                ["totals"] = AlignmentJson(totals),
                ["prefixOrdinals"] = new Dictionary<string, object?>
                {
                    ["role"] = "diagnostic",
                    ["note"] = "prefix ordinal (k-th GCD vs k-th GCD), NOT the primary reading; covers all parse windows, offset included",
                    ["byOrdinal"] = report.Alignment.PrefixOrdinals.Select(PrefixOrdinalJson).ToArray(),
                },
                ["lags"] = new Dictionary<string, object?>
                {
                    ["role"] = "diagnostic",
                    ["note"] = "constant lag: parse slot k vs our slot k+lag, primary windows only; a cheap check for a constant shift",
                    ["byLag"] = report.Alignment.Lags.Select(LagJson).ToArray(),
                },
                ["bestLagHistogram"] = BestLagHistogramJson(report.Alignment.BestLagHistogram),
            },
            ["secondary"] = new Dictionary<string, object?>
            {
                ["rule"] = "nearest timestamp first, each record used at most once",
                ["toleranceMs"] = report.PairingToleranceMs,
                ["unpairedParse"] = report.Pairing.UnpairedParse,
                ["unpairedOurs"] = report.Pairing.UnpairedOurs,
                ["windowMismatches"] = report.Pairing.WindowMismatches,
                ["buckets"] = new Dictionary<string, object?>
                {
                    ["inWindow"] = BucketJson(report.Pairing.InWindow),
                    ["outOfWindow"] = BucketJson(report.Pairing.OutOfWindow),
                    ["all"] = BucketJson(report.Pairing.All),
                },
                ["pairedRateByWindowOrdinal"] = report.Pairing.ByWindowOrdinal.Select(RateGroupJson).ToArray(),
                ["pairedRateByFightTimeDecile"] = report.Pairing.ByTimeDecile.Select(RateGroupJson).ToArray(),
            },
            ["burstWindow"] = new Dictionary<string, object?>
            {
                ["startAction"] = "raging-strikes",
                ["canonicalId"] = BurstWindowStartCanonicalId,
                ["windowMs"] = BurstWindowMs,
            },
            // 只读读数：窗内 GCD/oGCD 吃增伤的比例。分母是整场，不参与上面的主读数/次读数。
            ["buffCoverage"] = BuffCoverage.Json(report.BuffCoverage),
            ["totals"] = new Dictionary<string, object?>
            {
                ["windows"] = totals.Windows,
                ["headlineWindows"] = totals.HeadlineWindows,
                ["offsetOnlyWindows"] = totals.OffsetOnlyWindows,
                ["noOurWindowWindows"] = totals.NoOurWindowWindows,
                ["lcs"] = totals.Lcs,
                ["parseInWindow"] = totals.ParseInWindow,
                ["ourInParseInterval"] = totals.OurInParseInterval,
                ["ourInOwnWindow"] = totals.OurInOwnWindow,
                ["boundedDenominator"] = totals.BoundedDenominator,
                ["agreement"] = Round(totals.Agreement),
                ["boundedAgreement"] = Round(totals.BoundedAgreement),
                ["parseMix"] = MixJson(totals.ParseMix),
                ["ourInParseMix"] = MixJson(totals.OurInParseMix),
                ["ourMix"] = MixJson(totals.OurMix),
                ["parseGcds"] = report.ParseGcds,
                ["ourGcds"] = report.OurGcds,
                ["coverage"] = Round(report.Coverage),
                ["timePaired"] = report.Pairing.Paired,
                ["timeAgreement"] = Round(report.TimeAgreement),
            },
            ["perParse"] = new Dictionary<string, object?>
            {
                ["meanAlignAgreement"] = Round(report.MeanAlignAgreement),
                ["rows"] = report.Rows.Select(RowJson).ToArray(),
            },
            ["runTotals"] = report.RunTotals
                .OrderBy(static entry => entry.Key)
                .Select(static entry => RunTotalsJson(entry.Key, entry.Value))
                .ToArray(),
            ["confusion"] = new Dictionary<string, object?>
            {
                ["rows"] = "parse",
                ["cols"] = "ours",
                ["basis"] = "prefix ordinal diagnostic, all parse windows",
                ["intents"] = IntentConfusion.Intents.Select(static intent => intent.ToString()).ToArray(),
                ["cells"] = IntentConfusion.Intents
                    .Select(row => IntentConfusion.Intents
                        .Select(column => report.Confusion.Cell(row, column)).ToArray())
                    .ToArray(),
                ["rowSums"] = IntentConfusion.Intents
                    .Select(report.Confusion.RowSum).ToArray(),
                ["columnSums"] = IntentConfusion.Intents
                    .Select(report.Confusion.ColumnSum).ToArray(),
                ["total"] = report.Confusion.Total,
            },
        };

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(payload, options));
    }

    private static void AppendBucket(StringBuilder builder, string label, IntentBucketStats stats) =>
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-6}{1,7}{2,8}{3,8}{4,9}{5,11}{6,11}{7,9}{8,11}{9,9}",
            label,
            stats.Pairs,
            stats.Matched,
            Pct(stats.Agreement),
            stats.ParseGcds,
            Pct(stats.PairedRate),
            stats.ParseBurst,
            stats.OurBurst,
            Pct(stats.ParseBurstShare),
            Pct(stats.OurBurstShare)));

    // 主读数窗上的三列意图分布：解析侧（解析窗区间）/ 我们侧（**同一个**解析窗区间）/ 我们自己窗。
    private static void AppendMix(StringBuilder builder, IntentAlignmentStats totals)
    {
        foreach (var intent in IntentConfusion.Intents)
        {
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,-9} {1,7} {2,10} {3,10} {4,15} {5,8} {6,12}",
                intent.ToString(),
                totals.ParseMix.Count(intent),
                Pct(totals.ParseMix.Share(intent)),
                totals.OurInParseMix.Count(intent),
                Pct(totals.OurInParseMix.Share(intent)),
                totals.OurMix.Count(intent),
                Pct(totals.OurMix.Share(intent))));
        }
    }

    // 一行里塞下四类意图的发数（看每次运行的窗内构成）。
    private static string MixSummary(IntentMix mix) => string.Format(
        CultureInfo.InvariantCulture,
        "F{0} M{1} B{2} D{3}",
        mix.Filler,
        mix.Maintain,
        mix.Burst,
        mix.Defend);

    private static void AppendRateGroup(StringBuilder builder, IntentRateGroup group) =>
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-7}{1,9}{2,9}{3,9}{4,12}{5,11}{6,11}",
            group.Label,
            group.ParseGcds,
            group.InWindowParseGcds,
            group.Aligned,
            Pct(group.AlignedRate),
            group.TimePaired,
            Pct(group.TimePairedRate)));

    private static void AppendRows(StringBuilder builder, IntentMatchReport report)
    {
        builder.AppendLine("  per parse (each row uses its own or a cached run; primary = LCS, secondary = time-paired):");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-5}{1,-18}{2,7}{3,9}{4,8}{5,6}{6,9}{7,9}{8,9}{9,4}",
            "rank", "player", "durMs", "parseGcd", "ourGcd", "lcs", "lcsRate", "timePair", "pairRate", "run"));
        foreach (var row in report.Rows)
        {
            var player = row.Player.Length <= 18 ? row.Player : row.Player[..18];
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,-5}{1,-18}{2,7}{3,9}{4,8}{5,6}{6,9}{7,9}{8,9}{9,4}",
                row.Rank,
                player,
                row.DurationMs,
                row.Pair.ParseGcds,
                row.Pair.OurGcds,
                row.Pair.Alignment.Totals.Lcs,
                Pct(row.AlignAgreement),
                row.Pair.Pairing.Paired,
                Pct(row.Pair.Pairing.All.PairedRate),
                row.RunId));
        }

        if (report.Rows.Count == 0)
            return;
        var min = report.Rows[0];
        var max = report.Rows[0];
        foreach (var row in report.Rows)
        {
            if (row.AlignAgreement < min.AlignAgreement)
                min = row;
            if (row.AlignAgreement > max.AlignAgreement)
                max = row;
        }

        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  per-parse LCS agreement: mean={0} min={1} (rank {2}) max={3} (rank {4})",
            Pct(report.MeanAlignAgreement), Pct(min.AlignAgreement), min.Rank, Pct(max.AlignAgreement), max.Rank));
    }

    private static void AppendConfusion(StringBuilder builder, IntentConfusion confusion)
    {
        builder.AppendLine("  confusion (rows=parse, cols=ours; cells=prefix-ordinal aligned GCDs across ALL parse windows = diagnostic):");
        var header = new StringBuilder("  ");
        header.Append(string.Format(CultureInfo.InvariantCulture, "{0,-9}", "intent"));
        foreach (var intent in IntentConfusion.Intents)
            header.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", intent.ToString()));
        header.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", "rowsum"));
        builder.AppendLine(header.ToString());
        foreach (var parseIntent in IntentConfusion.Intents)
        {
            var row = new StringBuilder("  ");
            row.Append(string.Format(CultureInfo.InvariantCulture, "{0,-9}", parseIntent.ToString()));
            foreach (var ourIntent in IntentConfusion.Intents)
                row.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", confusion.Cell(parseIntent, ourIntent)));
            row.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", confusion.RowSum(parseIntent)));
            builder.AppendLine(row.ToString());
        }

        var footer = new StringBuilder("  ");
        footer.Append(string.Format(CultureInfo.InvariantCulture, "{0,-9}", "colsum"));
        foreach (var ourIntent in IntentConfusion.Intents)
            footer.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", confusion.ColumnSum(ourIntent)));
        footer.Append(string.Format(CultureInfo.InvariantCulture, "{0,9}", confusion.Total));
        builder.AppendLine(footer.ToString());
    }

    private static Dictionary<string, object?> RowJson(IntentMatchRow row)
    {
        var totals = row.Pair.Alignment.Totals;
        return new Dictionary<string, object?>
        {
            ["rank"] = row.Rank,
            ["player"] = row.Player,
            ["durationMs"] = row.DurationMs,
            ["run"] = row.RunId,
            ["parseGcds"] = row.Pair.ParseGcds,
            ["ourGcds"] = row.Pair.OurGcds,
            ["windows"] = row.Pair.Windows.Select(WindowAlignmentJson).ToArray(),
            ["primary"] = new Dictionary<string, object?>
            {
                ["lcs"] = totals.Lcs,
                ["parseInWindow"] = totals.ParseInWindow,
                ["ourInParseInterval"] = totals.OurInParseInterval,
                ["ourInOwnWindow"] = totals.OurInOwnWindow,
                ["boundedDenominator"] = totals.BoundedDenominator,
                ["lcsOfParse"] = Round(totals.Agreement),
                ["lcsOfMax"] = Round(totals.BoundedAgreement),
                ["headlineWindows"] = totals.HeadlineWindows,
                ["offsetOnlyWindows"] = totals.OffsetOnlyWindows,
                ["noOurWindowWindows"] = totals.NoOurWindowWindows,
                ["parseShortWindows"] = totals.ParseShortWindows,
                ["ourShortWindows"] = totals.OurShortWindows,
                ["parseMix"] = MixJson(totals.ParseMix),
                ["ourInParseMix"] = MixJson(totals.OurInParseMix),
                ["ourMix"] = MixJson(totals.OurMix),
            },
            ["prefixOrdinals"] = new Dictionary<string, object?>
            {
                ["role"] = "diagnostic",
                ["note"] = "prefix ordinal (k-th GCD vs k-th GCD), NOT the primary reading",
                ["byOrdinal"] = row.Pair.Alignment.PrefixOrdinals.Select(PrefixOrdinalJson).ToArray(),
            },
            ["lags"] = row.Pair.Alignment.Lags.Select(LagJson).ToArray(),
            ["bestLagHistogram"] = BestLagHistogramJson(row.Pair.Alignment.BestLagHistogram),
            ["secondary"] = new Dictionary<string, object?>
            {
                ["timePaired"] = row.Pair.Pairing.Paired,
                ["agreement"] = Round(row.TimeAgreement),
                ["unpairedParse"] = row.Pair.Pairing.UnpairedParse,
                ["unpairedOurs"] = row.Pair.Pairing.UnpairedOurs,
                ["buckets"] = new Dictionary<string, object?>
                {
                    ["inWindow"] = BucketJson(row.Pair.Pairing.InWindow),
                    ["outOfWindow"] = BucketJson(row.Pair.Pairing.OutOfWindow),
                },
            },
            ["coverage"] = Round(row.Pair.Coverage),
        };
    }

    private static Dictionary<string, object?> WindowAlignmentJson(IntentWindowAlignment window) => new()
    {
        ["window"] = window.Ordinal,
        ["parseStartMs"] = window.ParseStartMs,
        ["ourStartMs"] = window.OurStartMs,
        ["offsetMs"] = window.OffsetMs,
        ["offset"] = window.Offset,
        ["headline"] = window.Headline,
        ["parseGcds"] = window.ParseGcds,
        ["ourGcdsInParseInterval"] = window.OurGcdsInParseInterval,
        ["ourGcdsInOwnWindow"] = window.OurGcdsInOwnWindow,
        ["lcs"] = window.Lcs,
        ["lcsOfParse"] = Round(window.LcsOfParse),
        ["lcsOfMax"] = Round(window.LcsOfMax),
        ["prefixAligned"] = window.PrefixAligned,
        ["prefixMatched"] = window.PrefixMatched,
        ["prefixAgreement"] = Round(window.PrefixAgreement),
        ["bestLag"] = window.BestLag,
        ["bestLagMatched"] = window.BestLagMatched,
        ["parseShort"] = window.ParseShort,
        ["ourShort"] = window.OurShort,
    };

    private static Dictionary<string, object?> PrefixOrdinalJson(IntentOrdinalStats ordinal) => new()
    {
        ["k"] = ordinal.Ordinal,
        ["windows"] = ordinal.Windows,
        ["matched"] = ordinal.Matched,
        ["agreement"] = Round(ordinal.Agreement),
    };

    private static Dictionary<string, object?> LagJson(IntentLagStats lag) => new()
    {
        ["lag"] = lag.Lag,
        ["windows"] = lag.Windows,
        ["pairs"] = lag.Pairs,
        ["matched"] = lag.Matched,
        ["agreement"] = Round(lag.Agreement),
    };

    private static Dictionary<string, object?> BestLagHistogramJson(IReadOnlyList<int> histogram)
    {
        var byLag = new Dictionary<string, object?>(histogram.Count);
        for (var slot = 0; slot < histogram.Count; slot++)
            byLag[string.Format(CultureInfo.InvariantCulture, "{0}", slot - LagRadius)] = histogram[slot];
        return byLag;
    }

    private static Dictionary<string, object?> MixJson(IntentMix mix) => new()
    {
        ["total"] = mix.Total,
        ["filler"] = mix.Filler,
        ["maintain"] = mix.Maintain,
        ["burst"] = mix.Burst,
        ["defend"] = mix.Defend,
        ["fillerShare"] = Round(mix.Share(BardIntent.Filler)),
        ["maintainShare"] = Round(mix.Share(BardIntent.Maintain)),
        ["burstShare"] = Round(mix.Share(BardIntent.Burst)),
        ["defendShare"] = Round(mix.Share(BardIntent.Defend)),
    };

    private static Dictionary<string, object?> RunTotalsJson(int runId, IntentRunTotals run) => new()
    {
        ["run"] = runId,
        ["ourWindowStarts"] = run.OurWindowStarts.ToArray(),
        ["ourGcds"] = run.OurGcds,
        ["ourWindowGcds"] = run.OurWindowGcds,
        ["ourWindowMix"] = MixJson(run.OurWindowMix),
    };

    private static Dictionary<string, object?> RateGroupJson(IntentRateGroup group) => new()
    {
        ["group"] = group.Label,
        ["parseGcds"] = group.ParseGcds,
        ["inWindowParseGcds"] = group.InWindowParseGcds,
        ["prefixAligned"] = group.Aligned,
        ["prefixRate"] = Round(group.AlignedRate),
        ["timePaired"] = group.TimePaired,
        ["timePairedRate"] = Round(group.TimePairedRate),
    };

    private static Dictionary<string, object?> AlignmentJson(IntentAlignmentStats stats) => new()
    {
        ["windows"] = stats.Windows,
        ["headlineWindows"] = stats.HeadlineWindows,
        ["offsetOnlyWindows"] = stats.OffsetOnlyWindows,
        ["noOurWindowWindows"] = stats.NoOurWindowWindows,
        ["offsetWindows"] = stats.OffsetWindows,
        ["parseInWindow"] = stats.ParseInWindow,
        ["ourInParseInterval"] = stats.OurInParseInterval,
        ["ourInOwnWindow"] = stats.OurInOwnWindow,
        ["lcs"] = stats.Lcs,
        ["boundedDenominator"] = stats.BoundedDenominator,
        ["lcsOfParse"] = Round(stats.Agreement),
        ["lcsOfMax"] = Round(stats.BoundedAgreement),
        ["prefixAligned"] = stats.PrefixAligned,
        ["prefixMatched"] = stats.PrefixMatched,
        ["prefixAgreement"] = Round(stats.PrefixAgreement),
        ["parseShortWindows"] = stats.ParseShortWindows,
        ["ourShortWindows"] = stats.OurShortWindows,
        ["parseMix"] = MixJson(stats.ParseMix),
        ["ourInParseMix"] = MixJson(stats.OurInParseMix),
        ["ourMix"] = MixJson(stats.OurMix),
    };

    private static Dictionary<string, object?> BucketJson(IntentBucketStats stats) => new()
    {
        ["pairs"] = stats.Pairs,
        ["matched"] = stats.Matched,
        ["agreement"] = Round(stats.Agreement),
        ["parseGcds"] = stats.ParseGcds,
        ["pairedRate"] = Round(stats.PairedRate),
        ["parseBurst"] = stats.ParseBurst,
        ["ourBurst"] = stats.OurBurst,
        ["parseBurstShare"] = Round(stats.ParseBurstShare),
        ["ourBurstShare"] = Round(stats.OurBurstShare),
        ["denominator"] = "paired GCDs in this bucket (pairedRate: parse GCDs in this bucket)",
    };

    // 最近的我们窗起点。**这不是窗配对**：只用来回答"这一窗我们的猛者强击晚了/早了多少"。
    // 等距时取更早的那个起点，保证同输入逐位同输出。
    private static long NearestStart(IReadOnlyList<long> starts, long target)
    {
        var best = starts[0];
        var bestDelta = Math.Abs(best - target);
        for (var index = 1; index < starts.Count; index++)
        {
            var candidate = starts[index];
            var delta = Math.Abs(candidate - target);
            if (delta < bestDelta || (delta == bestDelta && candidate < best))
            {
                best = candidate;
                bestDelta = delta;
            }
        }

        return best;
    }

    // 意图序列的 LCS（只有相同意图才能配）。两行滚动数组：窗内发数很小，连分配都省掉。
    private static int LongestCommonSubsequence(
        IReadOnlyList<IntentGcd> parse,
        IReadOnlyList<int> parseIndices,
        IReadOnlyList<IntentGcd> ours,
        IReadOnlyList<int> ourIndices)
    {
        var parseCount = parseIndices.Count;
        var ourCount = ourIndices.Count;
        if (parseCount == 0 || ourCount == 0)
            return 0;

        var previous = new int[ourCount + 1];
        var current = new int[ourCount + 1];
        for (var left = 1; left <= parseCount; left++)
        {
            current[0] = 0;
            var parseIntent = parse[parseIndices[left - 1]].Intent;
            for (var right = 1; right <= ourCount; right++)
            {
                current[right] = parseIntent == ours[ourIndices[right - 1]].Intent
                    ? previous[right - 1] + 1
                    : Math.Max(previous[right], current[right - 1]);
            }

            (previous, current) = (current, previous);
        }

        return previous[ourCount];
    }

    // 固定 lag 的一致数：解析第 k 发对第 k+lag 发，k 走两侧都存在的槽。
    private static (int Pairs, int Matched) LagAgreement(
        IntentArm parse,
        IReadOnlyList<int> parseIndices,
        IntentArm ours,
        IReadOnlyList<int> ourIndices,
        int lag)
    {
        var first = Math.Max(1, 1 - lag);
        var last = Math.Min(parseIndices.Count, ourIndices.Count - lag);
        var pairs = 0;
        var matched = 0;
        for (var ordinal = first; ordinal <= last; ordinal++)
        {
            pairs++;
            if (parse.Gcds[parseIndices[ordinal - 1]].Intent
                == ours.Gcds[ourIndices[ordinal + lag - 1]].Intent)
            {
                matched++;
            }
        }

        return (pairs, matched);
    }

    private static void MergeRateGroups(List<IntentRateGroup> target, IReadOnlyList<IntentRateGroup> source)
    {
        foreach (var group in source)
        {
            var index = target.FindIndex(existing => string.Equals(existing.Label, group.Label, StringComparison.Ordinal));
            if (index < 0)
                target.Add(group);
            else
                target[index] += group;
        }
    }

    private static int WindowOrder(string label)
    {
        if (string.Equals(label, "out", StringComparison.Ordinal))
            return int.MaxValue;
        return int.TryParse(label.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? index
            : int.MaxValue - 1;
    }

    private static int WindowIndexAt(IReadOnlyList<IntentWindowAlignment> windows, long atMs)
    {
        for (var index = 0; index < windows.Count; index++)
        {
            if (atMs >= windows[index].ParseStartMs && atMs < windows[index].ParseStartMs + BurstWindowMs)
                return index;
        }

        return -1;
    }

    private static int DecileOf(long atMs, long durationMs)
    {
        if (durationMs <= 1)
            return 0;
        var index = (int)(atMs * 10 / durationMs);
        return Math.Clamp(index, 0, 9);
    }

    private static string Pct(double value) =>
        (100d * value).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static double Round(double value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    // 一个桶的可变累加器：只在 Compare 里活一次，对外仍是不可变记录。
    private sealed class BucketTally
    {
        private readonly int _parseGcds;
        private readonly int _ourGcds;
        private int _pairs;
        private int _matched;
        private int _parseBurst;
        private int _ourBurst;

        public BucketTally(int parseGcds, int ourGcds)
        {
            _parseGcds = parseGcds;
            _ourGcds = ourGcds;
        }

        public void Add(IntentGcdPair pair)
        {
            _pairs++;
            if (pair.Parse.Intent == BardIntent.Burst)
                _parseBurst++;
            if (pair.Ours.Intent == BardIntent.Burst)
                _ourBurst++;
            if (pair.Parse.Intent == pair.Ours.Intent)
                _matched++;
        }

        public IntentBucketStats ToStats() => new(_pairs, _matched, _parseBurst, _ourBurst, _parseGcds, _ourGcds);
    }
}
