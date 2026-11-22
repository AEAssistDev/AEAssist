using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 通用 episode runner。seed 是确定性场景变体 id，不是随机数：同一 seed 两次必须逐位相同；
// split 只决定归属，sealed/stress 在调参入口上直接拒绝；JSONL 的键集固定（读不到写 null）。
public class EpisodeRunnerTests
{
    // 机制 profile 仍是研究口径：与命令行 `--allow-research` 同一个开关，这里显式选择研究模式。
    // 放在静态构造里只跑一次；`Configure` 幂等。
    static EpisodeRunnerTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        // `EpisodeScenarios.Training` 会取 `lindwurm` boss 轴（数据文件）：与 `DeathScenarioTests`
        // 同一条注册链（`CliOptions.Parse` 先 `LoadDirectory` 再 `Resolve`），否则 `Training` 当场抛。
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void TheSameSeedRunsBitIdentical()
    {
        var options = new EpisodeRunOptions(10_001, EpisodeSplit.Validation, new EpisodeOptions(DurationMs: 4_000));

        var first = EpisodeSuite.Run(options);
        var second = EpisodeSuite.Run(options);

        Assert.Equal(first.Episode.ExpectedDamage, second.Episode.ExpectedDamage);
        Assert.Equal(first.Episode.TotalPotency, second.Episode.TotalPotency);
        Assert.Equal(first.Episode.WeightedPotency, second.Episode.WeightedPotency);
        Assert.Equal(first.Episode.GcdSubmissions, second.Episode.GcdSubmissions);
        Assert.Equal(first.Episode.OgcdSubmissions, second.Episode.OgcdSubmissions);
        Assert.Equal(first.Episode.Trace.Count, second.Episode.Trace.Count);
    }

    [Theory]
    [InlineData(0, EpisodeSplit.Train)]
    [InlineData(9_999, EpisodeSplit.Train)]
    [InlineData(10_000, EpisodeSplit.Validation)]
    [InlineData(10_999, EpisodeSplit.Validation)]
    [InlineData(20_000, EpisodeSplit.Sealed)]
    [InlineData(21_999, EpisodeSplit.Sealed)]
    [InlineData(30_000, EpisodeSplit.Stress)]
    public void TheSeedRangeDecidesTheSplit(int seed, EpisodeSplit expected) =>
        Assert.Equal(expected, EpisodeSplits.Of(seed));

    [Theory]
    [InlineData(11_000)]
    [InlineData(19_999)]
    [InlineData(22_000)]
    [InlineData(31_000)]
    public void SeedsOutsideTheRangesAreRejected(int seed) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EpisodeSplits.Of(seed));

    [Fact]
    public void SealedAndStressAreNotTunable()
    {
        Assert.True(EpisodeSplits.IsTuningAllowed(EpisodeSplit.Train));
        Assert.True(EpisodeSplits.IsTuningAllowed(EpisodeSplit.Validation));
        Assert.False(EpisodeSplits.IsTuningAllowed(EpisodeSplit.Sealed));
        Assert.False(EpisodeSplits.IsTuningAllowed(EpisodeSplit.Stress));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            EpisodeSuite.RunRange(20_000, 20_001, new EpisodeOptions(DurationMs: 2_000), tuning: true));
        Assert.Contains("sealed", exception.Message);
    }

    [Fact]
    public void AMismatchedSplitIsRejected()
    {
        var options = new EpisodeRunOptions(10_001, EpisodeSplit.Train, new EpisodeOptions(DurationMs: 2_000));

        Assert.Throws<ArgumentException>(() => EpisodeSuite.Run(options));
    }

    [Fact]
    public void TheSeedIsDeterministic()
    {
        var first = EpisodeScenarios.ForSeed(10_003, 3_000);
        var second = EpisodeScenarios.ForSeed(10_003, 3_000);

        Assert.Equal(first.Name, second.Name);
        Assert.Equal(first.DurationMs, second.DurationMs);
        Assert.Equal(first.BurstBlocked, second.BurstBlocked);
        Assert.Equal(first.DotBlocked, second.DotBlocked);
        Assert.Equal(first.BannedActions, second.BannedActions);
    }

    [Fact]
    public void TheBootstrapIsDeterministicAndBracketsTheMean()
    {
        double[] deltas = [1, 2, 3, 4, 5];

        var first = PairedStats.Bootstrap(deltas);
        var second = PairedStats.Bootstrap(deltas);

        Assert.Equal(first, second);
        Assert.Equal(3d, first.Mean, 9);
        Assert.True(first.Lower <= first.Mean);
        Assert.True(first.Mean <= first.Upper);
    }

    [Fact]
    public void TheBootstrapSaysHowManyDistinctScenariosItReallyHas()
    {
        // 同一个局面跑 10 次 = 10 个样本、1 个局面。区间照样出得来，但必须同时报 n_eff：
        // 只写 n=40 会让 bootstrap 把重复局面当独立样本，区间算窄约 1.75 倍。
        double[] deltas = [100, 100, 100, 100, 100, 100, 100, 100, 100, 100];

        var naive = PairedStats.Bootstrap(deltas);
        var honest = PairedStats.Bootstrap(deltas, effectiveSamples: 1);

        Assert.Equal(10, naive.Samples);
        Assert.Equal(10, naive.EffectiveSamples);
        Assert.Equal(1, honest.EffectiveSamples);
        Assert.Equal(Math.Sqrt(10), honest.NarrowingFactor, 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => PairedStats.Bootstrap(deltas, effectiveSamples: 11));
    }

    [Fact]
    public void TwoSeedsWithTheSameScenarioShareTheSignature()
    {
        // `n_eff` 靠签名去重：同一 seed 必须同签名，不同局面必须不同签名（否则去重去错）。
        Assert.Equal(
            EpisodeScenarios.ForSeed(7, 120_000).Signature(),
            EpisodeScenarios.ForSeed(7, 120_000).Signature());
        Assert.NotEqual(
            EpisodeScenarios.ForSeed(7, 120_000).Signature(),
            EpisodeScenarios.ForSeed(7, 121_000).Signature());

        // 40 个 seed 必须给 40 个签名：只比"一个 seed 跟自己"抓不住轴与控制相关（那种映射本身自洽）。
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 40; seed++)
            signatures.Add(EpisodeScenarios.ForSeed(seed, 120_000).Signature());
        Assert.True(signatures.Count >= 38, $"40 seeds collapsed to {signatures.Count} signatures");
    }

    [Fact]
    public void TheBootstrapWidensTheIntervalWhenOnlyAFewScenariosDiffer()
    {
        // 设计效应修正：`n_eff` 小于样本数时区间必须变宽，而不是把重复局面当独立样本、仍按 n 收窄。
        double[] deltas = [40, -20, 60, -10, 50, -30, 70, -40, 55, -25];
        var naive = PairedStats.Bootstrap(deltas);
        var collapsed = PairedStats.Bootstrap(deltas, effectiveSamples: 2);

        Assert.Equal(Math.Sqrt(5), collapsed.NarrowingFactor, 6);
        Assert.True(collapsed.Upper - collapsed.Mean > naive.Upper - naive.Mean);
        Assert.True(collapsed.Mean - collapsed.Lower > naive.Mean - naive.Lower);
    }

    [Fact]
    public void TheSamePinnedScriptGivesTheSameReading()
    {
        // 这条就是"运气噪声消失"的性质：同一场 + 同一份脚本跑两遍，整份读数逐位相同。
        var scenario = EpisodeScenarios.Training(0, seed: 0)[0];
        var episode = new EpisodeOptions(
            DurationMs: 150_000,
            OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));

        var first = new BardEpisodeRunner(BardPolicy.Create(), episode.OpenerPlanKey).Run(episode, scenario);
        var second = new BardEpisodeRunner(BardPolicy.Create(), episode.OpenerPlanKey).Run(episode, scenario);
        Assert.Equal(first.Summary(), second.Summary());
        Assert.Equal(first.ObjectiveValue, second.ObjectiveValue);

        // 同一场只换运气剖面，目标必须分开：脚本真的接进了推演（否则这条会逐位相同）。
        var optimistic = scenario with { ProcScript = EpisodeScenarios.LuckProfiles[2] };
        var different = new BardEpisodeRunner(BardPolicy.Create(), episode.OpenerPlanKey).Run(episode, optimistic);
        Assert.NotEqual(first.ObjectiveValue, different.ObjectiveValue);
    }

    [Fact]
    public void ASceneSignatureSeparatesLuckProfiles()
    {
        // 签名也是 `n_eff` 的去重键：只差钉住的脚本必须算两场，同一份脚本两次必须同签名。
        var plain = EpisodeScenario.Free;
        var pessimistic = plain with { ProcScript = EpisodeScenarios.LuckProfiles[0] };
        var typical = plain with { ProcScript = EpisodeScenarios.LuckProfiles[1] };
        var again = plain with { ProcScript = EpisodeScenarios.LuckProfiles[0] };

        Assert.NotEqual(plain.Signature(), pessimistic.Signature());
        Assert.NotEqual(pessimistic.Signature(), typical.Signature());
        Assert.Equal(pessimistic.Signature(), again.Signature());
    }
}

