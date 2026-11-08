using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 把一段 <see cref="SequenceStep"/> 序列变成一个 <see cref="PlanDefinition"/>，并负责它每帧的推进。
/// 声明写的是「按序要打什么」，这里负责"这一步现在能不能打、打出去了没有"。
/// </summary>
/// <remarks>
/// 动作目录由构建时闭包带进回调，不从上下文拿：<see cref="IPlanContext"/> 只有 StepKey/上次结果/重试次数，
/// 拿不到目录。闭包也不是新开销——<c>WithCallback</c> 本来就把序列本身闭包进去了。
/// </remarks>
internal static class PlanSequence
{
    /// <summary>
    /// 构建一个**可由作者自己请求**的起手 plan（<see cref="PlanActivationPolicy.Explicit"/>）。
    /// </summary>
    /// <remarks>
    /// 为什么不是 <see cref="PlanActivationPolicy.Countdown"/>：那条策略是**宿主**在倒计时/战斗开始时
    /// 自己挑一条激活，挑的是"声明顺序里的第一条"，与用户选的那一条无关（`PlanCoordinator.TryActivateOpener`）。
    /// 用户能选起手、宿主却永远开第一条，等于选择器是装饰。用 Explicit 才能让选哪一条由包内的
    /// 触发规则（`BardTriggerTable` / `BardOpeners` 的请求方）在读设置后决定。
    ///
    /// 倒计时的 1.5 秒锚点仍然有效：包内的触发规则在**倒计时期间**就会请求 plan（resolver 在倒计时里也运行），
    /// 第一步按自己的 `CountdownMs` 落在开怪前。
    /// </remarks>
    public static PlanDefinition BuildOpener(
        string key,
        long deadlineMs,
        SequenceStep[] sequence,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
        => Build(key, PlanKind.Opener, PlanActivationPolicy.Explicit, deadlineMs, sequence, catalog, stepAllowed);

    /// <summary>构建一个顺序流程 plan（只由显式请求激活，整段有截止时间）。</summary>
    public static PlanDefinition BuildSequence(
        string key,
        long deadlineMs,
        SequenceStep[] sequence,
        IReadOnlyList<ActionCatalogEntry> catalog,
        Func<ActionCatalogKey, bool>? stepAllowed = null)
        => Build(key, PlanKind.Sequence, PlanActivationPolicy.Explicit, deadlineMs, sequence, catalog, stepAllowed);

    /// <summary>
    /// 构建"用户自定义起手"plan：步骤不在这里写死，而是逐步读设置 <paramref name="stepsSettingKey"/> 里
    /// 用户配的那一步。步骤键是**纯序号**（"01"…），不带动作名——推进时要按序号反查用户配的步骤。
    /// </summary>
    public static PlanDefinition BuildCustomOpener(
        string key,
        long deadlineMs,
        int capacity,
        string stepsSettingKey,
        IReadOnlyList<ActionCatalogEntry> catalog)
    {
        var steps = Enumerable.Range(0, capacity).Select(index => new PlanStepDeclaration($"{index + 1:D2}", 2, FailurePolicy: PlanFailurePolicy.Abort));
        return PlanDefinition.Create(key, PlanKind.Opener, PlanActivationPolicy.Explicit, deadlineMs)
            .WithSteps(steps)
            .WithCallback((frame, context) => AdvanceCustom(frame, context, capacity, stepsSettingKey, catalog));
    }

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

        // **每一步提交前都复检一次。**
        //
        // 若"玩家关爆发"只在**请求 plan 之前**问一遍
        // `BardAiPlans.AllowedBy`，起手跑到第 3 步时关掉爆发，第 4 步照样按出去——
        // 因为一次请求通过之后，整段序列的每一步都不再问任何问题。
        //
        // 判据必须放在**药水/道具那条短路之前**：药水不走 `FrameQuery.Action`
        // （它不在 `BardAction` 决策空间里，`CanonicalId = 0`），否则
        // 它是唯一一条**完全不复检**的步骤——玩家禁用窗口内照样提交。
        if (stepAllowed is { } allowed && !allowed(actionKey))
            return PlanStepResult.Abort(PlanAbortReason.LiveValidation);

        // 药水/道具：作者侧不等待、不决定失败处理，直接交出去。道具在不在、CD 中不中只有宿主答得出来，
        // 拿不到就当场失败并跳过本步——在这里等只会把步骤预算白费掉。
        if (entry.Kind is ActionKind.Potion or ActionKind.Item)
            return BuildIntent(context, step, entry, actionKey);

        // **GCD 步骤：这一拍已经有人打出了同一个动作 → 本步直接算完成，别等到动作重新可用。**
        //
        // 起手第一步的 `stormbite` 常常是 resolver 在同一帧先打出去的（plan 与 resolver 同帧都在决策，
        // resolver 先提交预拉/GCD lane）。旧实现让 plan 一直 Wait 到"动作再次可打"，也就是要等整个
        // GCD 转完（约 2.5 秒），于是整段起手晚一个 GCD 起步，后续每一步都被挤到下一拍
        // （2026-11 实测：`wanderers-minuet` 落到 3200、`caustic-bite` 在 5100 又盲打一发）。
        //
        // 判据用执行窗口给的事实：GCD 还在转（`GcdRemainingMs > 0`）时，本周期起点是
        // `采样时刻 −（GCD 总时长 − 剩余）`；该动作在这个周期内已有 `Submitted`/`Confirmed` 记录，
        // 说明这一拍的 GCD 已经是它了，本步没有可做的事。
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

    private static PlanStepResult AdvanceCustom(
        ICombatFrame frame,
        IPlanContext context,
        int capacity,
        string stepsSettingKey,
        IReadOnlyList<ActionCatalogEntry> catalog)
    {
        // 玩家死亡/战斗状态由宿主运行前提保证（死亡时 Plan 推进不会执行），这里不做重复校验。
        var steps = context.ReadSteps(stepsSettingKey);
        var index = int.TryParse(context.StepKey, out var parsed) ? parsed - 1 : -1;
        if (index == steps.Count)
            return PlanStepResult.Complete;
        if (index < 0 || index >= steps.Count || index >= capacity)
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);

        var configured = steps[index];
        var actionKey = new ActionCatalogKey(configured.ActionKey);
        if (!TryFind(catalog, actionKey, out var entry))
            return PlanStepResult.Abort(PlanAbortReason.LiveValidation);

        // 自定义起手里用户可能选到 GCD 技能，那就和内置序列的 G 步一样，按 GCD 周期当拍子打。
        return ExecuteStep(frame, context, new SequenceStep(
            configured.StepKey,
            actionKey,
            configured.Weave,
            HoldGcdCycle: entry.Kind == ActionKind.Gcd,
            CountdownMs: configured.CountdownOffsetMs), catalog);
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

    // 按步骤键找序号。手写 for 而不是 Array.FindIndex：后者要传一个捕获 context 的 lambda，
    // 每帧每步都会分配一个闭包，而这条路径就在每帧上。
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
