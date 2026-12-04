using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 逐跳投影账本（只读纯函数）：把「现在」之后的两条 DoT 摊成逐跳清单——每一跳只记一次账、只带一个倍率。
/// </summary>
/// <para>**网格**：世界侧 <c>NextDotTickAt</c> 取的是「严格晚于此刻的下一格」，相位 0 就是 3 秒的整数倍；
/// 所以一条实例的跳是 <c>(落地, 到期]</c> 与网格的交集，不是「落地后 +3 s」自己推出来的相位。</para>
/// <para>**替换而不是累加**：刷新换的是实例。旧实例的跳严格小于刷新时刻，新实例的跳严格大于刷新时刻；
/// 刷新时刻若恰好落在网格上，这一跳在两份投影里都不存在——世界侧那条 <c>DotTick</c> 事件绑的是旧 InstanceId，
/// 刷新后按 id 找不到实例，事件被丢弃（`SimulatedCombatWorld.Events.cs` 的 `HandleDotTick`）。</para>
/// <para>**倍率**：一条实例的倍率在落地那一刻锁死，只走 <see cref="BardMechanics.PlanStatusBonus.At"/>
/// 这一套口径（自身增伤 × 队伍支援窗相位 × 是否吃着药水），与世界的 `RuntimeFor` 同源。</para>
internal static class DotLedgerProjection
{
    /// <summary>把一条 DoT 的两种续期策略各摊成「实例表 + 逐跳清单」。</summary>
    /// <param name="state">决策时刻的规划状态（未来的增益时间线由它里面的到期时刻决定）。</param>
    /// <param name="nowMs">决策时刻；视界是 <c>(nowMs, horizonEndMs]</c>。</param>
    /// <param name="horizonEndMs">视界末端（含）。</param>
    /// <param name="phaseMs">世界那张跳网格的相位（`EpisodeScenario.DotTickPhaseMs`）。</param>
    /// <param name="slot">这条 DoT 的现状。</param>
    /// <param name="policy">要摊哪一条时间线。</param>
    /// <param name="profile">队伍支援窗模板（与策略当帧同一份）。</param>
    /// <param name="potionUntilMs">药水挂到哪一刻；落地时刻早于它才乘 ×1.10（不在场传 <see cref="long.MinValue"/>）。</param>
    /// <param name="instances">写出的实例表（函数内部会清空）。</param>
    /// <param name="ticks">写出的逐跳清单（函数内部会清空）。</param>
    /// <param name="overflowTicks">超出「一条实例最多 <see cref="BardJobFacts.DotFullTicks"/> 跳」而被丢掉的跳数（正常应为 0）。</param>
    /// <param name="beyondHorizonTicks">落在视界之外、没有计价但确实会发生的跳数。</param>
    internal static void Project(
        in PlannerState state,
        long nowMs,
        long horizonEndMs,
        long phaseMs,
        in DotLedgerSlot slot,
        DotLedgerPolicy policy,
        PlanPartyProfile? profile,
        long potionUntilMs,
        List<DotLedgerInstance> instances,
        List<DotLedgerTick> ticks,
        out int overflowTicks,
        out int beyondHorizonTicks)
    {
        BuildInstances(in state, nowMs, horizonEndMs, in slot, policy, profile, potionUntilMs, instances);
        ToTicks(instances, nowMs, horizonEndMs, phaseMs, ticks, out overflowTicks, out beyondHorizonTicks);
    }

    /// <summary>
    /// 把一串实例摊成逐跳清单。账平路径也走这一条：实例的几何来自世界侧 <c>StatusTimeline</c>，
    /// 倍率由调用方填（世界采样值或模型值），于是两条账的跳时刻逐个相同、可以直接对拍。
    /// </summary>
    /// <param name="instances">实例表（按落地时刻升序）。</param>
    /// <param name="fromMs">账本起点；起点上的那一跳已经结算过，不收。</param>
    /// <param name="untilMs">账本末端（含）；之后的跳只计数不计价。</param>
    /// <param name="phaseMs">世界那张跳网格的相位。</param>
    /// <param name="ticks">写出的逐跳清单（函数内部会清空）。</param>
    /// <param name="overflowTicks">因为超过一条实例的跳数上限而被丢掉的跳数（正常应为 0）。</param>
    /// <param name="beyondHorizonTicks">落在 <paramref name="untilMs"/> 之后、没有计价的跳数。</param>
    internal static void ToTicks(
        IReadOnlyList<DotLedgerInstance> instances,
        long fromMs,
        long untilMs,
        long phaseMs,
        List<DotLedgerTick> ticks,
        out int overflowTicks,
        out int beyondHorizonTicks)
    {
        ticks.Clear();
        overflowTicks = 0;
        beyondHorizonTicks = 0;
        var tickMs = BardJobFacts.DotTickMs;

        for (var index = 0; index < instances.Count; index++)
        {
            var instance = instances[index];
            // 落地那一拍不跳；刷新/移除那一刻也不归旧实例（世界侧按 InstanceId 找实例，找不到就丢弃）。
            var lowerMs = Math.Max(instance.LandedAtMs + 1, fromMs + 1);
            var upperMs = Math.Min(instance.ExpiresAtMs, instance.CutMs - 1);
            if (upperMs < lowerMs)
                continue;

            var booked = 0;
            for (var atMs = AlignUp(lowerMs, tickMs, phaseMs); atMs <= upperMs; atMs += tickMs)
            {
                if (booked >= BardJobFacts.DotFullTicks)
                {
                    // 一条实例最多满级跳数：多出来的是投影自己算错了，不往账上加。
                    overflowTicks++;
                    break;
                }

                if (atMs > untilMs)
                {
                    beyondHorizonTicks++;
                    continue;
                }

                booked++;
                ticks.Add(new DotLedgerTick(
                    instance.StatusId, atMs, instance.TickPotency, instance.MultiplierMilli, instance.LandedAtMs));
            }
        }
    }

    /// <summary>一串跳的账面伤害合计（威力 × 倍率）。</summary>
    internal static double Sum(IReadOnlyList<DotLedgerTick> ticks)
    {
        var total = 0d;
        for (var index = 0; index < ticks.Count; index++)
            total += ticks[index].Weighted;
        return total;
    }

    /// <summary>一份快照面板数折算成期望系数，与 <see cref="BardRewardModel.ExpectedFactorOf"/> 同形（给 Δ 定价用）。</summary>
    internal static float ExpectedFactorOf(in BardMechanics.PlanStatusBonus bonus)
    {
        var criticalRate = bonus.CriticalHitRateMilli / (float)BardRewardModel.MilliScale;
        var criticalMultiplier = bonus.CriticalHitMultiplierMilli / (float)BardRewardModel.MilliScale;
        var directRate = bonus.DirectHitRateMilli / (float)BardRewardModel.MilliScale;
        var directMultiplier = bonus.DirectHitMultiplierMilli / (float)BardRewardModel.MilliScale;
        return (1f + (criticalRate * (criticalMultiplier - 1f))) * (1f + (directRate * (directMultiplier - 1f)));
    }

    /// <summary>第一个不早于 <paramref name="atMs"/> 的网格时刻。</summary>
    internal static long AlignUp(long atMs, long tickMs, long phaseMs)
    {
        var phase = ((phaseMs % tickMs) + tickMs) % tickMs;
        var time = Math.Max(0, atMs);
        var remainder = (time + phase) % tickMs;
        return remainder == 0 ? time : time + (tickMs - remainder);
    }

    // 两条时间线只差「哪一刻换实例」：等待派在到期那一刻换，立刻刷派在这一拍就换。
    private static void BuildInstances(
        in PlannerState state,
        long nowMs,
        long horizonEndMs,
        in DotLedgerSlot slot,
        DotLedgerPolicy policy,
        PlanPartyProfile? profile,
        long potionUntilMs,
        List<DotLedgerInstance> instances)
    {
        instances.Clear();
        var durationMs = BardJobFacts.DotDurationMs;

        // 不在场的 DoT：「等它到期再刷」等于什么都不做（等不到一个到期时刻），「现在就刷」等于这一拍新铺一条。
        var refreshAtMs = policy == DotLedgerPolicy.RefreshNowThenAtExpiry
            ? nowMs
            : slot.Present
                ? slot.ExpiresAtMs
                : long.MaxValue;

        if (slot.Present)
        {
            // 手里这一条：落地时刻未知（<see cref="long.MinValue"/>），但它的跳在 `nowMs` 之后由上面的下界挡住。
            instances.Add(new DotLedgerInstance(
                slot.StatusId, long.MinValue, slot.ExpiresAtMs, refreshAtMs, slot.MultiplierMilli, slot.TickPotency));
        }
        else if (policy == DotLedgerPolicy.WaitForExpiry)
        {
            return;
        }

        for (var landAtMs = refreshAtMs; landAtMs <= horizonEndMs; landAtMs += durationMs)
        {
            var expiresAtMs = landAtMs + durationMs;
            instances.Add(new DotLedgerInstance(
                slot.StatusId,
                landAtMs,
                expiresAtMs,
                expiresAtMs,
                MultiplierAt(in state, landAtMs, profile, potionUntilMs),
                slot.TickPotency));
        }
    }

    // 落地那一刻锁死的倍率：`At` 同时读自身增益的到期时刻与队伍支援窗相位，药水按落地时刻判。
    private static int MultiplierAt(in PlannerState state, long atMs, PlanPartyProfile? profile, long potionUntilMs) =>
        BardMechanics.PlanStatusBonus.At(in state, atMs, profile, atMs < potionUntilMs).DamageMultiplierMilli;
}
