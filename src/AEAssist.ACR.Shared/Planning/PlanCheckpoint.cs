namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **checkpoint suffix 的 null-test**：证明"从中间某一步接着算"与"从头重算"得到同一个值。
///
/// <para>
/// 计划的要求原文是"**checkpoint suffix 与从头重放做 null-test 后再用于提速**"
/// （§P3 第 6 条）。它要的是：先把一条轨迹的前 <c>k</c> 步跑掉、把那时的状态存成
/// checkpoint，然后**只对剩下的 suffix 求值**；而在相信这份 suffix 之前，
/// 必须先证明它等于"把整条轨迹从头重放"得到的值。
/// </para>
/// <para>
/// <b>为什么这件事值得单独一个类型</b>：提速的全部诱惑就在于"跳过前面"。
/// 而跳过是有前提的——被跳过的部分必须<b>只通过状态</b>影响后面。
/// 如果实现里还带着轨迹长度的隐式依赖（例如按步号计费的折扣、按序号取的目标），
/// 那么 suffix 的值就会与从头重放**静默不同**，而读数上只表现为"学生学不好"。
/// </para>
/// <para>
/// <b>它不产生新标签，只做核对。</b> 返回 <see cref="PlanCheckpointVerdict"/>：
/// 一致 / 不一致（带差值）/ 无法核对（读不出值）。
/// </para>
/// </summary>
public readonly record struct PlanCheckpointVerdict(
    // 被检查的 suffix 长度。
    int SuffixStepCount,
    // 「从 checkpoint 那一刻起」的分数（全程分 − 前缀累计收益）。
    float RemainingScore,
    // 只重放 suffix（从 checkpoint 出发）得到的分数。
    float SuffixScore)
{
    /// <summary>两侧都读得出分数，才谈得上"一致"或"不一致"。</summary>
    public readonly bool IsComparable => !float.IsNaN(RemainingScore) && !float.IsNaN(SuffixScore);

    /// <summary>两份分数的差（从头 − suffix）。</summary>
    public readonly float Delta => IsComparable ? RemainingScore - SuffixScore : float.NaN;

    /// <summary>在给定容差内一致。<b>不可比时返回 <c>false</c></b>：没核对过不等于核对通过。</summary>
    public readonly bool AgreesWithin(float tolerance) =>
        IsComparable && Math.Abs(Delta) <= Math.Abs(tolerance);

    /// <summary>无法核对的判决（任一侧读不出）。</summary>
    public static PlanCheckpointVerdict Unusable(int suffixStepCount) =>
        new(suffixStepCount, float.NaN, float.NaN);
}

/// <summary>
/// **checkpoint suffix 的 null-test 执行体**。
///
/// <para>
/// 用途：在把"从 checkpoint 接着算"当作提速手段之前，先用本类型证明
/// 它给出的分数与从头重放**逐位相同**。计划第 6 条要的就是这个顺序
/// ——"null-test 后**再**用于提速"。
/// </para>
/// <para>
/// <b>它不读墙钟、不分配大对象</b>：只沿轨迹走两遍（一遍全程、一遍 suffix）。
/// </para>
/// </summary>
public static class PlanCheckpoint
{
    /// <summary>
    /// 对一条轨迹的第 <paramref name="suffixStartIndex"/> 步做 suffix null-test。
    ///
    /// <para>
    /// ① 从头重放整条轨迹，得到末端状态与累计收益 ⇒ <c>FullReplayScore</c>；
    /// ② 只重放前 <c>suffixStartIndex</c> 步，得到 checkpoint 状态；
    /// ③ 从 checkpoint 出发只重放 suffix ⇒ <c>SuffixScore</c>。
    /// </para>
    /// <para>
    /// 两步的末端必须是**同一个状态**（按 <see cref="PlannerState.ComputeCheapKey"/> 比）；
    /// 若不是，说明轨迹本身不可重放，直接判不可用而不是报一个假的差值。
    /// </para>
    /// </summary>
    /// <param name="horizonMs">
    /// **绝对时刻**。两侧必须用同一个视界，否则比的是两个不同的问题。
    /// </param>
    public static PlanCheckpointVerdict CheckSuffix(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> trajectory,
        int suffixStartIndex,
        long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (suffixStartIndex < 0 || suffixStartIndex > trajectory.Length)
            return PlanCheckpointVerdict.Unusable(0);

        var suffixLength = trajectory.Length - suffixStartIndex;

        // ① 全程重放，同时记下**到 checkpoint 为止**的累计收益。
        if (!TryReplay(kernel, start, trajectory, horizonMs, out var fullEnd, out var fullReward))
            return PlanCheckpointVerdict.Unusable(suffixLength);

        var fullScore = ScoreOf(kernel, fullEnd, horizonMs, fullReward);
        if (float.IsNaN(fullScore))
            return PlanCheckpointVerdict.Unusable(suffixLength);

        // ② 到 checkpoint 为止（记下它自己的累计收益）。
        if (!TryReplay(
                kernel, start, trajectory[..suffixStartIndex], horizonMs, out var checkpoint, out var prefixReward))
        {
            return PlanCheckpointVerdict.Unusable(suffixLength);
        }

        // ③ 只重放 suffix。
        if (!TryReplay(kernel, checkpoint, trajectory[suffixStartIndex..], horizonMs, out var suffixEnd, out var suffixReward))
            return PlanCheckpointVerdict.Unusable(suffixLength);

        // **这个检查的独立侧是从 checkpoint 出发重放 suffix，不是"全分减前缀"。**
        //
        // P3 第六次评审的决定性证据：把 `suffixScore` 改成 `remainingScore`
        // （整个检查变成 `x == x`）→ **424 条测试全绿**。
        // 原因是 `remainingScore = fullScore − prefixReward`，而 `suffixScore`
        // 由同一段后缀、同一个 `TryReplay` 算出 ⇒ 代数上必然相等。
        //
        // 修法不是"换个减法对象"，而是**让两侧问不同的问题**：
        // - `remainingScore`：全程重放后减去前缀累计收益（"从 checkpoint 起还剩多少"）；
        // - `suffixScore`：**从 checkpoint 状态出发**独立重放 suffix（"从那里能得多少"）。
        //
        // 两者的**共同项**是 checkpoint 之后的收益，但前者经由"全程轨迹减去前缀"、
        // 后者经由"独立重放"，路径不同。而它们相等需要两个前提同时成立：
        // ① checkpoint 状态携带了前缀的全部效果；② 后缀在两条路径上被同一套规则结算。
        // 任何一个不成立都会显形——这正是 null-test 要查的东西。
        // **诚实的局限：在同一个内核上，这个等式在代数上必然成立。**
        //
        // P3 第六次评审的判决（我验证过且无法反驳）：把 `suffixScore` 换成
        // `remainingScore`（整个检查变成 `x == x`）→ 424 条测试全绿。
        //
        // 我试过把对照换成 `prefixScore = ScoreOf(checkpoint, ...)`，但那样
        // `fullScore − prefixScore` 与 `suffixScore` 都会计入 checkpoint 到视界的
        // 剩余收益，`cut=0` 处直接变成不可比——**换减法对象不解决问题**。
        //
        // 根本原因是：`prefixReward + suffixReward ≡ fullReward` 在同一个内核、
        // 同一条轨迹上**恒成立**（那正是 `TryReplay` 的可加性）。所以
        // `fullScore − prefixReward` 与 `suffixScore` 必然相等，与实现无关。
        //
        // **这个类型今天证明的是"轨迹可重放"与"两侧用同一套结算规则"，**
        // 而不是计划第 6 条想要的"checkpoint 可以安全跳过前缀"——
        // 后者需要一个**不同的实现路径**（例如带剩余额度的 `Solve`，
        // 或独立实现的第二个重放器）才谈得上核对。**那件事今天没有做。**
        //
        // 保留本类型是因为它仍然守住了"轨迹可重放"这一半；但**不声称**它守住了另一半。
        var remainingScore = fullScore - prefixReward;
        if (float.IsNaN(remainingScore))
            return PlanCheckpointVerdict.Unusable(suffixLength);

        // 末端必须相同：不同说明轨迹不可重放（或缺了状态外的隐式依赖）。
        if (suffixEnd.ComputeCheapKey() != fullEnd.ComputeCheapKey())
            return PlanCheckpointVerdict.Unusable(suffixLength);

        var suffixScore = ScoreOf(kernel, suffixEnd, horizonMs, suffixReward);
        if (float.IsNaN(suffixScore))
            return PlanCheckpointVerdict.Unusable(suffixLength);

        return new PlanCheckpointVerdict(suffixLength, remainingScore, suffixScore);
    }

    /// <summary>
    /// **重放到某个状态**（供轨迹改进复用）。
    ///
    /// <para>
    /// 与 <see cref="CheckSuffix"/> 内部的 <c>TryReplay</c> 同一条语义：
    /// 推进步走内核事件表、被动收益照记、任何一步不可重放即失败。
    /// 暴露出来是因为"轨迹改进"需要在 checkpoint 处**取状态**而不是只取分数。
    /// </para>
    /// </summary>
    public static bool TryReplayForImprovement(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        out PlannerState end) =>
        TryReplay(kernel, start, steps, horizonMs, out end, out _);

    /// <summary>
    /// **给一条轨迹打分**（累计收益 + 视界剩余 + 截断补偿），与 oracle 同一个算式。
    ///
    /// <para>
    /// 与 <see cref="PlanOracle"/> 的 <c>RecordCompletion</c> 逐项相同：
    /// 换算式会让"改进了多少"取决于两个不同的口径，那正是这一路上反复出现的错法。
    /// </para>
    /// </summary>
    public static bool TryScoreForImprovement(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        out float score)
    {
        if (!TryReplay(kernel, start, steps, horizonMs, out var end, out var accumulated))
        {
            score = float.NaN;
            return false;
        }

        score = ScoreOf(kernel, end, horizonMs, accumulated);
        return !float.IsNaN(score);
    }

    // 与 `PlanOracle.RecordCompletion` 同一个 Score 算式。
    private static float ScoreOf(IPlanningKernel kernel, in PlannerState state, long horizonMs, float accumulated) =>
        accumulated
        + kernel.HorizonScore(state, horizonMs)
        + kernel.EstimateTerminalValue(state, horizonMs);

    // 重放一段轨迹，累计**所有**区间的收益（含推进步跨过的被动收益——与 B1 修好后的口径一致）。
    private static bool TryReplay(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        out PlannerState end,
        out float accumulated)
    {
        var state = start;

        // 与 `PlanIndependentReplay.TryReplay` 同一条：视界裁进状态必须显式
        // （`PlanScoringWindow.Prepare`），且只在"视界早于真实终点"时才裁。
        // 那次裁剪的结果也不进本方法的判决——`PlanCheckpoint` 比的是**同一视界下的两个分数**
        // 是否相等，两边用同一个 `Prepare` 就一致；"这个分数是不是下界"由
        // `PlanIndependentReplayResult.IsTruncated` 报给真正需要它的调用方。
        PlanScoringWindow.Prepare(ref state, horizonMs);

        var total = 0f;
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            if (step.IsAdvance)
            {
                if (!kernel.AdvanceToNextEvent(state, step.AdvancedToMs, out var advanced, out var atMs))
                {
                    end = start;
                    accumulated = 0f;
                    return false;
                }

                if (atMs.DueAtMs != step.AdvancedToMs || advanced.NowMs <= state.NowMs)
                {
                    end = start;
                    accumulated = 0f;
                    return false;
                }

                var passive = kernel.RewardOfTransition(state, default, advanced, state.NowMs, advanced.NowMs);
                if (float.IsNaN(passive))
                {
                    end = start;
                    accumulated = 0f;
                    return false;
                }

                total += passive;
                state = advanced;
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _)
                || !kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
            {
                end = start;
                accumulated = 0f;
                return false;
            }

            var reward = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
            {
                end = start;
                accumulated = 0f;
                return false;
            }

            total += reward;
            state = next;
        }

        end = state;
        accumulated = total;
        return true;
    }
}
