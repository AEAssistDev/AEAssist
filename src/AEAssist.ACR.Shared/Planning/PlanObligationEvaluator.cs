namespace AEAssist.ACR.Shared.Planning;

using System.Globalization;

/// <summary>
/// 义务求值：四种义务各自的"做完了没有"，以及在什么时刻算做完。
///
/// <para>
/// <b>为什么必须分开求值，不能压成一条"已完成"布尔</b>：三者的判据本来就不同，
/// 而每一次合并都会产生一个真实的错误结论：
/// </para>
/// <list type="bullet">
/// <item><description><b><see cref="PlanConstraintKind.ActionObligation"/></b>：判
/// <b>生效时刻</b>落在窗口内。用提交时刻去判，会让"提交在窗内、生效在窗外"算成完成
/// ——而那一发在真机上根本不算数。</description></item>
/// <item><description><b><see cref="PlanConstraintKind.EffectObligation"/></b>：判整段窗口内效果
/// <b>始终有效</b>，用<b>覆盖</b>语义（<see cref="PlanConstraint.Covers"/>），不是点查询。
/// 点查询会让"窗口中间掉了 2 秒"判成满足，而减伤覆盖漏 2 秒就是要命的那件事。</description></item>
/// <item><description><b><see cref="PlanConstraintKind.TriggerRequirement"/></b>：判条件在窗口内
/// 成立时触发，且<b>不重复触发</b>。少了"已触发"这一位，同一个窗口每帧都会重新触发。</description></item>
/// </list>
/// <para>
/// <b>本类型只做求值，不改状态。</b> 要写回状态请用 <see cref="PlannerState"/> 上的方法
/// （<see cref="PlannerState.TryAddObligation"/> / <see cref="PlannerState.MarkMissedObligations"/>）：
/// 求值是纯函数，写状态有版本递增与容量语义，两件事分开才不会出现"求值时顺手改了状态"。
/// </para>
/// </summary>
public static class PlanObligationEvaluator
{
    /// <summary>
    /// 用一个动作的**生效时刻**推进 <see cref="PlanConstraintKind.ActionObligation"/>：
    /// 生效时刻落在窗口内才算完成。
    ///
    /// <para>
    /// <b>判的是 <paramref name="effectiveAtMs"/>，不是提交时刻。</b> 这是本方法存在的全部理由：
    /// 读条动作提交在窗内、生效在窗外时，义务**没有**完成，而"提交了"这条事实会让人以为算。
    /// </para>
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
    /// 推进 <see cref="PlanConstraintKind.TargetObligation"/>：**一发效果落在了某个敌人身上**。
    ///
    /// <para>
    /// <b>判据是"瞄准的是敌人"，不是"动作有没有目标"。</b> 每一个技能都有目标，所以后者
    /// 恒为真、什么也筛不出来。目标的形式有几种（自己 / 单个敌人 / 自己或队友 / 周围一群 /
    /// 一个地面位置），而本格只认**单个敌人**那一种。
    /// </para>
    /// <para>
    /// <paramref name="aimedAt"/> 用 <see cref="PlanTargetId"/> 而不是"有没有目标"的布尔：
    /// <see cref="PlanTargetId.None"/> 在这里读作"**没有敌人身份**"，
    /// 而不是"这一发没有目标"。以自身为目标的技能**是有目标的**（目标就是自己），
    /// 只是它没有敌人身份——那正是本格要排除的情形。
    /// </para>
    /// <para>
    /// <b>目标 ≠ 效果范围。</b> 以自身为目标的技能可以给全队上 buff；以敌人为目标的技能
    /// 可能打单体也可能打周围全部。本格只判**目标**（瞄的是谁），
    /// 效果覆盖了谁由 <see cref="PlanConstraintKind.EffectObligation"/> 负责。
    /// </para>
    /// <para>
    /// 落点必须在窗口内（<see cref="PlanObligationSlot.IsOpenAt"/>）：一发打在窗口之前或之后的
    /// 效果不能计数，否则"窗口内落够 N 次"这句话就退化成"整场落够 N 次"。
    /// </para>
    /// </summary>
    /// <returns>本次推进有没有记上一次进展。</returns>
    public static bool AdvanceTargetObligation(
        ref PlannerState state,
        PlanTargetId aimedAt,
        long effectiveAtMs,
        PlanFactStamp stamp)
    {
        // **没有敌人身份就没有"落在敌人身上"。** 自我 buff / 队友 buff / 地面动作 / 等待
        // 都走这条分支——它们**有目标**，但目标不是敌人。
        if (aimedAt.IsNone)
            return false;

        var progressed = false;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.Kind != PlanConstraintKind.TargetObligation)
                continue;
            // **这一层是第二道守卫，不是唯一那道。**
            //
            // `RecordProgress` 自己也会拒绝已满足/已错过的槽位（见 `PlanObligationSlot`）。
            // 于是**单独**删掉这一行没有可观测后果——第七次评审把它记成"变异存活"，
            // 我复核后确认原因是这层冗余，不是测试缺口：`State` 被下面那层挡住了。
            //
            // 保留它而不是删掉：证据完整性不该依赖"下层碰巧也挡住了"。
            // 两层都删是有后果的（同一轮实测：两条测试变红），所以这个属性**有**覆盖。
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
    /// 用"某个效果此刻是否有效、以及它的绝对到期时刻"推进
    /// <see cref="PlanConstraintKind.EffectObligation"/>：只有**整段窗口**都被覆盖才算完成。
    ///
    /// <para>
    /// 判据是覆盖而不是点查询：调用方必须给出效果**已经连续有效到哪一刻**
    /// （<paramref name="effectiveSinceMs"/>）与**还会有效到哪一刻**
    /// （<paramref name="effectiveUntilMs"/>）。两者合起来把窗口整段包住才算满足。
    /// </para>
    /// <para>
    /// 只用"此刻有效"去判会漏掉中间断档——而断档正是减伤覆盖类义务唯一关心的事。
    /// </para>
    /// </summary>
    /// <returns>本次推进有没有把某条义务从未完成变成完成。</returns>
    public static bool AdvanceEffectObligation(
        ref PlannerState state,
        int effectId,
        long effectiveSinceMs,
        long effectiveUntilMs,
        PlanFactStamp stamp)
    {
        var satisfied = false;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.Kind != PlanConstraintKind.EffectObligation || slot.Subject != effectId)
                continue;
            if (slot.IsSatisfied)
                continue;

            // 覆盖判据：效果从窗口起点之前就有效，且一直有效到窗口终点之后。
            // `effectiveUntilMs` 未知（效果没有已知到期时刻）按"覆盖到无穷"处理——
            // 那是"永久 buff"的真实语义，不是猜测。
            var coveredFromStart = effectiveSinceMs <= slot.StartMs;
            // **到期未知 = 判不了，不是"覆盖到无穷"。**
            //
            // 这里踩过一次：第一版把 `PlannerClock.UnknownMs` 读作"永久 buff，覆盖到无穷",
            // 于是只要调用方给不出到期时刻，义务就自动满足。那是本仓反复禁止的"把未知当乐观默认值"——
            // 而它在同一个状态模型里根本没有指称对象：
            //   * `PlanStatusSlot.IsActiveAt` 对同一个哨兵读作"**不**认为有效"；
            //   * `PlanStatusSlot.RefreshUntil(UnknownMs)` 直接抛（"到期必须是已知时刻"）。
            // 也就是说状态里根本没有"永久 buff"这种表示法，那句"真实语义"是我编的。
            //
            // 正确方向与 `PlanConstraint.AppliesAt` 一致：未知时按**保守**处理（判不了 ⇒ 不算满足）。
            // 真要表达"永久"，调用方应当给一个远在视界之外的**已知**时刻，而不是借哨兵。
            if (!PlannerClock.IsKnown(effectiveUntilMs))
                continue;

            var coveredToEnd = effectiveUntilMs >= slot.EndMs;
            if (!coveredFromStart || !coveredToEnd)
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
    /// 推进 <see cref="PlanConstraintKind.TriggerRequirement"/>：条件在窗口内成立时触发，
    /// **同一窗口只触发一次**。
    ///
    /// <para>
    /// "只触发一次"靠的是状态里的 <see cref="PlanObligationState.Triggered"/>：条件成立那一刻
    /// 进这一档，此后同一窗口里条件再成立也不动。少了它，每帧都会重新触发——
    /// 而"每帧触发一次"与"触发一次"在读数上只差一个计数，看不出是错的。
    /// </para>
    /// <para>
    /// <b>触发 ≠ 满足。</b> 触发说的是"该做这件事了"，满足说的是"做完了"。
    /// 把两者压成一档会让"条件成立但效果还没落实"被算成完成。
    /// </para>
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

    /// <summary>
    /// 把已经错过的义务标成 <see cref="PlanObligationState.Missed"/>，并把它们渲染成不可行证据。
    ///
    /// <para>
    /// 证据必须**点名**：每条证据带主体与窗口，于是"为什么这个方案不可行"能追到具体哪一条义务。
    /// 匿名证据会被 <see cref="PlanResult.Validate"/> 拒收，所以这里不提供只报条数的重载。
    /// </para>
    /// </summary>
    public static int CollectMissedEvidence(
        in PlannerState state,
        Span<PlanInfeasibilityEvidence> destination,
        out bool truncated)
    {
        truncated = false;
        var written = 0;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.State != PlanObligationState.Missed)
                continue;

            if (written >= destination.Length)
            {
                // 写不下不是"没有更多"：截断必须与"恰好这么多"不同形。
                truncated = true;
                return written;
            }

            destination[written++] = PlanInfeasibilityEvidence.Single(
                PlanInfeasibilityKind.ObligationUnreachable,
                slot.EndMs,
                PlanEvidenceParty.FromSubject(slot.Subject, LabelOf(state, index)),
                LabelOf(state, index));
        }

        return written;
    }

    // 义务的可读标签：种类 + 主体 + 窗口。它进证据的文本，所以必须自己说清楚是哪一条。
    //
    // 累计型（`TargetObligation`）的"主体"是次数而不是 id，所以这里要多带**做到几次**——
    // 只说"要 2 次"而不说"做到了 0 次"，读者无法判断是差一点还是完全没动。
    private static string LabelOf(in PlannerState state, int index)
    {
        var slot = state.Obligations[index];
        var progress = slot.IsCounting
            ? string.Create(CultureInfo.InvariantCulture, $" progress={slot.Progress}/{slot.RequiredCount}")
            : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{slot.Kind}#{slot.Subject}@{slot.StartMs}-{slot.EndMs}{progress}");
    }
}

/// <summary>
/// 触发条件：<see cref="PlanConstraintKind.TriggerRequirement"/> 的"条件成立了吗"。
///
/// <para>
/// 做成一个纯值 + 一个委托，而不是把判定写死在求值器里：触发条件的内容是**职业与场景知识**
/// （"HP 低于 30%"/"这个 buff 掉了"），规划器的状态里装不下任意谓词，
/// 而求值器又不该认识任何具体职业。
/// </para>
/// </summary>
public readonly record struct PlanTriggerCondition(Func<long, bool>? Predicate)
{
    /// <summary>条件在给定时刻是否成立；没有谓词时**一律算不成立**（宁可少触发，不可凭空触发）。</summary>
    public bool IsMetAt(long atMs) => Predicate is { } predicate && predicate(atMs);

    /// <summary>一个永远成立的条件（测试与"无条件触发"用）。</summary>
    public static PlanTriggerCondition Always { get; } = new(static _ => true);

    /// <summary>一个永不成立的条件。</summary>
    public static PlanTriggerCondition Never { get; } = new(null);
}
