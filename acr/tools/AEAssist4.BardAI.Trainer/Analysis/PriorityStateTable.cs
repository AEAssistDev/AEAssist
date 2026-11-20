namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 状态表的一行：某个状态桶、某条车道上，排在第几位的动作与它在求解轨迹里出现的次数。
/// </summary>
internal sealed record PriorityStateEntry(PriorityStateBucket Bucket, bool IsGcd, uint ActionId, string Key, int Count);

/// <summary>
/// 求解结果的**状态索引**形态：桶 → 该桶下按出现次数排好序的动作优先级。
///
/// <para>
/// 真实世界能执行的对象是"看状态选动作"的策略，不是按毫秒查的时刻表——时刻表在回放里会被动画锁、
/// 排队与候选域裁剪往后挪，挪过一次就整表错位。把 beam 的轨迹投影成这张表以后，回放侧每个决策点
/// 只要算出同一个桶、取表里第一个"当帧真的可选"的动作就行，容差从 ±epoch 降到零。
/// </para>
/// <para>
/// 排序只用出现次数（同数按动作 id 升序），不掺价值：次数是求解轨迹自己的投票，掺了价值就变成
/// 又一层手调权重，蒸馏到 S3 时也不好解释。
/// </para>
/// </summary>
internal sealed class PriorityStateTable
{
    private readonly Dictionary<(PriorityStateBucket Bucket, bool IsGcd), List<PriorityStateEntry>> _rows = [];

    /// <summary>空表（由求解器往里写行）。</summary>
    public PriorityStateTable()
    {
    }

    /// <summary>桶数（GCD 与 oGCD 分开计的"格"数）。</summary>
    public int BucketCount => _rows.Count;

    /// <summary>表里的行数（桶 × 车道 × 不同动作）。</summary>
    public int EntryCount { get; private set; }

    /// <summary>从一条求解轨迹建表（按出现次数排序；没有轨迹证据的动作不会出现在表里）。</summary>
    public static PriorityStateTable Build(IReadOnlyList<PriorityBeamDecision> trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var table = new PriorityStateTable();
        var tally = new Dictionary<(PriorityStateBucket, bool, uint), int>();
        var keys = new Dictionary<uint, string>();

        foreach (var decision in trace)
        {
            var key = (decision.Bucket, decision.IsGcd, decision.ActionId);
            tally[key] = tally.TryGetValue(key, out var count) ? count + 1 : 1;
            keys[decision.ActionId] = decision.Key;
        }

        foreach (var ((bucket, isGcd, actionId), count) in tally)
        {
            var row = (bucket, isGcd);
            if (!table._rows.TryGetValue(row, out var entries))
            {
                entries = [];
                table._rows[row] = entries;
            }
            entries.Add(new PriorityStateEntry(bucket, isGcd, actionId, keys[actionId], count));
        }

        foreach (var entries in table._rows.Values)
        {
            entries.Sort(static (left, right) => left.Count != right.Count
                ? right.Count.CompareTo(left.Count)
                : left.ActionId.CompareTo(right.ActionId));
            table.EntryCount += entries.Count;
        }

        return table;
    }

    /// <summary>取某个桶在某条车道上的动作优先级（没有这个桶就返回 false）。</summary>
    public bool TryGet(PriorityStateBucket bucket, bool isGcd, out IReadOnlyList<PriorityStateEntry> entries)
    {
        if (_rows.TryGetValue((bucket, isGcd), out var row))
        {
            entries = row;
            return true;
        }

        entries = [];
        return false;
    }

    /// <summary>
    /// 直接写一整行（模型排好序的候选表）：顺序就是优先级，<c>Count</c> 记成反序名次，
    /// 只为让报告与"按出现次数"的表共用同一列。
    /// </summary>
    public void SetRanking(PriorityStateBucket bucket, bool isGcd, IReadOnlyList<PriorityStateEntry> ranking)
    {
        ArgumentNullException.ThrowIfNull(ranking);
        if (_rows.Remove((bucket, isGcd), out var previous))
            EntryCount -= previous.Count;
        _rows[(bucket, isGcd)] = [.. ranking];
        EntryCount += ranking.Count;
    }

    /// <summary>按桶键升序列出全部行（报告用，输出稳定）。</summary>
    public IReadOnlyList<PriorityStateEntry> Entries()
    {
        var all = new List<PriorityStateEntry>(EntryCount);
        foreach (var entries in _rows.Values)
            all.AddRange(entries);
        all.Sort(static (left, right) =>
        {
            var byBucket = string.CompareOrdinal(left.Bucket.Key, right.Bucket.Key);
            if (byBucket != 0)
                return byBucket;
            if (left.IsGcd != right.IsGcd)
                return left.IsGcd ? -1 : 1;
            return left.Count != right.Count ? right.Count.CompareTo(left.Count) : left.ActionId.CompareTo(right.ActionId);
        });
        return all;
    }
}
