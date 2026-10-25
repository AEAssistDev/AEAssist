namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个副本 × 一个指标 × 一个动作的相对门槛行（`fights[].perAction[]`）。
/// 与指标行同一套 `r` / `min` / `max` / CI 口径；`judge` 由父指标的粒度决定，且
/// <see cref="BardThresholdsJudge.IncomparableActions"/> 里的动作即使有读数也降成 `none`
/// （共用复唱组 + 诗心加速让两侧不是同一个量），原因写在 <see cref="Reason"/>。
/// </summary>
internal sealed class BardThresholdsAction
{
    /// <summary>父指标 id。</summary>
    public string Metric { get; init; } = string.Empty;

    /// <summary>动作键（`BardActions` 的 `Key`）。</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>方向（与父指标同一套）。</summary>
    public string Direction { get; init; } = string.Empty;

    /// <summary>
    /// 单位取**该动作行自己的**单位，不一定等于父指标：`first-use-offset` 指标行是 `count`（违规次数），
    /// 逐动作行是 `ms`（首发偏移毫秒）。其余指标两者一致。
    /// </summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>`per-action` / `none`。</summary>
    public string Judge { get; init; } = BardThresholdsJudge.None;

    /// <summary>样本数。</summary>
    public int N { get; init; }

    /// <summary>参考值 `R`（均值，6 位）；样本不足时 null。</summary>
    public double? R { get; init; }

    /// <summary>最小值。</summary>
    public double? Min { get; init; }

    /// <summary>最大值。</summary>
    public double? Max { get; init; }

    /// <summary>95 % CI 下界。</summary>
    public double? Ci95Low { get; init; }

    /// <summary>95 % CI 上界。</summary>
    public double? Ci95High { get; init; }

    /// <summary>状态：measured / insufficient-samples。</summary>
    public string Status { get; init; } = BardThresholds.MeasuredStatus;

    /// <summary>不可比动作的固定原因（判 `none` 仍保留读数时写）；其余为 null。</summary>
    public string? Reason { get; init; }
}
