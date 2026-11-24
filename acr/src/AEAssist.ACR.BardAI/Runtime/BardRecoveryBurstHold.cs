namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死前刚交完爆发（<see cref="BardBurstPhase.BurstJustOpened"/>）时「复活后要不要立刻补交剩下没交的开关」。
/// 比两个量：补交还能盖住的团辅时间（`remaining`）与这一轮已经漂掉的时间（`elapsed`），
/// 拿回来的比漂掉的多就立刻补交；窗已关时看下一窗是否 5 秒内就到。
/// 保持会把恢复预算超掉时也立刻补交——宁可放弃这一窗，不能让恢复流程拖过预算。
/// </summary>
public static class BardRecoveryBurstHold
{
    /// <summary>未知时刻的哨兵（与 <see cref="BardRecoveryController"/> 同值：`long.MinValue`）。</summary>
    public const long NeverMs = long.MinValue;

    /// <summary>
    /// 复活后要不要把没交的开关保持到下一窗。
    /// </summary>
    /// <param name="phaseAtDeath">死前那一帧的爆发相位；不是 `BurstJustOpened` 时一律不保持。</param>
    /// <param name="windowStartMs">策略记的爆发窗起点（`NeverMs` = 不知道）。</param>
    /// <param name="windowEndMs">同一个窗的终点（`NeverMs` = 不知道）。</param>
    /// <param name="releaseAtMs">本来要保持到的时刻 = 下一窗起点。</param>
    /// <param name="nowMs">复活时刻。</param>
    /// <param name="justOpenedWindowMs">「窗刚开」的判据宽度（与相位分类同一个常数）。</param>
    /// <param name="recoveryBudgetMs">恢复预算；保持到下一窗会超出它时不许保持。</param>
    /// <returns>true = 保持到 <paramref name="releaseAtMs"/>；false = 立刻补交。</returns>
    public static bool ShouldHold(
        BardBurstPhase phaseAtDeath,
        long windowStartMs,
        long windowEndMs,
        long releaseAtMs,
        long nowMs,
        long justOpenedWindowMs,
        long recoveryBudgetMs)
    {
        if (phaseAtDeath != BardBurstPhase.BurstJustOpened)
            return false;

        if (windowStartMs != NeverMs && windowEndMs != NeverMs && nowMs < windowEndMs)
        {
            var remainingMs = windowEndMs - nowMs;
            var elapsedMs = nowMs - windowStartMs;
            // 窗还开着：补交盖回来的比漂掉的少就保持。
            return remainingMs < elapsedMs;
        }

        var untilNextMs = releaseAtMs - nowMs;
        // 下一窗 5 秒内就到：补交出去也还能盖住它。
        if (untilNextMs <= justOpenedWindowMs)
            return false;
        return untilNextMs <= recoveryBudgetMs;
    }
}
