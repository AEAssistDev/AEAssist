namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 终章判据：恢复期这一发 <c>Radiant Finale</c> 交不交。
/// 事实：尾声层数只影响 RF 自己的倍率（<c>m(c) = 1 + 0.02 × c</c>），复活把尾声清成 0 层，
/// 而 RF 复唱 110 秒——0 层交出去等于用一个复唱周期换来一点零头。
/// 判据：满 3 层照常交；下一窗超出恢复预算就现在交；否则比「这一窗还能盖住的覆盖 × 低倍率」
/// 与「下一窗满层的覆盖」的大小。
/// </summary>
public static class BardRecoveryCoda
{
    /// <summary>尾声层数上限（= 三首歌各一层）。</summary>
    public const int CodaMax = 3;

    /// <summary>每层尾声给 RF 的倍率加成（与 <c>BardDamageModifiers.RadiantFinalePerCoda</c> 逐位相同）。</summary>
    public const double BonusPerCoda = 0.02;

    /// <summary>
    /// RF 的加成时长（毫秒）。事实表里状态 3863 是 30000ms；Runtime 层看不进事实表，数值写在这里。
    /// </summary>
    public const long BuffDurationMs = 30_000;

    /// <summary>
    /// 恢复期是否按住这一发 RF（true = 不交，留到下一窗）。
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
        // 满层：倍率已到顶，等下去只会把这一发挪到更晚。
        if (coda >= CodaMax)
            return false;

        // 下一窗还在预算外：等不到，现在交。
        if (nextWindowStartMs - nowMs > recoveryBudgetMs)
            return false;

        // 0 层：倍率与 1 层同为 1.02，交出去等于白丢一个复唱周期。
        if (coda <= 0)
            return true;

        return CastGain(coda, nowMs, windowEndMs) < WaitGain;
    }

    /// <summary>现在交能拿到的加权覆盖（毫秒 × 倍率加成）。</summary>
    public static double CastGain(int coda, long nowMs, long windowEndMs) =>
        OverlapMs(nowMs, windowEndMs) * Bonus(coda);

    /// <summary>等到下一窗能拿到的加权覆盖（下一窗是满层）。</summary>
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
