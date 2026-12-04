namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>逐跳账本要对照的两条续期时间线。</summary>
/// <para>两条线必须用同一张跳网格、同一套倍率口径，只有「哪一刻换实例」不同，差值才只是续期时机的价值。</para>
internal enum DotLedgerPolicy : byte
{
    /// <summary>等这条 DoT 自然到期，在到期那一刻再刷；之后每到到期就刷。</summary>
    WaitForExpiry = 0,

    /// <summary>这一拍就刷，然后每到到期就刷。</summary>
    RefreshNowThenAtExpiry = 1,
}
