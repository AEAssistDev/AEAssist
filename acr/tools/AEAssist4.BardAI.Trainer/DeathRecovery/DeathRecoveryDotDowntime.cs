namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一帧的 DoT 停摆采样：这一帧覆盖了多久（<see cref="DtMs"/>），以及口径要的四个事实
/// （玩家活着 / 目标可选中 / 两条 DoT 各自还在不在）。不携带任何世界状态。
/// </summary>
internal readonly record struct DotDowntimeFrame(
    long DtMs,
    bool PlayerAlive,
    bool TargetSelectable,
    bool CausticUp,
    bool StormUp);

/// <summary>
/// 死亡恢复矩阵的 `dotDowntimeMs`：口径是「活着且目标可选中、但两条 DoT 至少缺一条」的累计毫秒。
/// 死亡窗与不可选中段掉 DoT 是场景强制的，不计入；复活后没补 DoT、换目标忘补才落在这条上。
/// 这里是自由函数：渲染层（<see cref="DeathRecoveryReport"/>）只读结果，markdown / JSON / 控制台同源。
/// </summary>
internal static class DeathRecoveryDotDowntime
{
    /// <summary>这一帧算不算停摆：活着、目标可选中、且两条 DoT 没有同时挂着。</summary>
    internal static bool Counts(in DotDowntimeFrame frame) =>
        frame.PlayerAlive && frame.TargetSelectable && !(frame.CausticUp && frame.StormUp);

    /// <summary>把一帧折进累计值；不算停摆的帧原样返回（不记负数）。</summary>
    internal static long Accumulate(long downtimeMs, in DotDowntimeFrame frame) =>
        Counts(frame) ? downtimeMs + Math.Max(0, frame.DtMs) : downtimeMs;

    /// <summary>一串帧的累计值（逐帧 <see cref="Accumulate"/> 的等价形态，单测与离线复算用）。</summary>
    internal static long Compute(ReadOnlySpan<DotDowntimeFrame> frames)
    {
        var total = 0L;
        foreach (var frame in frames)
            total = Accumulate(total, in frame);
        return total;
    }
}
