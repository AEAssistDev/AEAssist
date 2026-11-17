using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 基线轨迹上的一个决策点快照：车道、车道内序号、时刻、爆发窗标记、候选域与选中项。
///
/// <para>
/// <see cref="LaneIndex"/> 是**车道内**的 <see cref="IPolicyProvider.TrySelect"/> 调用计数，
/// 只数「候选域非空」的调用（空域调用不是决策，宿主在 GCD 未就绪时也会问一次）。
/// 它不是时刻：偏离一旦改变轨迹，时刻会漂移，序号在偏离点之前不会。录制策略与强制策略按同一个口径计数，
/// 重放时才能命中同一个点。
/// </para>
/// </summary>
internal sealed record DecisionRecord(
    PlanActionKind Lane,
    int LaneIndex,
    long NowMs,
    bool InBurstWindow,
    bool BurstWindowKnown,
    GreedyCandidate[] Candidates,
    int SelectedIndex)
{
    /// <summary>基线是否在这一格给出了选择（oGCD 最优收益 ≤ 0 时为 false）。</summary>
    public bool HasSelection => SelectedIndex >= 0;

    /// <summary>被选中的候选；没有选择时访问会抛。</summary>
    public GreedyCandidate Selected => SelectedIndex >= 0
        ? Candidates[SelectedIndex]
        : throw new InvalidOperationException("This decision point has no selected candidate.");
}
