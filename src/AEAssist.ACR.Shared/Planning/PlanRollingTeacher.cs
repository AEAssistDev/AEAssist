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

        var state = start;
        var written = 0;

        // **每段的战斗终点必须与那一段的视界对齐**——与 `PlanOracle.Solve` 同一条。
        //
        // 不对齐的话：`CreateStart` 的 `CombatEndMs` 是构造内核时的视界（30 000），
        // 而每段只跑 `segmentHorizonMs`（600~1500），于是段末 `NowMs < CombatEndMs`
        // ⇒ `EstimateTerminalValue` 返回 `NaN` ⇒ 整条标签 `rtt=NaN` ⇒ `IsUsable=false`。
        // 实测：对齐前 `steps=6/12/18` 但 `rtt=NaN`。
        var cumulative = 0f;
        var expanded = 0;
        var allProven = true;
        var anyFeasible = false;
        // **滚动的终止档要逐段合并，不能只看最后一段。**
        //
        // 中间某一段被上限剪过枝，它之后的每一段都建立在一条"没搜完"的末端上；
        // 只报最后一段的读数会让整份标签看起来干净。
        var termination = PlanEpisodeTermination.Unknown;
        var firstSegment = true;

        for (var segment = 0; segment < segmentCount; segment++)
        {
            var horizon = state.NowMs + segmentHorizonMs;

            // **每一段都要重设战斗终点。**
            //
            // P3 终评 N3：原实现只在第一段之前钉了一次 `CombatEndMs`。于是第二段
            // 一进 `PlanOracle.Solve`，`IsTerminal` 立刻为真 ⇒ 返回
            // `Infeasible(WindowTooShort)` ⇒ **真实域与玩具域都只跑 1 段**。
            // 实测 `n=1/2/5/20` 读数完全相同——那个"多段"从来没发生过。
            // **直接设成本段视界，不能用 `HorizonOf`（它取"较**小**"的那个）。**
            //
            // `HorizonOf(requested)` = `min(CombatEndMs, requested)`——那是给
            // "战斗有个已知的更早终点"用的。而滚动语义要的是"本段终点就是本段视界"。
            // 用 `HorizonOf` 会让第 2 段拿到第 1 段的终点 ⇒ 视界等于起点 ⇒ 立刻
            // `IsTerminal` ⇒ **只跑 1 段**（实测 n=1/2/5 步数全是 4）。
            // **本段的终止档要用钉终点之前的那份状态判。**
            //
            // 下一行把 `CombatEndMs` 钉在了段视界上（为了让段末估值可读）。
            // 而"这一段本来就短于整场战斗"正是要记的事实——用钉过的状态去判，
            // 每一段都会读成"战斗在段末结束"，`HorizonReached` 这一档永远不可达。
            var segmentStart = state;
            state.CombatEndMs = horizon;
            var result = PlanOracle.Solve(kernel, state, horizon, limits, candidateBuffer);
            expanded += result.Statistics.ExpandedNodes;

            var segmentTermination = PlanEpisodeTerminations.Classify(
                segmentStart, horizon, result.OracleStatistics);
            termination = firstSegment ? segmentTermination : termination.Combine(segmentTermination);
            firstSegment = false;

            if (result.Status != PlanResultStatus.Feasible || !result.Reward.HasScore)
                break;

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
                break;

            var replayFrom = state;
            for (var index = 0; index < steps.Length; index++)
                trajectory[written++] = steps[index];

            // 末端状态：把这一段的轨迹在**同一个起点**上重放一遍。
            //
            // 为什么不直接用 oracle 内部的末端状态：那个状态不在结果物上（`PlanResult`
            // 只带步与收益）。重放是**可复核的**——它与 `PlanTeacher.ReplayResidual`
            // 走同一条路，于是"分段拼接"与"null-test"共用一套语义，不会分叉。
            if (!TryReplay(kernel, replayFrom, steps, out var advanced, out var segmentReward))
                break;

            cumulative += segmentReward;
            state = advanced;
        }

        if (!anyFeasible)
            return PlanTeacherLabel.Unusable(key, start.NowMs);

        // **跨段拼接不声称整体最优**：只有单段时才沿用那段的自证结果。
        var confidence = segmentCount == 1 && allProven
            ? PlanTeacherConfidence.Proven
            : PlanTeacherConfidence.BudgetLimited;

        return new PlanTeacherLabel(
            StateKey: key,
            AtMs: start.NowMs,
            // **视界必须从"起点"算，不能从"当前末端"再加满总长。**
            //
            // 我最初写的是 `state.NowMs + segmentHorizonMs * segmentCount`——那是把
            // "走到哪里了"又当成了"还剩多少"来用，于是实际视界是**两倍多**。
            // 而 `PlanTeacher.ReplayResidual` 用的是调用方给的视界（正常就是
            // `start.NowMs + 总长`）。两者不同 ⇒ null-test 会把一份**本身自洽**的标签
            // 报成不一致，而那种红看起来像"轨迹不可重放"。
            //
            // 正确口径与单段搜索一致：视界是**起点 + 总长**，与走到哪里无关。

            // **视界必须与末端状态自洽**：原式用"起点 + 总长"，但实际末端常常还没走到那里，
            // 于是 `HorizonScore(非末端, 更远视界)` 返回 `NaN` ⇒ 整条标签 `rtt=NaN`。
            // 取实际末端作为估值视界；`cumulative` 仍是这条轨迹真实赚到的收益。
            // **`ReturnToGo` 必须是价值估计，不能退化成 `cumulative`。**
            //
            // P3 终评 N2/N4：原式是 `cumulative + HorizonScore(state, state.NowMs)
            // + EstimateTerminalValue(state, state.NowMs)`——而两项按定义恒为 0
            // （`NowMs >= NowMs` 恒真；`CombatEndMs` 被自己钉在段末）。
            // 于是 `ReturnToGo` **逐位等于 `cumulative`**：那不是价值估计，是轨迹的
            // 累计奖励。而"用累计奖励冒充 ReturnToGo"正是 P0/P1 明禁的替代量，
            // 只是从"填 0"换成"用恒等式压成 0"，症状一样（`HasScore` 真、下游看不出异常）。
            //
            // 正确口径：用**调用方给的真实总视界**估值。滚动的总视界是
            // `start.NowMs + segmentHorizonMs * segmentCount`。
            // 若末端还没走到那里，内核会返回 `NaN` ⇒ 那份标签如实变成 `Unusable`，
            // 而不是拿一个恒等式冒充估值。
            // **`ReturnToGo` 在真实域上仍然逐位等于 `cumulative`——这是如实登记的未达成。**
            //
            // P3 第三次评审 B2：我上一轮把公式换成"起点 + 总长"估值，只修了**形状**。
            // 真实域实测：
            //   `HorizonScore(end, end)` = 0   （按定义 `NowMs >= NowMs`，恒 0）
            //   `TerminalValue(end, end)` = NaN（战斗终点 60 000，末端才 2 000）
            // 于是 `rtt - cumulative` **恒为 0**（实测 n=1/2/3/5 → 660/1300/1480/2060）。
            //
            // **这不是估值，是轨迹的累计奖励。** 能读出 `TerminalValue` 的唯一办法是
            // 把 `CombatEndMs` 钉在末端——而那是"我把终点定在脚下"，不是"确实没有未来"。
            // 精确的 V 要解整个 MDP，`BardRewardModel` 的既定立场就是不提供。
            //
            // 所以这里**不假装**它是价值估计：公式保持 `cumulative + 可读的两项`（今天两项为 0），
            // 并在 `PlanTeacherLabel` 上暴露 `IsValueEstimate` 让下游能分辨。
            ReturnToGo: cumulative
                + kernel.HorizonScore(state, start.NowMs + segmentHorizonMs * segmentCount)
                + kernel.EstimateTerminalValue(state, start.NowMs + segmentHorizonMs * segmentCount),
            Confidence: confidence,
            ExpandedNodes: expanded,
            StepCount: written)
        {
            // **`IsValueEstimate` 也走计算判据，不硬编码。**
            //
            // P3 第五次评审 M4：上一版这里写死 `false`，绕过了
            // `PlanTeacherLabel.ComputeIsValueEstimate`。今天它对（本标签的
            // `ReturnToGo` 确实等于 `cumulative`），但将来若估值分量变成非零，
            // 硬编码会**反向谎报**。声明式布尔永远可能说谎，而"估值为 0"是可核对的事实。
            IsValueEstimate = PlanTeacherLabel.ComputeIsValueEstimate(
                cumulativeReward: cumulative,
                horizonScore: kernel.HorizonScore(state, start.NowMs + segmentHorizonMs * segmentCount),
                terminalValue: kernel.EstimateTerminalValue(state, start.NowMs + segmentHorizonMs * segmentCount)),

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
