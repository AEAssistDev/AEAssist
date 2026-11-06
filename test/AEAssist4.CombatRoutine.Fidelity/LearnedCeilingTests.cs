using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P0.5 天花板（<see cref="LearnedCeilingRegretCalculator"/>、<see cref="LearnedCeilingCrossFit"/>、
/// <see cref="LearnedCeilingParseEvaluator"/>）的门禁：regret 的手算小例子、交叉拟合的手算、分位数，
/// 以及"同种子两次评估逐位一致"。
/// </summary>
public sealed class LearnedCeilingTests
{
    static LearnedCeilingTests() => TrainingWorld.Configure(allowResearch: true);

    /// <summary>
    /// 手算：参考 [10,14] 均值 12；候选 A [11,17] 均值 14（最佳）；候选 B [9,9] 均值 9。
    /// regret = 14 − 12 = 2；配对差 A−参考 = [1,3]，均值 2，样本方差 (1+1)/(2−1)=2，标准误 sqrt(2/2)=1。
    /// </summary>
    [Fact]
    public void RegretIsBestMeanMinusReferenceMeanWithPairedStandardError()
    {
        var matrix = new List<IReadOnlyList<double>>
        {
            new double[] { 10, 14 },
            new double[] { 11, 17 },
            new double[] { 9, 9 },
        };

        var result = LearnedCeilingRegretCalculator.Compute(matrix);

        Assert.Equal(12d, result.ReferenceMean, 9);
        Assert.Equal(14d, result.BestMean, 9);
        Assert.Equal(1, result.BestCandidateIndex);
        Assert.Equal(2d, result.Regret, 9);
        Assert.Equal(1d, result.RegretStdError, 9);
    }

    /// <summary>参考即最佳（平手也算参考）：regret 为 0，标准误为 0。</summary>
    [Fact]
    public void ReferenceWinningOrTyingGivesZeroRegret()
    {
        var matrix = new List<IReadOnlyList<double>>
        {
            new double[] { 5, 7 },
            new double[] { 5, 7 },
            new double[] { 4, 6 },
        };

        var result = LearnedCeilingRegretCalculator.Compute(matrix);

        Assert.Equal(0, result.BestCandidateIndex);
        Assert.Equal(0d, result.Regret, 9);
        Assert.Equal(0d, result.RegretStdError, 9);
    }

    /// <summary>
    /// 手算交叉拟合：参考恒为 0；候选 [1,1,5,5]。
    /// 在 A={0,1} 上选中候选（均值 1 > 0），在 B={2,3} 上评：5 − 0 = 5；
    /// 反过来在 B 上选中，在 A 上评：1 − 0 = 1；平均 (5+1)/2 = 3。
    /// </summary>
    [Fact]
    public void CrossFitSelectsOnOneHalfAndScoresOnTheOther()
    {
        var values = new List<double[]>
        {
            new double[] { 0, 0, 0, 0 },
            new double[] { 1, 1, 5, 5 },
        };

        Assert.Equal(3d, LearnedCeilingCrossFit.HoldoutRegret(values), 9);
    }

    /// <summary>交叉拟合允许为负：选择噪声反向选中差候选时，评估半的增益为负，负值原样计入。</summary>
    [Fact]
    public void CrossFitCanBeNegativeWhenSelectionPicksAWorseCandidate()
    {
        // 候选在 A 上比参考好、在 B 上比参考差 → 在 A 上选中它，在 B 上评得负增益。
        var values = new List<double[]>
        {
            new double[] { 0, 0, 0, 0 },
            new double[] { 2, 2, -4, -4 },
        };

        // 在 A 上选中（2 > 0），在 B 上评：−4；在 B 上选参考（−4 < 0），在 A 上评：0 − 0 = 0；平均 −2。
        Assert.Equal(-2d, LearnedCeilingCrossFit.HoldoutRegret(values), 9);
    }

    /// <summary>最近秩分位数：[1,2,3,4] 的中位取 ceil(0.5·4)=2 → 2；p90 取 ceil(0.9·4)=4 → 4。</summary>
    [Fact]
    public void NearestRankQuantileIsNotInterpolated()
    {
        var values = new double[] { 4, 1, 3, 2 };

        Assert.Equal(2d, LearnedCeilingStatistics.Quantile(values, 0.5), 9);
        Assert.Equal(4d, LearnedCeilingStatistics.Quantile(values, 0.9), 9);
    }

    /// <summary>同种子两次评估同一份 parse：参考威力、每个状态的 regret / 参考均值 / 交叉拟合增益逐位一致。</summary>
    [Fact]
    public void EvaluatingTheSameParseTwiceWithTheSameSeedIsBitIdentical()
    {
        var parse = SyntheticParse();

        var first = LearnedCeilingParseEvaluator.Evaluate(parse, "synthetic", 0);
        var second = LearnedCeilingParseEvaluator.Evaluate(parse, "synthetic", 0);

        Assert.True(first.States.Count > 0, "the synthetic parse must yield structural states");
        Assert.Equal(first.ReferencePower, second.ReferencePower);
        Assert.Equal(first.States.Count, second.States.Count);
        for (var index = 0; index < first.States.Count; index++)
        {
            var left = first.States[index];
            var right = second.States[index];
            Assert.Equal(left.GcdIndex, right.GcdIndex);
            Assert.Equal(left.Moment, right.Moment);
            Assert.Equal(left.ReferenceMean, right.ReferenceMean);
            Assert.Equal(left.Regret, right.Regret);
            Assert.Equal(left.RegretStdError, right.RegretStdError);
            Assert.Equal(left.HoldoutRegret, right.HoldoutRegret);
            Assert.Equal(left.BestKind, right.BestKind);
        }
    }

    /// <summary>候选构造：NONE 删除该行；时机微调不越过下一行且至多后移 500 ms。</summary>
    [Fact]
    public void VariantsRemoveOrShiftOnlyWithinTheirBounds()
    {
        var parse = SyntheticParse();
        var rows = PrefixReplay.SortedRows(parse);

        var none = LearnedCeilingVariants.Build(parse, rows, 0, LearnedCeilingCandidateKind.None);
        Assert.NotNull(none);
        Assert.Equal(rows.Count - 1, none!.Actions.Count);

        var timing = LearnedCeilingVariants.Build(parse, rows, 0, LearnedCeilingCandidateKind.Timing);
        Assert.NotNull(timing);
        var shifted = timing!.Actions.OrderBy(row => row.T).ToList();
        Assert.True(shifted[0].T - rows[0].T is > 0 and <= LearnedCeilingVariants.MaxTimingShiftMs);
        Assert.True(shifted[0].T < rows[1].T, "a timing candidate must not cross the next row");
    }

    private static FflogsReferenceSequence SyntheticParse()
    {
        // 12 个 GCD 决策位（间隔 2 500 ms），混入窗起点（101）、IJ（3560）、歌（114）与 DoT（7406/7407）。
        uint[] ids = [7406, 7407, 97, 3560, 98, 114, 7406, 97, 7407, 3560, 98, 97];
        var rows = new List<FflogsReferenceSequence.ActionRow>();
        for (var index = 0; index < ids.Length; index++)
        {
            rows.Add(new FflogsReferenceSequence.ActionRow
            {
                T = 1_000 + index * 2_500L,
                Id = ids[index],
                Name = string.Empty,
                Kind = "gcd",
                Mapped = true,
                Target = index % 4 == 3 ? "boss2" : "boss",
            });
        }

        rows.Add(new FflogsReferenceSequence.ActionRow
        {
            T = 2_000,
            Id = 101,
            Name = string.Empty,
            Kind = "ogcd",
            Mapped = true,
            Target = "self",
        });

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHCEILING",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = 1_000 + ids.Length * 2_500L + 10_000,
            Actions = rows,
        };
    }
}
