namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 连续维的坐标换算：旋钮的整数值 ↔ CMA-ES 用的归一化 [0,1] 坐标。
///
/// 归一化让 σ 与旋钮的实际量纲解耦（窗头槽位是 0..3，绝峰箭门槛是 0..30000）；
/// 反算时四舍五入并钳在区间内，所以样本永远是合法旋钮值。
/// </summary>
internal static class GenomeCoordinate
{
    /// <summary>整数值 → [0,1]；区间退化成单点时返回 0。</summary>
    public static double Normalize(long value, (long Min, long Max) range)
    {
        var span = range.Max - range.Min;
        if (span <= 0)
        {
            return 0.0;
        }

        return Math.Clamp((value - range.Min) / (double)span, 0.0, 1.0);
    }

    /// <summary>[0,1] → 整数旋钮值：四舍五入后钳在区间内。</summary>
    public static long Denormalize(double position, (long Min, long Max) range)
    {
        var span = range.Max - range.Min;
        if (span <= 0)
        {
            return range.Min;
        }

        var scaled = range.Min + Math.Clamp(position, 0.0, 1.0) * span;
        return Math.Clamp((long)Math.Round(scaled, MidpointRounding.AwayFromZero), range.Min, range.Max);
    }
}
