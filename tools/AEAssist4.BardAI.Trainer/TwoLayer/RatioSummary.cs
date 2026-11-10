namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>逐副本威力比 R 的分布读数：中位数与单侧 95% bootstrap 区间。</summary>
public sealed record RatioSummary(
    int Count,
    double Min,
    double Max,
    double Median,
    double Mean,
    double LowerOneSided95Median,
    double UpperOneSided95Median,
    double FractionBelowOne);
