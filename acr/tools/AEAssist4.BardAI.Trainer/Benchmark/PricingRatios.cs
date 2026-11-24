using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-benchmark` 的两个比值，分开命名、分开打印：<see cref="BasisRatio"/> = recordedBase ÷ simPriced，
/// 是两把尺子的基差，只作参考、任何门都不读；<see cref="AiRatio"/> = policy ÷ simPriced，分子分母是同一把尺子。
/// 两个数不同，混着读就会把"尺子差"说成"策略差"。
/// </summary>
public sealed record PricingRatios(double SimPricedMean, double RecordedBaseMean, double PolicyPotency)
{
    /// <summary>基差比 = 记录口径 ÷ sim-priced（参考；分母为 0 时返回 0）。</summary>
    public double BasisRatio => SimPricedMean <= 0d ? 0d : RecordedBaseMean / SimPricedMean;

    /// <summary>`aiRatio` = 策略 ÷ sim-priced（只用 sim-priced；分母为 0 时返回 0）。</summary>
    public double AiRatio => SimPricedMean <= 0d ? 0d : PolicyPotency / SimPricedMean;
}

/// <summary>
/// `fflogs-benchmark` 报告那两行的唯一装配处：recordedBase 只进 <see cref="BasisLine"/>，
/// 改多少都不动 <see cref="PricingRatios.AiRatio"/>。
/// </summary>
public sealed record PricingReadout(PricingRatios Ratios, string BasisLine, string AiLine)
{
    /// <summary>装配两个比值与它们的打印行（ASCII、<see cref="CultureInfo.InvariantCulture"/>）。</summary>
    public static PricingReadout Assemble(double simPricedMean, double recordedBaseMean, double policyPotency)
    {
        var ratios = new PricingRatios(simPricedMean, recordedBaseMean, policyPotency);
        return new PricingReadout(
            ratios,
            string.Format(
                CultureInfo.InvariantCulture,
                "basis ratio (recorded-base / sim-priced) = {0:0} / {1:0} = {2:0.000} "
                + "(reference only: two different rulers, no gate reads this)",
                recordedBaseMean,
                simPricedMean,
                ratios.BasisRatio),
            string.Format(
                CultureInfo.InvariantCulture,
                "ai ratio (policy / sim-priced) = {0:0} / {1:0} = {2:0.000} ({3:0.0}%)",
                policyPotency,
                simPricedMean,
                ratios.AiRatio,
                100d * ratios.AiRatio));
    }
}
