namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 终章判据（T3）：恢复期这一发 <c>Radiant Finale</c> 交不交。
///
/// <para>
/// 事实：尾声层数只影响 RF 自己的倍率（<c>BardDamageModifiers</c> 里
/// <c>m(c) = 1 + 0.02 × c</c>，1/2/3 层 = 1.02/1.04/1.06），复活把尾声清成 0 层，
/// 而 RF 的复唱是 110 秒 —— 交出去的这一发如果倍率只有 1.02，等于把一整个复唱周期
/// 换成了下一发的一点零头。所以判据要回答的不是"能不能交"，而是"现在交值不值"。
/// </para>
///
/// <para>
/// 判据（与 <see cref="BardRecoveryBurstHold"/> 同族：纯比较，可以逐采样点验证）：
/// <code>
/// m(c)        = 1 + 0.02 × c                          尾声倍率
/// overlap(x)  = clamp(min(windowEnd, x + 30s) − x, 0, 30s)   这一发 RF 的加成能盖住多久
/// castGain(c) = overlap(now) × (m(c) − 1)             现在交：拿这一窗剩下的覆盖换低倍率
/// waitGain    = 30s × (m(3) − 1) = 1800ms×倍率        等到下一窗（这时三首都唱过、层数满）
///
/// 不交 ⟺ c &lt; 3 且 castGain(c) &lt; waitGain 且 下一窗仍在恢复预算内
/// </code>
/// 三档结论：
/// <list type="bullet">
/// <item><description>3 层：照常交（castGain = waitGain，倍率不再涨，没有理由等）；</description></item>
/// <item><description>1–2 层：<c>castGain ≤ 30s × 0.04 = 1200 &lt; 1800 = waitGain</c>，除非本窗
/// 就快没了而下一窗还在预算外，否则等——这一窗剩下的秒数买不回下一窗的满倍率；</description></item>
/// <item><description>0 层：不交（倍率被钳成 1.02，等于白丢一个 110 秒复唱）。引擎侧
/// <c>radiant-finale</c> 本来就带 <c>coda-count ≥ 1</c> 条件，这条是把同一件事写成可验证的判据。</description></item>
/// </list>
/// </para>
///
/// <para>
/// 为什么这条判据靠"等"就能成立：RF 是团辅，价值全落在团辅窗里；恢复期的第一个团辅窗往往
/// 只剩几秒，而下一窗必然在 120 秒格点上、且那时三首歌都唱过（尾声回满）。
/// </para>
/// </summary>
public static class BardRecoveryCoda
{
    /// <summary>尾声层数上限（= 三首歌各一层）。</summary>
    public const int CodaMax = 3;

    /// <summary>每层尾声给 RF 的倍率加成（与 <c>BardDamageModifiers.RadiantFinalePerCoda</c> 逐位相同）。</summary>
    public const double BonusPerCoda = 0.02;

    /// <summary>
    /// RF 的加成时长（毫秒）。事实表里 <c>radiant-finale</c> 的施加状态 3863 是 30000ms；
    /// 与 `BardSongCycle.SongDurationMs` 一样，Runtime 层看不进事实表，只能把数值写在这里。
    /// </summary>
    public const long BuffDurationMs = 30_000;

    /// <summary>
    /// 恢复期是否**按住**这一发 RF（true = 不交，留到下一窗）。
    /// </summary>
    /// <param name="coda">当帧尾声层数（死亡后从 0 起，按唱过的歌累加）。</param>
    /// <param name="nowMs">当帧时刻。</param>
    /// <param name="windowEndMs">当前团辅窗终点；不在窗内时传 <paramref name="nowMs"/>（覆盖为 0）。</param>
    /// <param name="nextWindowStartMs">下一个团辅窗起点（120 秒格点）。</param>
    /// <param name="recoveryBudgetMs">恢复预算：下一窗超出这么久就不值得等。</param>
    public static bool ShouldHold(
        int coda,
        long nowMs,
        long windowEndMs,
        long nextWindowStartMs,
        long recoveryBudgetMs)
    {
        // 满层：倍率已经到顶，等下去只会把这一发挪到更晚，交。
        if (coda >= CodaMax)
            return false;

        // 下一窗还在预算外：等不到，这一发只能现在交（或者干脆丢掉 —— 但丢掉没有收益）。
        if (nextWindowStartMs - nowMs > recoveryBudgetMs)
            return false;

        // 0 层：倍率与 1 层同为 1.02，交出去等于白丢一个复唱周期。
        if (coda <= 0)
            return true;

        return CastGain(coda, nowMs, windowEndMs) < WaitGain;
    }

    /// <summary>现在交能拿到的加权覆盖（毫秒 × 倍率加成）：<c>overlap(now) × (m(c) − 1)</c>。</summary>
    public static double CastGain(int coda, long nowMs, long windowEndMs) =>
        OverlapMs(nowMs, windowEndMs) * Bonus(coda);

    /// <summary>等到下一窗能拿到的加权覆盖：<c>30s × (m(3) − 1)</c>（下一窗是满层）。</summary>
    public static double WaitGain => BuffDurationMs * Bonus(CodaMax);

    /// <summary>第 <paramref name="coda"/> 层的倍率加成（0 层按 1 层读，与 <c>BardDamageModifiers</c> 的钳位一致）。</summary>
    public static double Bonus(int coda) => BonusPerCoda * (coda <= 0 ? 1 : coda);

    // 这一发 RF 能盖住当前窗多久：窗终点与 buff 结束取早，再截到 [0, BuffDurationMs]。
    private static long OverlapMs(long nowMs, long windowEndMs)
    {
        var endMs = Math.Min(windowEndMs, nowMs + BuffDurationMs);
        return Math.Clamp(endMs - nowMs, 0, BuffDurationMs);
    }
}
