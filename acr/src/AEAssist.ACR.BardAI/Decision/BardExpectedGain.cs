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
/// 发动率 × 队伍支援）。
/// </para>
/// <para>
/// <b>续期（伶牙俐齿 / 手动重挂）的 DoT 部分是"快照差价"，不是"剩余存量差价"</b>：见
/// <see cref="RefreshSlotGain"/>。一句话——这一发锁进去的新倍率，比手里那条 DoT
/// 已经锁住的旧倍率值钱多少，值出来的部分够不够付这一发 GCD（与填充 220 比大小由调用方做，
/// 这里只如实给出"这一发的总收益"，直伤 100 已在 <c>direct</c> 里）。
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

        // 队伍模板取自内核（不是全局默认那一份）：队伍支援窗的起点随"起手打几发 GCD"走，
        // 同一个决策里所有估值必须看到同一个起点，否则直伤与 DoT 快照会用两个窗口。
        var direct = BardRewardModel.DirectRewardOf(state, action.ActionId, effectiveAtMs, kernel.PartyProfile);
        var total = direct
            + DotDelta(state, after, effectiveAtMs, kernel.PartyProfile)
            + ResourceDelta(state, after, action.ActionId, effectiveAtMs, direct, kernel.PartyProfile)
            + BardSongValue.Delta(state, after)
            - ProcOverwriteCost(in state, action.ActionId, effectiveAtMs, kernel.PartyProfile);

        return float.IsFinite(total) ? total : float.NaN;
    }

    /// <summary>
    /// 这一发**会给自己挂「辉煌箭就绪」**（3861）而手里已经握着一发时，顶掉旧 proc 的代价。
    ///
    /// <para>
    /// 就绪只有一个槽：新 proc 顶掉旧的，于是本来能换成一发辉煌箭（280）的那格变成
    /// 「还是只能换一发」——丢掉的是 <c>(280 − 220)</c> 这一发差价，乘上这一发真会 proc 的概率
    /// （事实表的 `ProcPermille`，Burst Shot / Shadowbite / 风暴箭 / 伶牙俐齿都是 35 %）。
    /// 不扣这一项时，「手里握着就绪却去续 DoT」在收益上完全免费，而真实场次里被顶掉的
    /// proc 全出自这种边际决策。
    /// </para>
    /// <para>
    /// 这是算术，不是规则：概率与差价都从事实表与估值表来，不看时间轴、不看副本、不看剩余战斗时长。
    /// 「握着 proc 去打别的 GCD」不扣（就绪持续 30 秒、不会被别的武器技能吃掉），
    /// 只有**这一发会重新掷同一个 proc**时才算，与 KPI 的口径一致。
    /// </para>
    /// </summary>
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

    /// <summary>
    /// 一次**续期**（刷新一条还挂着的 DoT）在快照口径下的净收益：把手里那条 DoT 剩余的跳
    /// 从旧倍率换成这一发锁进去的新倍率，加上"现在锁比到期再锁多出来的那一段"，全部折成威力。
    ///
    /// <para>
    /// <b>式子（每条 DoT 各算各的，两条 DoT 分别决定）：</b>
    /// <code>
    /// Δ = 单跳威力 × 剩余跳数 × (m_new − m_old) × 已过去比例      // ① 手里还剩的跳，倍率旧→新，并按提前量折现
    ///   + 单跳威力 × 延长跳数 × (m_new − m_到期时)                // ② 只有"现在锁更值钱"的部分，不折现
    /// 已过去比例 = (满跳数 − 剩余跳数) / 满跳数                    // 只由职业事实推出，无魔法常数、无开关
    /// </code>
    /// `m_old` 是这条 DoT 自己那份快照的倍率（<see cref="PlanDotSnapshot.DamageMultiplierMilli"/>），
    /// `m_new` 是这一发落地后真的会被锁进去的那一个（直接读结算后槽位的快照，**不另算一份乘积**，
    /// 所以与 `BardMechanics.PlanStatusBonus.At` 永远同源）。
    /// </para>
    /// <para>
    /// <b>为什么不再用"结算后存量 − 结算前存量 − 到期基线"。</b>旧口径里刷新一条还剩 40 秒的
    /// DoT 会赚到"整整一份新 DoT 减去旧的那几跳"，于是被"提前 40 秒续期"这件事在差值里反复计价；
    /// 而真正被这一发改变的东西只有两件：手里那几跳换了个倍率、以及锁住的窗口提前了。把这两件
    /// 分开算，`m_new = m_old` 时 Δ 恰好为 0——"白刷"自然出局。
    /// </para>
    /// <para>
    /// <b>① 的折现不是物理成本，是单步估价的代偿。</b>世界侧
    /// <c>BardMechanics.TryApplyStatus</c> 对已有 DoT 原地重拍快照、3 秒跳相位不重置、跳数不损失，
    /// 所以"顶掉剩余 40 秒存量"本身没有独立代价（这也是 <c>negative-results.md</c> §P4 删掉
    /// <c>RefreshSavedGcdCredit</c> 的理由：再给一次 credit 等于把同一发 GCD 数两遍）。但单步估价
    /// 把"手里剩下的全部跳从旧倍率换成新倍率"一次性记成这一发的收益，看不见"这次提前之后，
    /// 下一次续期整体前移、可能错过下一个增益窗"这条多步代价（<c>negative-results.md:303,305</c>）。
    /// 于是按"已经过去的跳数占满存量的比例"折现 ①：刚挂完又重挂（满存量）折到 0 自然出局，
    /// 快掉光（安全续期）时折价趋 0、不受影响，平倍率时 Δ 仍为 0。这是 S6 真机复核后按三集
    /// 20 副本逐副本配对采纳的**启发式**，不是 <c>:305</c> 说的多步正解；真正的机制缺口仍是
    /// S1 的 0.3s 效果落地延迟与 E2 全周期求解。② 不折现：那一整段是"到期再刷"无论如何都拿
    /// 不到的新跳，与提前量无关。
    /// </para>
    /// <para>
    /// <b>延长项为什么用"到期时的倍率"而不是写死的 1.0。</b>不刷的替代从来不是"从此不刷"，
    /// 而是"到期那一刻再刷"：那一刻锁进去的是 <see cref="BardMechanics.PlanStatusBonus.At"/> 在
    /// 到期时刻的值（猛者/光明神/队伍支援窗都会随绝对时刻变）。若到期时反而更高（窗口正好落在
    /// 到期点上），延长项就是负的——"窗口前的窗尾刷"因此是**算出来的亏**，不是一条禁令。
    /// 反过来，若现在比到期时高（现在在窗里、到期出窗），延长的那一整段都按差价赚。
    /// </para>
    /// <para>
    /// <b>跳数按 3 秒一跳、按剩余时长取整</b>（<see cref="BardRewardModel.CountTicksOver"/>，
    /// 左开右闭，与世界的全局跳伤相位同一口径），不用"45 秒满跳"顶替剩余跳数——剩 8 秒就是 2 跳。
    /// 目标寿命（<paramref name="lifeEndMs"/>）比到期更早时按寿命剪：目标先死就没有延长这一说。
    /// </para>
    /// <para>
    /// <b>`remaining ≤ 3 秒` 或已经断了不靠这里保底。</b>这里的 Δ 在快照没变时确实趋近 0，
    /// 而"这一发总收益 = 直伤 100 + Δ"会输给填充 220；uptime 由
    /// <see cref="BardSafetyPolicy.TryGetForcedRefresh"/> 的安全线强制，不由收益投票。
    /// </para>
    /// </summary>
    /// <param name="state">结算**前**的状态（"到期时倍率"要在它上面按未来时刻求值）。</param>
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

        // ① 提前续期折现（S6 真机复核后采纳，见 negative-results.md「S6 真机复核」）：
        // 单步估价把"手里剩下的全部跳从旧倍率换成新倍率"一次性记成这一发的收益，
        // 看不见"这次提前之后，下一次续期整体前移、可能错过下一个增益窗"这条多步代价。
        // DoT 越接近满存量，这次续期越提前、被提前消耗掉的未来重拍机会越多，于是按
        // "已经过去的跳数占满存量的比例"折现 ①：刚挂完又重挂（满存量）折到 0 自然出局，
        // 快掉光（安全续期）时折价趋 0、不受影响，平倍率时 Δ 仍为 0。
        // 比例只由职业事实 DotFullTicks 与 remainingTicks 推出，没有魔法常数、没有开关；
        // 采纳依据是三集 20 副本逐副本配对（合计中位 +0.3954%，42 正 / 0 负 / 18 零，
        // 符号检验 p < 1e-8，三集无一中位为负，无符号翻转）。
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

    /// <summary>
    /// 资源进出的即时差价。目前只有绝峰箭（16496）一个消费者——它把灵魂之声一次清空。
    ///
    /// <para>
    /// **为什么要把灵魂之声按边际价扣回去**：绝峰箭的档位威力本身就是 20→140、每点 +7，
    /// 也就是"7 威力 / 点灵魂之声"。扣掉 <c>7 × 当前灵魂之声</c> 之后，这一发的净收益恰好是
    /// "它比把资源攒着多出来的那部分"：灵魂之声不满 80 时净收益为 0（不如填充 GCD），
    /// 满 80 时多出爆裂箭预兆那一段（<c>BardStatusIds.BlastArrowReady</c> 只在施放瞬间
    /// 灵魂之声 ≥ 80 才授予，见生成的 `Facts.g.cs`）。不扣这一项，即时贪心会在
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

    /// <summary>
    /// 这一发对敌方 DoT 槽位的总影响：**新铺**的按"结算后 − 结算前"的剩余跳伤，
    /// **续期**的按 <see cref="RefreshSlotGain"/> 的快照差价，最后减去掉光代价。
    ///
    /// <para>
    /// 两条路径的判据不同，是因为两件事不同：新铺是"从无到有"（整份 DoT 都是赚的），
    /// 续期是"同一段未来被重新拍了张照片"（总跳数不变，变的只有每跳的倍率与窗口相位）。
    /// 混用一个式子就必然要在某一边补一个折扣系数——旧口径补的是 <c>RefreshSavedGcdCredit</c>，
    /// 而它把"省下一次重铺"记成固定 220，于是续期在任何倍率下都比填充值钱。
    /// </para>
    /// <para>
    /// 槽位"变没变"只看会不会改变每跳价值/跳数的字段（到期、状态 id、快照倍率、锁定时刻）；
    /// 没变的槽位差值为 0，同时避免一条读不到快照的无关 DoT 把整发候选毒成 NaN。
    /// </para>
    /// </summary>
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

