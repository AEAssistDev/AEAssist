namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数的一个集合报告（写入 artifacts/reports/r-read/&lt;set&gt;.json）：逐 parse 行 + 集合汇总。</summary>
public sealed record RReadSetReport
{
    /// <summary>集合名（reference / reference-101 / reference-102）。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>数据源路径（仓库相对）。</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>口径说明：重放方式、窗定义、已知偏差（人读）。</summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>源文件中的 parse 总数。</summary>
    public int Parses { get; init; }

    /// <summary>实际重放并出读数的 parse 数。</summary>
    public int Measured { get; init; }

    /// <summary>集合汇总：每项的样本数、缺失数与分位。</summary>
    public List<RReadMetricSummary> Summary { get; init; } = [];

    /// <summary>逐 parse 行。</summary>
    public List<RReadParseLine> Lines { get; init; } = [];
}
