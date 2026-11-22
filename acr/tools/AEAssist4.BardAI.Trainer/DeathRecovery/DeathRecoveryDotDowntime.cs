namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一帧的 DoT 停摆采样：这一帧覆盖了多久（<see cref="DtMs"/>），以及那条口径要的四个事实
/// （玩家活着 / 目标可选中 / 两条 DoT 各自还在不在）。
///
/// 它只是给 <see cref="DeathRecoveryDotDowntime"/> 的输入形状，不携带任何世界状态。
/// </summary>
internal readonly record struct DotDowntimeFrame(
    long DtMs,
    bool PlayerAlive,
    bool TargetSelectable,
    bool CausticUp,
    bool StormUp);

/// <summary>
/// 死亡恢复矩阵的 `dotDowntimeMs`：口径是「**活着且目标可选中**、但两条 DoT 至少缺一条」的累计毫秒。
///
/// <para>
/// 为什么口径要扣掉死亡与不可选中：死亡窗里世界会清掉自身状态、目标也不可选中，那段掉 DoT 是
/// 场景强制的，不是策略失误；把它算进去只会让每一格都同样难看，读不出恢复期的差别。
/// 反过来「活着 + 可选中 + 缺 DoT」才是策略真的漏了刷新——复活后前几秒没补 DoT、换目标时忘补，
/// 都落在这一条上。
/// </para>
/// <para>
/// 这里是**自由函数**：渲染层（<see cref="DeathRecoveryReport"/>）只读结果，不再自己算一遍，
/// 所以 markdown / JSON / 控制台三个出口的 `dotDowntimeMs` 必然同源。
/// </para>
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
