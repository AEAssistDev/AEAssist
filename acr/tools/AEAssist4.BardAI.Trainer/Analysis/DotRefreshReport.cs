namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-refresh` 的机读报告：一场一节，节里是逐决策点的账（<see cref="DotRefreshRow"/>）与现算的汇总
/// （<see cref="DotRefreshStats"/>）。所有数都是只读观测——这份报告不参与任何决策。
/// </summary>
internal sealed class DotRefreshReport
{
    /// <summary>schema 名：字段面变动时改这里。</summary>
    public string Schema { get; init; } = "dot-refresh-v1";

    /// <summary>产生这份报告的命令行。</summary>
    public required string Command { get; init; }

    /// <summary>是否带了 `--allow-research`（训练 profile 的门）。</summary>
    public required bool AllowResearch { get; init; }

    /// <summary>三场（或 `--scenario` 指定的那几场）。</summary>
    public required DotRefreshScenarioReport[] Scenarios { get; init; }

    /// <summary>口径说明（倍率标签、② 的两个时刻、③ 的取法）。</summary>
    public required string[] Notes { get; init; }
}

/// <summary>一场的账：场景标识、队伍窗口起点、是否带轴，以及逐行的 <see cref="DotRefreshRow"/> 与汇总。</summary>
internal sealed class DotRefreshScenarioReport
{
    /// <summary>场景名（`free` / `lindwurm` / `real-shape`）。</summary>
    public required string Name { get; init; }

    /// <summary>这一场的长度（毫秒）。</summary>
    public required long DurationMs { get; init; }

    /// <summary>这一场用的团辅窗口起点（毫秒，与策略当帧同一份 profile）。</summary>
    public required long PartyWindowStartMs { get; init; }

    /// <summary>是否挂了轴（`lindwurm` 为真）。</summary>
    public required bool HasSchedule { get; init; }

    /// <summary>现算的汇总。</summary>
    public required DotRefreshStats Stats { get; init; }

    /// <summary>逐决策点的账，按时间升序。</summary>
    public required DotRefreshRow[] Rows { get; init; }
}
