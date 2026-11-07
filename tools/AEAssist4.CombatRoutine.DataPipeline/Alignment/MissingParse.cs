namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>参考集里无法读数的一行：所在集合、报告码、场次与原因（缺缓存等），不补值。</summary>
public sealed record MissingParse(string Set, string Report, int Fight, string Reason);
