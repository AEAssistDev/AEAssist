namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **生产策略的一步近似**：每一步在候选面上取"首步收益 + 后继估值"最大的那一发，然后走过去。
///
/// <para>
/// 这不是又一套口径，而是把当年生产循环那一帧真正做的事抽出来复用（`BardPlannerBridge` 每帧；两处都已在 T4 删除）
/// 让每个候选各走一步、加上后继的 <c>V</c>，取最大。深度 1 的搜索与它是同一件事，只是
/// 这里的后继估值由调用方给（生产给 <c>BardValueEstimator.EstimateReturnToGo</c>，
/// 离线是同一个函数）。
/// </para>
/// <para>
/// <b>等待与动作走同一条入口。</b>候选里的等待不许越过视界，也不许停在原地——两者都是
/// "这一帧其实没动"的伪装，会让续跑原地循环直到步数上限，把额度烧在一动不动的局面上。
/// </para>
/// <para>
/// 抽出来是为了让 <c>eval reconcile</c>（P0.5）与 <c>eval deviants</c>（P1）**用同一份续跑**：
/// 两处各写一遍贪心，"模型选的那一发"在两条命令下就会悄悄变成两个不同的东西。
/// </para>
/// </summary>
public static class PlanGreedyRollout
{
    /// <summary>一次贪心选择的结果：选中的候选、走到的状态、落地时刻、首步收益与后继估值。</summary>
    public readonly record struct Choice(
        PlanAction Action,
        PlannerState Next,
        long EffectiveAtMs,
        float Immediate,
        float Tail)
    {
        /// <summary>排序分 = 首步收益 + 后继估值。两侧都读得到才有意义。</summary>
        public float Score => Immediate + Tail;
    }

    /// <summary>
    /// 在 <paramref name="candidates"/> 里挑一个。全部读不出来时返回 <c>false</c>——
    /// 那表示"这个局面没有任何可评的动作"，不是"随便挑一个"。
    /// </summary>
    /// <param name="valueOf">后继估值：<c>(state, horizonMs) =&gt; V</c>；返回 <c>NaN</c> 的候选被跳过。</param>
    /// <param name="source">共同随机数来源；<c>null</c> = 求积档（与生产的规划同一条）。</param>
    public static bool TryChoose(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        ReadOnlySpan<PlanAction> candidates,
        Func<PlannerState, long, float> valueOf,
        IPlanRandomSource? source,
        out Choice choice)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(valueOf);

        choice = default;
        var found = false;
        var bestScore = float.NegativeInfinity;
        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            PlannerState next;
            long effectiveAtMs;
            if (candidate.IsWait)
            {
                var waitUntil = Math.Min(candidate.WaitUntilMs, horizonMs);
                if (waitUntil <= state.NowMs)
                    continue;

                var advanced = kernel.AdvanceTo(state, waitUntil, source, events: null);
                if (!advanced.IsValid)
                    continue;

                next = advanced.NextState;
                effectiveAtMs = waitUntil;
            }
            else
            {
                if (!kernel.Apply(state, candidate, source, out next, out effectiveAtMs))
                    continue;
            }

            var immediate = kernel.RewardOfTransition(state, candidate, next, state.NowMs, effectiveAtMs);
            var tail = valueOf(next, horizonMs);
            if (!float.IsFinite(immediate) || !float.IsFinite(tail))
                continue;

            var score = immediate + tail;
            if (score <= bestScore)
                continue;

            bestScore = score;
            choice = new Choice(candidate, next, effectiveAtMs, immediate, tail);
            found = true;
        }

        return found;
    }

    /// <summary>
    /// 从 <paramref name="start"/> 起按贪心走最多 <paramref name="maxSteps"/> 步，返回步序列。
    ///
    /// <para>
    /// 返回的是 <see cref="PlanStep"/>，可以直接喂给
    /// <see cref="PlanCumulativeLedger.TryAccumulate"/> 或 <see cref="PlanIndependentReplay"/>——
    /// 续跑与"重放这条续跑"因此不需要各写一份。
    /// </para>
    /// <para>
    /// <b>步数上限由调用方给，且必须与对照臂相同。</b>给贪心更多步会让"它赢了"变成"它多走了几步"，
    /// 那是额度差不是策略差。
    /// </para>
    /// </summary>
    public static PlanStep[] Steps(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanAction[] buffer,
        int maxSteps,
        Func<PlannerState, long, float> valueOf,
        IPlanRandomSource? source)
        => Steps(kernel, start, horizonMs, buffer, maxSteps, valueOf, source, out _);

    /// <summary>
    /// 同上，另外把**走到哪**交出来。
    ///
    /// <para>
    /// 步数上限意味着不同的分支会停在**不同的时刻**。要把两条续跑放在一起比，
    /// 调用方必须知道终点在哪，才能把两边都补齐到同一个瞬时（否则"谁停在更早"会被
    /// 当成"谁更值钱"：早停的分支还留着整段 DoT，而没打出去的那些 GCD 根本不计价）。
    /// </para>
    /// </summary>
    public static PlanStep[] Steps(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanAction[] buffer,
        int maxSteps,
        Func<PlannerState, long, float> valueOf,
        IPlanRandomSource? source,
        out PlannerState end)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(valueOf);
        end = start;
        if (maxSteps <= 0)
            return [];

        var steps = new List<PlanStep>(maxSteps);
        var state = start;
        for (var step = 0; step < maxSteps; step++)
        {
            if (state.NowMs >= horizonMs)
                break;

            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            if (!TryChoose(kernel, state, horizonMs, buffer.AsSpan(0, count), valueOf, source, out var choice))
                break;

            steps.Add(PlanStep.FromAction(choice.Action));
            state = choice.Next;
        }

        end = state;
        return steps.ToArray();
    }
}
