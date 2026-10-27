namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个**联合支持方案**：一组动作 + 它们共同覆盖了哪些义务。
///
/// <para>
/// 它存在的理由是一个具体的错误读法："每个义务各留一个资源"。
/// 计划 §8.4 要求的是"**至少一套支持方案仍可达**"（<c>docs/plans/…:201</c>），
/// 而那句话问的是"**存在**一个动作集合同时满足全部未完成义务"——
/// 不是"每个义务各自都有某个动作能单独满足它"。
/// </para>
/// <para>
/// 两者的差别是可观测的：两条义务、一个能同时覆盖两者的减伤，按"各留一个"要数 2 个资源，
/// 按"联合方案"只要 1 个。前者会凭空报出资源不足——而那是一个假不可行，
/// 它比漏报更糟，因为上层会据此放弃一个其实可行的方案。
/// </para>
/// <para>
/// <b>它只描述"覆盖了哪些义务"，不描述"值多少"</b>：支持方案的价值由收益模型算，
/// 本类型只回答"这一组动作够不够把义务都盖上"。
/// </para>
/// </summary>
public readonly record struct PlanSupportPlan
{
    /// <summary>方案里的动作（按执行顺序）。</summary>
    public PlanAction[] Actions { get; init; }

    /// <summary>
    /// 本方案覆盖的义务下标（指向 <see cref="PlannerState.Obligations"/> 的槽位）。
    ///
    /// <para>
    /// 用下标而不是义务的值：义务的身份是"状态里那一格"，复制义务值会让"两条看起来一样的义务"
    /// 变成两个不同的东西，而它们本来就该被同一个动作一起覆盖。
    /// </para>
    /// </summary>
    public int[] CoveredObligations { get; init; }

    /// <summary>一个空方案（不覆盖任何义务）。</summary>
    public static PlanSupportPlan Empty { get; } = new() { Actions = [], CoveredObligations = [] };
}

/// <summary>
/// 联合支持方案的可达性检查：**存在**一个动作集合同时覆盖全部未完成义务吗？
///
/// <para>
/// <b>域必须与内核逐条相同。</b> 契约（<c>planner-acceptance-v1.md</c>）要求 oracle 与求解器同域；
/// 一份"另开一个域"的检查会在两个地方各答一次"这个动作能不能用"，
/// 而两处答案不同时，检查会报"不可行"而搜索却找得到解——那种矛盾没有可见症状，
/// 只是让"最优性已证明"这句话变成假话。所以本类型的候选来源只有一个：
/// <see cref="IPlanningKernel.CandidateActions"/>。
/// </para>
/// <para>
/// <b>检查必须有界，且截断必须可观测。</b> 覆盖判定是子集搜索，义务一多就组合爆炸。
/// 撞到上限时结论必须是"不知道"而不是"不可行"——把"我没算完"读成"不存在"，正是契约点名禁止的
/// "搜索没有找到方案，因此要求无解"。
/// </para>
/// </summary>
public static class PlanSupportReachability
{
    /// <summary>
    /// 在 <paramref name="kernel"/> 的候选域上找一套联合支持方案。
    ///
    /// <para>
    /// 算法是**按义务逐个贪心 + 失败即报**：从"还欠哪些义务"出发，每轮在内核域里选一个
    /// 覆盖未覆盖义务最多、且成本最省（动作数最少、时刻最早）的动作。
    /// 贪心不是最优的，但这里的结论用它需要的那一种读法：
    /// </para>
    /// <list type="bullet">
    /// <item><description><b>找到方案 ⇒ 可达</b>（贪心找到一个就是找到一个，不需要最优）；</description></item>
    /// <item><description><b>找不到方案 ⇒ 只是"这个贪心找不到"</b>，不是"不存在"。
    /// 所以结论只有 <see cref="PlanSupportVerdict.Reachable"/> 与
    /// <see cref="PlanSupportVerdict.Unknown"/> 两种，**没有 `Unreachable`**——
    /// 除非上限一路都没撞到且域被完整枚举过，而那需要另一套完整的子集搜索。
    /// </description></item>
    /// </list>
    /// <para>
    /// 这条设计是刻意的：把"贪心失败"报成"不可行"是本项目反复禁止的那个错。
    /// 真正的"不可行"由 WP4 的冲突检测与完整穷举负责，不是这里。
    /// </para>
    /// </summary>
    /// <param name="kernel">提供候选域与合法性判定的内核。</param>
    /// <param name="state">当前状态。</param>
    /// <param name="maxActions">方案最多几个动作（上限之一，撞到即截断）。</param>
    /// <param name="maxExpansions">最多检查多少次候选（上限之一，撞到即截断）。</param>
    /// <param name="truncated">是否撞到过任一上限。</param>
    public static PlanSupportPlan Find(
        IPlanningKernel kernel,
        in PlannerState state,
        int maxActions,
        int maxExpansions,
        out bool truncated)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        truncated = false;

        if (maxActions <= 0 || maxExpansions <= 0)
            return PlanSupportPlan.Empty;

        // ① 收集还没满足、窗口也还没过去的义务。
        Span<int> outstanding = stackalloc int[PlanCapacity.Obligations];
        var outstandingCount = 0;
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var slot = state.Obligations[index];
            if (slot.IsSatisfied || slot.IsMissedAt(state.NowMs))
                continue;
            outstanding[outstandingCount++] = index;
        }

        if (outstandingCount == 0)
            return PlanSupportPlan.Empty;

        // ② 取内核域。**这是唯一的域来源**——契约要求 oracle 与求解器同域。
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var domainCount = kernel.CandidateActions(state, domain, out var domainTruncated);
        if (domainTruncated)
        {
            // 域本身被截断了：那意味着"我没看到全部候选"，结论只能是未知。
            truncated = true;
            return PlanSupportPlan.Empty;
        }

        var actions = new List<PlanAction>();
        var covered = new List<int>();
        var expansions = 0;

        // ③ 贪心：每次挑一个能覆盖最多"还没被覆盖的义务"的动作。
        Span<bool> isCovered = stackalloc bool[PlanCapacity.Obligations];
        var remaining = outstandingCount;
        while (remaining > 0)
        {
            if (actions.Count >= maxActions)
            {
                // 撞到动作数上限：不是"没有方案"，是"我没给它足够的槽"。
                truncated = true;
                return PlanSupportPlan.Empty;
            }

            var bestIndex = -1;
            var bestCoverage = 0;
            for (var candidate = 0; candidate < domainCount; candidate++)
            {
                if (expansions >= maxExpansions)
                {
                    truncated = true;
                    return PlanSupportPlan.Empty;
                }

                expansions++;

                var coverage = 0;
                for (var slot = 0; slot < outstandingCount; slot++)
                {
                    var obligationIndex = outstanding[slot];
                    if (isCovered[slot])
                        continue;
                    {
                        if (Covers(state.Obligations[obligationIndex], domain[candidate], out var indeterminate))
                        {
                            coverage++;
                        }
                        else if (indeterminate)
                        {
                            // 判不了 ⇒ 整项检查的结论不可用。不能安静地算成"没覆盖"：
                            // 那会让"没有联合方案"建立在我没能力判的义务之上。
                            truncated = true;
                            return PlanSupportPlan.Empty;
                        }
                    }
                }

                if (coverage > bestCoverage)
                {
                    bestCoverage = coverage;
                    bestIndex = candidate;
                }
            }

            if (bestIndex < 0 || bestCoverage == 0)
            {
                // 域里没有动作能再覆盖任何一条未覆盖义务。
                // **这不是"不可行"**：贪心可能已经把自己走进死角（早先选的动作占掉了资源）。
                // 结论留给调用方：没截断 ⇒ 这一轮贪心失败；见方法注释里的裁决。
                return PlanSupportPlan.Empty;
            }

            actions.Add(domain[bestIndex]);
            for (var slot = 0; slot < outstandingCount; slot++)
            {
                if (isCovered[slot])
                    continue;
                if (!Covers(state.Obligations[outstanding[slot]], domain[bestIndex], out var coveredIndeterminate))
                    continue;
                isCovered[slot] = true;
                covered.Add(outstanding[slot]);
                remaining--;
            }
        }

        return new PlanSupportPlan
        {
            Actions = [.. actions],
            CoveredObligations = [.. covered]
        };
    }

    /// <summary>
    /// 一个动作是否覆盖一条义务。**三种义务分开判，因为主体是三种不同的东西。**
    ///
    /// <list type="bullet">
    /// <item><description><see cref="PlanConstraintKind.ActionObligation"/>：主体是**动作 id**
    /// ⇒ 动作 id 相等即覆盖。</description></item>
    /// <item><description><see cref="PlanConstraintKind.TriggerRequirement"/>：主体同样是**动作 id**
    /// ——契约原文是"HP 等条件触发**指定动作**"（`planner-v1.md:79`、计划 `:172`）。
    /// 条件本身不在义务槽里（它是 <see cref="PlanTriggerCondition"/>：谓词是职业/场景知识，
    /// 状态装不下），所以这里只需按动作 id 比。</description></item>
    /// <item><description><see cref="PlanConstraintKind.EffectObligation"/>：主体是**状态 id**，
    /// 而本类型不认识任何职业、拿不到"这个动作能挂哪些状态"的表 ⇒ **判不了**。
    /// 判不了时返回 <c>false</c> 并把 <paramref name="indeterminate"/> 置真，
    /// 由调用方转成**截断**——不能让它安静地算成"没覆盖"。</description></item>
    /// </list>
    /// </summary>
    /// <param name="obligation">被检查的义务。</param>
    /// <param name="action">候选动作。</param>
    /// <param name="indeterminate">
    /// 这一格是否**判不了**（而不是"确定不覆盖"）。调用方必须把它当成截断：
    /// 一条判不了的效果义务会让"没有联合方案"这句话失去依据，
    /// 而把它算成 `false` 会把"我没能力判"静默地报成"不存在支持方案"。
    /// </param>
    private static bool Covers(in PlanObligationSlot obligation, in PlanAction action, out bool indeterminate)
    {
        indeterminate = false;

        if (action.IsWait)
            return false; // 等待不覆盖任何义务。

        switch (obligation.Kind)
        {
            case PlanConstraintKind.ActionObligation:
            case PlanConstraintKind.TriggerRequirement:
                return obligation.Subject == action.ActionId;

            case PlanConstraintKind.EffectObligation:
                // 主体是状态 id，本类型没有"动作 → 它能挂哪些状态"的表 ⇒ 判不了。
                // 返回 false 会让这条义务**永远**得不到覆盖，于是"没有联合方案"的结论
                // 其实来自"我没能力判"——两者必须分开。
                indeterminate = true;
                return false;

            default:
                indeterminate = true;
                return false;
        }
    }
}

/// <summary>
/// 联合支持方案检查的结论。**只有两档，没有 `Unreachable`。**
///
/// <para>
/// 缺第三档是刻意的，也是这个类型最重要的设计决定。贪心找不到方案，只说明"这个贪心找不到"；
/// 把它报成"不存在"就是契约点名禁止的"搜索没有找到方案，因此要求无解"。
/// 真正的不可行由 WP4 的冲突检测与完整穷举负责。
/// </para>
/// </summary>
public enum PlanSupportVerdict : byte
{
    /// <summary>没算（没有未完成义务，或没给上限）。</summary>
    NotChecked = 0,

    /// <summary>找到了一套同时覆盖全部未完成义务的动作集合。</summary>
    Reachable = 1,

    /// <summary>没能找到，**或者**被上限截断。**这不是"不可行"。**</summary>
    Unknown = 2
}
