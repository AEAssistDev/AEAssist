using System.Security.Cryptography;
using System.Text;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// D4（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` §D4）的门：
//
//   1. 特征表是契约：44 个、名字唯一、Count 对得上，名字与顺序进 factsHash；
//   2. 特征抽取是确定的、归一化的（同状态两次 Fill 逐位相同，全部落在 [-1, 1]）；
//   3. `V(s)` 就是特征与系数的点积（热路径与拟合端同一份特征定义）；
//   4. 拟合值迭代在合成链上解出精确的 V（两状态、γ = 1、episodic；Bellman 残差收敛到 0）；
//   5. 分区岭回归能恢复一个已知的线性函数；
//   6. `utility.json` 写入/装载往返一致、同输入两跑逐字节相同、改系数留旧 hash 会被拒；
//   7. 默认没有价值层（`Utility == null`），显式 null 与默认逐位相同；
//   8. CLI：`eval utility` 缺 `--generated-on` / `eval ceiling` 传 `--utility` / 两层同给 / 文件缺失 → 2；
//   9. 门的算术：D0 的 80 % = +0.4968 %，三条判据逐项可判。
//
// 端到端用 15 秒的 free 变体（不是 150 秒的正式场）：几秒内跑完，读数结构与正式跑相同。
public class UtilityTests
{
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    private static EpisodeScenario ShortFree => EpisodeScenario.Free with { DurationMs = 15_000 };

    private static EpisodeOptions ShortEpisode => new(
        DurationMs: 15_000,
        OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));

    private static void EnsureSchedules() =>
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

    private static BardState State(
        long elapsedMs = 30_000,
        BardSong song = BardSong.WanderersMinuet,
        long songRemainingMs = 30_000,
        int repertoire = 2,
        int soulVoice = 80,
        int codaCount = 1,
        long causticMs = 20_000,
        long stormMs = 20_000,
        long ragingMs = 5_000,
        long battleVoiceMs = 3_000,
        long radiantFinaleMs = 0,
        int radiantFinaleStacks = 0)
        => new(
            NowMs: elapsedMs,
            ElapsedMs: elapsedMs,
            Song: song,
            SongRemainingMs: songRemainingMs,
            Repertoire: repertoire,
            SoulVoice: soulVoice,
            CodaCount: codaCount,
            CausticRemainingMs: causticMs,
            StormRemainingMs: stormMs,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: battleVoiceMs,
            RadiantFinaleRemainingMs: radiantFinaleMs,
            RadiantFinaleStacks: radiantFinaleStacks,
            HasHawksEye: true,
            HasBarrage: false,
            HasBlastReady: soulVoice >= 80,
            HasResonantReady: false,
            HasEncoreReady: false,
            EncoreStacks: 0,
            HostileCount: 1,
            Threat: 0f,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: 0,
            RemainingWeaveCapacity: 2,
            InCombat: true)
        {
            CausticSnapshotMultiplier = 1.25f,
            StormSnapshotMultiplier = 1.10f,
        };

    private static EpisodeResult Run(EpisodeOptions episode)
    {
        var policy = BardPolicy.Create(episode.ToPolicyOptions(Prior));
        return new BardEpisodeRunner(policy, episode.OpenerPlanKey, episode.PullReady).Run(episode, ShortFree);
    }

    // ---------------------------------------------------------------- 特征表

    [Fact]
    public void FeatureNamesAreStableUniqueAndWithinTheContractRange()
    {
        var names = BardUtilityFeatures.Names;
        Assert.Equal(BardUtilityFeatures.Count, names.Length);
        Assert.Equal(BardUtility.FeatureCount, names.Length);
        Assert.InRange(names.Length, 20, 50);
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("bias", names[0]);
        Assert.Equal("potionBuff", names[^1]);
    }

    [Fact]
    public void FeaturesAreDeterministicAndNormalised()
    {
        var state = State();
        var roll = BardRollout.Start(state);
        var first = new float[BardUtilityFeatures.Count];
        var second = new float[BardUtilityFeatures.Count];
        BardUtilityFeatures.Fill(in roll, in state, fightEndElapsedMs: 0L, first);
        BardUtilityFeatures.Fill(in roll, in state, fightEndElapsedMs: 0L, second);
        Assert.Equal(first, second);

        for (var index = 0; index < first.Length; index++)
        {
            Assert.True(float.IsFinite(first[index]), $"feature '{BardUtilityFeatures.Names[index]}' is not finite");
            Assert.InRange(first[index], -1f, 1f);
        }

        Assert.Equal(1f, first[0]);
        // 战斗结束未知 = 0；已知 = 1（同一个状态，唯一改的是这一条事实）。
        Assert.Equal(0f, first[39]);
        BardUtilityFeatures.Fill(in roll, in state, fightEndElapsedMs: state.ElapsedMs + 60_000L, second);
        Assert.Equal(1f, second[39]);
        Assert.InRange(second[38], 0f, 1f);
        Assert.True(second[38] > 0f);
    }

    [Fact]
    public void FactsHashMatchesTheDocumentedCanonicalInput()
    {
        var builder = new StringBuilder(1_024);
        builder.Append("brd-utility-facts-v1\n");
        builder.Append(BardPrices.FactsHash).Append('\n');
        foreach (var name in BardUtilityFeatures.Names)
            builder.Append(name).Append('\n');
        var expected = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
        Assert.Equal(expected, BardUtility.FactsHash);
        Assert.Equal(64, BardUtility.FactsHash.Length);
    }

    [Fact]
    public void ValueIsTheDotProductOfFeaturesAndCoefficients()
    {
        var coefficients = Enumerable.Range(1, BardUtilityFeatures.Count)
            .Select(static value => Math.Sqrt(value))
            .ToArray();
        var utility = new BardUtility(coefficients);
        var state = State();
        var roll = BardRollout.Start(state);
        var features = new float[BardUtilityFeatures.Count];
        BardUtilityFeatures.Fill(in roll, in state, 0L, features);

        var expected = 0d;
        for (var index = 0; index < features.Length; index++)
            expected += coefficients[index] * features[index];

        Assert.Equal(expected, utility.Value(in roll, in state, 0L), 9);
        Assert.Equal(expected, utility.Value(features), 9);
        Assert.True(utility.IsValid);
        Assert.Throws<ArgumentException>(() => new BardUtility(new double[BardUtilityFeatures.Count + 1]));
    }

    // ---------------------------------------------------------------- 拟合算术

    [Fact]
    public void FittedValueIterationSolvesTheTwoStateChain()
    {
        // s0 --10--> s1 --5--> 终点（γ = 1、episodic）。用 bias + 一个 marker 特征表示：
        // s0 = (1, 1)、s1 = (1, 0)，所以 V = 5 + 10·marker 精确表示 (V(s0), V(s1)) = (15, 5)。
        var s0 = SyntheticState(marker: 1d, v0: 0d, reward: 10d, nextMarker: 0d, done: false);
        var s1 = SyntheticState(marker: 0d, v0: 0d, reward: 5d, nextMarker: 0d, done: true);

        var fit = UtilityFit.Run([s0, s1], maxIterations: 10, lambda: 0d, holdoutEvery: 0);

        Assert.Equal(15d, UtilityFit.Dot(s0.Features, fit.Coefficients), 6);
        Assert.Equal(5d, UtilityFit.Dot(s1.Features, fit.Coefficients), 6);
        Assert.True(fit.Rows.Count >= 3);
        // 第一轮的 Bellman 残差 = mean((0-10)^2, (0-5)^2) = 62.5；最后一轮收敛到 0。
        Assert.Equal(62.5d, fit.Rows[0].HoldoutBellmanResidual, 6);
        Assert.Equal(0d, fit.Rows[^1].HoldoutBellmanResidual, 6);
        Assert.Equal(0d, fit.Rows[^1].FitResidual, 6);
    }

    [Fact]
    public void PartitionedRidgeRecoversAnExactLinearFunction()
    {
        var rows = new[]
        {
            new[] { 1d, 0d, 0d },
            new[] { 1d, 1d, 0d },
            new[] { 1d, 0d, 1d },
            new[] { 1d, 1d, 1d },
        };
        double[] beta = [7d, 2d, 3d];
        var targets = rows.Select(row => row[0] * beta[0] + row[1] * beta[1] + row[2] * beta[2]).ToArray();

        var ridge = UtilityFit.Ridge(rows, targets, columns: 3, lambda: 0d);
        Assert.Equal(beta[0], ridge[0], 8);
        Assert.Equal(beta[1], ridge[1], 8);
        Assert.Equal(beta[2], ridge[2], 8);

        var partitioned = UtilityFit.PartitionedRidge(rows, targets, columns: 3, lambda: 0d);
        Assert.Equal(beta[0], partitioned[0], 8);
        Assert.Equal(beta[1], partitioned[1], 8);
        Assert.Equal(beta[2], partitioned[2], 8);
    }

    // 合成状态：44 个特征里只填 bias 与 marker（其余 0），一个动作走一格。
    private static UtilityStateSample SyntheticState(
        double marker, double v0, double reward, double nextMarker, bool done)
    {
        double[] Features(double value)
        {
            var features = new double[BardUtilityFeatures.Count];
            features[0] = 1d;
            features[1] = value;
            return features;
        }

        return new UtilityStateSample
        {
            Features = Features(marker),
            Actions =
            [
                new UtilityTransitionSample(Features(nextMarker), reward, done, "synthetic"),
            ],
            V0Target = v0,
            V0Source = "search",
            Scenario = "synthetic",
            AtMs = 0,
        };
    }

    // ---------------------------------------------------------------- 契约文件

    [Fact]
    public void UtilityJsonRoundTripsAndRefusesTampering()
    {
        using var directory = new TemporaryDirectory("utility-contract");
        var coefficients = Enumerable.Range(0, BardUtilityFeatures.Count)
            .Select(static index => index + 0.25d)
            .ToArray();
        var hash = UtilityDocument.ComputeHash(BardUtility.FactsHash, coefficients);
        var diagnostics = new Dictionary<string, object?>(StringComparer.Ordinal) { ["states"] = 7 };
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70, diagnostics);
        Assert.True(File.Exists(Path.Combine(directory.Path, "Utility.g.cs")));

        var loaded = UtilityDocument.Load(Path.Combine(directory.Path, "utility.json"));
        Assert.Equal(coefficients[0], loaded.Coefficients[0], 12);
        Assert.Equal(coefficients[^1], loaded.Coefficients[^1], 12);

        // 两次同输入落盘逐字节相同（utility.json 不含墙钟）。
        var first = File.ReadAllBytes(Path.Combine(directory.Path, "utility.json"));
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70, diagnostics);
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(directory.Path, "utility.json")));

        // 改一个系数、留旧 utilityHash：装载必须拒绝（不是静默用新值）。
        using var tamperedDirectory = new TemporaryDirectory("utility-contract-bad");
        var tampered = (double[])coefficients.Clone();
        tampered[0] += 1d;
        UtilityDocument.Write(
            tamperedDirectory.Path, tampered, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70, diagnostics);
        Assert.Throws<InvalidDataException>(
            () => UtilityDocument.Load(Path.Combine(tamperedDirectory.Path, "utility.json")));

        // 特征表顺序是契约：改一个特征名也必须拒绝。
        using var renamedDirectory = new TemporaryDirectory("utility-contract-name");
        UtilityDocument.Write(
            renamedDirectory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70, diagnostics);
        var renamedPath = Path.Combine(renamedDirectory.Path, "utility.json");
        File.WriteAllText(renamedPath, File.ReadAllText(renamedPath).Replace("\"bias\"", "\"biasX\""));
        Assert.Throws<InvalidDataException>(() => UtilityDocument.Load(renamedPath));

        // version / featureCount 也是契约：改一个数就必须拒绝（装载端不猜）。
        using var versionDirectory = new TemporaryDirectory("utility-contract-version");
        UtilityDocument.Write(
            versionDirectory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70, diagnostics);
        var versionPath = Path.Combine(versionDirectory.Path, "utility.json");
        var original = File.ReadAllText(versionPath);
        File.WriteAllText(versionPath, original.Replace("\"version\": 1", "\"version\": 2"));
        Assert.Throws<InvalidDataException>(() => UtilityDocument.Load(versionPath));
        File.WriteAllText(versionPath, original.Replace("\"featureCount\": 44", "\"featureCount\": 43"));
        Assert.Throws<InvalidDataException>(() => UtilityDocument.Load(versionPath));
    }

    // ---------------------------------------------------------------- 默认 & 接线

    [Fact]
    public void UtilityIsOffByDefaultAndNullIsByteIdentical()
    {
        Assert.Null(new BardPolicyOptions().Utility);
        Assert.Null(new EpisodeOptions().Utility);

        EnsureSchedules();
        var plain = Run(ShortEpisode);
        var explicitNull = Run(ShortEpisode with { Utility = null });
        Assert.Equal(plain.ObjectiveValue, explicitNull.ObjectiveValue);
        Assert.Equal(plain.ExpectedDamage, explicitNull.ExpectedDamage);
        Assert.Equal(plain.PartyBuffDamage, explicitNull.PartyBuffDamage);
        Assert.Equal(plain.GcdSubmissions, explicitNull.GcdSubmissions);
        Assert.Equal(plain.OgcdSubmissions, explicitNull.OgcdSubmissions);
        Assert.Equal(plain.Trace.ToArray(), explicitNull.Trace.ToArray());
        Assert.Equal(0, plain.ControlViolations);
    }

    // ---------------------------------------------------------------- 采样确定性

    // D4 的**采样器**必须逐位可复现：`eval utility` 的读数只允许由参数决定，不允许由线程调度决定。
    // 这条钉住 `UtilitySampler.Explore` 的两跑一致（状态顺序、44 维特征、V_0 目标、转移奖励、MC 的 Q 行），
    // 并且用 `workers=4` 真的走 `Parallel.For`——串行跑一致不能证明并行一致。
    // 2026-10-26 的对照实验（见 `readings.md` 的「D4 可复现性复核」）：同一命令三种配置两跑逐位相同。
    [Fact]
    public void TheUtilitySamplerIsBitIdenticalAcrossRuns()
    {
        TrainingWorld.Configure(allowResearch: true);
        EnsureSchedules();
        CeilingFight[] fights = [new("free", ShortFree, EpisodeScenarios.Weight(ShortFree))];

        var first = UtilitySampler.Explore(fights, ShortEpisode, Prior, stride: 8, fightLimit: 4, mcLimit: 2, workers: 4);
        var second = UtilitySampler.Explore(fights, ShortEpisode, Prior, stride: 8, fightLimit: 4, mcLimit: 2, workers: 4);

        Assert.NotEmpty(first.States);
        Assert.Equal(first.States.Count, second.States.Count);
        for (var index = 0; index < first.States.Count; index++)
        {
            var left = first.States[index];
            var right = second.States[index];
            Assert.Equal(left.Scenario, right.Scenario);
            Assert.Equal(left.AtMs, right.AtMs);
            Assert.Equal(BitConverter.DoubleToInt64Bits(left.V0Target), BitConverter.DoubleToInt64Bits(right.V0Target));
            Assert.Equal(left.Features, right.Features);
            Assert.Equal(left.Actions.Count, right.Actions.Count);
            for (var action = 0; action < left.Actions.Count; action++)
            {
                Assert.Equal(left.Actions[action].Action, right.Actions[action].Action);
                Assert.Equal(left.Actions[action].Done, right.Actions[action].Done);
                Assert.Equal(BitConverter.DoubleToInt64Bits(left.Actions[action].Reward),
                    BitConverter.DoubleToInt64Bits(right.Actions[action].Reward));
                Assert.Equal(left.Actions[action].NextFeatures, right.Actions[action].NextFeatures);
            }
        }

        Assert.Equal(first.MonteCarlo.Count, second.MonteCarlo.Count);
        for (var index = 0; index < first.MonteCarlo.Count; index++)
        {
            var left = first.MonteCarlo[index];
            var right = second.MonteCarlo[index];
            Assert.Equal(left.Scenario, right.Scenario);
            Assert.Equal(left.AtMs, right.AtMs);
            Assert.Equal(left.Action, right.Action);
            Assert.Equal(BitConverter.DoubleToInt64Bits(left.Q), BitConverter.DoubleToInt64Bits(right.Q));
        }
    }

    // ---------------------------------------------------------------- CLI

    [Fact]
    public void UtilityCliGates()
    {
        Assert.Equal(2, Program.Main(["eval", "utility", "--fights=free", "--utility-max-states=1"]));

        using var directory = new TemporaryDirectory("utility-cli");
        var coefficients = new double[BardUtilityFeatures.Count];
        var hash = UtilityDocument.ComputeHash(BardUtility.FactsHash, coefficients);
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 1, 1, 1,
            new Dictionary<string, object?>(StringComparer.Ordinal));
        var utilityPath = Path.Combine(directory.Path, "utility.json");
        Assert.NotNull(UtilityDocument.Load(utilityPath));

        // `eval ceiling` 测的是无价值叶子：明确拒绝，而不是静默忽略。
        Assert.Equal(2, Program.Main(
        [
            "eval", "ceiling", "--fights=free", "--decisions=1", "--workers=1",
            "--generated-on=2026-10-26", $"--utility={utilityPath}",
        ]));

        // 价值层与价格层互斥（叶子只允许一个终端项）。
        Assert.Equal(2, Program.Main(["baseline", $"--utility={utilityPath}", "--prices=whatever.json"]));

        Assert.Equal(2, Program.Main(["baseline", "--utility=artifacts/utility/definitely-missing.json"]));
    }

    // ---------------------------------------------------------------- 第二轮：动作条件模型

    private static readonly int CausticRemainingIndex =
        Array.IndexOf(BardUtilityFeatures.Names, "causticRemainingOf45s");

    private static readonly int StormRemainingIndex =
        Array.IndexOf(BardUtilityFeatures.Names, "stormRemainingOf45s");

    [Fact]
    public void ActionFeaturesAreStableDeterministicAndClassed()
    {
        var names = BardUtilityActionFeatures.Names;
        Assert.Equal(BardUtilityActionFeatures.Count, names.Length);
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(BardUtility.AdvantageFeatureCount, BardUtility.FeatureCount + names.Length);
        Assert.Equal(65, BardUtility.AdvantageFeatureCount);
        Assert.Equal("isCausticRefresh", names[0]);
        Assert.Equal("barrageRemainingXIsProcSpender", names[^1]);
        Assert.Equal(BardUtility.FeatureCount + names.Length, BardUtility.AdvantageFeatureNames.Length);

        var state = State();
        var roll = BardRollout.Start(state);
        var stateFeatures = new float[BardUtilityFeatures.Count];
        BardUtilityFeatures.Fill(in roll, in state, 0L, stateFeatures);
        var first = new float[BardUtilityActionFeatures.Count];
        var second = new float[BardUtilityActionFeatures.Count];
        BardUtilityActionFeatures.Fill(BardAction.CausticBite, stateFeatures, first);
        BardUtilityActionFeatures.Fill(BardAction.CausticBite, stateFeatures, second);
        Assert.Equal(first, second);
        for (var index = 0; index < first.Length; index++)
        {
            Assert.True(float.IsFinite(first[index]), $"action feature '{names[index]}' is not finite");
            Assert.InRange(first[index], -1f, 1f);
        }

        // 每个候选 GCD 恰好落进一个类别（"other" 是参考类别，所以不单列）。
        for (var actionIndex = 0; actionIndex < BardActions.Count; actionIndex++)
        {
            var action = (BardAction)actionIndex;
            if ((BardActions.Of(action).Tags & BardActionTag.Gcd) == 0)
                continue;
            BardUtilityActionFeatures.Fill(action, stateFeatures, first);
            var classSum = first[0] + first[1] + first[2] + first[3] + first[4] + first[5] + first[6];
            Assert.Equal(1f, classSum);
        }

        BardUtilityActionFeatures.Fill(BardAction.WanderersMinuet, stateFeatures, first);
        Assert.Equal(1f, first[6]);
        Assert.True(BardUtilityActionFeatures.IsDotRefresh(BardAction.IronJaws));
        Assert.False(BardUtilityActionFeatures.IsDotRefresh(BardAction.BurstShot));
    }

    [Fact]
    public void InteractionTermsArePresentAndCarryTheStateIntoTheAction()
    {
        var low = State(causticMs: 3_000, stormMs: 0);
        var lowRoll = BardRollout.Start(low);
        var stateFeatures = new float[BardUtilityFeatures.Count];
        BardUtilityFeatures.Fill(in lowRoll, in low, 0L, stateFeatures);
        var features = new float[BardUtilityActionFeatures.Count];

        BardUtilityActionFeatures.Fill(BardAction.CausticBite, stateFeatures, features);
        Assert.Equal(stateFeatures[CausticRemainingIndex], features[7]);
        Assert.Equal(1f, features[10]); // DoT 快没了：任何刷新动作都吃到这一项
        Assert.Equal(stateFeatures[34], features[11]); // nextDotTick × isDotRefresh
        Assert.Equal(stateFeatures[40], features[12]); // targetLife × isDotRefresh

        BardUtilityActionFeatures.Fill(BardAction.BurstShot, stateFeatures, features);
        Assert.Equal(0f, features[0]);
        Assert.Equal(0f, features[7]); // 非刷新动作没有 DoT 剩余交互
        Assert.Equal(0f, features[10]);

        BardUtilityActionFeatures.Fill(BardAction.RefulgentArrow, stateFeatures, features);
        Assert.Equal(stateFeatures[1], features[13]); // soulVoice × proc spender
        Assert.Equal(stateFeatures[20], features[19]); // hawksEye × proc spender
        Assert.Equal(stateFeatures[21], features[20]); // barrage × proc spender

        BardUtilityActionFeatures.Fill(BardAction.ApexArrow, stateFeatures, features);
        Assert.Equal(stateFeatures[2], features[15]); // repertoire × apex/blast
        Assert.Equal(stateFeatures[18], features[16]); // blastReady × apex/blast
        Assert.Equal(stateFeatures[29], features[18]); // partyBuff × apex/blast
    }

    [Fact]
    public void AdvantageModelHashAndDocumentRoundTrip()
    {
        using var directory = new TemporaryDirectory("utility-advantage-contract");
        var coefficients = Enumerable.Range(0, BardUtility.AdvantageFeatureCount)
            .Select(static index => 0.5d + (index * 0.25d))
            .ToArray();
        var hash = UtilityDocument.ComputeHash(BardUtility.AdvantageFactsHash, coefficients, BardUtilityModel.Advantage);
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.AdvantageFactsHash, hash, "2026-10-26", 1, 7, 70,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["model"] = "advantage" },
            BardUtilityModel.Advantage);

        var json = File.ReadAllText(Path.Combine(directory.Path, "utility.json"));
        Assert.Contains("\"model\": \"advantage\"", json, StringComparison.Ordinal);
        Assert.Contains("\"featureCount\": 65", json, StringComparison.Ordinal);
        Assert.Contains("\"method\": \"action-conditioned-ridge\"", json, StringComparison.Ordinal);
        Assert.True(File.ReadAllText(Path.Combine(directory.Path, "Utility.g.cs"))
            .Contains("BardUtilityModel.Advantage", StringComparison.Ordinal));

        var loaded = UtilityDocument.Load(Path.Combine(directory.Path, "utility.json"));
        Assert.Equal(BardUtilityModel.Advantage, loaded.Model);
        Assert.Equal(BardUtility.AdvantageFeatureCount, loaded.CoefficientCount);
        Assert.Equal(coefficients[0], loaded.Coefficients[0], 12);
        Assert.Equal(coefficients[^1], loaded.Coefficients[^1], 12);

        // 两跑逐字节相同。
        var bytes = File.ReadAllBytes(Path.Combine(directory.Path, "utility.json"));
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.AdvantageFactsHash, hash, "2026-10-26", 1, 7, 70,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["model"] = "advantage" },
            BardUtilityModel.Advantage);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(directory.Path, "utility.json")));

        // 把 model 改回 state：featureCount / features / factsHash 全对不上，装载必须拒绝。
        var tamperedPath = Path.Combine(directory.Path, "utility.json");
        File.WriteAllText(tamperedPath, json.Replace("\"model\": \"advantage\"", "\"model\": \"state\""));
        Assert.Throws<InvalidDataException>(() => UtilityDocument.Load(tamperedPath));

        // 未知模型名同样拒绝（不猜、不退回 state）。
        File.WriteAllText(tamperedPath, json.Replace("\"model\": \"advantage\"", "\"model\": \"mystery\""));
        Assert.Throws<InvalidDataException>(() => UtilityDocument.Load(tamperedPath));
    }

    [Fact]
    public void StateModelCanonicalHashIsUnchangedByTheSecondRound()
    {
        // 第一轮的规范输入：没有 model 字段、44 个特征。第二轮的代码必须逐字复算同一个哈希。
        var coefficients = Enumerable.Range(0, BardUtilityFeatures.Count)
            .Select(static index => 1d / (index + 1))
            .ToArray();
        var builder = new StringBuilder(4_096);
        builder.Append("{\"schema\":\"").Append(BardUtility.Schema).Append("\",\"version\":1,\"factsHash\":");
        builder.Append('"').Append(BardUtility.FactsHash).Append('"');
        builder.Append(",\"featureCount\":44,\"features\":[");
        for (var index = 0; index < BardUtilityFeatures.Names.Length; index++)
        {
            if (index > 0)
                builder.Append(',');
            builder.Append('"').Append(BardUtilityFeatures.Names[index]).Append('"');
        }

        builder.Append("],\"coefficients\":{");
        for (var index = 0; index < coefficients.Length; index++)
        {
            if (index > 0)
                builder.Append(',');
            builder.Append('"').Append(BardUtilityFeatures.Names[index]).Append("\":\"");
            builder.Append(unchecked((ulong)BitConverter.DoubleToInt64Bits(coefficients[index])).ToString("X16"));
            builder.Append('"');
        }

        builder.Append("}}");
        var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
        Assert.Equal(expected, UtilityDocument.ComputeHash(BardUtility.FactsHash, coefficients));
        Assert.Equal(expected, UtilityDocument.ComputeHash(BardUtility.FactsHash, coefficients, BardUtilityModel.State));

        // state 的 utility.json 不写 model 字段（缺省 = state，第一轮的字节不用改）。
        using var directory = new TemporaryDirectory("utility-state-no-model");
        var hash = UtilityDocument.ComputeHash(BardUtility.FactsHash, coefficients);
        UtilityDocument.Write(
            directory.Path, coefficients, BardUtility.FactsHash, hash, "2026-10-26", 10, 7, 70,
            new Dictionary<string, object?>(StringComparer.Ordinal));
        var json = File.ReadAllText(Path.Combine(directory.Path, "utility.json"));
        Assert.DoesNotContain("\"model\"", json, StringComparison.Ordinal);
        Assert.Contains("\"featureCount\": 44", json, StringComparison.Ordinal);
        Assert.Equal(BardUtilityModel.State, UtilityDocument.Load(Path.Combine(directory.Path, "utility.json")).Model);
    }

    [Fact]
    public void AdvantageFitRecoversThePlantedInteractionSigns()
    {
        var causticAction = (int)BardAction.CausticBite;
        var fillerAction = (int)BardAction.BurstShot;
        var procAction = (int)BardAction.RefulgentArrow;
        var interaction = Array.IndexOf(BardUtilityActionFeatures.Names, "causticRemainingXIsCausticRefresh");
        var lowInteraction = Array.IndexOf(BardUtilityActionFeatures.Names, "dotMissingOrLowXIsDotRefresh");
        Assert.True(interaction >= 0 && lowInteraction >= 0);

        var states = new List<UtilityStateSample>(60);
        var rows = new List<UtilityMonteCarloRow>(180);
        for (var index = 0; index < 60; index++)
        {
            var caustic = 0.05 + (index % 19) * 0.05; // 0.05..0.95
            var features = new double[BardUtilityFeatures.Count];
            features[0] = 1d;
            features[CausticRemainingIndex] = caustic;
            features[StormRemainingIndex] = caustic;
            features[1] = 0.5;
            features[2] = 0.33;
            states.Add(new UtilityStateSample
            {
                Features = features,
                Actions = [],
                V0Target = 0d,
                V0Source = "synthetic",
                Scenario = "synthetic",
                AtMs = index,
            });
            foreach (var action in new[] { causticAction, fillerAction, procAction })
            {
                var actionFeatures = new double[BardUtilityActionFeatures.Count];
                var stateSpan = new float[BardUtilityFeatures.Count];
                for (var feature = 0; feature < stateSpan.Length; feature++)
                    stateSpan[feature] = (float)features[feature];
                var actionSpan = new float[BardUtilityActionFeatures.Count];
                BardUtilityActionFeatures.Fill((BardAction)action, stateSpan, actionSpan);
                for (var feature = 0; feature < actionSpan.Length; feature++)
                    actionFeatures[feature] = actionSpan[feature];

                // 植入：刷新在 DoT 剩得多时更不值钱（负交互），DoT 快没了时更值钱（正交互）。
                var target = 50_000d
                             + (1_000d * caustic)
                             + (900d * actionFeatures[0])
                             - (3_000d * caustic * actionFeatures[0])
                             + (800d * actionFeatures[lowInteraction]);
                rows.Add(new UtilityMonteCarloRow("synthetic", index, BardActions.Of((BardAction)action).Key.Value, target));
            }
        }

        var fit = UtilityAdvantageFit.Run(states, rows, lambda: 0d, holdoutEvery: 5);
        Assert.Equal(BardUtility.AdvantageFeatureCount, fit.Coefficients.Length);
        Assert.Equal(180, fit.Rows);
        Assert.True(fit.Train.R2 > 0.999, $"train r2={fit.Train.R2}");
        Assert.True(fit.Holdout.R2 > 0.999, $"holdout r2={fit.Holdout.R2}");
        Assert.True(fit.Train.ContrastR2 > 0.999, $"train contrast r2={fit.Train.ContrastR2}");
        Assert.True(fit.Holdout.ContrastR2 > 0.99, $"holdout contrast r2={fit.Holdout.ContrastR2}");
        Assert.True(fit.Train.Rmse < 1e-3, $"train rmse={fit.Train.Rmse}");
        Assert.True(fit.Coefficients[BardUtility.FeatureCount + interaction] < 0d);
        Assert.True(fit.Coefficients[BardUtility.FeatureCount + lowInteraction] > 0d);
        Assert.Equal(-3_000d, fit.Coefficients[BardUtility.FeatureCount + interaction], 3);
        Assert.Equal(800d, fit.Coefficients[BardUtility.FeatureCount + lowInteraction], 3);
        Assert.Equal(21, UtilityAdvantageFit.ActionCoefficients(fit.Coefficients).Count);
    }

    [Fact]
    public void AdvantageValueIsTheBestActionAndRewardsRefreshingWhenTheDotsAreGone()
    {
        var coefficients = new double[BardUtility.AdvantageFeatureCount];
        var lowInteraction = Array.IndexOf(BardUtilityActionFeatures.Names, "dotMissingOrLowXIsDotRefresh");
        var remainingInteraction = Array.IndexOf(BardUtilityActionFeatures.Names, "causticRemainingXIsCausticRefresh");
        coefficients[BardUtility.FeatureCount + lowInteraction] = 1_000d;
        coefficients[BardUtility.FeatureCount + remainingInteraction] = -1_000d;
        var utility = new BardUtility(BardUtilityModel.Advantage, coefficients);

        var missing = State(causticMs: 0, stormMs: 0);
        var missingRoll = BardRollout.Start(missing);
        var present = State(causticMs: 30_000, stormMs: 30_000);
        var presentRoll = BardRollout.Start(present);

        var missingValue = utility.Value(in missingRoll, in missing, 0L);
        var presentValue = utility.Value(in presentRoll, in present, 0L);
        Assert.Equal(1_000d, missingValue, 6);
        Assert.True(utility.TryBestAction(in missingRoll, in missing, 0L, out var best, out var bestValue));
        Assert.Equal(BardAction.CausticBite, best);
        Assert.Equal(missingValue, bestValue, 6);
        Assert.Equal(0d, presentValue, 6);
        Assert.True(utility.ActionValue(in presentRoll, in present, 0L, BardAction.CausticBite) < 0d);
        var stateUtility = new BardUtility(new double[BardUtility.FeatureCount]);
        Assert.Throws<InvalidOperationException>(
            () => stateUtility.ActionValue(in presentRoll, in present, 0L, BardAction.BurstShot));
    }

    [Fact]
    public void AdvantageModelIsOptInThroughTheCli()
    {
        Assert.Equal(2, Program.Main(["baseline", "--utility-model=advantage"]));
        Assert.Equal(2, Program.Main(["eval", "utility", "--generated-on=2026-10-26", "--utility-model=mystery"]));
        Assert.Equal(2, Program.Main(["eval", "ceiling", "--fights=free", "--decisions=1", "--workers=1",
            "--generated-on=2026-10-26", "--utility-model=advantage"]));

        // 端到端：15 秒 free 变体接上优势叶子，两跑逐位相同、无违规。
        EnsureSchedules();
        var utility = new BardUtility(
            BardUtilityModel.Advantage,
            Enumerable.Range(0, BardUtility.AdvantageFeatureCount).Select(static index => index * 0.001d).ToArray());
        var first = Run(ShortEpisode with { Utility = utility });
        var second = Run(ShortEpisode with { Utility = utility });
        Assert.Equal(first.ObjectiveValue, second.ObjectiveValue);
        Assert.Equal(first.ExpectedDamage, second.ExpectedDamage);
        Assert.Equal(first.GcdSubmissions, second.GcdSubmissions);
        Assert.Equal(first.Trace.ToArray(), second.Trace.ToArray());
        Assert.Equal(0, first.ControlViolations);
    }

    // ---------------------------------------------------------------- 门算术

    [Fact]
    public void GateArithmeticMatchesThePlan()
    {
        Assert.Equal(0.00621d, UtilityGateArithmetic.D0CombinedGain, 12);
        Assert.Equal(0.004968d, UtilityGateArithmetic.RequiredGain, 12);

        Assert.True(UtilityGateArithmetic.Decide(0.005d, 0.1d, 0.96d, 0).Pass);
        Assert.False(UtilityGateArithmetic.Decide(0.004d, 0.1d, 0.96d, 0).GainPass);
        Assert.False(UtilityGateArithmetic.Decide(0.005d, 0d, 0.96d, 0).PairedPass);
        Assert.False(UtilityGateArithmetic.Decide(0.005d, 0.1d, 0.949d, 0).DotUptimePass);
        Assert.False(UtilityGateArithmetic.Decide(0.005d, 0.1d, 0.96d, 1).ControlViolationsPass);

        // `--utility-ruler=off`：判据②不评时**失败关闭**——不能因为没评就放行（E1 演练 2026-10-26 的空样本崩溃修复）。
        var notEvaluated = UtilityGateArithmetic.Decide(0.01d, -1d, 1d, 0, pairedEvaluated: false);
        Assert.False(notEvaluated.PairedPass);
        Assert.False(notEvaluated.Pass);
        Assert.False(notEvaluated.PairedEvaluated);
        Assert.Contains("not-evaluated", notEvaluated.Describe(), StringComparison.Ordinal);

        // 120 秒折算：free 2.0 / lindwurm 1.5，时长各 150 s。
        var combined = UtilityGateArithmetic.CombinedRelativeGain(
            [2d, 1.5d], [100d, 200d], [102d, 203d], [150_000L, 150_000L]);
        var expectedGain = ((2d * 2d) + (1.5d * 3d)) / 3.5d;
        var expectedBaseline = ((2d * 100d) + (1.5d * 200d)) / 3.5d;
        Assert.Equal(expectedGain / expectedBaseline, combined, 12);
    }
}
