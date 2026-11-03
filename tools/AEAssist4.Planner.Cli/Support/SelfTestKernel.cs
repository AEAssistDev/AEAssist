using AEAssist.ACR.Shared.Planning;

namespace AEAssist4.Planner.Cli;

/// <summary>
/// 自检用的玩具机制：一个 GCD 动作，potency 100，在 <c>[2500, 5000)</c> 内 ×2。
/// 它刻意与测试工程里的 `ToyKernel` 同构（但独立实现），这样"两处算出一致"才有意义。
/// </summary>
internal sealed class SelfTestKernel : IPlanningKernel
{
    private const int ActionId = 1;
    private const long GcdMs = 2_500;

    public PlannerState CreateStart()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = GcdMs;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 5_000;
        return state;
    }

    public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
    {
        if (action.IsWait)
        {
            if (action.WaitUntilMs <= state.NowMs || action.WaitUntilMs > 5_000)
            {
                reason = "wait moves outside the horizon";
                return false;
            }

            reason = null;
            return true;
        }

        if (state.GcdRemainingMs > 0)
        {
            reason = "gcd is not ready";
            return false;
        }

        reason = null;
        return true;
    }

    public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
    {
        truncated = false;
        var count = 0;
        var attack = PlanAction.Of(ActionId, PlanActionKind.Gcd, PlanTarget.Self);
        if (IsLegal(state, attack, out _))
        {
            if (count < destination.Length)
                destination[count++] = attack;
            else
                truncated = true;
        }

        Span<PlanWaitInstant> instants = stackalloc PlanWaitInstant[4];
        var instantCount = 0;
        if (state.GcdRemainingMs > 0)
            instants[instantCount++] = PlanWaitInstant.At(state.NowMs + state.GcdRemainingMs, PlanWaitReason.NextReadiness);
        if (state.NowMs < 2_500)
            instants[instantCount++] = PlanWaitInstant.At(2_500, PlanWaitReason.TransitionBoundary);

        Span<PlanAction> waits = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];
        var waitCandidates = PlanWaitGenerator.Generate(state.NowMs, 5_000, instants[..instantCount], waits, reasons);
        // 等待生成器自报的截断同样要往外传：否则"等待被丢掉"与"本来没有等待"同形。
        truncated |= waitCandidates.Truncated;
        for (var index = 0; index < waitCandidates.Count; index++)
        {
            if (count >= destination.Length)
            {
                truncated = true;
                break;
            }

            destination[count++] = waits[index];
        }

        return count;
    }

    public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
    {
        nextState = state;
        effectiveAtMs = state.NowMs;

        if (action.IsWait)
        {
            nextState.AdvanceTo(action.WaitUntilMs);
            return true;
        }

        // GCD 动作在 NowMs 生效，下一格在 NowMs + GcdMs 打开；推进到那一刻时 GCD 已经就绪，
        // 所以剩余量为 0（这与测试工程里的 ToyKernel 同一口径）。
        nextState.AdvanceTo(state.NowMs + GcdMs);
        nextState.GcdRemainingMs = 0;
        return true;
    }

    public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs)
    {
        if (action.IsWait)
            return 0f;
        return toMs >= 2_500 && toMs < 5_000 ? 200f : 100f;
    }

    /// <summary>
    /// 搜索区间剩余部分的收益：走到视界的那一刻区间已经用尽，**确定的 0**；
    /// 没走到末端时本内核不估这段价值（返回 <c>NaN</c>，理由与 <see cref="EstimateTerminalValue"/> 同一段注释）。
    /// </summary>
    public float HorizonScore(in PlannerState state, long horizonMs) =>
        state.NowMs >= horizonMs ? 0f : float.NaN;

    public bool IsTerminal(in PlannerState state, long horizonMs) => state.NowMs >= horizonMs;

    public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
    {
        var nextMs = Math.Min(horizonMs, state.NowMs + Math.Max(state.GcdRemainingMs, 0));
        nextState = state;
        nextState.AdvanceTo(nextMs);
        atMs = PlanEventOrder.Key(nextMs, PlanEventKind.GcdReady);
        return true;
    }

    /// <summary>
    /// 视界截断补偿：本内核里视界就是战斗结束（<see cref="CreateStart"/> 把 <c>CombatEndMs</c> 设成 5000），
    /// 所以末端之后**确实没有未来**，<c>0</c> 是确定的结论而不是"没算出来"。
    /// 若将来这个自检内核允许视界早于战斗结束，这里就必须改成真算，否则 0 会变成乐观的假话。
    /// </summary>
    public float EstimateTerminalValue(in PlannerState state, long horizonMs) =>
        state.NowMs >= horizonMs ? 0f : float.NaN;

    /// <summary>
    /// 训练标签 <c>ReturnToGo</c>：**本自检不算它**，返回 <see cref="float.NaN"/>（"算不出"）。
    ///
    /// <para>
    /// 这里曾经写过一个闭式替代量——"剩余槽位数 × 每发威力"——它恰好是契约
    /// （<c>docs/contracts/planner-v1.md</c> "收益与标签"）点名禁止的那类式子：它把窗口倍率整段漏掉，
    /// 于是标签系统性低估临近窗口的状态。契约对"算不出"的要求是**返回 NaN**，不是返回一个像样的近似。
    /// </para>
    /// <para>
    /// 为什么不在这里补一次真倒推：那需要在 CLI 里再抄一份带记忆表的倒推（<c>ToyKernel</c> 已经有一份，
    /// 且在测试工程里被断言着），两份实现迟早分叉，而分叉时没有任何断言看得见——正是这条禁令要防的形状。
    /// 本命令的职责是**链接验证**（共享内核在包 / 测试 / CLI 三处编的是同一份源码，且 oracle 在这里跑得出数），
    /// 不是产生训练标签；`oracle-selftest` 复核的是累计收益与手算最优值，不读这个字段。
    /// 标签的正确性由测试工程里 `ToyKernel` 的倒推与其 Bellman 断言承担。
    /// </para>
    /// </summary>
    public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;
}
