using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 增伤覆盖率读数的口径网（`docs/plans/2026-10-23-buff-coverage-and-distillation.md` §4 的 A1 验收）。
//
// 钉住四件事：
//   1. 窗内 / 窗外的份额按**整场**施放算（不是在窗内的那些），所以合成例是 1 / 0 / 0.5；
//   2. RS / BV / RF 的施放本身既不进分子也不进分母；
//   3. BV 内、RS 外的 oGCD 只抬高 `anyBuff`，不抬高 `rs`；
//   4. 窗口是半开区间 `[start, start + duration)`，落在终点那一刻的发算窗外；
// 外加对齐容差（偏移 >= 1250 ms 的窗整窗不计）与解析侧 `kind` 映射。
public class BuffCoverageTests
{
    [Fact]
    public void EverythingInsideTheWindowGivesFullShares()
    {
        // RS 在 0；BV/RF 的施放本身在窗内，但它们是窗口的定义，不是吃窗口的发。
        BuffCoverage.Cast[] casts =
        [
            Cast(0, 101, isGcd: false),      // raging-strikes
            Cast(1_000, 118, isGcd: false),  // battle-voice
            Cast(2_000, 25785, isGcd: false),// radiant-finale
            Cast(2_500, 16495, isGcd: true), // burst-shot
            Cast(5_000, 7407, isGcd: true),  // stormbite
            Cast(7_500, 3558, isGcd: false), // empyreal-arrow
        ];

        var pair = BuffCoverage.Compute(casts, casts, 60_000);

        var window = Assert.Single(pair.Windows);
        Assert.Equal(0, window.ParseStartMs);
        Assert.Equal(0, window.OurStartMs);
        Assert.Equal(0, window.OffsetMs);
        Assert.Equal(0, pair.ExcludedParseWindows);
        // 三个 buff 施放都不进分母：只剩 2 个 GCD 与 1 个 oGCD。
        Assert.Equal(2, pair.Parse.Gcds);
        Assert.Equal(1, pair.Parse.Ogcds);
        Assert.Equal(2, pair.Parse.RsGcds);
        Assert.Equal(1, pair.Parse.RsOgcds);
        Assert.Equal(1d, pair.Parse.RsGcdShare, 6);
        Assert.Equal(1d, pair.Parse.RsOgcdShare, 6);
        Assert.Equal(1d, pair.Parse.AnyBuffGcdShare, 6);
        Assert.Equal(1d, pair.Parse.RsGcdShareByPotency, 6);
        Assert.Equal(1d, pair.Parse.AnyBuffGcdShareByPotency, 6);
        Assert.Equal(pair.Parse, pair.Ours);
    }

    [Fact]
    public void EverythingOutsideTheWindowGivesZeroShares()
    {
        // RS 窗是 [0, 20 000)；三发都在这之后，只进分母。
        BuffCoverage.Cast[] casts =
        [
            Cast(0, 101, isGcd: false),
            Cast(25_000, 16495, isGcd: true),
            Cast(27_500, 7407, isGcd: true),
            Cast(30_000, 3558, isGcd: false),
        ];

        var pair = BuffCoverage.Compute(casts, casts, 60_000);

        Assert.Single(pair.Windows);
        Assert.Equal(2, pair.Parse.Gcds);
        Assert.Equal(1, pair.Parse.Ogcds);
        Assert.Equal(0, pair.Parse.RsGcds);
        Assert.Equal(0, pair.Parse.RsOgcds);
        Assert.Equal(0, pair.Parse.AnyBuffGcds);
        Assert.Equal(0, pair.Parse.AnyBuffOgcds);
        Assert.Equal(0d, pair.Parse.RsGcdShare, 6);
        Assert.Equal(0d, pair.Parse.RsOgcdShare, 6);
        Assert.Equal(0d, pair.Parse.AnyBuffGcdShare, 6);
        Assert.Equal(0d, pair.Parse.RsGcdShareByPotency, 6);
        Assert.Equal(0d, pair.Parse.AnyBuffGcdShareByPotency, 6);
    }

    [Fact]
    public void HalfInsideHalfOutsideGivesHalfSharesAndBattleVoiceOnlyOgcdRaisesOnlyAnyBuff()
    {
        BuffCoverage.Cast[] casts =
        [
            Cast(0, 101, isGcd: false),       // RS：窗 [0, 20 000)
            Cast(2_500, 16495, isGcd: true),  // 窗内 GCD
            Cast(10_000, 118, isGcd: false),  // BV：窗 [10 000, 30 000)，只盖住后面的 oGCD
            Cast(25_000, 3558, isGcd: false), // BV 内、RS 外
            Cast(45_000, 16495, isGcd: true), // 全在窗外
        ];

        var pair = BuffCoverage.Compute(casts, casts, 60_000);

        // GCD 一半一半：2 发里 1 发在 RS 窗内；窗外那发也不在 BV 窗内。
        Assert.Equal(2, pair.Parse.Gcds);
        Assert.Equal(1, pair.Parse.RsGcds);
        Assert.Equal(1, pair.Parse.AnyBuffGcds);
        Assert.Equal(0.5d, pair.Parse.RsGcdShare, 6);
        Assert.Equal(0.5d, pair.Parse.AnyBuffGcdShare, 6);
        // oGCD：25 000 那发只在 BV 窗里，所以 rs=0、anyBuff=1 —— 两个读数的差就是这条用例钉的。
        Assert.Equal(1, pair.Parse.Ogcds);
        Assert.Equal(0, pair.Parse.RsOgcds);
        Assert.Equal(1, pair.Parse.AnyBuffOgcds);
        Assert.Equal(0d, pair.Parse.RsOgcdShare, 6);
        Assert.Equal(1d, pair.Parse.AnyBuffOgcdShare, 6);
        // 加权版按基础威力：两发 16495 各 220，窗内那发占一半。
        Assert.Equal(0.5d, pair.Parse.RsGcdShareByPotency, 6);
        Assert.Equal(0.5d, pair.Parse.AnyBuffGcdShareByPotency, 6);
        // 逐窗明细里也必须能读出这个差。
        var window = Assert.Single(pair.Windows);
        Assert.Equal(0, window.Parse.RsOgcds);
        Assert.Equal(1, window.Parse.AnyBuffOgcds);
    }

    [Fact]
    public void TheWindowEndIsHalfOpen()
    {
        // (a) RS 窗 [0, 20 000)：19 999 在内、20 000 在外。
        BuffCoverage.Cast[] edge =
        [
            Cast(0, 101, isGcd: false),
            Cast(19_999, 16495, isGcd: true),
            Cast(20_000, 16495, isGcd: true),
        ];
        var pair = BuffCoverage.Compute(edge, edge, 60_000);
        Assert.Equal(2, pair.Parse.Gcds);
        Assert.Equal(1, pair.Parse.RsGcds);
        Assert.Equal(0.5d, pair.Parse.RsGcdShare, 6);
        Assert.Equal(0.5d, pair.Parse.AnyBuffGcdShare, 6);

        // (b) 起点是闭的：与 RS 同一毫秒的 GCD 在窗内。
        BuffCoverage.Cast[] startEdge =
        [
            Cast(0, 101, isGcd: false),
            Cast(0, 16495, isGcd: true),
        ];
        var startPair = BuffCoverage.Compute(startEdge, startEdge, 60_000);
        Assert.Equal(1, startPair.Parse.RsGcds);
        Assert.Equal(1d, startPair.Parse.RsGcdShare, 6);

        // (c) BV 窗 [1 000, 21 000)：20 999 只在 BV 内，21 000 连 BV 也出了；RS 窗在 20 000 已经结束。
        BuffCoverage.Cast[] battleVoiceEdge =
        [
            Cast(0, 101, isGcd: false),
            Cast(1_000, 118, isGcd: false),
            Cast(20_999, 16495, isGcd: true),
            Cast(21_000, 16495, isGcd: true),
        ];
        var battleVoicePair = BuffCoverage.Compute(battleVoiceEdge, battleVoiceEdge, 60_000);
        Assert.Equal(2, battleVoicePair.Parse.Gcds);
        Assert.Equal(0, battleVoicePair.Parse.RsGcds);
        Assert.Equal(1, battleVoicePair.Parse.AnyBuffGcds);
        Assert.Equal(0d, battleVoicePair.Parse.RsGcdShare, 6);
        Assert.Equal(0.5d, battleVoicePair.Parse.AnyBuffGcdShare, 6);
    }

    [Fact]
    public void WindowsOutsideTheAlignmentToleranceAreExcluded()
    {
        // 两侧 RS 起点差 2 000 ms >= 1 250：整窗不对齐，分子为 0，但窗数要如实报出来。
        BuffCoverage.Cast[] parse =
        [
            Cast(0, 101, isGcd: false),
            Cast(2_500, 16495, isGcd: true),
        ];
        BuffCoverage.Cast[] ours =
        [
            Cast(2_000, 101, isGcd: false),
            Cast(4_500, 16495, isGcd: true),
        ];

        var pair = BuffCoverage.Compute(parse, ours, 60_000);

        Assert.Empty(pair.Windows);
        Assert.Equal(1, pair.ExcludedParseWindows);
        Assert.Equal(1, pair.OurRsWindows);
        Assert.Equal(1, pair.Parse.Gcds);
        Assert.Equal(0, pair.Parse.RsGcds);
        Assert.Equal(0d, pair.Parse.RsGcdShare, 6);

        // 容差以内（1 249 ms）仍然算对齐。
        BuffCoverage.Cast[] close =
        [
            Cast(1_249, 101, isGcd: false),
            Cast(3_749, 16495, isGcd: true),
        ];
        var closePair = BuffCoverage.Compute(parse, close, 60_000);
        var window = Assert.Single(closePair.Windows);
        Assert.Equal(1_249, window.OffsetMs);
        Assert.Equal(1, closePair.Parse.RsGcds);
        Assert.Equal(1, closePair.Ours.RsGcds);
    }

    [Fact]
    public void BattleVoiceAndRadiantFinalePressedBeforeRagingStrikesBelongToTheFollowingSegment()
    {
        // 这份参考数据里 BV/RF 常在 RS **之前**一两秒按下（rank 1：BV 124 896、RF 125 650、RS 127 344）。
        // 归属按"窗口与这一段 RS 窗口有重叠"，不是"RS 之后的第一发"。
        BuffCoverage.Cast[] casts =
        [
            Cast(0, 101, isGcd: false),
            Cast(19_000, 16495, isGcd: true),
            Cast(118_000, 118, isGcd: false), // BV：窗口 [118 000, 138 000)
            Cast(119_000, 25785, isGcd: false),// RF：窗口 [119 000, 139 000)
            Cast(120_000, 101, isGcd: false),
            Cast(121_000, 16495, isGcd: true),
        ];

        var pair = BuffCoverage.Compute(casts, casts, 200_000);

        Assert.Equal(2, pair.Windows.Count);
        var first = pair.Windows[0];
        var second = pair.Windows[1];
        Assert.Equal(0, first.ParseStartMs);
        Assert.Equal(120_000, second.ParseStartMs);
        // 第一段只有自己的 RS 窗；BV/RF 归第二段。
        Assert.Equal(
            new[] { "raging-strikes" },
            first.Parse.Windows.Select(static window => window.Kind).ToArray());
        Assert.Equal(
            new[] { "raging-strikes", "battle-voice", "radiant-finale" },
            second.Parse.Windows.Select(static window => window.Kind).ToArray());
        Assert.Equal(118_000, second.Parse.Windows[1].StartMs);
        Assert.Equal(119_000, second.Parse.Windows[2].StartMs);
    }

    [Fact]
    public void RecordedCastsKeepOnlyGcdAndOgcdRows()
    {
        // 解析侧的 `item`（爆发药）与 `unknown`（职能动作/冲刺）不是 GCD/oGCD 施放；
        // 视界之外的那发也不进表。
        var parse = new FflogsReferenceSequence
        {
            DurationMs = 60_000,
            Actions =
            [
                new FflogsReferenceSequence.ActionRow { T = 0, Id = 101, Kind = "ogcd" },
                new FflogsReferenceSequence.ActionRow { T = 1_000, Id = 16495, Kind = "gcd" },
                new FflogsReferenceSequence.ActionRow { T = 2_000, Id = 34603667, Kind = "item" },
                new FflogsReferenceSequence.ActionRow { T = 3_000, Id = 3, Kind = "unknown" },
                new FflogsReferenceSequence.ActionRow { T = 60_000, Id = 16495, Kind = "gcd" },
            ],
        };

        var casts = BuffCoverage.FromRecordedCasts(parse, 60_000);

        Assert.Equal(2, casts.Count);
        Assert.False(casts[0].IsGcd);
        Assert.True(casts[1].IsGcd);
    }

    [Fact]
    public void TheFixedScopeKeepsParseWindowsEvenWhenTheTwoStartsAreOutOfTolerance()
    {
        // 两侧 RS 起点差 2 000 ms：对齐口径整窗排除（`Compute` 的窗集合为空）。
        // 固定口径不按偏移筛：窗集合仍是解析侧 0 秒那一扇 20 秒窗，两侧用同一份窗区间。
        BuffCoverage.Cast[] parse =
        [
            Cast(0, 101, isGcd: false),
            Cast(2_500, 16495, isGcd: true),
        ];
        BuffCoverage.Cast[] ours =
        [
            Cast(2_000, 101, isGcd: false),
            Cast(4_500, 16495, isGcd: true),
        ];
        var aligned = BuffCoverage.Compute(parse, ours, 60_000);
        Assert.Empty(aligned.Windows);
        Assert.Equal(0, aligned.Parse.RsGcds);
        Assert.Equal(0, aligned.Ours.RsGcds);

        var (fixedParse, fixedOurs) = BuffCoverage.AcrossParseWindows(
            [new BuffCoverage.RowInput(1, 0, 60_000, parse, ours)]);
        // 分母仍是两侧各自的全部 GCD/oGCD：解析 1 发、我们 1 发。
        Assert.Equal(1, fixedParse.Gcds);
        Assert.Equal(1, fixedOurs.Gcds);
        // 两发都落在解析侧那扇窗 [0, 20000) 里，所以两侧分子都是 1。
        Assert.Equal(1, fixedParse.RsGcds);
        Assert.Equal(1, fixedOurs.RsGcds);
        Assert.Equal(1d, fixedParse.RsGcdShare, 6);
        Assert.Equal(1d, fixedOurs.RsGcdShare, 6);
    }

    [Fact]
    public void SongOnBurstMeasuresOnlyTheMinuetSpanInsideTheBurstWindow()
    {
        // 爆发窗 [0, 20000)；放浪神在 5 000 起、时长 45 000，覆盖窗内 15 000 ms，比例 0.75。
        BuffCoverage.Cast[] casts =
        [
            Cast(0, 101, isGcd: false),
            Cast(5_000, 3559, isGcd: false),
        ];

        var song = BuffCoverage.SongOnBurst(casts, 60_000);

        Assert.Equal(20_000, song.WindowMs);
        Assert.Equal(15_000, song.CoveredMs);
        Assert.Equal(0.75d, song.Share, 6);
    }

    [Fact]
    public void SongCycleStartsReportsAdjacentMinuetDeltas()
    {
        // 三发放浪神 0 / 45 000 / 120 000：相邻差 45 000 与 75 000；一发时为空表。
        BuffCoverage.Cast[] three =
        [
            Cast(0, 3559, isGcd: false),
            Cast(45_000, 3559, isGcd: false),
            Cast(120_000, 3559, isGcd: false),
        ];
        Assert.Equal([45_000L, 75_000L], BuffCoverage.SongCycleStarts(three, 200_000));

        BuffCoverage.Cast[] one = [Cast(0, 3559, isGcd: false)];
        Assert.Empty(BuffCoverage.SongCycleStarts(one, 200_000));
    }

    private static BuffCoverage.Cast Cast(long atMs, uint actionId, bool isGcd) =>
        new(atMs, actionId, isGcd);
}
