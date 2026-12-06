using AEAssist4.BardAI.Trainer.Genome;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analysis;

/// <summary>
/// 结构基因搜索的门禁：CMA-ES 在人造二次函数上收敛、同种子逐位可复现、
/// 基因组账目与离散穷举的截断口径。
/// </summary>
public sealed class GenomeSearchTests
{
    /// <summary>人造碗形函数的最优解；CMA-ES 必须把采样收拢到它附近。</summary>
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

        // 碗底是 0；1e-6 以内说明协方差确实在往最优点收，不是只在起点附近抖动。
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

        // 候选级并行必须与单线程逐位等价（按索引回写 scores[i] 后主线程排序更新）。
        var parallel = new CmaEsOptimizer(3, [0.5, 0.5, 0.5], seed: 12345, lambda: 20).Run(5, Bowl, threads: 4);
        Assert.Equal(first.Best, parallel.Best);
        Assert.Equal(first.Evaluations, parallel.Evaluations);
        Assert.Equal(first.BestPoint, parallel.BestPoint);

        // 换种子必须换轨迹，否则确定性其实是常数。
        var other = new CmaEsOptimizer(3, [0.5, 0.5, 0.5], seed: 54321, lambda: 20).Run(5, Bowl);
        Assert.NotEqual(first.Best, other.Best);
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

        // 第一维最慢（头 5 个点都不动），最末一维最快（相邻两点就换档）：截断是字典序，不是随机抽样。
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
            // pending 维不是旋钮：预扫描必须单独点名「已声明但还没有消费者」，并指出 `search genome` 的 pending 列表。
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
