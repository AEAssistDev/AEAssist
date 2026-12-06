using System.Runtime.ExceptionServices;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 标准 (μ/μ_w, λ)-CMA-ES，只跑连续维，可复现：同一个 seed 同一条命令，两次运行逐点相同。
///
/// 确定性来自三点：采样只在主线程用 <see cref="BardDeterministicRandom"/>（SplitMix64）按序生成、不读墙钟、
/// 候选评估按索引回写预分配数组后主线程排序与更新；候选与选择的排序都带下标做次序键，同分不会随机翻面。
/// λ 默认 100（一代 100 次评估），μ = λ/2。
///
/// 坐标一律归一化到 [0,1]：调用方把 <see cref="SearchKnobs.Range"/> 的整数区间映射进来，
/// 采样后钳位、交回时再按区间反算并取整，这样 σ 的量纲与旋钮的实际量纲无关。
/// 离散基因不在这里：离散维由调用方固定在当前最优值上。
/// </summary>
internal sealed class CmaEsOptimizer
{
    /// <summary>默认种群大小：一代正好 100 次评估。</summary>
    public const int DefaultLambda = 100;

    private const double DefaultSigma = 0.25;
    private const double MinimumEigenvalue = 1e-12;
    private const double TwoPi = 2.0 * Math.PI;

    private readonly int _dimensions;
    private readonly int _lambda;
    private readonly int _mu;
    private readonly double[] _weights;
    private readonly double _muEffective;
    private readonly double[] _mean;
    private readonly double[] _covariance;
    private readonly double[] _pathSigma;
    private readonly double[] _pathC;
    private readonly double _cc;
    private readonly double _cs;
    private readonly double _c1;
    private readonly double _cMu;
    private readonly double _damps;
    private readonly double _chiN;
    private readonly BardDeterministicRandom _random;
    private double _sigma;
    private int _evaluations;

    /// <summary>造一个优化器：初值放在 <paramref name="initial"/>（归一化坐标），初始步长 <paramref name="sigma"/>。</summary>
    /// <param name="dimensions">连续维数（≥1）。</param>
    /// <param name="initial">初值，长度必须等于维数，取值应在 [0,1]。</param>
    /// <param name="seed">随机种子：决定整个采样序列。</param>
    /// <param name="lambda">种群大小，默认 <see cref="DefaultLambda"/>。</param>
    /// <param name="sigma">初始步长（归一化坐标下的标准差）。</param>
    public CmaEsOptimizer(
        int dimensions,
        IReadOnlyList<double> initial,
        ulong seed,
        int lambda = DefaultLambda,
        double sigma = DefaultSigma)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(lambda, 2);
        ArgumentNullException.ThrowIfNull(initial);
        if (initial.Count != dimensions)
        {
            throw new ArgumentException(
                $"initial point has {initial.Count} coordinates, expected {dimensions}",
                nameof(initial));
        }

        if (!(sigma > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(sigma), sigma, "sigma must be positive");
        }

        _dimensions = dimensions;
        _lambda = lambda;
        _mu = lambda / 2;
        _sigma = sigma;
        _random = new BardDeterministicRandom(seed);

        _weights = new double[_mu];
        var sum = 0.0;
        for (var i = 0; i < _mu; i++)
        {
            _weights[i] = Math.Log(_mu + 0.5) - Math.Log(i + 1);
            sum += _weights[i];
        }

        var squareSum = 0.0;
        for (var i = 0; i < _mu; i++)
        {
            _weights[i] /= sum;
            squareSum += _weights[i] * _weights[i];
        }

        _muEffective = 1.0 / squareSum;
        _cc = (4.0 + _muEffective / dimensions) / (dimensions + 4.0 + 2.0 * _muEffective / dimensions);
        _cs = (_muEffective + 2.0) / (dimensions + _muEffective + 5.0);
        _c1 = 2.0 / ((dimensions + 1.3) * (dimensions + 1.3) + _muEffective);
        _cMu = Math.Min(
            1.0 - _c1,
            2.0 * (_muEffective - 2.0 + 1.0 / _muEffective) / ((dimensions + 2.0) * (dimensions + 2.0) + _muEffective));
        _damps = 1.0 + 2.0 * Math.Max(0.0, Math.Sqrt((_muEffective - 1.0) / (dimensions + 1.0)) - 1.0) + _cs;
        _chiN = Math.Sqrt(dimensions) * (1.0 - 1.0 / (4.0 * dimensions) + 1.0 / (21.0 * dimensions * dimensions));

        _mean = new double[dimensions];
        for (var i = 0; i < dimensions; i++)
        {
            _mean[i] = Math.Clamp(initial[i], 0.0, 1.0);
        }

        _covariance = new double[dimensions * dimensions];
        for (var i = 0; i < dimensions; i++)
        {
            _covariance[i * dimensions + i] = 1.0;
        }

        _pathSigma = new double[dimensions];
        _pathC = new double[dimensions];
    }

    /// <summary>连续维数。</summary>
    public int Dimensions => _dimensions;

    /// <summary>跑若干代；<paramref name="fitness"/> 越大越好，<paramref name="observe"/> 每代收一次账。</summary>
    /// <param name="generations">代数（≥1）。</param>
    /// <param name="fitness">评估一个归一化坐标点，返回越大越好的分数（并发调用时需无共享可变状态）。</param>
    /// <param name="observe">每代结束时的账目回调（可选）。</param>
    /// <param name="threads">候选级并行度（≤1 串行；&gt;1 时按索引回写 <c>scores[i]</c>，结果逐位等价）。</param>
    public CmaEsRun Run(
        int generations,
        Func<IReadOnlyList<double>, double> fitness,
        Action<CmaEsGeneration>? observe = null,
        int threads = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(generations, 1);
        ArgumentNullException.ThrowIfNull(fitness);
        _evaluations = 0;

        var bestPoint = (double[])_mean.Clone();
        var bestScore = double.NegativeInfinity;
        var completed = 0;
        var degree = Math.Min(Math.Max(1, threads), _lambda);
        while (completed < generations)
        {
            var candidates = Sample();
            var scores = new double[_lambda];
            if (degree <= 1)
            {
                for (var i = 0; i < _lambda; i++)
                    scores[i] = fitness(candidates[i]);
            }
            else
            {
                try
                {
                    Parallel.For(
                        0,
                        _lambda,
                        new ParallelOptions { MaxDegreeOfParallelism = degree },
                        i => scores[i] = fitness(candidates[i]));
                }
                catch (AggregateException aggregate)
                {
                    ExceptionDispatchInfo.Capture(aggregate.InnerExceptions[0]).Throw();
                }
            }

            _evaluations += _lambda;

            // 越大越好：按分数降序取前 μ 个，同分用下标做次序键（OrderBy 是稳定排序）。
            var order = Enumerable.Range(0, _lambda)
                .OrderByDescending(i => scores[i])
                .ThenBy(i => i)
                .ToArray();

            var generationBestIndex = order[0];
            if (scores[generationBestIndex] > bestScore)
            {
                bestScore = scores[generationBestIndex];
                bestPoint = candidates[generationBestIndex];
            }

            observe?.Invoke(new CmaEsGeneration(
                completed,
                _lambda,
                scores[generationBestIndex],
                Mean(scores),
                Stdev(scores),
                candidates[generationBestIndex]));

            Update(candidates, order, completed);
            completed++;
        }

        return new CmaEsRun(bestPoint, bestScore, completed, _evaluations);
    }

    private double[][] Sample()
    {
        var n = _dimensions;
        var factor = Cholesky(_covariance, n);
        var samples = new double[_lambda][];
        for (var k = 0; k < _lambda; k++)
        {
            var z = new double[n];
            for (var i = 0; i < n; i++)
            {
                z[i] = NextGaussian();
            }

            var point = new double[n];
            for (var i = 0; i < n; i++)
            {
                var sum = 0.0;
                for (var j = 0; j <= i; j++)
                {
                    sum += factor[i * n + j] * z[j];
                }

                point[i] = Math.Clamp(_mean[i] + _sigma * sum, 0.0, 1.0);
            }

            samples[k] = point;
        }

        return samples;
    }

    private void Update(double[][] candidates, int[] order, int generation)
    {
        var n = _dimensions;
        var oldMean = (double[])_mean.Clone();
        Array.Clear(_mean);
        for (var k = 0; k < _mu; k++)
        {
            var weight = _weights[k];
            var point = candidates[order[k]];
            for (var i = 0; i < n; i++)
            {
                _mean[i] += weight * point[i];
            }
        }

        var step = new double[n];
        for (var i = 0; i < n; i++)
        {
            step[i] = (_mean[i] - oldMean[i]) / _sigma;
        }

        var factor = Cholesky(_covariance, n);
        var inverseStep = Solve(factor, step, n);
        var stepNorm = Math.Sqrt(Math.Max(0.0, Dot(step, inverseStep)));

        var sigmaCoefficient = Math.Sqrt(_cs * (2.0 - _cs) * _muEffective);
        for (var i = 0; i < n; i++)
        {
            _pathSigma[i] = (1.0 - _cs) * _pathSigma[i] + sigmaCoefficient * inverseStep[i];
        }

        var pathNorm = Norm(_pathSigma);
        var pathScale = Math.Sqrt(1.0 - Math.Pow(1.0 - _cs, 2.0 * (generation + 1)));
        var hSigma = pathNorm / pathScale < 1.4 + 2.0 / (n + 1.0) ? 1.0 : 0.0;

        var covCoefficient = Math.Sqrt(_cc * (2.0 - _cc) * _muEffective);
        for (var i = 0; i < n; i++)
        {
            _pathC[i] = (1.0 - _cc) * _pathC[i] + hSigma * covCoefficient * step[i];
        }

        var next = new double[n * n];
        var decay = 1.0 - _c1 - _cMu;
        var rankOneBoost = (1.0 - hSigma) * _cc * (2.0 - _cc);
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var index = i * n + j;
                next[index] = decay * _covariance[index]
                    + _c1 * (_pathC[i] * _pathC[j] + rankOneBoost * _covariance[index]);
            }
        }

        for (var k = 0; k < _mu; k++)
        {
            var weight = _weights[k];
            var point = candidates[order[k]];
            var delta = new double[n];
            for (var i = 0; i < n; i++)
            {
                delta[i] = (point[i] - oldMean[i]) / _sigma;
            }

            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    next[i * n + j] += _cMu * weight * delta[i] * delta[j];
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < i; j++)
            {
                var symmetric = 0.5 * (next[i * n + j] + next[j * n + i]);
                next[i * n + j] = symmetric;
                next[j * n + i] = symmetric;
            }
        }

        for (var i = 0; i < n; i++)
        {
            if (next[i * n + i] < MinimumEigenvalue)
            {
                next[i * n + i] = MinimumEigenvalue;
            }
        }

        Array.Copy(next, _covariance, next.Length);

        _sigma = Math.Clamp(_sigma * Math.Exp((_cs / _damps) * (pathNorm / _chiN - 1.0)), 1e-8, 1e3);
    }

    /// <summary>Box–Muller，用 <see cref="BardDeterministicRandom"/> 的两个均匀数换一个标准正态。</summary>
    private double NextGaussian()
    {
        var u1 = NextUnit();
        var u2 = NextUnit();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(TwoPi * u2);
    }

    /// <summary>53 位均匀数，落在 (0,1]（避开 log 0）。</summary>
    private double NextUnit()
    {
        var value = (_random.NextUInt64() >> 11) + 1;
        return value * (1.0 / 9007199254740992.0);
    }

    /// <summary>下三角 Cholesky 分解（行主序 n×n），对角做正则化以容忍数值退化。</summary>
    private static double[] Cholesky(double[] matrix, int n)
    {
        var factor = new double[n * n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                var sum = matrix[i * n + j];
                for (var k = 0; k < j; k++)
                {
                    sum -= factor[i * n + k] * factor[j * n + k];
                }

                factor[i * n + j] = i == j
                    ? Math.Sqrt(Math.Max(sum, MinimumEigenvalue))
                    : sum / factor[j * n + j];
            }
        }

        return factor;
    }

    /// <summary>用 Cholesky 因子解 <c>A Aᵀ x = b</c>（先前代后回代）。</summary>
    private static double[] Solve(double[] factor, double[] right, int n)
    {
        var forward = new double[n];
        for (var i = 0; i < n; i++)
        {
            var sum = right[i];
            for (var k = 0; k < i; k++)
            {
                sum -= factor[i * n + k] * forward[k];
            }

            forward[i] = sum / factor[i * n + i];
        }

        var result = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var sum = forward[i];
            for (var k = i + 1; k < n; k++)
            {
                sum -= factor[k * n + i] * result[k];
            }

            result[i] = sum / factor[i * n + i];
        }

        return result;
    }

    private static double Dot(double[] left, double[] right)
    {
        var sum = 0.0;
        for (var i = 0; i < left.Length; i++)
        {
            sum += left[i] * right[i];
        }

        return sum;
    }

    private static double Norm(double[] values) => Math.Sqrt(Dot(values, values));

    private static double Mean(double[] values)
    {
        var sum = 0.0;
        foreach (var value in values)
        {
            sum += value;
        }

        return sum / values.Length;
    }

    private static double Stdev(double[] values)
    {
        var mean = Mean(values);
        var sum = 0.0;
        foreach (var value in values)
        {
            var delta = value - mean;
            sum += delta * delta;
        }

        return Math.Sqrt(sum / values.Length);
    }
}
