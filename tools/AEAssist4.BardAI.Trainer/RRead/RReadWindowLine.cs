namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数：一个爆发窗（猛者 ∧ 战斗之声 ∧ 光明神同时在场）的窗起点读数行；null = 读不出，原因见 <see cref="UnreadReason"/>。</summary>
public sealed record RReadWindowLine
{
    /// <summary>窗起点（ms，世界时钟）。</summary>
    public long StartMs { get; init; }

    /// <summary>窗终点（ms，世界时钟，半开）。</summary>
    public long EndMs { get; init; }

    /// <summary>开场窗：窗起点 ≤ 60 s。</summary>
    public bool Opening { get; init; }

    /// <summary>收尾窗：距本场结束 ≤ 20 s。</summary>
    public bool Rushed { get; init; }

    /// <summary>窗起点读数取自的施法行时刻（ms）：窗内第一条施法行提交前的世界状态。</summary>
    public long? ReadAtMs { get; init; }

    /// <summary>读数时刻相对窗起点的延迟（ms）；0 = 恰在窗起点。</summary>
    public long? ReadDelayMs { get; init; }

    /// <summary>灵魂之声。</summary>
    public int? SoulVoice { get; init; }

    /// <summary>诗心层数。</summary>
    public int? Repertoire { get; init; }

    /// <summary>尾声种类数（0..3）。</summary>
    public int? CodaCount { get; init; }

    /// <summary>尾声种类名（逗号分隔）。</summary>
    public string? Codas { get; init; }

    /// <summary>当前战歌。</summary>
    public string? Song { get; init; }

    /// <summary>放血当前层数。</summary>
    public int? BloodletterCharges { get; init; }

    /// <summary>放血最大层数。</summary>
    public int? BloodletterMaxCharges { get; init; }

    /// <summary>烈毒咬箭 DoT 剩余（ms；不在场记 0）。</summary>
    public long? CausticRemainingMs { get; init; }

    /// <summary>狂风蚀箭 DoT 剩余（ms；不在场记 0）。</summary>
    public long? StormbiteRemainingMs { get; init; }

    /// <summary>窗内威力（原始威力之和，DamageLog 口径）。</summary>
    public double WindowPotency { get; init; }

    /// <summary>读不出时的原因（读出则 null）。</summary>
    public string? UnreadReason { get; init; }
}
