namespace AEAssist4.BardAI.Trainer;

/// <summary>P0-④ 单份 parse 的前缀成本测量：整条耗时 + 每个切点一行。</summary>
public sealed class PrefixCostParse
{
    /// <summary>parse 的 rank。</summary>
    public int Rank { get; init; }

    /// <summary>FFLogs report id。</summary>
    public string ReportId { get; init; } = string.Empty;

    /// <summary>FFLogs fight id。</summary>
    public int FightId { get; init; }

    /// <summary>parse 时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    /// <summary>重放用的 GCD（中位数口径，毫秒）。</summary>
    public long? GcdMs { get; init; }

    /// <summary>整条一次重放耗时（毫秒）。</summary>
    public double FullMs { get; init; }

    /// <summary>每个切点的测量。</summary>
    public List<PrefixCostCut> Cuts { get; init; } = [];
}
