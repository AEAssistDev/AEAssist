namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **学习模型在规划里能做什么的边界**（计划 §9.1 / P5 第 2 项）。
///
/// <para>
/// 计划原话："学习模型**仅辅助排序/估值**；proposal 在 V 验证后按需加入。"
/// 而 §9.1 后半段把这条要求说得更具体：
/// </para>
/// <list type="bullet">
/// <item><description>保留**非 proposal 候选配额**、关键义务候选与验证模式；</description></item>
/// <item><description>统计**剪枝导致的 gap**；</description></item>
/// <item><description>**不能因模型低分永久删除某动作**。</description></item>
/// </list>
/// <para>
/// 本类型把这三条落成**可判定的口径**，而不是留在文档里当形容词。
/// 它不实现 proposal 层——恰恰相反，它先回答一个更基础的问题：
/// **当前的模型用法有没有越过"仅辅助排序/估值"这条线。**
/// </para>
/// <para>
/// <b>为什么先做这件事。</b> 实测当前唯一的模型用法是 `valueOf` 作为最佳优先的排序键
/// （`PlanValueInducedSearch` / `PlanDeadlineSearch` 的 `f`），**从不删除候选**：
/// 估值算不出来时 `f = NaN`、排到队尾，但节点**仍然入队**。
/// 也就是说"仅辅助排序"这条**现在成立**，而它是靠代码结构成立的，没有任何检查在守护它。
/// 一旦有人加剪枝，这条会被静默破坏——所以先把判据写下来。
/// </para>
/// </summary>
public enum PlanModelInfluence : byte
{
    /// <summary>
    /// **只影响顺序**：模型给出 f，搜索按 f 排序，但**每个候选都会被展开**。
    /// 这是计划允许的形态，也是当前实现的形态。
    /// </summary>
    OrderingOnly = 0,

    /// <summary>
    /// **影响估值并参与验收**：模型的值被用来判断一个方案"够不够好"（V 验证）。
    /// 计划允许，但要求验证模式与统计口径同时在位。
    /// </summary>
    ValueWithVerification = 1,

    /// <summary>
    /// **删除候选**：模型低分导致某个候选根本不被展开。
    /// 计划明确禁止"因模型低分永久删除某动作"——这一档**必须带配额与义务例外**才可能合法。
    /// </summary>
    PrunesCandidates = 2
}

/// <summary>
/// **一次搜索对候选的处理方式**：用来判定它属于哪一档模型影响，以及是否越界。
///
/// <para>
/// 判据是"候选总数"与"实际展开数"、"被模型删除数"三者的关系——
/// 全部由调用方在搜索后如实上报，本类型不猜。
/// </para>
/// </summary>
public readonly record struct PlanModelInfluenceReport(
    // 内核给出的候选总数（跨所有展开节点累计）。
    int CandidatesOffered,
    // 实际入队的候选数。
    int CandidatesEnqueued,
    // 仅因模型分数低而没有入队的候选数。
    int DroppedByModel,
    // 因为"关键义务"而豁免于模型删除的候选数（计划要求保留这类候选）。
    int DroppedButObligationCritical,
    // 是否真的做了 V 验证（把模型值用于接受/拒绝对比，而不只是排序）。
    bool UsedForVerification)
{
    /// <summary>是不是"只影响顺序"（一个候选都没被模型删掉）。</summary>
    public readonly bool IsOrderingOnly => DroppedByModel == 0;

    /// <summary>模型删除占比；没有候选时为 0。</summary>
    public readonly float DroppedFraction => CandidatesOffered <= 0
        ? 0f
        : (float)DroppedByModel / CandidatesOffered;
}

/// <summary>
/// **模型影响的判定与违规说明**：把 §9.1 的三条禁令落成可执行检查。
///
/// <para>
/// 它与 <see cref="PlanReplanTrigger"/> 的分工：那个回答"要不要重算"，本类型回答
/// "**这次搜索有没有越过模型的权限**"。两件事的失败后果不同：前者是性能/及时性，
/// 后者是**正确性**——因低分删掉一个动作，可能永久失去一条可行路线。
/// </para>
/// </summary>
public static class PlanModelInfluenceGate
{
    /// <summary>
    /// **判定这一份上报属于哪一档。**
    ///
    /// <para>
    /// 优先级刻意：只要删过候选就是 <see cref="PlanModelInfluence.PrunesCandidates"/>，
    /// 哪怕同时也做了验证——"删了"是更强的事实，不能被"我验证过"盖住。
    /// </para>
    /// </summary>
    public static PlanModelInfluence Classify(in PlanModelInfluenceReport report) =>
        !report.IsOrderingOnly
            ? PlanModelInfluence.PrunesCandidates
            : report.UsedForVerification
                ? PlanModelInfluence.ValueWithVerification
                : PlanModelInfluence.OrderingOnly;

    /// <summary>
    /// **这份上报是否违反计划 §9.1**；返回 `null` 表示没有违规。
    ///
    /// <para>
    /// 三条判据，各对应计划的一句原话：
    /// </para>
    /// <list type="number">
    /// <item><description>模型删除候选 ⇒ 必须有**非 proposal 配额**兜底。
    /// 上报里没有配额这一栏，所以**任何删除都记违规**——这不是保守，是因为
    /// "没有配额的删除"在数据上无法与"永久删除"区分。</description></item>
    /// <item><description>删除的候选里**不许含关键义务候选**；那一栏必须为 0。</description></item>
    /// <item><description>删除必须能**统计 gap**（计划要求"统计剪枝导致的 gap"）——
    /// 一条删了却算不出 gap 的路径，无法证明它没伤害质量。</description></item>
    /// </list>
    /// </summary>
    public static string? DescribeViolation(in PlanModelInfluenceReport report)
    {
        if (report.IsOrderingOnly)
            return null;

        if (report.DroppedButObligationCritical > 0)
        if (report.DroppedButObligationCritical > 0)
        {
            var dropped = report.DroppedButObligationCritical.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            return "the model dropped " + dropped + " obligation-critical candidates; "
                + "plan 9.1 requires those to be kept regardless of model score";
        }

        var offered = report.CandidatesOffered.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var droppedCount = report.DroppedByModel.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var fraction = report.DroppedFraction.ToString("P0", System.Globalization.CultureInfo.InvariantCulture);
        return "the model dropped " + droppedCount + " of " + offered + " candidates (" + fraction + "); "
            + "a pruning path needs a non-proposal quota and a measured gap before it may exist at all";
    }

    /// <summary>
    /// **一行可读读数**（不含中文，进 CLI）。
    /// </summary>
    public static string Describe(in PlanModelInfluenceReport report)
    {
        var offered = report.CandidatesOffered.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var enqueued = report.CandidatesEnqueued.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dropped = report.DroppedByModel.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var critical = report.DroppedButObligationCritical.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        var verified = report.UsedForVerification ? "true" : "false";
        return "offered=" + offered + " enqueued=" + enqueued
            + " droppedByModel=" + dropped + " droppedObligationCritical=" + critical
            + " verified=" + verified + " influence=" + Classify(report);
    }
}
