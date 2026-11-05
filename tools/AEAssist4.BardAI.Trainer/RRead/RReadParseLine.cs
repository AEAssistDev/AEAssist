namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数：一份 parse 的逐行结果（窗、IJ、溢出、威力占比）；缺失项为 null/空并在 <see cref="Unread"/> 写明原因。</summary>
public sealed record RReadParseLine
{
    /// <summary>榜名次。</summary>
    public int Rank { get; init; }

    /// <summary>玩家名。</summary>
    public string Player { get; init; } = string.Empty;

    /// <summary>FFLogs 报告 code。</summary>
    public string ReportId { get; init; } = string.Empty;

    /// <summary>报告内 fight id。</summary>
    public int FightId { get; init; }

    /// <summary>fight 时长（ms）。</summary>
    public long DurationMs { get; init; }

    /// <summary>中位 GCD 复唱（ms，重放口径）；无 GCD 时 null。</summary>
    public long? GcdMs { get; init; }

    /// <summary>被接受的施法数。</summary>
    public int AcceptedActions { get; init; }

    /// <summary>被拒绝的施法数（含跳过的未映射行）。</summary>
    public int RejectedActions { get; init; }

    /// <summary>爆发窗（三 buff 交叠段）数。</summary>
    public int WindowCount { get; init; }

    /// <summary>逐窗读数。</summary>
    public List<RReadWindowLine> Windows { get; init; } = [];

    /// <summary>全场威力（原始 DamageLog 之和）。</summary>
    public double TotalPotency { get; init; }

    /// <summary>窗内威力（所有窗之和）。</summary>
    public double WindowPotency { get; init; }

    /// <summary>窗内威力占比 = 窗内威力 ÷ 全场威力；全场为 0 时 null。</summary>
    public double? WindowPotencyShare { get; init; }

    /// <summary>被接受的 Iron Jaws 施放（逐次）。</summary>
    public List<RReadIjCastLine> IjCasts { get; init; } = [];

    /// <summary>IJ 覆盖浪费合计（ms）。</summary>
    public long IjWasteMs { get; init; }

    /// <summary>快照命中团辅比例 = 支援窗内施放的 IJ 数 ÷ IJ 数；无 IJ 时 null。</summary>
    public double? SupportHitShare { get; init; }

    /// <summary>溢出损失（ms）：每个爆发窗前 30 s 内放血满层的累计时长（窗前溢出的恢复被浪费）。</summary>
    public long OverflowLossMs { get; init; }

    /// <summary>全场放血满层时长（ms，行边界近似）。</summary>
    public long BloodletterAtCapMs { get; init; }

    /// <summary>oGCD 距溢出 ÷ 距窗口 比值的中位数（逐 oGCD 行）；无 oGCD 行时 null。</summary>
    public double? OgcdOverflowToWindowMedian { get; init; }

    /// <summary>参与比值的 oGCD 行数。</summary>
    public int OgcdSamples { get; init; }

    /// <summary>读不出或无法定义的项及原因（逐条，不补 0）。</summary>
    public List<string> Unread { get; init; } = [];
}
