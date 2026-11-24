namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 配对差值的 bootstrap 结果：均值 + 置信区间（区间跨 0 = "这点差异还分不出来"）。
/// `Samples` 是跑了几场，`EffectiveSamples` 是其中几种不同的场景。
/// </summary>
public readonly record struct PairedBootstrapResult(
    double Mean,
    double Lower,
    double Upper,
    int Resamples,
    int Samples,
    int EffectiveSamples)
{
    /// <summary>区间被算窄的倍数（`√(n / n_eff)`）；1 = 场景两两不同。</summary>
    public double NarrowingFactor => Math.Sqrt((double)Samples / Math.Max(1, EffectiveSamples));
}

/// <summary>
/// 配对 bootstrap：同一批 seed 上两条策略的差值重采样，给 95% 置信区间。
/// 用显式 xorshift（固定种子）而不是 `Random`：报告要可复现，重跑一次区间必须一样。
/// `n_eff &lt; n` 时重复场景被当成独立样本、区间偏窄，所以区间任何时候都要与 `n`/`n_eff` 一起报。
/// </summary>
public static class PairedStats
{
    /// <summary>对配对差值做 bootstrap。</summary>
    public static PairedBootstrapResult Bootstrap(
        IReadOnlyList<double> pairedDeltas,
        int resamples = 10_000,
        double confidence = 0.95,
        int effectiveSamples = 0)
    {
        ArgumentNullException.ThrowIfNull(pairedDeltas);
        if (pairedDeltas.Count == 0)
            throw new ArgumentException("Paired bootstrap needs at least one delta.", nameof(pairedDeltas));
        if (resamples < 100)
            throw new ArgumentOutOfRangeException(nameof(resamples), resamples, "Use at least 100 resamples.");
        if (confidence is <= 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Confidence must be in (0, 1).");

        var effective = effectiveSamples == 0 ? pairedDeltas.Count : effectiveSamples;
        if (effective < 1 || effective > pairedDeltas.Count)
            throw new ArgumentOutOfRangeException(
                nameof(effectiveSamples), effectiveSamples, "Effective samples must be in [1, sample count].");

        var means = new double[resamples];
        uint state = 0x9E37_79B9;
        for (var sample = 0; sample < resamples; sample++)
        {
            var sum = 0d;
            for (var pick = 0; pick < pairedDeltas.Count; pick++)
                sum += pairedDeltas[Next(ref state) % pairedDeltas.Count];
            means[sample] = sum / pairedDeltas.Count;
        }

        var mean = 0d;
        foreach (var delta in pairedDeltas)
            mean += delta;
        mean /= pairedDeltas.Count;

        Array.Sort(means);
        var tail = (1 - confidence) / 2;
        var lower = means[(int)Math.Floor(tail * (resamples - 1))];
        var upper = means[(int)Math.Ceiling((1 - tail) * (resamples - 1))];

        // 设计效应修正：按偏窄倍数把半宽拉回去——不是"更准的估计"，是不让区间假装比实际更窄；
        // 已知效应时会变保守（把真的赢判成分不出来），那正是这条尺子该有的偏向。
        var narrowing = Math.Sqrt((double)pairedDeltas.Count / effective);
        if (narrowing > 1)
        {
            lower = mean - ((mean - lower) * narrowing);
            upper = mean + ((upper - mean) * narrowing);
        }

        return new PairedBootstrapResult(mean, lower, upper, resamples, pairedDeltas.Count, effective);
    }

    // xorshift32：固定种子、与 BCL 实现无关；只在 [0, int.MaxValue) 里取值。
    private static int Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (int)(state & 0x7FFF_FFFF);
    }
}
