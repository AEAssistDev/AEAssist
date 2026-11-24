using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 研究用的"照计划打"策略：把 beam 求解出来的动作按时刻塞回真实回放，喂不进去就退回贪心；只在 `analyze priority-model` 里存在，不进生产。
/// 不做价值否决（计划是求解器的答案，不是给贪心再审的提案）：计划动作在当帧候选里就照打，不在就记一笔再退回贪心。
/// 按 <c>[now - tol, now + tol]</c> 的时刻容差配对而不是按槽位序号——回放的提交时刻会被动画锁与复唱挪动。
/// </summary>
internal sealed class PriorityPlanPolicy : IPolicyProvider
{
    private readonly List<PriorityBeamDecision> _gcd = [];
    private readonly List<PriorityBeamDecision> _ogcd = [];
    private readonly HashSet<uint> _gcdIds = [];
    private readonly long _toleranceMs;
    private readonly IPolicyProvider _fallback;
    private int _gcdCursor;
    private int _ogcdCursor;

    /// <param name="plan">beam 给出的决策表（GCD 与 oGCD 混在一起，按时刻升序）。</param>
    /// <param name="toleranceMs">时刻容差（毫秒），取一个 epoch。</param>
    /// <param name="fallback">退路策略：必须传宿主原本那条（带约束集的贪心），否则退路本身就不是基线。</param>
    public PriorityPlanPolicy(IReadOnlyList<PriorityBeamDecision> plan, long toleranceMs, IPolicyProvider? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _toleranceMs = Math.Max(1, toleranceMs);
        _fallback = fallback ?? new GreedyPolicy();

        // 车道判据只有一份：技能表里这条动作是 GCD 还是 oGCD。分车道建表后，取计划不会互相跳过。
        foreach (var spec in BardActionTable.Actions)
        {
            if (spec.Kind != SimulatedActionKind.Gcd)
                continue;

            _gcdIds.Add(spec.ActionId);
        }

        foreach (var entry in plan)
            (_gcdIds.Contains(entry.ActionId) ? _gcd : _ogcd).Add(entry);
    }

    /// <summary>GCD 车道的接受记账。</summary>
    public PriorityPlanLaneStats Gcd { get; } = new();

    /// <summary>oGCD 车道的接受记账。</summary>
    public PriorityPlanLaneStats Ogcd { get; } = new();

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        var gcdLane = lane == PlanActionKind.Gcd;
        var entries = gcdLane ? _gcd : _ogcd;
        var stats = gcdLane ? Gcd : Ogcd;
        var cursor = gcdLane ? _gcdCursor : _ogcdCursor;
        var now = state.NowMs;

        while (cursor < entries.Count)
        {
            var entry = entries[cursor];

            // 过期太久：回放已经走到它后面一个容差以外，再塞就是凭回忆打牌。
            if (entry.AtMs < now - _toleranceMs)
            {
                cursor++;
                stats.Stale++;
                continue;
            }

            // 还没轮到：本格先按贪心打，游标留在原地。
            if (entry.AtMs > now + _toleranceMs)
                break;

            // 计划动作不在当帧候选里：世界不认它（前提／复唱／替代技／weave 容量）。记一笔再往后找同轮的下一条。
            if (!TryFind(candidates, entry.ActionId, out var planned))
            {
                cursor++;
                stats.NotCandidate++;
                continue;
            }

            cursor++;
            stats.Accepted++;
            Store(gcdLane, cursor);
            choice = planned;
            return true;
        }

        stats.Fallback++;
        Store(gcdLane, cursor);
        return _fallback.TrySelect(in state, candidates, lane, in weave, out choice);
    }

    private void Store(bool gcdLane, int cursor)
    {
        if (gcdLane)
            _gcdCursor = cursor;
        else
            _ogcdCursor = cursor;
    }

    // 候选里找计划那一发：身份用机制侧动作 id（计划里存的就是它）。
    private static bool TryFind(ReadOnlySpan<GreedyCandidate> candidates, uint actionId, out GreedyCandidate choice)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if ((uint)candidates[index].Action.ActionId == actionId)
            {
                choice = candidates[index];
                return true;
            }
        }

        choice = default;
        return false;
    }
}
