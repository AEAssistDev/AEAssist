using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// "这一发要不要等下一个增伤窗"：只等**窗前的最后一小段**，不整场蓄着。
///
/// <para>
/// 为什么需要它：L1 的估值是单步的——它只知道"现在打这一发值多少"，不知道"十秒后打同一发
/// 会多出猛者 / 战斗之声 / 光明神的三重增伤"。于是攒满灵魂之声的绝峰箭、60 秒复唱的碎心箭
/// 总落在窗外（KPI `burst-window-actions` 14/23/22 vs 参考 1.6/2.15/5.05，
/// `own-buff-align-share` 0.59/0.54/0.58 vs 0.77/0.74/0.73）。
/// </para>
/// <para>
/// 时钟取**队友支援窗的固定相位**（每 120 秒的 [5s, 25s)，与 `BardState.PartyBuffActive` 同源），
/// 不取"下一个爆发键的复唱"：复唱读数在没打过之前是 unknown、打完之后又会被我们自己的
/// 提前/推迟污染，而支援窗相位是时间轴给的确定值。我们自己的三个增伤键本来就在这个窗口里开。
/// </para>
/// <para>
/// 为什么只等一小段（<see cref="HorizonMs"/>）：等得越久越可能白丢一发。碎心箭 60 秒复唱、
/// 绝峰箭攒满 100 点灵魂之声就封顶，等 15 秒的代价上限是"这一发晚三到六个 GCD"，
/// 而提前一整个复唱周期去等会直接少打一发——那是负收益。
/// </para>
/// <para>
/// 它不是价值判断，也不改候选域的合法性（`IsLegal` 仍然只答协议与安全）：只是把一发的时机
/// 往后挪 ≤15 秒。真正的决策（该不该攒资源、要不要开爆发）仍归 L2 的位与
/// <see cref="BardExpectedGain"/>。
/// </para>
/// </summary>
public static class BardWindowHold
{
    /// <summary>愿意为增伤窗等的上限（毫秒）。超过它就不等，直接用。</summary>
    public const long HorizonMs = 15_000;

    /// <summary>消耗灵魂之声的载荷（绝峰 / 爆裂）愿意等窗的上限：比普通载荷宽，但不到一整个复唱周期。</summary>
    public const long SoulVoiceHorizonMs = 45_000;

    /// <summary>攒充能的载荷愿意等窗的上限：充能没满时复唱照走，等久一点不亏。</summary>
    public const long ChargeHorizonMs = 20_000;

    /// <summary>
    public static bool ShouldHold(in PlannerState state, in BardActionSpec spec)
    {
        if (!IsBurstLoaded(spec.ActionId))
            return false;

        var (active, _, toNext) = DirectiveFeatures.PartyWindow(state.NowMs);

        // **返场余音从光明神落地那一刻起等齐另外两条**：3863 由光明神给，落地之后返场余音
        // 立刻合法，而猛者 / 战斗之声常在同一格的两个织入槽里晚 1 秒才上（实测 m2s：
        // finale 511.9 → encore 512.8 → raging 513.5 → battle-voice 514.1，KPI 窗从 514.2 才算开）。
        // 于是它每次都比窗早一点打出去，`burst-window-actions` 的 encore 一项整场欠账。
        // 3863 持续 30 秒，等这一小段不花资源；三条都挂上之后立刻放行。
        if (IsEncore(spec.ActionId)
            && SelfRemainingMs(in state, BardStatusIds.RadiantFinale) > 0
            && !OwnBurstBuffsUp(in state))
            return true;

        if (active)
        {
            // 只压"晚交会漏出窗外"的载荷：灵魂之声这一对，以及返场余音。
            // 返场余音落窗的位置由光明神决定——实测它常比 KPI 窗早 0.4–1.1 秒打出去
            //（m1s 245.9 / 366.8 / 487.4 秒，而窗从 247 / 367.7 / 487.8 秒才算开），
            // 所以窗开了也要等三条增伤都真的挂上再交；3863 还在，等这一段不花资源。
            // 其余载荷晚交会顶掉窗内的重 GCD（实测 `buff-covered-gcds` 37 → 36）。
            if (IsSoulVoiceLoaded(spec.ActionId) || IsEncore(spec.ActionId))
                return !OwnBurstBuffsUp(in state);

            return false;
        }

        // 攒充能的载荷（碎心 / 死亡箭雨）在窗前只攒不交：复唱是充能制，没满层时"攒"的同时复唱照走，
        // 不浪费；等窗一开三部曲一起进窗。窗外打出去只是提前把充能花掉，窗里就只剩一发。
        // 上限 `ChargeHorizonMs` 与普通载荷的 15 秒不同：充能仍在流转，等得久一点不亏。
        if (IsChargeBanked(in state, spec) && toNext > 0 && toNext <= ChargeHorizonMs)
            return true;

        // **满层的充能载荷不压**：复唱是充能制，满层之后复唱已经停，再压着等窗只是白丢一发——
        // 窗外交出去至少还能让它重新转起来，窗里照样可能再攒出一发。
        // 读不到复唱槽时不算满层（缺失不当成"还有充能"，也不当成"已经停了"），照旧按普通载荷等。
        if (IsChargeBased(spec.ActionId) && IsChargeFull(in state, spec))
            return false;

        // 资源型载荷（绝峰 / 爆裂）多一条：灵魂之声没封顶就等窗，但只在窗前的半分钟内等。
        // 灵魂之声攒到 100 就没有去处，所以"等"的代价上限只是这几发晚一会儿；而打在窗外等于白丢三重增伤
        // （窗口每 120 秒一次）。整段等会把"窗里灵魂之声还不够 80"的那几发直接等没（实测
        // `buff-covered-gcds` 28 vs 29.45），所以留 `SoulVoiceHorizonMs` 这段上限。
        // 这一条与 §8.2 删掉的"绝峰只在窗里"不同：那条没有溢出出口，攒满之后仍然压着不打。
        if (IsSoulVoiceLoaded(spec.ActionId)
            && toNext > 0 && toNext <= SoulVoiceHorizonMs
            && BardMechanics.GaugeOf(in state, PlanGaugeField.SoulVoice) < BardMechanics.MaxSoulVoice)
            return true;

        return toNext > 0 && toNext <= HorizonMs;
    }

    // 窗前的"载荷"：只有这几发值得等窗；填充与 DoT 维持不等（等它们等于白丢跳数与直伤）。
    // 返场余音（Radiant Encore）也在这里：它是单发最重的 GCD（640/700），而 3863 由光明神给、
    // 持续 30 秒，实际打出去的点常常比增伤窗早一到两个 GCD —— 实测它因此在 KPI 窗的边界外，
    // 每场少算 2–3 发。等窗不花资源（3863 还在），只是把同一发挪进窗。
    // 光明神与纷乱箭同列：它们的复唱（110 / 120 秒）比爆发窗周期（120 秒）短或等长，
    // 到点就交必然一路往前漂（实测光明神会早到窗开前 12 秒，3863 随之在窗外被返场余音花掉）。
    private static bool IsBurstLoaded(int actionId) =>
        actionId == (int)BardActions.Of(BardAction.ApexArrow).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.BlastArrow).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.Sidewinder).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.HeartbreakShot).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.RainOfDeath).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.RadiantEncore).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.RadiantFinale).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.Barrage).CanonicalId;

    /// <summary>返场余音：单发最重的 GCD，3863 由光明神给、持续 30 秒，等"三条增伤都挂上"不花资源。</summary>
    private static bool IsEncore(int actionId) => actionId == (int)BardActions.Of(BardAction.RadiantEncore).CanonicalId;

    /// <summary>三条自身增伤（猛者 / 战斗之声 / 光明神）此刻是否都还挂着——"窗真的开了"的实测判据。</summary>
    private static bool OwnBurstBuffsUp(in PlannerState state) =>
        SelfRemainingMs(in state, BardStatusIds.RagingStrikes) > 0
        && SelfRemainingMs(in state, BardStatusIds.BattleVoice) > 0
        && SelfRemainingMs(in state, BardStatusIds.RadiantFinale) > 0;

    private static long SelfRemainingMs(in PlannerState state, uint statusId)
    {
        var index = BardMechanics.IndexOfSelfStatus(in state, statusId);
        if (index < 0)
            return 0;

        var slot = state.SelfStatuses[index];
        return slot.HasKnownExpiry ? slot.RemainingAtMs(state.NowMs) : 0;
    }

    // 消耗灵魂之声的载荷：攒得越满打出去越值，所以它们比其它载荷更能等（上限见 `BardWindowHold` 注释）。
    private static bool IsSoulVoiceLoaded(int actionId) =>
        actionId == (int)BardActions.Of(BardAction.ApexArrow).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.BlastArrow).CanonicalId;

    private static bool IsChargeBased(int actionId) =>
        actionId == (int)BardActions.Of(BardAction.HeartbreakShot).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.RainOfDeath).CanonicalId;

    // 充能已满（复唱停了）。读不到复唱槽返回 false——缺失既不当成"还有充能"，也不当成"已经停了"。
    private static bool IsChargeFull(in PlannerState state, in BardActionSpec spec)
    {
        var index = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(in spec));
        if (index < 0)
            return false;

        var slot = state.RecastGroups[index];
        return slot.Charges >= slot.MaxCharges;
    }

    private static bool IsChargeBanked(in PlannerState state, in BardActionSpec spec)
    {
        if (!IsChargeBased(spec.ActionId))
            return false;

        // 读不到复唱槽 ⇒ 放行（与其余各门同一条：缺失不能被当成"还有充能"）。
        var index = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(in spec));
        if (index < 0)
            return false;

        var slot = state.RecastGroups[index];
        return slot.Charges < slot.MaxCharges;
    }
}
