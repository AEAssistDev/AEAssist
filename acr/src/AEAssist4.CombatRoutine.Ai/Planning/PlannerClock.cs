namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 规划器的时间口径：**毫秒、<see cref="long"/>、字段名带 `Ms`**。
///
/// <para>
/// 本类型只做纯算术：不读墙钟、不读 <c>DateTime</c>、不自带计时器。时基由调用方给定（战斗开始为 0，
/// 锚宿主帧的 <c>EncounterSnapshot.CombatElapsedMs</c>）。墙钟只允许出现在评测侧测延迟，不进内核。
/// **区间一律半开** `[StartMs, EndMs)`，与 <c>TimelineSegment</c> 同一口径，避免相邻窗口的边界被算两次。
/// </para>
/// </summary>
public static class PlannerClock
{
    /// <summary>
    /// "读不到"的时刻/时长哨兵。与 0 严格区分：0 毫秒是真实事实（"刚好到期"），未知不是 0。
    /// 用 <c>long.MinValue</c> 而不是 -1，是为了让"忘了判断未知"的减法一眼算出离谱的数而不是一个像样的负数。
    /// </summary>
    public const long UnknownMs = long.MinValue;

    /// <summary>这个读数是不是一个真实时刻/时长（<see cref="UnknownMs"/> 以外都算）。</summary>
    public static bool IsKnown(long valueMs) => valueMs != UnknownMs;

    /// <summary>
    /// 校验推进量：只接受正的毫秒数。0 与负值都抛——内核不做"零步推进"，
    /// 那会让等待生成器退化成毫秒穷举。
    /// </summary>
    public static long RequireAdvance(long deltaMs) => deltaMs > 0
        ? deltaMs
        : throw new ArgumentOutOfRangeException(nameof(deltaMs), deltaMs, "deltaMs must be positive; time never stands still or goes backwards in the planner.");

    /// <summary>在已知时刻上推进；时刻未知时抛（未知 + 增量仍是未知，不该被静默算出来）。</summary>
    public static long Advance(long nowMs, long deltaMs)
    {
        if (!IsKnown(nowMs))
            throw new ArgumentOutOfRangeException(nameof(nowMs), nowMs, "Cannot advance an unknown instant.");
        return checked(nowMs + RequireAdvance(deltaMs));
    }

    /// <summary>距离某个到期时刻还剩多少毫秒；已过期返回 0。到期时刻未知时抛。</summary>
    public static long Remaining(long dueMs, long nowMs)
    {
        if (!IsKnown(dueMs))
            throw new ArgumentOutOfRangeException(nameof(dueMs), dueMs, "Cannot compute remaining time against an unknown due instant.");
        return dueMs <= nowMs ? 0 : dueMs - nowMs;
    }

    /// <summary>第二个半开区间是否完整覆盖第一个（含两端相同）。</summary>
    public static bool Covers(long outerStartMs, long outerEndMs, long innerStartMs, long innerEndMs) =>
        outerStartMs <= innerStartMs && innerEndMs <= outerEndMs;
}
