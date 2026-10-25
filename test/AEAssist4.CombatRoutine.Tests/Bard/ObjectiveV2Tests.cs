using System.Reflection;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// objective v2（`docs/contracts/objective-v2.md` §1–§3）：训练目标只有
/// **自己的期望伤害 + 团辅给队友的增量伤害**，v1 的四项塑形一项都不留；
/// 聚合折算到 120 秒视界；跨代选优用**固定选择集**（轮换禁用与 `mix*` 只服务候选 fitness）。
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
    public void ObjectiveIsOwnPlusPartyBuff()
    {
        // 所有诊断项都在"旧公式会罚"的一侧：DoT 覆盖 0、12 次漏拍、起手晚 9 秒、少打 90 拍。
        var result = Episode(
            expectedDamage: 1_000, partyBuffDamage: 250, dotUptime: 0f,
            gcdGaps: 12, firstGcdMs: 9_000, expectedGcds: 100, gcdSubmissions: 10);

        Assert.Equal(1_250d, result.ObjectiveValue);
        Assert.StartsWith("objective=1250 ", result.Summary(), StringComparison.Ordinal);
    }

    [Fact]
    public void NoShapingTermsSurvive()
    {
        // `Score` 这个成员必须整个消失：留着它就会有第二条"算分"的路可走。
        var members = typeof(EpisodeResult).GetMembers(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
        Assert.DoesNotContain(members, member => member.Name == "Score");

        // 第二组输入（诊断项全在"最好"的一侧）：目标仍然只有两项之和。
        var result = Episode(
            expectedDamage: 987.5, partyBuffDamage: 12.25, dotUptime: 1f,
            gcdGaps: 0, firstGcdMs: 1_250, expectedGcds: 48, gcdSubmissions: 48);

        Assert.Equal(999.75d, result.ObjectiveValue, 6);
    }

    [Fact]
    public void AggregationNormalisesTo120Seconds()
    {
        // 两个 150 秒场次（各 1000，权重 2）与一个 600 秒场次（4000，权重 1）。
        // 不折算就直接加权平均： (2×1000 + 2×1000 + 1×4000) / 5 = 1600 —— 十分钟场次靠"打得久"
        // 把分数拉上去。折算到 120 秒之后，三场的单位时间质量都是 800。
        var scenarios = new[]
        {
            new EpisodeScenario("short-a", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("short-b", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("long", DurationMs: 600_000, FitnessWeight: 1.0),
        };
        var results = new[]
        {
            Episode(durationMs: 150_000, expectedDamage: 1_000),
            Episode(durationMs: 150_000, expectedDamage: 1_000),
            Episode(durationMs: 600_000, expectedDamage: 4_000),
        };

        var expected = ((2d * 1_000 * (120_000d / 150_000)) + (2d * 1_000 * (120_000d / 150_000))
                        + (1d * 4_000 * (120_000d / 600_000))) / 5d;
        Assert.Equal(expected, EpisodeSuite.Aggregate(scenarios, results), 9);
        Assert.Equal(800d, EpisodeSuite.Aggregate(scenarios, results), 9);

        // 十分钟场次的原始总量是 150 秒场次的 4 倍，但折算后它没有独占适应度。
        var unnormalised = ((2d * 1_000) + (2d * 1_000) + (1d * 4_000)) / 5d;
        Assert.Equal(1_600d, unnormalised);
        Assert.True(EpisodeSuite.Aggregate(scenarios, results) < unnormalised);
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

        // 禁用名单是**固定**的那两个技能，不是 `Training(generation)` 里按代轮换的那份。
        Assert.Equal(EpisodeScenarios.Mask("empyreal-arrow", "barrage"), first[3].BannedActions);
        Assert.Equal(first[3].BannedActions, EpisodeScenarios.Selection()[3].BannedActions);

        // heldout（`mix5..mix8`）永不参与选优。
        var names = first.Select(scenario => scenario.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(names.Intersect(new[] { "mix5", "mix6", "mix7", "mix8" }, StringComparer.Ordinal));
        foreach (var scenario in EpisodeScenarios.HeldOut)
            Assert.DoesNotContain(scenario.Name, names);
    }

    // 训练器只认 10 维基因组与旧 388 维文件：前者原样读，后者经 `BardTuning.FromWeights` 解码成 10 维。
    // 其它长度（含已删除的 322/330/338/358 迁移链）一律抛，不猜映射。
    [Fact]
    public void LoadWeightsTakesTheTenValueGenomeAndDecodesLegacy388()
    {
        Assert.Equal(10, BardTuning.Count);
        Assert.Equal(388, BardTuning.LegacyCount);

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

            // 旧 388 布局的估值段起点是 380；只有 DoT 刷新窗被搬进新基因组。
            var legacy = new float[BardTuning.LegacyCount];
            legacy[380] = 0.5f;   // 8 000 × (1 + 0.5) = 12 000
            File.WriteAllText(legacyPath, JsonSerializer.Serialize(new { w = legacy }));
            var decoded = GenomeLoader.LoadWeights(legacyPath);
            Assert.Equal(BardTuning.Count, decoded.Length);
            Assert.Equal(12_000L, BardTuning.FromWeights(decoded).DotRefreshWindowMs);

            File.WriteAllText(badPath, JsonSerializer.Serialize(new { w = new float[358] }));
            var exception = Assert.Throws<ArgumentException>(() => GenomeLoader.LoadWeights(badPath));
            Assert.Contains(BardTuning.Count.ToString(), exception.Message, StringComparison.Ordinal);
            Assert.Contains(BardTuning.LegacyCount.ToString(), exception.Message, StringComparison.Ordinal);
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
            TotalPotency = 0,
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
            IntentCounts = [0, 0, 0, 0],
            IntentSwitches = 0,
            AveragePhaseMs = 0,
            WastedBurstMs = 0,
            ControlViolations = 0,
            Trace = [],
            UsedActions = new Dictionary<uint, int>(),
            Failures = new Dictionary<ErrorCode, int>(),
            Decisions = [],
        };
    }
}
