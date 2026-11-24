namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个状态在某个宿主身上挂着的一段区间：`[StartMs, EndMs)`。模型账与回放观测共用同一形状，窗口可以逐条对比。
/// </summary>
internal readonly record struct PriorityStatusWindow(
    // 状态 id。
    uint StatusId,
    // 挂上的绝对时刻（含）。
    long StartMs,
    // 到期/移除的绝对时刻（不含）。
    long EndMs,
    // 挂上时的层数（不按层数生效的状态恒为 1）。
    int Stacks = 1)
{
    /// <summary>这一刻还在不在。</summary>
    /// <param name="atMs">绝对时刻。</param>
    public bool IsActiveAt(long atMs) => atMs >= StartMs && atMs < EndMs;

    /// <summary>这段窗口覆盖了多久（毫秒）。</summary>
    public long CoveredMs => EndMs > StartMs ? EndMs - StartMs : 0;
}
