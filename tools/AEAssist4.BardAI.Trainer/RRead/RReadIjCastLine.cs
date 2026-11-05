namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数：一次被接受的 Iron Jaws（3560）施放的 DoT 覆盖浪费与团辅快照读数。</summary>
public sealed record RReadIjCastLine
{
    /// <summary>施放时刻（ms，世界时钟）。</summary>
    public long CastAtMs { get; init; }

    /// <summary>施放前烈毒咬箭剩余（ms）。</summary>
    public long CausticRemainingMs { get; init; }

    /// <summary>施放前狂风蚀箭剩余（ms）。</summary>
    public long StormbiteRemainingMs { get; init; }

    /// <summary>覆盖浪费（ms）= 两条 DoT 剩余各自被重写到 45 s 时丢掉的部分之和。</summary>
    public long WasteMs { get; init; }

    /// <summary>施放时是否处于团辅支援窗（快照命中团辅）。</summary>
    public bool SupportActive { get; init; }
}
