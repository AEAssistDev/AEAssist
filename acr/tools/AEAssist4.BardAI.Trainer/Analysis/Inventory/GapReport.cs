namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `artifacts/reports/inventory/gaps-report.json` 的形状：元数据 + 已排序的队列行。
/// 没有时间戳、没有随机序：同一输入两次运行必须逐字节相同，所以只放由输入决定的字段；行序由
/// <see cref="GapQueue.Sort"/> 固定，序列化用 camelCase + 缩进。
/// </summary>
internal sealed record GapReport(int Copies, int StepMs, IReadOnlyList<GapRow> Rows);
