using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 歌轴开关：恢复控制器要不要在复活后主动把断掉的歌续上。
///
/// <para>
/// **只剩这一个消费者**（<see cref="BardRecoveryController.UpdateDeathState"/> 与
/// <see cref="BardRecoveryController.TryRecoverSong"/>）。`Auto` 表示
/// "恢复期按循环里的下一首续"，`Off` 表示"完全不插手，交给 L2 的 Song 位"。
/// </para>
/// <para>
/// 保留成设置项而不是硬编码 `Auto`：恢复期的续歌与正常循环的换歌是两件事，前者在
/// death-recovery 矩阵里要能被单独关掉做对照。
/// </para>
/// </summary>
public enum BardSongPlan
{
    /// <summary>恢复期不插手歌（纯交给 L2）。</summary>
    Off = 0,

    /// <summary>恢复期按循环里的下一首续上（默认）。</summary>
    Auto = 1,
}

