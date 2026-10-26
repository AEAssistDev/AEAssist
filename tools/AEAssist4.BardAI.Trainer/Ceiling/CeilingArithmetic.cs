namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D0 的**纯算术**：决策点抽样、120 秒折算、门判定。不建世界、不读策略；`ceiling` 命令与测试都走这里，
/// 所以"增益怎么加、分母是谁、子样怎么选"只有一份实现。
///
/// 120 秒折算**复用 `EpisodeSuite.Aggregate` 的公式**（不是调那个函数——它收的是 `EpisodeResult`，
/// 这里收的是增益 / 基线这类标量）：
/// <c>Σ w_i · v_i · (120000 / duration_i) / Σ w_i</c>；权重表就是 `EpisodeScenarios.Selection()` 的
/// 权重（free 2.0、lindwurm 1.5），与 `eval --suite=selection` 同一把尺子。
/// </summary>
internal static class CeilingArithmetic
{
    /// <summary>折算视界（与 <see cref="EpisodeSuite.ReferenceDurationMs"/> 同一个值）。</summary>
    internal const int ReferenceDurationMs = EpisodeSuite.ReferenceDurationMs;

    /// <summary>D0 的增益门（计划写死的 0.3 %）。</summary>
    internal const double MinGain = 0.003;

    /// <summary>DoT 覆盖率门（计划写死的 95 %）。</summary>
    internal const double MinDotUptime = 0.95;

    /// <summary>
    /// 子样步长：`fraction = 0.25` → 每 4 个决策点取 1 个（索引 0、4、8…）。
    /// 用"每隔 stride 个取一个"而不是伪随机：同一个决策集在任何机器、任何 worker 数下都取同一批点。
    /// 0 &lt; fraction ≤ 1；stride = round(1/fraction)，至少 1。
    /// </summary>
    internal static int SubsampleStride(double fraction)
    {
        if (!(fraction > 0d) || fraction > 1d)
            throw new ArgumentOutOfRangeException(nameof(fraction), fraction, "Subsample fraction must be in (0, 1].");
        return Math.Max(1, (int)Math.Round(1d / fraction, MidpointRounding.AwayFromZero));
    }

    /// <summary>子样索引（升序）：`index % stride == 0`。</summary>
    internal static int[] SubsampleIndices(int count, double fraction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var stride = SubsampleStride(fraction);
        var indices = new List<int>((count + stride - 1) / stride);
        for (var index = 0; index < count; index += stride)
            indices.Add(index);
        return [.. indices];
    }

    /// <summary>一条标量的 120 秒折算权重：`120000 / durationMs`。</summary>
    internal static double Horizon(long durationMs) => ReferenceDurationMs / (double)Math.Max(1, durationMs);

    /// <summary>
    /// 与 `EpisodeSuite.Aggregate` 同形的归一化：`Σ w_i · v_i · h_i / Σ w_i`。
    /// 四条输入必须等长；权重和必须为正。
    /// </summary>
    internal static double Weighted(
        IReadOnlyList<double> weights,
        IReadOnlyList<double> values,
        IReadOnlyList<long> durations)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(durations);
        if (weights.Count != values.Count || weights.Count != durations.Count)
            throw new ArgumentException("weights, values and durations must have the same length.");

        var numerator = 0d;
        var denominator = 0d;
        for (var index = 0; index < weights.Count; index++)
        {
            numerator += weights[index] * values[index] * Horizon(durations[index]);
            denominator += weights[index];
        }

        if (denominator <= 0d)
            throw new ArgumentException("weights must sum to a positive value.", nameof(weights));
        return numerator / denominator;
    }

    /// <summary>相对增益 = 绝对增益 / 基线伤害；基线 ≤ 0 时不可计算（返回 null，不补 0）。</summary>
    internal static double? Relative(double gain, double baselineDamage) =>
        baselineDamage > 0d ? gain / baselineDamage : null;

    /// <summary>
    /// 门的判定（纯函数）：**combined D0 ≥ +0.3 % 且 dotUptime ≥ 95 % 且 ControlViolations = 0**。
    /// DoT 读数取两场里**较差**的那一场（门要求"dotUptime ≥ 95 %"，不是"平均 ≥ 95 %"）；
    /// 违规数取所有跑批（基线 + 所有候选续跑）里的最大值。
    /// </summary>
    internal static CeilingGate Decide(double combinedD0Gain, double minDotUptime, int controlViolations)
    {
        var gainPass = combinedD0Gain >= MinGain;
        var dotPass = minDotUptime >= MinDotUptime;
        var violationsPass = controlViolations == 0;
        return new CeilingGate(
            gainPass && dotPass && violationsPass,
            gainPass,
            dotPass,
            violationsPass,
            combinedD0Gain,
            minDotUptime,
            controlViolations);
    }
}

/// <summary>D0 门的判定结果（`Decide` 的返回值；报告与测试共用）。</summary>
internal readonly record struct CeilingGate(
    bool Pass,
    bool GainPass,
    bool DotUptimePass,
    bool ControlViolationsPass,
    double CombinedD0Gain,
    double MinDotUptime,
    int ControlViolations)
{
    /// <summary>计划的判据原文（打印用；不是从当前读数反推的）。</summary>
    internal const string Criterion =
        "combined d0Gain >= +0.3% AND dotUptime >= 95% AND ControlViolations = 0";

    /// <summary>一行判定说明，逐项给出读数与是否过门。</summary>
    internal string Describe() =>
        $"{(Pass ? "PASS" : "FAIL")}: {Criterion} "
        + $"[d0Gain={CombinedD0Gain:+0.000%;-0.000%;0.000%} {(GainPass ? ">=" : "<")} +0.300%, "
        + $"dotUptime={MinDotUptime:P2} {(DotUptimePass ? ">=" : "<")} 95.00%, "
        + $"controlViolations={ControlViolations} {(ControlViolationsPass ? "==" : "!=")} 0]";
}
