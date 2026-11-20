using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 研究用的"照计划打"策略：把 beam 求解出来的动作按**时刻**塞回真实回放，喂不进去就退回贪心。
///
/// <para>
/// 只在 `analyze priority-model` 这一条命令里存在，**不进生产策略**：生产那条路仍然只有
/// <see cref="GreedyPolicy"/>。它也不改世界、不改候选域——只回答"这一格选谁"，
/// 并且严格按 <see cref="IPolicyProvider"/> 的约定只看当帧给的事实。
/// </para>
/// <para>
/// **不做价值否决**：计划是求解器的答案，不是给贪心再审一遍的提案。这一层只判断"世界能不能执行"——
/// 计划动作在当帧候选里就照打，不在就记一笔拒绝原因并退回贪心。用贪心收益当裁判会让增益在数学上
/// 永远等于 0（计划只在已经与贪心一致时才生效），也量不出模型与世界分叉在哪。
/// </para>
/// <para>
/// 按时刻而不是按槽位序号配对：求解器一拍一拍地排，回放的提交时刻会被动画锁与复唱挪动几毫秒到几百毫秒，
/// 严格按序号会在第一次错位后全线作废。容差取一个 epoch：本轮恰好落在 <c>[now - tol, now + tol]</c> 的计划条目
/// 就是这一格要打的。两条车道各自建表、各自记游标，互不跳过。
/// </para>
/// </summary>
internal sealed class PriorityPlanPolicy : IPolicyProvider
{
    private readonly List<PriorityBeamDecision> _gcd = [];
    private readonly List<PriorityBeamDecision> _ogcd = [];
    private readonly long _toleranceMs;
    private readonly IPolicyProvider _fallback;
    private int _gcdCursor;
    private int _ogcdCursor;

    /// <summary>按求解出来的决策表造策略。</summary>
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

    private readonly HashSet<uint> _gcdIds = [];

    /// <summary>GCD 车道的接受记账。</summary>
    public PriorityPlanLaneStats Gcd { get; } = new();

    /// <summary>oGCD 车道的接受记账。</summary>
    public PriorityPlanLaneStats Ogcd { get; } = new();

    /// <summary>计划里始终没被问到过的条目数（战斗提前结束或窗口错位）。</summary>
    public int Unused => _gcd.Count - _gcdCursor + _ogcd.Count - _ogcdCursor;

    /// <summary>被世界拒掉的计划动作按动作 id 计数：报告里的"拒绝原因 Top3"就是它。</summary>
    public Dictionary<uint, int> NotCandidateByAction { get; } = [];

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

            // 计划动作不在当帧候选里：世界不认它（前提／复唱／替代技／weave 容量）。
            // 记一笔再往后找同轮的下一条，找不到就退回贪心。
            if (!TryFind(candidates, entry.ActionId, out var planned))
            {
                cursor++;
                stats.NotCandidate++;
                NotCandidateByAction[entry.ActionId] = NotCandidateByAction.GetValueOrDefault(entry.ActionId) + 1;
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
