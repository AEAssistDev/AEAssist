using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P 线的意图判据：**意图**一致率（不是威力比）。
// 主读数 = 每个解析窗区间里的意图序列 LCS：窗内中间多一发/少一发只会让那之后的**那一对**错位，
// 不会把整条序列的公共子序列打掉；prefix ordinal（第 k 发对第 k 发）降级为诊断，时刻配对是次读数。
// 这组测试钉住：LCS 在窗内插入下不塌而 prefix ordinal 下降、我们侧起点差 >= 1250 ms 的窗整体排除
// 且逐窗 JSON 带 offsetMs、少数一侧如实报、生产行装配按 RunId 去重、解析臂用记录时钟、
// 七条定价守卫，以及分类表与内联的 plan §1 表一致。
public class IntentMatchTests
{
    [Fact]
    public void TheSameGcdsOnBothSidesAgreeCompletely()
    {
        // 一条猛者强击（窗起点）+ 四条 GCD，四条都在 [1 000, 21 000) 这个窗里；两侧时刻逐发相同。
        var parse = Arm(
            Row(1_000, 101, isGcd: false),   // 猛者强击：只当窗起点，不是 GCD
            Row(2_000, 7407, isGcd: true),   // 狂风蚀箭 -> Maintain
            Row(4_500, 16495, isGcd: true),  // 爆发射击 -> Filler
            Row(7_000, 16496, isGcd: true),  // 绝峰箭 -> Burst
            Row(9_500, 7406, isGcd: true));  // 烈毒咬箭 -> Maintain
        var ours = Arm(
            Row(1_000, 101, isGcd: false),
            Row(2_000, 7407, isGcd: true),
            Row(4_500, 16495, isGcd: true),
            Row(7_000, 16496, isGcd: true),
            Row(9_500, 7406, isGcd: true));

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        // 主读数：一个窗、两侧各 4 发、意图序列完全相同 -> LCS = 4，两个口径都是 1。
        Assert.Equal(1, pair.Alignment.Totals.Windows);
        Assert.Equal(1, pair.Alignment.Totals.HeadlineWindows);
        Assert.Equal(0, pair.Alignment.Totals.OffsetOnlyWindows);
        Assert.Equal(0, pair.Alignment.Totals.NoOurWindowWindows);
        Assert.Equal(4, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(4, pair.Alignment.Totals.OurInParseInterval);
        Assert.Equal(4, pair.Alignment.Totals.Lcs);
        Assert.Equal(4, pair.Alignment.Totals.BoundedDenominator);
        Assert.Equal(1d, pair.Alignment.Totals.Agreement);
        Assert.Equal(1d, pair.Alignment.Totals.BoundedAgreement);
        Assert.Equal(1d, pair.AlignAgreement);
        Assert.Equal(4, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(4, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(1d, pair.Alignment.Totals.PrefixAgreement);
        Assert.Equal(0, pair.Alignment.Totals.ParseShortWindows);
        Assert.Equal(0, pair.Alignment.Totals.OurShortWindows);

        // 意图分布：解析侧（解析窗区间）、我们侧（**同一个**解析窗区间）、我们自己的窗三个分母都齐。
        Assert.Equal(4, pair.Alignment.Totals.ParseMix.Total);
        Assert.Equal(4, pair.Alignment.Totals.OurInParseMix.Total);
        Assert.Equal(4, pair.Alignment.Totals.OurInOwnWindow);
        Assert.Equal(4, pair.Alignment.Totals.OurMix.Total);
        Assert.Equal(2, pair.Alignment.Totals.ParseMix.Maintain);
        Assert.Equal(2, pair.Alignment.Totals.OurInParseMix.Maintain);

        // 每个 ordinal 都只有一个窗凑够；lag 诊断看得到固定位移（lag 0 全中）。
        Assert.Equal(4, pair.Alignment.PrefixOrdinals.Count);
        Assert.All(pair.Alignment.PrefixOrdinals, static ordinal =>
        {
            Assert.Equal(1, ordinal.Windows);
            Assert.Equal(1d, ordinal.Agreement);
        });
        var zeroLag = pair.Alignment.Lags.Single(lag => lag.Lag == 0);
        Assert.Equal(4, zeroLag.Pairs);
        Assert.Equal(4, zeroLag.Matched);
        Assert.Equal(1, pair.Alignment.BestLagHistogram[2]);

        // 次读数（时刻配对）在逐发相同时当然也全中；窗内成对率 1。
        Assert.Equal(4, pair.Pairing.InWindow.Pairs);
        Assert.Equal(4, pair.Pairing.InWindow.Matched);
        Assert.Equal(0, pair.Pairing.OutOfWindow.Pairs);
        Assert.Equal(1d, pair.Pairing.InWindow.PairedRate);
        Assert.Equal(4, pair.Pairing.Paired);

        Assert.Equal(4, pair.ParseGcds);
        Assert.Equal(4, pair.OurGcds);
        Assert.Equal(1d, pair.Coverage);
        // 逐发相同 -> 矩阵只有对角线，且矩阵只数 prefix ordinal 对齐的发。
        Assert.Equal(1, pair.Confusion.Cell(BardIntent.Filler, BardIntent.Filler));
        Assert.Equal(2, pair.Confusion.Cell(BardIntent.Maintain, BardIntent.Maintain));
        Assert.Equal(1, pair.Confusion.Cell(BardIntent.Burst, BardIntent.Burst));
        Assert.Equal(0, pair.Confusion.Cell(BardIntent.Filler, BardIntent.Maintain));
        Assert.Equal(4, pair.Confusion.Total);
    }

    [Fact]
    public void LcsPrimarySurvivesCumulativeDriftInsideAWindow()
    {
        // 窗内两侧都 4 发，但每一发都晚 600 ms：时刻配对一对都配不上（容差 500 ms），
        // LCS 仍然是 4（少一发/晚一点不会把意图序列打掉）。**加宽容差救不了窗内**——再宽就会把相邻 GCD 配上。
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(100, 16495, isGcd: true),
            Row(2_600, 7407, isGcd: true),
            Row(5_100, 16495, isGcd: true),
            Row(7_600, 16496, isGcd: true));
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(700, 16495, isGcd: true),
            Row(3_200, 7407, isGcd: true),
            Row(5_700, 16495, isGcd: true),
            Row(8_200, 16496, isGcd: true));

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        Assert.Equal(0, pair.Pairing.Paired);
        Assert.Equal(4, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(4, pair.Alignment.Totals.Lcs);
        Assert.Equal(1d, pair.AlignAgreement);
        Assert.Equal(4, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(4, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(1d, pair.Alignment.Totals.PrefixAgreement);
        // 成对率也要看得见：LCS 100 %，时刻配对 0 %。
        var windowOne = pair.Pairing.ByWindowOrdinal[0];
        Assert.Equal("w1", windowOne.Label);
        Assert.Equal(4, windowOne.InWindowParseGcds);
        Assert.Equal(4, windowOne.Aligned);
        Assert.Equal(1d, windowOne.AlignedRate);
        Assert.Equal(0, windowOne.TimePaired);
        Assert.Equal(0d, windowOne.TimePairedRate);
        var firstDecile = pair.Pairing.ByTimeDecile[0];
        Assert.Equal("0-10%", firstDecile.Label);
        Assert.Equal(4, firstDecile.ParseGcds);
        Assert.Equal(4, firstDecile.InWindowParseGcds);
        Assert.Equal(1d, firstDecile.AlignedRate);
        Assert.Equal(0d, firstDecile.TimePairedRate);
    }

    [Fact]
    public void WindowsWhereOneSideHasFewerGcdsAreReportedAndOnlyTheCommonPrefixIsAligned()
    {
        // 解析窗内 4 发、我们只打出前 2 发：LCS 只有 2（分母仍是解析的 4），
        // "少打"单独报（不是"意图不一致"）。
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(100, 16495, isGcd: true),
            Row(2_600, 16495, isGcd: true),
            Row(5_100, 16495, isGcd: true),
            Row(7_600, 16496, isGcd: true));
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(100, 16495, isGcd: true),
            Row(2_600, 16495, isGcd: true));

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        Assert.Equal(2, pair.Alignment.Totals.Lcs);
        Assert.Equal(4, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(2, pair.Alignment.Totals.OurInParseInterval);
        Assert.Equal(0.5d, pair.Alignment.Totals.Agreement, 10);
        Assert.Equal(2, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(2, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(0, pair.Alignment.Totals.ParseShortWindows);
        Assert.Equal(1, pair.Alignment.Totals.OurShortWindows);
        Assert.Equal(2, pair.Alignment.PrefixOrdinals.Count);
        Assert.Equal(1, pair.Alignment.PrefixOrdinals[0].Windows);
        Assert.Equal(1, pair.Alignment.PrefixOrdinals[1].Windows);
        var window = Assert.Single(pair.Windows);
        Assert.Equal(4, window.ParseGcds);
        Assert.Equal(2, window.OurGcdsInParseInterval);
        Assert.Equal(2, window.OurGcdsInOwnWindow);
        Assert.True(window.Lcs < window.ParseGcds);
        Assert.True(window.OurShort);
        Assert.False(window.ParseShort);
        // 少打的部分只在分母上暴露：2 ÷ 4。
        Assert.Equal(0.5d, pair.Coverage, 10);
    }

    [Fact]
    public void UnequalCountsWithNonCoincidentTimestampsPairByTimeNotByIndex()
    {
        // 两侧数量不等（5 vs 4）且时刻全部不重合：索引配对会得到 4 对且其中 1 对"一致"；
        // 时刻配对得到 3 对、0 对一致，另外 2 + 1 发进未配对数。这是**次读数**。
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(1_000, 7407, isGcd: true),   // Maintain
            Row(3_500, 16495, isGcd: true),  // Filler
            Row(6_100, 7406, isGcd: true),   // Maintain
            Row(8_700, 16495, isGcd: true),  // Filler
            Row(11_200, 16495, isGcd: true)); // Filler
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(1_450, 16495, isGcd: true),  // Filler，离 1 000 只差 450 ms
            Row(3_900, 7407, isGcd: true),   // Maintain，离 3 500 只差 400 ms
            Row(6_400, 16495, isGcd: true),  // Filler，离 6 100 只差 300 ms
            Row(9_900, 16495, isGcd: true)); // 离 8 700 有 1 200 ms：不配

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        Assert.Equal(3, pair.Pairing.Paired);
        Assert.Equal(0, pair.Pairing.All.Matched);
        Assert.Equal(0d, pair.Pairing.Agreement);
        Assert.Equal(2, pair.Pairing.UnpairedParse);
        Assert.Equal(1, pair.Pairing.UnpairedOurs);
        Assert.Equal(4, pair.Confusion.Total);
        // 少配的那几发只进覆盖率：我们的 GCD 数 4 ÷ 解析的 5。
        Assert.Equal(0.8d, pair.Coverage, 10);
        // 同一批数据上 LCS 是 4（F-M-F-F 是公共子序列），prefix ordinal 只有 1/4：
        // 主读数与诊断必须**分开**读，不能互相替代。
        Assert.Equal(4, pair.Alignment.Totals.Lcs);
        Assert.Equal(0.8d, pair.AlignAgreement, 10);
        Assert.Equal(4, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(1, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(0.25d, pair.Alignment.Totals.PrefixAgreement, 10);

        // 容差边界：正好 500 ms 配得上，501 ms 配不上（容差是显式的，不是"差不多"）。
        var inclusive = IntentMatch.Compare(
            Arm(Row(0, 101, isGcd: false), Row(1_000, 16495, isGcd: true)),
            Arm(Row(1_500, 16495, isGcd: true)),
            IntentMatch.PairingToleranceMs);
        Assert.Equal(1, inclusive.Pairing.Paired);
        var exclusive = IntentMatch.Compare(
            Arm(Row(0, 101, isGcd: false), Row(1_000, 16495, isGcd: true)),
            Arm(Row(1_501, 16495, isGcd: true)),
            IntentMatch.PairingToleranceMs);
        Assert.Equal(0, exclusive.Pairing.Paired);
        Assert.Equal(1, exclusive.Pairing.UnpairedParse);
        Assert.Equal(1, exclusive.Pairing.UnpairedOurs);
    }

    [Fact]
    public void GreedyNearestAndFirstFitDisagreeOnTheDiscriminatingCase()
    {
        // 判别用例：解析 0 / 100 / 200，我们 90 / 210。
        // 贪心全局最近先配 100↔90（10 ms）再配 200↔210（10 ms），0 那发落单 -> 0 对一致；
        // first-fit 会配 0↔90、100↔210 -> 1 对一致。两种算法在这里**必须**给出不同答案。
        IntentGcd[] parse =
        [
            new(0, 16496, BardIntent.Burst, true),      // 绝峰箭
            new(100, 7407, BardIntent.Maintain, true),  // 狂风蚀箭
            new(200, 16495, BardIntent.Filler, true),   // 爆发射击
        ];
        IntentGcd[] ours =
        [
            new(90, 16495, BardIntent.Filler, true),
            new(210, 7407, BardIntent.Maintain, true),
        ];

        var result = IntentPairing.Pair(parse, ours, 500);

        Assert.Equal(2, result.Pairs.Count);
        Assert.Equal(100, result.Pairs[0].Parse.AtMs);
        Assert.Equal(90, result.Pairs[0].Ours.AtMs);
        Assert.Equal(200, result.Pairs[1].Parse.AtMs);
        Assert.Equal(210, result.Pairs[1].Ours.AtMs);
        // 贪心的结果是 0 对一致；first-fit 若是实现，这里会是 1。
        Assert.Equal(0, result.Pairs.Count(static pair => pair.Parse.Intent == pair.Ours.Intent));
        Assert.Equal(1, result.UnpairedParse);
        Assert.Equal(0, result.UnpairedOurs);
    }

    [Fact]
    public void ABucketIsTheParseWindowAndBothWindowCountsAreReported()
    {
        // 解析侧窗从 0 起，我们侧窗从 20 秒起：同一时刻在两侧落在不同桶里。
        var parse = Arm(
            Row(0, 101, isGcd: false),        // 解析窗 [0, 20 000)
            Row(1_000, 16495, isGcd: true),   // Filler，窗内
            Row(10_000, 7407, isGcd: true),   // Maintain，窗内
            Row(30_000, 16495, isGcd: true)); // Filler，窗外
        var ours = Arm(
            Row(20_000, 101, isGcd: false),   // 我们窗 [20 000, 40 000)
            Row(1_000, 7407, isGcd: true),    // Maintain，窗外
            Row(30_000, 16495, isGcd: true),  // Filler，窗内
            Row(45_000, 16496, isGcd: true)); // Burst，窗外

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        // 次读数（时刻配对）：窗内只配对 1 000 那一发（Filler vs Maintain，不一致）；窗外只配对
        // 30 000 那一发（Filler vs Filler，一致）；45 000 没有对象。
        Assert.Equal(1, pair.Pairing.InWindow.Pairs);
        Assert.Equal(0, pair.Pairing.InWindow.Matched);
        Assert.Equal(0d, pair.Pairing.InWindow.Agreement);
        Assert.Equal(2, pair.Pairing.InWindow.ParseGcds);
        Assert.Equal(0.5d, pair.Pairing.InWindow.PairedRate, 10);
        Assert.Equal(1, pair.Pairing.OutOfWindow.Pairs);
        Assert.Equal(1, pair.Pairing.OutOfWindow.Matched);
        Assert.Equal(1d, pair.Pairing.OutOfWindow.Agreement);
        Assert.Equal(1d, pair.Pairing.OutOfWindow.PairedRate);
        Assert.Equal(2, pair.Pairing.Paired);
        Assert.Equal(0.5d, pair.Pairing.Agreement, 10);
        // 主读数：我们侧起点差 20 000 ms >= 半发 GCD，这个窗整体不进 LCS 合计，但逐窗记下来。
        Assert.Equal(1, pair.Alignment.Totals.Windows);
        Assert.Equal(0, pair.Alignment.Totals.HeadlineWindows);
        Assert.Equal(1, pair.Alignment.Totals.OffsetOnlyWindows);
        Assert.Equal(0, pair.Alignment.Totals.NoOurWindowWindows);
        Assert.Equal(0, pair.Alignment.Totals.Lcs);
        Assert.Equal(0, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(0, pair.Alignment.Totals.OurInParseInterval);
        // 诊断覆盖全部解析窗：窗内解析 2 发、我们窗内（按解析窗的区间）1 发 -> 对齐 1 发、0 中。
        Assert.Equal(1, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(0, pair.Alignment.Totals.PrefixMatched);
        var onlyWindow = Assert.Single(pair.Windows);
        Assert.Equal(0, onlyWindow.ParseStartMs);
        Assert.Equal(20_000, onlyWindow.OurStartMs);
        Assert.Equal(20_000, onlyWindow.OffsetMs);
        Assert.True(onlyWindow.Offset);
        Assert.False(onlyWindow.Headline);
        Assert.Equal(2, onlyWindow.ParseGcds);
        Assert.Equal(1, onlyWindow.OurGcdsInParseInterval);
        Assert.Equal(1, onlyWindow.OurGcdsInOwnWindow);
        Assert.Equal(1d, pair.Coverage, 10);
        Assert.Equal(1, pair.Pairing.UnpairedParse);
        Assert.Equal(1, pair.Pairing.UnpairedOurs);
        // 两对都跨了桶（一侧窗内、一侧窗外）：桶归属按解析侧，这个数只是提醒。
        Assert.Equal(2, pair.Pairing.WindowMismatches);
        // 两侧各只有一个窗：如实各报各的，不强行配对。
        Assert.Equal(1, pair.ParseWindows);
        Assert.Equal(1, pair.OurWindows);
    }

    [Fact]
    public void ThreeParseWindowsAgainstTwoOurWindowsAreReportedAsIs()
    {
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(40_000, 101, isGcd: false),
            Row(80_000, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),
            Row(41_000, 16495, isGcd: true),
            Row(81_000, 16495, isGcd: true));
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(40_000, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),
            Row(41_000, 16495, isGcd: true),
            Row(81_000, 16495, isGcd: true));

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        // 3 个窗对 2 个窗：如实各报各的，不按序号强行配对。
        Assert.Equal(3, pair.ParseWindows);
        Assert.Equal(2, pair.OurWindows);
        // 主读数只收前两个窗：第三个解析窗最近的我们起点是 40 000，起点差 -40 000 ms。
        Assert.Equal(3, pair.Alignment.Totals.Windows);
        Assert.Equal(2, pair.Alignment.Totals.HeadlineWindows);
        Assert.Equal(1, pair.Alignment.Totals.OffsetOnlyWindows);
        Assert.Equal(2, pair.Alignment.Totals.Lcs);
        Assert.Equal(2, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(-40_000, pair.Windows[2].OffsetMs);
        Assert.False(pair.Windows[2].Headline);
        // 诊断仍覆盖三个窗：每窗 1 发对 1 发，全部一致。
        Assert.Equal(3, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(3, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(0, pair.Pairing.OutOfWindow.Pairs);
        // 第三发在我们侧是窗外：一条桶不一致，但不改变配对。
        Assert.Equal(1, pair.Pairing.WindowMismatches);
    }

    [Fact]
    public void TheConfusionMatrixRowAndColumnSumsMatchThePrefixOrdinalDiagnostic()
    {
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),   // Filler
            Row(3_500, 16495, isGcd: true),   // Filler
            Row(6_000, 7407, isGcd: true),    // Maintain
            Row(8_500, 16496, isGcd: true));  // Burst
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),   // Filler
            Row(3_500, 7407, isGcd: true),    // Maintain
            Row(6_000, 7406, isGcd: true),    // Maintain
            Row(8_500, 36977, isGcd: true));  // Burst

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);
        var confusion = pair.Confusion;

        Assert.Equal(1, confusion.Cell(BardIntent.Filler, BardIntent.Filler));
        Assert.Equal(1, confusion.Cell(BardIntent.Filler, BardIntent.Maintain));
        Assert.Equal(1, confusion.Cell(BardIntent.Maintain, BardIntent.Maintain));
        Assert.Equal(1, confusion.Cell(BardIntent.Burst, BardIntent.Burst));
        Assert.Equal(4, confusion.Total);
        // 矩阵按 prefix ordinal 诊断数（全部解析窗），它的总数必须等于诊断的对齐数。
        Assert.Equal(pair.Alignment.Totals.PrefixAligned, confusion.Total);

        // 行 = 解析，列 = 我们；两个方向的"对齐数"都必须等于矩阵总数。
        Assert.Equal(2, confusion.RowSum(BardIntent.Filler));
        Assert.Equal(1, confusion.RowSum(BardIntent.Maintain));
        Assert.Equal(1, confusion.RowSum(BardIntent.Burst));
        Assert.Equal(0, confusion.RowSum(BardIntent.Defend));
        Assert.Equal(1, confusion.ColumnSum(BardIntent.Filler));
        Assert.Equal(2, confusion.ColumnSum(BardIntent.Maintain));
        Assert.Equal(1, confusion.ColumnSum(BardIntent.Burst));
        Assert.Equal(0, confusion.ColumnSum(BardIntent.Defend));

        var rowTotal = 0;
        foreach (var intent in IntentConfusion.Intents)
            rowTotal += confusion.RowSum(intent);
        Assert.Equal(pair.Alignment.Totals.PrefixAligned, rowTotal);
        // 行/列和永远不超过任一侧的样本数（多出来的那一侧不对齐、不进矩阵）。
        Assert.True(confusion.RowSum(BardIntent.Filler) <= pair.ParseGcds);
        Assert.True(confusion.ColumnSum(BardIntent.Maintain) <= pair.OurGcds);
    }

    [Fact]
    public void ProductionRowAssemblyRunsOncePerDistinctDurationAndAggregatesEachRunOnce()
    {
        // 三条 parse、两个时长：A 与 C 都是 120 秒（同一条确定性运行，RunId 相同），B 是 300 秒。
        // 若对同长的 parse 各跑一次（RunId 按时长键控却真跑三次），delegate 会被调三次；
        // 若我们侧的 GCD 数按行相加而不是按 RunId 去重，OurGcds 会是 2+2+2=6。
        var parseA = Sequence(
            1, "alpha", 120_000,
            Cast(0, 101, "ogcd"),
            Cast(1_000, 16495, "gcd"),
            Cast(3_600, 7407, "gcd"),
            Cast(6_200, 16495, "gcd"));
        var parseB = Sequence(
            2, "beta", 300_000,
            Cast(0, 101, "ogcd"),
            Cast(1_000, 7407, "gcd"),
            Cast(3_600, 16495, "gcd"),
            Cast(6_200, 16495, "gcd"),
            Cast(8_800, 16495, "gcd"));
        var parseC = Sequence(
            3, "gamma", 120_000,
            Cast(0, 101, "ogcd"),
            Cast(1_000, 16495, "gcd"),
            Cast(3_600, 7407, "gcd"));

        var traces = new Dictionary<long, EpisodeTrace[]>
        {
            [120_000] =
            [
                Row(0, 101, isGcd: false),
                Row(1_050, 16495, isGcd: true),
                Row(3_650, 7407, isGcd: true),
            ],
            [300_000] =
            [
                Row(0, 101, isGcd: false),
                Row(1_050, 16495, isGcd: true),
                Row(40_000, 101, isGcd: false),
                Row(41_000, 7407, isGcd: true),
            ],
        };
        var runDurations = new List<long>();
        var rows = IntentMatch.BuildRows(
            [parseA, parseB, parseC],
            duration =>
            {
                runDurations.Add(duration);
                return traces[duration];
            });

        // 行装配是生产的：时长相同的 parse 复用**同一次**运行，RunId 是真正那次运行的编号。
        Assert.Equal([120_000L, 300_000L], runDurations);
        Assert.Equal(3, rows.Rows.Count);
        Assert.Equal(rows.Rows[0].RunId, rows.Rows[2].RunId);
        Assert.NotEqual(rows.Rows[0].RunId, rows.Rows[1].RunId);

        var report = IntentMatch.Aggregate("lindwurm", "test", IntentMatch.PairingToleranceMs, rows);

        Assert.Equal(3, report.Parses);
        Assert.Equal(2, report.Runs);
        Assert.Equal(9, report.ParseGcds);   // 3 + 4 + 2
        // 我们侧按 RunId 去重：run0 两发 + run1 两发 = 4，不是每行各加一次（6）。
        Assert.Equal(4, report.OurGcds);
        Assert.Equal(4, report.OurWindowGcds);
        // 我们侧的窗按 RunId 去重：run0 一次 + run1 两次 = 3，不是每行各加一次（4）。
        Assert.Equal(3, report.ParseWindows);
        Assert.Equal(3, report.OurWindows);
        // 主读数逐窗 LCS：A 2、B 1（首发意图不同）、C 2 -> 5；解析侧分母 3+4+2=9。
        // 解析窗只来自**记录**（B 的记录只有 0 秒那一个窗；trace 的第二个猛者不是解析窗）。
        Assert.Equal(5, report.Alignment.Totals.Lcs);
        Assert.Equal(9, report.Alignment.Totals.ParseInWindow);
        Assert.Equal(5, report.Alignment.Totals.OurInParseInterval);
        Assert.Equal(9, report.Alignment.Totals.BoundedDenominator);
        Assert.Equal(5, report.Alignment.Totals.PrefixAligned);
        Assert.Equal(4, report.Alignment.Totals.PrefixMatched);
        Assert.Equal(0, report.Alignment.Totals.ParseShortWindows);
        Assert.Equal(2, report.Alignment.Totals.OurShortWindows);
        // 我们侧"自己的窗"在 (RunId, 窗起点) 上去重：3 发（F=2、M=1）。
        Assert.Equal(3, report.Alignment.Totals.OurInOwnWindow);
        Assert.Equal(2, report.Alignment.Totals.OurMix.Filler);
        Assert.Equal(1, report.Alignment.Totals.OurMix.Maintain);
        // 我们侧落在**解析窗区间**里的分布按 parse 相加（每次比较各一份）：F=3、M=2。
        Assert.Equal(3, report.Alignment.Totals.OurInParseMix.Filler);
        Assert.Equal(2, report.Alignment.Totals.OurInParseMix.Maintain);
        // 逐 ordinal 的窗数跨 parse 合并：k=1 有 3 个窗，k=2 只有 A、C 两个窗。
        var ordinals = report.Alignment.PrefixOrdinals;
        Assert.Equal(2, ordinals.Count);
        Assert.Equal(3, ordinals[0].Windows);
        Assert.Equal(2, ordinals[0].Matched);
        Assert.Equal(2, ordinals[1].Windows);
        Assert.Equal(2, ordinals[1].Matched);
        Assert.Equal(10, report.Pairing.ByTimeDecile.Count);

        // 逐窗 JSON 也必须按新记录形状写出（不是按旧的 ordinal 形状）。
        using var document = WriteJsonDocument(report);
        var runTotals = document.RootElement.GetProperty("runTotals");
        Assert.Equal(2, runTotals.GetArrayLength());
        Assert.Equal(4, runTotals[0].GetProperty("ourGcds").GetInt32() + runTotals[1].GetProperty("ourGcds").GetInt32());
    }

    [Fact]
    public void TheParseArmUsesRecordedCastTimesAndFromRecordedCastsIsExercised()
    {
        // 记录时刻 5 000 / 9 000 在任何 trace 里都不存在：解析臂必须用 `row.T`，不是重放的提交时刻。
        var parse = Sequence(
            1, "record-clock", 60_000,
            Cast(0, 101, "ogcd"),
            Cast(5_000, 7407, "gcd"),    // Maintain
            Cast(9_000, 16495, "gcd"));  // Filler
        EpisodeTrace[] trace =
        [
            Row(1_000, 16495, isGcd: true),
            Row(5_200, 7407, isGcd: true),
            Row(9_200, 7407, isGcd: true),
        ];

        var arm = IntentArm.FromRecordedCasts(parse, 60_000);
        Assert.Equal(2, arm.Gcds.Count);
        Assert.Equal(5_000, arm.Gcds[0].AtMs);
        Assert.Equal(9_000, arm.Gcds[1].AtMs);
        Assert.Equal(BardIntent.Maintain, arm.Gcds[0].Intent);
        Assert.Single(arm.BurstWindowStarts);
        Assert.DoesNotContain(trace, entry => entry.AtMs == 5_000 || entry.AtMs == 9_000);

        var pair = Assert.Single(IntentMatch.BuildRows([parse], _ => trace).Rows).Pair;
        // 记录时钟配对：5 000↔5 200 中，9 000↔9 200 不中；若错用 trace 时刻会变成 3 对。
        Assert.Equal(2, pair.Pairing.Paired);
        Assert.Equal(1, pair.Pairing.All.Matched);
        Assert.Equal(2, pair.ParseGcds);
        Assert.Equal(3, pair.OurGcds);
        Assert.Equal(1.5d, pair.Coverage, 10);
        // trace 里没有猛者强击：这个解析窗没有我们侧起点，主读数整窗排除（绝不静默丢）。
        Assert.Equal(1, pair.Alignment.Totals.Windows);
        Assert.Equal(0, pair.Alignment.Totals.HeadlineWindows);
        Assert.Equal(1, pair.Alignment.Totals.NoOurWindowWindows);
        Assert.Equal(0, pair.Alignment.Totals.Lcs);
        // prefix ordinal 诊断仍覆盖它：窗内解析 2 发、我们 3 发 -> 对齐 2 发；首发是 Filler（我们）
        // 对 Maintain（解析），所以两个 ordinal 都对不上——这就是"按位置对"的代价。
        Assert.Equal(2, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(0, pair.Alignment.Totals.PrefixMatched);
        var window = Assert.Single(pair.Windows);
        Assert.Null(window.OurStartMs);
        Assert.Null(window.OffsetMs);
        Assert.False(window.Headline);
        Assert.Equal(3, window.OurGcdsInParseInterval);
        Assert.Equal(0, window.OurGcdsInOwnWindow);
    }

    [Fact]
    public void TheProgramPricingAssemblyFeedsAiRatioFromSimPricedOnly()
    {
        // lindwurm 上的真实量级：sim-priced 55 566 / recorded-base 65 366 / policy 74 780。
        // 这段装配是 `BenchmarkCommand.FflogsBenchmark` 打印与 JSON 的共同来源，所以测它等于测生产接线。
        var baseline = PricingReadout.Assemble(55_566, 65_366, 74_780);
        Assert.Equal(1.176, baseline.Ratios.BasisRatio, 3);
        Assert.Equal(1.346, baseline.Ratios.AiRatio, 3);
        Assert.Contains("65366", baseline.BasisLine, StringComparison.Ordinal);
        Assert.Contains("55566", baseline.BasisLine, StringComparison.Ordinal);
        // aiRatio 那一行只有 policy / sim-priced：recorded-base 不许出现在里面。
        Assert.Contains("74780", baseline.AiLine, StringComparison.Ordinal);
        Assert.Contains("55566", baseline.AiLine, StringComparison.Ordinal);
        Assert.DoesNotContain("65366", baseline.AiLine, StringComparison.Ordinal);

        // 参考列怎么变都不许动 aiRatio：它只由 policy / sim-priced 决定。
        var inflated = PricingReadout.Assemble(55_566, 999_999, 74_780);
        Assert.Equal(baseline.Ratios.AiRatio, inflated.Ratios.AiRatio);
        Assert.NotEqual(baseline.Ratios.BasisRatio, inflated.Ratios.BasisRatio);
        Assert.True(inflated.Ratios.BasisRatio > baseline.Ratios.BasisRatio);

        // 分母为 0 时两个比值都退 0，不抛也不返回 NaN/∞。
        var degenerate = PricingReadout.Assemble(0, 65_366, 74_780);
        Assert.Equal(0d, degenerate.Ratios.BasisRatio);
        Assert.Equal(0d, degenerate.Ratios.AiRatio);
    }

    [Fact]
    public void RecordedCastsBasePricesTheScaledActionsAtTheirBaseValues()
    {
        // 这一列不是"不含档位"，而是**按基础值计**：每一档用的值都钉在这里，注释里也是同一组数。
        var parse = Sequence(
            1, "priced", 30_000,
            Cast(0, 7404, "ogcd"),       // 完美音调：220（两档），不是 100/360
            Cast(1_000, 36977, "gcd"),   // 返场余音：700（1 种尾声），不是 800/1100
            Cast(2_500, 36974, "gcd"),   // 百首龙牙箭：140，不是纷乱箭下的 220
            Cast(5_000, 16494, "gcd"),   // 影噬箭：200，不是纷乱箭下的 300
            Cast(7_500, 16496, "gcd"));  // 绝峰箭：140（灵魂之声 20 的底线），不是 700

        Assert.Equal(220 + 700 + 140 + 200 + 140, RecordedCastsBasePotency.Total(parse), 6);
    }

    [Fact]
    public void TheSevenScaledActionPricesArePinnedAtTheirBaseValues()
    {
        // 七条定价守卫：`RecordedCastsBasePotency` 的"按基础值计"就是这七个数。
        // 改 `SimulatedActionSpecs.BardDefaults` 里任意一条，这里立刻红（而不是让那一列悄悄换口径）。
        var defaults = SimulatedActionSpecs.BardDefaults;
        Assert.Equal(220f, Assert.Single(defaults, static spec => spec.ActionId == 7404).Potency);   // 完美音调
        Assert.Equal(140f, Assert.Single(defaults, static spec => spec.ActionId == 16496).Potency);  // 绝峰箭（灵魂之声 20）
        Assert.Equal(700f, Assert.Single(defaults, static spec => spec.ActionId == 36977).Potency);  // 返场余音（1 种尾声）
        Assert.Equal(200f, Assert.Single(defaults, static spec => spec.ActionId == 16494).Potency);  // 影噬箭
        Assert.Equal(140f, Assert.Single(defaults, static spec => spec.ActionId == 36974).Potency);  // 百首龙牙箭
        Assert.Equal(200f, Assert.Single(defaults, static spec => spec.ActionId == 98).Potency);     // 直线射击
        Assert.Equal(280f, Assert.Single(defaults, static spec => spec.ActionId == 7409).Potency);   // 辉煌箭
    }

    [Fact]
    public void TheGuidAndKeyTablesClassifyEveryRowFromThePlanTable()
    {
        // 分类表内联（原 plan 文档已归档删除）：guid 列是完整的（15 个，刚好等于 `Entries` 的行数）；
        // key 列在 Defend 行只点名了 `wardens-paean` 一条（其余写作"等"），Filler 行用省略号收尾，
        // 所以 key 只按**表里点名的那几条**钉，guid 逐行全钉。
        var planIds = PlanClassTable.SelectMany(static row => row.Ids).ToArray();
        Assert.Equal(BardIntentClass.Entries.Count, planIds.Length);
        foreach (var row in PlanClassTable)
        {
            foreach (var id in row.Ids)
                Assert.Equal(row.Intent, BardIntentClass.Classify(id));
            foreach (var key in row.Keys)
            {
                Assert.True(BardIntentClass.TryClassify(key, out var byKey));
                Assert.Equal(row.Intent, byKey);
            }
        }

        // 双向相等：表里的每个 guid 都在代码里，代码里也不许多出表里没有的 guid。
        Assert.Equal(
            planIds.OrderBy(static id => id),
            BardIntentClass.Entries.Select(static entry => entry.CanonicalId).OrderBy(static id => id));
        // 表里点名的每条 key 都对应同一行意图的某个 Entry（不再手写一张 expected 表）。
        foreach (var row in PlanClassTable)
        {
            foreach (var key in row.Keys)
            {
                Assert.Contains(
                    BardIntentClass.Entries,
                    entry => entry.Key == key && entry.Intent == row.Intent);
            }
        }

        // "其余 GCD = Filler" 是定义，不是漏配：影噬箭 / 百首龙牙箭没在 spec 的点名行里。
        Assert.Equal(BardIntent.Filler, BardIntentClass.Classify(16494));
        Assert.Equal(BardIntent.Filler, BardIntentClass.Classify(25783));
        Assert.False(BardIntentClass.TryClassify("potion", out _));
    }

    [Fact]
    public void LcsPrimarySurvivesAMidWindowInsertionWhileThePrefixOrdinalDiagnosticDrops()
    {
        // 窗内我们侧**中间**多插一发 Filler：解析的 5 发意图序列仍整条是公共子序列，
        // 所以 LCS = 5/5 不塌；prefix ordinal 从第 4 槽起整体错位，只剩 3/5。
        var parse = Arm(
            Row(0, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),   // Filler
            Row(3_500, 7407, isGcd: true),    // Maintain
            Row(6_000, 16495, isGcd: true),   // Filler
            Row(8_500, 16496, isGcd: true),   // Burst
            Row(11_000, 7406, isGcd: true));  // Maintain
        var ours = Arm(
            Row(0, 101, isGcd: false),
            Row(1_000, 16495, isGcd: true),   // Filler
            Row(3_500, 7407, isGcd: true),    // Maintain
            Row(6_000, 16495, isGcd: true),   // Filler
            Row(7_500, 16495, isGcd: true),   // <- 中间多插的一发 Filler
            Row(8_800, 16496, isGcd: true),   // Burst
            Row(11_300, 7406, isGcd: true));  // Maintain

        var pair = IntentMatch.Compare(parse, ours, IntentMatch.PairingToleranceMs);

        Assert.Equal(5, pair.Alignment.Totals.ParseInWindow);
        Assert.Equal(6, pair.Alignment.Totals.OurInParseInterval);
        Assert.Equal(5, pair.Alignment.Totals.Lcs);
        Assert.Equal(1d, pair.Alignment.Totals.Agreement);
        Assert.Equal(5d / 6d, pair.Alignment.Totals.BoundedAgreement, 10);
        // prefix ordinal：前 3 槽仍然对，第 4、5 槽错位。
        Assert.Equal(5, pair.Alignment.Totals.PrefixAligned);
        Assert.Equal(3, pair.Alignment.Totals.PrefixMatched);
        Assert.Equal(0.6d, pair.Alignment.Totals.PrefixAgreement, 10);
        var window = Assert.Single(pair.Windows);
        Assert.Equal(5, window.Lcs);
        Assert.Equal(5, window.PrefixAligned);
        Assert.Equal(3, window.PrefixMatched);
        // 主读数（1.0）明显高于诊断（0.6）：这正是 LCS 存在的理由。
        Assert.True(pair.Alignment.Totals.Agreement > pair.Alignment.Totals.PrefixAgreement);
    }

    [Fact]
    public void AnOffsetStartExcludesTheWindowFromThePrimaryReadingButKeepsItInTheOffsetCount()
    {
        // 我们侧起点晚了正好 1 250 ms（= 容差边界）：这个窗整体不进主读数，但 offset 账里要数到，
        // 逐窗 JSON 里 offsetMs 必须有值（不是静默丢窗）。
        var parse = Sequence(
            1, "offset", 60_000,
            Cast(0, 101, "ogcd"),
            Cast(1_000, 16495, "gcd"));
        EpisodeTrace[] trace =
        [
            Row(1_250, 101, isGcd: false),
            Row(1_600, 16495, isGcd: true),
        ];
        var report = IntentMatch.Aggregate(
            "lindwurm",
            "test",
            IntentMatch.PairingToleranceMs,
            IntentMatch.BuildRows([parse], _ => trace));
        var pair = Assert.Single(report.Rows).Pair;

        Assert.Equal(1, pair.Alignment.Totals.Windows);
        Assert.Equal(0, pair.Alignment.Totals.HeadlineWindows);
        Assert.Equal(1, pair.Alignment.Totals.OffsetOnlyWindows);
        Assert.Equal(0, pair.Alignment.Totals.NoOurWindowWindows);
        Assert.Equal(0, pair.Alignment.Totals.Lcs);
        Assert.Equal(0, pair.Alignment.Totals.ParseInWindow);
        var window = Assert.Single(pair.Windows);
        Assert.Equal(0, window.ParseStartMs);
        Assert.Equal(1_250, window.OurStartMs);
        Assert.Equal(1_250, window.OffsetMs);
        Assert.False(window.Headline);
        Assert.True(window.Offset);
        Assert.Equal(1, window.ParseGcds);
        Assert.Equal(1, window.OurGcdsInParseInterval);
        Assert.Equal(1, window.OurGcdsInOwnWindow);
        // 主读数被排除不等于"没有比较"：那一窗内部仍算了 LCS 与诊断，只是不进合计。
        Assert.Equal(1, window.Lcs);
        Assert.Equal(1, window.PrefixAligned);
        Assert.Equal(1, window.PrefixMatched);

        using var document = WriteJsonDocument(report);
        var windowJson = document.RootElement
            .GetProperty("perParse")
            .GetProperty("rows")[0]
            .GetProperty("windows")[0];
        Assert.Equal(0, windowJson.GetProperty("parseStartMs").GetInt64());
        Assert.Equal(1_250, windowJson.GetProperty("ourStartMs").GetInt64());
        Assert.Equal(1_250, windowJson.GetProperty("offsetMs").GetInt64());
        Assert.False(windowJson.GetProperty("headline").GetBoolean());
        Assert.Equal(1, windowJson.GetProperty("lcs").GetInt32());
        Assert.Equal(1, windowJson.GetProperty("prefixAligned").GetInt32());
    }

    [Fact]
    public void TheJsonReportCarriesTheLcsPrimaryReadingAndItsDiagnostics()
    {
        var parse = Sequence(
            1, "json", 60_000,
            Cast(0, 101, "ogcd"),
            Cast(1_000, 16495, "gcd"),
            Cast(3_500, 7407, "gcd"));
        EpisodeTrace[] trace =
        [
            Row(0, 101, isGcd: false),
            Row(1_050, 16495, isGcd: true),
            Row(3_650, 7407, isGcd: true),
        ];
        var report = IntentMatch.Aggregate(
            "lindwurm",
            "test",
            IntentMatch.PairingToleranceMs,
            IntentMatch.BuildRows([parse], _ => trace));

        using var document = WriteJsonDocument(report);
        var root = document.RootElement;

        // 主读数必须显式写成 LCS（不是 ordinal）。
        var primary = root.GetProperty("primary");
        Assert.Contains("LCS", primary.GetProperty("rule").GetString()!, StringComparison.Ordinal);
        Assert.Equal(1, primary.GetProperty("windows").GetProperty("parse").GetInt32());
        Assert.Equal(1, primary.GetProperty("windows").GetProperty("ours").GetInt32());
        Assert.Equal(20_000, root.GetProperty("burstWindow").GetProperty("windowMs").GetInt64());

        // 顶层 totals：LCS、两个分母、两侧区间计数、headline / offset 窗数、run 去重后的总量。
        var totals = root.GetProperty("totals");
        Assert.Equal(2, totals.GetProperty("lcs").GetInt32());
        Assert.Equal(2, totals.GetProperty("parseInWindow").GetInt32());
        Assert.Equal(2, totals.GetProperty("ourInParseInterval").GetInt32());
        Assert.Equal(2, totals.GetProperty("ourInOwnWindow").GetInt32());
        Assert.Equal(2, totals.GetProperty("boundedDenominator").GetInt32());
        Assert.Equal(1, totals.GetProperty("headlineWindows").GetInt32());
        Assert.Equal(0, totals.GetProperty("offsetOnlyWindows").GetInt32());
        Assert.Equal(1d, totals.GetProperty("agreement").GetDouble());
        Assert.Equal(2, totals.GetProperty("parseGcds").GetInt32());
        Assert.Equal(2, totals.GetProperty("ourGcds").GetInt32());
        // 两个"我们侧"分布都要在：同区间（解析窗区间）与自己的窗。
        Assert.Equal(2, totals.GetProperty("ourInParseMix").GetProperty("total").GetInt32());
        Assert.Equal(1, totals.GetProperty("ourInParseMix").GetProperty("filler").GetInt32());
        Assert.Equal(1, totals.GetProperty("ourInParseMix").GetProperty("maintain").GetInt32());
        Assert.Equal(2, totals.GetProperty("ourMix").GetProperty("total").GetInt32());

        // 逐窗字段。
        var windowJson = root.GetProperty("perParse").GetProperty("rows")[0].GetProperty("windows")[0];
        string[] windowFields =
        [
            "window", "parseStartMs", "ourStartMs", "offsetMs", "parseGcds",
            "ourGcdsInParseInterval", "ourGcdsInOwnWindow", "lcs", "lcsOfParse",
            "prefixAligned", "prefixMatched", "prefixAgreement", "parseShort", "ourShort",
        ];
        foreach (var field in windowFields)
            Assert.True(windowJson.TryGetProperty(field, out _), field);

        // lags（-2..+2 的 windows/pairs/matched/agreement）与 bestLagHistogram。
        var lags = primary.GetProperty("lags").GetProperty("byLag");
        Assert.Equal(5, lags.GetArrayLength());
        Assert.Equal(-2, lags[0].GetProperty("lag").GetInt32());
        Assert.Equal(2, lags[4].GetProperty("lag").GetInt32());
        foreach (var lag in lags.EnumerateArray())
        {
            Assert.True(lag.TryGetProperty("windows", out _));
            Assert.True(lag.TryGetProperty("pairs", out _));
            Assert.True(lag.TryGetProperty("matched", out _));
            Assert.True(lag.TryGetProperty("agreement", out _));
        }

        var histogram = primary.GetProperty("bestLagHistogram");
        Assert.True(histogram.TryGetProperty("-2", out _));
        Assert.True(histogram.TryGetProperty("2", out _));
        Assert.Equal(1, histogram.GetProperty("0").GetInt32());

        // prefixOrdinals 是次读数，必须显式标成 diagnostic。
        var prefixOrdinals = primary.GetProperty("prefixOrdinals");
        Assert.Equal("diagnostic", prefixOrdinals.GetProperty("role").GetString());
        Assert.Equal(2, prefixOrdinals.GetProperty("byOrdinal").GetArrayLength());

        // 混淆矩阵的口径如实说明（prefix ordinal 诊断，不是主读数）。
        Assert.Equal(
            "prefix ordinal diagnostic, all parse windows",
            root.GetProperty("confusion").GetProperty("basis").GetString());

        // runTotals：按 RunId 的我们侧存量。
        var runTotals = root.GetProperty("runTotals");
        Assert.Equal(1, runTotals.GetArrayLength());
        Assert.Equal(2, runTotals[0].GetProperty("ourGcds").GetInt32());
        Assert.Equal(2, runTotals[0].GetProperty("ourWindowGcds").GetInt32());
        Assert.Equal(1, runTotals[0].GetProperty("ourWindowStarts").GetArrayLength());
        Assert.Equal(2, runTotals[0].GetProperty("ourWindowMix").GetProperty("total").GetInt32());

        // 人读的表也要说明主读数是 LCS。
        Assert.Contains("PRIMARY: LCS", IntentMatch.Describe(report), StringComparison.Ordinal);
    }

    // plan §1 的分类表（内联；原文档 `docs/plans/2026-10-23-intent-agreement-metric.md` 已归档删除）。
    // 它是 `BardIntentClass.Entries` 的独立副本：改 code 里的表必须同步改这里，否则这条测试红。
    // 列：意图 / 表里点名的我们的 key / 解析的 guid（完整）。
    private static readonly (BardIntent Intent, uint[] Ids, string[] Keys)[] PlanClassTable =
    [
        (BardIntent.Burst,
            [16496, 25784, 36976, 36977],
            ["apex-arrow", "blast-arrow", "resonant-arrow", "radiant-encore"]),
        (BardIntent.Maintain,
            [7407, 7406, 3560],
            ["stormbite", "caustic-bite", "iron-jaws"]),
        // Defend 行原文只点名了 wardens-paean（其余写作"等"），所以 key 只钉这一条。
        (BardIntent.Defend,
            [7405, 7408, 3561, 7541, 7548],
            ["wardens-paean"]),
        // Filler 行原文用省略号收尾，点名了三条 key；guid 仍是完整的。
        (BardIntent.Filler,
            [16495, 36975, 7409],
            ["burst-shot", "heartbreak-shot", "refulgent-arrow"]),
    ];

    private static IntentArm Arm(params EpisodeTrace[] trace) => IntentArm.FromTrace(trace, 400_000);

    private static EpisodeTrace Row(long atMs, uint canonicalId, bool isGcd) => new(atMs, canonicalId, isGcd);

    private static FflogsReferenceSequence Sequence(
        int rank,
        string player,
        long durationMs,
        params FflogsReferenceSequence.ActionRow[] actions) => new()
    {
        Rank = rank,
        Player = player,
        DurationMs = durationMs,
        Actions = [.. actions],
    };

    private static FflogsReferenceSequence.ActionRow Cast(long atMs, long id, string kind) => new()
    {
        T = atMs,
        Id = id,
        Kind = kind,
        Mapped = true,
    };

    // 把报告真的写成文件再解析：测的是 `WriteJson` 的生产路径，而不是某个 private 序列化函数。
    private static JsonDocument WriteJsonDocument(IntentMatchReport report)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "aeassist4-intent-match-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            IntentMatch.WriteJson(report, path);
            return JsonDocument.Parse(File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
