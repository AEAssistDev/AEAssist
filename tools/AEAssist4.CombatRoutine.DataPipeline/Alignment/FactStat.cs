namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>读数分组的一行：样本数、中位与 5/95 分位（最近秩）、判定带内份额；空样本为 null。</summary>
public sealed record FactStat(string Label, int Samples, double? Median, double? P05, double? P95, double? Share);
