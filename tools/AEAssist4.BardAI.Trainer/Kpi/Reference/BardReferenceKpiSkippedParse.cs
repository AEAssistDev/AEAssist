namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 汇总 JSON 里"这条 parse 没出报告"的一行：名次 + 报告 + fight + 原因。
/// 原因逐字来自定位器或读取器，**不许合并**（"没有缓存"与"缓存对不上"是两件不同的事）。
/// </summary>
internal sealed class BardReferenceKpiSkippedParse
{
    /// <summary>榜上名次。</summary>
    public required int Rank { get; init; }

    /// <summary>报告 code。</summary>
    public required string Report { get; init; }

    /// <summary>报告内的战斗 id。</summary>
    public required int Fight { get; init; }

    /// <summary>跳过原因（ASCII）。</summary>
    public required string Reason { get; init; }
}
