namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **双焦点仲裁**（A4 完整版，2026-10-25）：把 `BardDecisionLoop` 里内联的两段判据收成一份纯函数面。
/// 两件事：
/// <list type="number">
/// <item><b>第一槽可用位图</b>（<see cref="FillSlotBitmap"/>）：`Ready`（含复唱 / 射程 / 等级 / 前提）
/// + 玩家禁用 + 死前爆发保持门 + DoT 黑名单 / 复活保护 +（次焦点才要求）射程。**唯一的构造点**——
/// 当前目标与次焦点读同一份判据，差别只是 `requireInRange`。</item>
/// <item><b>次焦点裁决</b>（<see cref="ChooseSecondary"/>）：第二次搜索的整条序列不能直接和当前目标比
/// （它丢掉了当前目标身上的 DoT），所以只取它的 **DoT 首格**，用同一个 `ObjectiveDamage` 与当前目标的
/// 首格比；另有"缺哪条 DoT 先补哪条"的一条覆盖。两条规则**按顺序写同一个结果**，后一条可以覆盖前一条
/// ——与拆分前逐位相同。</item>
/// </list>
/// 不做搜索、不写跨帧状态、不读时钟：帧事实、控制、恢复控制器与参数集都按参数传入。
/// </summary>
internal static class BardTargetArbiter
{
    /// <summary>
    /// 填第一槽的可用位图（长度 = <see cref="BardActions.Count"/>）。
    /// 判据顺序与短路与拆分前一致：`Ready` → 玩家禁用 → 死前爆发保持门 → DoT 黑名单 / 复活保护 →
    /// （可选）射程。
    /// </summary>
    /// <param name="target">这一份位图对谁算（当前目标或次焦点；DoT 黑名单 / 复活保护 / 射程都读它的）。</param>
    /// <param name="requireInRange">次焦点要额外要求射程；当前目标不要求（帧上的 `Ready` 已含）。</param>
    public static void FillSlotBitmap(
        in BardTarget target,
        BardObservation observation,
        BardControl control,
        BardRecoveryController recovery,
        long timelineNowMs,
        bool requireInRange,
        Span<bool> destination)
    {
        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            var dotAllowed = !BardCandidateGate.IsDotAction(action)
                             || (!target.IsDotBlacklisted
                                 && !recovery.BlocksDotAfterResurrection(action, target, timelineNowMs));
            destination[index] = observation.View(action).Ready
                                 && !control.IsBlocked(action)
                                 && !recovery.HeldBurstSwitch(action)
                                 && dotAllowed
                                 && (!requireInRange
                                     || BardCandidateGate.ActionInRange(action, in target, observation));
        }
    }

    /// <summary>
    /// 当前目标是否**紧迫**（这时不采纳次焦点）：是有效焦点、没被 DoT 黑名单挡住、且较短那条 DoT
    /// 已进入 8 秒窗口。字面量 `8_000` 与 `IronJawsDue` 的旧窗口同源，是"这一拍可能就要补"的阈值。
    /// </summary>
    public static bool IsCurrentTargetUrgent(in BardState state) =>
        state.CurrentTarget.IsValid
        && state.CurrentTarget.IsFocus
        && !state.CurrentTarget.IsDotBlacklisted
        && state.CurrentTarget.MinDotRemainingMs <= 8_000;

    /// <summary>
    /// 次焦点缺哪条 DoT（两条都在返回 `null`）。缺的那条由它自己的施加技能补，不让"序列分略高"挤掉。
    /// </summary>
    public static BardAction? MissingDotAction(in BardTarget target) =>
        !target.HasCaustic ? BardAction.CausticBite
        : !target.HasStorm ? BardAction.Stormbite
        : null;

    /// <summary>
    /// 用两次搜索的结果裁决这一帧该采纳哪条：返回要替换成的决策，`null` = 保持当前目标的决策。
    /// 两条规则按顺序写在同一个结果上（后一条覆盖前一条），与拆分前逐位相同：
    /// ① 次焦点的 **DoT 首格**分高于当前目标首格 → 采纳次焦点（整条序列仍是它自己的）；
    /// ② 次焦点缺的那条 DoT 分高于当前目标首格 → 强制改成那条施加技能。
    /// 两个比较都带 `1e-6` 的容差（浮点相等不换）。
    /// </summary>
    /// <param name="projected">把当前目标换成次焦点之后的投影状态（第二次搜索的基准，判分用）。</param>
    /// <param name="tuning">当次参数集（θ 影响团辅动作的分；与 `ModelScore` 同一把尺）。</param>
    public static BardSequenceDecision? ChooseSecondary(
        in BardState state,
        in BardTarget secondaryTarget,
        in BardState projected,
        in BardSequenceDecision currentDecision,
        in BardSequenceDecision secondaryDecision,
        in BardTuning tuning)
    {
        var currentScore = currentDecision.Gcd is { } currentGcd
            ? BardDamageModel.ObjectiveDamage(in state, currentGcd, in tuning)
            : float.NegativeInfinity;

        BardSequenceDecision? adopted = null;
        if (secondaryDecision.Gcd is { } secondaryGcd
            && BardCandidateGate.IsDotAction(secondaryGcd)
            && BardDamageModel.ObjectiveDamage(in projected, secondaryGcd, in tuning) > currentScore + 1e-6)
        {
            adopted = secondaryDecision with { Target = secondaryTarget };
        }

        if (MissingDotAction(in secondaryTarget) is { } missing
            && secondaryTarget.EstimatedDotTicks >= BardCandidateGate.RequiredDotTicks(missing))
        {
            var missingScore = BardDamageModel.ObjectiveDamage(in projected, missing, in tuning);
            if (missingScore > currentScore + 1e-6)
            {
                adopted = secondaryDecision with
                {
                    Gcd = missing,
                    Score = missingScore,
                    Target = secondaryTarget,
                };
            }
        }

        return adopted;
    }
}
