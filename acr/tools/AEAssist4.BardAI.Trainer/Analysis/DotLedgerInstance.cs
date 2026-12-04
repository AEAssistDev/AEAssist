using AEAssist.ACR.BardAI.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条 DoT 在某个决策时刻的现状：在不在场、还剩多久、锁的是哪一份快照倍率。</summary>
/// <param name="StatusId">状态 id（1200 / 1201）。</param>
/// <param name="TickPotency">每跳威力（从职业事实读，不写死）。</param>
/// <param name="Present">这一拍世界里有没有这条 DoT。</param>
/// <param name="ExpiresAtMs">在场时的到期时刻；不在场时无意义。</param>
/// <param name="MultiplierMilli">在场时锁进快照的增伤倍率（千分比）；不在场时无意义。</param>
internal readonly record struct DotLedgerSlot(
    uint StatusId,
    float TickPotency,
    bool Present,
    long ExpiresAtMs,
    int MultiplierMilli);

/// <summary>投影里的一条 DoT 实例：什么时候落地、锁了什么倍率、哪一刻被下一发接管。</summary>
/// <param name="StatusId">状态 id。</param>
/// <param name="LandedAtMs">落地时刻（刷新也算一次落地）；<see cref="long.MinValue"/> = 「账本开始之前就挂着」。</param>
/// <param name="ExpiresAtMs">这一发自己的到期时刻（落地 + 满级时长）。</param>
/// <param name="CutMs">被下一发接管/被移除的时刻（**独占**：这一拍及之后不归它）；没有被接管时是 <see cref="long.MaxValue"/>。</param>
/// <param name="MultiplierMilli">落地那一刻锁进快照的增伤倍率（千分比）。</param>
/// <param name="TickPotency">每跳威力。</param>
internal readonly record struct DotLedgerInstance(
    uint StatusId,
    long LandedAtMs,
    long ExpiresAtMs,
    long CutMs,
    int MultiplierMilli,
    float TickPotency);

/// <summary>账本里的一跳：跳时刻、每跳威力、锁定的倍率、归属的 DoT 实例。</summary>
/// <param name="StatusId">这一跳属于哪条 DoT。</param>
/// <param name="AtMs">跳时刻（世界那张全局 3 秒网格上的时刻）。</param>
/// <param name="TickPotency">每跳威力。</param>
/// <param name="MultiplierMilli">归属实例在落地那一刻锁进的倍率。</param>
/// <param name="LandedAtMs">归属实例的落地时刻（同一个值在两条时间线上可能不同，这正是账本要看的）。</param>
internal readonly record struct DotLedgerTick(
    uint StatusId,
    long AtMs,
    float TickPotency,
    int MultiplierMilli,
    long LandedAtMs)
{
    /// <summary>这一跳的账面伤害（威力 × 倍率）：与世界的「加权威力」同单位。</summary>
    internal double Weighted => TickPotency * (MultiplierMilli / (double)BardRewardModel.MilliScale);
}
