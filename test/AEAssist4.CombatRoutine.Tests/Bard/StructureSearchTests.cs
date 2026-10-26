using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// D6 结构参数：两个新整数（`OgcdPerSlot` / `GcdBranches`）的装配与默认值、搜索的注入面、
/// 门的算术，以及一个"一个候选 × 一代"的微型端到端（缩样网格 + 缩样场景，秒级）。
/// </summary>
public class StructureSearchTests
{
    static StructureSearchTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        // `EpisodeScenarios.Training` 取 lindwurm 轴：先注册 Schedules/*.json（与其它 Bard 测试同一条链）。
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    // 先验基因组；这里量的是装配与可复现，不是策略好坏。
    private static float[] PriorWeights() => BardTuning.Prior.ToWeights();

    // ---- 选项装配：默认值 == 旧常量；显式值一路到搜索 ----

    [Fact]
    public void StructureOptionsDefaultToTheShippedConstants()
    {
        Assert.Equal(8, BardSequenceSearch.DefaultDepth);
        Assert.Equal(8, BardSequenceSearch.DefaultBeamWidth);
        Assert.Equal(2, BardSequenceSearch.OgcdPerSlot);
        Assert.Equal(6, BardSequenceSearch.GcdBranches);

        // 注意：`new EpisodeOptions()` 走的是结构体的零值构造函数，不是主构造函数的默认值；
        // 显式给一个参数才会拿到其余默认（与命令行的 `CliOptions.Episode` 同一条构造路径）。
        var episode = new EpisodeOptions(DurationMs: 150_000);
        Assert.Equal(BardSequenceSearch.DefaultDepth, episode.BeamDepth);
        Assert.Equal(BardSequenceSearch.DefaultBeamWidth, episode.BeamWidth);
        Assert.Equal(BardSequenceSearch.OgcdPerSlot, episode.OgcdPerSlot);
        Assert.Equal(BardSequenceSearch.GcdBranches, episode.GcdBranches);

        var policyOptions = episode.ToPolicyOptions();
        Assert.Equal(episode.OgcdPerSlot, policyOptions.OgcdPerSlot);
        Assert.Equal(episode.GcdBranches, policyOptions.GcdBranches);

        // 空的 BardPolicyOptions = 生产默认：四个整数都等于出厂常量。
        var policy = BardPolicy.Create();
        Assert.Equal(BardSequenceSearch.DefaultDepth, policy.BeamDepth);
        Assert.Equal(BardSequenceSearch.DefaultBeamWidth, policy.BeamWidth);
        Assert.Equal(BardSequenceSearch.OgcdPerSlot, policy.OgcdPerSlot);
        Assert.Equal(BardSequenceSearch.GcdBranches, policy.GcdBranches);

        // 拆分前的默认设置（A5 的 `BardSearchSettings.Default`）也带这两个默认值。
        var settings = BardSearchSettings.Default;
        Assert.Equal(BardSequenceSearch.OgcdPerSlot, settings.OgcdPerSlot);
        Assert.Equal(BardSequenceSearch.GcdBranches, settings.GcdBranches);
    }

    [Fact]
    public void ExplicitStructureValuesReachThePolicyAndTheSearch()
    {
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            BeamDepth = 4,
            BeamWidth = 4,
            OgcdPerSlot = 1,
            GcdBranches = 4,
        });
        Assert.Equal(4, policy.BeamDepth);
        Assert.Equal(4, policy.BeamWidth);
        Assert.Equal(1, policy.OgcdPerSlot);
        Assert.Equal(4, policy.GcdBranches);

        // 直接进一次 Decide：诊断字段如实回读这次设置（钳位之后的值）。
        var frame = State();
        var root = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        ReadOnlySpan<bool> allowed = default;
        search.Decide(new BardSearchRequest(
            root, frame, Control(), BardTuning.Prior,
            new BardSearchSettings(
                4, 4, BardSequenceSearch.NoWindowGate, SongOnBurst: false,
                BardSequenceSearch.NoWindowGate, BardSequenceSearch.DefaultIronJawsSafetyMs,
                OgcdPerSlot: 1, GcdBranches: 4),
            allowed, fightRemainingSec: null));
        Assert.Equal(1, search.LastOgcdPerSlot);
        Assert.Equal(4, search.LastGcdBranches);

        // 不给时仍是出厂值（默认路径的诊断面）。
        search.Decide(BardSearchRequest.Basic(root, frame, Control(), BardTuning.Prior, allowed));
        Assert.Equal(BardSequenceSearch.OgcdPerSlot, search.LastOgcdPerSlot);
        Assert.Equal(BardSequenceSearch.GcdBranches, search.LastGcdBranches);
    }

    [Fact]
    public void CliFlagsParseAndRejectOutOfRangeValues()
    {
        var defaults = CliOptions.Parse(["eval"]);
        Assert.Equal(BardSequenceSearch.OgcdPerSlot, defaults.Episode.OgcdPerSlot);
        Assert.Equal(BardSequenceSearch.GcdBranches, defaults.Episode.GcdBranches);

        var explicitValues = CliOptions.Parse(["eval", "--ogcd-per-slot=1", "--gcd-branches=8"]);
        Assert.Equal(1, explicitValues.Episode.OgcdPerSlot);
        Assert.Equal(8, explicitValues.Episode.GcdBranches);

        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["eval", "--ogcd-per-slot=0"]));
        Assert.Throws<ArgumentException>(() =>
            CliOptions.Parse(["eval", $"--ogcd-per-slot={BardSequenceSearch.MaxOgcdOptions + 1}"]));
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["eval", "--gcd-branches=0"]));
        Assert.Throws<ArgumentException>(() =>
            CliOptions.Parse(["eval", $"--gcd-branches={BardActions.Count + 1}"]));
    }

    // ---- 门的算术（合成数字，不跑世界） ----

    [Fact]
    public void GateArithmeticAcceptsOnlyTheFullPass()
    {
        var limits = StructureGateLimits.Default;
        Assert.Equal(0.003d, limits.NoiseLine);
        Assert.Equal(0.005d, limits.HoldoutDegradationLine);
        Assert.Equal(20_000L, limits.WallClockLimitMs);

        // 训练 +0.5 %、配对下界 +120、墙钟 9 秒、Selection −0.2 %、HeldOut +0.1 % ⇒ PASS。
        var pass = StructureGate.Decide(
            pairedLower: 120d, candidateAggregate: 100_500d, incumbentAggregate: 100_000d,
            wallClockMs: 9_000L, selectionGain: -0.002d, heldOutGain: 0.001d, limits);
        Assert.True(pass.Pass);
        Assert.True(pass.PairedSignificant);
        Assert.True(pass.ClearsNoiseLine);
        Assert.True(pass.WithinWallClock);
        Assert.True(pass.HoldoutChecked);
        Assert.Empty(pass.Reasons);

        // 配对下界不 > 0 ⇒ 否决（哪怕点估计是正的）。
        Assert.Contains("paired-lower-not-positive", StructureGate.Decide(
            pairedLower: 0d, 100_500d, 100_000d, 9_000L, -0.002d, 0.001d, limits).Reasons);

        // 0.2 % 没越过 0.3 % 噪声线 ⇒ 否决。
        Assert.Contains("below-noise-line", StructureGate.Decide(
            pairedLower: 120d, 100_200d, 100_000d, 9_000L, -0.002d, 0.001d, limits).Reasons);

        // 恰好 0.3 % 仍算噪声线内（判据是严格大于）。
        Assert.Contains("below-noise-line", StructureGate.Decide(
            pairedLower: 120d, 100_300d, 100_000d, 9_000L, -0.002d, 0.001d, limits).Reasons);

        // 墙钟 20 秒通过、20 001 ms 否决。
        Assert.True(StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 20_000L, -0.002d, 0.001d, limits).WithinWallClock);
        Assert.Contains("wall-clock-over-limit", StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 20_001L, -0.002d, 0.001d, limits).Reasons);

        // 两轴各自 −0.5 % 恰好通过；−0.6 % 否决，且原因分轴。
        Assert.True(StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 9_000L, -0.005d, -0.005d, limits).Pass);
        Assert.Contains("selection-degradation", StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 9_000L, -0.006d, 0.0d, limits).Reasons);
        Assert.Contains("holdout-degradation", StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 9_000L, 0.0d, -0.006d, limits).Reasons);

        // 没查两轴时只判训练门：通过也不代表能晋升。
        var trainingOnly = StructureGate.Decide(
            pairedLower: 120d, 100_500d, 100_000d, 9_000L, null, null, limits);
        Assert.True(trainingOnly.Pass);
        Assert.False(trainingOnly.HoldoutChecked);
    }

    [Fact]
    public void RelativeGainAndNoiseOnlyArePureArithmetic()
    {
        Assert.Equal(0.05d, StructureGateLimits.RelativeGain(105d, 100d), 12);
        Assert.Equal(-0.05d, StructureGateLimits.RelativeGain(95d, 100d), 12);
        // 没有可比基准时按 0（不返回 NaN / ∞）。
        Assert.Equal(0d, StructureGateLimits.RelativeGain(10d, 0d), 12);

        var limits = StructureGateLimits.Default;
        Assert.True(StructureGate.IsNoiseOnly(0.003d, limits));
        Assert.True(StructureGate.IsNoiseOnly(0.001d, limits));
        Assert.False(StructureGate.IsNoiseOnly(0.0031d, limits));
    }

    // ---- 微型端到端：一个候选、一代、缩样到 1 场 ----

    [Fact]
    public void OneCandidateOneGenerationIsDeterministic()
    {
        // 生产网格是 5/4/3/3；这里只保留一个"非现任"的 depth 候选，其余坐标没有候选，
        // 两轮也只多出一次缓存命中。场景缩到 1 场（free）让整条链在秒级完成——缩样只压成本，
        // 不改坐标搜索/门/报告的代码路径。
        var grid = new StructureGridSet([4], [8], [2], [6]);
        // 两轴用一条 10 秒的合成场景：完整走"每个候选都补查 Selection / HeldOut"的代码路径，
        // 但不把 5 场的 Selection 与 4 场十分钟 mix 搬进单测。
        var cheapAxis = new[] { new EpisodeScenario("axis", DurationMs: 10_000) };
        var options = new StructureSearchOptions(
            GeneratedOn: "2026-10-26",
            Weights: PriorWeights(),
            WeightsLabel: "(prior)",
            Episode: new EpisodeOptions(DurationMs: 150_000),
            SeedFrom: 0,
            SeedTo: 1,
            Workers: 8,
            Initial: StructureConfig.Default,
            Grid: grid,
            Limits: StructureGateLimits.Default,
            OutputDirectory: "artifacts/tmp/d6-structure-test",
            SceneLimit: 1,
            SelectionScenes: cheapAxis,
            HeldOutScenes: cheapAxis);

        var first = StructureSearch.Run(options);
        var second = StructureSearch.Run(options);

        Assert.Equal(StructureConfig.Default, first.Initial);
        Assert.Equal(2, first.Rounds.Length);
        Assert.All(first.Rounds, round => Assert.Equal(StructureGrid.Coordinates.Length, round.Coordinates.Length));
        // 每个候选都带两轴读数与完整门（报告 (b)/(c) 的字段面）。
        Assert.All(
            first.Rounds.SelectMany(round => round.Coordinates).SelectMany(coordinate => coordinate.Candidates),
            candidate =>
            {
                Assert.NotNull(candidate.Selection);
                Assert.NotNull(candidate.HeldOut);
                Assert.NotNull(candidate.FullGate);
                Assert.NotNull(candidate.SelectionGain);
                Assert.NotNull(candidate.HeldOutGain);
            });

        // 同 seed / 同网格：每个实际求值的配置聚合分逐位相同（墙钟不参与比较）。
        Assert.Equal(first.Evaluations.Length, second.Evaluations.Length);
        for (var index = 0; index < first.Evaluations.Length; index++)
        {
            Assert.Equal(first.Evaluations[index].Config, second.Evaluations[index].Config);
            Assert.Equal(first.Evaluations[index].Reading.Aggregate, second.Evaluations[index].Reading.Aggregate, 9);
        }

        // 逐候选的配对读数也相同。
        for (var round = 0; round < first.Rounds.Length; round++)
        {
            for (var coordinate = 0; coordinate < first.Rounds[round].Coordinates.Length; coordinate++)
            {
                var left = first.Rounds[round].Coordinates[coordinate];
                var right = second.Rounds[round].Coordinates[coordinate];
                Assert.Equal(left.Verdict, right.Verdict);
                Assert.Equal(left.Candidates.Length, right.Candidates.Length);
                for (var candidate = 0; candidate < left.Candidates.Length; candidate++)
                {
                    Assert.Equal(left.Candidates[candidate].Config, right.Candidates[candidate].Config);
                    Assert.Equal(
                        left.Candidates[candidate].Paired.Lower,
                        right.Candidates[candidate].Paired.Lower,
                        9);
                    Assert.Equal(
                        left.Candidates[candidate].TrainingGate.RelativeGain,
                        right.Candidates[candidate].TrainingGate.RelativeGain,
                        9);
                }
            }
        }

        // 报告 JSON 的确定性字段也相同：把唯一不可复现的 `wallClockMs`（任意深度）剥掉再比。
        Assert.Equal(
            StripWallClock(StructureReport.ToJson(first)),
            StripWallClock(StructureReport.ToJson(second)));
    }

    // ---- 夹具 ----

    // 递归剥掉 `wallClockMs`：它是报告里唯一不逐位可复现的字段（契约 brd-structure-v1）。
    private static string StripWallClock(Dictionary<string, object?> json)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(
                       System.Text.Json.JsonSerializer.Serialize(json, StructureReport.JsonOptions))
                   ?? throw new InvalidOperationException("structure report serialized to null.");
        Strip(node);
        return node.ToJsonString();
    }

    private static void Strip(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            obj.Remove("wallClockMs");
            foreach (var pair in obj.ToList())
            {
                // 报告里合法地有 null（winner / selection / gate / note）——保留键、跳过递归。
                if (pair.Value is { } value)
                    Strip(value);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is { } value)
                    Strip(value);
            }
        }
    }

    private static BardControl Control(ulong banned = 0UL)
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: banned);
        return control;
    }

    private static BardState State() =>
        new(
            NowMs: 0,
            ElapsedMs: 0,
            Song: BardSong.None,
            SongRemainingMs: 0,
            Repertoire: 0,
            SoulVoice: 0,
            CodaCount: 0,
            CausticRemainingMs: 0,
            StormRemainingMs: 0,
            RagingRemainingMs: 0,
            BattleVoiceRemainingMs: 0,
            RadiantFinaleRemainingMs: 0,
            RadiantFinaleStacks: 0,
            HasHawksEye: false,
            HasBarrage: false,
            HasBlastReady: false,
            HasResonantReady: false,
            HasEncoreReady: false,
            EncoreStacks: 0,
            HostileCount: 1,
            Threat: 0f,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: 0,
            RemainingWeaveCapacity: 2,
            InCombat: true);
}
