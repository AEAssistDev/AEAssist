namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 义务求值：四种义务各自的"做完了没有"，以及在什么时刻算做完。
///
/// <para>
/// 必须分开求值，不能压成一条"已完成"布尔，因为判据本来就不同，每次合并都会产生一个真实的错误结论：
/// 动作义务判生效时刻落在窗口内（用提交时刻判会让"提交在窗内、生效在窗外"算完成，而那一发在真机上不算数）；
/// 效果义务判整段窗口内始终有效（用覆盖语义，点查询会让"中间掉了 2 秒"判成满足，而减伤漏 2 秒就是要命的事）；
/// 触发要求判条件在窗口内成立且不重复触发（少了"已触发"这一位，同一窗口每帧都会重新触发）。
/// </para>
/// <para>
/// 本类型只做求值，不改状态：要写回状态请用 <see cref="PlannerState"/> 上的方法
/// （<see cref="PlannerState.TryAddObligation"/> / <see cref="PlannerState.MarkMissedObligations"/>），
/// 求值是纯函数，写状态有版本递增与容量语义，两件事分开才不会出现"求值时顺手改了状态"。
/// </para>
/// </summary>
public static class PlanObligationEvaluator
{
    /// <summary>
    /// 用一个动作的生效时刻推进 <see cref="PlanConstraintKind.ActionObligation"/>：生效时刻落在窗口内才算完成。
    /// 判的是 <paramref name="effectiveAtMs"/> 而不是提交时刻：读条动作提交在窗内、生效在窗外时，义务没有完成。
    /// </summary>
    /// <returns>本次推进有没有把某条义务从未完成变成完成。</returns>
    public static bool AdvanceActionObligation(
        ref PlannerState state,
        int actionId,
        long effectiveAtMs,
        PlanFactStamp stamp)
    {
        var satisfied = false;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.Kind != PlanConstraintKind.ActionObligation || slot.Subject != actionId)
                continue;
            if (slot.IsSatisfied || !slot.IsOpenAt(effectiveAtMs))
                continue;

            slot.Satisfy(stamp);
            state.Obligations[index] = slot;
            satisfied = true;
        }

        if (satisfied)
            state.MarkObligationsChanged();
        return satisfied;
    }

    /// <summary>
    /// 推进 <see cref="PlanConstraintKind.TargetObligation"/>：一发效果落在了某个敌人身上。
    /// 判据是"瞄准的是敌人"，不是"动作有没有目标"——每个技能都有目标，后者恒为真什么也筛不出来。
    /// <see cref="PlanTargetId.None"/> 在这里读作"没有敌人身份"，而不是"这一发没有目标"：
    /// 以自身为目标的技能是有目标的，只是没有敌人身份，那正是本格要排除的情形。
    /// 目标不等于效果范围：瞄的是谁由本格判，效果覆盖了谁由效果义务负责。
    /// 落点必须在窗口内，否则"窗口内落够 N 次"会退化成"整场落够 N 次"。
    /// </summary>
    /// <returns>本次推进有没有记上一次进展。</returns>
    public static bool AdvanceTargetObligation(
        ref PlannerState state,
        PlanTargetId aimedAt,
        long effectiveAtMs,
        PlanFactStamp stamp)
    {
        // 没有敌人身份就没有"落在敌人身上"：自我 buff / 队友 buff / 地面动作 / 等待都走这条分支。
        if (aimedAt.IsNone)
            return false;

        var progressed = false;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.Kind != PlanConstraintKind.TargetObligation)
                continue;
            // 这一层是第二道守卫，不是唯一那道：`RecordProgress` 自己也会拒绝已满足/已错过的槽位。
            // 保留它是因为证据完整性不该依赖"下层碰巧也挡住了"。
            if (slot.State is PlanObligationState.Satisfied or PlanObligationState.Missed)
                continue;
            if (!slot.IsOpenAt(effectiveAtMs))
                continue;

            if (!slot.RecordProgress(stamp))
                continue;
            state.Obligations[index] = slot;
            progressed = true;
        }

        if (progressed)
            state.MarkObligationsChanged();
        return progressed;
    }

    /// <summary>
    /// 推进 <see cref="PlanConstraintKind.TriggerRequirement"/>：条件在窗口内成立时触发，同一窗口只触发一次。
    /// "只触发一次"靠状态里的 <see cref="PlanObligationState.Triggered"/>：条件成立那刻进这一档，此后不再动；
    /// 少了它每帧都会重新触发，而"每帧触发一次"与"触发一次"在读数上只差一个计数，看不出是错的。
    /// 触发不等于满足：触发说的是"该做这件事了"，满足说的是"做完了"。
    /// </summary>
    /// <returns>本次推进有没有新触发某条义务。</returns>
    public static bool AdvanceTriggerRequirement(
        ref PlannerState state,
        int triggerSubject,
        long atMs,
        PlanFactStamp stamp,
        PlanTriggerCondition condition)
    {
        var triggered = false;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.Kind != PlanConstraintKind.TriggerRequirement || slot.Subject != triggerSubject)
                continue;
            if (slot.State is PlanObligationState.Triggered or PlanObligationState.Satisfied)
                continue;
            if (!slot.IsOpenAt(atMs) || !condition.IsMetAt(atMs))
                continue;

            slot.MarkTriggered(stamp);
            state.Obligations[index] = slot;
            triggered = true;
        }

        if (triggered)
            state.MarkObligationsChanged();
        return triggered;
    }
}

/// <summary>
/// 触发条件：<see cref="PlanConstraintKind.TriggerRequirement"/> 的"条件成立了吗"。
/// 做成一个纯值 + 一个委托，而不是把判定写死在求值器里：触发条件的内容是职业与场景知识
/// （"HP 低于 30%"/"这个 buff 掉了"），规划器的状态里装不下任意谓词，而求值器又不该认识任何具体职业。
/// </summary>
public readonly record struct PlanTriggerCondition(Func<long, bool>? Predicate)
{
    /// <summary>条件在给定时刻是否成立；没有谓词时一律算不成立（宁可少触发，不可凭空触发）。</summary>
    public bool IsMetAt(long atMs) => Predicate is { } predicate && predicate(atMs);

    /// <summary>一个永远成立的条件（测试与"无条件触发"用）。</summary>
    public static PlanTriggerCondition Always { get; } = new(static _ => true);

    /// <summary>一个永不成立的条件。</summary>
    public static PlanTriggerCondition Never { get; } = new(null);
}
