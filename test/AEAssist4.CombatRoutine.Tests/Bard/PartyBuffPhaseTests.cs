using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// C3：**只在训练侧**生效的队友 buff 相位源。钉四件事：
//   1. `brd-party-buffs-v1` 的装载与固定分位：每 parse 取最早一次合格队友 buff 的 firstApplyMs，
//      n < minSamples 的 status 不采信，nearest-rank 落在真实观测毫秒上；
//   2. 场景 → 副本的解析：全名与击杀截短变体命中，其余退回写明的默认 5 000ms；
//   3. 同一份相位 + 同一 seed 两次逐位相同，换分位读数不同（世界支援窗真的被改写）；
//   4. 评估命令从真实分发链上拒绝 `--party-buffs`（退出码 2），默认 `EpisodeOptions` 没有相位。
public class PartyBuffPhaseTests
{
    // 与 C5 的测试同一条：研究 profile 要显式放行；`CliOptions.Parse` 会注册 boss 轴目录。
    static PartyBuffPhaseTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    // 先验基因组就够：这里量的是分位是否接上、是否可复现，不是策略好坏。
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    private readonly ITestOutputHelper _output;

    public PartyBuffPhaseTests(ITestOutputHelper output) => _output = output;

    // 合成报告：4 份 parse，2 个合格 status；第三个 status 只有 1 份样本（n < minSamples=2），
    // 它在 p0 的 500ms **必须被丢掉**，否则下面的 p25 会变成 500 而不是 2000。
    // 每 parse 最早：p0=2000 / p1=4000 / p2=6000 / p3=8000。
    private const string SyntheticReport = """
        {
          "schema": "brd-party-buffs-v1",
          "fight": "lindwurm",
          "set": "reference",
          "generatedOn": "2026-10-26",
          "minSamples": 2,
          "parses": { "n": 4, "ids": ["p0", "p1", "p2", "p3"], "sources": [] },
          "teammateBuffs": [
            {
              "statusId": 1,
              "name": "Synthetic A",
              "firstStarts": { "n": 4, "min": 2000, "p10": 2000, "p25": 2000, "p50": 4000, "p75": 6000, "p90": 8000, "max": 8000 },
              "perParse": [
                { "id": "p0", "firstApplyMs": 2000 },
                { "id": "p1", "firstApplyMs": 4000 },
                { "id": "p2", "firstApplyMs": 6000 },
                { "id": "p3", "firstApplyMs": 8000 }
              ]
            },
            {
              "statusId": 2,
              "name": "Synthetic B",
              "firstStarts": { "n": 4, "min": 3000, "p10": 3000, "p25": 3000, "p50": 5000, "p75": 7000, "p90": 9000, "max": 9000 },
              "perParse": [
                { "id": "p0", "firstApplyMs": 3000 },
                { "id": "p1", "firstApplyMs": 5000 },
                { "id": "p2", "firstApplyMs": 7000 },
                { "id": "p3", "firstApplyMs": 9000 }
              ]
            },
            {
              "statusId": 3,
              "name": "Synthetic Below Min",
              "firstStarts": { "n": 1, "min": 500, "p10": 500, "p25": 500, "p50": 500, "p75": 500, "p90": 500, "max": 500 },
              "perParse": [
                { "id": "p0", "firstApplyMs": 500 }
              ]
            }
          ],
          "ownBuffs": [],
          "unknownSources": [],
          "warnings": []
        }
        """;

    // 只有 n < minSamples 的 status：有这场、但没有合格分布，应退回默认而不是拿 1 份样本定相位。
    private const string BelowMinOnlyReport = """
        {
          "schema": "brd-party-buffs-v1",
          "fight": "lindwurm",
          "minSamples": 10,
          "parses": { "n": 2, "ids": ["p0", "p1"], "sources": [] },
          "teammateBuffs": [
            {
              "statusId": 1,
              "name": "Synthetic Thin",
              "firstStarts": { "n": 1, "min": 900, "p10": 900, "p25": 900, "p50": 900, "p75": 900, "p90": 900, "max": 900 },
              "perParse": [{ "id": "p0", "firstApplyMs": 900 }]
            }
          ],
          "ownBuffs": [],
          "unknownSources": [],
          "warnings": []
        }
        """;

    private static EpisodeScenario ProbeScene => new("lindwurm");

    [Fact]
    public void TheQuantileIsNearestRankOfEachParsesEarliestQualifyingBuff()
    {
        var path = WriteReport(SyntheticReport, "synthetic-quantiles.json");

        var p25 = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P25);
        var p50 = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P50);
        var p75 = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P75);

        // 4 个样本的 nearest-rank：0.25 -> rank 1、0.50 -> rank 2、0.75 -> rank 3。
        Assert.Equal(2_000, p25.Fights["lindwurm"].SupportStartMs);
        Assert.Equal(4_000, p50.Fights["lindwurm"].SupportStartMs);
        Assert.Equal(6_000, p75.Fights["lindwurm"].SupportStartMs);
        Assert.All(new[] { p25, p50, p75 }, set =>
        {
            var phase = set.Fights["lindwurm"];
            Assert.Equal(4, phase.Samples);
            // 第三个 status 的 n=1 被 minSamples=2 挡掉；合格的只有两个。
            Assert.Equal(2, phase.Statuses);
        });
        Assert.Equal(2, p50.MinSamples);
        Assert.Equal(4, p50.ParseCount);
    }

    [Fact]
    public void ScenariosWithoutAFightResolveToTheStatedDefault()
    {
        var path = WriteReport(SyntheticReport, "synthetic-resolve.json");
        var set = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P50);

        // 全名与击杀截短变体都命中同一场。
        Assert.Equal("lindwurm", set.Resolve("lindwurm").Fight);
        Assert.Equal("lindwurm", set.Resolve("lindwurm-93").Fight);
        Assert.Equal("lindwurm", set.Resolve("lindwurm-88").Fight);
        Assert.Equal(4_000, set.Resolve("lindwurm-93").SupportStartMs);

        // 没有匹配副本：退回 `SimulatedPartySpec.Default.SupportStartMs`（5 000ms），且不应用。
        var free = set.Resolve("free");
        Assert.False(free.Matched);
        Assert.False(free.Applied);
        Assert.Equal(5_000, free.SupportStartMs);
        Assert.Equal("no-matching-fight", free.FallbackReason);
        Assert.Contains("fallback supportStart=5000ms", set.Describe("free"), StringComparison.Ordinal);

        // 命中但没有任何 n >= minSamples 的分布：写明原因，仍然退回默认。
        var thinPath = WriteReport(BelowMinOnlyReport, "synthetic-below-min.json");
        var thin = PartyBuffPhaseSet.Load(thinPath, PartyBuffQuantile.P75).Resolve("lindwurm");
        Assert.True(thin.Matched);
        Assert.False(thin.Applied);
        Assert.Equal(5_000, thin.SupportStartMs);
        Assert.Equal("no-qualifying-samples", thin.FallbackReason);
    }

    [Fact]
    public void TheSamePhaseRunsBitIdenticalAndADifferentQuantileChangesTheTrace()
    {
        var path = WriteReport(SyntheticReport, "synthetic-episode.json");
        var p25 = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P25);
        var p50 = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P50);
        var p50Again = PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P50);

        var baseline = RunProbe(p25);
        var forward = RunProbe(p50);
        var again = RunProbe(p50Again);

        Assert.Equal(forward.Hash, again.Hash);
        Assert.Equal(forward.Result.Summary(), again.Result.Summary());
        Assert.Equal(forward.Result.ObjectiveValue, again.Result.ObjectiveValue);
        // 支援窗起点 2s vs 4s：期望伤害必须真的变，否则"分位接上了"只是读文件。
        Assert.NotEqual(baseline.Hash, forward.Hash);
        Assert.NotEqual(baseline.Result.ExpectedDamage, forward.Result.ExpectedDamage);

        _output.WriteLine(
            string.Create(CultureInfo.InvariantCulture,
                $"p25={baseline.Hash} p50={forward.Hash} p50again={again.Hash} "
                + $"expected={baseline.Result.ExpectedDamage:0.###}/{forward.Result.ExpectedDamage:0.###}"));
    }

    [Fact]
    public void TheDefaultOptionsCarryNoPhaseAndTheCliMapsTheSwitches()
    {
        Assert.Null(new EpisodeOptions().PartyBuffs);

        var off = CliOptions.Parse(["train"]);
        Assert.Null(off.PartyBuffsPath);
        Assert.Null(off.Episode.PartyBuffs);
        Assert.Equal(PartyBuffQuantile.P50, off.PartyBuffQuantile);

        var on = CliOptions.Parse(["train", "--party-buffs=report.json", "--party-buffs-quantile=p25"]);
        Assert.Equal("report.json", on.PartyBuffsPath);
        Assert.Equal(PartyBuffQuantile.P25, on.PartyBuffQuantile);
        // 装载是显式一步：`Parse` 不碰文件（评估命令的拒绝先于文件读取）。
        Assert.Null(on.Episode.PartyBuffs);

        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["train", "--party-buffs-quantile=p25"]));
        Assert.Throws<ArgumentException>(
            () => CliOptions.Parse(["train", "--party-buffs=report.json", "--party-buffs-quantile=p99"]));
    }

    [Fact]
    public void TheControlPathRejectsPartyBuffsOutsideTrain()
    {
        // 真实分发链：评估 / KPI / 下载与 trace 一律退出码 2（不是静默忽略）。
        // 路径故意不存在：守卫在装载之前，所以拒绝不依赖文件是否有效。
        const string missing = "artifacts/tmp/c3w/party-buffs-does-not-exist.json";
        var rejected = new[]
        {
            new[] { "eval", $"--party-buffs={missing}", "--suite=selection", "--allow-research" },
            new[] { "eval", "kpi", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "decisions", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "ceiling", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "prices", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "utility", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "structure", $"--party-buffs={missing}", "--allow-research" },
            new[] { "eval", "kpi-reference", $"--party-buffs={missing}" },
            new[] { "eval", "kpi-thresholds", $"--party-buffs={missing}" },
            new[] { "trace", $"--party-buffs={missing}", "--allow-research" },
            new[] { "baseline", $"--party-buffs={missing}", "--allow-research" },
            new[] { "run", "--seed=10000", $"--party-buffs={missing}" },
        };
        foreach (var arguments in rejected)
            Assert.Equal(2, Program.Main(arguments));
    }

    [Fact]
    public void AReportWithTheWrongSchemaIsRejected()
    {
        var path = WriteReport("""{ "schema": "brd-party-buffs-summary-v1", "sets": [] }""", "synthetic-summary.json");
        var exception = Assert.Throws<InvalidDataException>(
            () => PartyBuffPhaseSet.Load(path, PartyBuffQuantile.P50));
        Assert.Contains("brd-party-buffs-v1", exception.Message, StringComparison.Ordinal);
    }

    private static (EpisodeResult Result, string Hash) RunProbe(PartyBuffPhaseSet phase)
    {
        // 30 秒短场：三个分位的支援窗（2s / 4s / 6s 起、20 秒长）都落在场内。
        var options = new EpisodeOptions(DurationMs: 30_000) { PartyBuffs = phase };
        var result = new BardEpisodeRunner(BardPolicy.Create(Prior), options.OpenerPlanKey, options.PullReady)
            .Run(options, ProbeScene);
        return (result, TraceHash(result));
    }

    private static string WriteReport(string json, string fileName)
    {
        var directory = Path.Combine(Path.GetTempPath(), "aeassist4-party-buffs-tests");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, json);
        return path;
    }

    // 轨迹 + 目标的 FNV-1a 64：同一份相位两跑必须同哈希，换分位至少哈希不同。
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
