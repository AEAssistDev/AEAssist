using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死前刚交完爆发（<see cref="BardBurstPhase.BurstJustOpened"/>）时"复活后要不要立刻补交剩下没交的开关"
/// 这一条判据。
///
/// <para>
/// 旧判据只看"死前爆发开着没开"，于是窗只剩 3 秒时复活也会把三件开关补出去——补上去几乎叠不到团辅，
/// 还把下一轮完整爆发整体推后 120 秒。新判据比两个量：**补交能叠多久**与**会漂多久**。
/// 窗还开着时 `remaining = 窗终点 − now`（补上去还能盖住的团辅时间）、`elapsed = now − 窗起点`
/// （这一轮爆发已经漂掉的时间）；`remaining ≥ elapsed` 说明补交拿回来的比漂掉的多，立刻补交。
/// 窗已经关了时改看下一窗还有多远：5 秒内就到（补交仍能盖住它）立刻补交，否则保持到下一窗。
/// 保持会把恢复预算超掉时也立刻补交——宁可放弃这一窗，也不能让恢复流程拖过预算。
/// </para>
///
/// <para>
/// 为什么单独成类：这是三个数字的比较，与帧、状态机、世界都无关；摆在这里就能把"窗内剩 15 秒"、
/// "窗内剩 3 秒"、"下一窗还有 30 秒"这些采样点逐点摆上数字验证，而不必真打一场去凑时机。
/// </para>
/// </summary>
public static class BardRecoveryBurstHold
{
    /// <summary>未知时刻的哨兵（与 <see cref="BardRecoveryController"/> 同值：`long.MinValue`）。</summary>
    public const long NeverMs = long.MinValue;

    /// <summary>
    /// 复活后要不要把没交的开关**保持**到下一窗。
    /// </summary>
    /// <param name="phaseAtDeath">死前那一帧的爆发相位；不是 `BurstJustOpened` 时一律不保持。</param>
    /// <param name="windowStartMs">策略记的爆发窗起点（`NeverMs` = 不知道）。</param>
    /// <param name="windowEndMs">同一个窗的终点（`NeverMs` = 不知道）。</param>
    /// <param name="releaseAtMs">本来要保持到的时刻 = 下一窗起点。</param>
    /// <param name="nowMs">复活时刻。</param>
    /// <param name="justOpenedWindowMs">"窗刚开"的判据宽度（与相位分类同一个常数）。</param>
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
            // 窗还开着：补交盖回来的（remaining）比漂掉的（elapsed）多就立刻补交。
            return remainingMs < elapsedMs;
        }

        var untilNextMs = releaseAtMs - nowMs;
        // 下一窗 5 秒内就到：补交出去也还能盖住它，不必空等。
        if (untilNextMs <= justOpenedWindowMs)
            return false;
        // 保持会把恢复预算超掉：立刻补交。
        return untilNextMs <= recoveryBudgetMs;
    }
}
