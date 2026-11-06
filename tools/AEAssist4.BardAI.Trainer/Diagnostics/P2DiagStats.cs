namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>诊断用的基础统计（纯函数）：分位数采用线性插值，空输入返回 NaN。</summary>
public static class P2DiagStats
{
    /// <summary>第 <paramref name="percentile"/> 分位（0..1）。</summary>
    public static double Percentile(IEnumerable<double> values, double percentile)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        if (sorted.Length == 0)
            return double.NaN;
        var rank = (sorted.Length - 1) * percentile;
        var lower = (int)Math.Floor(rank);
        var upper = (int)Math.Ceiling(rank);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (rank - lower);
    }

    /// <summary>算术均值；空输入返回 NaN。</summary>
    public static double Mean(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }
}
