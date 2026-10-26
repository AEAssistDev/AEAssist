using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// D3（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` §D3）的门：
//
//   1. 价格层的**叶子增量**逐项等于契约公式（含 DoT 的 25/20 缩放与 GCD 槽单独减）；
//   2. 全 0 价格 == 没有价格层（整条 episode 逐位相同）——加的全是 0，不改任何比较；
//   3. 非负约束：负系数 / 非有限值 `IsValid` 判 false，装载端拒绝；
//   4. NNLS 在小合成样本上恢复斜率；负斜率被压到 0（Lawson–Hanson 的主动集行为）；
//   5. `prices.json` 写入 → 装载往返一致；改一个系数但留旧 `pricesHash` → 装载抛；
//      两次同输入落盘逐字节相同；
//   6. 观测帧接缝不扰动世界：带 probe 的 episode 与裸 episode 逐位相同；
//   7. CLI：缺 `--generated-on` / 坏 fight / 对 `eval ceiling` 传 `--prices` → 退出码 2。
//
// 端到端用 15 秒的 free 变体（不是 150 秒的正式场），几秒内跑完；拟合本身的读数不在这里（`eval prices`
// 是证据，不是单测）。
public class PriceFitTests
{
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    private static EpisodeScenario ShortFree => EpisodeScenario.Free with { DurationMs = 15_000 };

    private static EpisodeOptions ShortEpisode => new(
        DurationMs: 15_000,
        OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));

    private static void EnsureSchedules() =>
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

    // ---------------------------------------------------------------- 叶子公式

    [Fact]
    public void LeafAdjustmentMatchesTheContractFormula()
    {
        var roll = new BardRollout
        {
            SoulVoice = 80,
            Repertoire = 2,
            CausticRemainingMs = 9_000,
            StormRemainingMs = 9_000,
            RagingRemainingMs = 5_000,
            BattleVoiceRemainingMs = 3_000,
            RadiantFinaleRemainingMs = 0,
        };
        var prices = new BardPrices(
            SoulVoicePoint: 1d,
            RepertoireStack: 10d,
            DotThreeSecondRemaining: 20d,
            WindowSecond: 30d,
            GcdOpportunity: 100d);

        // DoT 单位 = 剩余 / 3000 × 实际跳伤 / 20：caustic 3 块 × 1 + storm 3 块 × 1.25 = 6.75。
        var dots = ((9_000d / 3_000d) * 1d) + ((9_000d / 3_000d) * (25d / 20d));
        var expected = (1d * 80d) + (10d * 2d) + (20d * dots) + (30d * 5d) - (100d * 7d);
        Assert.Equal(expected, prices.LeafAdjustment(in roll, usedGcdSlots: 7), 10);
    }

    [Fact]
    public void NonNegativeValidationRejectsNegativeAndNonFiniteCoefficients()
    {
        Assert.True(new BardPrices(0d, 0d, 0d, 0d, 0d).IsValid);
        Assert.False(new BardPrices(-0.1d, 0d, 0d, 0d, 0d).IsValid);
        Assert.False(new BardPrices(0d, 0d, 0d, double.NaN, 0d).IsValid);
        Assert.False(new BardPrices(0d, 0d, 0d, 0d, double.PositiveInfinity).IsValid);
    }

    [Fact]
    public void ZeroPricesAreByteIdenticalToHavingNoPriceLayer()
    {
        EnsureSchedules();
        var episode = ShortEpisode;
        var plain = new BardEpisodeRunner(
                BardPolicy.Create(episode.ToPolicyOptions(Prior)), episode.OpenerPlanKey, episode.PullReady)
            .Run(episode, ShortFree);

        var pricedEpisode = episode with { Prices = new BardPrices(0d, 0d, 0d, 0d, 0d) };
        var priced = new BardEpisodeRunner(
                BardPolicy.Create(pricedEpisode.ToPolicyOptions(Prior)), pricedEpisode.OpenerPlanKey,
                pricedEpisode.PullReady)
            .Run(pricedEpisode, ShortFree);

        Assert.Equal(plain.ObjectiveValue, priced.ObjectiveValue);
        Assert.Equal(plain.GcdSubmissions, priced.GcdSubmissions);
        Assert.Equal(plain.OgcdSubmissions, priced.OgcdSubmissions);
        Assert.Equal(plain.Trace.ToArray(), priced.Trace.ToArray());
        Assert.Equal(plain.Decisions.Count, priced.Decisions.Count);
    }

    [Fact]
    public void PricesAreOffByDefault()
    {
        Assert.Null(new BardPolicyOptions().Prices);
        Assert.Null(new EpisodeOptions().Prices);
    }

    // ---------------------------------------------------------------- 观测接缝

    [Fact]
    public void ProbeOnlyPlanIsByteIdenticalToThePlainEpisode()
    {
        EnsureSchedules();
        var episode = ShortEpisode;
        var snapshots = new List<GcdCandidateSnapshot>();
        var plainPolicy = BardPolicy.Create(episode.ToPolicyOptions(Prior));
        var plainHost = new PolicyRotationHost(
            plainPolicy, BardAiRotationEntry.CreateOpenerPlans(), episode.OpenerPlanKey,
            onGcdCandidates: snapshots.Add);
        var plain = new BardEpisodeRunner(plainPolicy, plainHost, episode.PullReady).Run(episode, ShortFree);
        var decisions = CeilingHarness.CollectDecisions(plain, snapshots, limit: null).Decisions;
        Assert.NotEmpty(decisions);

        var probeFrames = new[] { decisions[0].AtMs, decisions[^1].AtMs }.Distinct().ToArray();
        var probePlan = new PriceEpisodePlan(null, probeFrames);
        var probedEpisode = episode with { PricePlan = probePlan };
        var probedPolicy = BardPolicy.Create(probedEpisode.ToPolicyOptions(Prior));
        var probedHost = new PolicyRotationHost(
            probedPolicy, BardAiRotationEntry.CreateOpenerPlans(), probedEpisode.OpenerPlanKey);
        var probed = new BardEpisodeRunner(probedPolicy, probedHost, probedEpisode.PullReady)
            .Run(probedEpisode, ShortFree);

        Assert.Equal(plain.ObjectiveValue, probed.ObjectiveValue);
        Assert.Equal(plain.Trace.ToArray(), probed.Trace.ToArray());
        Assert.Equal(0, probePlan.Applied);
        Assert.Equal(probeFrames.Length, probePlan.Observed.Count);
        Assert.True(probePlan.Observed[decisions[0].AtMs].SoulVoice >= 0);
    }

    // ---------------------------------------------------------------- NNLS

    [Fact]
    public void NnlsRecoversNonNegativeSlopesFromDiagonalRows()
    {
        // 五个特征各 6 行：每行只有自己那一列非零（v1 的配对样本就是这个形状）。
        double[] slopes = [1.5d, 0d, 20d, 40d, 300d];
        var rows = new List<double[]>();
        var y = new List<double>();
        for (var feature = 0; feature < slopes.Length; feature++)
        {
            for (var repeat = 0; repeat < 6; repeat++)
            {
                var row = new double[slopes.Length];
                var x = (repeat % 2 == 0 ? 1d : -1d) * (2d + repeat);
                row[feature] = x;
                rows.Add(row);
                // 负斜率的那一列喂 +1（最小二乘会给负值），NNLS 必须压到 0。
                y.Add((feature == 1 ? -1d : slopes[feature]) * x);
            }
        }

        var coefficients = Nnls.Solve(rows, y, slopes.Length);
        Assert.Equal(1.5d, coefficients[0], 7);
        Assert.Equal(0d, coefficients[1], 7);
        Assert.Equal(20d, coefficients[2], 7);
        Assert.Equal(40d, coefficients[3], 7);
        Assert.Equal(300d, coefficients[4], 7);
    }

    // ---------------------------------------------------------------- 契约文件

    [Fact]
    public void PricesJsonRoundTripsAndRefusesTampering()
    {
        using var directory = new TemporaryDirectory("price-contract");
        double?[] coefficients = [1.25d, 2.5d, 3.75d, 4.125d, 500d];
        var map = new Dictionary<string, double?>(StringComparer.Ordinal);
        var keys = new[] { "soulVoicePoint", "repertoireStack", "dotThreeSecondRemaining", "windowSecond", "gcdOpportunity" };
        for (var index = 0; index < keys.Length; index++)
            map[keys[index]] = coefficients[index];

        var hash = PriceDocument.ComputeHash(BardPrices.FactsHash, map);
        var diagnostics = new Dictionary<string, object?>(StringComparer.Ordinal) { ["r2"] = 0.5d };
        Assert.True(PriceDocument.Write(directory.Path, coefficients, BardPrices.FactsHash, hash, "2026-10-26", 7, diagnostics));
        Assert.True(File.Exists(Path.Combine(directory.Path, "Prices.g.cs")));

        var loaded = PriceDocument.Load(Path.Combine(directory.Path, "prices.json"));
        Assert.Equal(1.25d, loaded.SoulVoicePoint, 12);
        Assert.Equal(500d, loaded.GcdOpportunity, 12);

        // 两次同输入落盘逐字节相同（`prices.json` 是契约产物）。
        var first = File.ReadAllBytes(Path.Combine(directory.Path, "prices.json"));
        PriceDocument.Write(directory.Path, coefficients, BardPrices.FactsHash, hash, "2026-10-26", 7, diagnostics);
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(directory.Path, "prices.json")));

        // 改一个系数、留旧 pricesHash：装载必须拒绝（不是静默用新值）。
        using var other = new TemporaryDirectory("price-contract-bad");
        var tampered = (double?[])coefficients.Clone();
        tampered[0] = 9d;
        PriceDocument.Write(other.Path, tampered, BardPrices.FactsHash, hash, "2026-10-26", 7, diagnostics);
        Assert.Throws<InvalidDataException>(
            () => PriceDocument.Load(Path.Combine(other.Path, "prices.json")));
    }

    // ---------------------------------------------------------------- CLI

    [Fact]
    public void PriceCliRequiresGeneratedOn()
    {
        var exit = Program.Main(["eval", "prices", "--fights=free", "--price-max-states=1", "--workers=1"]);
        Assert.Equal(2, exit);
    }

    [Fact]
    public void PricesAreRejectedByEvalCeilingWithExitCodeTwo()
    {
        // 用一份**合法**的价格文件：走到 `eval ceiling` 的守卫（而不是先被装载拒掉），
        // 才能证明"ceiling 不消费价格层"这条。
        using var directory = new TemporaryDirectory("price-ceiling");
        double?[] coefficients = [1d, 1d, 1d, 1d, 1d];
        var map = new Dictionary<string, double?>(StringComparer.Ordinal);
        var keys = new[] { "soulVoicePoint", "repertoireStack", "dotThreeSecondRemaining", "windowSecond", "gcdOpportunity" };
        for (var index = 0; index < keys.Length; index++)
            map[keys[index]] = coefficients[index];
        var hash = PriceDocument.ComputeHash(BardPrices.FactsHash, map);
        PriceDocument.Write(
            directory.Path, coefficients, BardPrices.FactsHash, hash, "2026-10-26", 1,
            new Dictionary<string, object?>(StringComparer.Ordinal));

        var pricesPath = Path.Combine(directory.Path, "prices.json");
        Assert.Equal(1d, PriceDocument.Load(pricesPath).SoulVoicePoint, 12);
        var exit = Program.Main(
            ["eval", "ceiling", "--fights=free", "--decisions=1", "--workers=1",
                "--generated-on=2026-10-26", $"--prices={pricesPath}"]);
        Assert.Equal(2, exit);
    }

    [Fact]
    public void PricesMissingFileIsABadArgumentNotACrash()
    {
        var exit = Program.Main(
            ["baseline", "--prices=artifacts/prices/definitely-missing.json"]);
        Assert.Equal(2, exit);
    }
}
