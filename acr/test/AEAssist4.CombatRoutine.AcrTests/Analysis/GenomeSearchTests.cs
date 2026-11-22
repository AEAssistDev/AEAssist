using AEAssist4.BardAI.Trainer.Genome;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analysis;

/// <summary>
/// 结构基因搜索的门禁：CMA-ES 在人造二次函数上收敛、同种子逐位可复现、
/// 基因组账目（声明 vs 可搜索）与离散穷举的截断口径。
/// </summary>
public sealed class GenomeSearchTests
{
    /// <summary>人造碗形函数的最优解；CMA-ES 必须把采样收拢到它附近，否则"能搜"只是能跑。</summary>
    private static readonly double[] BowlOptimum = [0.25, 0.5, 0.75];

    private static double Bowl(IReadOnlyList<double> point)
    {
        var sum = 0.0;
        for (var index = 0; index < point.Count; index++)
        {
            var delta = point[index] - BowlOptimum[index];
            sum += delta * delta;
        }

        return -sum;
    }

    [Fact]
    public void CmaEsConvergesOnAQuadraticBowl()
    {
        var optimizer = new CmaEsOptimizer(BowlOptimum.Length, [0.5, 0.5, 0.5], seed: 20261119, lambda: 40);
        var run = optimizer.Run(80, Bowl);

        // 碗底是 0；收到 1e-6 以内说明协方差确实在往最优点收，不是只在起点附近抖动。
        Assert.True(run.Best > -1e-6, $"best={run.Best}");
        for (var index = 0; index < BowlOptimum.Length; index++)
            Assert.InRange(run.BestPoint[index], BowlOptimum[index] - 1e-3, BowlOptimum[index] + 1e-3);

        Assert.Equal(80, run.Generations);
        Assert.Equal(80 * 40, run.Evaluations);
    }

    [Fact]
    public void CmaEsIsByteIdenticalForTheSameSeed()
    {
        var first = new CmaEsOptimizer(3, [0.5, 0.5, 0.5], seed: 12345, lambda: 20).Run(5, Bowl);
        var second = new CmaEsOptimizer(3, [0.5, 0.5, 0.5], seed: 12345, lambda: 20).Run(5, Bowl);

        Assert.Equal(first.Best, second.Best);
        Assert.Equal(first.Evaluations, second.Evaluations);
        Assert.Equal(first.BestPoint, second.BestPoint);

        // 换种子必须换轨迹：否则"确定性"其实是"常数"。
        var other = new CmaEsOptimizer(3, [0.5, 0.5, 0.5], seed: 54321, lambda: 20).Run(5, Bowl);
        Assert.NotEqual(first.Best, other.Best);
    }

    [Fact]
    public void GenomeCountsSplitDeclaredFromSearchable()
    {
        var counts = StrategyGenome.Default.Counts();

        Assert.Equal(6, counts.Genes);
        Assert.Equal(31, counts.DeclaredDimensions);
        Assert.Equal(15, counts.SearchableDimensions);
        Assert.Equal(16, counts.PendingDimensions);
        Assert.Equal(7, counts.DiscreteDimensions);
        Assert.Equal(8, counts.ContinuousDimensions);
        Assert.Equal(32_000, counts.DiscretePoints);
        Assert.Equal(counts.PendingDimensions, counts.PendingNames.Count);

        // 可搜索维度就是那 11 个旋钮：多一个少一个都说明基因组与装配面对不齐。
        Assert.Equal(SearchKnobs.All.Length, counts.SearchableDimensions);
    }

    [Fact]
    public void PendingDimensionsAreNeverSearchable()
    {
        var genome = StrategyGenome.Default;

        Assert.Equal(SearchKnobs.All.Length, genome.Knobs.Count);
        Assert.All(genome.PendingDimensions, dimension =>
        {
            Assert.False(dimension.Searchable);
            Assert.Null(dimension.Knob);
            Assert.NotNull(dimension.Pending);
        });
        Assert.All(genome.SearchableDimensions, dimension =>
        {
            Assert.True(dimension.Searchable);
            Assert.NotNull(dimension.Knob);
            Assert.Null(dimension.Pending);
        });

        // 四项没有消费者的基因整族都必须是 pending（dot / pp / weave / opener）。
        foreach (var kind in new[]
                 {
                     StrategyGeneKind.DotPolicy, StrategyGeneKind.PpPolicy,
                     StrategyGeneKind.WeavePolicy, StrategyGeneKind.OpenerPolicy,
                 })
        {
            var gene = genome.Genes.Single(g => g.Kind == kind);
            Assert.False(gene.HasConsumer);
            Assert.Empty(gene.SearchableDimensions);
        }
    }

    [Fact]
    public void EnumeratorTruncatesDeterministicallyAndReportsTheTotal()
    {
        var genome = StrategyGenome.Default;
        var space = new StrategyGenomeSpace(genome);
        var baseline = SearchPoint.From(PolicyAssembly.Default, genome.Knobs, out var skipped);
        Assert.Empty(skipped);

        var first = StrategyGenomeEnumerator.Enumerate(space, baseline, 5);
        var second = StrategyGenomeEnumerator.Enumerate(space, baseline, 5);

        Assert.Equal(32_000, first.Total);
        Assert.Equal(5, first.Points.Count);
        Assert.True(first.Truncated);
        Assert.Equal(31_995, first.Dropped);
        Assert.Equal(first.Points.Count, second.Points.Count);
        for (var index = 0; index < first.Points.Count; index++)
            Assert.Equal(first.Points[index].Describe(), second.Points[index].Describe());

        // 第一维最慢（头 5 个点都不动），最末一维最快（相邻两点就换档）：截断是确定性的字典序，不是随机抽样。
        Assert.Equal(1_600, Value(first.Points[0], SearchKnob.SongCutLeadFirst));
        Assert.Equal(1_600, Value(first.Points[4], SearchKnob.SongCutLeadFirst));
        Assert.Equal(8_000, Value(first.Points[0], SearchKnob.ApexRagingCooldownMs));
        Assert.Equal(10_000, Value(first.Points[1], SearchKnob.ApexRagingCooldownMs));
    }

    [Fact]
    public void SpaceFileCannotDeclareAPendingDimension()
    {
        var genome = StrategyGenome.Default;
        var path = Path.Combine(Path.GetTempPath(), $"bard-space-pending-{Guid.NewGuid():N}.json");
        try
        {
            // pending 维不是旋钮：空间解析器只会说 unknown knob，与拼错字混在一起就是误导。
            // 预扫描必须单独点名「已声明但还没有消费者」，并指出 `search genome` 的 pending 列表。
            File.WriteAllText(path, """
                {
                  "schema": "bard-search-space-v1",
                  "maxRounds": 1,
                  "knobs": [
                    { "knob": "dot-policy.lead-ms", "values": [1000, 2000] }
                  ]
                }
                """);

            var error = Assert.Throws<InvalidDataException>(
                () => StrategyGenomeSpace.RejectPendingKnobNames(path, genome));
            Assert.Contains("without a consumer yet", error.Message, StringComparison.Ordinal);
            Assert.Contains("dot-policy.lead-ms", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static long Value(SearchPoint point, SearchKnob knob) =>
        point.TryGet(knob, out var value) ? value : throw new InvalidOperationException($"missing {knob}");
}
