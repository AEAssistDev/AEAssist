namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个"有意义的时刻"及其理由。等待生成器只从这些时刻里挑候选，从不会自己造出
/// "当前 + N 毫秒"这种没有机制依据的时刻。
/// </summary>
public readonly record struct PlanWaitInstant(
    // 时刻（战斗毫秒）。
    long AtMs,
    // 为什么这个时刻有意义。
    PlanWaitReason Reason)
{
    /// <summary>构造一个有意义时刻；时刻未知时抛。</summary>
    public static PlanWaitInstant At(long atMs, PlanWaitReason reason) =>
        PlannerClock.IsKnown(atMs)
            ? new(atMs, reason)
            : throw new ArgumentOutOfRangeException(nameof(atMs), atMs, "A meaningful instant needs a known time.");
}
