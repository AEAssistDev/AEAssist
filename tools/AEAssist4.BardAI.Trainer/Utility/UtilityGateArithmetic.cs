namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D4 的**门算术**（计划 §D4「判据」三条）：① 诱导策略达到 D0 一步改进的 ≥ 80 %；
/// ② 配对 seed 95 % 下界 &gt; 0；③ `dotUptime ≥ 95 %`。纯函数，命令与单测共用同一份。
///
/// **D0 的读数是一个常量**：计划 §D0 的状态行记的是 combined **+0.621 %**（free +0.424 / lindwurm +0.908）。
/// D4 不重测 D0；门的门槛因此写死为 `0.00621 × 0.80 = 0.004968`（+0.4968 %），不再按本次读数反推。
/// 这不是"调门"——`0.3 %` 的单轮噪声线只用于单轮比较，D4 用的是 D0 的 80 % 这条更硬的判据。
/// </summary>
internal static class UtilityGateArithmetic
{
    /// <summary>D0 的顺序贪心 combined 增益（`docs/ai-acr/readings.md` 的 D0 读数）。</summary>
    internal const double D0CombinedGain = 0.00621;

    /// <summary>D4 判据①的分母：D0 的 80 %。</summary>
    internal const double RequiredShareOfD0 = 0.80;

    /// <summary>判据①的门槛：`0.00621 × 0.80 = +0.004968`（+0.4968 %）。</summary>
    internal const double RequiredGain = D0CombinedGain * RequiredShareOfD0;

    /// <summary>判据③的 DoT 覆盖率门槛（与计划、`CeilingArithmetic.MinDotUptime` 同值）。</summary>
    internal const double MinDotUptime = 0.95;

    /// <summary>
    /// combined 相对增益：与 D0 的 `CeilingHarness.Combine` 同一个公式——
    /// `Weighted(w, arm − baseline) / Weighted(w, baseline)`，`Weighted` 就是
    /// `EpisodeSuite.Aggregate` 的 120 秒折算。逐场增益不可相加，必须先折算再加权。
    /// </summary>
    internal static double CombinedRelativeGain(
        IReadOnlyList<double> weights,
        IReadOnlyList<double> baselines,
        IReadOnlyList<double> armObjectives,
        IReadOnlyList<long> durations)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(baselines);
        ArgumentNullException.ThrowIfNull(armObjectives);
        ArgumentNullException.ThrowIfNull(durations);
        if (weights.Count != baselines.Count || weights.Count != armObjectives.Count
            || weights.Count != durations.Count)
        {
            throw new ArgumentException("weights, baselines, arm objectives and durations must have equal length.");
        }

        var gains = new double[weights.Count];
        for (var index = 0; index < weights.Count; index++)
            gains[index] = armObjectives[index] - baselines[index];
        var combinedGain = CeilingArithmetic.Weighted(weights, gains, durations);
        var combinedBaseline = CeilingArithmetic.Weighted(weights, baselines, durations);
        return combinedBaseline > 0d
            ? combinedGain / combinedBaseline
            : throw new InvalidDataException($"combined baseline damage must be positive, got {combinedBaseline:R}.");
    }

    /// <summary>三条判据的判定（纯函数）。角标与计划 §D4 一一对应。</summary>
    internal static UtilityGate Decide(
        double combinedGain,
        double pairedLower,
        double minDotUptime,
        int controlViolations,
        bool pairedEvaluated = true)
    {
        var gainPass = combinedGain >= RequiredGain;
        var pairedPass = pairedEvaluated && pairedLower > 0d;
        var dotPass = minDotUptime >= MinDotUptime;
        var violationsPass = controlViolations == 0;
        return new UtilityGate(
            gainPass && pairedPass && dotPass && violationsPass,
            gainPass,
            pairedPass,
            dotPass,
            violationsPass,
            combinedGain,
            pairedLower,
            minDotUptime,
            controlViolations,
            pairedEvaluated);
    }

    /// <summary>判据原文（打印/落盘用；不是从读数反推的）。</summary>
    internal const string Criterion =
        "combined gain >= 80% of D0's +0.621% (+0.4968%) AND paired-seed ci95 lower > 0 "
        + "AND dotUptime >= 95% AND ControlViolations = 0";
}

/// <summary>D4 门的判定结果（`Decide` 的返回值；报告与测试共用）。</summary>
internal readonly record struct UtilityGate(
    bool Pass,
    bool GainPass,
    bool PairedPass,
    bool DotUptimePass,
    bool ControlViolationsPass,
    double CombinedGain,
    double PairedLower,
    double MinDotUptime,
    int ControlViolations,
    bool PairedEvaluated = true)
{
    internal string Describe() =>
        $"{(Pass ? "PASS" : "FAIL")}: {UtilityGateArithmetic.Criterion} "
        + $"[combinedGain={CombinedGain:+0.000%;-0.000%;0.000%} "
        + $"{(GainPass ? ">=" : "<")} {UtilityGateArithmetic.RequiredGain:+0.000%;-0.000%;0.000%}, "
        + $"pairedCi95Lower="
        + (PairedEvaluated
            ? $"{PairedLower:+0.000;-0.000;0.000} {(PairedPass ? ">" : "<=")} 0, "
            : "not-evaluated (fails closed) ")
        + $"dotUptime={MinDotUptime:P2} {(DotUptimePass ? ">=" : "<")} 95.00%, "
        + $"controlViolations={ControlViolations} {(ControlViolationsPass ? "==" : "!=")} 0]";
}
