using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P2：每维步长（白化）。全 1 必须与 P2 之前的各向同性采样**逐位相同**；给了 scale 就按维放大/缩小；
// `Tell` 仍然在**未缩放**的参数空间里累加（`candidate - Theta` 本来就不含 scale）；坏 scale 当场抛。
public class EvolutionStrategyTests
{
    private const int Dimensions = 8;

    // 非零且彼此不同：全 0 的 θ 会让"扰动"与"初值"混在一起，读不出方向。
    private static float[] Theta()
    {
        var theta = new float[Dimensions];
        for (var index = 0; index < theta.Length; index++)
            theta[index] = 0.5f + (index * 0.25f);
        return theta;
    }

    private static float[] Ones()
    {
        var scale = new float[Dimensions];
        Array.Fill(scale, 1f);
        return scale;
    }

    // 确定性适应度：只依赖个体序号（真跑里是 episode 结果）。两条 ES 拿同一份，才比得出采样是否相同。
    private static double[] Fitness(int population)
    {
        var fitness = new double[population];
        for (var index = 0; index < fitness.Length; index++)
            fitness[index] = ((index * 7) % population) * 0.5;
        return fitness;
    }

    [Fact]
    public void AllOnesScaleReproducesTheUnscaledSampler()
    {
        var unscaled = new EvolutionStrategy(Theta(), 0.05f, 0.05f, 8, 1_234);
        var ones = new EvolutionStrategy(Theta(), 0.05f, 0.05f, 8, 1_234, Ones());

        // 没给 scale 时也暴露全 1：报告要打印 min/median/max，不能是 null。
        Assert.Equal(Dimensions, ones.DimensionScale.Count);
        for (var dimension = 0; dimension < Dimensions; dimension++)
            Assert.Equal(1f, unscaled.DimensionScale[dimension]);

        // 多代：Tell 会把 θ 与 σ 一起推进，所以采样相同必须在**同一条轨迹**上也相同。
        for (var generation = 0; generation < 6; generation++)
        {
            var expected = unscaled.Ask();
            var actual = ones.Ask();
            Assert.Equal(expected.Length, actual.Length);
            for (var individual = 0; individual < expected.Length; individual++)
            {
                for (var dimension = 0; dimension < Dimensions; dimension++)
                    Assert.Equal(expected[individual][dimension], actual[individual][dimension]);
            }

            var fitness = Fitness(expected.Length);
            Assert.Equal(unscaled.Tell(expected, fitness), ones.Tell(actual, fitness));
        }

        Assert.Equal(unscaled.Sigma, ones.Sigma);
        Assert.Equal(unscaled.Theta, ones.Theta);
    }

    [Fact]
    public void APerDimensionScaleWidensThatDimension()
    {
        var scale = Ones();
        scale[7] = 4f;
        var es = new EvolutionStrategy(Theta(), 0.05f, 0.05f, 64, 7, scale);
        var theta = (float[])es.Theta.Clone();

        // 不调 Tell：θ 与 σ 都不动，偏移的均方根只反映采样宽度。
        double wide = 0;
        double narrow = 0;
        for (var generation = 0; generation < 200; generation++)
        {
            foreach (var candidate in es.Ask())
            {
                wide += Math.Pow(candidate[7] - theta[7], 2);
                narrow += Math.Pow(candidate[0] - theta[0], 2);
            }
        }

        // 12800 个样本：RMS 之比 ≈ scale 之比，4 倍；区间留出统计抖动。
        Assert.InRange(Math.Sqrt(wide) / Math.Sqrt(narrow), 3.6, 4.4);
        Assert.Equal(4f, es.DimensionScale[7]);
        Assert.Equal(1f, es.DimensionScale[0]);
    }

    [Fact]
    public void TheSamplerMatchesAnIndependentBoxMullerReplay()
    {
        // "两个实例互相一致"抓不住"两处一起错"：全 1 的两份 scale 走的是同一条代码。这条把
        // 采样公式独立重写一遍（同一颗种子、同一套镜像配对），与实现逐位对照。
        var theta = Theta();
        var es = new EvolutionStrategy(theta, 0.05f, 0.05f, 8, 1_234);
        var actual = es.Ask();
        var expected = ReferenceCandidates(theta, 0.05f, 8, 1_234);

        Assert.Equal(expected.Length, actual.Length);
        for (var individual = 0; individual < expected.Length; individual++)
        {
            Assert.Equal(expected[individual].Length, actual[individual].Length);
            for (var dimension = 0; dimension < expected[individual].Length; dimension++)
                Assert.Equal(expected[individual][dimension], actual[individual][dimension]);
        }
    }

    // 参考实现：Box-Muller + 缓存第二个正态数 + 镜像配对，顺序与 `EvolutionStrategy.Ask` 逐字相同。
    private static float[][] ReferenceCandidates(float[] theta, float sigma, int population, int seed)
    {
        var random = new Random(seed);
        var spare = 0d;
        var hasSpare = false;
        double NextNormal()
        {
            if (hasSpare)
            {
                hasSpare = false;
                return spare;
            }

            var u1 = 1.0 - random.NextDouble();
            var u2 = random.NextDouble();
            var radius = Math.Sqrt(-2.0 * Math.Log(u1));
            var angle = 2.0 * Math.PI * u2;
            spare = radius * Math.Sin(angle);
            hasSpare = true;
            return radius * Math.Cos(angle);
        }

        var candidates = new float[population][];
        for (var pair = 0; pair < population / 2; pair++)
        {
            var epsilon = new float[theta.Length];
            for (var index = 0; index < epsilon.Length; index++)
                epsilon[index] = (float)(NextNormal() * sigma);
            var positive = new float[theta.Length];
            var negative = new float[theta.Length];
            for (var index = 0; index < theta.Length; index++)
            {
                positive[index] = theta[index] + epsilon[index];
                negative[index] = theta[index] - epsilon[index];
            }

            candidates[pair * 2] = positive;
            candidates[(pair * 2) + 1] = negative;
        }

        return candidates;
    }

    [Fact]
    public void TellStillMovesThetaTowardTheBetterHalfWithScale()
    {
        // 适应度只看**被缩放的第 7 维**（scale 4），所以 Tell 的步长也落在这一维上：
        // 若 Tell 里错误地又乘了一次 DimensionScale，位移会是期望值的 4 倍。这里逐位对照公式。
        var scale = Ones();
        scale[7] = 4f;
        var sigma = 0.05f;
        var lr = 0.05f;
        var population = 8;
        var es = new EvolutionStrategy(Theta(), sigma, lr, population, 5, scale);
        var thetaBefore = (float[])es.Theta.Clone();
        var candidates = es.Ask();

        var fitness = new double[candidates.Length];
        for (var index = 0; index < candidates.Length; index++)
            fitness[index] = candidates[index][7];

        var order = Enumerable.Range(0, population).OrderBy(index => fitness[index]).ToArray();
        var rank = new double[population];
        for (var position = 0; position < order.Length; position++)
            rank[order[position]] = ((double)position / (population - 1)) - 0.5;

        var expected = 0d;
        for (var individual = 0; individual < population; individual++)
        {
            var weight = rank[individual] * lr / (population * sigma);
            expected += weight * (candidates[individual][7] - thetaBefore[7]);
        }

        es.Tell(candidates, fitness);

        Assert.True(es.Theta[7] > thetaBefore[7]);
        Assert.Equal(thetaBefore[7] + expected, es.Theta[7], 5);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("zero")]
    [InlineData("negative")]
    [InlineData("nan")]
    [InlineData("infinity")]
    public void InvalidScalesThrow(string kind)
    {
        // 长度那两档必须由**全 1** 组成：填 0 的话"少一个元素"会先撞上 0 的检查，
        // 长度这条就永远没人验。
        float[] scale = kind switch
        {
            "short" => Ones()[..(Dimensions - 1)],
            "long" => [.. Ones(), 1f],
            _ => Ones(),
        };
        switch (kind)
        {
            case "zero":
                scale[2] = 0f;
                break;
            case "negative":
                scale[2] = -1f;
                break;
            case "nan":
                scale[2] = float.NaN;
                break;
            case "infinity":
                scale[2] = float.PositiveInfinity;
                break;
        }

        // 长度不符是 ArgumentException；0/负/NaN/∞ 是 ArgumentOutOfRangeException（它的子类）。
        Assert.ThrowsAny<ArgumentException>(() => new EvolutionStrategy(Theta(), 0.05f, 0.05f, 8, 1, scale));
    }
}
