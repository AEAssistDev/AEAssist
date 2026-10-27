namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **提交前的复检**：这一份方案现在还能照原样执行吗？
///
/// <para>
/// 契约（<c>planner-acceptance-v1.md:62-64</c>）要求四件事，缺一件都会让"复用方案"变成赌博：
/// </para>
/// <list type="number">
/// <item><description><b>版本复检</b>：约束/环境/模型任何一个分量变了，整份方案作废。</description></item>
/// <item><description><b>逐步复检</b>：方案的**每一步**都要重新过 <see cref="IPlanningKernel.IsLegal"/>——
/// 整体合法不等于每一步在它自己那一刻合法。</description></item>
/// <item><description><b>在途不复招</b>：已经提交未生效的动作不许再提交一次。</description></item>
/// <item><description><b>推进步重导</b>：等待/推进步必须用 <see cref="IPlanningKernel.AdvanceToNextEvent"/>
/// 重新导出同一时刻，而不是"上次算出来的那个时刻还算数"。</description></item>
/// </list>
/// <para>
/// <b>为什么要有"整体版本复检"和"逐步复检"两层</b>：它们抓的是不同的东西。
/// 版本只看"世界变了没有"，逐步复检看"这一步此刻还合不合法"——两者都通过才叫可复用。
/// 只做前者，会在"版本没变但那条约束刚好在这一刻生效"时放行；
/// 只做后者，会在"整份方案基于旧环境设计"时放行。
/// </para>
/// </summary>
public static class PlanRecheck
{
    /// <summary>
    /// 复检一份方案。返回第一处不通过的理由（按"最根本的先说"排序）；全部通过返回 <c>null</c>。
    ///
    /// <para>
    /// <b>顺序有意义。</b> 版本先判：版本变了就不必逐步复检了，那会让一份基于旧世界的方案
    /// 逐条报出"这一步不合法"，把真正的原因（世界变了）埋在一串症状下面。
    /// </para>
    /// </summary>
    /// <param name="kernel">提供合法性判定与推进导出的内核。</param>
    /// <param name="plan">被复检的方案步（按执行顺序）。</param>
    /// <param name="planVersions">方案生成时记下的版本。</param>
    /// <param name="current">当前状态的版本。</param>
    /// <param name="ledger">
    /// 执行ledger；用来判"在途不复招"。传 <c>null</c> 表示没有ledger（不做这一项检查）。
    /// </param>
    /// <param name="start">方案的起点状态。</param>
    /// <param name="horizonMs">搜索视界。</param>
    public static PlanRecheckResult Check(
        IPlanningKernel kernel,
        ReadOnlySpan<PlanStep> plan,
        in PlanStateVersions planVersions,
        in PlanStateVersions current,
        PlanExecutionLedger? ledger,
        in PlannerState start,
        long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        // ① 版本复检：任何一个分量变了，整份方案作废。
        if (!planVersions.CanReusePlanWith(current))
        {
            return new PlanRecheckResult
            {
                IsReusable = false,
                Reason = PlanRecheckReason.VersionChanged,
                StepIndex = -1
            };
        }

        if (plan.IsEmpty)
            return PlanRecheckResult.Reusable;

        // ② 逐步复检：从起点按方案推进，每一步都重新问合法性。
        var state = start;
        for (var index = 0; index < plan.Length; index++)
        {
            var step = plan[index];

            // ③ 推进步：用 `AdvanceToNextEvent` **重新导出**那一时刻，
            //    而不是信方案里记的那个时刻。世界变了之后，"下一个事件在哪一刻"是会变的。
            //
            //    **必须先在读 `Action` 之前分流**：推进步没有动作，
            //    `PlanStep.Action` 在推进步上是抛异常（"An advance step carries no action"）。
            if (step.IsAdvance)
            {
                var wantedAtMs = step.AdvancedToMs;

                if (!kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out var atMs))
                {
                    return new PlanRecheckResult
                    {
                        IsReusable = false,
                        Reason = PlanRecheckReason.AdvanceNoLongerExists,
                        StepIndex = index
                    };
                }

                // **重新导出的事件时刻必须与方案记的那个一致，`!=` 而不是 `>`。**
                //
                // 一开始写的是 `>`（只拒"更晚"），评审指出那是错的：它恰好放过了
                // **唯一要紧的方向**。世界往前走了之后，重新导出的事件时刻会**早于**
                // 方案记的那个（例如方案记 `Advance(30000)`，而此刻下一个事件是 2500）。
                // 放过的后果不是"少一次检查"，而是**后续每一步都在错误的状态里被复检**——
                // 实测：`reusable=True`，而后面 10 步全部是在 2500 那一刻验证的，
                // 与方案设计的 30000 相差 27 500 ms，且 `PlanRecheckResult` 里没有任何字段
                // 能说明这件事。
                //
                // 推进步本身就是一个语义步（它没有动作身份，它就是机制边界）。
                // 边界挪了，方案就变了，必须报不可复用。
                if (atMs.DueAtMs != wantedAtMs)
                {
                    return new PlanRecheckResult
                    {
                        IsReusable = false,
                        Reason = PlanRecheckReason.AdvanceInstantMoved,
                        StepIndex = index
                    };
                }

                state = advanced;
                continue;
            }

            var action = step.Action;

            // 在途不复招：同一动作已经提交未生效时，不许再提交一次。
            if (ledger is not null)
            {
                var resubmit = ledger.CanResubmit(action.ActionId);
                if (resubmit is PlanResubmitDecision.BlockedByInFlight or PlanResubmitDecision.BlockedByConfirmed)
                {
                    return new PlanRecheckResult
                    {
                        IsReusable = false,
                        Reason = resubmit == PlanResubmitDecision.BlockedByConfirmed
                            ? PlanRecheckReason.AlreadyConfirmed
                            : PlanRecheckReason.InFlight,
                        StepIndex = index
                    };
                }
            }

            // ④ 动作步：重新问合法性。
            if (!kernel.IsLegal(state, action, out var why))
            {
                return new PlanRecheckResult
                {
                    IsReusable = false,
                    Reason = PlanRecheckReason.StepNoLongerLegal,
                    StepIndex = index,
                    Detail = why
                };
            }

            if (!kernel.Apply(state, action, out var next, out _))
            {
                return new PlanRecheckResult
                {
                    IsReusable = false,
                    Reason = PlanRecheckReason.StepNoLongerApplies,
                    StepIndex = index
                };
            }

            state = next;
        }

        return PlanRecheckResult.Reusable;
    }
}

/// <summary>复检的结论。**可复用与否 + 第一处不通过的位置与理由**。</summary>
public readonly record struct PlanRecheckResult
{
    /// <summary>方案能不能照原样执行。</summary>
    public bool IsReusable { get; init; }

    /// <summary>第一处不通过的理由；可复用时无意义。</summary>
    public PlanRecheckReason Reason { get; init; }

    /// <summary>不通过发生在第几步；版本类与空方案为 -1。</summary>
    public int StepIndex { get; init; }

    /// <summary>内核给出的可读理由（仅 <see cref="PlanRecheckReason.StepNoLongerLegal"/> 有）。</summary>
    public string? Detail { get; init; }

    /// <summary>全部通过的结论。</summary>
    public static PlanRecheckResult Reusable { get; } = new()
    {
        IsReusable = true,
        Reason = PlanRecheckReason.None,
        StepIndex = -1
    };
}

/// <summary>
/// 复检不通过的理由。**每一档的处置不同**，所以不能压成一个"不可复用"布尔：
/// 版本变了要**重新规划**；某一步不合法要**从那一步起重排**；在途要**等**；推进步移了要**重导时刻**。
/// </summary>
public enum PlanRecheckReason : byte
{
    /// <summary>没有理由（可复用）。</summary>
    None = 0,

    /// <summary>版本分量变了：整份方案作废，必须重新规划。</summary>
    VersionChanged = 1,

    /// <summary>某一步此刻已经不合法了。</summary>
    StepNoLongerLegal = 2,

    /// <summary>某一步此刻已经打不出来了（内核拒绝应用）。</summary>
    StepNoLongerApplies = 3,

    /// <summary>同一动作已经提交未生效：不许重复提交。</summary>
    InFlight = 4,

    /// <summary>同一动作已经确认打出去了：不许再来一次。</summary>
    AlreadyConfirmed = 5,

    /// <summary>推进步依赖的那个事件已经不存在了。</summary>
    AdvanceNoLongerExists = 6,

    /// <summary>推进步要等的那个时刻与方案记的不一致（**两个方向都算**）。</summary>
    AdvanceInstantMoved = 7
}
