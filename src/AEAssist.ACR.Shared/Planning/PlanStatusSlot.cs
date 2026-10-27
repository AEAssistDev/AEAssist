namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 自己身上（或某个敌人身上）的一个 buff/proc/DoT 槽位：到期时刻、层数、来源、可驱散。
///
/// <para>
/// 契约列的是"每个 buff/proc 的剩余毫秒、层数、来源、可驱散"。**剩余时间必须是真实毫秒**，
/// 不能压成 bool——旧观察层把部分 proc 剩余压成 bool 正是被废除的一处。
/// </para>
/// <para>
/// 存的是**绝对到期时刻**而不是剩余量：状态要能被纯值复制并随意推进时钟，绝对到期时刻不会随推进而变，
/// 剩余量一复制就得重算。剩余量由 <see cref="RemainingAtMs"/> 现算。
/// </para>
/// <para>
/// 到期未知时必须是 <see cref="PlannerClock.UnknownMs"/> 且 <see cref="Stamp"/> 为
/// <see cref="PlanFactConfidence.Unknown"/>。"满时长冒充未知"是禁止的。
/// </para>
/// </summary>
public struct PlanStatusSlot
{
    /// <summary>状态 id（0 表示这个槽位没用）。</summary>
    public uint StatusId;

    /// <summary>绝对到期时刻（战斗毫秒）；未知为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long ExpiresAtMs;

    /// <summary>层数；0 表示这个状态没有层数概念（不是"0 层"）。</summary>
    public byte Stacks;

    /// <summary>施加者的对象 id；0 表示未知/自身。</summary>
    public ulong SourceObjectId;

    /// <summary>是否可驱散。</summary>
    public bool CanDispel;

    /// <summary>这个状态是谁施加的、有多可信。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实状态。</summary>
    public readonly bool IsUsed => StatusId != 0;

    /// <summary>到期时刻是否可比较。</summary>
    public readonly bool HasKnownExpiry => PlannerClock.IsKnown(ExpiresAtMs);

    /// <summary>
    /// 这个状态此刻是否仍然有效。**到期未知时按"不认为有效"处理**：
    /// 拿不准就不要据此规划后续，而不是乐观地假设它还在。
    /// </summary>
    public readonly bool IsActiveAt(long nowMs) => IsUsed && HasKnownExpiry && nowMs < ExpiresAtMs;

    /// <summary>距离到期还有多少毫秒；已过期返回 0，到期未知时抛（未知剩余不能参与减法）。</summary>
    public readonly long RemainingAtMs(long nowMs) => PlannerClock.Remaining(ExpiresAtMs, nowMs);

    /// <summary>施加/刷新：把到期推到某个绝对时刻。</summary>
    public void RefreshUntil(long expirationAtMs, byte stacks, PlanFactStamp stamp)
    {
        if (!PlannerClock.IsKnown(expirationAtMs))
            throw new ArgumentOutOfRangeException(nameof(expirationAtMs), expirationAtMs, "A status expiration must be a known instant.");
        ExpiresAtMs = expirationAtMs;
        Stacks = stacks;
        Stamp = stamp;
    }

    /// <summary>到期后清空槽位（层数与来源一起清，避免残值被当成"刚刷新过"）。</summary>
    public void Expire()
    {
        StatusId = 0;
        ExpiresAtMs = PlannerClock.UnknownMs;
        Stacks = 0;
        SourceObjectId = 0;
        CanDispel = false;
        Stamp = PlanFactStamp.Unknown;
    }
}
