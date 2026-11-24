using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>把一段 <see cref="SequenceStep"/> 序列变成一个 <see cref="PlanDefinition"/>，并负责它每帧的推进；声明写的是「按序要打什么」，这里负责「这一步现在能不能打、打出去了没有」。</summary>
/// <remarks>动作目录由构建时闭包带进回调，不从上下文拿：<see cref="IPlanContext"/> 只有 StepKey / 上次结果 / 重试次数。闭包也不是新开销——<c>WithCallback</c> 本来就把序列闭包进去了。</remarks>
internal static class PlanSequence
{
    /// <summary>构建一个可由作者自己请求的起手 plan（<see cref="PlanActivationPolicy.Explicit"/>）。</summary>
    /// <remarks>不用 <see cref="PlanActivationPolicy.Countdown"/>：那条策略是宿主在倒计时/战斗开始时挑「声明顺序里的第一条」、与用户选的那一条无关（<c>PlanCoordinator.TryActivateOpener</c>），
    /// 等于选择器是装饰。用 Explicit 才能让选哪一条由包内的触发规则（<c>BardTriggerTable</c> / <c>BardOpeners</c>）在读设置后决定。
    /// 倒计时的 1.5 秒锚点仍然有效：包内触发规则在倒计时期间就会请求 plan，第一步按自己的 <c>CountdownMs</c> 落在开怪前。</remarks>
    public static PlanDefinition BuildOpener(
        string key,
        long deadlineMs,
        SequenceStep[] sequence,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
        => Build(key, PlanKind.Opener, PlanActivationPolicy.Explicit, deadlineMs, sequence, catalog, stepAllowed);

    /// <summary>按当前 <see cref="IPlanContext.StepKey"/> 推进序列中的那一步。</summary>
    public static PlanStepResult Advance(
        ICombatFrame frame,
        IPlanContext context,
        SequenceStep[] sequence,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
    {
        // 玩家死亡/战斗状态由宿主运行前提保证（死亡时 Plan 推进不会执行），这里不做重复校验。
        var index = IndexOfStep(sequence, context.StepKey);
        if (index < 0)
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);

        return ExecuteStep(frame, context, sequence[index], catalog, stepAllowed);
    }

    /// <summary>执行序列中的某一步。自定义起手那一套也复用它。</summary>
    public static PlanStepResult ExecuteStep(
        ICombatFrame frame,
        IPlanContext context,
        SequenceStep step,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
    {
        if (step.Action is not { } actionKey || string.IsNullOrEmpty(actionKey.Value))
            return PlanStepResult.Abort(PlanAbortReason.LiveValidation);

        if (!TryFind(catalog, actionKey, out var entry))
            return PlanStepResult.Abort(PlanAbortReason.LiveValidation);

        // 每一步提交前都复检一次：若「玩家关爆发」只在请求 plan 之前问一遍（`BardAiPlans.AllowedBy`），起手跑到第 3 步时关掉爆发，第 4 步照样按出去。
        // 判据必须在药水/道具那条短路之前：药水不走 `FrameQuery.Action`（不在 `BardAction` 决策空间里，`CanonicalId = 0`），
        // 否则它是唯一一条完全不复检的步骤——玩家禁用窗口内照样提交。
        if (stepAllowed is { } allowed && !allowed(actionKey))
            return PlanStepResult.Abort(PlanAbortReason.LiveValidation);

        // 药水/道具：作者侧不等待、不决定失败处理，直接交出去。道具在不在、CD 中不中只有宿主答得出来，拿不到就当场失败并跳过本步——在这里等只会把步骤预算白费掉。
        if (entry.Kind is ActionKind.Potion or ActionKind.Item)
            return BuildIntent(context, step, entry, actionKey);

        // GCD 步骤：这一拍已经有人打出了同一个动作 → 本步直接算完成，别等到动作重新可用。
        // 起手第一步的 `stormbite` 常常是 resolver 在同一帧先打出去的（plan 与 resolver 同帧都在决策）；若让 plan 一直 Wait 到「动作再次可打」，
        // 就要等整个 GCD 转完（约 2.5 秒），整段起手晚一个 GCD 起步。判据用执行窗口给的事实：GCD 还在转时本周期起点 = 采样时刻 −（GCD 总时长 − 剩余），
        // 该动作在这个周期内已有 `Submitted`/`Confirmed` 记录，说明这一拍已经是它了。
        if (entry.Kind is ActionKind.Gcd
            && frame.ExecutionWindow is { GcdRemainingMs: > 0, GcdDurationMs: { } gcdDurationMs } window)
        {
            var cycleStartMs = frame.Header.SampledAtMs - (gcdDurationMs - window.GcdRemainingMs.Value);
            if (RecentActionUse.Find(frame.ExecutionHistory, actionKey, cycleStartMs) is { Submitted: not null } or { Confirmed: not null })
                return PlanStepResult.Complete;
        }

        // 动作条目自身的可用性仍需检查：不满足就先等着，等多久由宿主的步骤预算说了算。
        if (FrameQuery.Action(frame, actionKey) is not { Availability: Availability.Available } state)
            return PlanStepResult.Wait;
        if (state.IsUnlocked == false)
            return step.Failure == PlanFailurePolicy.Skip ? PlanStepResult.Skip : PlanStepResult.Abort(PlanAbortReason.LiveValidation);
        if (state.IsUsable != true)
            return PlanStepResult.Wait;

        return BuildIntent(context, step, entry, actionKey);
    }

    private static PlanDefinition Build(
        string key,
        PlanKind kind,
        PlanActivationPolicy policy,
        long? deadlineMs,
        SequenceStep[] sequence,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
    {
        var steps = sequence.Select(x => new PlanStepDeclaration(x.Key, x.Retries, x.Failure, x.CountdownMs));
        return PlanDefinition.Create(key, kind, policy, deadlineMs)
            .WithSteps(steps)
            .WithCallback((frame, context) => Advance(frame, context, sequence, catalog, stepAllowed));
    }

    private static PlanStepResult BuildIntent(IPlanContext context, SequenceStep step, ActionCatalogEntry entry, ActionCatalogKey actionKey)
    {
        var lane = entry.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd;
        var target = entry.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : ActionTarget.CurrentTarget;
        return PlanStepResult.Execute(new ActionIntent(
            ActionKey: actionKey,
            Kind: entry.Kind,
            Lane: lane,
            Target: target,
            Weave: step.Weave,
            HoldGcdCycle: step.HoldGcdCycle,
            Source: $"plan.{context.StepKey}"));
    }

    // 按步骤键找序号。手写 for 而不是 Array.FindIndex：后者要传一个捕获 context 的 lambda，每帧每步都会分配一个闭包。
    private static int IndexOfStep(SequenceStep[] sequence, string stepKey)
    {
        for (var i = 0; i < sequence.Length; i++)
            if (sequence[i].Key == stepKey)
                return i;
        return -1;
    }

    // 按 catalog key 找条目。同样手写 for：`FirstOrDefault` 会扫全部条目，每帧每步一次。
    private static bool TryFind(IReadOnlyList<ActionCatalogEntry> catalog, ActionCatalogKey key, out ActionCatalogEntry entry)
    {
        for (var i = 0; i < catalog.Count; i++)
            if (catalog[i].Key == key)
            {
                entry = catalog[i];
                return true;
            }
        entry = default;
        return false;
    }
}
