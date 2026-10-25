namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个最小但认真的 ES：镜像采样 + 秩塑形（OpenAI-ES 那一档），不引入 CMA-ES 的协方差矩阵。
///
/// 为什么 ES 而不是梯度法：策略在"选哪个动作"上是不可导的 argmax，而模拟器是**确定性**的，
/// 有限差分梯度会被 argmax 的平台切成 0；ES 直接在参数空间采样、按 episode 结果排序，
/// 不需要对环境求导。参数 ≈ 280 维，种群 24 在编码本上是够的。
/// </summary>
public sealed class EvolutionStrategy
{
    private readonly Random _random;
    private double _spareNormal;
    private bool _hasSpare;

    // 每维步长（P2 白化）：长度恒为 Theta.Length，未给时全 1（`x * 1f` 是精确恒等，
    // 所以"不给 scale"与 P2 之前的采样逐位相同）。
    private readonly float[] _dimensionScale;

    /// <summary>构造。`dimensionScale` 为空 = 各向同性（P2 之前的行为）。</summary>
    public EvolutionStrategy(float[] theta, float sigma, float learningRate, int population, int seed,
        float[]? dimensionScale = null)
    {
        if (population < 2 || population % 2 != 0)
            throw new ArgumentOutOfRangeException(nameof(population), "Population must be even and at least 2.");
        Theta = (float[])theta.Clone();
        Sigma = sigma;
        LearningRate = learningRate;
        Population = population;
        _random = new Random(seed);
        _dimensionScale = dimensionScale is null ? Ones(theta.Length) : Validated(dimensionScale, theta.Length);
    }

    // 坏 scale 当场抛：长度不对是调用方的 bug，0/负/NaN/∞ 会让某一维要么不动、要么一步跨到无穷。
    private static float[] Validated(float[] dimensionScale, int dimensions)
    {
        if (dimensionScale.Length != dimensions)
            throw new ArgumentException(
                $"dimensionScale has {dimensionScale.Length} entries; expected {dimensions}.", nameof(dimensionScale));
        for (var index = 0; index < dimensionScale.Length; index++)
        {
            if (!float.IsFinite(dimensionScale[index]) || dimensionScale[index] <= 0f)
                throw new ArgumentOutOfRangeException(nameof(dimensionScale),
                    $"dimensionScale[{index}] = {dimensionScale[index]} must be finite and positive.");
        }

        return (float[])dimensionScale.Clone();
    }

    // 未给 scale 时的全 1（报告要打印 min/median/max，所以不能返回 null）。
    private static float[] Ones(int dimensions)
    {
        var ones = new float[dimensions];
        Array.Fill(ones, 1f);
        return ones;
    }

    /// <summary>当前均值。</summary>
    public float[] Theta { get; }

    /// <summary>当前步长。</summary>
    public float Sigma { get; private set; }

    /// <summary>学习率。</summary>
    public float LearningRate { get; }

    /// <summary>每代个体数（偶数）。</summary>
    public int Population { get; }

    /// <summary>
    /// 每维步长（只读）。各维权重对目标的实际推动力差几个数量级，采样预算按它分配；
    /// 未给时全 1，报告可以照常打印 min/median/max。
    /// </summary>
    public IReadOnlyList<float> DimensionScale => _dimensionScale;

    /// <summary>产生一代候选：返回 [population][dim]，偶数下标是 +ε、奇数下标是它的镜像 -ε。</summary>
    public float[][] Ask()
    {
        var candidates = new float[Population][];
        var half = Population / 2;
        for (var pair = 0; pair < half; pair++)
        {
            var epsilon = new float[Theta.Length];
            for (var index = 0; index < epsilon.Length; index++)
                epsilon[index] = (float)(NextNormal() * Sigma * _dimensionScale[index]);
            var positive = new float[Theta.Length];
            var negative = new float[Theta.Length];
            for (var index = 0; index < Theta.Length; index++)
            {
                positive[index] = Theta[index] + epsilon[index];
                negative[index] = Theta[index] - epsilon[index];
            }

            candidates[pair * 2] = positive;
            candidates[(pair * 2) + 1] = negative;
        }

        return candidates;
    }

    /// <summary>按适应度更新均值；返回本代最好适应度。</summary>
    public double Tell(float[][] candidates, double[] fitness)
    {
        if (candidates.Length != Population || fitness.Length != Population)
            throw new ArgumentException("Population size mismatch.");

        // 秩塑形：只用名次，不用原始尺度。诗人的威力在 2 万上下，直接用数值会让一次大爆发吃掉整代的更新。
        var order = Enumerable.Range(0, Population).OrderBy(index => fitness[index]).ToArray();
        var rank = new double[Population];
        for (var position = 0; position < order.Length; position++)
            rank[order[position]] = ((double)position / (Population - 1)) - 0.5;

        var scale = LearningRate / (Population * Sigma);
        // `candidate - Theta` 已经是**未缩放**的参数差（Ask 把 scale 乘进了 ε），所以这里不乘
        // DimensionScale：白化只改"往哪一维多投采样"，不改更新公式在参数空间里的量纲。
        var delta = new float[Theta.Length];
        for (var individual = 0; individual < Population; individual++)
        {
            var weight = rank[individual] * scale;
            if (weight == 0)
                continue;
            var candidate = candidates[individual];
            for (var index = 0; index < delta.Length; index++)
                delta[index] += (float)(weight * (candidate[index] - Theta[index]));
        }

        for (var index = 0; index < Theta.Length; index++)
            Theta[index] += delta[index];

        // 步长退火：前期允许跨意图切换，后期只做细调。
        Sigma = MathF.Max(0.002f, Sigma * 0.995f);
        return fitness[order[^1]];
    }

    private double NextNormal()
    {
        if (_hasSpare)
        {
            _hasSpare = false;
            return _spareNormal;
        }

        var u1 = 1.0 - _random.NextDouble();
        var u2 = _random.NextDouble();
        var radius = Math.Sqrt(-2.0 * Math.Log(u1));
        var angle = 2.0 * Math.PI * u2;
        _spareNormal = radius * Math.Sin(angle);
        _hasSpare = true;
        return radius * Math.Cos(angle);
    }
}
