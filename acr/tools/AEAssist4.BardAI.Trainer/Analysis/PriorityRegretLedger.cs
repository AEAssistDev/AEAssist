namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 逐决策点的后悔值 ledger：收集、按桶聚合、按 regret 排序，并守住 <c>best ≥ greedy − ε</c> 这条门。
///
/// <para>
/// 排序一律带显式 tie-breaker（regret 降序 → 时刻升序 → 桶键序 → 动作 id），所以同一份输入
/// 排出来的前 N 条是确定的——不会有"两次跑同一命令、前 20 条顺序不同"这种事。
/// </para>
/// <para>
/// 只有两侧都拿到模型分的条目（<see cref="PriorityRegretEntry.Scored"/>）参与 regret 的均值、总和、
/// 排序与门；贪心没出手、或贪心动作在模型里不可评的条目只计条数。这样"没测到"不会以 0 混进均值。
/// </para>
/// </summary>
internal sealed class PriorityRegretLedger
{
    /// <summary>后悔值的容差：低于 −ε 才算 bug（同尺两次打分，浮点上允许这点噪声）。</summary>
    public const double Tolerance = 1e-6;

    private readonly List<PriorityRegretEntry> _entries = [];

    /// <summary>ledger 里的全部决策点（按记录顺序）。</summary>
    public IReadOnlyList<PriorityRegretEntry> Entries => _entries;

    /// <summary>决策点条数（含不可评的那些）。</summary>
    public int Count => _entries.Count;

    /// <summary>两侧都有模型分、真正参与 regret 统计的条数。</summary>
    public int ScoredCount => CountScored(_entries);

    /// <summary>没有可比基线的条数（贪心没出手 / 贪心动作不可评）。</summary>
    public int UnscoredCount => _entries.Count - ScoredCount;

    /// <summary>ledger 是否为空（空的时候报告不渲染这一节，默认档的 md 因此逐字节不变）。</summary>
    public bool IsEmpty => _entries.Count == 0;

    /// <summary>记一个决策点。</summary>
    public void Add(PriorityRegretEntry entry) => _entries.Add(entry);

    /// <summary>按 regret 降序取前 <paramref name="count"/> 条（不可评的条目不参与排名）。</summary>
    public IReadOnlyList<PriorityRegretEntry> Top(int count)
    {
        var ordered = new List<PriorityRegretEntry>(ScoredCount);
        foreach (var entry in _entries)
        {
            if (entry.Scored)
                ordered.Add(entry);
        }

        ordered.Sort(CompareEntries);
        if (count >= 0 && ordered.Count > count)
            ordered.RemoveRange(count, ordered.Count - count);

        return ordered;
    }

    /// <summary>
    /// 按桶聚合：条数、两种"没有可比基线"的条数，以及只在可评条目上算的平均/最大/总 regret；
    /// 按总 regret 降序，同值按键序。
    /// </summary>
    public IReadOnlyList<PriorityRegretBucket> Buckets()
    {
        var order = new List<string>();
        var accumulators = new Dictionary<string, Accumulator>(StringComparer.Ordinal);

        foreach (var entry in _entries)
        {
            var key = entry.Bucket;
            if (!accumulators.TryGetValue(key, out var accumulator))
            {
                order.Add(key);
                accumulator = new Accumulator(entry.Type, entry.Phase);
                accumulators[key] = accumulator;
            }

            accumulator.Count++;
            if (entry.GreedyActionId == 0)
                accumulator.Idle++;
            else if (!entry.Scored)
                accumulator.Unscored++;

            if (!entry.Scored)
                continue;

            accumulator.Scored++;
            accumulator.Total += entry.Regret;
            accumulator.Max = Math.Max(accumulator.Max, entry.Regret);
        }

        var rows = new List<PriorityRegretBucket>(order.Count);
        foreach (var key in order)
        {
            var accumulator = accumulators[key];
            var mean = accumulator.Scored == 0 ? double.NaN : accumulator.Total / accumulator.Scored;
            var max = accumulator.Scored == 0 ? double.NaN : accumulator.Max;
            rows.Add(new PriorityRegretBucket(
                accumulator.Type,
                accumulator.Phase,
                accumulator.Count,
                accumulator.Scored,
                mean,
                max,
                accumulator.Total,
                accumulator.Idle,
                accumulator.Unscored));
        }

        rows.Sort(static (left, right) =>
        {
            var byTotal = right.TotalRegret.CompareTo(left.TotalRegret);
            return byTotal != 0 ? byTotal : string.CompareOrdinal(left.Key, right.Key);
        });

        return rows;
    }

    /// <summary>可评条目里低于 −ε 的条数；非 0 就是 bug（不可评的条目没有差值，不参与）。</summary>
    public int Negatives
    {
        get
        {
            var negatives = 0;
            foreach (var entry in _entries)
            {
                if (entry.Scored && entry.Regret < -Tolerance)
                    negatives++;
            }

            return negatives;
        }
    }

    /// <summary>门：没有一条可评条目的 regret 掉到 −ε 以下。</summary>
    public bool Passed => Negatives == 0;

    /// <summary>可评条目的 regret 总和（负数说明尺子坏了，报告会把它喊出来）。</summary>
    public double TotalRegret
    {
        get
        {
            var total = 0d;
            foreach (var entry in _entries)
            {
                if (entry.Scored)
                    total += entry.Regret;
            }

            return total;
        }
    }

    private static int CountScored(List<PriorityRegretEntry> entries)
    {
        var scored = 0;
        foreach (var entry in entries)
        {
            if (entry.Scored)
                scored++;
        }

        return scored;
    }

    // 排序口径：regret 降序 → 时刻升序 → 桶键序 → 最优动作 id，全序且不依赖容器遍历。
    private static int CompareEntries(PriorityRegretEntry left, PriorityRegretEntry right)
    {
        var byRegret = right.Regret.CompareTo(left.Regret);
        if (byRegret != 0)
            return byRegret;

        var byTime = left.AtMs.CompareTo(right.AtMs);
        if (byTime != 0)
            return byTime;

        var byBucket = string.CompareOrdinal(left.Bucket, right.Bucket);
        if (byBucket != 0)
            return byBucket;

        var byBest = left.BestActionId.CompareTo(right.BestActionId);
        return byBest != 0 ? byBest : left.GreedyActionId.CompareTo(right.GreedyActionId);
    }

    // 一个桶的累加器：条数与两种"没测到"分开数，regret 只在可评条目上累加。
    private sealed class Accumulator(string type, string phase)
    {
        public string Type { get; } = type;

        public string Phase { get; } = phase;

        public int Count;

        public int Scored;

        public int Idle;

        public int Unscored;

        public double Total;

        public double Max = double.NegativeInfinity;
    }
}
