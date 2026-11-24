using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 基线轨迹上的一个决策点快照：车道、车道内序号、时刻、爆发窗标记、候选域与选中项。
/// `LaneIndex` 是车道内 `TrySelect` 的调用计数，只数候选域非空的调用，不是时刻也不是第几次施放；
/// 要按施放取点必须先按 `GcdReady` 把连续就绪帧折叠成一次施放，否则同一个 GCD 会被数成上百个决策点。
/// </summary>
/// <param name="LaneIndex">车道内序号（只数候选域非空的调用，不是施放序号）。</param>
/// <param name="SelectedIndex">内层选择在域里的下标；没有选择时为 -1。</param>
/// <param name="GcdReady">记录这一帧时 GCD 是否已就绪；只有就绪的那一帧才可能真的施放。</param>
/// <param name="GcdRemainingMs">这一帧读到的 GCD 剩余毫秒（未知时是哨兵值）。</param>
internal sealed record DecisionRecord(
    PlanActionKind Lane,
    int LaneIndex,
    long NowMs,
    bool InBurstWindow,
    bool BurstWindowKnown,
    GreedyCandidate[] Candidates,
    int SelectedIndex,
    bool GcdReady = true,
    long GcdRemainingMs = 0)
{
    /// <summary>基线是否在这一格给出了选择（oGCD 最优收益 ≤ 0 时为 false）。</summary>
    public bool HasSelection => SelectedIndex >= 0;

    /// <summary>被选中的候选；没有选择时访问会抛。</summary>
    public GreedyCandidate Selected => SelectedIndex >= 0
        ? Candidates[SelectedIndex]
        : throw new InvalidOperationException("This decision point has no selected candidate.");
}
