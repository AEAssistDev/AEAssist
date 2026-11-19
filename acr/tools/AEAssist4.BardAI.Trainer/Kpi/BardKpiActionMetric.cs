namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条逐动作的 KPI 读数：父指标 id + 动作键（<see cref="BardActions.Of"/> 的 catalog key，
/// 例如 <c>empyreal-arrow</c>）+ 数值 + 单位。契约的 <c>perAction[]</c> 就是它的序列，
/// 让"合计是多少"永远能拆回"哪个技能贡献了多少"。
/// </summary>
/// <param name="Metric">父指标 id（idle-free / idle-aligned / first-use-offset / dot-* / resource-waste）。</param>
/// <param name="Action">动作 catalog key（与 <see cref="AEAssist.ACR.BardAI.Valuation.BardAction"/> 一一对应）。</param>
/// <param name="Value">该动作的读数（单位见 <paramref name="Unit"/>）。</param>
/// <param name="Unit">单位（casts/min / ms / potency/min / seconds/min / count）。</param>
public readonly record struct BardKpiActionMetric(
    string Metric,
    string Action,
    double Value,
    string Unit);

