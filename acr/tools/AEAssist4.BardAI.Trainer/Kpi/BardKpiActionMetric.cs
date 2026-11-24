namespace AEAssist4.BardAI.Trainer;

/// <summary>一条逐动作的 KPI 读数：父指标 id + 动作 catalog key + 数值 + 单位；契约的 <c>perAction[]</c> 是它的序列。</summary>
/// <param name="Metric">父指标 id（idle-free / idle-aligned / first-use-offset / dot-* / resource-waste）。</param>
/// <param name="Action">动作 catalog key（与 <see cref="AEAssist.ACR.BardAI.Valuation.BardAction"/> 一一对应）。</param>
/// <param name="Value">该动作的读数（单位见 <paramref name="Unit"/>）。</param>
/// <param name="Unit">单位（casts/min / ms / potency/min / seconds/min / count）。</param>
public readonly record struct BardKpiActionMetric(
    string Metric,
    string Action,
    double Value,
    string Unit);
