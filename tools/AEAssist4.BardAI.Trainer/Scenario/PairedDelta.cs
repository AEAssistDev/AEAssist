namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一组**配对差** Δ_i 的摘要：中位/均值/极值、两个区间、以及符号检验。
///
/// <para>
/// 配对差的定义是"同一 parse 上候选减基线"，所以这里没有"比值"这个量，只有差。
/// 跨副本的离散（单副本对 20 副本中位差 0.54% / 1.70% / 1.27%）是**副本之间**的方差：
/// 同 parse 相减之后它就不再出现在 Δ 里，剩下的才是这一项改动本身的效应。
/// </para>
/// <para>
/// 符号检验是精确双侧二项检验，零差**既不算正也不算负**：同一装配配自己时
/// <see cref="Zero"/> = n、<see cref="Positive"/> = 0、p = 1。这一条是"配对工具没把噪声
/// 当成信号"的自检（旧口径下 20 副本里 20 个为正才敢说正向，但那 20 个读数是**独立运行**的）。
/// </para>
/// </summary>
/// <param name="Count">Δ 个数（参与统计的 parse 数）。</param>
/// <param name="Positive">Δ &gt; 0 的个数。</param>
/// <param name="Negative">Δ &lt; 0 的个数。</param>
/// <param name="Zero">Δ = 0 的个数。</param>
/// <param name="Median">Δ 的中位。</param>
/// <param name="Mean">Δ 的均值。</param>
/// <param name="Min">Δ 的最小值。</param>
/// <param name="Max">Δ 的最大值。</param>
/// <param name="MedianLower90">中位的 5% 分位（bootstrap）。</param>
/// <param name="MedianUpper90">中位的 95% 分位（bootstrap）。</param>
/// <param name="MeanLower95">均值的 2.5% 分位（bootstrap）。</param>
/// <param name="MeanUpper95">均值的 97.5% 分位（bootstrap）。</param>
/// <param name="SignTestPValue">精确双侧符号检验的 p 值。</param>
internal sealed record PairedDelta(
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
    /// <summary>空集（没有可配对的 parse）。</summary>
    public static PairedDelta Empty { get; } = new(
        0, 0, 0, 0,
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN);

    /// <summary>摘要一组配对差。</summary>
    /// <param name="deltas">逐 parse 的 Δ；空表返回 <see cref="Empty"/>。</param>
    public static PairedDelta Of(IReadOnlyList<double> deltas)
    {
        ArgumentNullException.ThrowIfNull(deltas);
        if (deltas.Count == 0)
            return Empty;

        var summary = RatioBootstrap.Summarize(
            deltas,
            ScenarioConstants.BootstrapSeed,
            ScenarioConstants.BootstrapResamples);
        var mean = PairedStats.Bootstrap(
            deltas,
            ScenarioConstants.BootstrapResamples,
            effectiveSamples: deltas.Count);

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
    /// 精确双侧符号检验（零假设 p = 1/2，n = 正 + 负，零差剔除）：
    /// p = min(1, 2 × Σ_{i≤k} C(n,i) / 2^n)，k = min(正, 负)。
    /// </summary>
    /// <param name="positive">Δ &gt; 0 的个数。</param>
    /// <param name="negative">Δ &lt; 0 的个数。</param>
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
