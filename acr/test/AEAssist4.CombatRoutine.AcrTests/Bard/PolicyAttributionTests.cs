using System.Globalization;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// C（尺子归因）的只读账：喂一份 <see cref="DiagnosticDamageEvent"/> 序列，断言它吐出的
/// 逐动作 / 逐客观时间片拆账与两账相减的结果。这里只验观测面——不碰目标、不碰策略、不碰世界时序。
///
/// <list type="number">
/// <item>两刀互斥且穷尽：<c>Σ ByAction = Σ ByWindow = Total = Σ DamageLog.Potency</c>，
/// 这是归因账敢当读数用的唯一依据（<c>PlanRewardSplit.cs:7-10</c>）。</item>
/// <item>逐窗是客观固定时间片（按事件 <c>AtMs</c> 切），不是爆发窗、不是策略可见量。</item>
/// <item>配对相减仍守恒：每个维度 <c>Σ Δ = 候选 Total − 基线 Total = 整场 Δ</c>；
/// 单侧独有的桶按那一格真实的 0 威力对齐（不是补一个假读数）。</item>
/// <item>不可评整账不补 0：任一侧 <c>Unreadable</c> 返回空列表。</item>
/// <item>自比精确 0、两次读同一份账逐位相同（确定性 = 等价基线的前提）。</item>
/// </list>
/// </summary>
public class PolicyAttributionTests
{
    private const long WindowMs = 30_000;

    private static string Name(long id, bool isDot) =>
        (isDot ? "dot" : "a") + id.ToString(CultureInfo.InvariantCulture);

    // 五个事件跨三个客观时间片、四种动作键；威力都取整数，浮点累加可逐位比较。
    private static DiagnosticDamageEvent[] Log() =>
    [
        new(2_000, 100, 7, 220f),
        new(5_000, 200, 7, 100f),
        new(31_000, 100, 7, 220f),
        new(35_000, 1200, 7, 20f, null, true),
        new(61_000, 1201, 7, 25f, null, true),
    ];

    [Fact]
    public void BothCutsAreMutuallyExclusiveAndExhaustiveOverTheSameEvents()
    {
        var log = Log();
        // 与 ScenarioRunner.SumPotency 同一遍历顺序累加，逐位等于 PolicyPotency。
        var rawSum = 0d;
        foreach (var damage in log)
            rawSum += damage.Potency;

        var attribution = PolicyAttribution.From(log, Name, WindowMs);

        Assert.True(attribution.IsReadable);
        Assert.Equal(WindowMs, attribution.WindowMs);
        Assert.Equal(rawSum, attribution.Total);
        Assert.Equal(585d, attribution.Total);
        Assert.Equal(rawSum, attribution.ByAction.Sum(slice => slice.Potency));
        Assert.Equal(rawSum, attribution.ByWindow.Sum(slice => slice.Potency));
    }

    [Fact]
    public void WindowsAreObjectiveFixedSlicesOrderedByTheirStart()
    {
        var attribution = PolicyAttribution.From(Log(), Name, WindowMs);

        // 零填充标签的字符串序即时间序；同一时刻的事件只落进一片，不重不漏。
        Assert.Equal(3, attribution.ByWindow.Count);
        Assert.Equal("[000000000,000030000)", attribution.ByWindow[0].Key);
        Assert.Equal(320d, attribution.ByWindow[0].Potency);
        Assert.Equal("[000030000,000060000)", attribution.ByWindow[1].Key);
        Assert.Equal(240d, attribution.ByWindow[1].Potency);
        Assert.Equal("[000060000,000090000)", attribution.ByWindow[2].Key);
        Assert.Equal(25d, attribution.ByWindow[2].Potency);
    }

    [Fact]
    public void CompareKeepsTheIdentityAndAlignsMissingBucketsAtRealZero()
    {
        DiagnosticDamageEvent[] baseline =
        [
            new(2_000, 100, 7, 220f),
            new(5_000, 200, 7, 100f),
            new(31_000, 1200, 7, 20f, null, true),
        ];
        DiagnosticDamageEvent[] candidate =
        [
            new(2_000, 100, 7, 260f),                 // 同动作，威力 +40
            new(31_000, 1200, 7, 20f, null, true),   // 同动作，威力不变
            new(31_000, 300, 7, 50f),                 // 基线没有的动作
        ];                                            // 基线独有的 a200 在候选里消失

        var b = PolicyAttribution.From(baseline, Name, WindowMs);
        var c = PolicyAttribution.From(candidate, Name, WindowMs);
        var rows = PolicyAttribution.Compare(b, c);
        var wholeDelta = c.Total - b.Total;
        Assert.Equal(-10d, wholeDelta);

        // 两个维度各自互斥穷尽，所以 Σ Δ 都等于整场 Δ（而不是只有其中一个对得上）。
        Assert.Equal(wholeDelta, rows.Where(row => row.Dimension == "action").Sum(row => row.Delta));
        Assert.Equal(wholeDelta, rows.Where(row => row.Dimension == "window").Sum(row => row.Delta));

        // 单侧独有的桶：另一侧是「这一格本来没有事件」的真实 0，不是 NaN、不是补出来的假读数。
        var removed = Assert.Single(rows, row => row.Dimension == "action" && row.Key == "a200");
        Assert.Equal(100d, removed.BaselinePotency);
        Assert.Equal(0d, removed.CandidatePotency);
        Assert.Equal(-100d, removed.Delta);
        var added = Assert.Single(rows, row => row.Dimension == "action" && row.Key == "a300");
        Assert.Equal(0d, added.BaselinePotency);
        Assert.Equal(50d, added.CandidatePotency);
        Assert.Equal(50d, added.Delta);
    }

    [Fact]
    public void AnUnreadableSideYieldsNoRowsInsteadOfZeroFilledOnes()
    {
        var readable = PolicyAttribution.From(Log(), Name, WindowMs);

        Assert.False(PolicyAttribution.Unreadable.IsReadable);
        Assert.True(double.IsNaN(PolicyAttribution.Unreadable.Total));
        Assert.Empty(PolicyAttribution.Compare(PolicyAttribution.Unreadable, readable));
        Assert.Empty(PolicyAttribution.Compare(readable, PolicyAttribution.Unreadable));
        Assert.Empty(PolicyAttribution.Compare(PolicyAttribution.Unreadable, PolicyAttribution.Unreadable));
    }

    [Fact]
    public void ReadingTheSameLogTwiceIsBitIdenticalAndSelfComparisonIsExactZero()
    {
        var first = PolicyAttribution.From(Log(), Name, WindowMs);
        var second = PolicyAttribution.From(Log(), Name, WindowMs);

        Assert.Equal(first.Total, second.Total);
        Assert.Equal(first.ByAction.ToArray(), second.ByAction.ToArray());
        Assert.Equal(first.ByWindow.ToArray(), second.ByWindow.ToArray());

        var rows = PolicyAttribution.Compare(first, second);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(0d, row.Delta));
        Assert.Equal(0d, rows.Where(row => row.Dimension == "action").Sum(row => row.Delta));
        Assert.Equal(0d, rows.Where(row => row.Dimension == "window").Sum(row => row.Delta));
    }

}
