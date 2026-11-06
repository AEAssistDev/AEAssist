namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次规划的结果：三态 + 方案 + 收益拆解 + 证据 + 搜索读数 + 最优性凭据。
///
/// <para>
/// **三态与"有没有方案"必须一致**：
/// <see cref="PlanResultStatus.Feasible"/> 时 <see cref="Evidence"/> 必须为空、<see cref="Reward"/> 必须可读；
/// 其余两态 <see cref="Steps"/> 必须为空。这条由 <see cref="Validate"/> 检查，
/// 因为"搜到了解却标成预算耗尽"或"没找到却回了一个方案"都会让上层无法判断该不该执行。
/// </para>
/// <para>
/// <b><see cref="PlanResultStatus.Feasible"/> 允许空方案。</b>"什么都不做直到视界"本身就是一个合法方案
/// （没有任何义务要求时必须能被选出来），所以空步数不是错误。这与"非 Feasible 必须空方案"不矛盾：
/// 前者说的是**可以有**，后者说的是**必须有**为空。
/// </para>
/// <para>
/// <b>硬约束合规不在本类型检查。</b>契约把硬合法性交给外部 mask / 可行性检查（价值函数不承担），
/// 所以 <see cref="Validate"/> 只检查形状，不检查"这串步骤是否真的满足全部硬约束"——
/// 那件事是求解器与它的验收测试的责任。这里如实声明边界，而不是做一个半吊子的检查
/// 让人以为已经查过了。
/// </para>
/// <para>
/// 步骤的类型是 <see cref="PlanStep"/>：动作步骤与推进步骤是两种不同的东西，由判别位分开
/// （见 <see cref="PlanStep"/> 的说明）。这不只是编码风格——把"时间跨到下一个机制边界"
/// 写成一条等待动作，会让一份自称最优的方案里含着内核自己判非法的步骤。
/// </para>
/// <para>
/// <see cref="PlanResultStatus.Infeasible"/> 必须带至少一条 <see cref="PlanInfeasibilityEvidence"/>：
/// 没有证据的不可行等于拒绝解释。
/// </para>
/// </summary>
public sealed class PlanResult
{
    /// <summary>构造一个结果（内部保证三态与方案/证据的一致性）。</summary>
    private PlanResult(
        PlanResultStatus status,
        ReadOnlyMemory<PlanStep> steps,
        PlanRewardBreakdown reward,
        ReadOnlyMemory<PlanInfeasibilityEvidence> evidence,
        PlanSearchStatistics statistics,
        string? emergencyPolicySource,
        bool optimalityProven,
        PlanOracleStatistics oracleStatistics,
        PlanStateVersions versions)
    {
        Status = status;
        Steps = steps;
        Reward = reward;
        Evidence = evidence;
        Statistics = statistics;
        EmergencyPolicySource = emergencyPolicySource;
        OptimalityProven = optimalityProven;
        OracleStatistics = oracleStatistics;
        Versions = versions;
    }

    /// <summary>三态。</summary>
    public PlanResultStatus Status { get; }

    /// <summary>
    /// **这份方案是在哪一组版本下产出的**——也就是它有效期内的缓存键。
    ///
    /// <para>
    /// 这个字段存在的原因是它此前**不存在**：<see cref="PlanOracle.Solve"/> 认真地把约束集、
    /// 模型哈希与环境哈希折进被搜索的起点状态（那三行各有长注释说明"调用方没有机会忘记"），
    /// 然后 <see cref="PlanResult"/> 把它们**整个丢掉**——搜索内部没有任何地方读
    /// <see cref="PlannerState.Versions"/>，所以它们对转移、终值、排序全都无影响，
    /// 而结果物里也没有字段把它们交出去。于是"四元组缓存键"在 oracle 这条路径上是
    /// **一段无法观测的算术**：写进去、没人读、也带不出来。
    /// </para>
    /// <para>
    /// 把它交出来之后，调用方才可能把"方案生成时的版本"存进 <see cref="PlanCacheEntry"/>，
    /// 与下一帧的声明版本比对。<b>零值</b>（<see cref="PlanStateVersions.Initial"/>）表示
    /// "这个求解器不声明版本"——参照求解器与手工构造的结果就是这一档，调用方必须如实读成
    /// "不知道"，不能读成"和现在一样"。
    /// </para>
    /// </summary>
    public PlanStateVersions Versions { get; }

    /// <summary>
    /// 方案步骤（按时间先后）。非 <see cref="PlanResultStatus.Feasible"/> 时为空。
    ///
    /// <para>
    /// 步骤是 <see cref="PlanStep"/> 而**不是** <see cref="PlanAction"/>：里面既有动作步骤
    /// （含 <see cref="PlanActionKind.Wait"/>，那是候选域里的一等动作），也有推进步骤
    /// （只把时间跨到下一个机制边界）。后者不是动作，因此它从来不过
    /// <see cref="IPlanningKernel.IsLegal"/>，也正是穿过 <see cref="PlanConstraintKind.ActionLock"/> 的唯一方式。
    /// 执行方必须按 <see cref="PlanStep.IsAdvance"/> 分派，不能一律当动作去应用。
    /// </para>
    /// </summary>
    public ReadOnlyMemory<PlanStep> Steps { get; }

    /// <summary>收益拆解（累积收益 / 视界分 / 末端估值 / 训练标签，四个量分字段存）。</summary>
    public PlanRewardBreakdown Reward { get; }

    /// <summary>不可行证据；只有 <see cref="PlanResultStatus.Infeasible"/> 才非空。</summary>
    public ReadOnlyMemory<PlanInfeasibilityEvidence> Evidence { get; }

    /// <summary>搜索读数（展开节点数、预算、是否触顶）。</summary>
    public PlanSearchStatistics Statistics { get; }

    /// <summary>
    /// 若本次结论是在一条应急政策下作出的，这里是策略来源；否则 null。
    ///
    /// <para>
    /// 语义是**追溯**：这条结果的情境里曾经声明并生效过一条应急政策，而不是"此刻正有一条放宽在拦着某条要求"。
    /// 约束集允许重新武装（<see cref="PlanConstraintSet.Supersede"/>）清掉放宽标记而保留这条痕迹，
    /// 因为"曾经按政策跳过一条要求"这件事必须留得住——否则事后追责时整段消失。
    /// </para>
    /// </summary>
    public string? EmergencyPolicySource { get; }

    /// <summary>
    /// 本次结论是否在一条应急政策下作出。**读法见 <see cref="EmergencyPolicySource"/>：这是追溯语义，
    /// 不是"此刻仍有一条放宽生效"**——两者不是同一件事，字段名短，容易读错。
    /// </summary>
    public bool UsedEmergencyPolicy => EmergencyPolicySource is not null;

    /// <summary>
    /// **最优性是否被证明**。只有精确 oracle 在"没有任何自身上限剪掉过分支"的穷举里才会置真；
    /// 启发式与模型求解器永远为假——它们可以给出好答案，但没有资格自称最优。
    ///
    /// <para>
    /// 这个字段是 gap 可用的前提（见 <see cref="PlanOracleReport.Gap"/>）：
    /// 拿一个被截断过的搜索的收益当"最优值"，会凭空造出一个差距。
    /// </para>
    /// </summary>
    public bool OptimalityProven { get; }

    /// <summary>oracle 诊断读数（只有 oracle 产出的结果才非 <c>None</c>）。</summary>
    public PlanOracleStatistics OracleStatistics { get; }

    /// <summary>
    /// 找一个可行方案的结果。**允许空方案**："什么都不做直到视界"本身就是一个合法方案。
    /// </summary>
    public static PlanResult Feasible(
        ReadOnlyMemory<PlanStep> steps,
        PlanRewardBreakdown reward,
        PlanSearchStatistics statistics,
        string? emergencyPolicySource = null,
        bool optimalityProven = false,
        PlanOracleStatistics oracleStatistics = default,
        PlanStateVersions versions = default) =>
        new(PlanResultStatus.Feasible, steps, reward, ReadOnlyMemory<PlanInfeasibilityEvidence>.Empty, statistics, emergencyPolicySource, optimalityProven, oracleStatistics, versions);

    /// <summary>预算耗尽但没找到方案的结果。**不是**不可行。</summary>
    public static PlanResult BudgetExhausted(
        PlanSearchStatistics statistics,
        PlanOracleStatistics oracleStatistics = default,
        string? emergencyPolicySource = null,
        PlanStateVersions versions = default) =>
        new(PlanResultStatus.BudgetExhaustedWithoutFeasible, ReadOnlyMemory<PlanStep>.Empty, PlanRewardBreakdown.None, ReadOnlyMemory<PlanInfeasibilityEvidence>.Empty, statistics, emergencyPolicySource, false, oracleStatistics, versions);

    /// <summary>
    /// **没找到、而且原因本身是未知的**（不是预算用完，也不是证明不可行）。
    ///
    /// <para>
    /// 典型情形：一条结束时刻未知的硬约束把可见视界内的合法域清空了。此时既不能报
    /// <see cref="PlanResultStatus.Infeasible"/>（"什么时候解禁"这一事实不在手上，禁掉未知时长的未来
    /// 不等于未来不存在），也不该假装是"预算用完"。它需要**带着那条约束的身份**告诉上层
    /// "我被一条我不知道何时结束的要求卡住了，请去弄清楚它"。
    /// </para>
    /// <para>
    /// 所以这一档是唯一允许 <see cref="Evidence"/> 非空却**不是** `Infeasible` 的情形。
    /// 只允许携带"未知类"证据（见 <see cref="PlanInfeasibilityKind.UnknownReleaseBlocksDomain"/>），
    /// 拿一条冲突类证据来配它会被 <see cref="Validate"/> 判违规——否则"我搞不清"就会变成
    /// "我证明不行"的后门。
    /// </para>
    /// </summary>
    public static PlanResult UnknownForbidsDecision(
        ReadOnlyMemory<PlanInfeasibilityEvidence> evidence,
        PlanSearchStatistics statistics,
        PlanOracleStatistics oracleStatistics = default,
        string? emergencyPolicySource = null,
        PlanStateVersions versions = default) =>
        new(PlanResultStatus.BudgetExhaustedWithoutFeasible, ReadOnlyMemory<PlanStep>.Empty, PlanRewardBreakdown.None, evidence, statistics, emergencyPolicySource, false, oracleStatistics, versions);

    /// <summary>
    /// 已证明不可行的结果；必须带证据。
    /// 调用方只有在**穷举完整走完、没有任何上限剪枝**时才允许用它（见 <see cref="PlanResult.Statistics"/>
    /// 与 <see cref="OptimalityProven"/>）——"没搜到"不是"不存在"。
    /// </summary>
    public static PlanResult Infeasible(
        ReadOnlyMemory<PlanInfeasibilityEvidence> evidence,
        PlanSearchStatistics statistics,
        PlanOracleStatistics oracleStatistics = default,
        string? emergencyPolicySource = null,
        PlanStateVersions versions = default)
    {
        if (evidence.IsEmpty)
            throw new ArgumentException("An infeasible result must carry evidence.", nameof(evidence));
        return new(PlanResultStatus.Infeasible, ReadOnlyMemory<PlanStep>.Empty, PlanRewardBreakdown.None, evidence, statistics, emergencyPolicySource, false, oracleStatistics, versions);
    }

    /// <summary>
    /// 自检：三态与方案/证据/收益的一致性。返回 null 表示一致，否则返回问题描述。
    /// 这个检查是"三态不得混同"这条契约的可执行形式。
    /// </summary>
    public string? Validate()
    {
        switch (Status)
        {
            case PlanResultStatus.Feasible:
                if (!Evidence.IsEmpty)
                    return "feasible carries infeasibility evidence";
                if (!Reward.HasScore)
                    return "feasible without a readable score";
                if (OptimalityProven && Statistics.BudgetReached)
                    return "optimality claimed although the node budget was reached";
                // 剪枝过（动作数/等待数/候选缓冲/计划长度）同样不能宣称最优。
                // 只检查节点预算会让"域被砍掉一半"的搜索自称最优——那正是要判 FAIL 的形状。
                if (OptimalityProven && OracleStatistics.CapReached)
                    return "optimality claimed although a self-cap pruned the search";
                break;
            case PlanResultStatus.BudgetExhaustedWithoutFeasible:
                if (!Steps.IsEmpty)
                    return "budget-exhausted carries steps";
                if (OptimalityProven)
                    return "budget-exhausted claims proven optimality";
                // 这一档通常不带证据；但如果带了，只能是"我搞不清"类，
                // 且必须真的点名那条约束——否则它就变成了通往"不可行"的后门。
                if (!Evidence.IsEmpty)
                {
                    foreach (var item in Evidence.Span)
                    {
                        if (item.Kind != PlanInfeasibilityKind.UnknownReleaseBlocksDomain)
                            return "budget-exhausted carries non-unknown evidence (that would smuggle in a proof)";

                        // 上面这条只管"类别对不对"，不管"有没有点名"。只查类别是不够的：
                        // 一条 `UnknownReleaseBlocksDomain` 加两个空主体加 `ConstraintId = 0`
                        // 照样能通过，而那正是"只说域空了"的匿名理由——上层既不能去问也不能去改。
                        // 契约对本档的要求与 `Infeasible` 那一档是同一句：必须点名那条约束。
                        // 少了这一行，这条注释就在承诺一个代码里不存在的检查（第五轮 3.1）。
                        if (!item.NamesIdentity)
                            return "budget-exhausted carries evidence that names no constraint";
                    }
                }

                break;
            case PlanResultStatus.Infeasible:
                if (!Steps.IsEmpty)
                    return "infeasible carries steps";
                if (Evidence.IsEmpty)
                    return "infeasible without evidence";
                // 触顶或剪枝过的搜索没有资格报不可行。
                if (Statistics.BudgetReached || OracleStatistics.CapReached)
                    return "infeasible although a search limit was reached (that is not a proof)";
                // "我搞不清某条要求何时结束"不是不可行的证明。
                foreach (var item in Evidence.Span)
                {
                    if (item.Kind == PlanInfeasibilityKind.UnknownReleaseBlocksDomain)
                        return "infeasible blamed on an unknown release (that is not a proof)";

                    // **匿名的证据不算证据。** 契约要求每一类证据都点名一个真实存在过的身份：
                    // 双方冲突给两个主体、单方给那条约束的 id、穷举给域规模。
                    // 三类身份一个都不占的那条，是在用断言代替解释——它只能降级成"预算不足"，
                    // 不许挂 `Infeasible` 的牌子。少了这一条，`Single(..., Party1: None)` 能一路通过。
                    if (!item.NamesIdentity)
                        return "infeasible carries evidence that names no constraint, party or domain";
                }

                break;
            default:
                return "unknown status";
        }

        return null;
    }
}
