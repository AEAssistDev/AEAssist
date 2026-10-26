using System.Diagnostics;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>顺序贪心臂上的一个决策点：当时轨迹的策略选择、Q 的 argmax、以及局部增益。</summary>
internal sealed record CeilingSequentialStep(
    int Index,
    long AtMs,
    string TrajectoryChoice,
    string Chosen,
    int ChosenRank,
    int CandidateCount,
    double LocalDelta,
    bool Changed,
    int OgcdAfter,
    IReadOnlyList<string> ActionsAfter)
{
    internal Dictionary<string, object?> ToJson() => new()
    {
        ["index"] = Index,
        ["frameMs"] = AtMs,
        ["trajectoryChoice"] = TrajectoryChoice,
        ["chosen"] = Chosen,
        ["chosenRank"] = ChosenRank,
        ["candidateCount"] = CandidateCount,
        ["localDelta"] = CeilingFightReading.Round(LocalDelta, 4),
        ["changed"] = Changed,
        ["ogcdAfter"] = OgcdAfter,
        ["actionsAfter"] = ActionsAfter
    };
}

/// <summary>
/// **顺序贪心臂**（plan 的 D0 原文："取 argmax 作为这一帧的选择"）：沿着**当前轨迹**的每个决策点，
/// 用生产策略续跑评估每个候选，应用 argmax，推进，再在下一帧重新评估。最终比较的是**整条贪心
/// episode 的收场伤害**与基线 episode，而不是把各帧的独立优势相加。
///
/// 关键实现细节：argmax 候选的那一场续跑**就是**下一条轨迹（前缀 + 这一帧的选择），所以不需要
/// 额外再跑一场"推进"episode；它的候选观测面直接给出下一帧。轨迹推进是串行的，`--workers` 只并行
/// 同一帧的候选评估。
/// </summary>
internal sealed class CeilingSequentialArm
{
    internal required string Arm { get; init; }

    internal required int Steps { get; init; }

    internal required IReadOnlyList<CeilingSequentialStep> StepDetails { get; init; }

    /// <summary>贪心 episode 的收场目标（`ExpectedDamage + PartyBuffDamage`）。</summary>
    internal required double Objective { get; init; }

    internal required double BaselineObjective { get; init; }

    internal required double DotUptime { get; init; }

    internal required int ControlViolations { get; init; }

    /// <summary>贪心选择与当时轨迹的策略选择不同的帧数。</summary>
    internal required int ChangedSteps { get; init; }

    /// <summary>逐步局部增益之和（应与 `Objective − BaselineObjective` 相等；贪心臂的自洽检查）。</summary>
    internal required double LocalDeltaSum { get; init; }

    /// <summary>每个决策点都做一次"强制轨迹自己的选择"的自检：Q 必须等于当前轨迹的总伤害。</summary>
    internal required int NullChecked { get; init; }

    internal required int NullMismatches { get; init; }

    internal required double NullMaxAbsDelta { get; init; }

    internal required long ForcedMisses { get; init; }

    internal required long WallClockMs { get; init; }

    /// <summary>相对基线的整条 episode 增益（`(Objective − Baseline) / Baseline`）。</summary>
    internal double Gain => BaselineObjective > 0d ? (Objective - BaselineObjective) / BaselineObjective : 0d;

    internal Dictionary<string, object?> ToJson() => new()
    {
        ["arm"] = Arm,
        ["steps"] = Steps,
        ["objective"] = CeilingFightReading.Round(Objective, 4),
        ["baselineObjective"] = CeilingFightReading.Round(BaselineObjective, 4),
        ["gain"] = CeilingFightReading.Round(Gain, 8),
        ["localDeltaSum"] = CeilingFightReading.Round(LocalDeltaSum, 4),
        ["dotUptime"] = CeilingFightReading.Round(DotUptime, 6),
        ["controlViolations"] = ControlViolations,
        ["changedSteps"] = ChangedSteps,
        ["forcedMisses"] = ForcedMisses,
        ["nullTest"] = new Dictionary<string, object?>
        {
            ["checked"] = NullChecked,
            ["maxAbsDelta"] = CeilingFightReading.Round(NullMaxAbsDelta, 8),
            ["mismatches"] = NullMismatches
        },
        ["topChangedSteps"] = StepDetails
            .Where(static step => step.Changed)
            .OrderByDescending(static step => step.LocalDelta)
            .ThenBy(static step => step.Index)
            .Take(10)
            .Select(static step => step.ToJson())
            .ToArray(),
        ["stepsDetail"] = StepDetails.Select(static step => step.ToJson()).ToArray()
    };
}

/// <summary>顺序臂的两个变体（8 槽 vs 子样 16 槽）在同一决策序号上的选择对照（解释差异来自哪些动作）。</summary>
internal sealed record CeilingStepComparison(
    int Step,
    long AtMs8,
    long AtMs16,
    string Chosen8,
    string Chosen16,
    bool Changed,
    IReadOnlyList<string> ActionsAfter8,
    IReadOnlyList<string> ActionsAfter16)
{
    internal Dictionary<string, object?> ToJson() => new()
    {
        ["step"] = Step,
        ["frameMs8"] = AtMs8,
        ["frameMs16"] = AtMs16,
        ["chosen8"] = Chosen8,
        ["chosen16"] = Chosen16,
        ["changed"] = Changed,
        ["actionsAfter8"] = ActionsAfter8,
        ["actionsAfter16"] = ActionsAfter16
    };
}

/// <summary>顺序贪心臂的执行器。只读：不改策略/世界；接缝仍是 <see cref="ForcedDecisionPlan"/>。</summary>
internal static class CeilingSequentialRunner
{
    /// <summary>
    /// 跑一条顺序贪心轨迹。`strengthened=false` = D0（8 槽续跑）；true = D0b（每 `stride` 帧用 16 槽续跑）。
    /// 返回的 `Objective` 就是这条贪心 episode 的收场伤害。
    /// </summary>
    internal static CeilingSequentialArm Run(
        string armLabel,
        CeilingFight fight,
        EpisodeOptions episode,
        float[] weights,
        int workers,
        double subsample,
        bool strengthened,
        EpisodeResult baseline,
        IReadOnlyList<CeilingDecision> baselineDecisions,
        int? decisionLimit)
    {
        ArgumentNullException.ThrowIfNull(baselineDecisions);
        var clock = Stopwatch.StartNew();
        var stride = CeilingArithmetic.SubsampleStride(subsample);
        var forced = new List<ForcedDecision>();
        var steps = new List<CeilingSequentialStep>();
        var trajectory = baseline;
        var next = baselineDecisions.Count > 0 ? baselineDecisions[0] : (CeilingDecision?)null;
        var nullChecked = 0;
        var nullMismatches = 0;
        var nullMax = 0d;
        var forcedMisses = 0L;
        var localDeltaSum = 0d;

        while (next is { } decision)
        {
            // `--decisions=N` 也限制顺序臂的贪心步数：N 步之后交回生产策略跑到结束。正式跑（不 cap）
            // 会走完整条轨迹。cap 只影响步数，不影响每步的候选评估。
            if (decisionLimit is { } limit && steps.Count >= limit)
                break;
            var candidates = decision.Candidates;
            if (candidates.Count == 0)
                break;

            var stepIndex = steps.Count;
            var beamWidthAfter = BeamWidthFor(stepIndex, strengthened, stride);
            var results = new EpisodeResult[candidates.Count];
            var snapshots = new List<GcdCandidateSnapshot>[candidates.Count];
            var misses = new long[candidates.Count];
            Parallel.For(
                0,
                candidates.Count,
                new ParallelOptions { MaxDegreeOfParallelism = workers },
                candidateIndex =>
                {
                    var observed = new List<GcdCandidateSnapshot>(256);
                    var plan = BuildSequentialPlan(forced, decision, candidates[candidateIndex], beamWidthAfter);
                    var result = CeilingHarness.RunForced(
                        fight, episode, weights, plan, onGcdCandidates: snapshot =>
                        {
                            if (observed.Count == 0 || observed[^1].AtMs != snapshot.AtMs)
                                observed.Add(snapshot);
                        });
                    results[candidateIndex] = result;
                    snapshots[candidateIndex] = observed;
                    misses[candidateIndex] = plan.ForcedMisses;
                });

            var best = 0;
            for (var index = 1; index < results.Length; index++)
                if (results[index].ObjectiveValue > results[best].ObjectiveValue)
                    best = index;

            // 这一帧在当前轨迹上的策略选择：候选表第一条就是 `Select` 的 argmax（同一帧同一套分数）。
            var trajectoryChoiceIndex = 0;
            for (var index = 0; index < candidates.Count; index++)
            {
                if (candidates[index] != decision.Chosen)
                    continue;
                trajectoryChoiceIndex = index;
                break;
            }

            var trajectoryQ = results[trajectoryChoiceIndex].ObjectiveValue;
            var samePrefix = TracePrefixEquals(
                    results[trajectoryChoiceIndex].Trace, trajectory.Trace, decision.AtMs)
                && DecisionPrefixEquals(
                    results[trajectoryChoiceIndex].Decisions, trajectory.Decisions, decision.AtMs);
            var sameTotal = results[trajectoryChoiceIndex].Trace.SequenceEqual(trajectory.Trace)
                && results[trajectoryChoiceIndex].Decisions.SequenceEqual(trajectory.Decisions);
            // D0（8 槽全程）在决策点之后仍与轨迹同一续跑，所以必须整条逐位相同；
            // D0b 在子样帧之后**故意**换续跑宽度，只要求决策点之前的轨迹相同（状态一致）。
            var same = strengthened ? samePrefix : sameTotal;
            var delta = strengthened ? 0d : Math.Abs(trajectoryQ - trajectory.ObjectiveValue);
            if (delta > nullMax)
                nullMax = delta;
            nullChecked++;
            if (!same || delta != 0d)
                nullMismatches++;

            var chosenAction = candidates[best];
            var localDelta = results[best].ObjectiveValue - trajectory.ObjectiveValue;
            localDeltaSum += localDelta;
            steps.Add(new CeilingSequentialStep(
                stepIndex,
                decision.AtMs,
                ActionName(decision.Chosen),
                ActionName(chosenAction),
                best,
                candidates.Count,
                localDelta,
                chosenAction != decision.Chosen,
                CountOgcdAfter(results[best], decision.AtMs),
                FutureActions(results[best], decision.AtMs, 3)));

            forced.Add(new ForcedDecision(
                decision.AtMs, BardActions.Of(chosenAction).CanonicalId, beamWidthAfter));
            trajectory = results[best];
            forcedMisses += misses[best];

            var observedNext = CeilingHarness.CollectDecisions(
                trajectory, snapshots[best], limit: 1);
            next = observedNext.Decisions.Count > 0 ? observedNext.Decisions[0] : null;
            if (steps.Count > 10_000)
                throw new InvalidDataException("sequential greedy arm did not terminate within 10 000 steps.");
        }

        clock.Stop();
        return new CeilingSequentialArm
        {
            Arm = armLabel,
            Steps = steps.Count,
            StepDetails = steps,
            Objective = trajectory.ObjectiveValue,
            BaselineObjective = baseline.ObjectiveValue,
            DotUptime = trajectory.DotUptime,
            ControlViolations = trajectory.ControlViolations,
            ChangedSteps = steps.Count(static step => step.Changed),
            LocalDeltaSum = localDeltaSum,
            NullChecked = nullChecked,
            NullMismatches = nullMismatches,
            NullMaxAbsDelta = nullMax,
            ForcedMisses = forcedMisses,
            WallClockMs = clock.ElapsedMilliseconds
        };
    }

    // 顺序臂的前缀 = 已选的强制决策（每条带它那一段的束宽）+ 这一帧的候选（带这一段的束宽）。
    // 逐段复现是必需的：只在最后一帧换宽，前缀里"用 16 的那一段"会被 8 重放，状态会在中途分叉。
    private static ForcedDecisionPlan BuildSequentialPlan(
        IReadOnlyList<ForcedDecision> forced,
        CeilingDecision decision,
        BardAction candidate,
        int beamWidthAfter)
    {
        var decisions = new List<ForcedDecision>(forced.Count + 1);
        decisions.AddRange(forced);
        decisions.Add(new ForcedDecision(
            decision.AtMs, BardActions.Of(candidate).CanonicalId, beamWidthAfter));
        return new ForcedDecisionPlan(decisions);
    }

    private static int BeamWidthFor(int stepIndex, bool strengthened, int stride) =>
        strengthened && stepIndex % stride == 0
            ? CeilingHarness.StrengthenedBeamWidth
            : BardSequenceSearch.DefaultBeamWidth;

    internal static string ActionName(BardAction action) => BardActions.Of(action).Key.Value;

    internal static IReadOnlyList<string> FutureActions(EpisodeResult result, long atMs, int count)
    {
        var actions = new List<string>(count);
        foreach (var entry in result.Trace)
        {
            if (entry.AtMs <= atMs)
                continue;
            actions.Add(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{entry.AtMs}:{EpisodeResult.ActionName(entry.ActionId)}{(entry.IsGcd ? "g" : "o")}"));
            if (actions.Count >= count)
                break;
        }

        return actions;
    }

    private static int CountOgcdAfter(EpisodeResult result, long atMs)
    {
        var count = 0;
        foreach (var entry in result.Trace)
            if (!entry.IsGcd && entry.AtMs > atMs)
                count++;
        return count;
    }

    // 两条 trace 在 `atMs`（含）之前必须逐条相同；之后的归续跑，不比。
    private static bool TracePrefixEquals(
        IReadOnlyList<EpisodeTrace> left, IReadOnlyList<EpisodeTrace> right, long atMs)
    {
        var leftEnd = 0;
        while (leftEnd < left.Count && left[leftEnd].AtMs <= atMs)
            leftEnd++;
        var rightEnd = 0;
        while (rightEnd < right.Count && right[rightEnd].AtMs <= atMs)
            rightEnd++;
        if (leftEnd != rightEnd)
            return false;
        for (var index = 0; index < leftEnd; index++)
            if (left[index] != right[index])
                return false;
        return true;
    }

    // 决策轨迹的同一条前缀（所有 `AtMs <= atMs` 的求值）。
    private static bool DecisionPrefixEquals(
        IReadOnlyList<DecisionTrace> left, IReadOnlyList<DecisionTrace> right, long atMs)
    {
        var leftEnd = 0;
        while (leftEnd < left.Count && left[leftEnd].AtMs <= atMs)
            leftEnd++;
        var rightEnd = 0;
        while (rightEnd < right.Count && right[rightEnd].AtMs <= atMs)
            rightEnd++;
        if (leftEnd != rightEnd)
            return false;
        for (var index = 0; index < leftEnd; index++)
            if (left[index] != right[index])
                return false;
        return true;
    }

    /// <summary>两个顺序臂按决策序号对照；只取前 `limit` 个**选择不同**的步，外加第一步。</summary>
    internal static IReadOnlyList<CeilingStepComparison> Compare(
        CeilingSequentialArm d0, CeilingSequentialArm d0b, int limit = 10)
    {
        var comparisons = new List<CeilingStepComparison>(limit + 1);
        var shared = Math.Min(d0.StepDetails.Count, d0b.StepDetails.Count);
        for (var index = 0; index < shared; index++)
        {
            var left = d0.StepDetails[index];
            var right = d0b.StepDetails[index];
            comparisons.Add(new CeilingStepComparison(
                index, left.AtMs, right.AtMs, left.Chosen, right.Chosen,
                left.Chosen != right.Chosen, left.ActionsAfter, right.ActionsAfter));
        }

        var changed = comparisons.Where(static comparison => comparison.Changed).Take(limit).ToList();
        if (!changed.Any(static comparison => comparison.Step == 0) && comparisons.Count > 0)
            changed.Insert(0, comparisons[0]);
        return changed;
    }
}
