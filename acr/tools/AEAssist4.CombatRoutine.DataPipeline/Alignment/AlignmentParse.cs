namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>一条参考 parse 的对齐输入：窗口（meta 的 startTime/endTime，毫秒绝对时刻）、参考集那一行的诗人 actor id 与事件；读数模块不碰文件系统。</summary>
public sealed record AlignmentParse(
    string ReportCode,
    int FightId,
    long StartTime,
    long EndTime,
    int BardActorId,
    IReadOnlyList<AlignmentEvent> Events);
