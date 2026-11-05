namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条已执行施法行在提交前的世界读数（R 读数的原始观测）。`null` 字段 = 该项世界读不出（见报告的 unread）。
/// </summary>
public sealed record RReadRowSample
{
    /// <summary>日志时刻（ms）。</summary>
    public long RowT { get; init; }

    /// <summary>世界时钟（ms），即读数的真实时刻。</summary>
    public long WorldMs { get; init; }

    /// <summary>动作 id。</summary>
    public uint ActionId { get; init; }

    /// <summary>是否 GCD。</summary>
    public bool IsGcd { get; init; }

    /// <summary>放血（110）当前层数（复唱组 9 共享）。</summary>
    public int Charges { get; init; }

    /// <summary>放血最大层数。</summary>
    public int MaxCharges { get; init; }

    /// <summary>距下一层恢复（ms，夹到非负）。</summary>
    public long NextChargeMs { get; init; }

    /// <summary>单层复唱（ms）。</summary>
    public long PerChargeMs { get; init; }

    /// <summary>灵魂之声；无诗人量谱时 null。</summary>
    public int? SoulVoice { get; init; }

    /// <summary>诗心层数；无诗人量谱时 null。</summary>
    public int? Repertoire { get; init; }

    /// <summary>尾声种类数（0..3）；无诗人量谱时 null。</summary>
    public int? CodaCount { get; init; }

    /// <summary>尾声种类名（逗号分隔，无则空串）；无诗人量谱时 null。</summary>
    public string? Codas { get; init; }

    /// <summary>当前战歌名；无诗人量谱时 null。</summary>
    public string? Song { get; init; }

    /// <summary>此刻是否处于队友给玩家的支援窗口（团辅 ×1.15 生效）。</summary>
    public bool SupportActive { get; init; }

    /// <summary>烈毒咬箭 DoT 是否挂在主目标上。</summary>
    public bool CausticPresent { get; init; }

    /// <summary>烈毒咬箭 DoT 剩余（ms；不在场时 0）。</summary>
    public long CausticRemainingMs { get; init; }

    /// <summary>狂风蚀箭 DoT 是否挂在主目标上。</summary>
    public bool StormbitePresent { get; init; }

    /// <summary>狂风蚀箭 DoT 剩余（ms；不在场时 0）。</summary>
    public long StormbiteRemainingMs { get; init; }
}
