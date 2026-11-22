namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把悔值 ledger 聚成模式：键是 `(车道, 贪心族→重解族, 相位桶, 具体动作对)`，四段都来自 ledger 条目本身。
///
/// <para>
/// 分组用 `GroupBy` + 字符串比较（Ordinal），排序是 `总悔值降序 → 可评条数降序 → 键序`：
/// 同一份 ledger 在任何机器上聚出同一张表，不含浮点累加顺序的偶然性（每条模式的求和顺序 =
/// ledger 条目顺序，ledger 本身已经是确定性的）。
/// </para>
/// </summary>
internal static class GenePatternMiner
{
    /// <summary>把 ledger 聚成模式表（已排序，未过滤）。</summary>
    public static IReadOnlyList<GenePattern> Mine(PriorityRegretLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        var patterns = ledger.Entries
            .GroupBy(KeyOf, StringComparer.Ordinal)
            .Select(group => Build(group.Key, group))
            .ToList();

        patterns.Sort(static (left, right) =>
        {
            var byRegret = right.TotalRegret.CompareTo(left.TotalRegret);
            if (byRegret != 0)
                return byRegret;
            var bySupport = right.ScoredCount.CompareTo(left.ScoredCount);
            return bySupport != 0 ? bySupport : string.CompareOrdinal(left.Key, right.Key);
        });

        return patterns;
    }

    // 分组键：车道 | 贪心族 | 重解族 | 相位桶 | 贪心动作 | 重解动作。
    // 用不可见分隔符拼一根字符串而不是元组：`GroupBy` 的相等性要跨运行稳定，
    // 而相位桶与动作键里不含 `|`，拼起来不会歧义。
    private static string KeyOf(PriorityRegretEntry entry) => string.Concat(
        entry.Lane,
        "|",
        GeneFamilies.Name(GeneFamilies.OfKey(entry.GreedyKey)),
        "|",
        GeneFamilies.Name(GeneFamilies.OfKey(entry.BestKey)),
        "|",
        entry.Phase,
        "|",
        entry.GreedyKey,
        "|",
        entry.BestKey);

    private static GenePattern Build(string key, IEnumerable<PriorityRegretEntry> entries)
    {
        var count = 0;
        var scored = 0;
        var total = 0d;
        var minAtMs = long.MaxValue;
        var maxAtMs = long.MinValue;
        var sample = default(PriorityRegretEntry)!;

        foreach (var entry in entries)
        {
            if (count == 0)
                sample = entry;
            count++;
            if (entry.Scored)
            {
                scored++;
                total += entry.Regret;
            }

            if (entry.AtMs < minAtMs)
                minAtMs = entry.AtMs;
            if (entry.AtMs > maxAtMs)
                maxAtMs = entry.AtMs;
        }

        return new GenePattern(
            sample.Lane,
            GeneFamilies.OfKey(sample.GreedyKey),
            GeneFamilies.OfKey(sample.BestKey),
            sample.Phase,
            sample.GreedyKey,
            sample.BestKey,
            count,
            scored,
            scored > 0 ? total : double.NaN,
            scored > 0 ? total / scored : double.NaN,
            minAtMs,
            maxAtMs);
    }
}
