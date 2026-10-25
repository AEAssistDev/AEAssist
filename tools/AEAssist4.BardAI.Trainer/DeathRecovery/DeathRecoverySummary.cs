namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 按 `(boss, 死前相位)` 汇总的一组格子的读数。P2.5 的门**按组**（逐 boss、逐相位）看，
/// 不只报均值：一组里有一格失败，这一组就是 `GatePassed = false`，并且失败坐标全部列出来。
///
/// `Mean*` / `Worst*` 的分母只有**真的跑过**的格子（跳过的格没有恢复窗，不能当 0 混进均值）。
/// </summary>
internal sealed class DeathRecoverySummary
{
    /// <summary>boss 轴 id。</summary>
    internal required string Boss { get; init; }

    /// <summary>死前相位短名（`BurstJustOpened` / `BurstNotYet` / `BurstPassed`）。</summary>
    internal required string Phase { get; init; }

    /// <summary>这一组里跑过的格子数（不含跳过）。</summary>
    internal required int Cells { get; init; }

    /// <summary>`Ratio` 的均值；这一组没有任何可算比值的格时为 null。</summary>
    internal double? MeanRatio { get; init; }

    /// <summary>`Ratio` 的最差（最小）值；同上。</summary>
    internal double? WorstRatio { get; init; }

    /// <summary>`RecoveryGcds` 的均值（-1 按 -1 计入，这样"没恢复完成"不会消失在均值里）。</summary>
    internal double MeanRecoveryGcds { get; init; }

    /// <summary>`RecoveryGcds` 的最差值（最大；-1 在报告里单独计数）。</summary>
    internal int WorstRecoveryGcds { get; init; }

    /// <summary>这一组里没恢复完成（`RecoveryGcds == -1`）的格数。</summary>
    internal int Unrecovered { get; init; }

    /// <summary>这一组里复活后重开的爆发发数之和。</summary>
    internal int ReopenedBurst { get; init; }

    /// <summary>整组是否过门（这一组每格都过）。</summary>
    internal bool GatePassed { get; init; }

    /// <summary>这一组里失败的格子坐标（`boss/t…/x…`）。</summary>
    internal IReadOnlyList<string> FailedCells { get; init; } = [];
}
