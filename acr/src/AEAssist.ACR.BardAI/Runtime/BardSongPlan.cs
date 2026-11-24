namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 歌轴开关：恢复控制器要不要在复活后把断掉的歌算成「还没续上」。
/// 消费者是 <see cref="BardRecoveryController.UpdateDeathState"/> 与
/// <see cref="BardRecoveryController.RecoverySongDeferred"/> 的推导；恢复期换歌本身由 L2 的 Song 位
/// 与候选域里的切歌门负责，控制器不单独发歌。
/// </summary>
public enum BardSongPlan
{
    /// <summary>恢复期不插手歌（纯交给 L2）。</summary>
    Off = 0,

    /// <summary>恢复期按循环里的下一首续上（默认）。</summary>
    Auto = 1,
}
