using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>L1 的收益算术：一次动作在「现在」值多少。只有算术，没有规则。</summary>
/// <para>直伤逐字复用 <c>BardRewardModel.DirectRewardOf</c>（威力档位 × 段数 × 自身增伤 × 发动率 × 队伍支援）。</para>
/// <para>续期的 DoT 部分是「快照差价」，不是「剩余存量差价」（见 <see cref="RefreshSlotGain"/>）：这一发锁进去的新倍率比手里那条 DoT 已锁住的旧倍率值钱多少，
/// 够不够付这一发 GCD 由调用方比。</para>
/// <para>DoT 差值走 <c>kernel.Apply</c> 而不是自己拍快照：快照锁定、幂等刷新、伶牙俐齿同时续两条、proc 判定都在 <c>BardMechanics.TryApplyStatus</c> 里，
/// 在估值里再实现一遍就是第二份机制；这里先结算、再只对发生变化的槽位求差（没变的差值恒 0，也避免读不到快照的无关 DoT 把整发毒成 NaN）。</para>
/// <para>零直接威力的动作里歌是唯一有价钱的（<c>BardSongValue.Delta</c>：新歌剩余拍 − 旧歌剩余拍）；不折这份，歌写 0 威力永远输给填充 220。
/// 其余零直接威力动作返回的 0 是「这发不产生直伤」而不是「不值钱」，它们由排班项在指定时刻强制交出。</para>
public static class BardExpectedGain
{
    /// <summary>动作在当帧状态下的即时收益；不可结算或读数未知时返回 <see cref="float.NaN"/>（调用方必须跳过，不许按 0 兜底）。</summary>
    public static float Of(BardPlanningKernel kernel, in PlannerState state, in PlanAction action)
    {
        if (!kernel.Apply(state, action, out var after, out var effectiveAtMs))
            return float.NaN;

        // 队伍模板取自内核（不是全局默认那份）：队伍支援窗起点随「起手打几发 GCD」走，同一决策里所有估值必须看到同一个起点。
        var direct = BardRewardModel.DirectRewardOf(state, action.ActionId, effectiveAtMs, kernel.PartyProfile);
        var total = direct
            + DotDelta(state, after, effectiveAtMs, kernel.PartyProfile)
            + ResourceDelta(state, after, action.ActionId, effectiveAtMs, direct, kernel.PartyProfile)
            + BardSongValue.Delta(state, after)
            - ProcOverwriteCost(in state, action.ActionId, effectiveAtMs, kernel.PartyProfile);

        return float.IsFinite(total) ? total : float.NaN;
    }

    /// <summary>这一发会给自己挂「辉煌箭就绪」而手里已经握着一发时，顶掉旧 proc 的代价。</summary>
    /// <para>就绪只有一个槽：新 proc 顶掉旧的，于是本来能换成一发辉煌箭（280）的那格变成「还是只能换一发」，丢掉的是 (280 − 220) 这一发差价
    /// 乘上这一发真会 proc 的概率（事实表的 `ProcPermille`，Burst Shot / Shadowbite / 风暴箭 / 伶牙俐齿都是 35%）。</para>
    /// <para>这是算术不是规则：概率与差价都从事实表与估值表来，不看时间轴、不看副本、不看剩余战斗时长。
    /// 「握着 proc 去打别的 GCD」不扣（就绪持续 30 秒、不会被别的武器技能吃掉），只有这一发会重新掷同一个 proc 时才算。</para>
    private static float ProcOverwriteCost(
        in PlannerState state, int actionId, long effectiveAtMs, PlanPartyProfile? partyProfile = null)
    {
        if (BardMechanics.IndexOfSelfStatus(in state, (int)BardStatusIds.HawksEye) < 0)
            return 0f;

        var spec = BardActionTable.Find(actionId);
        if (spec is null)
            return 0f;

        var permille = 0;
        foreach (var status in spec.AppliedStatuses)
        {
            if (status.StatusId != BardStatusIds.HawksEye || status.ProcPermille <= 0)
                continue;

            permille = status.ProcPermille;
            break;
        }

        if (permille <= 0)
            return 0f;

        var refulgent = BardRewardModel.DirectRewardOf(
            in state,
            (int)BardActions.Of(BardAction.RefulgentArrow).CanonicalId,
            effectiveAtMs,
            partyProfile);
        var filler = BardRewardModel.DirectRewardOf(
            in state,
            (int)BardActions.Of(BardAction.BurstShot).CanonicalId,
            effectiveAtMs,
            partyProfile);
        var lost = refulgent - filler;
        if (!float.IsFinite(lost) || lost <= 0f)
            return 0f;

        return lost * permille / 1_000f;
    }

    /// <summary>烈毒咬箭掉光的代价：一整份应用的跳伤（20 × 15 = 300）减去它的重铺直伤（150）。</summary>
    private const float CausticDropCostPotency =
        (BardJobFacts.CausticTickPotency * BardJobFacts.DotFullTicks) - BardJobFacts.CausticBiteBasePotency;

    /// <summary>风暴箭掉光的代价：一整份应用的跳伤（25 × 15 = 375）减去它的重铺直伤（100）。</summary>
    private const float StormDropCostPotency =
        (BardJobFacts.StormTickPotency * BardJobFacts.DotFullTicks) - BardJobFacts.StormbiteBasePotency;

    /// <summary>两条同掉：675 的跳伤减去两条重铺直伤合计 250（烈毒咬箭 150 + 风暴箭 100）。</summary>
    private const float PairDropCostPotency =
        ((BardJobFacts.CausticTickPotency + BardJobFacts.StormTickPotency) * BardJobFacts.DotFullTicks)
        - (BardJobFacts.CausticBiteBasePotency + BardJobFacts.StormbiteBasePotency);

    /// <summary>一次续期的净收益（快照口径）：把手里那条 DoT 剩余的跳从旧倍率换成这一发锁进去的新倍率，加上「现在锁比到期再锁多出来的那一段」，全部折成威力。</summary>
    /// <para>式子（每条 DoT 各算各的）：Δ = 单跳威力 × 剩余跳数 × (m_new − m_old) × 已过去比例 + 单跳威力 × 延长跳数 × (m_new − m_到期时)；
    /// 已过去比例 = (满跳数 − 剩余跳数) / 满跳数，只由职业事实推出。</para>
    /// <para><c>m_old</c> 是这条 DoT 自己那份快照的倍率（<see cref="PlanDotSnapshot.DamageMultiplierMilli"/>），<c>m_new</c> 直接读结算后槽位的快照、
    /// 不另算一份乘积，所以与 <c>BardMechanics.PlanStatusBonus.At</c> 永远同源；<c>m_new = m_old</c> 时 Δ 恰好为 0，「白刷」自然出局。</para>
    /// <para>① 的折现不是物理成本，是单步估价的代偿：世界侧对已有 DoT 原地重拍快照、跳相位不重置、跳数不损失，顶掉存量本身没有独立代价；
    /// 但单步估价看不见「这次提前之后下一次续期整体前移、可能错过下一个增益窗」，于是按已过去的跳数比例折现——
    /// 刚挂完又重挂（满存量）折到 0，快掉光（安全续期）时不受影响。② 不折现：那一整段是「到期再刷」无论如何都拿不到的新跳。</para>
    /// <para>延长项用「到期时的倍率」而不是写死 1.0：不刷的替代从来是「到期那一刻再刷」，那一刻锁进去的是 <c>PlanStatusBonus.At</c> 在到期时刻的值。
    /// 到期时反而更高时延长项为负——「窗口前的窗尾刷」因此是算出来的亏，不是一条禁令。</para>
    /// <para>跳数按 3 秒一跳、按剩余时长取整（<see cref="BardRewardModel.CountTicksOver"/>，左开右闭，与世界的全局跳伤相位同一口径）；目标寿命比到期更早时按寿命剪。</para>
    /// <para>剩余 ≤ 3 秒或已经断了不靠这里保底：那时 Δ 趋近 0、这一发总收益会输给填充 220，uptime 由 <see cref="BardSafetyPolicy.TryGetForcedRefresh"/> 的安全线强制。</para>
    /// <param name="state">结算前的状态（「到期时倍率」要在它上面按未来时刻求值）。</param>
    /// <param name="previous">结算前这个槽位。</param>
    /// <param name="next">结算后这个槽位（快照已重拍）。</param>
    /// <param name="effectiveAtMs">这一发生效的时刻，剩余跳从这里起算。</param>
    /// <param name="lifeEndMs">目标预计还能活到的绝对时刻（<see cref="long.MaxValue"/> = 不知道）。</param>
    /// <param name="partyProfile">队伍模板（与 <c>direct</c> 同一份，不许各用一份）。</param>
    public static float RefreshSlotGain(
        in PlannerState state,
        in PlanStatusSlot previous,
        in PlanStatusSlot next,
        long effectiveAtMs,
        long lifeEndMs,
        PlanPartyProfile? partyProfile)
    {
        if (!BardRewardModel.TryGetDotPotency(previous.StatusId, out var tickPotency))
            return 0f;

        var oldMilli = previous.DotSnapshot.DamageMultiplierMilli;
        var newMilli = next.DotSnapshot.DamageMultiplierMilli;
        if (oldMilli == PlanDotSnapshot.UnknownMilli || newMilli == PlanDotSnapshot.UnknownMilli)
            return float.NaN;

        // 发动率跟着快照走：新挂的那份锁的是"这一刻"的暴击/直击率，两条 DoT 各自读自己的槽位。
        var expected = BardRewardModel.ExpectedFactorOf(in next);
        if (float.IsNaN(expected))
            return float.NaN;

        var scale = BardRewardModel.MilliScale;
        var oldMultiplier = oldMilli / (float)scale;
        var newMultiplier = newMilli / (float)scale;

        // ① 手里剩下的跳：旧 DoT 还活着的那些，倍率从旧换新。
        var remainingEndMs = Math.Min(previous.ExpiresAtMs, Math.Min(next.ExpiresAtMs, lifeEndMs));
        var remainingTicks = remainingEndMs > effectiveAtMs
            ? Math.Min(BardRewardModel.CountTicksOver(effectiveAtMs, remainingEndMs), BardJobFacts.DotFullTicks)
            : 0;

        // ① 提前续期折现：单步估价把「手里剩下的全部跳从旧倍率换成新倍率」一次性记成这一发的收益，
        // 看不见「这次提前之后下一次续期整体前移、可能错过下一个增益窗」。DoT 越接近满存量这次续期越提前，被提前消耗的未来重拍机会越多，
        // 于是按「已经过去的跳数占满存量的比例」折现：比例只由 DotFullTicks 与 remainingTicks 推出，没有魔法常数、没有开关。
        var elapsedFraction = (float)(BardJobFacts.DotFullTicks - remainingTicks) / BardJobFacts.DotFullTicks;
        var total = tickPotency * remainingTicks * (newMultiplier - oldMultiplier) * expected * elapsedFraction;

        // ② 延长项：旧 DoT 到期之后、新 DoT 到期之前那几跳，只有"现在锁比到期时锁更值钱"的部分。
        var extensionFromMs = Math.Max(effectiveAtMs, previous.ExpiresAtMs);
        var extensionToMs = Math.Min(next.ExpiresAtMs, lifeEndMs);
        if (extensionToMs > extensionFromMs)
        {
            var extensionTicks = Math.Min(
                BardRewardModel.CountTicksOver(extensionFromMs, extensionToMs), BardJobFacts.DotFullTicks);
            if (extensionTicks > 0)
            {
                var deferredMilli = BardMechanics.PlanStatusBonus
                    .At(in state, previous.ExpiresAtMs, partyProfile)
                    .DamageMultiplierMilli;
                var deferredMultiplier = deferredMilli / (float)scale;
                total += tickPotency * extensionTicks * (newMultiplier - deferredMultiplier) * expected;
            }
        }

        return total;
    }

    /// <summary>资源进出的即时差价。目前只有绝峰箭一个消费者——它把灵魂之声一次清空。</summary>
    /// <para>绝峰箭档位威力 20→140、每点 +7，也就是 7 威力/点；扣掉 <c>7 × 当前灵魂之声</c> 之后这一发的净收益恰好是「它比把资源攒着多出来的那部分」：
    /// 灵魂之声不满 80 时净收益为 0（不如填充），满 80 时多出爆裂箭预兆那一段（该状态只在施放瞬间灵魂之声 ≥ 80 才授予）。</para>
    /// <para>不扣这一项，即时贪心会在灵魂之声 40 左右就把绝峰箭打出去，700 威力的爆裂箭永远解锁不了；已经握着爆裂箭预兆时不重复计价。</para>
    /// <para>折算用这一发自己的每点价值（<paramref name="direct"/> 除以档位威力），所以增伤、发动率、队伍支援、段数这些倍率天然跟着走。</para>
    private static float ResourceDelta(
        in PlannerState before,
        in PlannerState after,
        int actionId,
        long effectiveAtMs,
        float direct,
        PlanPartyProfile? partyProfile = null)
    {
        if (actionId != BardPotencyScalings.ApexArrow || direct <= 0f)
            return 0f;

        var soulVoice = BardMechanics.GaugeOf(in before, PlanGaugeField.SoulVoice);
        if (soulVoice <= 0)
            return 0f;

        var potency = BardPotencyScalings.PotencyOf(
            in before,
            actionId,
            BardActions.Of(BardAction.ApexArrow).BasePotency);
        if (potency <= 0f)
            return 0f;

        var bank = direct * (BardPotencyScalings.SoulVoicePotencyPerPoint * soulVoice) / potency;
        if (soulVoice < BardPotencyScalings.SoulVoiceBase)
            return -bank;
        if (HasBlastReady(in before) || !HasBlastReady(in after))
            return -bank;
        return BardRewardModel.DirectRewardOf(
            in before,
            (int)BardActions.Of(BardAction.BlastArrow).CanonicalId,
            effectiveAtMs,
            partyProfile) - bank;
    }

    private static bool HasBlastReady(in PlannerState state) =>
        BardMechanics.IndexOfSelfStatus(in state, BardStatusIds.BlastArrowReady) >= 0;

    /// <summary>这一发对敌方 DoT 槽位的总影响：新铺的按「结算后 − 结算前」的剩余跳伤，续期的按 <see cref="RefreshSlotGain"/> 的快照差价，最后减去掉光代价。</summary>
    /// <para>两条路径判据不同是因为两件事不同：新铺是「从无到有」，整份 DoT 都是赚的；续期是「同一段未来被重新拍了张照片」，总跳数不变，
    /// 变的只有每跳倍率与窗口相位。混用一个式子就必然要在某一边补一个折扣系数。</para>
    /// <para>槽位「变没变」只看会不会改变每跳价值/跳数的字段（到期、状态 id、快照倍率、锁定时刻）；没变的差值为 0，也避免读不到快照的无关 DoT 把整发毒成 NaN。</para>
    /// <param name="before">结算前的状态。</param>
    /// <param name="after">结算后的状态。</param>
    /// <param name="effectiveAtMs">这一发的生效时刻。</param>
    /// <param name="partyProfile">队伍模板；续期的"到期时倍率"要与直伤用同一份。</param>
    public static float DotDelta(
        in PlannerState before, in PlannerState after, long effectiveAtMs, PlanPartyProfile? partyProfile = null)
    {
        var total = 0f;
        var enemyCount = Math.Min(before.EnemyCount, PlanCapacity.Enemies);
        for (var enemy = 0; enemy < enemyCount; enemy++)
        {
            var remainingLifeMs = before.Enemies[enemy].EstimatedRemainingLifeMs;
            var lifeEndMs = remainingLifeMs > 0 ? before.NowMs + remainingLifeMs : long.MaxValue;
            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var previous = before.Enemies[enemy].Statuses[slotIndex];
                var next = after.Enemies[enemy].Statuses[slotIndex];
                if (!SlotChanged(in previous, in next))
                    continue;

                float contribution;
                if (IsRefresh(in previous, effectiveAtMs))
                {
                    contribution = RefreshSlotGain(
                        in before, in previous, in next, effectiveAtMs, lifeEndMs, partyProfile);
                }
                else
                {
                    var beforeValue = SlotValue(in previous, effectiveAtMs, lifeEndMs);
                    var afterValue = SlotValue(in next, effectiveAtMs, lifeEndMs);
                    if (float.IsNaN(beforeValue) || float.IsNaN(afterValue))
                        return float.NaN;
                    contribution = afterValue - beforeValue;
                }

                if (float.IsNaN(contribution))
                    return float.NaN;
                total += contribution;
            }

            total -= ExpiryCost(in after, effectiveAtMs, lifeEndMs, enemy);
        }

        return total;
    }

    /// <summary>这一发之后没有任何机会续上的那条 DoT 掉光的代价（正数，由 <see cref="DotDelta"/> 从总账里减）。</summary>
    /// <para>窗口是可推导的：一个 GCD 槽 + 重铺要占的槽数。下一次能交出 GCD 的时刻是 +<see cref="BardJobFacts.GcdSlotMs"/>；剩余不足一个槽的 DoT 会在那一发之前到期，
    /// 而到期之后伶牙俐齿铺不出它（3560 对两条目标侧 DoT 都是 RefreshOnly），只能用烈毒咬箭/风暴箭重铺，那一发又占一个槽，所以另一条若活不过两个槽也会掉：
    /// 剩余 ≤ 1 槽的那条必掉，另一条剩余 ≤ 2 槽则两条同掉。</para>
    /// <para>价格同样从事实表推出：掉光意味着这条 DoT 的下一份完整应用（<see cref="BardJobFacts.DotFullTicks"/> 跳 × 单跳威力）要从重铺之后才开始，
    /// 而重铺那一发只换回它自己的直接威力。两条重铺的直伤不同（150 / 100），所以「单掉烈毒咬箭」「单掉风暴箭」「两条同掉」是三个不同的数；目标剩余寿命短于掉光时刻时不计。</para>
    private static float ExpiryCost(in PlannerState after, long effectiveAtMs, long lifeEndMs, int enemy)
    {
        var slotMs = BardJobFacts.GcdSlotMs;
        if (slotMs <= 0)
            return 0f;

        var caustic = RemainingAt(in after.Enemies[enemy], BardStatusIds.CausticBite, effectiveAtMs);
        var storm = RemainingAt(in after.Enemies[enemy], BardStatusIds.Stormbite, effectiveAtMs);

        var causticAtRisk = IsDropAtRisk(caustic, slotMs, effectiveAtMs, lifeEndMs);
        var stormAtRisk = IsDropAtRisk(storm, slotMs, effectiveAtMs, lifeEndMs);
        if (!causticAtRisk && !stormAtRisk)
            return 0f;

        // 掉了一条之后要先花一格重铺它，所以另一条要活过两格才算安全。
        var causticCaught = IsDropAtRisk(caustic, 2 * slotMs, effectiveAtMs, lifeEndMs);
        var stormCaught = IsDropAtRisk(storm, 2 * slotMs, effectiveAtMs, lifeEndMs);
        if ((causticAtRisk && stormCaught) || (stormAtRisk && causticCaught))
            return PairDropCostPotency;

        return causticAtRisk ? CausticDropCostPotency : StormDropCostPotency;
    }

    // 这一发之后，剩余不足 windowMs 且目标活得比掉光时刻更久 ⇒ 这条 DoT 真的会掉。
    private static bool IsDropAtRisk(long remainingMs, long windowMs, long effectiveAtMs, long lifeEndMs) =>
        remainingMs > 0
        && remainingMs <= windowMs
        && lifeEndMs > effectiveAtMs + remainingMs;

    // 该敌人身上这条 DoT 在生效时刻还剩多久（不在/到期未知按 0，不参与到期账）。
    private static long RemainingAt(in PlanEnemySlot enemy, uint statusId, long atMs)
    {
        var best = 0L;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            var status = enemy.Statuses[index];
            if (!status.IsUsed || status.StatusId != statusId || !status.HasKnownExpiry)
                continue;

            var remaining = status.ExpiresAtMs - atMs;
            if (remaining > best)
                best = remaining;
        }

        return best;
    }

    /// <summary>槽位在生效时刻是否仍然在场（刷新），而不是新铺。</summary>
    private static bool IsRefresh(in PlanStatusSlot previous, long effectiveAtMs) =>
        previous.IsUsed && previous.HasKnownExpiry && previous.ExpiresAtMs > effectiveAtMs;

    /// <summary>一个 DoT 槽位从 <paramref name="fromMs"/> 到 <paramref name="toMs"/> 的剩余跳伤。</summary>
    public static float SlotValue(in PlanStatusSlot slot, long fromMs, long toMs)
    {
        if (!slot.IsUsed)
            return 0f;
        if (!BardRewardModel.TryGetDotPotency(slot.StatusId, out var tickPotency))
            return 0f;
        return BardRewardModel.DotSlotValueOver(slot, tickPotency, fromMs, toMs);
    }

    // 槽位是否被这一发改过：到期、状态 id、快照倍率、锁定时刻任一变化都算；层数与来源不影响剩余跳伤，不算。
    private static bool SlotChanged(in PlanStatusSlot before, in PlanStatusSlot after) =>
        before.StatusId != after.StatusId
        || before.ExpiresAtMs != after.ExpiresAtMs
        || before.DotSnapshot.DamageMultiplierMilli != after.DotSnapshot.DamageMultiplierMilli
        || before.DotSnapshot.LockedAtMs != after.DotSnapshot.LockedAtMs;
}
