using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze inventory` 与 `analyze gaps` 共用的账本装载：同一个集名 → 同一批账本、同一个标头口径。
///
/// <para>
/// 两个命令必须走这一份：集名的解释（`selection` = 五场 episode，其余 = fflogs replay）、
/// 探针标签（<c>probe=episode|replay</c>）、以及"每份 parse 各成一组"这三件事一旦各写一份，
/// 两边的读数就不能并排看了——而这两个命令恰恰是配套读的（账本说"够不够"，队列说"能不能省"）。
/// </para>
/// <para>
/// 这里只做装载，不建世界、不写报告：<see cref="TrainingWorld.Configure"/> 由命令层在自己的参数校验
/// 之后调用，装载过程沿用那里已经配好的世界口径。
/// </para>
/// </summary>
internal static class InventorySetRunner
{
    /// <summary>选择集在 `--sets` 里的名字（其余名字一律当 fflogs 集）。</summary>
    public const string SelectionSetName = "selection";

    /// <summary>episode 探针标签（selection 走这条）。</summary>
    public const string EpisodeProbeName = "episode";

    /// <summary>replay 探针标签（fflogs 集走这条）。</summary>
    public const string ReplayProbeName = "replay";

    /// <summary>
    /// 按 `--sets` 顺序装载：每个集名展开成若干场，每场带 <paramref name="copies"/> 份账本。
    /// </summary>
    public static List<InventorySetGroup> Load(IReadOnlyList<string> sets, int copies, int stepMs)
    {
        ArgumentNullException.ThrowIfNull(sets);

        List<InventorySetGroup> groups = [];
        for (var index = 0; index < sets.Count; index++)
        {
            var set = sets[index];
            if (string.Equals(set, SelectionSetName, StringComparison.OrdinalIgnoreCase))
                groups.AddRange(LoadSelection(set, copies, stepMs));
            else
                groups.AddRange(LoadReplay(set, copies, stepMs));
        }

        return groups;
    }

    // 五场 episode 选择集：每场跑 N 个副本（同一份确定性设定，副本之间应当逐位相同）。
    private static List<InventorySetGroup> LoadSelection(string set, int copies, int stepMs)
    {
        List<InventorySetGroup> groups = [];
        foreach (var scenario in EpisodeScenarios.Selection())
        {
            List<WindowInventoryLedger> ledgers = new(copies);
            for (var copy = 0; copy < copies; copy++)
                ledgers.Add(EpisodeInventoryProbe.Run(scenario, stepMs));
            groups.Add(new InventorySetGroup(set, EpisodeProbeName, scenario.Name, ledgers));
        }

        return groups;
    }

    // fflogs 集：按 Rank 取前 N 条序列，各重放一场，每份 parse 各成一组（不合并）。
    // 复用 `ScenarioEvalCommand.LoadParses`：同一份文件、同一个排序，读数才与 `eval scenario` 对得上。
    private static List<InventorySetGroup> LoadReplay(string set, int copies, int stepMs)
    {
        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
        var parses = ScenarioEvalCommand.LoadParses(dataRoot, set);
        if (parses.Count == 0)
            throw new InvalidDataException($"No reference sequence found for set '{set}' under {dataRoot}.");

        List<InventorySetGroup> groups = [];
        for (var index = 0; index < parses.Count && index < copies; index++)
        {
            groups.Add(new InventorySetGroup(
                set,
                ReplayProbeName,
                $"{set}#{parses[index].Rank}",
                [ReplayInventoryProbe.Run(parses[index], set, stepMs)]));
        }

        return groups;
    }
}
