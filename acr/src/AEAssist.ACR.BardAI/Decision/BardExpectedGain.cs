using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的收益算术：一次动作在"现在"值多少。**只有算术，没有规则。**
///
/// <para>
/// 直伤部分逐字复用 <c>BardRewardModel.DirectRewardOf</c>（威力档位 × 段数 × 自身增伤 ×
/// 发动率 × 队伍支援），DoT 部分是"结算后的剩余跳伤 − 结算前的剩余跳伤"：新铺的按新快照、
/// 被覆盖的按旧快照，两者都在同一时刻按同一窗口计。这样"刷新一条还剩 40 秒的 DoT"
/// 只赚到新的几跳，"覆盖一条还剩 2 秒的 DoT"才会付代价——不需要任何额外的比较规则。
/// </para>
/// <para>
/// **为什么 DoT 差值要走 `kernel.Apply` 而不是自己拍快照**：快照锁定、幂等刷新、伶牙俐齿
/// 同时续两条、DoT 的 proc 判定都在 <c>BardMechanics.TryApplyStatus</c> 里；在估值里再实现一遍
/// 就是第二份机制，两份机制的分叉没有任何断言看得见。所以这里先结算，再只对**发生变化**的槽位
/// 求差——没变的槽位差值恒为 0，跳过它们也避免了一条读不到快照的无关 DoT 把整发候选毒成 NaN。
/// </para>
/// <para>
/// 零直接威力的动作里，**歌**是唯一在这里有价钱的：`BardSongValue.Delta` 把"剩余拍数 ×
/// 每拍期望"折成等价威力，换歌时算的是新歌剩余拍 − 旧歌剩余拍。没有这一项，歌写 0 威力，
/// 负收益永远输给填充 220。其余零直接威力的动作（爆发开关 / 药水 / 纷乱箭一类）返回的 0 是
/// "这发不产生直伤"，不是"这发不值钱"：它们不走收益排序，由 `Policy/SchedulePlan` 的排班项
/// 在指定时刻强制交出。
/// </para>
/// </summary>
public static class BardExpectedGain
{
    /// <summary>
    /// 动作 <paramref name="action"/> 在 <paramref name="state"/> 下的即时收益；
    /// 不可结算或读数未知时返回 <see cref="float.NaN"/>（调用方必须跳过，不许按 0 兜底）。
    /// </summary>
    public static float Of(BardPlanningKernel kernel, in PlannerState state, in PlanAction action)
    {
        if (!kernel.Apply(state, action, out var after, out var effectiveAtMs))
            return float.NaN;

        var direct = BardRewardModel.DirectRewardOf(state, action.ActionId, effectiveAtMs);
        var total = direct
            + DotDelta(state, after, effectiveAtMs)
            + ResourceDelta(state, after, action.ActionId, effectiveAtMs, direct)
            + BardSongValue.Delta(state, after)
            - ProcOverwriteCost(in state, action.ActionId, effectiveAtMs);

        // **伶牙俐齿省下的那个 GCD**：两条 DoT 都在、且最近的一条已进续期窗时，这一发买到的
        // 不只是"剩余几跳按新倍率"（`DotDelta` 在快照没变时约等于 0），还有"不用等它们掉光后
        // 各补一次"。不补这一项，M ≈ M_old 时它只值 100 威力 < 填充 220，生产里于是退化成
        // "等掉光再各补一次"（真机日志 stormbite/caustic 各 4 次、DoT 覆盖 98 %）。
        //
        // **但这一项要按"顶掉了多少还没到期的存量"打折**：伶牙俐齿会同时续两条，其中一条
        // 还有 40 秒时，那 40 秒的续期被提前到现在，等于把这条 DoT 的下一次续期提前 40 秒，
        // 迟早多花一个 GCD。原样给满 220 时搜索会为了"另一条快断了"而顶掉这一条——实际读数
        // 就是 m1s 的 `dot-clip-per-min[caustic]` 28.2 s/min（参考 10.8，同一场的 stormbite 2.5），
        // 其中 40 秒级的裁剪全部来自这里。折扣按"提前量 / 一条 DoT 的完整时长"线性折算，
        // 与 220 本身同一个尺度：顶掉整条 = 这份信用归零，两条都在 3 秒内 = 原样给满。
        if (action.ActionId == IronJawsActionId)
            total += RefreshSavedGcdCredit(in state);

        return float.IsFinite(total) ? total : float.NaN;
    }

    /// <summary>
    /// 这一发**会给自己挂「辉煌箭就绪」**（3861）而手里已经握着一发时，顶掉旧 proc 的代价。
    ///
    /// <para>
    /// 就绪只有一个槽：新 proc 顶掉旧的，于是本来能换成一发辉煌箭（280）的那格变成
    /// 「还是只能换一发」——丢掉的是 <c>(280 − 220)</c> 这一发差价，乘上这一发真会 proc 的概率
    /// （事实表的 `ProcPermille`，Burst Shot / Shadowbite / 风暴箭 / 伶牙俐齿都是 35 %）。
    /// 不扣这一项时，「手里握着就绪却去续 DoT」在收益上完全免费——实测 m2s 的
    /// `refulgent-proc-waste` 是 24（顶掉 21 / 放坏 3），顶掉的那 21 发全是这种边际决策。
    /// </para>
    /// <para>
    /// 这是算术，不是规则：概率与差价都从事实表与估值表来，不看时间轴、不看副本、不看剩余战斗时长。
    /// 「握着 proc 去打别的 GCD」不扣（就绪持续 30 秒、不会被别的武器技能吃掉），
    /// 只有**这一发会重新掷同一个 proc**时才算，与 KPI 的口径一致。
    /// </para>
    /// </summary>
    private static float ProcOverwriteCost(in PlannerState state, int actionId, long effectiveAtMs)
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
            effectiveAtMs);
        var filler = BardRewardModel.DirectRewardOf(
            in state,
            (int)BardActions.Of(BardAction.BurstShot).CanonicalId,
            effectiveAtMs);
        var lost = refulgent - filler;
        if (!float.IsFinite(lost) || lost <= 0f)
            return 0f;

        return lost * permille / 1_000f;
    }

    /// <summary>伶牙俐齿的动作 id（与 <c>BardActions</c> 目录里的 3560 同源）。</summary>
    private const int IronJawsActionId = 3560;

    /// <summary>一次伶牙俐齿省下的那个 GCD 值多少：纯填充（爆发射击）的 220 威力。</summary>
    private const float RefreshSavedGcdPotency = 220f;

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

    /// <summary>
    /// 伶牙俐齿"省下一次重铺"的信用，**扣掉它顺手顶掉的另一条 DoT 的提前量**。
    ///
    /// <para>
    /// 两条都在时，最近的那条已进续期窗（≤ <see cref="BardDotRefreshGate.RefreshDeadlineMs"/>）
    /// 才谈得上"省一次重铺"；另一条剩余越久，这次续期把它的周期往前推得越多，
    /// 折扣就越大（按 <see cref="BardJobFacts.DotDurationMs"/> 线性折算）。
    /// 一条已经掉了则属于补缺口，`DotDelta` 会把新挂的那条全额算进去，不再补这一项。
    /// </para>
    /// </summary>
    private static float RefreshSavedGcdCredit(in PlannerState state)
    {
        var caustic = MaxDotRemaining(in state, BardStatusIds.CausticBite);
        var storm = MaxDotRemaining(in state, BardStatusIds.Stormbite);
        if (caustic <= 0 || storm <= 0)
            return 0f;

        var duration = BardJobFacts.DotDurationMs;
        if (duration <= 0)
            return 0f;

        var waste = ClippedShare(caustic, duration) + ClippedShare(storm, duration);
        return RefreshSavedGcdPotency * Math.Clamp(1f - waste, 0f, 1f);
    }

    // 这一条 DoT 被提前续期时"白顶掉"的比例：到期窗口内的那 3 秒不算浪费（本来就要续了）。
    private static float ClippedShare(long remainingMs, long durationMs)
    {
        if (remainingMs <= BardDotRefreshGate.RefreshDeadlineMs)
            return 0f;

        var early = remainingMs - BardDotRefreshGate.RefreshDeadlineMs;
        return Math.Clamp(early / (float)durationMs, 0f, 1f);
    }

    /// <summary>所有敌人身上该状态的最长剩余（与 DoT 定价同一口径）。</summary>
    private static long MaxDotRemaining(in PlannerState state, uint statusId)
    {
        var best = 0L;
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slot = 0; slot < PlanCapacity.EnemyStatusesPerEnemy; slot++)
            {
                var status = state.Enemies[enemy].Statuses[slot];
                if (!status.IsUsed || status.StatusId != statusId || !status.HasKnownExpiry)
                    continue;

                var remaining = status.ExpiresAtMs - state.NowMs;
                if (remaining > best)
                    best = remaining;
            }
        }

        return best;
    }

    /// <summary>
    /// 资源进出的即时差价。目前只有绝峰箭（16496）一个消费者——它把灵魂之声一次清空。
    ///
    /// <para>
    /// **为什么要把灵魂之声按边际价扣回去**：绝峰箭的档位威力本身就是 20→140、每点 +7，
    /// 也就是"7 威力 / 点灵魂之声"。扣掉 <c>7 × 当前灵魂之声</c> 之后，这一发的净收益恰好是
    /// "它比把资源攒着多出来的那部分"：灵魂之声不满 80 时净收益为 0（不如填充 GCD），
    /// 满 80 时多出爆裂箭预兆那一段（<c>BardStatusIds.BlastArrowReady</c> 只在施放瞬间
    /// 灵魂之声 ≥ 80 才授予，见 `Generated/Facts.g.cs:107`）。不扣这一项，即时贪心会在
    /// 灵魂之声 40 左右就把绝峰箭打出去，700 威力的爆裂箭永远解锁不了。
    /// </para>
    /// <para>
    /// 这条是算术（资源的机会成本），不是规则：不看时间轴、不看剩余战斗时长，只把"这次消耗
    /// 掉的东西值多少"算进同一发里。已经握着爆裂箭预兆时不重复计价——那一段是 Training 侧
    /// 的既有授予，重复加会把绝峰箭抬过真实价值。
    /// </para>
    /// <para>
    /// 折算用的是**这一发自己的每点价值**（<paramref name="direct"/> 除以档位威力），所以增伤、
    /// 发动率、队伍支援、段数这些倍率天然跟着走，不需要在别处再乘一遍。
    /// </para>
    /// </summary>
    private static float ResourceDelta(
        in PlannerState before,
        in PlannerState after,
        int actionId,
        long effectiveAtMs,
        float direct)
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
            effectiveAtMs) - bank;
    }

    private static bool HasBlastReady(in PlannerState state) =>
        BardMechanics.IndexOfSelfStatus(in state, BardStatusIds.BlastArrowReady) >= 0;

    /// <summary>
    /// 结算前后**发生变化**的敌方 DoT 槽位剩余跳伤差值（结算后 − 结算前）。
    /// 窗口起点是生效时刻，终点同时受槽位到期与目标剩余寿命约束。
    ///
    /// <para>
    /// **刷新要扣掉"到期后按基准倍率重挂"的反事实基线**：
    /// 不刷新时，旧 DoT 到期后会以基准倍率 1.0 重新挂上，所以"新到期 − 旧到期"那几跳并不是白赚，
    /// 它们只是替换了将来本来就会有的那几跳。差值口径下必须显式减掉，否则伶牙俐齿会在两条 DoT
    /// 都还剩 30 多秒时被反复选中——纯即时贪心看不到"这次刷新顶掉的是下一次刷新"。
    /// 这条是算术，不是规则：满倍率下它的值恰好等于伶牙俐齿本体（100），与手写基线的
    /// <c>BardDotValuation.RefreshEquivalentPotency</c> 同解。
    /// </para>
    /// </summary>
    public static float DotDelta(in PlannerState before, in PlannerState after, long effectiveAtMs)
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

                var beforeValue = SlotValue(in previous, effectiveAtMs, lifeEndMs);
                var afterValue = SlotValue(in next, effectiveAtMs, lifeEndMs);
                if (float.IsNaN(beforeValue) || float.IsNaN(afterValue))
                    return float.NaN;

                var baseline = IsRefresh(in previous, effectiveAtMs)
                    ? RefreshBaseline(in previous, in next, beforeValue, effectiveAtMs, lifeEndMs)
                    : 0f;
                if (float.IsNaN(baseline))
                    return float.NaN;

                total += afterValue - beforeValue - baseline;
            }

            total -= ExpiryCost(in after, effectiveAtMs, lifeEndMs, enemy);
        }

        return total;
    }

    /// <summary>
    /// 一次**刷新**的反事实基线，按"旧 DoT 还活多久"分成两种情形。
    ///
    /// <para>
    /// **旧 DoT 活得过一个 GCD 槽**：真实的替代不是"从此不再刷"，而是"下一个 GCD 再刷"。
    /// 两种做法拿到的跳数几乎一样（45 秒窗口只平移了一个槽），差的只是这一个槽里
    /// 旧快照与新快照的差价，所以净额很小。<b>不这么算就会把"提前一个 GCD 重拍快照"记成
    /// 赚了整整一份 DoT 的差价</b>——实测 lindwurm 在 17.4 s / 123.9 s / 142.3 s 三处，
    /// 伶牙俐齿被判成比爆发射击高 79.6，而重放里换成爆发射击反而多 120（正好是
    /// 220 − 100 的直伤差，说明那一次刷新的 DoT 部分真实价值接近 0）。
    /// </para>
    /// <para>
    /// **旧 DoT 活不过一个槽**：下一个 GCD 已经来不及，替代是"掉光后重铺"，
    /// 这时才用旧到期基线（<see cref="BaselineValue"/>：旧 DoT 到期后按基准倍率 1.0 重挂）。
    /// </para>
    /// </summary>
    private static float RefreshBaseline(
        in PlanStatusSlot previous,
        in PlanStatusSlot next,
        float noActionValue,
        long effectiveAtMs,
        long lifeEndMs)
    {
        var slotMs = BardJobFacts.GcdSlotMs;
        var remainingMs = previous.ExpiresAtMs - effectiveAtMs;
        if (slotMs <= 0 || remainingMs <= slotMs)
            return BaselineValue(in previous, in next, effectiveAtMs, lifeEndMs);

        // 反事实：旧 DoT 按旧快照跳到下一格，随后重拍的那一份从那一格起算、同样一份完整时长。
        var deferredAtMs = effectiveAtMs + slotMs;
        var oldSide = TicksUpTo(
            in previous,
            effectiveAtMs,
            Math.Min(deferredAtMs, previous.ExpiresAtMs),
            lifeEndMs);
        var newSide = TicksUpTo(
            in next,
            deferredAtMs,
            next.ExpiresAtMs,
            lifeEndMs);
        if (float.IsNaN(oldSide) || float.IsNaN(newSide))
            return float.NaN;

        // DotDelta 的形状是 after − before − baseline；这里要的净额是 after − 反事实，
        // 所以基线取"反事实本身比不动作多出来的那一份"。
        return oldSide + newSide - noActionValue;
    }

    /// <summary>
    /// 一个 DoT 槽位在 <c>[fromMs, toMs]</c> 里、**按它自己锁定的快照**跳出来的伤害。
    /// 与 <see cref="SlotValue"/> 的区别只有一个：窗口终点可以越过槽位自身的到期时刻
    /// （反事实里"重拍之后从下一格起算"需要这样读），到期由调用方给的 <paramref name="toMs"/> 决定。
    /// </summary>
    private static float TicksUpTo(in PlanStatusSlot slot, long fromMs, long toMs, long lifeEndMs)
    {
        if (!slot.IsUsed || !slot.HasKnownExpiry)
            return 0f;
        if (!BardRewardModel.TryGetDotPotency(slot.StatusId, out var tickPotency))
            return 0f;
        if (slot.DotSnapshot.DamageMultiplierMilli == PlanDotSnapshot.UnknownMilli)
            return float.NaN;

        var expected = BardRewardModel.ExpectedFactorOf(in slot);
        if (float.IsNaN(expected))
            return float.NaN;

        var beginMs = Math.Max(fromMs, slot.DotSnapshot.LockedAtMs);
        var endMs = Math.Min(toMs, lifeEndMs);
        if (endMs <= beginMs)
            return 0f;

        var ticks = BardRewardModel.CountTicksOver(beginMs, endMs);
        if (ticks <= 0)
            return 0f;

        return tickPotency * ticks * (slot.DotSnapshot.DamageMultiplierMilli / 1000f) * expected;
    }

    /// <summary>
    /// 这一发之后**没有任何机会续上**的那条 DoT 掉光的代价（正数，由 <see cref="DotDelta"/> 从总账里减）。
    ///
    /// <para>
    /// **窗口是可推导的：一个 GCD 槽 + 重铺要占的槽数。** 这一发之后，下一次能交出 GCD 的时刻是
    /// <c>+GcdSlotMs</c>（<see cref="BardJobFacts.GcdSlotMs"/>）。剩余不足一个槽的 DoT 会在那一发之前
    /// 到期，而到期之后伶牙俐齿**铺不出它**（3560 对两条目标侧 DoT 都是 <c>RefreshOnly</c>），只能用
    /// 烈毒咬箭 / 风暴箭自己重铺；那一发又占掉一个槽，所以另一条 DoT 若活不过两个槽，也会在这次重铺之前
    /// 掉。判据于是分成两半：剩余 ≤ 1 槽的那条必掉；另一条剩余 ≤ 2 槽则两条同掉。两个槽数正是
    /// 「这次不刷，下一次最早什么时候能刷上」的算术结果，不是拍出来的时间常数。
    /// </para>
    /// <para>
    /// **价格同样从事实表推出来**：掉光意味着这条 DoT 的下一份**完整应用**（<see cref="BardJobFacts.DotFullTicks"/>
    /// 跳 × 该条单跳威力）要从重铺之后才开始，而重铺那一发只换回它自己的直接威力。单条掉按单条的价；
    /// 两条同掉要按两条合计的价——两条重铺的直伤不同（烈毒咬箭 150 / 风暴箭 100），所以「单掉烈毒咬箭」
    /// 「单掉风暴箭」「两条同掉」是三个不同的数，混用一个数会把单条掉低估或把两条掉高估。
    /// 目标剩余寿命短于掉光时刻时不计：目标先死，就没有「之后还得重铺」这件事。
    /// </para>
    /// </summary>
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

    /// <summary>
    /// 反事实基线：旧到期之后到新到期之间那几跳，本来会以基准倍率 1.0 重挂，因此不算刷新赚到的。
    /// 一跳按 <paramref name="next"/> 的快照发动率折算期望（发动率与倍率是两件事）。
    /// </summary>
    private static float BaselineValue(
        in PlanStatusSlot previous,
        in PlanStatusSlot next,
        long effectiveAtMs,
        long lifeEndMs)
    {
        if (!next.HasKnownExpiry || !next.IsUsed)
            return 0f;
        if (!BardRewardModel.TryGetDotPotency(next.StatusId, out var tickPotency))
            return 0f;

        var fromMs = Math.Max(effectiveAtMs, previous.ExpiresAtMs);
        var toMs = Math.Min(next.ExpiresAtMs, lifeEndMs);
        if (toMs <= fromMs)
            return 0f;

        var ticks = BardRewardModel.CountTicksOver(fromMs, toMs);
        if (ticks <= 0)
            return 0f;

        var expected = BardRewardModel.ExpectedFactorOf(in next);
        return float.IsNaN(expected) ? float.NaN : tickPotency * ticks * expected;
    }

    /// <summary>一个 DoT 槽位从 <paramref name="fromMs"/> 到 <paramref name="toMs"/> 的剩余跳伤。</summary>
    public static float SlotValue(in PlanStatusSlot slot, long fromMs, long toMs)
    {
        if (!slot.IsUsed)
            return 0f;
        if (!BardRewardModel.TryGetDotPotency(slot.StatusId, out var tickPotency))
            return 0f;
        return BardRewardModel.DotSlotValueOver(slot, tickPotency, fromMs, toMs);
    }

    // 槽位是否被这一发改过：到期、状态 id、快照倍率、锁定时刻任一变化都算。
    // 只比"会不会改变每跳价值/跳数"的字段，不算 Stamp/Stacks —— 层数与来源不影响剩余跳伤。
    private static bool SlotChanged(in PlanStatusSlot before, in PlanStatusSlot after) =>
        before.StatusId != after.StatusId
        || before.ExpiresAtMs != after.ExpiresAtMs
        || before.DotSnapshot.DamageMultiplierMilli != after.DotSnapshot.DamageMultiplierMilli
        || before.DotSnapshot.LockedAtMs != after.DotSnapshot.LockedAtMs;
}

