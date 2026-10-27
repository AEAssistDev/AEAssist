namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **离线教师**：用高预算搜索在一个状态上生成 <c>ReturnToGo</c> 标签与可执行轨迹。
///
/// <para>
/// 计划里这个模块的职责是"高预算联合搜索、轨迹改进与标签生成"，禁止事项是
/// "**不声称教师值就是 V\***"。本类型逐条对应：
/// </para>
/// <list type="bullet">
/// <item><description><b>标签与轨迹一起给</b>：只有数值没有轨迹的标签无法复核，
/// 也无法做"从这条轨迹重放能不能复现这个分数"的 null-test；</description></item>
/// <item><description><b>可信度随标签走</b>（<see cref="PlanTeacherConfidence"/>）：
/// 截断过的搜索只报 `BudgetLimited`，绝不冒充 `Proven`；</description></item>
/// <item><description><b>不声称是 V\*</b>：即使 `Proven`，那也只是"在**本内核的模型**下、
/// **本视界内**的最优"，而模型本身有误差。这一点写在类型上，
/// 因为"教师值"这个名字天生诱导人把它当真理。</description></item>
/// </list>
/// <para>
/// <b>它复用 <see cref="PlanOracle"/> 而不是另写一套搜索</b>：那个 oracle 已经有
/// 三态纪律、上限可观测、`OptimalityProven` 的完整判据。教师层如果自己再写一份搜索，
/// 就会出现"两个搜索对最优性有两种理解"——而那正是契约禁止的第二份真相。
/// </para>
/// </summary>
public static class PlanTeacher
{
    /// <summary>
    /// 在一个状态上生成教师标签。
    /// </summary>
    /// <param name="kernel">内核（教师与学生在同一个模型下工作）。</param>
    /// <param name="state">被标注的状态。</param>
    /// <param name="horizonMs">从此刻起算的视界。</param>
    /// <param name="limits">高预算上限（教师比在线规划器有更多预算，但仍是有限的）。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    public static PlanTeacherLabel Label(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var key = state.ComputeCheapKey();
        var result = PlanOracle.Solve(kernel, state, horizonMs, limits, candidateBuffer);

        // 只有 Feasible 才有标签可言。其余两态都**不是**"未来收益是零"：
        // 一个是"我没找到"（预算耗尽），一个是"证明不存在"（不可行）。
        // 给它们填 0 是这一整轮反复禁止的那个错。
        if (result.Status != PlanResultStatus.Feasible || !result.Reward.HasScore)
            return PlanTeacherLabel.Unusable(key, state.NowMs);

        var steps = result.Steps.ToArray();
        var confidence = result.OptimalityProven
            ? PlanTeacherConfidence.Proven
            : PlanTeacherConfidence.BudgetLimited;

        return new PlanTeacherLabel(
            StateKey: key,
            AtMs: state.NowMs,
            ReturnToGo: result.Reward.Score,
            Confidence: confidence,
            ExpandedNodes: result.Statistics.ExpandedNodes,
            StepCount: steps.Length);
    }

    /// <summary>
    /// 在一批状态上生成标签，返回**实际产出**的条数。
    ///
    /// <para>
    /// 不可用的标签也写进 <paramref name="destination"/>（值 <see cref="PlanTeacherLabel.Unusable"/>）：
    /// 静默丢弃会让"这批状态里有 40% 标不出来"这件事消失，
    /// 而那正是调用方最该知道的信息。调用方用 <see cref="PlanTeacherLabel.IsUsable"/> 过滤。
    /// </para>
    /// </summary>
    public static int LabelAll(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> states,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        Span<PlanTeacherLabel> destination)
    {
        var count = Math.Min(states.Length, destination.Length);
        for (var index = 0; index < count; index++)
            destination[index] = Label(kernel, states[index], horizonMs, limits, candidateBuffer);

        return count;
    }

    /// <summary>
    /// **null-test**：把教师给出的轨迹从起点重放，检查它的分数是否与标签一致。
    ///
    /// <para>
    /// 计划里的"checkpoint suffix 与从头重放做 null-test 后再用于提速"说的就是这件事：
    /// 一条标签只有在**它的轨迹能重放出同一个分数**时才算可信。
    /// 不一致说明标注与执行用了不同的口径（或轨迹本身不可执行），
    /// 而那种分叉在读数上只表现为"学生学不好"。
    /// </para>
    /// <para>
    /// <b>返回重放分数与标签的差（标签 − 重放）</b>；标签不可用或轨迹不可执行时返回 <c>NaN</c>。
    /// 判据交给调用方：`|差| ≤ 容差` 才算这条标签通过。
    /// </para>
    /// </summary>
    public static float ReplayResidual(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> trajectory,
        in PlanTeacherLabel label,
        long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (!label.IsUsable)
            return float.NaN;

        var state = start;
        var cumulative = 0f;
        for (var index = 0; index < trajectory.Length; index++)
        {
            var step = trajectory[index];

            if (step.IsAdvance)
            {
                var to = step.AdvancedToMs;
                if (to <= state.NowMs)
                    return float.NaN;
                state.AdvanceTo(to);
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _))
                return float.NaN;
            if (!kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
                return float.NaN;

            var reward = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                return float.NaN;

            cumulative += reward;
            state = next;
        }

        // 与 oracle 同一个 Score 算式：累计收益 + 视界剩余收益 + 截断补偿。
        var replayed = cumulative
            + kernel.HorizonScore(state, horizonMs)
            + kernel.EstimateTerminalValue(state, horizonMs);

        if (float.IsNaN(replayed))
            return float.NaN;

        return label.ReturnToGo - replayed;
    }
}
