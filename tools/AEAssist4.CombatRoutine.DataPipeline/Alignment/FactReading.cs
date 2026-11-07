namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>一条事实的读数：主张、设定值、样本数、分组统计、与设定值的偏差、结论（对齐 / 偏差 / 无法判定）与备注。</summary>
public sealed record FactReading(
    string Id,
    string Claim,
    double? SetValue,
    string Unit,
    int Samples,
    IReadOnlyList<FactStat> Stats,
    double? Deviation,
    string Verdict,
    string Notes);
