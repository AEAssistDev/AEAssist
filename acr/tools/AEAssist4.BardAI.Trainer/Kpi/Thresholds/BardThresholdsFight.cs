namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个副本的一份门槛（`fights[]`）：副本 id、参考集名、样本数（= 该集出报告的 parse 数）、
/// 副本级状态与逐指标 / 逐动作行。副本级 `n &lt; 10` 时整份标 `insufficient-samples`。
/// </summary>
internal sealed class BardThresholdsFight
{
    /// <summary>副本 id（`lindwurm` / `m1s` / `m2s`，来自 `--fight-map`）。</summary>
    public string Fight { get; init; } = string.Empty;

    /// <summary>参考集名（`reference` / `reference-101` / `reference-102`）。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>样本数（该参考集 measured 的 parse 数）。</summary>
    public int Samples { get; init; }

    /// <summary>副本级状态：`measured` 或 `insufficient-samples`。</summary>
    public string Status { get; init; } = BardThresholds.MeasuredStatus;

    /// <summary>逐指标行（顺序 = 契约指标顺序）。</summary>
    public IReadOnlyList<BardThresholdsMetric> Metrics { get; init; } = [];

    /// <summary>逐指标 × 逐动作行（顺序 = 指标顺序、动作键 ordinal）。</summary>
    public IReadOnlyList<BardThresholdsAction> PerAction { get; init; } = [];
}
