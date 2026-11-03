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
/// <para>
/// DoT 槽位还带一份 <see cref="DotSnapshot"/>：挂上去那一刻锁定的增伤倍率与暴击/直击发动率。
/// 快照与到期时刻是**两件事**：到期会被刷新推后，快照只在施加/刷新那一刻重拍。
/// 所以它没有公开的设值入口，唯一的写路径是 <see cref="LockDotSnapshot"/>（必须给出锁定时刻），
/// 且锁定时刻只许向前——"打了一个 GCD 之后按当下的面板重算一遍"在数据模型里没有位置可放。
/// </para>
/// </summary>
public struct PlanStatusSlot
{
    // ── 字段顺序按**打包**排，不是按语义分组（2026-11-04，Phase 2 容量）─────────────────
    //
    // 这个槽位在 `PlannerState` 里出现 16（自身）+ 8×4（每敌 8 个目标、每目标 4 条）= 48 次，
    // 所以每省 1 字节就是 48 字节。原顺序是 `uint | long | byte | ulong | bool | stamp | snapshot`，
    // 那个顺序在 `Stacks` 之后塞进 7 字节填充、在 `CanDispel`/`Stamp` 之后又塞进一截，
    // 实测 72 字节里有 16 字节是纯填充。改成下面这个顺序后是 56 字节，
    // 48 × 16 = 768 字节回到预算里，**一维容量都没有降**。
    //
    // 顺序的判据只有一条：小字段凑满 8 字节，8 字节对齐的字段各自落位，大结构放最后。
    // 读字段时不要假设它挨着谁——下面的成员注释与访问器才是契约。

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

    /// <summary>
    /// 施加/刷新一个 DoT 槽位：把到期推到某个绝对时刻，并在**同一个时刻**锁定面板快照。
    ///
    /// <para>
    /// 为什么快照必须走这个入口而不是让调用方先 <c>RefreshUntil</c> 再自己写 <see cref="DotSnapshot"/>：
    /// 世界侧刷新就是重拍快照（`test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs` 的
    /// <c>ApplyStatus</c>：刷新分支里 <c>_statusRuntimes[index] = RuntimeFor(...)</c>，旧面板作废）。
    /// 把两件事绑在一次调用里，"刷新了但快照没重拍"与"快照重拍了但到期没动"都不会发生。
    /// </para>
    /// <para>
    /// 刷新**不重置**跳伤节拍：DoT 走目标身上的全局 3 秒时钟
    /// （`SimulatedCombatWorld.Time.cs` 的 <c>_dotTickPhaseMs</c>），所以这里没有相位字段可动。
    /// </para>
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
