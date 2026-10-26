using System.Diagnostics;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>`ceiling` 的一个 fight：场景 + 在 120 秒折算里的权重。</summary>
internal readonly record struct CeilingFight(string Name, EpisodeScenario Scenario, double Weight)
{
    internal long DurationMs => Scenario.DurationMs ?? 150_000;
}

/// <summary>
/// D0 的测量驱动。**只读**：不改策略、权重、世界与任何门槛；唯一的接缝是
/// <see cref="ForcedDecisionPlan"/>（默认不构造，空列表 = 没有接缝）。
///
/// 三个臂共用同一个候选面与续跑装配：
/// <list type="number">
/// <item>**顺序贪心（真 D0）**：沿当前轨迹的每个决策点评估候选，应用 argmax，推进到下一帧；
///       最终比较整条贪心 episode 与基线（<see cref="CeilingSequentialRunner"/>）。</item>
/// <item>**顺序贪心 + 子样 16 槽（D0b）**：同一算法，每 stride 帧用 16 槽续跑评估；与 D0 比整条
///       episode 的总伤害。</item>
/// <item>**各帧优势之和（D0SumOfAdvantages，上界）**：每个决策点单独与同一条基线比，再求和。
///       这些差不可相加（改了第 1 帧就改了第 2..n 帧的状态），所以只作对照，不进 gate。</item>
/// </list>
/// 另加空值自检（每个决策点强制基线自己的选择，必须逐位等于基线）与逐步状态对照（累计期望伤害 /
/// 威力快照、trace、decision trace），用来证明接缝没有制造增益。
/// </summary>
internal static class CeilingHarness
{
    /// <summary>每决策点的候选上限（计划写死的"约 20 个"）。</summary>
    internal const int MaxCandidatesPerDecision = 20;

    /// <summary>D0b 的续跑束宽（生产 8 的两倍）。</summary>
    internal const int StrengthenedBeamWidth = 16;

    /// <summary>
    /// 把 `--fights=` 的名字解析成 `<see cref="EpisodeScenarios.Selection"/>` 里的场景。名字不认识 /
    /// 列表为空都当场抛（CLI 出口 = 2），不静默退回默认集。
    /// </summary>
    internal static IReadOnlyList<CeilingFight> ResolveFights(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0)
            throw new ArgumentException("--fights must name at least one fight.", nameof(names));

        var selection = EpisodeScenarios.Selection();
        var resolved = new List<CeilingFight>(names.Count);
        foreach (var raw in names)
        {
            var name = raw.Trim();
            var match = false;
            foreach (var scenario in selection)
            {
                if (!string.Equals(scenario.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                resolved.Add(new CeilingFight(scenario.Name, scenario, EpisodeScenarios.Weight(scenario)));
                match = true;
                break;
            }

            if (!match)
            {
                throw new ArgumentException(
                    $"--fights '{name}' is not a Selection scenario; expected one of "
                    + $"{string.Join(",", selection.Select(static scenario => scenario.Name))}.");
            }
        }

        return resolved;
    }

    /// <summary>跑一场 fight 的完整 D0 / D0b（顺序臂 + 上界臂 + 空值自检）。</summary>
    internal static CeilingFightReading RunFight(
        CeilingFight fight,
        EpisodeOptions episode,
        float[] weights,
        int workers,
        double subsample,
        int? decisionLimit)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (workers < 1)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "--workers must be at least 1.");
        var clock = Stopwatch.StartNew();

        // 1) 裸基线（带只读候选观测面）→ 决策点。
        var snapshots = new List<GcdCandidateSnapshot>(512);
        var plain = RunBaseline(fight, episode, weights, snapshots.Add);
        var (decisions, skipped) = CollectDecisions(plain, snapshots, decisionLimit);
        if (decisions.Count == 0)
        {
            throw new InvalidDataException(
                $"fight '{fight.Name}': no GCD decision point was committed by the policy; "
                + "D0 has nothing to measure (the opener may own the whole fight).");
        }

        // 2) 带累计观测窗的基线：每个决策点一个 `[0, s]` 窗，给空值自检出"到 s 为止的状态快照"。
        //    `WatchWindows` 是只读观测面，这一跑必须与裸基线逐位相同。
        var watchWindows = decisions.Select(static decision => (0L, decision.AtMs)).ToArray();
        var baseline = RunBaseline(fight, episode, weights, null, watchWindows);
        RequireSameRun(fight, plain, baseline);

        // 3) 空值自检：每个决策点强制基线自己的选择，整条前缀重放；必须与基线逐位相同。
        var nullDelta = new double[decisions.Count];
        var nullStateMismatches = new int[decisions.Count];
        var nullTraceMismatches = new int[decisions.Count];
        var nullDecisionMismatches = new int[decisions.Count];
        Parallel.For(
            0,
            decisions.Count,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            index =>
            {
                var plan = BuildPlan(decisions, index, decisions[index].Chosen, continuationBeamWidth: null);
                var replay = RunForced(
                    fight, episode, weights, plan, watchWindows: [(0L, decisions[index].AtMs)]);
                nullDelta[index] = replay.ObjectiveValue - baseline.ObjectiveValue;
                if (replay.WindowExpectedDamage.Count != 1
                    || replay.WindowPotency.Count != 1
                    || replay.WindowExpectedDamage[0] != baseline.WindowExpectedDamage[index]
                    || replay.WindowPotency[0] != baseline.WindowPotency[index])
                {
                    nullStateMismatches[index] = 1;
                }

                if (!replay.Trace.SequenceEqual(baseline.Trace))
                    nullTraceMismatches[index] = 1;
                if (!replay.Decisions.SequenceEqual(baseline.Decisions))
                    nullDecisionMismatches[index] = 1;
            });
        var nullMaxAbs = 0d;
        var nullMeanAbs = 0d;
        for (var index = 0; index < decisions.Count; index++)
        {
            var abs = Math.Abs(nullDelta[index]);
            nullMaxAbs = Math.Max(nullMaxAbs, abs);
            nullMeanAbs += abs;
        }

        nullMeanAbs /= decisions.Count;

        // 4) 上界臂：每个决策点 × 候选一场完整 episode（8 槽）；子样再加一轮 16 槽。
        var subsampleIndices = CeilingArithmetic.SubsampleIndices(decisions.Count, subsample);
        var inSubsample = new bool[decisions.Count];
        foreach (var index in subsampleIndices)
            inSubsample[index] = true;

        var work = new List<CeilingWork>();
        for (var decision = 0; decision < decisions.Count; decision++)
        {
            for (var candidate = 0; candidate < decisions[decision].Candidates.Count; candidate++)
                work.Add(new CeilingWork(decision, candidate, Strengthened: false));
            if (!inSubsample[decision])
                continue;
            for (var candidate = 0; candidate < decisions[decision].Candidates.Count; candidate++)
                work.Add(new CeilingWork(decision, candidate, Strengthened: true));
        }

        var qStandard = Allocate(decisions);
        var qStrengthened = Allocate(decisions);
        var futureStandard = AllocateStrings(decisions);
        var futureStrengthened = AllocateStrings(decisions);
        var ogcdStandard = AllocateInts(decisions);
        var ogcdStrengthened = AllocateInts(decisions);
        var violations = new int[work.Count];
        long forcedApplied = 0;
        long forcedMisses = 0;
        Parallel.For(
            0,
            work.Count,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            item =>
            {
                var entry = work[item];
                var decision = decisions[entry.DecisionIndex];
                var action = decision.Candidates[entry.CandidateIndex];
                var plan = BuildPlan(decisions, entry.DecisionIndex, action,
                    entry.Strengthened ? StrengthenedBeamWidth : null);
                var result = RunForced(fight, episode, weights, plan);
                var future = CeilingSequentialRunner.FutureActions(result, decision.AtMs, 3);
                var ogcdAfter = CountOgcdAfter(result, decision.AtMs);
                if (entry.Strengthened)
                {
                    qStrengthened[entry.DecisionIndex][entry.CandidateIndex] = result.ObjectiveValue;
                    futureStrengthened[entry.DecisionIndex][entry.CandidateIndex] = future;
                    ogcdStrengthened[entry.DecisionIndex][entry.CandidateIndex] = ogcdAfter;
                }
                else
                {
                    qStandard[entry.DecisionIndex][entry.CandidateIndex] = result.ObjectiveValue;
                    futureStandard[entry.DecisionIndex][entry.CandidateIndex] = future;
                    ogcdStandard[entry.DecisionIndex][entry.CandidateIndex] = ogcdAfter;
                }

                violations[item] = result.ControlViolations;
                Interlocked.Add(ref forcedApplied, plan.ForcedApplied);
                Interlocked.Add(ref forcedMisses, plan.ForcedMisses);
            });

        // 5) 汇总上界臂：逐帧分布、top gains、D0b 差异。
        var baselineDamage = baseline.ObjectiveValue;
        var details = new CeilingDecisionDetail[decisions.Count];
        var deltas = new double[decisions.Count];
        var bestIndices = new int[decisions.Count];
        var d0Absolute = 0d;
        var d0OnSubsampleAbsolute = 0d;
        var d0bAbsolute = 0d;
        var d0bDifferences = new List<CeilingD0bDifference>();
        for (var decisionIndex = 0; decisionIndex < decisions.Count; decisionIndex++)
        {
            var decision = decisions[decisionIndex];
            var best = 0;
            for (var candidate = 1; candidate < qStandard[decisionIndex].Length; candidate++)
                if (qStandard[decisionIndex][candidate] > qStandard[decisionIndex][best])
                    best = candidate;

            bestIndices[decisionIndex] = best;
            var delta = qStandard[decisionIndex][best] - baselineDamage;
            deltas[decisionIndex] = delta;
            d0Absolute += delta;
            var baselineOgcdAfter = CountOgcdAfter(baseline, decision.AtMs);
            details[decisionIndex] = new CeilingDecisionDetail(
                decision.AtMs,
                CeilingSequentialRunner.ActionName(decision.Chosen),
                CeilingSequentialRunner.ActionName(decision.Candidates[best]),
                best,
                decision.Candidates.Count,
                delta,
                nullDelta[decisionIndex],
                baselineOgcdAfter,
                ogcdStandard[decisionIndex][best]);

            if (!inSubsample[decisionIndex])
                continue;

            d0OnSubsampleAbsolute += delta;
            var bestStrengthened = 0;
            for (var candidate = 1; candidate < qStrengthened[decisionIndex].Length; candidate++)
                if (qStrengthened[decisionIndex][candidate] > qStrengthened[decisionIndex][bestStrengthened])
                    bestStrengthened = candidate;

            var delta16 = qStrengthened[decisionIndex][bestStrengthened] - baselineDamage;
            d0bAbsolute += delta16;
            d0bDifferences.Add(new CeilingD0bDifference(
                decision.AtMs,
                CeilingSequentialRunner.ActionName(decision.Candidates[best]),
                CeilingSequentialRunner.ActionName(decision.Candidates[bestStrengthened]),
                delta,
                delta16,
                delta16 - delta,
                futureStandard[decisionIndex][best],
                futureStrengthened[decisionIndex][bestStrengthened]));
        }

        var distribution = BuildDistribution(deltas, bestIndices);
        var topGains = details.OrderByDescending(static detail => detail.Delta).Take(10).ToArray();
        var topD0bDifferences = d0bDifferences
            .OrderByDescending(static difference => Math.Abs(difference.Difference))
            .ThenBy(static difference => difference.AtMs)
            .Take(10)
            .ToArray();

        var maxViolations = baseline.ControlViolations;
        foreach (var value in violations)
            if (value > maxViolations)
                maxViolations = value;

        // 6) 顺序贪心臂（真 D0）与子样 16 槽臂（D0b）。两条轨迹互相独立：并发跑，墙钟由"每步一场
        //    episode 的延迟"决定，不是靠更多 worker 就能压下去；并发让两条轨迹共用同一段墙钟。
        //    两个臂各自仍用 `workers` 上限（每步只有 ~6.5 个候选，实际并发 ≈ 13 条）。
        CeilingSequentialArm sequential = null!;
        CeilingSequentialArm sequentialStrengthened = null!;
        Parallel.Invoke(
            () => sequential = CeilingSequentialRunner.Run(
                "d0", fight, episode, weights, workers, subsample, strengthened: false, baseline, decisions,
                decisionLimit),
            () => sequentialStrengthened = CeilingSequentialRunner.Run(
                "d0b", fight, episode, weights, workers, subsample, strengthened: true, baseline, decisions,
                decisionLimit));
        var comparisons = CeilingSequentialRunner.Compare(sequential, sequentialStrengthened);

        var candidateCounts = decisions.Select(static decision => decision.Candidates.Count).ToArray();
        clock.Stop();
        return new CeilingFightReading
        {
            Fight = fight.Name,
            DurationMs = fight.DurationMs,
            Weight = fight.Weight,
            BaselineDamage = baselineDamage,
            BaselineExpectedDamage = baseline.ExpectedDamage,
            BaselinePartyBuffDamage = baseline.PartyBuffDamage,
            BaselineDotUptime = baseline.DotUptime,
            BaselineControlViolations = baseline.ControlViolations,
            Decisions = decisions.Count,
            CandidatesPerDecision = candidateCounts.Average(),
            CandidateCountMin = candidateCounts.Min(),
            CandidateCountMax = candidateCounts.Max(),
            SumArm = new CeilingSumArm
            {
                Decisions = decisions.Count,
                CandidateRollouts = work.Count,
                D0GainAbsolute = d0Absolute,
                D0bGainAbsolute = d0bAbsolute,
                D0OnSubsampleAbsolute = d0OnSubsampleAbsolute,
                D0Gain = Relative(d0Absolute, baselineDamage),
                D0bGain = Relative(d0bAbsolute, baselineDamage),
                D0bMinusD0 = Relative(d0bAbsolute - d0OnSubsampleAbsolute, baselineDamage),
                NullChecked = decisions.Count,
                NullMaxAbsDelta = nullMaxAbs,
                NullMeanAbsDelta = nullMeanAbs,
                NullStateMismatches = nullStateMismatches.Sum(),
                NullTraceMismatches = nullTraceMismatches.Sum(),
                NullDecisionMismatches = nullDecisionMismatches.Sum(),
                ForcedApplied = forcedApplied,
                ForcedMisses = forcedMisses,
                SubsampleDecisions = subsampleIndices.Length,
                OgcdCountChanged = details.Count(
                    static detail => detail.BaselineOgcdAfter != detail.BestOgcdAfter),
                Distribution = distribution,
                DecisionDetails = details,
                TopGains = topGains,
                D0bDifferences = topD0bDifferences
            },
            Sequential = sequential,
            SequentialStrengthened = sequentialStrengthened,
            StepComparisons = comparisons,
            WallClockMs = clock.ElapsedMilliseconds
        };
    }

    /// <summary>
    /// 把逐场读数折成 combined + 门。`EpisodeSuite.Aggregate` 的 120 秒折算公式在这里对
    /// "增益 / 基线"这类标量重算一遍（同一个公式、同一张权重表）。
    /// **gate 用顺序贪心 D0**，上界臂只并列报告。
    /// </summary>
    internal static CeilingCombined Combine(IReadOnlyList<CeilingFightReading> fights)
    {
        ArgumentNullException.ThrowIfNull(fights);
        if (fights.Count == 0)
            throw new ArgumentException("At least one fight is needed for the combined reading.", nameof(fights));

        var weights = new double[fights.Count];
        var durations = new long[fights.Count];
        var baselines = new double[fights.Count];
        var d0 = new double[fights.Count];
        var d0b = new double[fights.Count];
        var sumD0 = new double[fights.Count];
        var sumD0b = new double[fights.Count];
        var sumD0Sub = new double[fights.Count];
        for (var index = 0; index < fights.Count; index++)
        {
            weights[index] = fights[index].Weight;
            durations[index] = fights[index].DurationMs;
            baselines[index] = fights[index].BaselineDamage;
            d0[index] = fights[index].Sequential.Objective - fights[index].BaselineDamage;
            d0b[index] = fights[index].SequentialStrengthened.Objective - fights[index].BaselineDamage;
            sumD0[index] = fights[index].SumArm.D0GainAbsolute;
            sumD0b[index] = fights[index].SumArm.D0bGainAbsolute;
            sumD0Sub[index] = fights[index].SumArm.D0OnSubsampleAbsolute;
        }

        var combinedBaseline = CeilingArithmetic.Weighted(weights, baselines, durations);
        var combinedD0 = CeilingArithmetic.Weighted(weights, d0, durations);
        var combinedD0b = CeilingArithmetic.Weighted(weights, d0b, durations);
        var combinedSumD0 = CeilingArithmetic.Weighted(weights, sumD0, durations);
        var combinedSumD0b = CeilingArithmetic.Weighted(weights, sumD0b, durations);
        var combinedSumD0Sub = CeilingArithmetic.Weighted(weights, sumD0Sub, durations);
        var minDot = fights.Min(static fight => fight.Sequential.DotUptime);
        var maxViolations = fights.Max(static fight => Math.Max(
            fight.Sequential.ControlViolations, fight.SequentialStrengthened.ControlViolations));
        var terms = new CeilingNormalisationTerm[fights.Count];
        for (var index = 0; index < fights.Count; index++)
        {
            terms[index] = new CeilingNormalisationTerm(
                fights[index].Fight, weights[index], durations[index],
                CeilingArithmetic.Horizon(durations[index]),
                baselines[index], d0[index], d0b[index], sumD0[index], sumD0b[index], sumD0Sub[index]);
        }

        return new CeilingCombined(
            Relative(combinedD0, combinedBaseline),
            Relative(combinedD0b, combinedBaseline),
            combinedD0, combinedD0b, combinedBaseline,
            Relative(combinedSumD0, combinedBaseline),
            Relative(combinedSumD0b, combinedBaseline),
            Relative(combinedSumD0b - combinedSumD0Sub, combinedBaseline),
            combinedSumD0, combinedSumD0b,
            minDot, maxViolations,
            fights.Sum(static fight => fight.SumArm.NullChecked),
            fights.Max(static fight => fight.SumArm.NullMaxAbsDelta),
            fights.Sum(static fight => fight.SumArm.NullStateMismatches
                                        + fight.SumArm.NullTraceMismatches
                                        + fight.SumArm.NullDecisionMismatches
                                        + fight.Sequential.NullMismatches
                                        + fight.SequentialStrengthened.NullMismatches),
            terms);
    }

    /// <summary>用已收集的逐场读数成报告（门按顺序贪心 D0 + 较差的 DoT + 最大违规数判）。</summary>
    internal static CeilingReport BuildReport(
        string generatedOn, IReadOnlyList<CeilingFightReading> fights, long wallClockMs)
    {
        var combined = Combine(fights);
        var gate = CeilingArithmetic.Decide(combined.D0Gain, combined.MinDotUptime, combined.MaxViolations);
        return new CeilingReport
        {
            GeneratedOn = generatedOn,
            Fights = fights,
            Gate = gate,
            CombinedD0Gain = combined.D0Gain,
            CombinedD0bGain = combined.D0bGain,
            CombinedD0GainAbsolute = combined.D0Absolute,
            CombinedD0bGainAbsolute = combined.D0bAbsolute,
            CombinedBaselineDamage = combined.Baseline,
            CombinedSumD0Gain = combined.SumD0Gain,
            CombinedSumD0bGain = combined.SumD0bGain,
            CombinedSumD0bMinusD0 = combined.SumD0bMinusD0,
            CombinedSumD0GainAbsolute = combined.SumD0Absolute,
            CombinedSumD0bGainAbsolute = combined.SumD0bAbsolute,
            MinDotUptime = combined.MinDotUptime,
            MaxControlViolations = combined.MaxViolations,
            NullTestChecked = combined.NullChecked,
            NullTestMaxAbsDelta = combined.NullMaxAbsDelta,
            NullMismatches = combined.NullMismatches,
            WallClockMs = wallClockMs,
            Terms = combined.Terms
        };
    }

    // ---------------------------------------------------------------- episode 装配

    // 裸基线（可带只读候选观测面 / 累计观测窗）。`onGcdCandidates` 只把纯值抄进列表，不碰策略。
    // D3：`pricePlan` 非 null 时把配对扰动/观测接缝挂到同一次推演上（null 时逐位不变）。
    internal static EpisodeResult RunBaseline(
        CeilingFight fight,
        EpisodeOptions episode,
        float[] weights,
        Action<GcdCandidateSnapshot>? onGcdCandidates,
        IReadOnlyList<(long StartMs, long EndMs)>? watchWindows = null,
        PriceEpisodePlan? pricePlan = null)
    {
        var options = watchWindows is null ? episode : episode with { WatchWindows = watchWindows };
        if (pricePlan is not null)
            options = options with { PricePlan = pricePlan };
        var policy = BardPolicy.Create(options.ToPolicyOptions(weights));
        var host = new PolicyRotationHost(
            policy, BardAiRotationEntry.CreateOpenerPlans(), options.OpenerPlanKey,
            onGcdCandidates: onGcdCandidates);
        return new BardEpisodeRunner(policy, host, options.PullReady).Run(options, fight.Scenario);
    }

    // 一场强制续跑：前缀逐帧强制 + 决策点候选 + （可选）之后换 16 槽续跑。没有其它改动。
    // D3：`pricePlan` 语义同 `RunBaseline`。
    internal static EpisodeResult RunForced(
        CeilingFight fight,
        EpisodeOptions episode,
        float[] weights,
        ForcedDecisionPlan plan,
        IReadOnlyList<(long StartMs, long EndMs)>? watchWindows = null,
        Action<GcdCandidateSnapshot>? onGcdCandidates = null,
        PriceEpisodePlan? pricePlan = null)
    {
        var options = watchWindows is null ? episode : episode with { WatchWindows = watchWindows };
        if (pricePlan is not null)
            options = options with { PricePlan = pricePlan };
        var policy = BardPolicy.Create(options.ToPolicyOptions(weights));
        var host = new PolicyRotationHost(
            policy, BardAiRotationEntry.CreateOpenerPlans(), options.OpenerPlanKey,
            onGcdCandidates: onGcdCandidates, forcedDecisions: plan);
        return new BardEpisodeRunner(policy, host, options.PullReady).Run(options, fight.Scenario);
    }

    // 前缀 = 基线在 [0..decisionIndex] 上的选择；decisionIndex 那一帧换成 candidate。
    internal static ForcedDecisionPlan BuildPlan(
        IReadOnlyList<CeilingDecision> decisions, int decisionIndex, BardAction candidate, int? continuationBeamWidth)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        if ((uint)decisionIndex >= (uint)decisions.Count)
            throw new ArgumentOutOfRangeException(nameof(decisionIndex));
        var forced = new List<ForcedDecision>(decisionIndex + 1);
        for (var index = 0; index <= decisionIndex; index++)
        {
            var action = index == decisionIndex ? candidate : decisions[index].Chosen;
            forced.Add(new ForcedDecision(decisions[index].AtMs, BardActions.Of(action).CanonicalId));
        }

        return new ForcedDecisionPlan(forced, continuationBeamWidth);
    }

    // 观测窗只是只读读数：带窗的基线必须与裸基线逐位相同。
    private static void RequireSameRun(CeilingFight fight, EpisodeResult plain, EpisodeResult watched)
    {
        if (plain.ObjectiveValue == watched.ObjectiveValue
            && plain.ExpectedDamage == watched.ExpectedDamage
            && plain.PartyBuffDamage == watched.PartyBuffDamage
            && plain.GcdSubmissions == watched.GcdSubmissions
            && plain.Trace.SequenceEqual(watched.Trace))
        {
            return;
        }

        throw new InvalidDataException(
            $"fight '{fight.Name}': the watch-window baseline is not bit-identical to the plain baseline; "
            + "the cumulative state snapshot used by the null test would belong to another episode.");
    }

    // 决策点：候选快照按 AtMs 去重（同一步求值两次）；只保留基线 trace 里**真的提交了**的 GCD 帧，
    // 而且动作就是快照里的 chosen。起手 plan 的 GCD 没有快照，自然不在内。
    internal static (IReadOnlyList<CeilingDecision> Decisions, int Skipped) CollectDecisions(
        EpisodeResult baseline, IReadOnlyList<GcdCandidateSnapshot> snapshots, int? limit)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(snapshots);
        if (limit is <= 0)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "--decisions must be at least 1.");

        var submitted = new Dictionary<long, uint>(baseline.Trace.Count);
        foreach (var entry in baseline.Trace)
            if (entry.IsGcd)
                submitted[entry.AtMs] = entry.ActionId;

        var decisions = new List<CeilingDecision>();
        var seen = new HashSet<long>();
        var skipped = 0;
        foreach (var snapshot in snapshots)
        {
            if (!seen.Add(snapshot.AtMs))
                continue;
            if (!submitted.TryGetValue(snapshot.AtMs, out var actionId)
                || !BardActions.TryFindByCanonicalId(actionId, out var action)
                || action != snapshot.Chosen)
            {
                skipped++;
                continue;
            }

            var candidates = new List<BardAction>(
                Math.Min(snapshot.Candidates.Count, MaxCandidatesPerDecision));
            foreach (var candidate in snapshot.Candidates)
            {
                if (candidates.Count >= MaxCandidatesPerDecision)
                    break;
                candidates.Add(candidate.Action);
            }

            decisions.Add(new CeilingDecision(snapshot.AtMs, snapshot.Chosen, candidates));
            if (limit is { } cap && decisions.Count >= cap)
                break;
        }

        return (decisions, skipped);
    }

    // ---------------------------------------------------------------- 小工具

    private static double[][] Allocate(IReadOnlyList<CeilingDecision> decisions)
    {
        var arrays = new double[decisions.Count][];
        for (var index = 0; index < decisions.Count; index++)
            arrays[index] = new double[decisions[index].Candidates.Count];
        return arrays;
    }

    private static IReadOnlyList<string>[][] AllocateStrings(IReadOnlyList<CeilingDecision> decisions)
    {
        var arrays = new IReadOnlyList<string>[decisions.Count][];
        for (var index = 0; index < decisions.Count; index++)
            arrays[index] = new IReadOnlyList<string>[decisions[index].Candidates.Count];
        return arrays;
    }

    private static int[][] AllocateInts(IReadOnlyList<CeilingDecision> decisions)
    {
        var arrays = new int[decisions.Count][];
        for (var index = 0; index < decisions.Count; index++)
            arrays[index] = new int[decisions[index].Candidates.Count];
        return arrays;
    }

    private static int CountOgcdAfter(EpisodeResult result, long atMs)
    {
        var count = 0;
        foreach (var entry in result.Trace)
            if (!entry.IsGcd && entry.AtMs > atMs)
                count++;
        return count;
    }

    private static CeilingGainDistribution BuildDistribution(double[] deltas, int[] bestIndices)
    {
        var sorted = (double[])deltas.Clone();
        Array.Sort(sorted);
        var positive = deltas.Count(static delta => delta > 0d);
        var negative = deltas.Count(static delta => delta < 0d);
        var zero = deltas.Count(static delta => delta == 0d);
        var positiveSum = deltas.Where(static delta => delta > 0d).Sum();
        var descending = (double[])deltas.Clone();
        Array.Sort(descending);
        Array.Reverse(descending);
        double? Share(int count) => positiveSum > 0d
            ? descending.Take(count).Sum() / positiveSum
            : null;

        return new CeilingGainDistribution
        {
            Count = deltas.Length,
            Positive = positive,
            Negative = negative,
            Zero = zero,
            Mean = deltas.Average(),
            P50 = Percentile(sorted, 0.50d),
            P90 = Percentile(sorted, 0.90d),
            Max = sorted.Length == 0 ? 0d : sorted[^1],
            Sum = deltas.Sum(),
            PositiveSum = positiveSum,
            BaselineChoiceBestCount = bestIndices.Count(static index => index == 0),
            Top1Share = Share(1),
            Top5Share = Share(5),
            Top10Share = Share(10)
        };
    }

    private static double Percentile(double[] sorted, double fraction)
    {
        if (sorted.Length == 0)
            return 0d;
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return sorted[lower];
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    private static double Relative(double gain, double baselineDamage) =>
        CeilingArithmetic.Relative(gain, baselineDamage)
        ?? throw new InvalidDataException($"baseline damage must be positive, got {baselineDamage:R}.");

    private readonly record struct CeilingWork(int DecisionIndex, int CandidateIndex, bool Strengthened);
}

/// <summary>combined 的纯值（`BuildReport` 之前）。</summary>
internal readonly record struct CeilingCombined(
    double D0Gain,
    double D0bGain,
    double D0Absolute,
    double D0bAbsolute,
    double Baseline,
    double SumD0Gain,
    double SumD0bGain,
    double SumD0bMinusD0,
    double SumD0Absolute,
    double SumD0bAbsolute,
    double MinDotUptime,
    int MaxViolations,
    int NullChecked,
    double NullMaxAbsDelta,
    int NullMismatches,
    IReadOnlyList<CeilingNormalisationTerm> Terms);
