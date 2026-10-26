using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// D0（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` §D0）的接缝与算术：
//
//   1. 空强制列表 == 没有接缝（逐位相同）；强制基线前缀重放 == 基线（逐位相同）；
//   2. 候选枚举 = 决策帧上策略自己的 ready GCD 候选面，顺序确定、上限 20；
//   3. 120 秒折算 / 子样 / 门判定是纯函数（合成数字直接算）；
//   4. worker 数只改墙钟、不改读数（1 vs 2 逐位相同）；
//   5. CLI 接线：`--decisions` cap、坏 fight / 缺 `--generated-on` → 退出码 2。
//
// 端到端用 15 秒的 free 变体（不是 150 秒的正式场）：几秒内跑完，读数结构与正式跑相同。
public class CeilingTests
{
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    private static EpisodeScenario ShortFree => EpisodeScenario.Free with { DurationMs = 15_000 };

    private static EpisodeOptions ShortEpisode => new(
        DurationMs: 15_000,
        OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));

    // Selection() 会解析 lindwurm 轴；测试直接调训练器时也要先把 Schedules 目录注册进来。
    private static void EnsureSchedules() =>
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

    // ---------------------------------------------------------------- 接缝等价

    [Fact]
    public void EmptyForcedPlanIsByteIdenticalToNoSeam()
    {
        EnsureSchedules();
        var scenario = ShortFree;
        var episode = ShortEpisode;
        var plain = new BardEpisodeRunner(
                BardPolicy.Create(episode.ToPolicyOptions(Prior)), episode.OpenerPlanKey, episode.PullReady)
            .Run(episode, scenario);

        var policy = BardPolicy.Create(episode.ToPolicyOptions(Prior));
        var plan = new ForcedDecisionPlan([]);
        var host = new PolicyRotationHost(
            policy, BardAiRotationEntry.CreateOpenerPlans(), episode.OpenerPlanKey, forcedDecisions: plan);
        var forcedEmpty = new BardEpisodeRunner(policy, host, episode.PullReady).Run(episode, scenario);

        Assert.Equal(plain.ObjectiveValue, forcedEmpty.ObjectiveValue);
        Assert.Equal(plain.ExpectedDamage, forcedEmpty.ExpectedDamage);
        Assert.Equal(plain.PartyBuffDamage, forcedEmpty.PartyBuffDamage);
        Assert.Equal(plain.GcdSubmissions, forcedEmpty.GcdSubmissions);
        Assert.Equal(plain.OgcdSubmissions, forcedEmpty.OgcdSubmissions);
        Assert.Equal(plain.Trace.Count, forcedEmpty.Trace.Count);
        Assert.Equal(plain.DotUptime, forcedEmpty.DotUptime);
        Assert.Equal(plain.ControlViolations, forcedEmpty.ControlViolations);
        Assert.Equal(0, plan.ForcedApplied);
        Assert.Equal(0, plan.ForcedMisses);
    }

    [Fact]
    public void ForcedBaselinePrefixReplayIsByteIdenticalToTheBaseline()
    {
        EnsureSchedules();
        var scenario = ShortFree;
        var episode = ShortEpisode;
        var observed = RunObserved(episode, scenario);
        var decisions = CeilingHarness.CollectDecisions(observed.Baseline, observed.Snapshots, limit: null).Decisions;
        Assert.NotEmpty(decisions);

        foreach (var index in new[] { 0, decisions.Count - 1 })
        {
            var plan = CeilingHarness.BuildPlan(decisions, index, decisions[index].Chosen, continuationBeamWidth: null);
            var replay = RunForced(episode, scenario, plan);
            Assert.Equal(observed.Baseline.ObjectiveValue, replay.ObjectiveValue);
            Assert.Equal(observed.Baseline.ExpectedDamage, replay.ExpectedDamage);
            Assert.Equal(observed.Baseline.PartyBuffDamage, replay.PartyBuffDamage);
            Assert.Equal(observed.Baseline.GcdSubmissions, replay.GcdSubmissions);
            Assert.Equal(0, plan.ForcedMisses);
            Assert.Equal(index + 1, plan.ForcedApplied);
        }
    }

    // ---------------------------------------------------------------- 候选枚举

    [Fact]
    public void CandidateEnumerationIsDeterministicOrderedAndCapped()
    {
        EnsureSchedules();
        var episode = ShortEpisode;
        var first = RunObserved(episode, ShortFree);
        var decisions = CeilingHarness.CollectDecisions(first.Baseline, first.Snapshots, limit: null).Decisions;
        Assert.NotEmpty(decisions);

        var second = RunObserved(episode, ShortFree);
        var again = CeilingHarness.CollectDecisions(second.Baseline, second.Snapshots, limit: null).Decisions;
        Assert.Equal(decisions.Count, again.Count);
        for (var index = 0; index < decisions.Count; index++)
        {
            Assert.Equal(decisions[index].AtMs, again[index].AtMs);
            Assert.Equal(decisions[index].Chosen, again[index].Chosen);
            Assert.Equal(
                decisions[index].Candidates.ToArray(),
                again[index].Candidates.ToArray());
        }
        long previous = -1;
        foreach (var decision in decisions)
        {
            Assert.True(decision.AtMs > previous, "decision frames must be strictly increasing");
            previous = decision.AtMs;
            Assert.InRange(decision.Candidates.Count, 1, CeilingHarness.MaxCandidatesPerDecision);
            // 快照按分数降序排好，chosen 就是第一条（`BardPolicy.Select` 的 tie 语义）。
            Assert.Equal(decision.Chosen, decision.Candidates[0]);
        }

        // cap 只截断、不重排：前 N 条与完整列表的前 N 条逐位相同。
        var capped = CeilingHarness.CollectDecisions(first.Baseline, first.Snapshots, limit: 2).Decisions;
        Assert.Equal(Math.Min(2, decisions.Count), capped.Count);
        for (var index = 0; index < capped.Count; index++)
        {
            Assert.Equal(decisions[index].AtMs, capped[index].AtMs);
            Assert.Equal(decisions[index].Chosen, capped[index].Chosen);
            Assert.Equal(decisions[index].Candidates.ToArray(), capped[index].Candidates.ToArray());
        }
    }

    // ---------------------------------------------------------------- 算术

    [Fact]
    public void WeightedNormalisationMatchesTheAggregateFormula()
    {
        double[] weights = [2d, 1.5d];
        double[] values = [319.51d, 1_000d];
        long[] durations = [150_000, 378_400];

        var horizonFree = 120_000d / 150_000d;
        var horizonLindwurm = 120_000d / 378_400d;
        var expected = ((2d * 319.51d * horizonFree) + (1.5d * 1_000d * horizonLindwurm)) / 3.5d;
        Assert.Equal(expected, CeilingArithmetic.Weighted(weights, values, durations), 10);

        Assert.Equal([0, 4, 8], CeilingArithmetic.SubsampleIndices(10, 0.25d));
        Assert.Equal(4, CeilingArithmetic.SubsampleStride(0.25d));
        Assert.Equal(1, CeilingArithmetic.SubsampleStride(1d));
        Assert.Throws<ArgumentOutOfRangeException>(() => CeilingArithmetic.SubsampleStride(0d));
        Assert.Throws<ArgumentOutOfRangeException>(() => CeilingArithmetic.SubsampleStride(1.01d));
    }

    [Fact]
    public void GateIsThePlanCriterionAtTheBoundary()
    {
        Assert.True(CeilingArithmetic.Decide(0.003d, 0.95d, 0).Pass);
        Assert.False(CeilingArithmetic.Decide(0.00299d, 1d, 0).Pass);
        Assert.False(CeilingArithmetic.Decide(0.01d, 0.9499d, 0).Pass);
        Assert.False(CeilingArithmetic.Decide(0.01d, 1d, 1).Pass);
        Assert.Contains("0.3%", CeilingGate.Criterion, StringComparison.Ordinal);
        Assert.Contains("95%", CeilingGate.Criterion, StringComparison.Ordinal);
        Assert.Contains("ControlViolations = 0", CeilingGate.Criterion, StringComparison.Ordinal);
    }

    [Fact]
    public void CombinedReadingUsesSelectionWeightsAnd120SecondNormalisation()
    {
        var free = Reading("free", durationMs: 150_000, weight: 2d, baseline: 42_812d,
            sequentialObjective: 43_000d, strengthenedObjective: 43_500d,
            sumD0Absolute: 319.51d, sumD0bAbsolute: 650d, sumD0SubAbsolute: 300d,
            dot: 1d, violations: 0);
        var lindwurm = Reading("lindwurm", durationMs: 390_000, weight: 1.5d, baseline: 101_779d,
            sequentialObjective: 102_000d, strengthenedObjective: 102_500d,
            sumD0Absolute: 0d, sumD0bAbsolute: 0d, sumD0SubAbsolute: 0d,
            dot: 0.99d, violations: 0);

        var combined = CeilingHarness.Combine([free, lindwurm]);
        var expectedBaseline = ((2d * 42_812d * (120_000d / 150_000d))
                                + (1.5d * 101_779d * (120_000d / 390_000d))) / 3.5d;
        var expectedD0Absolute = ((2d * (43_000d - 42_812d) * (120_000d / 150_000d))
                                  + (1.5d * (102_000d - 101_779d) * (120_000d / 390_000d))) / 3.5d;
        Assert.Equal(expectedBaseline, combined.Baseline, 8);
        Assert.Equal(expectedD0Absolute / expectedBaseline, combined.D0Gain, 10);
        Assert.Equal((319.51d * 2d * 0.8d) / 3.5d / expectedBaseline, combined.SumD0Gain, 10);
        Assert.Equal(0.99d, combined.MinDotUptime);
        Assert.Equal(0, combined.MaxViolations);
        Assert.Equal(2, combined.Terms.Count);
        Assert.Equal(120_000d / 150_000d, combined.Terms[0].Horizon, 10);
    }

    // ---------------------------------------------------------------- 并行确定性

    [Fact]
    public void WorkerCountChangesOnlyTheWallClock()
    {
        EnsureSchedules();
        var fight = new CeilingFight("free", ShortFree, 1d);
        var single = CeilingHarness.RunFight(
            fight, ShortEpisode, Prior, workers: 1, subsample: 0.5d, decisionLimit: 1);
        var dual = CeilingHarness.RunFight(
            fight, ShortEpisode, Prior, workers: 2, subsample: 0.5d, decisionLimit: 1);

        Assert.Equal(1, single.Decisions);
        Assert.Equal(single.BaselineDamage, dual.BaselineDamage);
        Assert.Equal(single.D0Absolute, dual.D0Absolute);
        Assert.Equal(single.D0bAbsolute, dual.D0bAbsolute);
        Assert.Equal(single.SumArm.D0GainAbsolute, dual.SumArm.D0GainAbsolute);
        Assert.Equal(single.SumArm.D0bGainAbsolute, dual.SumArm.D0bGainAbsolute);
        Assert.Equal(single.SumArm.D0OnSubsampleAbsolute, dual.SumArm.D0OnSubsampleAbsolute);
        Assert.Equal(single.D0Gain, dual.D0Gain);
        Assert.Equal(single.D0bGain, dual.D0bGain);
        Assert.Equal(single.CandidatesPerDecision, dual.CandidatesPerDecision);
        Assert.Equal(single.SumArm.CandidateRollouts, dual.SumArm.CandidateRollouts);
        Assert.Equal(single.Sequential.Objective, dual.Sequential.Objective);
        Assert.Equal(single.SequentialStrengthened.Objective, dual.SequentialStrengthened.Objective);
        Assert.Equal(single.Sequential.Steps, dual.Sequential.Steps);
        Assert.Equal(single.Sequential.NullChecked, dual.Sequential.NullChecked);
        Assert.Equal(single.Sequential.NullMismatches, dual.Sequential.NullMismatches);
        Assert.Equal(single.SequentialStrengthened.NullMismatches, dual.SequentialStrengthened.NullMismatches);
        Assert.Equal(single.DotUptime, dual.DotUptime);
        Assert.Equal(single.ControlViolations, dual.ControlViolations);

        // 顺序臂的逐步空值自检：强制轨迹自己的选择必须复现当前轨迹。
        Assert.Equal(single.Sequential.Steps, single.Sequential.NullChecked);
        Assert.Equal(0, single.Sequential.NullMismatches);
        Assert.Equal(0d, single.Sequential.NullMaxAbsDelta);
        Assert.Equal(single.SequentialStrengthened.Steps, single.SequentialStrengthened.NullChecked);
        Assert.Equal(0, single.SequentialStrengthened.NullMismatches);
        Assert.Equal(0d, single.SequentialStrengthened.NullMaxAbsDelta);
    }

    // ---------------------------------------------------------------- CLI

    [Fact]
    public void CeilingCliRequiresGeneratedOn()
    {
        var exit = Program.Main(
            ["eval", "ceiling", "--fights=free", "--decisions=1", "--workers=2"]);
        Assert.Equal(2, exit);
    }

    [Fact]
    public void CeilingCliRejectsAnUnknownFightWithExitCodeTwo()
    {
        var exit = Program.Main(
            ["eval", "ceiling", "--fights=not-a-fight", "--decisions=1", "--workers=2",
                "--generated-on=2026-10-26"]);
        Assert.Equal(2, exit);
    }

    [Fact]
    public void CeilingCliWritesTheContractForATinyRun()
    {
        EnsureSchedules();
        using var directory = new TemporaryDirectory("ceiling-cli");
        var exit = Program.Main(
            ["eval", "ceiling", "--fights=free", "--decisions=1", "--workers=4",
                "--generated-on=2026-10-26", $"--out={directory.Path}"]);
        Assert.Equal(0, exit);

        var jsonPath = Path.Combine(directory.Path, "ceiling.json");
        Assert.True(File.Exists(jsonPath));
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(jsonPath));
        var root = document.RootElement;
        Assert.Equal("brd-ceiling-v1", root.GetProperty("schema").GetString());
        Assert.Equal("2026-10-26", root.GetProperty("generatedOn").GetString());
        var fight = root.GetProperty("fights")[0];
        Assert.Equal("free", fight.GetProperty("fight").GetString());
        Assert.Equal(1, fight.GetProperty("decisions").GetInt32());
        Assert.True(fight.GetProperty("candidatesPerDecision").GetDouble() > 0d);
        Assert.True(fight.GetProperty("baselineDamage").GetDouble() > 0d);
        Assert.Equal(0, fight.GetProperty("controlViolations").GetInt32());
        var combined = root.GetProperty("combined");
        Assert.True(combined.GetProperty("gate").TryGetProperty("pass", out _));
        Assert.True(File.Exists(Path.Combine(directory.Path, "ceiling.md")));
    }

    // ---------------------------------------------------------------- 夹具

    private static (EpisodeResult Baseline, List<GcdCandidateSnapshot> Snapshots) RunObserved(
        EpisodeOptions episode, EpisodeScenario scenario)
    {
        var snapshots = new List<GcdCandidateSnapshot>();
        var policy = BardPolicy.Create(episode.ToPolicyOptions(Prior));
        var host = new PolicyRotationHost(
            policy, BardAiRotationEntry.CreateOpenerPlans(), episode.OpenerPlanKey,
            onGcdCandidates: snapshot =>
            {
                // 同一帧求值两次：按 AtMs 去重，取第一条。
                if (snapshots.Count == 0 || snapshots[^1].AtMs != snapshot.AtMs)
                    snapshots.Add(snapshot);
            });
        var baseline = new BardEpisodeRunner(policy, host, episode.PullReady).Run(episode, scenario);
        return (baseline, snapshots);
    }

    private static EpisodeResult RunForced(EpisodeOptions episode, EpisodeScenario scenario, ForcedDecisionPlan plan)
    {
        var policy = BardPolicy.Create(episode.ToPolicyOptions(Prior));
        var host = new PolicyRotationHost(
            policy, BardAiRotationEntry.CreateOpenerPlans(), episode.OpenerPlanKey, forcedDecisions: plan);
        return new BardEpisodeRunner(policy, host, episode.PullReady).Run(episode, scenario);
    }

    private static CeilingFightReading Reading(
        string fight, long durationMs, double weight, double baseline,
        double sequentialObjective, double strengthenedObjective,
        double sumD0Absolute, double sumD0bAbsolute, double sumD0SubAbsolute,
        double dot, int violations)
    {
        var distribution = new CeilingGainDistribution
        {
            Count = 4,
            Positive = 4,
            Negative = 0,
            Zero = 0,
            Mean = sumD0Absolute / 4d,
            P50 = 1d,
            P90 = 2d,
            Max = 3d,
            Sum = sumD0Absolute,
            PositiveSum = sumD0Absolute,
            BaselineChoiceBestCount = 0,
            Top1Share = 0.5d,
            Top5Share = 1d,
            Top10Share = 1d
        };
        return new CeilingFightReading
        {
            Fight = fight,
            DurationMs = durationMs,
            Weight = weight,
            BaselineDamage = baseline,
            BaselineExpectedDamage = baseline,
            BaselinePartyBuffDamage = 0d,
            BaselineDotUptime = dot,
            BaselineControlViolations = violations,
            Decisions = 4,
            CandidatesPerDecision = 6d,
            CandidateCountMin = 5,
            CandidateCountMax = 7,
            SumArm = new CeilingSumArm
            {
                Decisions = 4,
                CandidateRollouts = 24,
                D0GainAbsolute = sumD0Absolute,
                D0bGainAbsolute = sumD0bAbsolute,
                D0OnSubsampleAbsolute = sumD0SubAbsolute,
                D0Gain = sumD0Absolute / baseline,
                D0bGain = sumD0bAbsolute / baseline,
                D0bMinusD0 = (sumD0bAbsolute - sumD0SubAbsolute) / baseline,
                NullChecked = 4,
                NullMaxAbsDelta = 0d,
                NullMeanAbsDelta = 0d,
                NullStateMismatches = 0,
                NullTraceMismatches = 0,
                NullDecisionMismatches = 0,
                ForcedApplied = 24,
                ForcedMisses = 0,
                SubsampleDecisions = 1,
                OgcdCountChanged = 0,
                Distribution = distribution,
                DecisionDetails = [],
                TopGains = [],
                D0bDifferences = []
            },
            Sequential = SequentialArm("d0", baseline, sequentialObjective, dot, violations, steps: 4),
            SequentialStrengthened = SequentialArm("d0b", baseline, strengthenedObjective, dot, violations, steps: 4),
            StepComparisons = [],
            WallClockMs = 1
        };
    }

    private static CeilingSequentialArm SequentialArm(
        string arm, double baseline, double objective, double dot, int violations, int steps) => new()
        {
            Arm = arm,
            Steps = steps,
            StepDetails = [],
            Objective = objective,
            BaselineObjective = baseline,
            DotUptime = dot,
            ControlViolations = violations,
            ChangedSteps = 2,
            LocalDeltaSum = objective - baseline,
            NullChecked = steps,
            NullMismatches = 0,
            NullMaxAbsDelta = 0d,
            ForcedMisses = 0,
            WallClockMs = 1
        };
}
