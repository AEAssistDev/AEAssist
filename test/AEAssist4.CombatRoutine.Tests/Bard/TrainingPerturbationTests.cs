using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// C5：**只在训练侧**生效的世界扰动。这里钉四件事：
//   1. (seed, 场景) → 五项偏移是纯函数、逐位可复现，且落在声明的幅度里；
//   2. 同一 (seed, 场景) 的 episode 两次逐位相同；换 seed 至少有一项读数不同；
//   3. 四个可接线的偏移各自落在正确的接缝上（GCD / DoT 相位 / 队友窗 / 目标寿命）；
//   4. 评估命令从真实分发链上拒绝 `--perturb`（退出码 2），默认 EpisodeOptions 没有扰动。
public class TrainingPerturbationTests
{
    // 与其它 episode 测试同一条：研究 profile 要显式放行；`CliOptions.Parse` 会注册 boss 轴目录。
    static TrainingPerturbationTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    // 先验基因组就够：这里量的是可复现与扰动是否真的接上，不是策略好坏。
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    // 不要用 `EpisodeScenario.Free`：它把时长钉死在 150 秒，`EpisodeOptions.DurationMs` 会被它覆盖。
    private static EpisodeScenario ProbeScene => new("perturb-probe");

    [Fact]
    public void TheSameSeedAndScenarioProduceTheSameOffsets()
    {
        var first = TrainingPerturbation.For(7, ProbeScene);
        var second = TrainingPerturbation.For(7, ProbeScene);

        Assert.Equal(first, second);
        Assert.Equal(first.Describe(), second.Describe());
        Assert.Equal(first.GcdDurationMs, second.GcdDurationMs);
    }

    [Fact]
    public void DifferentSeedsAndScenarioNamesChangeTheOffsets()
    {
        var baseline = TrainingPerturbation.For(1, ProbeScene);
        var otherSeed = TrainingPerturbation.For(2, ProbeScene);
        var otherName = TrainingPerturbation.For(1, ProbeScene with { Name = "perturb-probe-2" });

        Assert.NotEqual(baseline.Describe(), otherSeed.Describe());
        Assert.NotEqual(baseline.Describe(), otherName.Describe());
        // 描述里包含全部五项，所以"至少一项不同"就是整行不同；再钉一条可应用项的差。
        Assert.True(
            baseline.GcdSlackMs != otherSeed.GcdSlackMs
            || baseline.DotTickPhaseMs != otherSeed.DotTickPhaseMs
            || baseline.PartySupportStartMs != otherSeed.PartySupportStartMs);
    }

    [Fact]
    public void EveryOffsetStaysInsideItsDeclaredRange()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var perturbation = TrainingPerturbation.For(seed, ProbeScene);

            Assert.InRange(perturbation.DotTickPhaseMs,
                -TrainingPerturbation.DotTickPhaseRangeMs, TrainingPerturbation.DotTickPhaseRangeMs);
            Assert.InRange(perturbation.GcdSlackMs,
                -TrainingPerturbation.GcdSlackRangeMs, TrainingPerturbation.GcdSlackRangeMs);
            Assert.InRange(perturbation.SubmissionDelayMs,
                -TrainingPerturbation.SubmissionDelayRangeMs, TrainingPerturbation.SubmissionDelayRangeMs);
            Assert.InRange(perturbation.PartySupportStartMs,
                -TrainingPerturbation.PartySupportStartRangeMs, TrainingPerturbation.PartySupportStartRangeMs);
            // 没有时间轴目标 = 没有寿命可扰动（当前 shipped 场景就是这一档）。
            Assert.Equal(0, perturbation.TargetLifetimeMs);
            Assert.Equal((long)SimulatedActionSpecs.GcdRecastMs + perturbation.GcdSlackMs,
                perturbation.GcdDurationMs);
        }
    }

    [Fact]
    public void TheTargetLifetimeOffsetIsCappedAtFivePercentOfTheWindow()
    {
        // 20 秒的 add：5 % = 1 000ms < 2 000ms 上限，所以幅度是 1 000。
        var schedule = new FightSchedule(new TimelineSchedule(
            60_000, [], [],
            [new TimelineTarget("add", 100, TimelineTargetRole.Focus, 10_000, 30_000, [])],
            []));
        var scenario = ProbeScene with { Schedule = schedule, DurationMs = 60_000 };

        var seenNonZero = false;
        for (var seed = 0; seed < 100; seed++)
        {
            var offset = TrainingPerturbation.For(seed, scenario).TargetLifetimeMs;
            Assert.InRange(offset, -1_000, 1_000);
            if (offset != 0)
                seenNonZero = true;
        }

        Assert.True(seenNonZero, "100 seeds never produced a non-zero target-lifetime offset");
    }

    [Fact]
    public void TheTargetLifetimeOffsetMovesOnlyDeclaredDespawns()
    {
        var schedule = new FightSchedule(new TimelineSchedule(
            60_000, [], [],
            [
                new TimelineTarget("add", 100, TimelineTargetRole.Focus, 10_000, 30_000, []),
                new TimelineTarget("boss", 7, TimelineTargetRole.Focus, 0, null, []),
            ],
            []));
        var perturbation = new TrainingPerturbation(3, "adds", 0, 0, 0, 0, TargetLifetimeMs: 1_500);

        var shifted = perturbation.ApplyTargetLifetime(schedule);

        Assert.NotSame(schedule, shifted);
        // 只动消失时刻：出现时刻不动，寿命因此 ±offset。
        Assert.Equal(10_000, shifted.Timeline.Targets[0].SpawnMs);
        Assert.Equal(31_500, shifted.Timeline.Targets[0].DespawnMs);
        // 没有 despawn 的目标（打到战斗结束）不动：改它等于改战斗长度。
        Assert.Null(shifted.Timeline.Targets[1].DespawnMs);
        // 原时间轴是纯值：不能被就地改写。
        Assert.Equal(30_000, schedule.Timeline.Targets[0].DespawnMs);

        // 零偏移返回同一个实例：默认路径据此逐位不变。
        var none = perturbation with { TargetLifetimeMs = 0 };
        Assert.Same(schedule, none.ApplyTargetLifetime(schedule));
    }

    [Fact]
    public void ThePartyWindowOffsetMovesOnlyTheSupportStartAndStaysInsideTheCycle()
    {
        var spec = SimulatedPartySpec.Default;
        var perturbation = new TrainingPerturbation(4, "party", 0, 0, 0, PartySupportStartMs: 1_200, TargetLifetimeMs: 0);

        var shifted = perturbation.ApplyPartyWindow(spec);

        Assert.Equal(spec.SupportStartMs + 1_200, shifted.SupportStartMs);
        Assert.Equal(spec.BurstStartMs, shifted.BurstStartMs);
        Assert.Equal(spec.SupportDurationMs, shifted.SupportDurationMs);
        Assert.Equal(spec.CycleMs, shifted.CycleMs);

        // 极端偏移钳在周期内：窗口不能跨过周期边界。
        var clamped = (perturbation with { PartySupportStartMs = 1_000_000 }).ApplyPartyWindow(spec);
        Assert.Equal(spec.CycleMs - spec.SupportDurationMs, clamped.SupportStartMs);

        // 零偏移返回同一个值（record struct 的相等即"没变"）。
        var none = perturbation with { PartySupportStartMs = 0 };
        Assert.Equal(spec, none.ApplyPartyWindow(spec));
    }

    [Fact]
    public void TheSamePerturbationRunsBitIdenticalAndADifferentSeedChangesTheTrace()
    {
        var baseline = RunProbe(seed: 1);
        var again = RunProbe(seed: 1);

        Assert.Equal(baseline.Hash, again.Hash);
        Assert.Equal(baseline.Result.Summary(), again.Result.Summary());
        Assert.Equal(baseline.Result.ObjectiveValue, again.Result.ObjectiveValue);

        // 找一个**可应用偏移**确实不同的 seed（不能只靠 Seed 字段不同）。
        var reference = TrainingPerturbation.For(1, ProbeScene);
        var otherSeed = -1;
        for (var seed = 2; seed < 64; seed++)
        {
            var candidate = TrainingPerturbation.For(seed, ProbeScene);
            if (candidate.GcdSlackMs != reference.GcdSlackMs
                || candidate.DotTickPhaseMs != reference.DotTickPhaseMs
                || candidate.PartySupportStartMs != reference.PartySupportStartMs)
            {
                otherSeed = seed;
                break;
            }
        }

        Assert.True(otherSeed > 0, "no seed with a different applied offset in [2, 64)");
        var other = RunProbe(otherSeed);
        Assert.NotEqual(baseline.Hash, other.Hash);
    }

    [Fact]
    public void TheControlPathRejectsPerturbationOutsideTrain()
    {
        // 真实分发链：评估 / KPI / seeded run 一律退出码 2（不是静默忽略，也不能被 KPI 路径读到）。
        Assert.Equal(2, Program.Main(["eval", "--perturb=1", "--suite=selection", "--allow-research"]));
        Assert.Equal(2, Program.Main(["eval", "kpi", "--perturb=1", "--allow-research"]));
        Assert.Equal(2, Program.Main(["run", "--seed=10000", "--perturb=1"]));
    }

    [Fact]
    public void PerturbationIsOffUnlessTrainingAsksForIt()
    {
        Assert.Null(new EpisodeOptions().PerturbSeed);
        Assert.Null(CliOptions.Parse(["eval", "--suite=selection"]).Episode.PerturbSeed);
        Assert.Null(CliOptions.Parse(["train"]).Episode.PerturbSeed);
        Assert.Equal(7, CliOptions.Parse(["train", "--perturb=7"]).Episode.PerturbSeed);
    }

    private static (EpisodeResult Result, string Hash) RunProbe(int seed)
    {
        var options = new EpisodeOptions(DurationMs: 20_000, PerturbSeed: seed);
        var result = new BardEpisodeRunner(BardPolicy.Create(Prior), options.OpenerPlanKey, options.PullReady)
            .Run(options, ProbeScene);
        return (result, TraceHash(result));
    }

    // 轨迹 + 目标的 FNV-1a 64：同 seed 两跑必须同哈希，换 seed 至少哈希不同。
    private static string TraceHash(EpisodeResult result)
    {
        var hash = 14_695_981_039_346_656_037UL;
        Mix(ref hash, (ulong)result.DurationMs);
        Mix(ref hash, (ulong)BitConverter.DoubleToInt64Bits(result.ObjectiveValue));
        Mix(ref hash, (ulong)BitConverter.DoubleToInt64Bits(result.ExpectedDamage));
        Mix(ref hash, (ulong)BitConverter.DoubleToInt64Bits(result.TotalPotency));
        Mix(ref hash, (ulong)BitConverter.DoubleToInt64Bits(result.PartyBuffDamage));
        foreach (var entry in result.Trace)
        {
            Mix(ref hash, (ulong)entry.AtMs);
            Mix(ref hash, entry.ActionId);
            Mix(ref hash, entry.IsGcd ? 1UL : 0UL);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static void Mix(ref ulong hash, ulong value)
    {
        hash ^= value;
        hash *= 1_099_511_628_211UL;
    }
}

