namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 配对差值的 bootstrap 结果：均值 + 置信区间（区间跨 0 = "这点差异还分不出来"）。
/// `Samples` 是跑了几场，`EffectiveSamples` 是其中**几种不同的场景**——
/// 后者小于前者时，bootstrap 把重复场景当了独立样本，区间偏窄约 <see cref="NarrowingFactor"/> 倍。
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
/// 配对 bootstrap：同一批 seed 上两条策略的**差值**重采样，给 95% 置信区间。
/// 用显式 xorshift（固定种子）而不是 `Random`：报告要可复现，重跑一次区间必须一样。
/// <para>
/// **`n_eff` 是这条尺子的命门**：2026-10-25 复核时 `EpisodeScenarios.ForSeed` 只有 8 个格子，
/// 40 个 seed 只给出 13 个不同读数，bootstrap 把重复场景当独立样本、把区间算窄约 1.75 倍。
/// 修法见 `tools/AEAssist4.BardAI.Trainer/AGENTS.md` 的 P0.1（去别名），那之后 40 个 seed
/// 给出 35 个不同读数。**区间任何时候都必须与 `n`/`n_eff` 一起报**，只报区间等于不知道它有多窄。
/// </para>
/// </summary>
public static class PairedStats
{
    /// <summary>对配对差值做 bootstrap。</summary>
    /// <param name="pairedDeltas">同一 seed 上"新策略 − 基线"的分数差。</param>
    /// <param name="resamples">重采样次数（默认 10000）。</param>
    /// <param name="confidence">置信水平（默认 0.95）。</param>
    /// <param name="effectiveSamples">去重后的场景数；0 = 不知道，按样本数算（会低估区间宽度）。</param>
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

        // **设计效应修正**：`n_eff < n` 时重采样把"同一道题"当成了独立样本，区间偏窄 `√(n/n_eff)` 倍。
        // 这里按同一倍数把半宽拉回去——不是"更准的估计"，是不让区间假装比实际更窄。
        // 已知效应时会因此变保守（把真的赢判成分不出来），那正是这条尺子该有的偏向。
        var narrowing = Math.Sqrt((double)pairedDeltas.Count / effective);
        if (narrowing > 1)
        {
            lower = mean - ((mean - lower) * narrowing);
            upper = mean + ((upper - mean) * narrowing);
        }

        return new PairedBootstrapResult(mean, lower, upper, resamples, pairedDeltas.Count, effective);
    }

    // xorshift32：固定种子、与 BCL 实现无关。`Next` 只在 [0, int.MaxValue) 里取值。
    private static int Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (int)(state & 0x7FFF_FFFF);
    }
}
