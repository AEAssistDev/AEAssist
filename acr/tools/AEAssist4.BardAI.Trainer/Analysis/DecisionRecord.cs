using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 基线轨迹上的一个决策点快照：车道、车道内序号、时刻、爆发窗标记、候选域与选中项。
///
/// <para>
/// <see cref="LaneIndex"/> 是**车道内**的 <see cref="IPolicyProvider.TrySelect"/> 调用计数，
/// 只数「候选域非空」的调用（空域调用不是决策，宿主在 GCD 未就绪时也会问一次）。
/// 它不是时刻：偏离一旦改变轨迹，时刻会跟着变，序号在偏离点之前不会。录制策略与强制策略按同一个口径计数，
/// 重放时才能命中同一个点。
/// </para>
/// <para>
/// 但**这个序号也不是「第几次 GCD 施放」**：宿主每帧都问一次 GCD 车道，冷却期间候选域同样非空
/// （见 <paramref name="GcdReady"/>）。要按施放取点时必须自己用 <paramref name="GcdReady"/> 折叠逐帧记录，
/// 否则同一个 GCD 会被数成上百个决策点。
/// </para>
/// </summary>
/// <param name="Lane">车道。</param>
/// <param name="LaneIndex">车道内序号（只数候选域非空的调用，不是施放序号）。</param>
/// <param name="NowMs">这一帧的时刻。</param>
/// <param name="InBurstWindow">这一帧是否在爆发窗内。</param>
/// <param name="BurstWindowKnown">爆发窗是否已知。</param>
/// <param name="Candidates">当时完整的候选域。</param>
/// <param name="SelectedIndex">内层选择在域里的下标；没有选择时为 -1。</param>
/// <param name="GcdReady">
/// 记录这一帧时 GCD 是否已就绪。GCD 车道每帧都被问一次，只有就绪的那一帧才可能真的施放，
/// 所以按施放取点时要先把连续的就绪帧折叠成一次施放。
/// </param>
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
