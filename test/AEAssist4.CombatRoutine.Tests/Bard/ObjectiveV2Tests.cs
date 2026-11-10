using System.Reflection;
using System.Text.Json;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 训练目标（`docs/contracts/objective-v2.md` §1–§3，改造方案 §5.1 北极星）：
/// 唯一目标 = 每 120 秒的原始总威力 `TotalPotency / ActiveMs × 120000`；期望伤害、团辅增量
/// 与 v1 的四项塑形全部只作诊断，不进目标。聚合只按场景权重平均这个"率"，不再二次归一；
/// 跨代选优用固定选择集（轮换禁用与 `mix*` 只服务候选 fitness）。
/// </summary>
public class ObjectiveV2Tests
{
    static ObjectiveV2Tests()
    {
        // 选择集里的 `lindwurm` 是 `Schedules/*.json` 数据文件；与 `ScheduleCliTests` 同一条注册链
        //（`Selection()` 是方法而不是静态字段，正因为要等这次注册）。
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void ObjectiveIsTotalPotencyNormalisedTo120Seconds()
    {
        // 诊断项全部钉在"旧公式会罚"的一侧（DoT 覆盖 0、12 次漏拍、起手晚 9 秒、少打 90 拍），
        // 期望伤害与团辅增量也都给非零：北极星只认 TotalPotency / ActiveMs × 120000。
        // 150 秒里打 1000 威力 ⇒ 1000/150000×120000 = 800。
        var result = Episode(
            totalPotency: 1_000, expectedDamage: 1_000, partyBuffDamage: 250, dotUptime: 0f,
            gcdGaps: 12, firstGcdMs: 9_000, expectedGcds: 100, gcdSubmissions: 10);

        Assert.Equal(800d, result.ObjectiveValue, 6);
        Assert.StartsWith("objective=800 ", result.Summary(), StringComparison.Ordinal);
    }

    [Fact]
    public void NoShapingTermsSurvive()
    {
        // `Score` 这个成员必须整个消失：留着它就会有第二条"算分"的路可走。
        var members = typeof(EpisodeResult).GetMembers(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
        Assert.DoesNotContain(members, member => member.Name == "Score");

        // 第二组输入（诊断项全在"最好"的一侧、期望伤害/团辅与上一例不同）：目标仍只由威力决定。
        // 150 秒里打 987.5 威力 ⇒ 987.5/150000×120000 = 790。
        var result = Episode(
            totalPotency: 987.5f, expectedDamage: 50_000, partyBuffDamage: 12.25, dotUptime: 1f,
            gcdGaps: 0, firstGcdMs: 1_250, expectedGcds: 48, gcdSubmissions: 48);

        Assert.Equal(790d, result.ObjectiveValue, 6);
    }

    [Fact]
    public void AggregationAveragesTheRateWithoutDoubleNormalising()
    {
        // ObjectiveValue 本身已是「每 120 秒威力」这个率；聚合只按权重平均，不再乘 120000/duration。
        // 两场 150 秒（各 1000 威力 → 率 800，权重 2）与一场 600 秒（5000 威力 → 率 1000，权重 1）。
        // 期望 = (2×800 + 2×800 + 1×1000)/5 = 840。若再乘一次 120000/duration 会变成别的值。
        var scenarios = new[]
        {
            new EpisodeScenario("short-a", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("short-b", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("long", DurationMs: 600_000, FitnessWeight: 1.0),
        };
        var results = new[]
        {
            Episode(durationMs: 150_000, totalPotency: 1_000),
            Episode(durationMs: 150_000, totalPotency: 1_000),
            Episode(durationMs: 600_000, totalPotency: 5_000),
        };

        Assert.Equal(800d, results[0].ObjectiveValue, 9);
        Assert.Equal(800d, results[1].ObjectiveValue, 9);
        Assert.Equal(1_000d, results[2].ObjectiveValue, 9);
        Assert.Equal(840d, EpisodeSuite.Aggregate(scenarios, results), 9);

        // 十分钟场次的原始总量是 150 秒场次的 5 倍，但它的"率"只有 1.25 倍，不独占适应度。
        Assert.True(results[2].TotalPotency > results[0].TotalPotency * 4);
        Assert.True(results[2].ObjectiveValue < results[0].ObjectiveValue * 2);
    }

    [Fact]
    public void SelectionIsFixedAndExcludesHeldOut()
    {
        var first = EpisodeScenarios.Selection();
        Assert.Equal(first.Select(scenario => scenario.Name), EpisodeScenarios.Selection().Select(scenario => scenario.Name));
        Assert.Equal(first.Select(EpisodeScenarios.Weight), EpisodeScenarios.Selection().Select(EpisodeScenarios.Weight));

        Assert.Equal(new[] { "free", "burst-locked", "dot-locked", "banned", "lindwurm" },
            first.Select(scenario => scenario.Name));
        Assert.Equal(new[] { 2.0, 1.0, 1.0, 1.0, 1.5 }, first.Select(EpisodeScenarios.Weight));

        // 禁用名单是固定的那两个技能，不是 `Training(generation)` 里按代轮换的那份。
        Assert.Equal(EpisodeScenarios.Mask("empyreal-arrow", "barrage"), first[3].BannedActions);
        Assert.Equal(first[3].BannedActions, EpisodeScenarios.Selection()[3].BannedActions);

        // heldout（`mix5..mix8`）永不参与选优。
        var names = first.Select(scenario => scenario.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(names.Intersect(new[] { "mix5", "mix6", "mix7", "mix8" }, StringComparer.Ordinal));
        foreach (var scenario in EpisodeScenarios.HeldOut)
            Assert.DoesNotContain(scenario.Name, names);
    }

    // 训练器只认 10 维基因组；388 与任何其它不支持长度走同一个错误，
    // 不再有"只解码估值段"的分支。
    [Fact]
    public void LoadWeightsTakesTheTenValueGenomeAndRejectsEveryOtherLength()
    {
        Assert.Equal(10, BardTuning.Count);

        var genome = BardTuning.Prior with { DotRefreshWindowMs = 12_000L };
        var tenPath = Path.Combine(AppContext.BaseDirectory, $"genome-{Guid.NewGuid():N}.json");
        var legacyPath = Path.Combine(AppContext.BaseDirectory, $"legacy-weights-{Guid.NewGuid():N}.json");
        var badPath = Path.Combine(AppContext.BaseDirectory, $"bad-weights-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tenPath, JsonSerializer.Serialize(new { w = genome.ToWeights() }));
            var loaded = GenomeLoader.LoadWeights(tenPath);
            Assert.Equal(BardTuning.Count, loaded.Length);
            Assert.Equal(genome, BardTuning.FromWeights(loaded));

            // 388 是 10 维之前的布局：它和 358 一样抛，错误里点名期望的长度与实际长度。
            File.WriteAllText(legacyPath, JsonSerializer.Serialize(new { w = new float[388] }));
            var legacy = Assert.Throws<ArgumentException>(() => GenomeLoader.LoadWeights(legacyPath));
            File.WriteAllText(badPath, JsonSerializer.Serialize(new { w = new float[358] }));
            var other = Assert.Throws<ArgumentException>(() => GenomeLoader.LoadWeights(badPath));

            foreach (var (exception, length) in new[] { (legacy, "388"), (other, "358") })
            {
                Assert.Contains($"expected {BardTuning.Count}", exception.Message, StringComparison.Ordinal);
                Assert.Contains(length, exception.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(tenPath);
            File.Delete(legacyPath);
            File.Delete(badPath);
        }
    }

    // 只有目标相关的字段需要区分；其余读数填中性值，别让"顺手写出来的诊断项"变成隐含输入。
    private static EpisodeResult Episode(
        double expectedDamage = 0,
        double partyBuffDamage = 0,
        long? durationMs = null,
        float totalPotency = 0,
        float dotUptime = 0f,
        int gcdGaps = 0,
        long firstGcdMs = 0,
        double expectedGcds = 0,
        int gcdSubmissions = 0)
    {
        var duration = durationMs ?? 150_000;
        return new EpisodeResult
        {
            Scenario = "probe",
            Schedule = "probe",
            DurationMs = duration,
            ForcedIdleMs = 0,
            InvulnerableMs = 0,
            ActiveMs = duration,
            ExpectedGcds = expectedGcds,
            TotalPotency = totalPotency,
            DirectPotency = 0,
            DotPotency = 0,
            AdjustedPotency = 0,
            DamageDealt = 0,
            ExpectedDamage = expectedDamage,
            PartyDamage = partyBuffDamage,
            PartyBuffDamage = partyBuffDamage,
            GcdSubmissions = gcdSubmissions,
            OgcdSubmissions = 0,
            DistinctActions = 0,
            GcdGaps = gcdGaps,
            FirstGcdMs = firstGcdMs,
            MinGcdIntervalMs = 0,
            AverageGcdIntervalMs = 0,
            MaxGcdIntervalMs = 0,
            DotUptime = dotUptime,
            WastedBurstMs = 0,
            ControlViolations = 0,
            Trace = [],
            UsedActions = new Dictionary<uint, int>(),
            Failures = new Dictionary<ErrorCode, int>(),
            Decisions = [],
        };
    }
}

