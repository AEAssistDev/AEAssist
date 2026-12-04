namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一场的只读报告：账平、重复计价、逐拍 Δ vs 生产 `RefreshSlotGain`。</summary>
internal sealed class DotLedgerScenarioReport
{
    /// <summary>场景名。</summary>
    public required string Name { get; init; }

    /// <summary>这一场跑到哪一刻（世界钟）。</summary>
    public required long DurationMs { get; init; }

    /// <summary>跳网格的节拍（毫秒）。</summary>
    public required long TickMs { get; init; }

    /// <summary>跳网格的相位（毫秒；0 = 3 秒的整数倍）。</summary>
    public required long TickPhaseMs { get; init; }

    /// <summary>这一场策略侧用的队伍支援窗起点。</summary>
    public required long PartyWindowStartMs { get; init; }

    /// <summary>这一场有没有战斗时间轴。</summary>
    public required bool HasSchedule { get; init; }

    /// <summary>采样的帧数（核对步长用）。</summary>
    public required int SampledSteps { get; init; }

    /// <summary>账平结果。</summary>
    public required DotLedgerBalance Balance { get; init; }

    /// <summary>逐拍对照。</summary>
    public required IReadOnlyList<DotLedgerBeat> Beats { get; init; }
}

/// <summary>`analyze dot-ledger` 的整份只读报告。</summary>
internal sealed class DotLedgerReport
{
    /// <summary>命令名（写进表头）。</summary>
    public required string Command { get; init; }

    /// <summary>研究闸是否显式给了。</summary>
    public required bool AllowResearch { get; init; }

    /// <summary>Δ 的视界（毫秒）。</summary>
    public required long HorizonMs { get; init; }

    /// <summary>每场的报告。</summary>
    public required IReadOnlyList<DotLedgerScenarioReport> Scenarios { get; init; }

    /// <summary>口径说明（逐条打一遍，读的人不用翻源码）。</summary>
    public required IReadOnlyList<string> Notes { get; init; }
}
