using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **P0.5 累计对账**：把一条**整轨迹**的三段拆账累起来，逐步与内核自己的
/// <see cref="IPlanningKernel.RewardOfTransition"/> 对齐，最后要求
/// <c>direct + dot + party + 未归因 == 内核总数</c>，且**未归因逐位为 0**。
///
/// <para>
/// 与 P1.4 那版的区别就是这个"累计"。单段对账（<see cref="PlanRewardSplit"/>）有一个致命盲区：
/// **每一段都对得上，加起来仍然可能对不上**。区间端点算错一次（把
/// <c>[生效时刻, 父 + 6 秒)</c> 与续跑的首段重叠），单段等式照样成立，总数却多记了一笔——
/// P2.2 实测到的"教师值低于贪心续跑"正是这么来的。所以判据必须挪到总数上。
/// </para>
/// <para>
/// <b>两条轨迹各跑一遍，因为它们的错法不同。</b>
/// oracle 轨迹是"搜索走的路"，贪心轨迹是"生产每帧真走的路"。
/// 前者检验搜索记账与拆账是不是同一笔；后者检验**策略真的跑起来时**每一笔是否也对得上。
/// 只查一条，另一条的错误仍然要等到 P1 做反事实时才暴露。
/// </para>
/// <para>
/// <b>四个数并排的那部分保留下来</b>（标签值 / 特征行 / 线上估值 / 搜索分数）：
/// 它们回答四个不同的问题，相等反而是错的。这一段是 P1.4 的读数，不是本命令的判据。
/// </para>
/// </summary>
internal static class ReconcileCommand
{
    // 固定局面：冷起点 + 一个目标。用固定局面而不是随机采样，是为了让两次运行的差值
    // 只可能来自被改的代码——采样一变，读数变了也说不清是谁动的。
    private const long KernelHorizonMs = 60_000;

    /// <summary>
    /// 累计对账的视界（相对起点的前瞻长度）。
    ///
    /// <para>
    /// 取 37 500 ms 与生产估值同一个前瞻：对账要量的是"生产这条路上"的账。
    /// 视界必须落在内核终点之内（<see cref="KernelHorizonMs"/>），否则
    /// <see cref="PlanScoringWindow.Prepare"/> 不裁窗口、末端估值是 NaN，账算不出来。
    /// </para>
    /// </summary>
    private const long LookAheadMs = 37_500;

    /// <summary>搜索深度（与生产同参数）。</summary>
    private const int SearchDepth = 90;

    /// <summary>搜索节点预算（与生产同参数）。</summary>
    private const int SearchNodeBudget = 250;

    /// <summary>
    /// 拆账用的区间长度（单段读数用）。取 6 000 ms（两个 DoT 跳间隔）而不是一格 GCD：
    /// 2 500 ms 的窗可能一次跳都不含，`dot` 段会恒为 0。
    /// </summary>
    private const long SplitWindowMs = 6_000;

    /// <summary>逐段表的行数上限：轨迹很长时只打前 N 段与最后一段，避免把读数淹掉。</summary>
    private const int MaxTrajectoryRows = 24;

    // 第二个局面的形状（唱歌 → 上 DoT → 推过 9 秒）住在 `BardFixture` 里：
    // `eval siblings` 用的是同一个起点，两份各写一份夹具迟早会漂开。
    private const int TargetObjectId = BardFixture.TargetObjectId;

    internal static int Run(CliOptions options)
    {
        // 只读命令：不建世界、不写产物、不读权重。参数一律不收，收了也只能改变"量的是什么局面"，
        // 而对账的意义恰在于局面被钉死。
        _ = options;

        var coldResult = Reconcile(coldStart: true);
        var engagedResult = Reconcile(coldStart: false);
        return coldResult == 0 && engagedResult == 0 ? 0 : 1;
    }

    private static int Reconcile(bool coldStart)
    {
        var fixture = coldStart ? "cold" : "engaged";
        var kernel = BardFixture.CreateKernel(KernelHorizonMs);
        var start = BardFixture.CreateStart(kernel);

        if (!coldStart && !BardFixture.Engage(kernel, ref start, out var reason))
        {
            Console.Error.WriteLine($"reconcile: could not build the engaged fixture: {reason}");
            return 1;
        }

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + LookAheadMs;

        // ── ① 四个数并排（P1.4 的读数，不是判据）。 ──
        var limits = PlanOracleLimits.Small with { NodeBudget = 200_000 };
        var label = PlanTeacher.Label(kernel, start, KernelHorizonMs, limits, candidateBuffer);
        var features = new float[PlanFeatures.Count];
        var mask = new byte[PlanFeatures.MaskBytes];
        PlanFeatures.Write(in start, LookAheadMs, features, mask);
        var setFlags = 0;
        for (var index = 0; index < PlanFeatures.MaskBytes; index++)
            setFlags += System.Numerics.BitOperations.PopCount(mask[index]);
        var nonZero = 0;
        for (var index = 0; index < features.Length; index++)
        {
            if (features[index] != 0f)
                nonZero++;
        }

        var values = new BardValueEstimator(kernel, LookAheadMs, valueModel: null);
        var online = values.EstimateReturnToGo(start, start.NowMs + LookAheadMs);
        var plan = PlanDeadlineSearch.Run(
            kernel, start, horizonMs, PlanDeadline.Unbounded, SearchDepth,
            (state, horizon) => values.EstimateReturnToGo(state, horizon),
            candidateBuffer, SearchNodeBudget);

        Console.WriteLine(
            $"reconcile fixture={fixture} kernelHorizon={KernelHorizonMs}ms horizon={horizonMs}ms now={start.NowMs}ms");
        Console.WriteLine(
            $"  label     returnToGo={label.ReturnToGo,12:0.###}  confidence={label.Confidence} steps={label.StepCount}"
            + $" expanded={label.ExpandedNodes} usable={label.IsUsable} maxActions={limits.MaxActions} maxWaits={limits.MaxWaits}");
        Console.WriteLine(
            $"  features  count={features.Length} nonZero={nonZero} flags={setFlags} maskBytes={PlanFeatures.MaskBytes}");
        Console.WriteLine(
            $"  estimate  online={online,12:0.###}  horizon={start.NowMs + LookAheadMs}");
        Console.WriteLine(
            $"  search    score={plan.Score,12:0.###}  steps={plan.StepCount} expanded={plan.ExpandedNodes}"
            + $" stop={plan.StopReason} hasPlan={plan.HasPlan}");

        // 单段拆账留作"这一段之内对不对"的读数；判据在下面的累计部分。
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        var singleSplit = kernel.RewardSplitOfTransition(in start, refulgent, start.NowMs, start.NowMs + SplitWindowMs);
        var singleTransition = kernel.RewardOfTransition(in start, refulgent, in start, start.NowMs, start.NowMs + SplitWindowMs);
        Console.WriteLine(
            $"  split     direct={singleSplit.Direct,10:0.###} dot={singleSplit.Dot,10:0.###} party={singleSplit.Party,10:0.###}"
            + $" sum={singleSplit.Total,10:0.###} transition={singleTransition,10:0.###}");
        Console.WriteLine(
            $"  tierCounters calls={values.Calls} terminal={values.TerminalHits} modelled={values.ModelledHits}"
            + $" closedForm={values.ClosedFormHits} rejected={values.ModelRejectedHits}");

        if (!singleSplit.IsKnown)
        {
            Console.Error.WriteLine("reconcile: the single-transition split is unreadable on this fixture -- that is a finding, not a crash.");
            return 1;
        }

        if (Math.Abs(singleSplit.Total - singleTransition) > 0.01)
        {
            Console.Error.WriteLine(
                $"reconcile: split total {singleSplit.Total:0.###} does not reconcile with transition {singleTransition:0.###}.");
            return 1;
        }

        // 战斗局面夹具存在的唯一理由就是让三段都非零。`dot` 或 `party` 还是 0 说明这个夹具
        // 没在测它声称要测的东西——那是失败，不是"数据稀疏"。
        if (!coldStart)
        {
            if (singleSplit.Dot <= 0f || singleSplit.Party <= 0f)
            {
                Console.Error.WriteLine(
                    "reconcile: the engaged fixture produced an empty dot/party segment on the single-transition read"
                    + " -- the split is not being exercised.");
                return 1;
            }
        }

        // ── ② 搜索轨迹的累计账。 ──
        var oraclePlan = PlanOracle.Solve(kernel, start, horizonMs, limits, candidateBuffer);
        if (oraclePlan.Status != PlanResultStatus.Feasible)
        {
            Console.Error.WriteLine(
                $"reconcile: the oracle could not produce a feasible trajectory ({oraclePlan.Status})"
                + " -- without a trajectory there is nothing to reconcile.");
            return 1;
        }

        var oracleLedger = PlanCumulativeLedger.TryAccumulate(
            kernel, kernel.RewardSplitOfTransition, start, oraclePlan.Steps.Span, horizonMs);

        // **replaygap 的累计版**：拆账重放出的总数与 oracle 自报的账是不是同一笔。
        // oracle 报 `Cumulative + Horizon + Terminal`，其中 Terminal 是估值；这里只和
        // `Score − Terminal` 比，因为估值不是这条轨迹赚到的钱（见 `PlanCumulativeLedgerResult.KernelTotal`）。
        var oracleReplayGap = float.IsNaN(oraclePlan.Reward.Score)
            ? float.NaN
            : oracleLedger.KernelTotal - (oraclePlan.Reward.Score - oraclePlan.Reward.TerminalValue);

        var oracleOk = PrintLedger(
            "oracle",
            oracleLedger,
            $"{oraclePlan.Steps.Length} step(s) from PlanOracle.Solve, proven={oraclePlan.OptimalityProven}");

        Console.WriteLine(
            $"  gap       ledger(direct+dot+party)={oracleLedger.LedgerTotal,12:0.###}"
            + $" kernel(cumulative+horizon)={oracleLedger.KernelTotal,12:0.###}"
            + $" unattributed={oracleLedger.Unattributed,8:0.######}"
            + $" terminal={oracleLedger.TerminalValue,10:0.###}"
            + $" replaygap={oracleReplayGap,8:0.######}");
        Console.WriteLine(
            $"  oracle    cumulative={oraclePlan.Reward.CumulativeReward,10:0.###} horizon={oraclePlan.Reward.HorizonScore,8:0.###}"
            + $" terminal={oraclePlan.Reward.TerminalValue,8:0.###} score={oraclePlan.Reward.Score,10:0.###}"
            + $" proven={oraclePlan.OptimalityProven}");

        // ── ③ 生产策略轨迹的累计账。 ──
        var greedySteps = GreedySteps(kernel, start, horizonMs, candidateBuffer, limits);
        var greedyLedger = PlanCumulativeLedger.TryAccumulate(
            kernel, kernel.RewardSplitOfTransition, start, greedySteps, horizonMs);
        var greedyOk = PrintLedger(
            "greedy", greedyLedger, $"{greedySteps.Length} step(s) from the production one-step look-ahead");
        Console.WriteLine(
            $"  gap       ledger(direct+dot+party)={greedyLedger.LedgerTotal,12:0.###}"
            + $" kernel(cumulative+horizon)={greedyLedger.KernelTotal,12:0.###}"
            + $" unattributed={greedyLedger.Unattributed,8:0.######}"
            + $" terminal={greedyLedger.TerminalValue,10:0.###}");

        // ── ④ 判据：两条轨迹都必须是"逐段对得上、总数也对得上"。 ──
        var failed = 0;
        if (!oracleOk)
        {
            Console.Error.WriteLine(
                $"reconcile: the oracle trajectory did not reconcile (unattributed={oracleLedger.Unattributed:0.######},"
                + $" replaygap={oracleReplayGap:0.######}, firstMisaligned={oracleLedger.FirstMisalignedIndex}).");
            failed++;
        }

        if (!greedyOk)
        {
            Console.Error.WriteLine(
                $"reconcile: the production trajectory did not reconcile (unattributed={greedyLedger.Unattributed:0.######},"
                + $" firstMisaligned={greedyLedger.FirstMisalignedIndex}).");
            failed++;
        }

        if (!float.IsNaN(oracleReplayGap) && Math.Abs(oracleReplayGap) > UnattributedTolerance)
        {
            Console.Error.WriteLine(
                $"reconcile: the split replay and the oracle disagree by {oracleReplayGap:0.######}"
                + " -- they walked different paths, or one of them double-counted a segment.");
            failed++;
        }

        // 战斗局面的累计账同样必须让 dot 与 party 都非零：全零的累计账没法证明任何一段被累对了。
        if (!coldStart)
        {
            if (greedyLedger.Dot <= 0f || greedyLedger.Party <= 0f)
            {
                Console.Error.WriteLine(
                    "reconcile: the engaged fixture produced an empty dot/party segment on the cumulative read"
                    + " -- the fixture is not exercising the attribution.");
                failed++;
            }
        }

        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// 未归因的容差。**取绝对量而不是相对量**：这是"总数"判据，而总和的相对误差会随轨迹变长
    /// 一起放大，于是同一条漏账在长轨迹上被判成"对得上"。
    /// 1e-2 在数百的量级上约等于 1e-4 的相对量，比逐段阈值（1e-3 相对）更严。
    /// </summary>
    private const double UnattributedTolerance = 1e-2;

    /// <summary>
    /// 打一条轨迹的逐段账与总数，返回它是否对得上（逐段残差 + 总数未归因）。
    /// </summary>
    private static bool PrintLedger(string tag, in PlanCumulativeLedgerResult ledger, string note)
    {
        if (!ledger.IsUsable)
        {
            Console.Error.WriteLine(
                $"reconcile: the {tag} trajectory stopped at step {ledger.FirstMisalignedIndex} and is unusable"
                + " -- a trajectory that breaks midway is not evidence for the part before the break.");
            return false;
        }

        Console.WriteLine(
            $"  {tag,-6} steps={ledger.Steps.Count} end={ledger.EndMs}ms truncated={ledger.IsTruncated} ({note})");
        Console.WriteLine(
            "    idx  window            kind   action                     direct       dot     party       sum    kernel   residual");

        var shown = Math.Min(ledger.Steps.Count, MaxTrajectoryRows);
        for (var index = 0; index < shown; index++)
            PrintStep(ledger.Steps[index]);

        if (shown < ledger.Steps.Count)
        {
            Console.WriteLine($"    ... ({ledger.Steps.Count - shown} more step(s))");
            PrintStep(ledger.Steps[^1]);
        }

        var aligned = ledger.StepsAligned && Math.Abs(ledger.Unattributed) <= UnattributedTolerance;
        Console.WriteLine(
            $"    total  direct={ledger.Direct,10:0.###} dot={ledger.Dot,10:0.###} party={ledger.Party,10:0.###}"
            + $" sum={ledger.LedgerTotal,10:0.###} kernel={ledger.KernelTotal,10:0.###}"
            + $" unattributed={ledger.Unattributed,8:0.######} stepResidual={ledger.StepAlignmentTotal,8:0.######}"
            + $" aligned={aligned}");
        return aligned;
    }

    private static void PrintStep(in PlanLedgerStepReading reading)
    {
        var kind = reading.IsAdvance ? "advance" : "action ";
        var name = reading.IsAdvance ? "-" : $"{BardFixture.KeyOf(reading.ActionId)}";
        Console.WriteLine(
            $"    {reading.Index,3}  [{reading.FromMs,6},{reading.ToMs,6})  {kind} {name,-22}"
            + $" {reading.Split.Direct,10:0.###} {reading.Split.Dot,9:0.###} {reading.Split.Party,9:0.###}"
            + $" {reading.Split.Total,9:0.###} {reading.Transition,9:0.###} {reading.Alignment,9:0.####}");
    }

    /// <summary>
    /// **生产策略走出来的那条轨迹**：每步取"首步收益 + 后继的闭式估值"最大的候选，与
    /// <c>BardPlannerBridge</c> 每帧真正做的事同构（深度 1 的搜索）。
    ///
    /// <para>
    /// 步数上限取 <see cref="PlanOracleLimits.MaxActions"/>，与教师**同一个额度**：
    /// 给贪心更多步会让"它赢了/它输了"变成"它多走了几步"，而对账要的是同一道题上的账。
    /// </para>
    /// <para>
    /// 这里返回的是 <see cref="PlanStep"/> 而不是拆账总数，因为对账必须在**每一步**上做——
    /// 只拿总数就退回到单段对账那个盲区里去了。
    /// </para>
    /// </summary>
    private static PlanStep[] GreedySteps(
        BardPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanAction[] buffer,
        PlanOracleLimits limits)
    {
        var values = new BardValueEstimator(kernel, horizonMs - start.NowMs, valueModel: null);
        var steps = new List<PlanStep>(limits.MaxActions);
        var state = start;
        for (var step = 0; step < limits.MaxActions && state.NowMs < horizonMs; step++)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            var found = false;
            var bestScore = float.NegativeInfinity;
            var bestAction = default(PlanAction);
            for (var index = 0; index < count; index++)
            {
                var candidate = buffer[index];

                // 等待与动作走同一条转移入口：`Apply` 自己认等待，但等待不能越过视界。
                PlannerState next;
                long effectiveAtMs;
                if (candidate.IsWait)
                {
                    var waitUntil = Math.Min(candidate.WaitUntilMs, horizonMs);
                    if (waitUntil <= state.NowMs)
                        continue;

                    var advanced = kernel.AdvanceTo(state, waitUntil, source: null, events: null);
                    if (!advanced.IsValid)
                        continue;

                    next = advanced.NextState;
                    effectiveAtMs = waitUntil;
                }
                else
                {
                    if (!kernel.Apply(state, candidate, out next, out effectiveAtMs))
                        continue;
                }

                var immediate = kernel.RewardOfTransition(state, candidate, next, state.NowMs, effectiveAtMs);
                var tail = values.EstimateReturnToGo(next, horizonMs);
                if (float.IsNaN(immediate) || float.IsNaN(tail))
                    continue;

                var score = immediate + tail;
                if (score <= bestScore)
                    continue;

                bestScore = score;
                bestAction = candidate;
                found = true;
            }

            if (!found)
                break;

            steps.Add(PlanStep.FromAction(bestAction));
            if (!kernel.Apply(state, bestAction, out var advancedNext, out _))
                break;

            state = advancedNext;
        }

        return steps.ToArray();
    }
}
