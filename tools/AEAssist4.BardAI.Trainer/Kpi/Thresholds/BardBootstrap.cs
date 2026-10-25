using System.Text;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 单样本 / 两样本 bootstrap（A6）：只对**逐份 measured 值**有放回重采样，不从均值或分位数造样本。
/// 10 000 次重采样、95 % 区间、nearest-rank 取 2.5 % / 97.5 %。
///
/// 种子由**行键**派生（`fight|metric` 或 `fight|metric|action` 的 FNV-1a 64），不是顺序相关的全局随机流，
/// 所以指标行顺序变了、只跑一部分集，同一行的 CI 仍逐位相同。
/// </summary>
internal static class BardBootstrap
{
    /// <summary>重采样次数（落进 thresholds JSON 的 `bootstrap.resamples`）。</summary>
    public const int Resamples = 10_000;

    /// <summary>置信水平（落进 thresholds JSON 的 `bootstrap.level`）。</summary>
    public const double Level = 0.95;

    /// <summary>FNV-1a 64：把行键（UTF-8）折成一个种子。</summary>
    public static ulong SeedFor(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offsetBasis;
        var bytes = Encoding.UTF8.GetBytes(key);
        for (var index = 0; index < bytes.Length; index++)
        {
            hash ^= bytes[index];
            hash *= prime;
        }

        return hash;
    }

    /// <summary>一个样本均值的 95 % CI（nearest-rank 2.5 % / 97.5 %）。</summary>
    public static (double Low, double High) MeanConfidenceInterval(IReadOnlyList<double> values, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            throw new ArgumentException("bootstrap needs at least one value.", nameof(values));

        var random = new BardDeterministicRandom(seed);
        var means = new double[Resamples];
        for (var resample = 0; resample < Resamples; resample++)
        {
            var sum = 0d;
            for (var index = 0; index < values.Count; index++)
                sum += values[random.NextIndex(values.Count)];
            means[resample] = sum / values.Count;
        }

        Array.Sort(means);
        var tail = TailPercent();
        return (NearestRank(means, tail), NearestRank(means, 100d - tail));
    }

    /// <summary>两样本均值差（`left − right`）的 95 % CI，每轮两侧各自重采样。</summary>
    public static (double Low, double High) MeanDifferenceConfidenceInterval(
        IReadOnlyList<double> left,
        IReadOnlyList<double> right,
        ulong seed)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Count == 0 || right.Count == 0)
            throw new ArgumentException("bootstrap needs at least one value on both sides.");

        var random = new BardDeterministicRandom(seed);
        var differences = new double[Resamples];
        for (var resample = 0; resample < Resamples; resample++)
        {
            var leftSum = 0d;
            for (var index = 0; index < left.Count; index++)
                leftSum += left[random.NextIndex(left.Count)];
            var rightSum = 0d;
            for (var index = 0; index < right.Count; index++)
                rightSum += right[random.NextIndex(right.Count)];
            differences[resample] = (leftSum / left.Count) - (rightSum / right.Count);
        }

        Array.Sort(differences);
        var tail = TailPercent();
        return (NearestRank(differences, tail), NearestRank(differences, 100d - tail));
    }

    // 双侧区间：`level = 0.95` → 每侧 2.5 %。分位点由 `Level` 推，不硬编码——改 Level 就真的改区间。
    // 用 decimal 算：0.95 的双精度表示略大于 0.95，`(1 - 0.95) / 2 * 100` 会得到 2.5000000000000022，
    // nearest-rank 的 ceil 就多进一位（第 251 个而不是第 250 个），区间凭空变窄一格。
    private static double TailPercent() => (double)((1m - (decimal)Level) / 2m * 100m);

    // nearest-rank：rank = ceil(p/100 × n)，取第 rank 个（1 起）。
    private static double NearestRank(double[] sorted, double percent)
    {
        var rank = (int)Math.Ceiling(percent / 100d * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
