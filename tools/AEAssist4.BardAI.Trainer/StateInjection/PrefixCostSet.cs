namespace AEAssist4.BardAI.Trainer;

/// <summary>P0-④ 单个参考集的前缀成本汇总（见 <see cref="PrefixCostReport"/>）。</summary>
public sealed class PrefixCostSet
{
    /// <summary>参考集名（`reference` / `reference-101` / `reference-102`）。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>数据源（仓库相对路径）。</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>参考集里的 parse 总数。</summary>
    public int Parses { get; init; }

    /// <summary>实际测量数（受 `--limit` 约束）。</summary>
    public int Measured { get; init; }

    /// <summary>本集全部切点数。</summary>
    public int CutCount { get; init; }

    /// <summary>本集切点前缀耗时中位数（毫秒）。</summary>
    public double MedianPrefixMs { get; init; }

    /// <summary>本集切点前缀耗时均值（毫秒）。</summary>
    public double MeanPrefixMs { get; init; }

    /// <summary>本集整条重放耗时中位数（毫秒）。</summary>
    public double MedianFullMs { get; init; }

    /// <summary>本集 K 个采样点估算总成本（单核秒）。</summary>
    public double EstimatedSecondsForSamplePoints { get; init; }

    /// <summary>本集同前缀两次运行不一致的切点数。</summary>
    public int SameRunMismatches { get; init; }

    /// <summary>本集前缀与整条重放历史不一致的切点数。</summary>
    public int PrefixOfFullMismatches { get; init; }

    /// <summary>每份 parse 的测量。</summary>
    public List<PrefixCostParse> Lines { get; init; } = [];
}
