using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把当帧状态折成 owner 那张账：① 被覆盖的剩余段换成新倍率、② 延长出来的那一段（两个 m_普通 口径）、
/// ③ 那一格填充的机会成本减去伶牙俐齿自身直伤（两个序列各含一发 IJ、各含一发填充，直伤只是时间互换）。
/// 同时算一份代码口径的对照（含快照暴击/直击期望与 ① 的 <c>elapsedFraction</c> 折现）。
/// <para>所有倍率只走 <see cref="BardMechanics.PlanStatusBonus.At"/>，队伍模板只走
/// <see cref="BardPartyWindow.ProfileFor"/>（与策略当帧同一份），不在这里手拼乘子。</para>
/// </summary>
internal static class DotRefreshLedger
{
    private const double MilliScale = BardRewardModel.MilliScale;

    /// <summary>把一条决策点折成一行账。</summary>
    internal static DotRefreshRow Build(string scenario, in DotRefreshPoint point)
    {
        var state = point.State;
        var nowMs = point.NowMs;
        var profile = BardPartyWindow.ProfileFor(point.PartyWindowStartMs);
        var bonusNow = BardMechanics.PlanStatusBonus.At(in state, nowMs, profile, point.HasPotionBuff);
        var multiplierNow = bonusNow.DamageMultiplierMilli / MilliScale;
        var multiplierFortyFive =
            BardMechanics.PlanStatusBonus.At(in state, nowMs + BardJobFacts.DotDurationMs, profile).DamageMultiplierMilli / MilliScale;

        var (modifiers, reconstructed) = DescribeModifiers(in state, nowMs, profile, point.HasPotionBuff);
        if (Math.Abs(reconstructed - multiplierNow) > 0.002)
            modifiers += "?";

        var enemyIndex = ResolveEnemy(in state);
        var lifeEndMs = ResolveLifeEnd(in state, enemyIndex, nowMs);
        var caustic = BuildLine(in state, enemyIndex, nowMs, lifeEndMs, BardStatusIds.CausticBite,
            BardJobFacts.CausticTickPotency, in bonusNow, profile, "caustic");
        var storm = BuildLine(in state, enemyIndex, nowMs, lifeEndMs, BardStatusIds.Stormbite,
            BardJobFacts.StormTickPotency, in bonusNow, profile, "storm");

        var filler = BestFiller(in state, in point, nowMs, profile);
        var thirdTerm = filler.Potency * multiplierNow;
        // 提前刷的替代是「等 N 秒到期再刷」：两边各有一发 IJ、各有一格填充，直伤只是时间互换，净差为 0。
        // 所以 ③ 只能收「填充 − IJ 自身直伤」，且两者都按此刻的倍率与期望发动率定价（与候选增益同一把尺子）。
        var jawsOwnPotency = BardRewardModel.DirectRewardOf(
            in state, (int)BardActions.Of(BardAction.IronJaws).CanonicalId, nowMs, profile);

        var firstSum = caustic.FirstTerm + storm.FirstTerm;
        var secondSumA = caustic.SecondTermA + storm.SecondTermA;
        var secondSumB = caustic.SecondTermB + storm.SecondTermB;
        var firstSumCode = caustic.FirstTermCode + storm.FirstTermCode;
        var secondSumACode = caustic.SecondTermACode + storm.SecondTermACode;

        var jawsInDomain = point.DomainCaptured && point.IronJawsIndex >= 0 && point.IronJawsIndex < point.Gains.Length;
        var jawsGain = jawsInDomain ? point.Gains[point.IronJawsIndex] : double.NaN;
        return new DotRefreshRow
        {
            Scenario = scenario,
            NowMs = nowMs,
            Gate = point.Gate,
            Pick = PickName(point),
            Refreshed = point.Pick == BardAction.IronJaws,
            InPartyWindow = profile.IsInSupportWindow(nowMs),
            InBurst = state.InBurstWindow,
            Modifiers = modifiers,
            MultiplierNow = multiplierNow,
            MultiplierFortyFive = multiplierFortyFive,
            Caustic = caustic,
            Storm = storm,
            Filler = filler.Name,
            FillerSource = filler.Source,
            FillerPotency = filler.Potency,
            FillerGain = filler.Gain,
            ThirdTerm = thirdTerm,
            JawsOwnPotency = jawsOwnPotency,
            // `TotalA/B` 是 owner 原始 ③（只减填充）的账面；`TotalANet/BNet` 是修正 ③（再减 IJ 自身直伤）的账面。
            TotalA = firstSum + secondSumA - thirdTerm,
            TotalB = firstSum + secondSumB - thirdTerm,
            TotalANet = firstSum + secondSumA - thirdTerm + jawsOwnPotency,
            TotalBNet = firstSum + secondSumB - thirdTerm + jawsOwnPotency,
            TotalCode = firstSumCode + secondSumACode - filler.Gain + jawsOwnPotency,
            JawsInDomain = jawsInDomain,
            CodeMarginal = double.IsNaN(jawsGain) ? double.NaN : jawsGain - filler.Gain,
            JawsCandidateGain = jawsGain,
        };
    }

    private static string PickName(in DotRefreshPoint point)
    {
        if (point.Pick is not { } pick)
            return "none";

        var key = BardActions.Of(pick).Key.Value;
        return key.Length > 0 ? key : pick.ToString();
    }

    // 这一拍的主目标：优先身上挂着两条 DoT 的那个敌人（没有就挂一条的，再没有就第一个）。
    private static int ResolveEnemy(in PlannerState state)
    {
        var best = -1;
        var bestScore = -1;
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            var enemy = state.Enemies[enemyIndex];
            if (!enemy.IsUsed)
                continue;

            var score = 0;
            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = enemy.Statuses[slotIndex];
                if (slot.IsUsed && (slot.StatusId == BardStatusIds.CausticBite || slot.StatusId == BardStatusIds.Stormbite))
                    score++;
            }

            if (score <= bestScore)
                continue;
            bestScore = score;
            best = enemyIndex;
        }

        return best;
    }

    private static long ResolveLifeEnd(in PlannerState state, int enemyIndex, long nowMs)
    {
        if (enemyIndex < 0)
            return long.MaxValue;
        var remaining = state.Enemies[enemyIndex].EstimatedRemainingLifeMs;
        return remaining > 0 ? nowMs + remaining : long.MaxValue;
    }

    private static DotRefreshDotLine BuildLine(
        in PlannerState state,
        int enemyIndex,
        long nowMs,
        long lifeEndMs,
        uint statusId,
        float tickPotency,
        in BardMechanics.PlanStatusBonus bonusNow,
        PlanPartyProfile profile,
        string label)
    {
        if (enemyIndex < 0)
            return DotRefreshDotLine.Absent(label);

        var slotIndex = -1;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            var slot = state.Enemies[enemyIndex].Statuses[index];
            if (!slot.IsUsed || slot.StatusId != statusId)
                continue;
            slotIndex = index;
            break;
        }

        if (slotIndex < 0)
            return DotRefreshDotLine.Absent(label);

        var previous = state.Enemies[enemyIndex].Statuses[slotIndex];
        var remainingSeconds = previous.RemainingAtMs(nowMs) / 1_000d;
        var oldMilli = previous.DotSnapshot.DamageMultiplierMilli;
        if (oldMilli == PlanDotSnapshot.UnknownMilli)
            return DotRefreshDotLine.Unknown(label, previous.ExpiresAtMs, previous.DotSnapshot.LockedAtMs, remainingSeconds);

        // ① 的剩余段：只到旧 DoT 到期（再被目标寿命截断），按跳数算。
        var remainingEndMs = Math.Min(previous.ExpiresAtMs, lifeEndMs);
        var remainingTicks = remainingEndMs > nowMs
            ? (int)Math.Min(BardRewardModel.CountTicksOver(nowMs, remainingEndMs), BardJobFacts.DotFullTicks)
            : 0;

        // ② 的延长段：新 DoT 的 45 秒之外多出来的那一段（现在刷 vs 等它到期再刷）。
        var extensionFromMs = Math.Max(nowMs, previous.ExpiresAtMs);
        var extensionToMs = Math.Min(nowMs + BardJobFacts.DotDurationMs, lifeEndMs);
        var extensionTicks = extensionToMs > extensionFromMs
            ? (int)Math.Min(BardRewardModel.CountTicksOver(extensionFromMs, extensionToMs), BardJobFacts.DotFullTicks)
            : 0;

        var oldMultiplier = oldMilli / MilliScale;
        var newMultiplier = bonusNow.DamageMultiplierMilli / MilliScale;
        var expiryMultiplier = BardMechanics.PlanStatusBonus.At(in state, previous.ExpiresAtMs, profile).DamageMultiplierMilli / MilliScale;
        var fortyFiveMultiplier = BardMechanics.PlanStatusBonus.At(in state, nowMs + BardJobFacts.DotDurationMs, profile).DamageMultiplierMilli / MilliScale;

        var firstTerm = tickPotency * remainingTicks * (newMultiplier - oldMultiplier);
        var secondTermA = tickPotency * extensionTicks * (newMultiplier - expiryMultiplier);
        var secondTermB = tickPotency * extensionTicks * (newMultiplier - fortyFiveMultiplier);

        // 代码口径：`next` 槽就是把这一拍刷上去的那份快照，与 `BardExpectedGain` 看到的输入同形。
        var next = previous;
        next.RefreshDotUntil(
            nowMs + BardJobFacts.DotDurationMs,
            previous.Stacks == 0 ? (byte)1 : previous.Stacks,
            PlanFactStamp.Applied,
            nowMs,
            bonusNow.DamageMultiplierMilli,
            bonusNow.CriticalHitRateMilli,
            bonusNow.CriticalHitMultiplierMilli,
            bonusNow.DirectHitRateMilli,
            bonusNow.DirectHitMultiplierMilli);
        var expected = BardRewardModel.ExpectedFactorOf(in next);
        var elapsedFraction = (float)(BardJobFacts.DotFullTicks - remainingTicks) / BardJobFacts.DotFullTicks;
        var firstTermCode = tickPotency * remainingTicks * (newMultiplier - oldMultiplier) * expected * elapsedFraction;
        var secondTermACode = tickPotency * extensionTicks * (newMultiplier - expiryMultiplier) * expected;
        var codeRefreshGain = BardExpectedGain.RefreshSlotGain(in state, in previous, in next, nowMs, lifeEndMs, profile);

        return new DotRefreshDotLine(
            label,
            true,
            true,
            previous.ExpiresAtMs,
            previous.DotSnapshot.LockedAtMs,
            remainingSeconds,
            remainingTicks,
            extensionTicks,
            oldMultiplier,
            expiryMultiplier,
            fortyFiveMultiplier,
            firstTerm,
            secondTermA,
            secondTermB,
            firstTermCode,
            secondTermACode,
            codeRefreshGain);
    }

    // ③ 的取法：抓到域就用域里增益最大的非 DoT GCD；没抓到（强制/排班）按目录里非 DoT GCD 的最大直伤账兜底。
    private static (string Name, string Source, double Potency, double Gain) BestFiller(
        in PlannerState state,
        in DotRefreshPoint point,
        long nowMs,
        PlanPartyProfile profile)
    {
        var bestName = string.Empty;
        var bestPotency = 0d;
        var bestGain = double.NegativeInfinity;

        if (point.DomainCaptured)
        {
            for (var index = 0; index < point.Catalogs.Length; index++)
            {
                var def = BardActions.Of(point.Catalogs[index]);
                if ((def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
                    continue;

                var gain = point.Gains[index];
                if (!(gain > bestGain))
                    continue;

                bestGain = gain;
                bestName = def.Key.Value;
                bestPotency = PotencyOf(in state, in def);
            }

            if (bestName.Length > 0)
                return (bestName, "domain", bestPotency, bestGain);
        }

        foreach (var def in BardActions.Defs)
        {
            if (def.Kind != AEAssist4.CombatRoutine.Contracts.ActionKind.Gcd)
                continue;
            if ((def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
                continue;
            if (def.BasePotency <= 0f)
                continue;

            var gain = BardRewardModel.DirectRewardOf(in state, (int)def.CanonicalId, nowMs, profile);
            if (!(gain > bestGain))
                continue;

            bestGain = gain;
            bestName = def.Key.Value;
            bestPotency = PotencyOf(in state, in def);
        }

        return bestName.Length > 0
            ? (bestName, "catalog", bestPotency, bestGain)
            : ("none", "catalog", 0d, 0d);
    }

    private static double PotencyOf(in PlannerState state, in BardActionDef def) =>
        BardPotencyScalings.PotencyOf(in state, (int)def.CanonicalId, def.BasePotency)
        * BardHitScalings.HitsOf(in state, (int)def.CanonicalId);

    // 倍率的来源清单：把 `ProductAt` 与队伍系数逐件复算一遍（不是另算一份账，只为让表里读得出谁在起作用）。
    // `<status>` = 只进发动率/不进 m 的那几条，单列出来以免被误读成「三件齐＝倍率峰」。
    private static (string Text, double Product) DescribeModifiers(
        in PlannerState state, long atMs, PlanPartyProfile profile, bool potionActive)
    {
        var text = new System.Text.StringBuilder();
        var product = 1d;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed)
                continue;
            if (slot.HasKnownExpiry && atMs >= slot.ExpiresAtMs)
                continue;

            if (slot.StatusId == BardStatusIds.BattleVoice)
            {
                text.Append("V*");
                continue;
            }

            if (slot.StatusId is BardStatusIds.WanderersMinuet or BardStatusIds.ArmysPaeon)
            {
                text.Append(slot.StatusId == BardStatusIds.WanderersMinuet ? "wm*" : "ap*");
                continue;
            }

            var multiplier = BardDamageModifiers.MultiplierOf(slot.StatusId, slot.Stacks);
            if (multiplier <= 0f || Math.Abs(multiplier - 1f) < 1e-6f)
                continue;

            product *= multiplier;
            text.Append(slot.StatusId switch
            {
                BardStatusIds.RagingStrikes => "R",
                BardStatusIds.RadiantFinale => "rf" + (slot.Stacks <= 0 ? 1 : slot.Stacks),
                BardStatusIds.MagesBallad => "M",
                BardStatusIds.Potion => "pot",
                _ => "?",
            });
        }

        if (potionActive)
        {
            product *= BardDamageModifiers.PotionMultiplier;
            text.Append("pot");
        }

        var party = profile.PlayerDamageFactorAt(atMs);
        if (party > 1f)
        {
            product *= party;
            text.Append('P');
        }

        if (text.Length == 0)
            text.Append("none");

        return (text.ToString(), product);
    }
}
