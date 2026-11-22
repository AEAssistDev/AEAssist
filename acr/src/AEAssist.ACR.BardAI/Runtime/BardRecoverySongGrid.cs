using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 复活后的**歌复唱网格**：从复唱已就绪的歌里挑第一首，判据是"让放浪神落在团辅窗网格上"。
///
/// <para>
/// 为什么单独成类、且只吃三个 <see cref="BardActionView"/> 而不吃整个观测：这条判据是纯算术
/// （就绪时刻 × 歌段长度 × 网格），与帧、世界、策略都无关。把它与状态机分开，判据就能被直接
/// 摆上数字验证（"三首都在复唱"、"只有军神合法"这些格子不必真打一场才能构造）。
/// </para>
///
/// <para>
/// 三件事在这里定义清楚：
/// <list type="bullet">
/// <item><description>`legal` = 复唱剩余 ≤ 0 的歌；</description></item>
/// <item><description>`wmTarget` = 最近一个团辅窗头起、每 120 秒一格，取第一个不早于
/// `max(复活时刻, WM 就绪时刻)` 的点；</description></item>
/// <item><description>`wmAt(s)` = 从 s 起唱、按固定复唱循环走到 WM 的时刻（WM 自己的时长不算：它一开唱
/// 就算"落地"），再与 `wmTarget` 比大小选歌。</description></item>
/// </list>
/// </para>
/// </summary>
public static class BardRecoverySongGrid
{
    // 复唱剩余最多按 1000 秒读（远超 120 秒恢复预算），挡住"动作不可用"的 long.MaxValue 在
    // 浮点→整数转换时溢出成负数。
    private const long ReadyHorizonMs = 1_000_000;

    // 复活时正在唱的那首还剩这么多，就维持不换：一个 GCD 槽。少于一个 GCD 时"维持"与"改选"
    // 在节奏上是同一件事，强行维持只会把换歌挤到半个槽上。
    private const long KeepSongMinRemainingMs = BardRecoverySongPlan.AlignToleranceMs;

    // 第一首最多推迟这么久（半个恢复预算）：超过它，恢复本身就会因为这一段等待而超预算。
    private const long MaxStartDelayMs = 60_000;

    // 歌的固定循环顺序（= `BardSongCycle.Next` 的顺序）。并列时取更靠前者，于是
    // "能直接唱 WM"永远优先。
    private static readonly BardSong[] SongOrder =
    [
        BardSong.WanderersMinuet,
        BardSong.MagesBallad,
        BardSong.ArmysPaeon,
    ];

    /// <summary>
    /// 解这一次复活该怎么摆歌。
    /// </summary>
    /// <param name="nowMs">复活时刻（毫秒，观测层的 `NowMs` 时钟）。</param>
    /// <param name="nextPartyBuffMs">还有多久进下一个团辅窗（窗口内为 0）。</param>
    /// <param name="wanderers">放浪神的当帧视图。</param>
    /// <param name="mages">贤者的当帧视图。</param>
    /// <param name="armys">军神的当帧视图。</param>
    /// <param name="currentSong">复活当帧正在唱的歌（没有歌 = <see cref="BardSong.None"/>）。</param>
    /// <param name="currentSongRemainingMs">正在唱的那首还剩多久（毫秒）。</param>
    /// <returns>摆位读数；合法集为空时 <see cref="BardRecoverySongPlan.NoLegalSong"/> 为真。</returns>
    public static BardRecoverySongPlan Solve(
        long nowMs,
        long nextPartyBuffMs,
        in BardActionView wanderers,
        in BardActionView mages,
        in BardActionView armys,
        BardSong currentSong = BardSong.None,
        long currentSongRemainingMs = 0)
    {
        ReadOnlySpan<BardActionView> views = [wanderers, mages, armys];
        var cycleMs = BardSongCycle.CycleMs;
        var wmReadyAtMs = nowMs + ReadyInMs(views, BardSong.WanderersMinuet);
        var wmTargetMs = WmTargetMs(nowMs, wmReadyAtMs, nextPartyBuffMs, cycleMs);

        Span<BardSong> legal = stackalloc BardSong[SongOrder.Length];
        var legalCount = 0;
        var earliestReadyMs = long.MaxValue;
        for (var index = 0; index < SongOrder.Length; index++)
        {
            var readyAtMs = nowMs + ReadyInMs(views, SongOrder[index]);
            if (readyAtMs < earliestReadyMs)
                earliestReadyMs = readyAtMs;
            if (readyAtMs <= nowMs)
                legal[legalCount++] = SongOrder[index];
        }

        // 已在唱、且还剩至少一个 GCD：维持这首，不改选也不切。
        // 歌单的语义只是"这首唱完之后唱哪首"，改选会把正在响的那首提前掐掉，
        // 它的复唱因此整推一轮（`death-song` 的 21 秒空档正是这么来的）。
        if (currentSong != BardSong.None && currentSongRemainingMs >= KeepSongMinRemainingMs)
        {
            return new BardRecoverySongPlan(currentSong, wmTargetMs, 0, legalCount, false, null)
            {
                KeptSong = true,
                KeptSongRemainingMs = currentSongRemainingMs,
            };
        }

        if (legalCount == 0)
        {
            // 三首都在复唱：这段没歌是被迫的，必须显式读数（`SongHoleMs` = 到最早一首就绪）。
            var holeMs = Math.Max(0, earliestReadyMs - nowMs);
            return new BardRecoverySongPlan(BardSong.None, wmTargetMs, holeMs, 0, true, null);
        }

        var bestSong = legal[0];
        var bestErrorMs = WmArrivalMs(nowMs, bestSong, cycleMs, wmReadyAtMs) - wmTargetMs;
        for (var index = 1; index < legalCount; index++)
        {
            var song = legal[index];
            var errorMs = WmArrivalMs(nowMs, song, cycleMs, wmReadyAtMs) - wmTargetMs;
            if (Math.Abs(errorMs) >= Math.Abs(bestErrorMs))
                continue;
            bestSong = song;
            bestErrorMs = errorMs;
        }

        if (Math.Abs(bestErrorMs) > BardRecoverySongPlan.AlignToleranceMs)
        {
            // 一首也对不齐（全都差 1 GCD 以上）：退化成"wmAt ≤ wmTarget 里最大的那个"，
            // 宁可这一窗空着，也不让 WM 漂到窗后头（漂过去不只是空窗，还会把下一轮复唱一起带偏）。
            var fallbackSong = BardSong.None;
            var fallbackWmAtMs = long.MinValue;
            for (var index = 0; index < legalCount; index++)
            {
                var song = legal[index];
                var wmAtMs = WmArrivalMs(nowMs, song, cycleMs, wmReadyAtMs);
                if (wmAtMs > wmTargetMs || wmAtMs <= fallbackWmAtMs)
                    continue;
                fallbackSong = song;
                fallbackWmAtMs = wmAtMs;
            }

            if (fallbackSong != BardSong.None)
                bestSong = fallbackSong;
        }

        // 被迫空档 = 第一首唱完到**下一首**能唱之间必须干等的那一段（第一首之后再往后走的是
        // 正常复唱循环，中间的接缝不算"恢复造成的空档"）。第一首选 WM 时通常直接是 0。
        var firstEndsAtMs = nowMs + BardSongCycle.CutDurationMs(bestSong, cycleMs);
        var nextReadyAtMs = nowMs + ReadyInMs(views, BardSongCycle.Next(bestSong));
        var gapMs = Math.Max(0, nextReadyAtMs - firstEndsAtMs);

        // 第一首的**自然时长**撑不到下一首就绪时，这一段等待是白等：这一首的效果会在下一首开口
        // 之前掉光。把起唱推迟到"自然结束正好接上下一首"，同一段等待就挪到第一首开口之前
        //（那段本来就没有歌可唱），之后的接缝无缝。覆盖总秒数不变，变的是盖在哪 45 秒上。
        // 推迟量封顶 `MaxStartDelayMs`：再长就不是"挪接缝"，而是把恢复本身拖出预算。
        var startDelayMs = gapMs > 0 ? nextReadyAtMs - (nowMs + BardSongCycle.SongDurationMs) : 0;
        if (startDelayMs < 0 || startDelayMs > MaxStartDelayMs)
            startDelayMs = 0;

        return new BardRecoverySongPlan(bestSong, wmTargetMs, gapMs, legalCount, false, null)
        {
            StartDelayMs = startDelayMs,
        };
    }

    // 网格希望 WM 落地的时刻：最近一个团辅窗头起、每 120 秒一格，取第一个不早于
    // `max(复活时刻, WM 就绪时刻)` 的点。`nextPartyBuffMs` 是"还有多久进窗口"（窗口内为 0），
    // 所以最近窗头 = now + next；窗口内复活时它退化成 now 本身，读作"当帧就在网格点上"。
    private static long WmTargetMs(long nowMs, long wmReadyAtMs, long nextPartyBuffMs, long cycleMs)
    {
        var windowHeadMs = nowMs + Math.Max(0, nextPartyBuffMs);
        var floorMs = Math.Max(nowMs, wmReadyAtMs);
        if (windowHeadMs >= floorMs)
            return windowHeadMs;
        var steps = (floorMs - windowHeadMs + cycleMs - 1) / cycleMs;
        return windowHeadMs + (steps * cycleMs);
    }

    // 从 `startMs` 起按固定复唱循环走到 WM 的时刻，且不早于 WM 自己的复唱就绪时刻。
    private static long WmArrivalMs(long startMs, BardSong first, long cycleMs, long wmReadyAtMs)
    {
        var atMs = startMs;
        var song = first;
        for (var steps = 0; steps < SongOrder.Length && song != BardSong.WanderersMinuet; steps++)
        {
            atMs += BardSongCycle.CutDurationMs(song, cycleMs);
            song = BardSongCycle.Next(song);
        }

        return Math.Max(atMs, wmReadyAtMs);
    }

    // 这首歌还差多久能唱（毫秒，0 = 已就绪）。
    private static long ReadyInMs(ReadOnlySpan<BardActionView> views, BardSong song)
    {
        var index = SongOrder.AsSpan().IndexOf(song);
        var remainingMs = index < 0 ? 0 : views[index].CooldownRemainingMs;
        if (remainingMs <= 0)
            return 0;
        return remainingMs >= ReadyHorizonMs ? ReadyHorizonMs : (long)Math.Ceiling(remainingMs);
    }
}
