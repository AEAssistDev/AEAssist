namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `artifacts/reports/inventory/gaps-report.json` 的形状：元数据 + 已排序的队列行。
///
/// <para>
/// <b>没有时间戳、没有随机序</b>：同一输入两次运行必须逐字节相同（除 <c>--out</c> 指向不同文件外），
/// 所以这里只放"由输入决定"的字段。行序由 <see cref="GapQueue.Sort"/> 固定，
/// 序列化用 camelCase + 缩进，数字一律原生不变长。
/// </para>
/// </summary>
internal sealed record GapReport(int Copies, int StepMs, IReadOnlyList<GapRow> Rows);
