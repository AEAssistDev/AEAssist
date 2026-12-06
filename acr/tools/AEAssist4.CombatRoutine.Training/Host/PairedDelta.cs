namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 一组配对差 Δ_i 的摘要：中位/均值/极值、两个区间、以及符号检验。
/// 配对差是"同一 parse 上候选减基线"，所以这里没有比值只有差；同 parse 相减之后副本之间的方差不再出现在 Δ 里。
/// 符号检验是精确双侧二项检验，零差既不算正也不算负：同一装配配自己时 <see cref="Zero"/> = n、p = 1。
/// </summary>
/// <param name="MedianLower90">中位的 5% 分位（bootstrap）。</param>
/// <param name="MedianUpper90">中位的 95% 分位（bootstrap）。</param>
/// <param name="MeanLower95">均值的 2.5% 分位（bootstrap）。</param>
/// <param name="MeanUpper95">均值的 97.5% 分位（bootstrap）。</param>
public sealed record PairedDelta(
    int Count,
    int Positive,
    int Negative,
    int Zero,
    double Median,
    double Mean,
    double Min,
    double Max,
    double MedianLower90,
    double MedianUpper90,
    double MeanLower95,
    double MeanUpper95,
    double SignTestPValue)
{
    /// <summary>默认中位数区间 bootstrap 种子。</summary>
    public const ulong DefaultBootstrapSeed = 0x0B00_7511_0004UL;

    /// <summary>默认 bootstrap 重采样次数。</summary>
    public const int DefaultBootstrapResamples = 2000;

    /// <summary>空集（没有可配对的 parse）。</summary>
    public static PairedDelta Empty { get; } = new(
        0, 0, 0, 0,
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN);

    /// <summary>摘要一组配对差；空表返回 <see cref="Empty"/>。</summary>
    public static PairedDelta Of(
        IReadOnlyList<double> deltas,
        ulong seed = DefaultBootstrapSeed,
        int resamples = DefaultBootstrapResamples)
    {
        ArgumentNullException.ThrowIfNull(deltas);
        if (deltas.Count == 0)
            return Empty;

        var summary = RatioBootstrap.Summarize(deltas, seed, resamples);
        var mean = PairedStats.Bootstrap(deltas, resamples, effectiveSamples: deltas.Count);

        var positive = 0;
        var negative = 0;
        foreach (var delta in deltas)
        {
            if (delta > 0d)
                positive++;
            else if (delta < 0d)
                negative++;
        }

        return new PairedDelta(
            deltas.Count,
            positive,
            negative,
            deltas.Count - positive - negative,
            summary.Median,
            summary.Mean,
            summary.Min,
            summary.Max,
            summary.LowerOneSided95Median,
            summary.UpperOneSided95Median,
            mean.Lower,
            mean.Upper,
            SignTestPValueOf(positive, negative));
    }

    /// <summary>
    /// 精确双侧符号检验（零假设 p = 1/2，n = 正 + 负，零差剔除）：p = min(1, 2 × Σ_{i≤k} C(n,i) / 2^n)，k = min(正, 负)。
    /// </summary>
    public static double SignTestPValueOf(int positive, int negative)
    {
        if (positive < 0 || negative < 0)
            throw new ArgumentOutOfRangeException(nameof(positive), "sign test counts must not be negative.");

        var n = positive + negative;
        if (n == 0)
            return 1d;

        var k = Math.Min(positive, negative);
        var term = Math.Pow(0.5d, n);
        var tail = term;
        for (var i = 1; i <= k; i++)
        {
            term *= (double)(n - i + 1) / i;
            tail += term;
        }

        return Math.Min(1d, 2d * tail);
    }
}
