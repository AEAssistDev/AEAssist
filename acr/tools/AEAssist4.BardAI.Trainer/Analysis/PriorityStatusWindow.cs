namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个状态在某个宿主身上挂着的一段区间：`[StartMs, EndMs)`。
///
/// <para>
/// 模型自己记账时用它做对账，回放侧则从 `world.StatusTimeline` 直接观测出来；两边用同一个形状，
/// 于是"哪条 buff 的窗口差了多少毫秒"是可以逐条比出来的，而不是只能看总额差多少。
/// </para>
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
