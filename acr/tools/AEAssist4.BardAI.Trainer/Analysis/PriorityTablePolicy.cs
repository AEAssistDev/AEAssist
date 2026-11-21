using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// S3 的表策略：每个决策点按当帧真实投影状态算桶，再从表里取"当帧真的可选"的第一条。
///
/// <para>
/// 与 <see cref="PriorityStatePolicy"/> 的差别只在表的来源：那个的表是从 S2 前瞻模型的求解轨迹投影出来的，
/// 这个的表是用**模拟器当裁判**爬山学出来的。执行语义完全相同——所以"表好不好"与"表能不能执行"分得开：
/// 任何一次退回都会计数（桶缺失 / 候选里没有），<see cref="PriorityTableEvaluator"/> 每次重放后把
/// <see cref="Gcd"/> 与 <see cref="Ogcd"/> 的计数抄进 <see cref="PriorityReplayStats"/>，报告据此印出
/// 「命中 / 桶缺失 / 候选缺失」三个数。
/// </para>
/// <para>
/// 三条判据，全部只关于"世界能不能执行"：① 桶在表里；② 表里排在前面的动作当帧在候选域里；③ 都在就照打。
/// 取不到就退回宿主那条策略（带约束集的贪心 + 排班），并记清是哪一种退法。
/// </para>
/// </summary>
internal sealed class PriorityTablePolicy : IPolicyProvider
{
    private readonly PriorityTable _table;
    private readonly IPolicyProvider _fallback;

    /// <summary>按优先级表造策略。</summary>
    /// <param name="table">学出来的表。</param>
    /// <param name="fallback">退路策略：必须传宿主原本那条（带约束集的贪心），否则退路本身就不是基线。</param>
    /// <param name="gcd">GCD 车道的接受记账；null = 新建。</param>
    /// <param name="ogcd">oGCD 车道的接受记账；null = 新建。</param>
    public PriorityTablePolicy(
        PriorityTable table,
        IPolicyProvider? fallback = null,
        PriorityStateLaneStats? gcd = null,
        PriorityStateLaneStats? ogcd = null)
    {
        _table = table ?? throw new ArgumentNullException(nameof(table));
        _fallback = fallback ?? new GreedyPolicy();
        Gcd = gcd ?? new PriorityStateLaneStats();
        Ogcd = ogcd ?? new PriorityStateLaneStats();
    }

    /// <summary>GCD 车道的接受记账。</summary>
    public PriorityStateLaneStats Gcd { get; }

    /// <summary>oGCD 车道的接受记账。</summary>
    public PriorityStateLaneStats Ogcd { get; }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        var gcdLane = lane == PlanActionKind.Gcd;
        var stats = gcdLane ? Gcd : Ogcd;

        // 候选域是空的那些帧不算"被问到"：此刻这条车道本来就没有可打的，记进分母只会把接受率稀释成噪声。
        if (candidates.Length == 0)
            return _fallback.TrySelect(in state, candidates, lane, in weave, out choice);

        var bucket = PriorityBucket.Of(in state);
        if (!_table.TryGet(bucket, gcdLane, out var actions, out var held))
        {
            var unindexed = _fallback.TrySelect(in state, candidates, lane, in weave, out choice);
            if (unindexed)
                stats.NoBucket++;
            return unindexed;
        }

        // 显式扣住：这一车道这一拍什么都不打（GCD 车道只有安全门放行时才可能被写进来）。
        // 返回 false 就是宿主口径的 NoDecision，不会退回贪心——"扣住"与"表里没这条"必须分得开。
        if (held)
        {
            stats.Held++;
            choice = default;
            return false;
        }

        for (var index = 0; index < actions.Count; index++)
        {
            if (!TryFind(candidates, actions[index], out var planned))
                continue;

            stats.Accepted++;
            choice = planned;
            return true;
        }

        var fallback = _fallback.TrySelect(in state, candidates, lane, in weave, out choice);
        if (fallback)
            stats.NoCandidate++;
        return fallback;
    }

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
