using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// OpportunityMath 的口径门禁：期望值全部按定义手算成字面量，不调用被测函数自己算。
/// <para>
/// 口径是 lead 修正后的版本：相邻两发的约束是复唱，不是 gcd(周期, 复唱)；相位不稳（周期不整除复唱）时
/// Δ 硬置 0。这些用例钉住「上界怎么算」、「什么时候不给上界」，以及「共享充能池只算一笔钱」。
/// </para>
/// <para>
/// <see cref="CyclePotency"/> 是旧的默认分母（198720），只作为 <see cref="OpportunityMath.Evaluate"/> 的
/// 标量输入；它不参与这里断言的任何量（Δ 与毛额都不除分母），所以默认分母改标定值不影响这些用例。
/// </para>
/// </summary>
public sealed class OpportunityMathTests
{
    private const long CycleMs = 120_000;
    private const long WindowMs = 20_000;
    private const decimal CyclePotency = 198_720m;

    private static OpportunityRow Evaluate(
        string resource,
        long recastMs,
        int charges,
        decimal potency,
        bool procGated = false) =>
        OpportunityMath.Evaluate(new OpportunityInput(
            resource,
            "Ogcd",
            recastMs,
            charges,
            potency,
            CycleMs,
            WindowMs,
            CyclePotency,
            procGated));

    /// <summary>按成员 key 找报告里的池行：池聚合后成员可能不止一个，用成员找而不是用资源名找。</summary>
    private static OpportunityRow ReportRow(string member) =>
        OpportunityAnalyzer.Build(null).Rows.Single(row => row.Members.Contains(member));

    /// <summary>
    /// DoT 刷新（侧风/风蚀同款 45 秒复唱）：120000 % 45000 = 30000，相位漂移。
    /// 8 次刷新的落点均匀铺满 120 秒，挑不出能长期钉在窗里的偏移，所以 Δ 必须是 0，而不是「窗内能塞 2 发」。
    /// </summary>
    [Fact]
    public void DotRefresh_UnstablePhase_GetsNoUpperBound()
    {
        var row = Evaluate("wardens-paean", 45_000, 1, 0m);

        Assert.False(row.PhaseStable);
        Assert.Equal(2.666667m, row.CastsPerCycle);
        Assert.Equal(0.444444m, row.BaselineInWindow);
        Assert.Equal(1, row.BestInWindow);
        Assert.Equal(0m, row.DeltaPerCycle);
        Assert.Equal(0m, row.GrossPotencyPerCycle);
        Assert.Equal("drifting-phase", row.Why);
    }

    /// <summary>
    /// 侧风（60 秒复唱）：120000 % 60000 = 0，相位稳定。窗内基线 1/3 发，挑最好偏移稳定拿 1 发，
    /// Δ = 2/3 发/周期——这是真正可提的一笔钱。
    /// </summary>
    [Fact]
    public void Sidewinder_StablePhase_KeepsPhaseGain()
    {
        var row = Evaluate("sidewinder", 60_000, 1, 400m);

        Assert.True(row.PhaseStable);
        Assert.Equal(2m, row.CastsPerCycle);
        Assert.Equal(0.333333m, row.BaselineInWindow);
        Assert.Equal(1, row.BestInWindow);
        Assert.Equal(0.666667m, row.DeltaPerCycle);
        Assert.Equal(266.666667m, row.GrossPotencyPerCycle);
        Assert.Equal("stable-phase", row.Why);
    }

    /// <summary>
    /// 碎心箭与死亡箭雨共用一个三层充能池（事实表复唱组 9），所以按池断言：一周期 8 发是池的总发数，
    /// 不是每种形态各 8 发。稳定相位下进窗带满层，窗内边打边回，最好相位 = min(8, 3 + ⌊20000/15000⌋) = 4 发，
    /// Δ = 4 − 4/3 = 8/3 发/周期。
    /// </summary>
    [Fact]
    public void HeartbreakShot_Charges_AllowBankingInsideWindow()
    {
        var row = ReportRow("heartbreak-shot");

        Assert.Equal("heartbreak-shot|rain-of-death", row.Resource);
        Assert.True(row.PhaseStable);
        Assert.Equal(8m, row.CastsPerCycle);
        Assert.Equal(1.333333m, row.BaselineInWindow);
        Assert.Equal(4, row.BestInWindow);
        Assert.Equal(2.666667m, row.DeltaPerCycle);
        Assert.Equal(480m, row.GrossPotencyPerCycle);
        Assert.Equal("stable-phase", row.Why);
    }

    /// <summary>
    /// 15 秒复唱、单层：均匀密集只保证「每个窗至少落一发」，窗内两发是「挑最好偏移」的结果，
    /// 不是随便哪个偏移都有两发。这里钉住 BestInWindow = 1 + ⌊19999/15000⌋ = 2。
    /// </summary>
    [Fact]
    public void EmpyrealArrow_DenseStablePhase_BestOffsetStillNeedsAlignment()
    {
        var row = Evaluate("empyreal-arrow", 15_000, 1, 260m);

        Assert.True(row.PhaseStable);
        Assert.Equal(8m, row.CastsPerCycle);
        Assert.Equal(1.333333m, row.BaselineInWindow);
        Assert.Equal(2, row.BestInWindow);
        Assert.Equal(0.666667m, row.DeltaPerCycle);
        Assert.Equal(173.333333m, row.GrossPotencyPerCycle);
        Assert.Equal("stable-phase", row.Why);
    }

    /// <summary>
    /// 1 秒复唱（诗心）：周期内 120 发，窗内基线 20 发，最好偏移也只有 1 + ⌊19999/1000⌋ = 20 发，
    /// 与基线持平——Δ 为 0，标 no-headroom。数字不动；它的复唱由「歌判定给的 proc」门控（事实表里
    /// 有 <c>active-song</c> / <c>repertoire</c> 两条前提），所以另挂一条注记说明 120 只是供给上界。
    /// </summary>
    [Fact]
    public void PitchPerfect_OneSecondRecast_NoHeadroom()
    {
        var row = Evaluate("pitch-perfect", 1_000, 1, 0m, procGated: true);

        Assert.True(row.PhaseStable);
        Assert.Equal(120m, row.CastsPerCycle);
        Assert.Equal(20m, row.BaselineInWindow);
        Assert.Equal(20, row.BestInWindow);
        Assert.Equal(0m, row.DeltaPerCycle);
        Assert.Equal(0m, row.GrossPotencyPerCycle);
        Assert.Equal("no-headroom", row.Why);
        Assert.Equal(
            "recast is proc-gated; recast-derived cast count is an upper bound on supply, not actual casts",
            row.Note);
    }

    /// <summary>3 秒复唱的另一形态：40 发/周期、基线 20/3、最好 7，Δ = 1/3 发/周期。</summary>
    [Fact]
    public void ThreeSecondRecast_SmallButPositiveDelta()
    {
        var row = Evaluate("hypothetical-3s", 3_000, 1, 220m);

        Assert.True(row.PhaseStable);
        Assert.Equal(40m, row.CastsPerCycle);
        Assert.Equal(6.666667m, row.BaselineInWindow);
        Assert.Equal(7, row.BestInWindow);
        Assert.Equal(0.333333m, row.DeltaPerCycle);
        Assert.Equal(73.333333m, row.GrossPotencyPerCycle);
    }

    /// <summary>Δ 不许出负数：最好相位还不如均匀基线时取 0；相位不稳时同样硬置 0。</summary>
    [Fact]
    public void Delta_ClampsNegativeGainToZero()
    {
        Assert.Equal(0m, OpportunityMath.ComputeDelta(true, 1, Fraction.FromDecimal(2.5m)).ToDecimal(6));
        Assert.Equal(0m, OpportunityMath.ComputeDelta(false, 7, Fraction.FromDecimal(0.5m)).ToDecimal(6));
    }

    /// <summary>
    /// 碎心箭（id 36975，威力 180）与死亡箭雨（id 117，威力 100）是同一充能池的单体/AoE 两种形态：
    /// 事实表里两条都是 <c>15000ms / 3 层</c>、复唱组都是 9。聚合后只有一行，成员两个，威力取池内最高 180，
    /// 一周期总共 8 发、Δ = 8/3 发、毛额 = 8/3 × 180 = 480——不是 480 与 266.67 各算一笔。
    /// </summary>
    [Fact]
    public void HeartbreakShotAndRainOfDeathShareOneChargePool()
    {
        var report = OpportunityAnalyzer.Build(null);
        var pool = report.Rows.Single(row => row.Members.Count == 2);

        Assert.Equal("heartbreak-shot|rain-of-death", pool.Resource);
        Assert.Equal(new[] { "heartbreak-shot", "rain-of-death" }, pool.Members);
        Assert.Equal(15_000L, pool.RecastMs);
        Assert.Equal(3, pool.Charges);
        Assert.Equal(180m, pool.Potency);
        Assert.Equal(2.666667m, pool.DeltaPerCycle);
        Assert.Equal(480m, pool.GrossPotencyPerCycle);
    }

    /// <summary>
    /// 9 条 <c>120000 / 1</c> 的 buff 复唱与层数完全相同，但它们不是单/AoE 对（一条都不带 Aoe），
    /// 所以必须仍是 9 行——合并判据要求「恰好一个成员是 Aoe」，不能只看 (recast, charges)。
    /// </summary>
    [Fact]
    public void NineMinuteBuffRowsAreNotMergedTogether()
    {
        var report = OpportunityAnalyzer.Build(null);
        var buffs = report.Rows.Where(row => row.RecastMs == 120_000 && row.Charges == 1).ToArray();

        Assert.Equal(9, buffs.Length);
        Assert.All(buffs, row =>
        {
            Assert.Single(row.Members);
            Assert.Equal(row.Resource, row.Members[0]);
        });
    }

    /// <summary>
    /// 默认分母必须落在实测的 120 秒周期威力带里（三场 selection 的 <c>policyPer120s</c>：
    /// 25735.82 / 26903.34 / 25560.91）。它取中位数，所以断言用区间而不是钉死一个数；
    /// 同时钉住纯表推导的上界（满级 GCD 形态 11 条、威力和 3370、48 槽 → 161760）——那是 6.3 倍，
    /// 用它当分母会把整张表都标成「需要定向读数」。
    /// </summary>
    [Fact]
    public void DefaultCyclePotencyLandsInTheMeasuredBand()
    {
        var estimate = OpportunityAnalyzer.DefaultCycleEstimate(CycleMs);

        Assert.InRange(estimate.Potency, 24_000m, 27_000m);
        Assert.Equal(161_760m, estimate.TableUpperPotency);
    }

    /// <summary>
    /// 报告必须覆盖全部充能池（17 条 oGCD → 16 个池，含 Δ=0），按结构上界降序；
    /// 两次构造的 JSON 必须逐字节相同，且每行都带 members 数组。
    /// </summary>
    [Fact]
    public void Report_IsCompleteSortedAndByteIdenticalAcrossRuns()
    {
        var report = OpportunityAnalyzer.Build(null);

        Assert.Equal(16, report.Rows.Count);
        Assert.All(report.Rows, row => Assert.Equal("Ogcd", row.Kind));
        Assert.All(report.Rows, row => Assert.NotEmpty(row.Members));
        Assert.Equal(WindowMs, report.WindowMs);
        Assert.Equal("analyze opportunity", report.GeneratedBy);
        Assert.Equal("declared-recast-group", report.PoolBasis);

        for (var index = 1; index < report.Rows.Count; index++)
            Assert.True(report.Rows[index - 1].GrossPotencyPerCycle >= report.Rows[index].GrossPotencyPerCycle);

        var first = OpportunityCommand.Serialize(report);
        var second = OpportunityCommand.Serialize(OpportunityAnalyzer.Build(null));
        Assert.Equal(first, second);
        Assert.Contains("\"generatedBy\": \"analyze opportunity\"", first, StringComparison.Ordinal);
        Assert.Contains("\"members\": [", first, StringComparison.Ordinal);
        Assert.DoesNotContain("timestamp", first, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 决策表与事实表的对账结果固定：17 条全部一致；事实表多出的 6 条被明确列在边界外，不混进报告。
    /// </summary>
    [Fact]
    public void FactTableCrossCheck_MatchesAndListsExcludedOgcds()
    {
        Assert.Empty(OpportunityAnalyzer.CrossCheckFacts());
        Assert.Equal(
            new[] { "bloodletter", "foot-graze", "head-graze", "leg-graze", "peloton", "repelling-shot" },
            OpportunityAnalyzer.FactTableOnlyOgcdKeys());
    }
}
