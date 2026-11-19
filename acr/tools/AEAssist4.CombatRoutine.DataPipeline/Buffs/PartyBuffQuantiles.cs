namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>
/// 分位算术：nearest-rank（升序第 `ceil(percent/100 * n)` 个，1 起），不是插值分位。
/// 选它是为了和仓库现有的 `brd-kpi-v1` / `brd-fidelity-v1` 同口径：分位落在真实观测值上，
/// 评测侧取 p50 就等于取某一份 parse 的起始毫秒。空样本返回全 null，不写 0。
/// </summary>
public static class PartyBuffQuantiles
{
    /// <summary>把样本折成 `min / p10 / p25 / p50 / p75 / p90 / max / n`；内部先升序复制，不改调用方列表。</summary>
    public static PartyBuffDistribution Describe(IReadOnlyList<long> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return new PartyBuffDistribution(0, null, null, null, null, null, null, null);

        var ordered = new long[values.Count];
        for (var index = 0; index < values.Count; index++)
            ordered[index] = values[index];
        Array.Sort(ordered);

        return new PartyBuffDistribution(
            ordered.Length,
            ordered[0],
            NearestRank(ordered, 10),
            NearestRank(ordered, 25),
            NearestRank(ordered, 50),
            NearestRank(ordered, 75),
            NearestRank(ordered, 90),
            ordered[^1]);
    }

    /// <summary>
    /// 已升序样本的 nearest-rank：`rank = ceil(percent/100 * n)`，取 `ordered[rank - 1]`。
    /// `percent` 必须在 (0, 100]；空样本抛 `ArgumentException`（报告层用 `Describe` 处理空集）。
    /// </summary>
    public static long NearestRank(IReadOnlyList<long> ordered, int percent)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        if (ordered.Count == 0)
            throw new ArgumentException("at least one sample is required.", nameof(ordered));
        if (percent <= 0 || percent > 100)
            throw new ArgumentOutOfRangeException(nameof(percent), "percent must be in (0, 100].");

        var rank = (int)Math.Ceiling(percent / 100d * ordered.Count);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Count - 1)];
    }
}
