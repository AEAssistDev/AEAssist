namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze death-loss` 的一次完整结果：逐格读数、分组、全部条目与 top 表。
///
/// <para>
/// 条目全集与 top 表分开存：top 只是排序后的前 N 条，重复运行时两条命令拿到的 JSON
/// 逐位相同（排序键带格名与类别，不依赖字典遍历顺序）。
/// </para>
/// </summary>
/// <param name="CommandLine">跑出这份结果的命令行。</param>
/// <param name="Opener">这一份结果用的起手 plan（`none` = 起手交给策略，与 `eval --suite=death` 同口径）。</param>
/// <param name="Cells">逐格读数（按 <c>DeathScenarioGrid</c> 的固定顺序）。</param>
/// <param name="Groups">分组汇总（按类别、相位、分支排序）。</param>
/// <param name="Entries">全部归因条目（排序后）。</param>
/// <param name="Top">前 N 条（保证同时含 `burst-switch` 与 `first-song`，只要样本里有）。</param>
internal sealed record DeathLossResult(
    string CommandLine,
    string Opener,
    IReadOnlyList<DeathLossCell> Cells,
    IReadOnlyList<DeathLossGroup> Groups,
    IReadOnlyList<DeathLossEntry> Entries,
    IReadOnlyList<DeathLossEntry> Top);
