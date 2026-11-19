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
        var runner = new BardEpisodeRunner(BardPolicy.Create(), "opener.3g100");
        var result = runner.Run(
            new EpisodeOptions(DurationMs: DurationMs),
            new EpisodeScenario("coverage-no-kpi", DurationMs: DurationMs));

        Assert.Null(result.KpiSamples);
        Assert.Empty(result.ActionCoverage);
        Assert.Equal("coverage=<none>", result.DescribeCoverage());
    }

    /// <summary>
    /// 假人战里爆发包与两条 DoT 都得真的交出去：150 秒里每一项至少两次、且没有整段空转。
    ///
    /// <para>
    /// 这一条是"爆发包整段丢失"的底线——2026-11 之前它漏过一次：三件开关与纷乱箭的威力是 0，
    /// 逐拍收益排序永远选不中它们，150 秒只在起手 plan 里各交了一发，而当时没有任何读数变红。
    /// 判据读世界真接受的提交（`ActionCoverage`），所以排班表写得再对、交不出去也过不了。
    /// </para>
    /// </summary>
    [Fact]
    public void DummyFightKeepsTheBurstPackageAndDots()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(), "opener.3g100");
        var result = runner.Run(
            new EpisodeOptions(DurationMs: 150_000, CollectKpi: true),
            new EpisodeScenario("coverage-150s", DurationMs: 150_000));

        Assert.True(result.DotUptime >= 0.98f, $"dot uptime {result.DotUptime:P2}");

        AssertRow(result, "raging-strikes", minimumCasts: 2, maximumIdle: 0.05);
        AssertRow(result, "battle-voice", minimumCasts: 2, maximumIdle: 0.05);
        AssertRow(result, "radiant-finale", minimumCasts: 2, maximumIdle: 0.05);
        AssertRow(result, "barrage", minimumCasts: 2, maximumIdle: 0.05);

        // 这两件是"没窗也要找机会交"的：充能/复唱允许它们在窗口之间补一发，只要求别整段睡着。
        AssertRow(result, "heartbreak-shot", minimumCasts: 0, maximumIdle: 0.10);
        AssertRow(result, "empyreal-arrow", minimumCasts: 0, maximumIdle: 0.10);
    }

    private static void AssertRow(EpisodeResult result, string action, int minimumCasts, double maximumIdle)
    {
        var matches = result.ActionCoverage.Where(candidate => candidate.Action == action).ToList();
        Assert.True(matches.Count == 1, $"expected one coverage row for {action}; have {result.DescribeCoverage()}");
        var row = matches[0];
        Assert.True(row.Casts >= minimumCasts, $"{action}: casts={row.Casts} < {minimumCasts}");
        Assert.True(
            row.IdleShare <= maximumIdle,
            $"{action}: idle={row.IdleShare:P1} > {maximumIdle:P1} (cast {row.Casts} of {row.Opportunities:0.#})");
    }

    private static EpisodeResult RunAi()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(), "opener.3g100");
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
