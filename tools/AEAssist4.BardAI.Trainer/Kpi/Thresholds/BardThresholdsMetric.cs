namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个副本 × 一个指标的相对门槛行（`fights[].metrics[]`）：
/// `r` 是参考侧均值（6 位）、`min` / `max` 取汇总、`ci95Low` / `ci95High` 是逐份值的 bootstrap 区间；
/// `judge` 说明 A7 该按指标比、按动作比还是不判（见 <see cref="BardThresholdsJudge"/>）。
/// `n = 0` / `n &lt; 10` / 掩码 / 不适用 / 只报时 `r` 与三个统计量全部 null——不写 0 冒充门槛。
/// </summary>
internal sealed class BardThresholdsMetric
{
    /// <summary>契约指标 id。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>方向（`higher` / `lower` / `report`）。</summary>
    public string Direction { get; init; } = string.Empty;

    /// <summary>单位（ratio / casts / count / ms / potency / seconds/min）。</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>`metric` / `per-action` / `none`。</summary>
    public string Judge { get; init; } = BardThresholdsJudge.None;

    /// <summary>参与统计的样本数（= 汇总里的 measured 数）。</summary>
    public int N { get; init; }

    /// <summary>参考值 `R`（均值，6 位）；不可用时 null。</summary>
    public double? R { get; init; }

    /// <summary>最小值（取汇总的 6 位值）。</summary>
    public double? Min { get; init; }

    /// <summary>最大值。</summary>
    public double? Max { get; init; }

    /// <summary>95 % CI 下界（bootstrap 逐份值，6 位）。</summary>
    public double? Ci95Low { get; init; }

    /// <summary>95 % CI 上界。</summary>
    public double? Ci95High { get; init; }

    /// <summary>状态：measured / insufficient-samples / masked / not-applicable / report-only。</summary>
    public string Status { get; init; } = BardThresholds.MeasuredStatus;

    /// <summary>非 measured 状态的固定原因；measured 时为 null。</summary>
    public string? Reason { get; init; }
}
