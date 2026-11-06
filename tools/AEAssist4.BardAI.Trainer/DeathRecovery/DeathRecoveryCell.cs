using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡矩阵的一格：`(boss, 目标数, 死亡时刻)` 一次死亡场 + 一次同口径无死亡基线的读数。
///
/// 一格里有两组数：
/// * **世界侧**（`EpisodeResult`）：`ResurrectedAtMs` / `PostResurrectionPotency` / `WindowPotency[0]`
///   ——复活边与恢复窗的账只有世界知道（策略无状态，复活那一刻它和刚进场一样只有帧）；
/// * **策略侧**（`BardPolicy`）：死亡/复活边沿计数、死前爆发相位、恢复所需 GCD、死前快照。
///
/// 门在 <see cref="FailedGates"/> 里记**失败的判据名**（ASCII，报告与 JSON 共用）；空表 = 这一格过。
/// `Skipped` 的格不算失败：boss 总长不够 `death + 30s` 时这一格没有可量的恢复窗。
/// </summary>
internal sealed class DeathRecoveryCell
{
    /// <summary>boss 轴 id（`Schedules/*.json` 的 id）。</summary>
    internal required string Boss { get; init; }

    /// <summary>这一格的目标数（1 或 2）。</summary>
    internal required int TargetCount { get; init; }

    /// <summary>死亡开始时刻（模拟毫秒，矩阵里的 `deathMs` 列）。</summary>
    internal required long DeathAtMs { get; init; }

    /// <summary>死亡窗长度（毫秒，`--death-ms`）。</summary>
    internal required int DeathWindowMs { get; init; }

    /// <summary>这一格被跳过（boss 总长不够恢复窗）；跳过原因写在 <see cref="SkipReason"/>。</summary>
    internal bool Skipped { get; init; }

    /// <summary>跳过原因（ASCII；非跳过时为 null）。</summary>
    internal string? SkipReason { get; init; }

    /// <summary>死前爆发相位（策略在死亡边沿分类）。</summary>
    internal BardBurstPhase Phase { get; init; }

    /// <summary>世界的复活边（= 死亡窗结束）；0 = 没死过。</summary>
    internal long ResurrectedAtMs { get; init; }

    /// <summary>策略记的死亡边沿（`long.MinValue` = 没死过；与世界的边沿应对齐）。</summary>
    internal long PolicyDeathAtMs { get; init; }

    /// <summary>策略记的复活边沿（`long.MinValue` = 没复活过；与世界的边沿应对齐）。</summary>
    internal long PolicyResurrectedAtMs { get; init; }

    /// <summary>恢复窗（复活后 30 秒）里的原始威力（世界账）。</summary>
    internal double PostPotency { get; init; }

    /// <summary>无死亡基线在**同一个** 30 秒窗里的原始威力（`WindowPotency[0]`）。</summary>
    internal double BaselinePotency { get; init; }

    /// <summary>`PostPotency / BaselinePotency`；基线 ≤ 0 时是 null（报告里写 n/a，按失败算）。</summary>
    internal double? Ratio { get; init; }

    /// <summary>
    /// 死亡场**自己**那个观察窗的原始威力（`EpisodeResult.WindowPotency[0]`）。
    /// 它应当与 <see cref="PostPotency"/> 几乎相等（同一段 30 秒、同一条 `TotalPotency` 账）；
    /// 两者分叉说明边界快照与世界恢复账的起算点没对齐——**只作诊断，不进任何门**。
    /// </summary>
    internal double DeathWindowPotency { get; init; }

    /// <summary>
    /// 世界侧在恢复窗里**真的成功提交**的 GCD 数（`EpisodeResult.PostResurrectionGcds`）。
    /// 它是 <see cref="RecoveryGcds"/> 的上界：策略侧的"恢复所需 GCD"不可能比这更多。
    /// **只作诊断，不进任何门**（门按任务口径用策略读数）。
    /// </summary>
    internal int WorldRecoveryGcds { get; init; }

    /// <summary>策略侧的恢复所需 GCD 数；-1 = 复活后 120 秒内没恢复完成。</summary>
    internal int RecoveryGcds { get; init; }

    /// <summary>复活边到恢复完成的毫秒；-1 = 没恢复完成。门要求 ≤ 120000。</summary>
    internal long RecoveryElapsedMs { get; init; }

    /// <summary>推演结束时是否仍被 `BurstJustOpened` 的爆发门按着（门要求 false）。</summary>
    internal bool BurstHeldAtEnd { get; init; }

    /// <summary>复活后 10 秒内提交的猛者 / 战斗之声 / 光明神发数。</summary>
    internal int ReopenedBurst { get; init; }

    /// <summary>恢复完成时歌是否按循环被推迟（死在军神后等爆发窗唱放浪神）。</summary>
    internal bool SongDeferred { get; init; }

    /// <summary>那几发的时刻与动作 key（`12345ms:raging-strikes`），失败格的自解释读数。</summary>
    internal IReadOnlyList<string> ReopenedActions { get; init; } = [];

    /// <summary>策略识别到的死亡边沿数（必须 1）。</summary>
    internal int DeathCount { get; init; }

    /// <summary>策略识别到的复活边沿数（必须 1）。</summary>
    internal int ResurrectionCount { get; init; }

    /// <summary>失败的判据名；空 = 这一格过。</summary>
    internal IReadOnlyList<string> FailedGates { get; init; } = [];

    /// <summary>这一格是否真的跑过并通过全部门。</summary>
    internal bool Passed => !Skipped && FailedGates.Count == 0;

    /// <summary>这一格是否失败（跳过不算失败）。</summary>
    internal bool Failed => !Skipped && FailedGates.Count > 0;

    /// <summary>相位的短名（报告 / JSON 共用）。</summary>
    internal string PhaseName => Phase.ToString();

    /// <summary>一格的人读坐标（失败清单 / 摘要里的 `FailedCells` 用）。</summary>
    internal string Coordinate => $"{Boss}/t{DeathAtMs}/x{TargetCount}";
}

