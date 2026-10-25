using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-benchmark` 的两个比值，**分开命名、分开打印**：
///
///   * <see cref="BasisRatio"/> = recordedBase ÷ simPriced：两把尺子的**基差**。只作参考，
///     任何门都不读它——记录口径不含 DoT 跳伤，且每个带档位的动作只按基础值计（见
///     <see cref="RecordedCastsBasePotency"/>）。
///   * <see cref="AiRatio"/> = policy ÷ simPriced：策略读数，分子分母是同一把尺子（重放世界账）。
///
/// 两个数不同（lindwurm 上 1.176 vs 1.346），混着读就会把"尺子差"说成"策略差"。
/// 后者才是 `aiRatio`；前者只是让人看见尺子差多少。
/// </summary>
public sealed record PricingRatios(double SimPricedMean, double RecordedBaseMean, double PolicyPotency)
{
    /// <summary>基差比 = 记录口径 ÷ sim-priced（参考；分母为 0 时返回 0）。</summary>
    public double BasisRatio => SimPricedMean <= 0d ? 0d : RecordedBaseMean / SimPricedMean;

    /// <summary>`aiRatio` = 策略 ÷ sim-priced（**只用 sim-priced**；分母为 0 时返回 0）。</summary>
    public double AiRatio => SimPricedMean <= 0d ? 0d : PolicyPotency / SimPricedMean;
}

/// <summary>
/// `fflogs-benchmark` 报告里那两行的**唯一装配处**：Program 只把三个读数交给
/// <see cref="Assemble"/>，不自己拼比值行。这样"`aiRatio` 只由 policy / sim-priced 决定"
/// 能被一个纯函数钉住——recordedBase 只进 <see cref="BasisLine"/>，改多少都不动
/// <see cref="PricingRatios.AiRatio"/>。
/// </summary>
public sealed record PricingReadout(PricingRatios Ratios, string BasisLine, string AiLine)
{
    /// <summary>
    /// 装配两个比值与它们的打印行（ASCII、<see cref="CultureInfo.InvariantCulture"/>）。
    /// 参数名就是语义：`policyPotency` 只做 `aiRatio` 的分子，`recordedBaseMean` 只做基差比的分子。
    /// </summary>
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
