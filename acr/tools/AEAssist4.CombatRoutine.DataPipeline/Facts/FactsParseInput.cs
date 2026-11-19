namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>
/// 一份 v2 缓存 parse 的输入：meta 的窗口 + 已读入内存的事件行。
/// 分析器不碰文件系统，测试可以只构造这个值。
/// </summary>
public sealed record FactsParseInput(
    string ReportCode,
    int FightId,
    long StartTime,
    long EndTime,
    int BardActorId,
    IReadOnlyList<string> EventLines);
