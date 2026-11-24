using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 研究用的状态表策略：每个决策点按当帧真实投影状态算桶，再从表里取第一个当帧可选的动作；只在 `analyze priority-model` 里存在，不进生产。
/// 三条判据全都只关于"世界能不能执行"（桶在表里、表里排前的动作当帧可选、都在就照打），
/// 取不到就退回 <see cref="GreedyPolicy"/> 并记清是"桶缺失"还是"候选里没有"。
/// </summary>
internal sealed class PriorityStatePolicy : IPolicyProvider
{
    // proc 状态：鹰眼与弹幕给的替代技窗口。两者任一在身，GCD 车道就优先打辉煌箭。
    private const uint HawksEyeStatusId = 3861;
    private const uint BarrageStatusId = 128;

    // 两条 DoT 的状态 id（世界把 DoT 记在状态 id 上，不记动作 id）。
    private const uint CausticStatusId = 1200;
    private const uint StormbiteStatusId = 1201;

    private readonly PriorityStateTable _table;
    private readonly IPolicyProvider _fallback;

    /// <param name="table">从求解轨迹投影出来的状态表。</param>
    /// <param name="fallback">退路策略：必须传宿主原本那条（带约束集的贪心），否则退路本身就不是基线。</param>
    public PriorityStatePolicy(PriorityStateTable table, IPolicyProvider? fallback = null)
    {
        _table = table ?? throw new ArgumentNullException(nameof(table));
        _fallback = fallback ?? new GreedyPolicy();
    }

    /// <summary>GCD 车道的接受记账。</summary>
    public PriorityStateLaneStats Gcd { get; } = new();

    /// <summary>oGCD 车道的接受记账。</summary>
    public PriorityStateLaneStats Ogcd { get; } = new();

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

        // 候选域为空、或表里取不到而退路也选不出的帧不算"被问到"：记进分母只会把接受率稀释成噪声。
        if (candidates.Length == 0)
            return _fallback.TrySelect(in state, candidates, lane, in weave, out choice);

        var bucket = BucketOf(in state);

        if (!_table.TryGet(bucket, gcdLane, out var entries))
        {
            var unindexed = _fallback.TrySelect(in state, candidates, lane, in weave, out choice);
            if (unindexed)
                stats.NoBucket++;
            return unindexed;
        }

        for (var index = 0; index < entries.Count; index++)
        {
            if (!TryFind(candidates, entries[index].ActionId, out var planned))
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

    // 桶只读两项当帧事实：量谱（战歌/灵魂之声/诗心）与身位 proc。两边（模型、投影状态）读的是同一组字段。
    private static PriorityStateBucket BucketOf(in PlannerState state)
    {
        var song = state.TryGetGauge(PlanGaugeField.ActiveSong, out var activeSong) ? activeSong : 0;
        var soulVoice = state.TryGetGauge(PlanGaugeField.SoulVoice, out var voice) ? voice : 0;
        var repertoire = state.TryGetGauge(PlanGaugeField.Repertoire, out var stacks) ? stacks : 0;

        var proc = false;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (slot.StatusId is not (HawksEyeStatusId or BarrageStatusId))
                continue;
            if (!slot.IsActiveAt(state.NowMs))
                continue;

            proc = true;
            break;
        }

        // DoT 剩余只看主目标：模型侧那条 DoT 也只跟主宿主的剩余时间走（额外宿主由观测时间轴单独补）。
        var causticRemainingMs = 0L;
        var stormRemainingMs = 0L;
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            var enemy = state.Enemies[enemyIndex];
            if (!enemy.IsUsed)
                continue;

            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = enemy.Statuses[slotIndex];
                if (!slot.IsActiveAt(state.NowMs))
                    continue;

                var remainingMs = Math.Max(0L, slot.RemainingAtMs(state.NowMs));
                if (slot.StatusId == CausticStatusId)
                    causticRemainingMs = Math.Max(causticRemainingMs, remainingMs);
                else if (slot.StatusId == StormbiteStatusId)
                    stormRemainingMs = Math.Max(stormRemainingMs, remainingMs);
            }

            // 主目标优先；后面的小怪不参与"剩余档"判断。
            break;
        }

        var dotTier = PriorityStateBucket.DotTierOf(causticRemainingMs, stormRemainingMs);
        return PriorityStateBucket.From((BardSong)song, soulVoice, repertoire, proc, dotTier);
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
