using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M1：通用 episode runner。seed 是**确定性场景变体 id**，不是随机数：同一 seed 两次必须逐位相同；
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

    // 先验基因组也是一份合法策略：这里量的是"可复现/隔离"，不是策略好坏。
    private static readonly float[] ZeroWeights = BardTuning.Prior.ToWeights();

    [Fact]
    public void TheSameSeedRunsBitIdentical()
    {
        var options = new EpisodeRunOptions(10_001, EpisodeSplit.Validation, new EpisodeOptions(DurationMs: 4_000));

        var first = EpisodeSuite.Run(options, ZeroWeights);
        var second = EpisodeSuite.Run(options, ZeroWeights);

        Assert.Equal(first.Episode.ExpectedDamage, second.Episode.ExpectedDamage);
        Assert.Equal(first.Episode.TotalPotency, second.Episode.TotalPotency);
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
            EpisodeSuite.RunRange(20_000, 20_001, new EpisodeOptions(DurationMs: 2_000), ZeroWeights, tuning: true));
        Assert.Contains("sealed", exception.Message);
    }

    [Fact]
    public void AMismatchedSplitIsRejected()
    {
        var options = new EpisodeRunOptions(10_001, EpisodeSplit.Train, new EpisodeOptions(DurationMs: 2_000));

        Assert.Throws<ArgumentException>(() => EpisodeSuite.Run(options, ZeroWeights));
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
    public void DistinctSeedsCoverDistinctScenarios()
    {
        // 2026-10-25 P0.1 去别名：旧映射用 `&4` 选轴、又用 `%4` 选控制局面，两者完全相关，
        // 于是 40 个 seed 只给出 13 个不同读数——配对 bootstrap 把重复场景当独立样本，
        // 把区间算窄约 1.75 倍。现在轴 5 档 × 控制 4 档 × 时长 201 档（±10 %），
        // 这条钉的下限是：40 个 seed 至少 30 个不同签名。**别把时长抖动删掉**，那是去别名的最后一层。
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 40; seed++)
            signatures.Add(EpisodeScenarios.ForSeed(seed, 120_000).Signature());

        Assert.True(signatures.Count >= 30, $"40 seeds gave only {signatures.Count} distinct scenarios");

        // 光看签名数抓不住"轴和控制又变回相关"——时长抖动还在时签名仍然 ≥30。所以再钉一层：
        // 五档轴 × 四档控制必须真的都打到，(轴,控制) 组合数 ≥12（旧别名只有 8 个格子）。
        var combos = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 40; seed++)
        {
            var scenario = EpisodeScenarios.ForSeed(seed, 120_000);
            combos.Add($"{scenario.Name}|{scenario.BurstBlocked}|{scenario.DotBlocked}|{scenario.BannedActions}");
        }

        Assert.True(combos.Count >= 12, $"axis/control lanes collapsed to {combos.Count} combinations");
    }

    [Fact]
    public void TheSeedJitterKeepsTheDurationWithinTenPercent()
    {
        // 抖动是为了去别名，不是为了改口径：`--episode-ms` 仍然等于"大约这么长"。
        var durations = new HashSet<int>();
        for (var seed = 0; seed < 40; seed++)
        {
            var duration = EpisodeScenarios.ForSeed(seed, 120_000).DurationMs!.Value;
            Assert.InRange(duration, 108_000, 132_000);
            durations.Add(duration);
        }

        // 删掉抖动这条就红：40 个 seed 只剩一个时长（120 000 落在上面的区间里，光看范围抓不住）。
        Assert.True(durations.Count >= 30, $"the jitter collapsed to {durations.Count} distinct durations");
    }

    [Fact]
    public void TheTraceCarriesEveryContractField()
    {
        // 写测试输出目录而不是 `%TEMP%`：本机沙箱里子进程对 Temp 的写入会被拒（与模拟器同一条限制）。
        var path = Path.Combine(AppContext.BaseDirectory, $"episode-{Guid.NewGuid():N}.jsonl");
        try
        {
            EpisodeSuite.Run(
                new EpisodeRunOptions(10_002, EpisodeSplit.Validation, new EpisodeOptions(DurationMs: 3_000), path),
                ZeroWeights);

            var lines = File.ReadAllLines(path);
            Assert.True(lines.Length >= 2, $"expected start+end, got {lines.Length}");

            string[] fields =
            [
                "episodeId", "profileHash", "policy", "scenario", "seed", "split",
                "atMs", "event", "action", "window", "resources", "damage", "pending",
            ];
            foreach (var line in lines)
            {
                using var document = JsonDocument.Parse(line);
                foreach (var field in fields)
                    Assert.True(document.RootElement.TryGetProperty(field, out _), field);
            }

            // 逐事件的 null 语义：start 没有时刻/动作/资源，action 只有动作与窗口，end 只有资源与伤害。
            using var start = JsonDocument.Parse(lines[0]);
            Assert.Equal("start", start.RootElement.GetProperty("event").GetString());
            Assert.Equal(JsonValueKind.Null, start.RootElement.GetProperty("atMs").ValueKind);
            Assert.Equal(JsonValueKind.Null, start.RootElement.GetProperty("action").ValueKind);
            Assert.Equal(JsonValueKind.Null, start.RootElement.GetProperty("resources").ValueKind);
            Assert.Equal(JsonValueKind.Null, start.RootElement.GetProperty("damage").ValueKind);
            Assert.Equal("ai", start.RootElement.GetProperty("policy").GetString());
            Assert.Equal("validation", start.RootElement.GetProperty("split").GetString());
            Assert.Equal(10_002, start.RootElement.GetProperty("seed").GetInt32());
            Assert.Equal("validation:10002", start.RootElement.GetProperty("episodeId").GetString());

            using var end = JsonDocument.Parse(lines[^1]);
            Assert.Equal("end", end.RootElement.GetProperty("event").GetString());
            Assert.NotEqual(JsonValueKind.Null, end.RootElement.GetProperty("atMs").ValueKind);
            Assert.Equal(JsonValueKind.Null, end.RootElement.GetProperty("action").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, end.RootElement.GetProperty("resources").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, end.RootElement.GetProperty("damage").ValueKind);

            var actions = lines[1..^1];
            if (actions.Length > 0)
            {
                using var action = JsonDocument.Parse(actions[0]);
                Assert.Equal("action", action.RootElement.GetProperty("event").GetString());
                Assert.NotEqual(JsonValueKind.Null, action.RootElement.GetProperty("action").ValueKind);
                var window = action.RootElement.GetProperty("window").GetString();
                Assert.True(window is "gcd" or "ogcd", window);
                Assert.Equal(JsonValueKind.Null, action.RootElement.GetProperty("resources").ValueKind);
                Assert.Equal(JsonValueKind.Null, action.RootElement.GetProperty("damage").ValueKind);
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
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
        // 同一个局面跑 10 次 = 10 个样本、1 个局面。区间照样出得来，但**必须同时报 n_eff**：
        // 2026-10-25 之前 `ForSeed` 只有 8 个格子，40 个 seed 只给 13 个不同读数，
        // 于是 bootstrap 把区间算窄约 1.75 倍，而报告里只写着 n=40。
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

        // 40 个 seed 必须给 40 个签名：只比"一个 seed 跟自己"抓不住旧别名（那 8 个格子也是自洽的）。
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 40; seed++)
            signatures.Add(EpisodeScenarios.ForSeed(seed, 120_000).Signature());
        Assert.True(signatures.Count >= 38, $"40 seeds collapsed to {signatures.Count} signatures");
    }

    [Fact]
    public void TheBootstrapWidensTheIntervalWhenOnlyAFewScenariosDiffer()
    {
        // 设计效应修正：`n_eff` 小于样本数时区间必须变宽，而不是把重复局面当独立样本后照旧收窄。
        double[] deltas = [40, -20, 60, -10, 50, -30, 70, -40, 55, -25];
        var naive = PairedStats.Bootstrap(deltas);
        var collapsed = PairedStats.Bootstrap(deltas, effectiveSamples: 2);

        Assert.Equal(Math.Sqrt(5), collapsed.NarrowingFactor, 6);
        Assert.True(collapsed.Upper - collapsed.Mean > naive.Upper - naive.Mean);
        Assert.True(collapsed.Mean - collapsed.Lower > naive.Mean - naive.Lower);
    }

    [Fact]
    public void TrainingScenesPinLuckAndRotateIt()
    {
        // P0.3：训练族每一场都钉死一份运气脚本（同一代里所有候选共享同一份，运气不再是候选间的噪声）；
        // 换代把剖面轮换一格，策略不能只对一种运气过拟合。评测/留出/seed 族**必须**保持不钉，
        // 否则既有读数（以及 ruler 的种子批次）就不再逐位可比。
        var generation = 0;
        var first = EpisodeScenarios.Training(generation, seed: 0);
        var second = EpisodeScenarios.Training(generation + 1, seed: 0);

        Assert.All(first, scenario => Assert.NotNull(scenario.ProcScript));
        Assert.All(second, scenario => Assert.NotNull(scenario.ProcScript));
        // 轮换是 `(场景 + 代) % 3`：代 +1 时每一场都换到下一档（同一代内所有候选仍然一致）。
        Assert.All(
            Enumerable.Range(0, first.Length),
            index => Assert.NotEqual(first[index].ProcScript, second[index].ProcScript));

        Assert.All(EpisodeScenarios.Selection(), scenario => Assert.Null(scenario.ProcScript));
        Assert.All(EpisodeScenarios.HeldOut, scenario => Assert.Null(scenario.ProcScript));
        Assert.Null(EpisodeScenarios.ForSeed(0, 120_000).ProcScript);
    }

    [Fact]
    public void TheSamePinnedScriptGivesTheSameReading()
    {
        // 这条就是"运气噪声消失"的性质：同一场 + 同一份脚本跑两遍，整份读数逐位相同。
        var scenario = EpisodeScenarios.Training(0, seed: 0)[0];
        var episode = new EpisodeOptions(
            DurationMs: 150_000,
            OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));
        var weights = BardTuning.Prior.ToWeights();

        var first = new BardEpisodeRunner(BardPolicy.Create(weights), episode.OpenerPlanKey).Run(episode, scenario);
        var second = new BardEpisodeRunner(BardPolicy.Create(weights), episode.OpenerPlanKey).Run(episode, scenario);
        Assert.Equal(first.Summary(), second.Summary());
        Assert.Equal(first.ObjectiveValue, second.ObjectiveValue);

        // 同一场只换运气剖面，目标必须分开：脚本真的接进了推演（否则这条会逐位相同）。
        var optimistic = scenario with { ProcScript = EpisodeScenarios.LuckProfiles[2] };
        var different = new BardEpisodeRunner(BardPolicy.Create(weights), episode.OpenerPlanKey).Run(episode, optimistic);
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

