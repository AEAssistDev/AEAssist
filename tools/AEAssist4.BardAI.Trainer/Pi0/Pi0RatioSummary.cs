namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// 逐副本威力比 R = π₀ 威力 / 参考威力 的分布读数。
/// <see cref="LowerOneSided95Median"/> 为对中位数做 bootstrap 重采样后取 5% 分位（单侧 95% 下界）；
/// <see cref="FractionBelowOne"/> 为 R &lt; 1 的副本占比。
/// </summary>
public sealed record Pi0RatioSummary(
    int Count,
    double Min,
    double Max,
    double Median,
    double Mean,
    double LowerOneSided95Median,
    double UpperOneSided95Median,
    double FractionBelowOne);
