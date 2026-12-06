namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>一份 v2 缓存 parse 的输入：meta 的窗口 + 已读入内存的事件行或流式事件路径；分析器优先流式读取 <see cref="EventsPath"/>，测试可直接传入内存行。</summary>
public sealed record FactsParseInput(
    string ReportCode,
    int FightId,
    long StartTime,
    long EndTime,
    int BardActorId,
    IReadOnlyList<string> EventLines)
{
    /// <summary>可选的 `events.jsonl` 文件路径；非空时分析器直接流式读取，避免 `File.ReadAllLines` 的 LOH 分配。</summary>
    public string? EventsPath { get; init; }
}
