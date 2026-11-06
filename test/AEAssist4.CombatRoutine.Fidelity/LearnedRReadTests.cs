using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 学习策略 P0 ①：R 读数纯计算的闭式门禁（计划 §1 "R 读数"行、§6 P0 退出条件）。
/// 钉：IJ 覆盖浪费 = 两条 DoT 剩余各自封顶 45 s 的重写丢失之和；放血距溢出 = 距下一层 + 未满层数 × 单层复唱；
/// 距窗口 = 窗内 0 / 下一窗起点差 / 之后无窗哨兵；窗内威力占比与快照团辅比例；区间交并与 at-cap 时长；分位数。
/// </summary>
public sealed class LearnedRReadTests
{
    // ── IJ 覆盖浪费 ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(-5L, 0L)]          // 不在场：不计浪费
    [InlineData(20_000L, 20_000L)] // 剩余被重写到 45 s，丢掉的就是全部剩余
    [InlineData(45_000L, 45_000L)]
    [InlineData(50_000L, 45_000L)] // 超过满时长按满时长封顶
    public void OverwrittenIsRemainderCappedAtFullDuration(long remainingMs, long expected)
    {
        Assert.Equal(expected, RReadMath.OverwrittenMs(remainingMs));
    }

    [Fact]
    public void IjWasteIsSumOfTheTwoCappedRemainders()
    {
        // 烈毒 20 s、狂风 50 s：浪费 = 20 000 + 45 000 = 65 000 ms。
        var waste = RReadMath.OverwrittenMs(20_000L) + RReadMath.OverwrittenMs(50_000L);
        Assert.Equal(65_000L, waste);
    }

    [Fact]
    public void DotDurationIsFifteenTicksOfThreeSeconds()
    {
        Assert.Equal(45_000L, RReadMath.DotDurationMs);
    }

    // ── 放血距溢出 ─────────────────────────────────────────────────────────

    [Fact]
    public void FullChargesNeverOverflowLater()
    {
        Assert.Equal(0L, RReadMath.MsUntilOverflow(charges: 3, maxCharges: 3, nextChargeMs: 4_000, perChargeMs: 15_000));
    }

    [Fact]
    public void OverflowIsNextChargePlusMissingMinusOneRecasts()
    {
        // 1 层、上限 3：距下一层 4 000，再缺 1 层要多等一个单层复唱 15 000 → 19 000。
        Assert.Equal(19_000L, RReadMath.MsUntilOverflow(charges: 1, maxCharges: 3, nextChargeMs: 4_000, perChargeMs: 15_000));
    }

    [Fact]
    public void OverflowWithOneMissingChargeIsOnlyTheNextCharge()
    {
        // 2 层、上限 3：只缺 1 层，溢出时刻就是下一层的时刻。
        Assert.Equal(4_000L, RReadMath.MsUntilOverflow(charges: 2, maxCharges: 3, nextChargeMs: 4_000, perChargeMs: 15_000));
    }

    [Fact]
    public void NegativeInputsAreClampedToZeroBeforeOverflowSum()
    {
        Assert.Equal(0L, RReadMath.MsUntilOverflow(charges: 2, maxCharges: 3, nextChargeMs: -10, perChargeMs: 15_000));
    }

    // ── 距窗口 ────────────────────────────────────────────────────────────

    private static readonly (long StartMs, long EndMs)[] TwoWindows =
    [
        (10_000L, 20_000L),
        (30_000L, 40_000L),
    ];

    [Fact]
    public void InsideAWindowTheDistanceIsZero()
    {
        Assert.Equal(0L, RReadMath.MsUntilWindowStart(15_000L, TwoWindows));
    }

    [Fact]
    public void BeforeTheFirstWindowTheDistanceIsToItsStart()
    {
        Assert.Equal(5_000L, RReadMath.MsUntilWindowStart(5_000L, TwoWindows));
    }

    [Fact]
    public void BetweenWindowsTheDistanceIsToTheNextStart()
    {
        Assert.Equal(5_000L, RReadMath.MsUntilWindowStart(25_000L, TwoWindows));
    }

    [Fact]
    public void AfterTheLastWindowThereIsNoNextWindow()
    {
        Assert.Equal(long.MaxValue, RReadMath.MsUntilWindowStart(45_000L, TwoWindows));
    }

    // ── 窗内威力占比 ───────────────────────────────────────────────────────

    [Fact]
    public void WindowPotencyShareIsInsideOverTotal()
    {
        // 窗 [0,100)：内 30，外 70 → 30 / 100。
        var events = new List<(long AtMs, double Potency)> { (50L, 30d), (150L, 70d) };
        var share = RReadMath.PotencyInWindowShare([(0L, 100L)], events);
        Assert.True(share.HasValue);
        Assert.Equal(0.3d, share!.Value, 9);
    }

    [Fact]
    public void WindowPotencyShareIsNullWhenNoPotency()
    {
        Assert.Null(RReadMath.PotencyInWindowShare([(0L, 100L)], []));
    }

    [Fact]
    public void WindowIsHalfOpenAtTheEnd()
    {
        // 恰好在窗终点的威力不算窗内（半开区间）。
        var events = new List<(long AtMs, double Potency)> { (100L, 40d) };
        Assert.Equal(0d, RReadMath.PotencyWithin(0L, 100L, events), 9);
    }

    [Fact]
    public void PotencyWithinSumsOnlyEventsInsideTheWindow()
    {
        var events = new List<(long AtMs, double Potency)> { (0L, 10d), (50L, 20d), (100L, 40d) };
        Assert.Equal(30d, RReadMath.PotencyWithin(0L, 100L, events), 9);
    }

    // ── 快照命中团辅 ───────────────────────────────────────────────────────

    [Fact]
    public void SupportHitShareIsHitsOverApplies()
    {
        var share = RReadMath.SupportHitShare([true, false, true, true]);
        Assert.True(share.HasValue);
        Assert.Equal(0.75d, share!.Value, 9);
    }

    [Fact]
    public void SupportHitShareIsNullWithoutApplies()
    {
        Assert.Null(RReadMath.SupportHitShare([]));
    }

    // ── 区间与状态事件 ─────────────────────────────────────────────────────

    [Fact]
    public void ActiveIntervalsPairAppliedWithRemovedAndCloseAtEnd()
    {
        var events = new List<(long AtMs, DiagnosticStatusChange Change)>
        {
            (100L, DiagnosticStatusChange.Applied),
            (200L, DiagnosticStatusChange.Refreshed), // 刷新不切断区间
            (300L, DiagnosticStatusChange.Removed),
            (400L, DiagnosticStatusChange.Applied),
        };
        var intervals = RReadMath.ActiveIntervals(events, 500L);
        Assert.Equal(new (long StartMs, long EndMs)[] { (100L, 300L), (400L, 500L) }, intervals);
    }

    [Fact]
    public void SecondAppliedWhileOpenDoesNotOpenANewInterval()
    {
        var events = new List<(long AtMs, DiagnosticStatusChange Change)>
        {
            (100L, DiagnosticStatusChange.Applied),
            (150L, DiagnosticStatusChange.Applied),
            (300L, DiagnosticStatusChange.Removed),
        };
        Assert.Equal(new (long StartMs, long EndMs)[] { (100L, 300L) }, RReadMath.ActiveIntervals(events, 500L));
    }

    [Fact]
    public void IntersectKeepsOnlyOverlappingHalfOpenParts()
    {
        var left = new List<(long StartMs, long EndMs)> { (0L, 10L), (20L, 30L) };
        var right = new List<(long StartMs, long EndMs)> { (5L, 25L) };
        Assert.Equal(new (long StartMs, long EndMs)[] { (5L, 10L), (20L, 25L) }, RReadMath.Intersect(left, right));
    }

    [Fact]
    public void BurstWindowIsTheTripleOverlapOfTheThreeBuffs()
    {
        // 猛者 [0,20k)、战斗之声 [5k,25k)、光明神 [10k,30k)：三者交叠 = [10k,20k)。
        var player = TrainingWorld.PartyMemberObjectId;
        var timeline = new List<DiagnosticStatusEvent>
        {
            new(0L, 125u, player, DiagnosticStatusChange.Applied, 20_000L),
            new(20_000L, 125u, player, DiagnosticStatusChange.Removed, null),
            new(5_000L, 141u, player, DiagnosticStatusChange.Applied, 20_000L),
            new(25_000L, 141u, player, DiagnosticStatusChange.Removed, null),
            new(10_000L, 2964u, player, DiagnosticStatusChange.Applied, 20_000L),
            new(30_000L, 2964u, player, DiagnosticStatusChange.Removed, null),
        };
        var windows = RReadParseRunner.BurstWindows(timeline, 40_000L);
        Assert.Equal(new (long StartMs, long EndMs)[] { (10_000L, 20_000L) }, windows);
    }

    [Fact]
    public void BurstWindowIgnoresOtherTargets()
    {
        // 同样的 buff 落在另一个目标上不算数。
        var timeline = new List<DiagnosticStatusEvent>
        {
            new(0L, 125u, 99UL, DiagnosticStatusChange.Applied, 20_000L),
            new(0L, 141u, 99UL, DiagnosticStatusChange.Applied, 20_000L),
            new(0L, 2964u, 99UL, DiagnosticStatusChange.Applied, 20_000L),
        };
        Assert.Empty(RReadParseRunner.BurstWindows(timeline, 40_000L));
    }

    // ── 放血 at-cap（溢出损失的闭式核心）────────────────────────────────────

    private static RReadRowSample Row(long worldMs, int charges, uint actionId = 3560u) => new()
    {
        RowT = worldMs,
        WorldMs = worldMs,
        ActionId = actionId,
        IsGcd = true,
        Charges = charges,
        MaxCharges = 3,
        NextChargeMs = 0,
        PerChargeMs = 15_000,
    };

    [Fact]
    public void AtCapCountsFullSegmentsUntilTheNextSample()
    {
        var samples = new List<RReadRowSample>
        {
            Row(0L, 3),      // 满层 → [0, 1000) 计入
            Row(1_000L, 2),  // 未满 → 不计
            Row(2_000L, 3),  // 满层 → [2000, 3000) 计入
            Row(3_000L, 3, actionId: 110u), // 消耗放血的行本身不计
        };
        Assert.Equal(2_000L, RReadMath.AtCapMs(samples, 0L, 4_000L));
    }

    [Fact]
    public void AtCapClipsToTheRequestedRange()
    {
        var samples = new List<RReadRowSample>
        {
            Row(0L, 3),
            Row(1_000L, 2),
            Row(2_000L, 3),
            Row(3_000L, 3, actionId: 110u),
        };
        // [500, 2500)：第一段 [500,1000) = 500，第二段 [2000,2500) = 500。
        Assert.Equal(1_000L, RReadMath.AtCapMs(samples, 500L, 2_500L));
    }

    [Fact]
    public void AtCapIsZeroForAnEmptyOrInvertedRange()
    {
        var samples = new List<RReadRowSample> { Row(0L, 3), Row(1_000L, 3) };
        Assert.Equal(0L, RReadMath.AtCapMs(samples, 500L, 500L));
        Assert.Equal(0L, RReadMath.AtCapMs(samples, 900L, 100L));
    }

    [Theory]
    [InlineData(110u, true)]
    [InlineData(117u, true)]
    [InlineData(36975u, true)]
    [InlineData(3560u, false)]
    public void OnlyTheThreeBloodletterSpendersConsumeCharges(uint actionId, bool expected)
    {
        Assert.Equal(expected, RReadMath.IsChargeSpender(actionId));
    }

    // ── 集合汇总（中位数 / 分位数 / 缺失标记）────────────────────────────────

    [Fact]
    public void QuantileIsLinearInterpolation()
    {
        var sorted = new List<double> { 1d, 2d, 3d, 4d };
        Assert.Equal(2.5d, RReadStats.Quantile(sorted, 0.5d), 9);
        Assert.Equal(1.75d, RReadStats.Quantile(sorted, 0.25d), 9);
        Assert.Equal(1d, RReadStats.Quantile(sorted, 0d), 9);
        Assert.Equal(4d, RReadStats.Quantile(sorted, 1d), 9);
    }

    [Fact]
    public void QuantileOfSingletonIsThatValue()
    {
        Assert.Equal(7d, RReadStats.Quantile(new List<double> { 7d }, 0.9d), 9);
    }

    [Fact]
    public void SummaryCountsMissingAndNonFiniteSeparately()
    {
        // 4、null、1、3、NaN：有限样本 {1,3,4}，缺失 2（null 与 NaN 都不参与分位）。
        var summary = RReadStats.Summarize("m", "ms", [4d, null, 1d, 3d, double.NaN]);
        Assert.Equal(3, summary.N);
        Assert.Equal(2, summary.Missing);
        Assert.Equal(1d, summary.Min!.Value, 9);
        Assert.Equal(3d, summary.Median!.Value, 9);
        Assert.Equal(4d, summary.Max!.Value, 9);
        Assert.Equal(2d, summary.P25!.Value, 9);
        Assert.Equal(3.5d, summary.P75!.Value, 9);
    }

    [Fact]
    public void SummaryOfAllMissingHasNoQuantiles()
    {
        var summary = RReadStats.Summarize("m", "ms", [null, null]);
        Assert.Equal(0, summary.N);
        Assert.Equal(2, summary.Missing);
        Assert.Null(summary.Median);
    }
}
