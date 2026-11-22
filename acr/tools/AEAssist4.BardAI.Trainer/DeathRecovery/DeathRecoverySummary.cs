namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 按 `(boss, 死前相位)` 汇总的一组格子的读数。死亡恢复的门按组（逐 boss、逐相位）看，
/// 不只报均值：一组里有一格失败，这一组就是 `GatePassed = false`，并且失败坐标全部列出来。
///
/// `Mean*` / `Worst*` 的分母只有真的跑过的格子（跳过的格没有恢复窗，不能当 0 混进均值）。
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

    /// <summary>这一组里 WM 落在网格 ±1 GCD 内的格数（`WmAligned == true`）。</summary>
    internal int WmAligned { get; init; }

    /// <summary>这一组里 WM 没对齐的格数（`WmAligned == false`）。</summary>
    internal int WmMissed { get; init; }

    /// <summary>这一组里被迫无歌毫秒的均值（诊断；没跑过的格不计）。</summary>
    internal double MeanSongHoleMs { get; init; }

    /// <summary>这一组 DoT 停摆毫秒（`dotDowntimeMs`）的均值；诊断，不进任何门。</summary>
    internal double MeanDotDowntimeMs { get; init; }

    /// <summary>`LossVsTwin` 的均值；这一组没有可算孪生损失的格时为 null。</summary>
    internal double? MeanLoss { get; init; }

    /// <summary>`LossVsTwin` 的最差（最大，= 死亡造成的净损失最多）值；同上。</summary>
    internal double? WorstLoss { get; init; }

    /// <summary>这一组里孪生跑不起来（标 UNTESTED）的格数。</summary>
    internal int Untested { get; init; }

    /// <summary>终章判据读到的尾声层数分布（键 = 层数，`-1` = 没量到）。</summary>
    internal IReadOnlyList<(int Coda, int Cells)> CodaHistogram { get; init; } = [];

    /// <summary>整组是否过门（这一组每格都过）。</summary>
    internal bool GatePassed { get; init; }

    /// <summary>这一组里失败的格子坐标（`boss/t…/x…`）。</summary>
    internal IReadOnlyList<string> FailedCells { get; init; } = [];
}
