namespace AEAssist4.BardAI.Trainer;

/// <summary>P0-④ 单个切点的测量：前缀耗时、同前缀两次运行与整条历史的逐位比对结果。</summary>
public sealed class PrefixCostCut
{
    /// <summary>切点在排序后行序列中的下标。</summary>
    public int CutIndex { get; init; }

    /// <summary>切点行的记录时刻（毫秒）。</summary>
    public long CutMs { get; init; }

    /// <summary>前缀实际重放的行数（含切点行）。</summary>
    public int ReplayedRows { get; init; }

    /// <summary>从零重放到切点的耗时（毫秒）。</summary>
    public double PrefixMs { get; init; }

    /// <summary>同前缀两次运行首个不等字段；null = 逐位一致。</summary>
    public string? SameRunMismatch { get; init; }

    /// <summary>前缀与整条重放在切点之前的历史首个不等字段；null = 逐位一致。</summary>
    public string? PrefixOfFullMismatch { get; init; }
}
