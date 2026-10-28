namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个**联合支持方案**：一组按执行顺序排列的 (动作, 执行时刻) + 它们共同覆盖了哪些义务。
///
/// <para>
/// 它存在的理由是一个具体的错误读法："每个义务各留一个资源"。
/// 计划 §8.4 要求的是"**至少一套支持方案仍可达**"，而那句话问的是
/// "**存在**一个动作集合同时满足全部未完成义务"——不是"每个义务各自都有某个动作能单独满足它"。
/// </para>
/// <para>
/// <b>每个动作带一个执行时刻，不是只带动作身份。</b> 这是 WP3 评审抓到的 blocker 的落点：
/// 只按动作 id 匹配会让两条**窗口不相交**的同类义务被同一个动作"覆盖"，
/// 而一发动作只落在一个时刻上，不可能同时在 <c>[0, 1000)</c> 与 <c>[20000, 21000)</c>。
/// 那是**假 Reachable**——比假 Unreachable 更难发现，因为它是好消息。
/// </para>
/// <para>
/// 所以方案的语义是"**在哪些时刻打哪些动作**"，不是"需要哪几个动作 id"。
/// 两种读法给出的答案不同，而只有前者能回答"够不够用"。
/// </para>
/// </summary>
public readonly record struct PlanSupportPlan
{
    /// <summary>方案里的动作，按执行时刻升序。</summary>
    public PlanAction[] Actions { get; init; }

    /// <summary>与 <see cref="Actions"/> 同下标：每个动作打算在哪个时刻执行。</summary>
    public long[] ActionTimesMs { get; init; }

    /// <summary>
    /// 本方案覆盖的义务下标（指向 <see cref="PlannerState.Obligations"/> 的槽位）。
    /// </summary>
    public int[] CoveredObligations { get; init; }

    /// <summary>一个空方案（不覆盖任何义务）。</summary>
    public static PlanSupportPlan Empty { get; } = new()
    {
        Actions = [],
        ActionTimesMs = [],
        CoveredObligations = []
    };
}

/// <summary>
/// 联合支持方案的可达性检查：**存在**一个动作集合同时覆盖全部未完成义务吗？
///
/// <para>
/// <b>域必须与内核逐条相同。</b> 契约要求 oracle 与求解器同域；一份"另开一个域"的检查
/// 会在两个地方各答一次"这个动作能不能用"，两处答案不同时检查会报"不可达"而搜索找得到解。
/// 所以本类型的候选来源只有一个：<see cref="IPlanningKernel.CandidateActions"/>。
/// </para>
/// <para>
/// <b>"我没算完"与"不存在"必须不同形。</b> 所以返回的是 <see cref="PlanSupportVerdict"/>
/// 而不是一个布尔。
/// </para>
/// </summary>
public static class PlanSupportReachability
{
    /// <summary>
    /// 在 <paramref name="kernel"/> 的候选域上找一套联合支持方案。
    ///
    /// <para>
    /// 算法：从"还欠哪些义务"出发，每轮选一个**能覆盖最多未覆盖义务**的动作，
    /// 并把它的执行时刻钉在"第一条未覆盖义务的窗口起点"上——于是一次动作只能覆盖
    /// **共同包含那个时刻**的那些义务。这正是"一发动作只有一个落点"的算术表达。
    /// </para>
    /// <para>
    /// 贪心找到的方案一定是真的（方案在手）；找不到时**不报"不存在"**——
    /// 那是契约禁止的"搜索没有找到方案，因此要求无解"。
    /// </para>
    /// </summary>
    /// <param name="kernel">提供候选域的内核。</param>
    /// <param name="state">当前状态。</param>
    /// <param name="maxActions">方案最多几个动作（撞到即 <see cref="PlanSupportVerdict.Indeterminate"/>）。</param>
    /// <param name="maxExpansions">最多检查多少次候选（撞到即 <see cref="PlanSupportVerdict.Indeterminate"/>）。</param>
    /// <param name="plan">找到的方案；未找到时是 <see cref="PlanSupportPlan.Empty"/>。</param>
    public static PlanSupportVerdict Find(
        IPlanningKernel kernel,
        in PlannerState state,
        int maxActions,
        int maxExpansions,
        out PlanSupportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        plan = PlanSupportPlan.Empty;

        if (maxActions <= 0 || maxExpansions <= 0)
            return PlanSupportVerdict.NotChecked;

        // ① 未完成、且窗口还在的义务。
        Span<int> outstanding = stackalloc int[PlanCapacity.Obligations];
        var outstandingCount = 0;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.IsSatisfied || slot.IsMissedAt(state.NowMs))
                continue;
            outstanding[outstandingCount++] = index;
        }

        // 没有未完成义务 ⇒ 空方案就够。这是 `Reachable`（确实没有要做的），不是"没算"。
        if (outstandingCount == 0)
            return PlanSupportVerdict.Reachable;

        // ② 域的唯一来源。
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var domainCount = kernel.CandidateActions(state, domain, out var domainTruncated);
        if (domainTruncated)
        {
            // 域被截断 ⇒ 我没看到全部候选 ⇒ 结论不可用（不是"没有"）。
            return PlanSupportVerdict.Indeterminate;
        }

        // 效果义务的判据由内核回答（它持有动作事实表）。
        // 每次调用转一次委托会分配，所以缓存一份。
        Func<PlanAction, int, bool> appliesStatus = (action, statusId) =>
            kernel.AppliesStatus(action, statusId);

        var actions = new List<PlanAction>();
        var times = new List<long>();
        var covered = new List<int>();
        Span<bool> isCovered = stackalloc bool[PlanCapacity.Obligations];
        var remaining = outstandingCount;
        var expansions = 0;

        while (remaining > 0)
        {
            if (actions.Count >= maxActions)
                return PlanSupportVerdict.Indeterminate;

            // 落点：第一条还没覆盖的义务的窗口起点。一次动作只有一个落点。
            var anchorSlot = -1;
            for (var slot = 0; slot < outstandingCount; slot++)
            {
                if (isCovered[slot])
                    continue;
                anchorSlot = slot;
                break;
            }

            if (anchorSlot < 0)
                break;

            var anchorTime = state.Obligations[outstanding[anchorSlot]].StartMs;

            var bestAction = -1;
            var bestCoverage = 0;

            for (var candidate = 0; candidate < domainCount; candidate++)
            {
                if (++expansions > maxExpansions)
                    return PlanSupportVerdict.Indeterminate;

                var action = domain[candidate];
                var coverage = 0;
                var indeterminate = false;
                for (var slot = 0; slot < outstandingCount; slot++)
                {
                    if (isCovered[slot])
                        continue;
                    var verdict = Covers(state.Obligations[outstanding[slot]], action, anchorTime, appliesStatus);
                    if (verdict == CoverResult.Covered)
                        coverage++;
                    else if (verdict == CoverResult.Indeterminate)
                        indeterminate = true;
                }

                // 判不了 ⇒ 整项检查的结论不可用。**不能**安静地算成"没覆盖"：
                // 那会让"没有联合方案"建立在一个我没能力判的义务之上。
                if (indeterminate)
                    return PlanSupportVerdict.Indeterminate;

                if (coverage <= bestCoverage)
                    continue;

                bestCoverage = coverage;
                bestAction = candidate;
            }

            if (bestAction < 0 || bestCoverage == 0)
            {
                // 域里没有动作能在这个落点上再覆盖任何义务。
                // **不是"不可行"**：贪心可能早先走窄了，或者该换一个落点。
                return PlanSupportVerdict.GreedyFailed;
            }

            var chosen = domain[bestAction];
            actions.Add(chosen);
            times.Add(anchorTime);
            for (var slot = 0; slot < outstandingCount; slot++)
            {
                if (isCovered[slot])
                    continue;
                if (Covers(state.Obligations[outstanding[slot]], chosen, anchorTime, appliesStatus) != CoverResult.Covered)
                    continue;
                isCovered[slot] = true;
                covered.Add(outstanding[slot]);
                remaining--;
            }
        }

        plan = new PlanSupportPlan
        {
            Actions = [.. actions],
            ActionTimesMs = [.. times],
            CoveredObligations = [.. covered]
        };
        return PlanSupportVerdict.Reachable;
    }

    // `Covers` 的三态。**"确定不覆盖"与"判不了"必须分开**：
    // 压成一个 false 会让"我没能力判"静默地报成"不存在支持方案"。
    private enum CoverResult : byte
    {
        NotCovered = 0,
        Covered = 1,
        Indeterminate = 2
    }

    /// <summary>
    /// 在 <paramref name="atMs"/> 这一刻执行 <paramref name="action"/>，是否满足这条义务。
    ///
    /// <para>
    /// <b>必须同时看主体与窗口。</b> 只看主体会让两条窗口不相交的同类义务被同一个动作覆盖
    /// （WP3 评审抓到的 blocker）——而一发动作只落在一个时刻上。
    /// </para>
    /// <list type="bullet">
    /// <item><description><see cref="PlanConstraintKind.ActionObligation"/> /
    /// <see cref="PlanConstraintKind.TriggerRequirement"/>：主体是**动作 id**
    /// （契约 <c>planner-v1.md:79</c>"HP 等条件触发**指定动作**"），且落点必须落在窗口内。</description></item>
    /// <item><description><see cref="PlanConstraintKind.EffectObligation"/>：主体是**状态 id**，
    /// 本类型没有"动作 → 它能挂哪些状态"的表 ⇒ 判不了。</description></item>
    /// </list>
    /// </summary>
    private static CoverResult Covers(in PlanObligationSlot obligation, in PlanAction action, long atMs, Func<PlanAction, int, bool> appliesStatus)
    {
        if (action.IsWait)
            return CoverResult.NotCovered;

        switch (obligation.Kind)
        {
            case PlanConstraintKind.ActionObligation:
            case PlanConstraintKind.TriggerRequirement:
                if (obligation.Subject != action.ActionId)
                    return CoverResult.NotCovered;
                // **窗口也要判**：落点不在窗口内就不算满足。
                return obligation.IsOpenAt(atMs) ? CoverResult.Covered : CoverResult.NotCovered;

            case PlanConstraintKind.TargetObligation:
                // 判据是"这一发瞄的是敌人"，**不认动作 id**——点名 id 会让
                // "联合支持方案"退化成"能不能打出那一发"，而这一格存在的理由正是不点名。
                //
                // **`IsEnemy` 不等于"有目标"。** 每个技能都有目标；自我 buff 的目标是自己，
                // 它照样不是敌人。所以这里判 `IsEnemy` 而不是 `!Target.IsNone`。
                //
                // 落点也必须在窗口内：窗口外的落地不计次（与求值器同一判据）。
                if (!obligation.IsOpenAt(atMs))
                    return CoverResult.NotCovered;
                return action.Target.IsEnemy ? CoverResult.Covered : CoverResult.NotCovered;

            case PlanConstraintKind.EffectObligation:
                // 主体是**状态 id**。判据靠 `IPlanningKernel.AppliesStatus`——内核持有
                // 动作事实表（诗人的 `BardActionSpec.AppliedStatuses`），所以只有它能答。
                //
                // 这正是 P2-WP3 评审 N4 与 P2 阶段评审共同指出的缺口：本类型不认识任何职业，
                // 所以"这个动作能不能挂那个状态"必须由内核回答，而不是在这里返回 `Indeterminate`
                // 把整项检查作废。阶段评审的原话是"`EffectObligation` 需要动作→状态表"——
                // 那张表一直在，缺的是把它接进来。
                return appliesStatus(action, obligation.Subject)
                    ? CoverResult.Covered
                    : CoverResult.NotCovered;

            default:
                return CoverResult.Indeterminate;
        }
    }
}

/// <summary>
/// 联合支持方案检查的结论。**四档，且没有 `Unreachable`。**
///
/// <para>
/// 缺 `Unreachable` 是刻意的：贪心找不到方案，只说明"这个贪心找不到"；
/// 把它报成"不存在"就是契约 §16 第二句禁语（"搜索没有找到方案，因此要求无解"）。
/// 真正的不可行由冲突检测与完整穷举负责。
/// </para>
/// <para>
/// <see cref="Indeterminate"/> 与 <see cref="GreedyFailed"/> 也必须分开：
/// 前者是"我没能力判或没算完"（提高上限 / 补数据可能有用），
/// 后者是"算完了、这个贪心没找到"（换算法可能有用）。两者处置不同。
/// </para>
/// </summary>
public enum PlanSupportVerdict : byte
{
    /// <summary>没算（上限为 0）。</summary>
    NotChecked = 0,

    /// <summary>
    /// 找到了一套同时覆盖全部未完成义务的动作集合（方案在 `out` 参数里）。
    /// **这是唯一能说"够用"的一档。**
    /// </summary>
    Reachable = 1,

    /// <summary>
    /// 算完了，但这个贪心没找到。**不是"不可行"**——换算法可能找到。
    /// </summary>
    GreedyFailed = 2,

    /// <summary>
    /// 结论不可用：域被截断、上限撞到、或有判不了的义务（效果义务）。
    /// **不是"不可行"，也不是"没有"**。提高上限或补数据之后重算。
    /// </summary>
    Indeterminate = 3
}
