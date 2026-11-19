namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>最近秩分位（nearest-rank）。空样本返回 null，不补 0；输入须已升序。</summary>
public static class AlignmentQuantiles
{
    /// <summary>取 `p` 分位（0–1）。</summary>
    public static double? Nearest(IReadOnlyList<double> sorted, double p)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        if (sorted.Count == 0)
            return null;
        var rank = Math.Clamp((int)Math.Ceiling(p * sorted.Count), 1, sorted.Count);
        return sorted[rank - 1];
    }

    /// <summary>四舍五入到指定位数；null 原样返回。</summary>
    public static double? Round(double? value, int digits) =>
        value is { } v ? Math.Round(v, digits) : null;
}
