namespace AEAssist4.BardAI.Trainer;

/// <summary>一项 R 读数在一个集合上的分布：样本数、缺失数（显式计数，不补 0）与分位。</summary>
public sealed record RReadMetricSummary
{
    /// <summary>指标名。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>单位（ms / count / ratio / charges …）。</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>有效样本数。</summary>
    public int N { get; init; }

    /// <summary>缺失样本数（世界读不出或分母为 0）。</summary>
    public int Missing { get; init; }

    /// <summary>最小值（N=0 时 null）。</summary>
    public double? Min { get; init; }

    /// <summary>25 分位（N=0 时 null）。</summary>
    public double? P25 { get; init; }

    /// <summary>中位数（N=0 时 null）。</summary>
    public double? Median { get; init; }

    /// <summary>75 分位（N=0 时 null）。</summary>
    public double? P75 { get; init; }

    /// <summary>最大值（N=0 时 null）。</summary>
    public double? Max { get; init; }
}
