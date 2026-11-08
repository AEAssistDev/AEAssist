using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 逐动作冷却覆盖率（`EpisodeResult.ActionCoverage`）的门禁：
//  * 表里只放"有复唱、但不是 GCD 填充/药水/防御"的动作；
//  * 每条读数的口径可复算（`可用次数 = floor(有效时长 × 层数 / 复唱) + 层数`）；
//  * 没开 KPI 采样的场次是空表，而不是一片 0 空转。
//
// 跑训练器同款跑道（`TrainingWorld` + 生产 `CombatScheduler`），30 秒足够覆盖一个 GCD 循环。
public class BardActionCoverageTests
{
    static BardActionCoverageTests() => TrainingWorld.Configure(allowResearch: true);

    private const int DurationMs = 30_000;

    [Fact]
    public void CoverageTableOnlyCarriesMeasuredOgcds()
    {
        var result = RunAi();
        Assert.NotNull(result.KpiSamples);

        var expected = ExpectedMeasuredActions();
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, result.ActionCoverage.Count);
        foreach (var key in expected)
        {
            Assert.Contains(result.ActionCoverage, row => row.Action == key);
        }
    }

    [Fact]
    public void EveryRowIsAWellFormedOpportunityRatio()
    {
        var result = RunAi();
        Assert.NotEmpty(result.ActionCoverage);
        Assert.True(result.ActiveMs > 0);

        foreach (var row in result.ActionCoverage)
        {
            Assert.True(row.Opportunities >= 1d, $"{row.Action}: opportunities={row.Opportunities}");
            Assert.InRange(row.IdleShare, 0d, 1d);
            Assert.InRange(row.Coverage, 0d, 1d);
            Assert.True(row.Casts >= 0);
            // 充能账允许"比 floor 多一拍"（开场层数 + 收尾那一发），但不会超出量级。
            Assert.True(
                row.Casts <= row.Opportunities + 1d,
                $"{row.Action}: casts={row.Casts} opportunities={row.Opportunities}");
            Assert.True(row.ReadyCappedMs >= 0);
        }

        // 30 秒里 120 秒复唱最多按一次；开场就按掉的那一发应判成"没有空转"。
        var raging = Row(result, "raging-strikes");
        Assert.Equal(1d, raging.Opportunities);
        Assert.True(raging.Casts >= 1, "the opening window should fire Raging Strikes");
        Assert.Equal(0d, raging.IdleShare, 3);
    }

    [Fact]
    public void CoverageIsEmptyWhenKpiSamplingIsOff()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), "opener.3g100");
        var result = runner.Run(
            new EpisodeOptions(DurationMs: DurationMs),
            new EpisodeScenario("coverage-no-kpi", DurationMs: DurationMs));

        Assert.Null(result.KpiSamples);
        Assert.Empty(result.ActionCoverage);
        Assert.Equal("coverage=<none>", result.DescribeCoverage());
    }

    // 150 秒木桩的验收线：团辅四件不许空转、DoT 不许掉、充能类不许大量空转。
    // 口径见 `BardActionCoverageCalculator`：可用次数 = 开场层数 + ∫dt/有效复唱（向下取整）。
    [Fact]
    public void DummyFightKeepsTheBurstPackageAndDots()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), "opener.3g100");
        var result = runner.Run(
            new EpisodeOptions(DurationMs: 150_000, CollectKpi: true),
            new EpisodeScenario("coverage-150s", DurationMs: 150_000));

        Assert.True(result.DotUptime >= 0.98, $"dotUptime={result.DotUptime:P1}");

        foreach (var action in new[] { "raging-strikes", "battle-voice", "radiant-finale", "barrage" })
        {
            var row = result.ActionCoverage.SingleOrDefault(candidate => candidate.Action == action);
            Assert.True(row.Action == action, $"{action}: missing from the coverage table");
            Assert.True(row.Casts >= 2, $"{action}: casts={row.Casts}");
            Assert.True(row.IdleShare <= 0.05, $"{action}: idle={row.IdleShare:P0}");
        }

        // 15 秒充能类：碎心箭（3 层，与 AoE 形态共用充能组）与九天连箭各自不许丢超过一成。
        foreach (var action in new[] { "heartbreak-shot", "empyreal-arrow" })
        {
            var row = result.ActionCoverage.SingleOrDefault(candidate => candidate.Action == action);
            Assert.True(row.Action == action, $"{action}: missing from the coverage table");
            Assert.True(row.IdleShare <= 0.10, $"{action}: idle={row.IdleShare:P0}");
        }
    }

    private static EpisodeResult RunAi()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: DurationMs, CollectKpi: true),
            new EpisodeScenario("coverage-30s", DurationMs: DurationMs));
    }

    private static BardActionCoverageRow Row(EpisodeResult result, string action) =>
        result.ActionCoverage.Single(row => row.Action == action);

    // 期望集合直接由动作目录算：定理（只测 oGCD、有规范 id、不带防御标签），不抄一张名单。
    private static List<string> ExpectedMeasuredActions()
    {
        var keys = new List<string>(BardActions.Count);
        foreach (var def in BardActions.Defs)
        {
            if (def.Kind != AEAssist4.CombatRoutine.Contracts.ActionKind.Ogcd)
                continue;
            if (def.CanonicalId == 0 || (def.Tags & BardActionTag.Defensive) != 0)
                continue;
            if ((def.Tags & BardActionTag.Song) != 0)
                continue;
            if (def.RecastMs < BardActionCoverageCalculator.MinimumMeasuredRecastMs)
                continue;
            // 单体场：AoE 形态（死亡箭雨）与单体形态共用同一组充能，不计入覆盖率表。
            if ((def.Tags & BardActionTag.Aoe) != 0)
                continue;
            keys.Add(def.Key.Value);
        }

        return keys;
    }
}
