using System.Reflection;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 训练目标（`docs/contracts/objective-v4.md`，北极星）：唯一目标 = 每 120 秒的计权威力
/// `RatedPotency / ActiveMs × 120000`；原始威力、加权威力、期望伤害、团辅增量只作诊断。
/// 聚合只按场景权重平均这个"率"，跨代选优用固定选择集。
/// </summary>
public class ObjectiveV4Tests
{
    static ObjectiveV4Tests()
    {
        // 选择集里的 `lindwurm` 是 `Schedules/*.json` 数据文件；与 `ScheduleCliTests` 同一条注册链
        //（`Selection()` 是方法而不是静态字段，正因为要等这次注册）。
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void ObjectiveIsRatedPotencyNormalisedTo120Seconds()
    {
        // 诊断项全部钉在"旧公式会罚"的一侧（DoT 覆盖 0、12 次漏拍、起手晚 9 秒、少打 90 拍），
        // 期望伤害与团辅增量也都给非零：北极星只认 RatedPotency / ActiveMs × 120000。
        // 150 秒里打 1000 计权威力 ⇒ 1000/150000×120000 = 800；加权威力故意给 400：
        // 旧口径会得 320，目标必须只读 RatedPotency。
        var result = Episode(
            ratedPotency: 1_000, weightedPotency: 400, totalPotency: 400, expectedDamage: 1_000,
            partyBuffDamage: 250, dotUptime: 0f, gcdGaps: 12, firstGcdMs: 9_000,
            expectedGcds: 100, gcdSubmissions: 10);

        Assert.Equal(800d, result.ObjectiveValue, 6);
        Assert.StartsWith("objective=800 ", result.Summary(), StringComparison.Ordinal);
        Assert.Contains("rated=1000 ", result.Summary(), StringComparison.Ordinal);
        Assert.Contains("potency=400 ", result.Summary(), StringComparison.Ordinal);
    }

    [Fact]
    public void AggregationAveragesTheRateWithoutDoubleNormalising()
    {
        // ObjectiveValue 本身已是「每 120 秒计权威力」这个率；聚合只按权重平均，不再乘 120000/duration。
        // 两场 150 秒（各 1000 计权威力 → 率 800，权重 2）与一场 600 秒（5000 计权威力 → 率 1000，权重 1）。
        // 期望 = (2×800 + 2×800 + 1×1000)/5 = 840。若再乘一次 120000/duration 会变成别的值。
        var scenarios = new[]
        {
            new EpisodeScenario("short-a", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("short-b", DurationMs: 150_000, FitnessWeight: 2.0),
            new EpisodeScenario("long", DurationMs: 600_000, FitnessWeight: 1.0),
        };
        var results = new[]
        {
            Episode(durationMs: 150_000, ratedPotency: 1_000, weightedPotency: 1_000),
            Episode(durationMs: 150_000, ratedPotency: 1_000, weightedPotency: 1_000),
            Episode(durationMs: 600_000, ratedPotency: 5_000, weightedPotency: 5_000),
        };

        Assert.Equal(800d, results[0].ObjectiveValue, 9);
        Assert.Equal(800d, results[1].ObjectiveValue, 9);
        Assert.Equal(1_000d, results[2].ObjectiveValue, 9);
        Assert.Equal(840d, EpisodeSuite.Aggregate(scenarios, results), 9);

        // 十分钟场次的计权总量是 150 秒场次的 5 倍，但它的"率"只有 1.25 倍，不独占适应度。
        Assert.True(results[2].RatedPotency > results[0].RatedPotency * 4);
        Assert.True(results[2].ObjectiveValue < results[0].ObjectiveValue * 2);
    }

    // 只有目标相关的字段需要区分；其余读数填中性值，别让"顺手写出来的诊断项"变成隐含输入。
    // `weightedPotency` 与 `ratedPotency` 分开给：v3 公式读前者，v4 公式必须只读后者。
    private static EpisodeResult Episode(
        double expectedDamage = 0,
        double partyBuffDamage = 0,
        long? durationMs = null,
        double ratedPotency = 0,
        float weightedPotency = 0,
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
            RatedPotency = ratedPotency,
            TotalPotency = totalPotency,
            DirectPotency = totalPotency,
            DotPotency = 0,
            WeightedPotency = weightedPotency,
            WeightedDirectPotency = weightedPotency,
            WeightedDotPotency = 0,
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
