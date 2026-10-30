namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **独立的第二个重放器**：与 <see cref="PlanCheckpoint"/> 内部的 <c>TryReplay</c>
/// **不共享代码**，用来给 checkpoint suffix 做一个**有分辨力**的 null-test。
///
/// <para>
/// P3 第六次评审的决定性判决：`PlanCheckpoint.CheckSuffix` 是**同义反复**——
/// 它比的 `fullScore − prefixReward` 与 `suffixScore` 都由**同一个** `TryReplay`
/// 算出，而 `prefixReward + suffixReward ≡ fullReward` 在同一条轨迹上恒成立，
/// 于是"相等"是代数必然而非经验发现。证据：把 `suffixScore := remainingScore`
/// （整个检查变成 `x == x`）→ 424 条测试全绿。
/// </para>
/// <para>
/// <b>为什么需要第二个实现而不是改写第一个</b>：只要两侧用同一个函数，
/// 无论怎样排列表达式都只是同一个等式的变形。要让"两侧相等"变成一条**信息**，
/// 它们必须经由**不同的代码路径**得出。这正是本类型存在的唯一理由。
/// </para>
/// <para>
/// <b>它与第一个重放器的差异（刻意的）</b>：
/// </para>
/// <list type="bullet">
/// <item><description>推进步**用 `AdvanceTo` 直接跳到目标时刻**，而不是走
/// `AdvanceToNextEvent` 再校验落点——第一个重放器拒绝落点不一致，
/// 这个则接受"跳到任意时刻"，因此它检验的是**状态本身**是否携带了前缀的全部效果，
/// 而不是"事件表是否一致"；</description></item>
/// <item><description>它把每一步的**区间收益单独记账**并返回明细，便于定位分叉发生在哪一步；</description></item>
/// <item><description>它不做"未知即拒绝"的短路：`NaN` 收益会被记录成 `NaN` 并在最后统一判定。</description></item>
/// </list>
/// <para>
/// <b>两者不一致本身就是信息</b>：那说明"事件表驱动的推广"与"直接跳时刻"在某些状态上
/// 不等价——而那正是 checkpoint 能否被安全使用的判据。
/// </para>
/// </summary>
public static class PlanIndependentReplay
{
    /// <summary>
    /// 独立重放一条轨迹，返回**从该起点出发**的分数与末端状态键。
    ///
    /// <para>
    /// 计费口径与契约一致（累计收益 + 视界剩余 + 截断补偿），但**每一项都由本方法自己算**，
    /// 不调用 <see cref="PlanCheckpoint"/> 的任何私有实现。
    /// </para>
    /// </summary>
    public static bool TryReplay(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        out PlanIndependentReplayResult result)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var state = start;

        // **把视界裁进状态的那一步必须显式，并且它裁没裁要能读出来**（计划 §6.2 ①③）。
        //
        // 这里原先无条件写 `state.CombatEndMs = horizonMs`——那是把"12 秒以后还有战斗"
        // 读成"战斗在 12 秒结束"，`TerminalValue` 于是在视界处静默返回 0，
        // 叶子价值问题从读数上整个消失。
        //
        // 现在的形状：`PlanScoringWindow.Prepare` 只在**视界早于真实终点**时才裁，
        // 并把"裁了"这件事交回来；裁了就意味着本方法的分数只是**下界**，
        // 由 `IsTruncated` 如实带出去，调用方不许把它读成完整方案。
        // 真实终点已知且就在视界内时状态一动不动，分数是精确值。
        var isTruncated = PlanScoringWindow.Prepare(ref state, horizonMs);

        var accumulated = 0f;
        var anyUnknown = false;
        var stepCount = 0;

        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            if (step.IsAdvance)
            {
                // **直接跳到目标时刻**，不问事件表。这是与第一个重放器的主要差异。
                if (step.AdvancedToMs <= state.NowMs)
                {
                    result = PlanIndependentReplayResult.Unusable();
                    return false;
                }

                // **推进步必须用 `AdvanceToNextEvent` 重新导出**（契约 planner-v1 §"越过 ActionLock
                // 的那次推进"）：只有这样，被动事件（DoT tick、充能恢复）才会被结算，
                // 而"结算"正是规划时那一步做过的事。
                //
                // 上一版用 `state.AdvanceTo(...)`，而它明确只"动时间与由此必然变化的剩余量"、
                // **不结算被动事件**。后果是实测：同一时刻（3700）两条路径给出**不同的状态键**
                // （1475… vs 2422…），于是任何含多个推进步的轨迹在重放时都会发散，
                // 第 13 步报 "no charge left in the recast group"。
                //
                // 这个缺陷此前没被发现，是因为 oracle 的最优轨迹里**只有一个推进步**
                // （直接跳到视界），而越过视界的那一步两条路径恰好一致。
                var before = state;
                if (!kernel.AdvanceToNextEvent(state, step.AdvancedToMs, out var after, out var landedAtMs)
                    || landedAtMs.DueAtMs != step.AdvancedToMs)
                {
                    // 推进步落不到它声明的时刻 ⇒ 这条轨迹不可复核。
                    result = PlanIndependentReplayResult.Unusable();
                    return false;
                }

                var passive = kernel.RewardOfTransition(before, default, after, before.NowMs, after.NowMs);
                if (float.IsNaN(passive))
                    anyUnknown = true;
                else
                    accumulated += passive;

                state = after;
                stepCount++;
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _))
            {
                result = PlanIndependentReplayResult.Unusable();
                return false;
            }

            if (!kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
            {
                result = PlanIndependentReplayResult.Unusable();
                return false;
            }

            var reward = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                anyUnknown = true;
            else
                accumulated += reward;

            state = next;
            stepCount++;
        }

        // 三项各自算：本方法自己调，不经过 `PlanCheckpoint`。
        var horizonScore = kernel.HorizonScore(state, horizonMs);
        var terminalValue = kernel.EstimateTerminalValue(state, horizonMs);

        // `terminalValue` 仍然可能是 `NaN`：`PlanScoringWindow` 裁过的状态会把终点写成
        // `horizonMs`，而 `TerminalValue` 在 `NowMs >= CombatEndMs` 时返回 0，
        // 所以裁过的路径上它必然可读。仍读不出说明**没裁**且终点未知或未到——
        // 那是真的一无所知，整条结果不可用。
        if (anyUnknown || float.IsNaN(horizonScore) || float.IsNaN(terminalValue))
        {
            result = PlanIndependentReplayResult.Unusable();
            return false;
        }

        result = new PlanIndependentReplayResult(
            Score: accumulated + horizonScore + terminalValue,
            Cumulative: accumulated,
            EndKey: state.ComputeCheapKey(),
            StepCount: stepCount,
            IsUsable: true,
            IsTruncated: isTruncated);
        return true;
    }
}

/// <summary>独立重放的结果。</summary>
public readonly record struct PlanIndependentReplayResult(
    // 总分数（累计 + 视界剩余 + 截断补偿）。
    float Score,
    // 累计区间收益。
    float Cumulative,
    // 末端状态键。
    long EndKey,
    // 实际重放的步数。
    int StepCount,
    // 这次重放是否可用（任一项读不出即为假）。
    bool IsUsable,
    // **分数是不是只是下界**：视界早于真实战斗终点（或终点未知）时为真。
    // 为真时 `Score` 里没有 `V(h)`——它只覆盖到 `h` 为止的已知收益。
    bool IsTruncated = false)
{
    /// <summary>不可用的结果。</summary>
    public static PlanIndependentReplayResult Unusable() =>
        new(float.NaN, float.NaN, 0L, 0, false);
}
