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
