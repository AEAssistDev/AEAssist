using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 单点偏离策略：只在「车道 + 车道内序号」命中的那一格改口，其余每一次都原样交给内层策略。
///
/// <para>
/// 命中判据只用确定性序号，不用时刻：偏离会改变后续轨迹，时刻随之漂移，
/// 而 <see cref="DecisionRecord.LaneIndex"/> 在偏离点之前与基线完全一致。
/// </para>
/// <para>
/// 强制候选按身份（目录动作 + 规划动作，含目标）匹配。偏离点之前两侧决策相同，
/// 候选域因此逐项相同；匹配不上时说明假设已破，用同目录动作兜底并把
/// <see cref="Approximated"/> 置真，好让报告区分「精确命中」与「兜底命中」。
/// </para>
/// </summary>
internal sealed class ForcedPolicy : IPolicyProvider
{
    private const int LaneSlots = 5;

    private readonly IPolicyProvider _inner;
    private readonly PlanActionKind _lane;
    private readonly int _laneIndex;
    private readonly GreedyCandidate _forced;
    private readonly int[] _counts = new int[LaneSlots];

    /// <summary>构造：在第 <paramref name="laneIndex"/> 个 <paramref name="lane"/> 决策点改口。</summary>
    public ForcedPolicy(IPolicyProvider inner, PlanActionKind lane, int laneIndex, in GreedyCandidate forced)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _lane = lane;
        _laneIndex = laneIndex;
        _forced = forced;
    }

    /// <summary>命中且按完整身份找到了强制候选。</summary>
    public bool Applied { get; private set; }

    /// <summary>命中了序号，但只能用同目录动作兜底（目标漂了）。</summary>
    public bool Approximated { get; private set; }

    /// <summary>命中了序号，但域里根本没有这个动作。</summary>
    public bool Missed { get; private set; }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        // 与 RecordingPolicy 同一口径：空域调用不算决策，不占序号。
        var index = candidates.Length == 0 ? -1 : _counts[(int)lane]++;
        if (index >= 0 && lane == _lane && index == _laneIndex)
        {
            for (var at = 0; at < candidates.Length; at++)
            {
                if (candidates[at].Catalog == _forced.Catalog && candidates[at].Action.Equals(_forced.Action))
                {
                    choice = candidates[at];
                    Applied = true;
                    return true;
                }
            }

            for (var at = 0; at < candidates.Length; at++)
            {
                if (candidates[at].Catalog == _forced.Catalog)
                {
                    choice = candidates[at];
                    Approximated = true;
                    return true;
                }
            }

            Missed = true;
        }

        return _inner.TrySelect(in state, candidates, lane, in weave, out choice);
    }
}
