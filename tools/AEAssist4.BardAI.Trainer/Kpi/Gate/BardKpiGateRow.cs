namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// A7 门的一行判定：场景 + 指标（或指标/动作）+ 判定粒度 + 我们 / 参考值 + 方向 + 状态 + 原因。
/// 状态是**门的状态**，不是 KPI 的 measured/untested：`pass` / `regression` / `skip` /
/// `no-reference` / `missing`。`missing` 提示人工看（例如某个动作一场都没按），不算回归。
/// </summary>
internal sealed class BardKpiGateRow
{
    /// <summary>场景名。</summary>
    public required string Scenario { get; init; }

    /// <summary>指标 id；无参照 / 合成场景的行是 `*`。</summary>
    public required string Id { get; init; }

    /// <summary>动作键（逐动作行才有）。</summary>
    public string? Action { get; init; }

    /// <summary>`metric` / `per-action` / `hard` / `none`。</summary>
    public required string Judge { get; init; }

    /// <summary>我们的读数；跳过 / 缺失时为 null。</summary>
    public double? Ours { get; init; }

    /// <summary>参考值（阈值文件里的 `R`，或硬项的固定线）；跳过 / 缺失时为 null。</summary>
    public double? R { get; init; }

    /// <summary>`lower` / `higher` / `report` / `-`。</summary>
    public required string Direction { get; init; }

    /// <summary>`pass` / `regression` / `skip` / `no-reference` / `missing`。</summary>
    public required string Status { get; init; }

    /// <summary>跳过 / 缺失的固定原因；判过的行为 null。</summary>
    public string? Reason { get; init; }
}
