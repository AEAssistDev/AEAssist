namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 自己身上（或某个敌人身上）的一个 buff/proc/DoT 槽位：到期时刻、层数、来源、可驱散。
///
/// <para>
/// 剩余时间必须是真实毫秒，不能压成 bool（旧观察层把部分 proc 剩余压成 bool 正是被废除的一处）。
/// 存的是绝对到期时刻而不是剩余量：状态要能被纯值复制并随意推进时钟，绝对时刻不随推进而变，剩余量一复制就得重算，
/// 剩余量由 <see cref="RemainingAtMs"/> 现算。到期未知时必须是 <see cref="PlannerClock.UnknownMs"/> 且
/// <see cref="Stamp"/> 为 <see cref="PlanFactConfidence.Unknown"/>——"满时长冒充未知"是禁止的。
/// </para>
/// <para>
/// DoT 槽位还带一份 <see cref="DotSnapshot"/>：挂上去那一刻锁定的增伤倍率与暴击/直击发动率。快照与到期是两件事：
/// 到期会被刷新推后，快照只在施加/刷新那一刻重拍。所以它没有公开设值入口，唯一写路径是 <see cref="RefreshDotUntil"/>，
/// 且锁定时刻只许向前——"打了一个 GCD 之后按当下面板重算一遍"在数据模型里没有位置可放。
/// </para>
/// </summary>
public struct PlanStatusSlot
{
    // 字段顺序按**打包**排，不是按语义分组：这个槽位在 `PlannerState` 里出现 16 + 8×4 = 48 次，每省 1 字节就是 48 字节。
    // 语义顺序会在 `Stacks` 之后与 `CanDispel`/`Stamp` 之后各塞进一截填充（72 字节里 16 字节纯填充）；
    // 现在这个顺序是 56 字节，一维容量都没有降。判据只有一条：小字段凑满 8 字节，8 字节对齐的各自落位，大结构放最后。
    // 读字段时不要假设它挨着谁——成员注释与访问器才是契约。

    /// <summary>层数；0 表示这个状态没有层数概念（不是"0 层"）。</summary>
    public byte Stacks;

    /// <summary>是否可驱散。</summary>
    public bool CanDispel;

    /// <summary>这个状态是谁施加的、有多可信。</summary>
    public PlanFactStamp Stamp;

    /// <summary>状态 id（0 表示这个槽位没用）。</summary>
    public uint StatusId;

    /// <summary>绝对到期时刻（战斗毫秒）；未知为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long ExpiresAtMs;

    /// <summary>施加者的对象 id；0 表示未知/自身。</summary>
    public ulong SourceObjectId;

    /// <summary>
    /// DoT 的面板快照（施加/刷新那一刻锁定）。非 DoT 状态留成 <see cref="PlanDotSnapshot.Unlocked"/>
    /// ——"这个状态不跳伤害"与"这是 DoT 但面板读不到"因此是两回事。
    /// </summary>
    public PlanDotSnapshot DotSnapshot;

    /// <summary>这个槽位是否承载一个真实状态。</summary>
    public readonly bool IsUsed => StatusId != 0;

    /// <summary>到期时刻是否可比较。</summary>
    public readonly bool HasKnownExpiry => PlannerClock.IsKnown(ExpiresAtMs);

    /// <summary>这个状态此刻是否仍然有效。到期未知时按"不认为有效"处理：拿不准就不要据此规划后续。</summary>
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

    /// <summary>
    /// 施加/刷新一个 DoT 槽位：把到期推到某个绝对时刻，并在同一个时刻锁定面板快照。
    /// 两件事绑在一次调用里，世界侧刷新就是重拍快照（旧面板作废），于是"刷新了但快照没重拍"与
    /// "快照重拍了但到期没动"都不会发生。刷新不重置跳伤节拍：DoT 走目标身上的全局 3 秒时钟，这里没有相位字段可动。
    /// </summary>
    public void RefreshDotUntil(
        long expirationAtMs,
        byte stacks,
        PlanFactStamp stamp,
        long lockedAtMs,
        int damageMultiplierMilli,
        int criticalHitRateMilli,
        int criticalHitMultiplierMilli,
        int directHitRateMilli,
        int directHitMultiplierMilli)
    {
        // 锁定时刻不得早于上一次施加：快照只能被重拍，不能被"改早"。
        if (DotSnapshot.IsLocked && lockedAtMs < DotSnapshot.LockedAtMs)
            throw new ArgumentOutOfRangeException(
                nameof(lockedAtMs), lockedAtMs, "A DoT snapshot is re-locked at apply or refresh instants only; its lock instant never moves backwards.");
        RefreshUntil(expirationAtMs, stacks, stamp);
        DotSnapshot.Lock(
            lockedAtMs, damageMultiplierMilli,
            criticalHitRateMilli, criticalHitMultiplierMilli,
            directHitRateMilli, directHitMultiplierMilli, stamp);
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
        DotSnapshot.Unlock();
    }
}
