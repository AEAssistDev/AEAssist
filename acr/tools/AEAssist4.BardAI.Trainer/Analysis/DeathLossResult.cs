namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze death-loss` 的一次完整结果：逐格读数、分组、全部条目与 top 表。top 只是排序后的前 N 条；
/// 排序键带格名与类别、不依赖字典遍历顺序，重复运行 JSON 逐位相同。
/// </summary>
internal sealed record DeathLossResult(
    string CommandLine,
    string Opener,
    IReadOnlyList<DeathLossCell> Cells,
    IReadOnlyList<DeathLossGroup> Groups,
    IReadOnlyList<DeathLossEntry> Entries,
    IReadOnlyList<DeathLossEntry> Top);
