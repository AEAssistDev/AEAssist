namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>`data align` 的机读输出（`brd-facts-alignment-v1`）：每条事实一行读数，缺失参数与去重计数如实列出。</summary>
public sealed record FactAlignmentReport(
    string Schema,
    string GeneratedOn,
    string Corpus,
    IReadOnlyList<string> Sets,
    int Parses,
    int DuplicateRows,
    IReadOnlyList<MissingParse> Missing,
    long GraceMsSetting,
    IReadOnlyList<FactReading> Readings,
    string Notes);

/// <summary>参考集里无法读数的一行：所在集合、报告码、场次与原因（缺缓存等），不补值。</summary>
public sealed record MissingParse(string Set, string Report, int Fight, string Reason);
