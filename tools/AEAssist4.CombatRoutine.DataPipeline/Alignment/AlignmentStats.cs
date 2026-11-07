using System.Globalization;

namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>读数统计的共用原语：最近秩分位、判定带份额与数字格式化；空样本一律给 null，不补 0。</summary>
public static class AlignmentStats
{
    /// <summary>描述一组样本：样本数、中位、5/95 分位与判定带份额。</summary>
    public static FactStat Describe(string label, IReadOnlyList<double> values, double? share)
    {
        ArgumentNullException.ThrowIfNull(values);
        var sorted = values.Order().ToArray();
        return new FactStat(
            label,
            sorted.Length,
            AlignmentQuantiles.Round(AlignmentQuantiles.Nearest(sorted, 0.50), 3),
            AlignmentQuantiles.Round(AlignmentQuantiles.Nearest(sorted, 0.05), 3),
            AlignmentQuantiles.Round(AlignmentQuantiles.Nearest(sorted, 0.95), 3),
            AlignmentQuantiles.Round(share, 4));
    }

    /// <summary>最近秩中位；空样本返回 null。</summary>
    public static double? Median(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return AlignmentQuantiles.Nearest(values.Order().ToArray(), 0.50);
    }

    /// <summary>|v − center| ≤ band 的样本份额；空样本返回 null。</summary>
    public static double? Share(IReadOnlyList<double> values, double center, double band)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return null;
        var within = values.Count(value => Math.Abs(value - center) <= band);
        return (double)within / values.Count;
    }

    /// <summary>按固定小数位输出（不随区域设置变化）；null 输出"无"。</summary>
    public static string Format(double? value) =>
        value is { } number ? number.ToString("0.###", CultureInfo.InvariantCulture) : "无";
}
