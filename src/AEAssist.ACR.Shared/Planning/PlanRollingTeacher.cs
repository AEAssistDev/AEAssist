namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **跨周期高预算搜索**：把长视界切成若干段，每段做一次完整搜索，末端状态接下一段。
///
/// <para>
/// 计划要求教师"跨周期、高预算、包含 GCD/oGCD/等待/目标/机制义务的联合搜索"。
/// 而完整 oracle 的实测代价是**指数级的**：h=1800 需 150 244 节点 / 574 ms，
/// h=2400 需 400 万节点 / 25.9 秒，h=3000 直接撞 400 万预算。
/// 也就是说"把视界拉到两个爆发周期"这件事**不可能**靠一次搜索做到。
/// </para>
/// <para>
/// <b>滚动分段是这件事的工程解</b>：每段的搜索规模与段长同阶（而不是与总长同阶），
/// 于是 N 段的代价是 N × 单段代价，而单段代价可控。
/// </para>
/// <para>
/// <b>但它不是免费的最优性。</b> 分段搜索得到的是"每段贪心最优"的**拼接**，
/// 而整体最优可能需要"这一段故意差一点、下一段赚回来"。所以：
/// </para>
/// <list type="bullet">
/// <item><description>跨段结果的可信度**最高只能到 `BudgetLimited`**——
/// 即使每段都自证最优，拼接也不自证整体最优；</description></item>
/// <item><description>除非只有一段（那样它就是普通 oracle 搜索，可信度照旧）。</description></item>
/// </list>
/// <para>
/// 这条限制写进代码而不是留给调用方猜，因为"每段都 Proven 所以整体也 Proven"
/// 是一个很自然、也很错的推断。
/// </para>
/// </summary>
public static class PlanRollingTeacher
{
    /// <summary>
    /// 滚动分段搜索，返回**拼接后的完整轨迹**与可信度。
    ///
    /// <para>
    /// 每段从当前状态出发、跑 <paramref name="segmentHorizonMs"/> 的 oracle 搜索，
    /// 取它的轨迹与本段末端状态；下一段从那里继续。任何一段找不到可行解就停，
    /// 已走完的段**仍然返回**（它们是真实可执行的），但整份结果标 `BudgetLimited`。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="start">起点。</param>
    /// <param name="segmentHorizonMs">每段的视界（不是总视界）。</param>
    /// <param name="segmentCount">最多几段。</param>
    /// <param name="limits">每段的上限。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    /// <param name="trajectory">输出：拼接后的轨迹。</param>
    public static PlanTeacherLabel LabelRolling(
        IPlanningKernel kernel,
        in PlannerState start,
        long segmentHorizonMs,
        int segmentCount,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        Span<PlanStep> trajectory)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var key = start.ComputeCheapKey();
        if (segmentHorizonMs <= 0 || segmentCount <= 0 || trajectory.IsEmpty)
            return PlanTeacherLabel.Unusable(key, start.NowMs);

        // **每段的搜索终点 = 本段视界，而"是否走到真实终局"另判。**
        //
        // 这两件事必须分开，而不是像旧实现那样合成一句 `state.CombatEndMs = horizon`：
        //
        // · **搜索**要一个与段长同阶的终点，否则 `PlanOracle.Solve` 的末端估值在段末
        //   不可读（`CombatEndMs` 是 60 000、段末才 1 200）⇒ `rtt=NaN` ⇒ 整条标签不可用。
        //   这是 `Solve` 内部 `HorizonOf` 已经在做的事：它把**副本**的 `CombatEndMs`
        //   收成 `min(CombatEndMs, horizon)`。所以旧实现在外面再钉一次是重复的。
        //
        // · **终止档**要问的是"这条轨迹还有没有未来"。旧实现把 `CombatEndMs` 钉在段末，
        //   于是每一段都被读成"战斗在段末结束"，`HorizonReached` 这一档永远不可达——
        //   一份只滚了三段的标签因此能自称完整回报。计划 §4.2 第 1 条正是禁止这个：
        //   **固定真实 `CombatEndMs`，滚动只改搜索视界**。
        //
        // 所以这里不再改 `state.CombatEndMs`，而把"本段终点是否覆盖真实战斗终点"
        // 作为一个显式输入交给判据。见下面的 `Classify` 调用。
        var state = start;
        var written = 0;

        var cumulative = 0f;
        var expanded = 0;
        var allProven = true;
        var anyFeasible = false;
        // **段边界不是终止档。**
        //
        // 旧实现把每一段的 `Classify` 结果逐段 `Combine`。而除最后一段之外，
        // 每一段的"窗口到期"都只是**内部的接缝**——下一段立刻从那里接着走。
        // 把它们当成截断，会让一条真的滚到战斗终点的轨迹永远报 `HorizonReached`，
        // 于是"完整回报"这一档在滚动路径上**结构上不可达**。
        //
        // 正确的分法是把两种截断拆开：
        // · **搜索侧**（预算用完 / 步数封顶 / 信息缺失）：任何一段发生都污染其后的每一段，
        //   必须一路带下来；
        // · **窗口侧**（`HorizonReached`）：只有**最后执行的那一段**说的话才算数。
        var searchTruncation = PlanEpisodeTermination.Unknown;
        var lastWindowTermination = PlanEpisodeTermination.Unknown;

        for (var segment = 0; segment < segmentCount; segment++)
        {
            var horizon = state.NowMs + segmentHorizonMs;

            var segmentStart = state;
            var result = PlanOracle.Solve(kernel, state, horizon, limits, candidateBuffer);
            expanded += result.Statistics.ExpandedNodes;

            var segmentTermination = PlanEpisodeTerminations.Classify(
                segmentStart, horizon, result.OracleStatistics);
            // 搜索侧的截断一律带下来；窗口侧只保留最后一段说的那句（见循环前的注释）。
            if (segmentTermination.IsTruncated()
                && segmentTermination != PlanEpisodeTermination.HorizonReached)
            {
                searchTruncation = searchTruncation == PlanEpisodeTermination.Unknown
                    ? segmentTermination
                    : searchTruncation.Combine(segmentTermination);
            }

            lastWindowTermination = segmentTermination;

            if (result.Status != PlanResultStatus.Feasible || !result.Reward.HasScore)
            {
                if (Environment.GetEnvironmentVariable("AE4_ROLL_PROBE") is { Length: > 0 })
                {
                    var evidence = result.Evidence.IsEmpty
                        ? "none"
                        : string.Join(',', result.Evidence.Span.ToArray().Select(static item => item.Kind.ToString()));
                    Console.WriteLine(
                        $"roll-probe: seg={segment} break=infeasible status={result.Status} "
                        + $"hasScore={result.Reward.HasScore} evidence={evidence} now={state.NowMs}");
                }

                break;
            }

            anyFeasible = true;
            allProven &= result.OptimalityProven;

            var steps = result.Steps.Span;

            // **缓冲放不下的那一段不写、也不记账。**
            //
            // 评审 B7：原来是"先 (写不下就少写)，再用**完整** `steps` 重放并累加整段收益"。
            // 后果是标签的 `ReturnToGo` 含了轨迹里不存在的步——实测
            // `trajectory.Length=1`、段长 5 000（每段 2 步）⇒ `StepCount=1` 但 `rtt=200`
            // （两步的收益），`ReplayResidual` 残差 100；单段情形还会报 `Proven`，
            // 即"自证最优却交付不了自己的轨迹"。
            //
            // 正确处置：放不下就**在这一段之前停下**——已写进去的那部分是自洽的，
            // 而没有写进去的收益不许出现在标签里。
            if (steps.Length > trajectory.Length - written)
            {
                if (Environment.GetEnvironmentVariable("AE4_ROLL_PROBE") is { Length: > 0 })
                    Console.WriteLine($"roll-probe: seg={segment} break=buffer steps={steps.Length} written={written} cap={trajectory.Length}");
                break;
            }

            var replayFrom = state;
            for (var index = 0; index < steps.Length; index++)
                trajectory[written++] = steps[index];

            // 末端状态：把这一段的轨迹在**同一个起点**上重放一遍。
            //
            // 为什么不直接用 oracle 内部的末端状态：那个状态不在结果物上（`PlanResult`
            // 只带步与收益）。重放是**可复核的**——它与 `PlanTeacher.ReplayResidual`
            // 走同一条路，于是"分段拼接"与"null-test"共用一套语义，不会分叉。
            if (!TryReplay(kernel, replayFrom, steps, out var advanced, out var segmentReward))
            {
                if (Environment.GetEnvironmentVariable("AE4_ROLL_PROBE") is { Length: > 0 })
                    Console.WriteLine($"roll-probe: seg={segment} break=replay steps={steps.Length}");
                break;
            }

            cumulative += segmentReward;
            state = advanced;
        }

        if (!anyFeasible)
            return PlanTeacherLabel.Unusable(key, start.NowMs);

        // **跨段拼接不声称整体最优**：只有单段时才沿用那段的自证结果。
        var confidence = segmentCount == 1 && allProven
            ? PlanTeacherConfidence.Proven
            : PlanTeacherConfidence.BudgetLimited;

        // **整条标签的终止档 = 搜索侧截断（若有）优先，否则取最后一段的窗口判读。**
        //
        // 搜索侧一旦发生，其后的每一段都建立在一条没搜完的末端上，那句话必须一路带下来；
        // 而窗口侧只有最后执行的那一段才代表"这条轨迹停在哪"。取前者时用它，
        // 否则用后者——两者都不是 `Unknown`（至少执行过一段）。
        var termination = searchTruncation != PlanEpisodeTermination.Unknown
            ? searchTruncation
            : lastWindowTermination;

        return new PlanTeacherLabel(
            StateKey: key,
            AtMs: start.NowMs,
            // **`ReturnToGo` 是"到真实终局的完整回报"，不是"估值分量非零"。**
            //
            // 旧式子是 `cumulative + HorizonScore(state, 起点+总长) + EstimateTerminalValue(同)`：
            // 末端通常还没走到那个时刻，于是两项要么为 0、要么 `NaN`。
            // 而从计划 §2.4 起，这两项**本来就该是 0**——走到真实终局之后没有未来，
            // `V(终局) = 0` 是正确答案，不是读不出。所以"累计 + 两项"就是完整回报，
            // 不需要额外的补偿项去凑一个更大的数。
            //
            // 还保留那两项的唯一理由是**截断**：一段只滚到窗口末尾的标签，
            // 它的末端确实还有未来，而本模型读不出那个未来（`TerminalValue = NaN`）；
            // 那时公式如实给出 `NaN`，标签变成 `Unusable`——那比拿累计奖励冒充
            // 完整回报诚实。真终局那一支两项为 0，数值等于累计奖励，那是对的。
            ReturnToGo: RollingReturnToGo(kernel, state, start, segmentHorizonMs, segmentCount, cumulative),
            Confidence: confidence,
            ExpandedNodes: expanded,
            StepCount: written)
        {
            // **`IsValueEstimate` 由合并后的终止档判定。**
            //
            // 上一版这里传的是"累计 + 两个估值分量"，判据本身是"两项之和非零"——
            // 于是"滚到真实终局、两项恰好为 0"这一支被判成"不是完整回报"，
            // 而那恰恰是唯一正确的完整回报。判据换成来源式之后，这里只需要交出
            // 合并后的终止档（`Combine` 已经保证"只要有一段截断就不算完整"）。
            IsValueEstimate = PlanTeacherLabel.ComputeIsValueEstimate(
                RollingReturnToGo(kernel, state, start, segmentHorizonMs, segmentCount, cumulative),
                termination),

            // 滚动教师同样把**自己那条**轨迹带走（评审 P3-1 的同一个缺陷）。
            Trajectory = trajectory[..written].ToArray(),

            // **跨段拼接的终止档是逐段合并出来的**（取更不可信的那一档）。
            // 只看最后一段会让"中间某段被剪过枝"这件事消失，
            // 而它之后的每一段都建立在一条没搜完的末端上。
            Termination = termination,

            // **滚动不是多次独立续跑**：段与段是串起来的（后一段从上一段末端继续），
            // 所以它算一次 rollout，方差按定义估不出。把它记成 N 会让下游以为
            // 这些段是同一状态上的平行抽样，而它们根本不是。
            RolloutCount = 1,
            ReturnToGoVariance = float.NaN
        };
    }

    /// <summary>
    /// 滚动标签的回报值：**真的走到终局时**是完整回报；**截断时**只是已经赚到的那些。
    ///
    /// <para>
    /// 三支，分得很清楚：
    /// </para>
    /// <list type="number">
    /// <item><description>末端读得出（<see cref="IPlanningKernel.EstimateTerminalValue"/> 不是
    /// <c>NaN</c>）⇒ 累计 + 视界剩余 + 末端，这是完整回报；走到真实终局时后两项都是 0，
    /// 于是它逐位等于累计奖励——**那是正确答案**，不是缺陷；</description></item>
    /// <item><description>末端读不出（截断）⇒ **只报已经赚到的累计奖励**，不补一个凑出来的尾值。
    /// 那一支的 <see cref="PlanTeacherLabel.IsValueEstimate"/> 由终止档判成 <c>false</c>，
    /// 下游因此知道"这个数不是完整回报"；</description></item>
    /// <item><description>累计本身读不出 ⇒ <c>NaN</c>，整条标签如实变成不可用。</description></item>
    /// </list>
    /// </summary>
    private static float RollingReturnToGo(
        IPlanningKernel kernel,
        in PlannerState end,
        in PlannerState start,
        long segmentHorizonMs,
        int segmentCount,
        float cumulative)
    {
        if (float.IsNaN(cumulative))
            return float.NaN;

        var horizon = start.NowMs + segmentHorizonMs * segmentCount;
        var terminal = kernel.EstimateTerminalValue(end, horizon);

        // 读不出末端 ⇒ 这段之后还有未来，而本模型不提供那个值。
        // **不补 0、不补外推**：报已经赚到的那些，让终止档去说明它不完整。
        if (float.IsNaN(terminal))
            return cumulative;

        var horizonScore = kernel.HorizonScore(end, horizon);
        return float.IsNaN(horizonScore) ? float.NaN : cumulative + horizonScore + terminal;
    }

    // 在同一个起点上重放一段轨迹，得到末端状态与这段的累计收益。
    private static bool TryReplay(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        out PlannerState end,
        out float reward)
    {
        var state = start;
        var sum = 0f;
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            if (step.IsAdvance)
            {
                if (step.AdvancedToMs <= state.NowMs)
                {
                    end = start;
                    reward = 0f;
                    return false;
                }

                // **推进步必须走内核事件表，不能直接跳时刻。**
                //
                // P3 终评：`PlanTeacher.ReplayResidual` 已改成走
                // `kernel.AdvanceToNextEvent`（按到期切段、逐段结算），而这里仍是
                // `PlannerState.AdvanceTo`（只搬时刻）。两条路径对**复唱组结算**不同
                // （评审实测 `chargesKernel=24 / chargesPlain=23`），
                // 而 `PlanRollingTeacherTests` 的注释说两者"共用一套语义"——**与代码相反**。
                //
                // 判据用 `atMs.DueAtMs`：轨迹记的是"我要到哪一刻"，内核解出的是
                // "下一个事件在哪一刻"。不等 ⇒ 世界变了 ⇒ 这条轨迹不可重放。
                if (!kernel.AdvanceToNextEvent(state, step.AdvancedToMs, out var advanced, out var atMs))
                {
                    end = start;
                    reward = 0f;
                    return false;
                }

                if (atMs.DueAtMs != step.AdvancedToMs || advanced.NowMs <= state.NowMs)
                {
                    end = start;
                    reward = 0f;
                    return false;
                }

                state = advanced;
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _)
                || !kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
            {
                end = start;
                reward = 0f;
                return false;
            }

            var r = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(r))
            {
                end = start;
                reward = 0f;
                return false;
            }

            sum += r;
            state = next;
        }

        end = state;
        reward = sum;
        return true;
    }
}
