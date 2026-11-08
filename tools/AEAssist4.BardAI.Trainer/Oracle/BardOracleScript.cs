using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 按技能优先级直接排出 150 秒木桩的确定方案（不搜索、不训练）。
///
/// <para>
/// 这是 <c>oracle</c> 的第二条路：束搜索的排序启发式在纯自身伤害目标下会把编织槽用空
/// （实测 60 个 GCD 只织了 23 发能力技），而"按优先级排"恰好是用户要的那种可审计方案。
/// 打法固定为：GCD 车道按 Apex/Blast/Resonant/Encore/DoT 维持/填充；编织车道按
/// 团辅（猛者→战斗之声→光明神）→ 纷乱箭 → 完美音调 → 鹰眼 → 碎心箭 → 死亡箭雨 → 侧风，
/// 每条车道的就绪判定一律问内核（<see cref="IPlanningKernel.CandidateActions"/>），不自己写规则。
/// </para>
/// </summary>
internal static class BardOracleScript
{
    // GCD 车道：数字越小越先打。只在候选域里挑，不在这里判就绪。
    private static readonly int[] GcdPriority =
    [
        16496, // apex-arrow
        25784, // blast-arrow
        36976, // resonant-arrow
        36977, // radiant-encore
        3560,  // iron-jaws（只在 DoT 需要续期时由 ShouldRefresh 放行）
        7407,  // stormbite
        7406,  // caustic-bite
        7409,  // refulgent-arrow
        16495, // burst-shot
        25783, // ladonsbite
    ];

    // 编织车道：团辅优先，其次能力技。
    private static readonly int[] OgcdPriority =
    [
        101,   // raging-strikes
        118,   // battle-voice
        25785, // radiant-finale
        107,   // barrage
        7404,  // pitch-perfect
        3558,  // empyreal-arrow
        36975, // heartbreak-shot
        117,   // rain-of-death
        3562,  // sidewinder
        3559,  // wanderers-minuet
        114,   // mages-ballad
        116,   // armys-paeon
    ];

    private const long DotRefreshWindowMs = 3_000;
    private const long DotReapplyWindowMs = 4_500;

    /// <summary>排出完整动作序列；时间取内核 <c>Apply</c> 的生效时刻。</summary>
    public static List<OracleMove> Build(
        IPlanningKernel kernel,
        PlannerState state,
        long horizonMs,
        out float score,
        out PlannerState final)
    {
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var moves = new List<OracleMove>(256);
        score = 0f;
        var weaveAttempts = 0;
        var weaveHits = 0;

        for (var step = 0; step < 4_000 && state.NowMs < horizonMs; step++)
        {
            var count = kernel.CandidateActions(state, candidates, out _);

            // 编织车道只在 GCD 还没就绪时用；两条车道同时可用时先织。
            if (!state.IsGcdReady)
            {
                weaveAttempts++;
                if (TryPickOgcd(kernel, state, candidates, count, out var weave)
                    && kernel.Apply(state, weave, out var woven, out var weaveAt))
                {
                    weaveHits++;
                    score += Reward(kernel, state, weave, weaveAt);
                    moves.Add(new OracleMove(weave.ActionId, weave.Kind, weaveAt));
                    state = woven;
                    continue;
                }
            }

            if (state.IsGcdReady)
            {
                if (TryPickGcd(kernel, state, candidates, count, out var gcd))
                {
                    if (kernel.Apply(state, gcd, out var after, out var gcdAt))
                    {
                        score += Reward(kernel, state, gcd, gcdAt);
                        moves.Add(new OracleMove(gcd.ActionId, gcd.Kind, gcdAt));
                        state = after;
                        continue;
                    }

                    // 内核在事件裁决点（曲终、诗心边界）会让整发 `Apply` 失败：`ApplyCore` 里的
                    // `AdvanceTo` 一让 `PlanEventEmitter` 停下就 return false，而 `IsLegal` 照样说合法。
                    // 这里用极小步的等待跨过那个时刻（不认定为动作失败），否则后半场会整段空转。
                    if (TryCrossBoundary(kernel, ref state))
                        continue;
                }
            }

            // 什么都打不了：先让动画锁走完（内核给的等待候选是"等到下一个 GCD 就绪"，
            // 一步跨过整个编织窗口，能力技就永远排不进去），再退回内核的等待候选。
            var advanced = false;
            if (state.AnimationLockRemainingMs > 0)
            {
                var lockWait = PlanAction.Wait(state.NowMs + state.AnimationLockRemainingMs);
                if (kernel.IsLegal(state, lockWait, out _)
                    && kernel.Apply(state, lockWait, out var unlocked, out _))
                {
                    state = unlocked;
                    advanced = true;
                }
            }

            // 内核给的等待候选可能一步跳到下一个"事件"（切歌/团辅窗口），中间整段 GCD 就被跨过去了；
            // 这里先只等到本个 GCD 就绪，让每一格都真的落下 GCD。
            if (!advanced && state.GcdRemainingMs > 0)
            {
                var gcdWait = PlanAction.Wait(state.NowMs + state.GcdRemainingMs);
                if (kernel.IsLegal(state, gcdWait, out _)
                    && kernel.Apply(state, gcdWait, out var regcd, out _))
                {
                    state = regcd;
                    advanced = true;
                }
            }

            if (!advanced)
            {
                for (var index = 0; index < count; index++)
                {
                    var wait = candidates[index];
                    if (!wait.IsWait)
                        continue;

                    if (!kernel.Apply(state, wait, out var waited, out _))
                        continue;

                    state = waited;
                    advanced = true;
                    break;
                }
            }

            if (!advanced)
                break;
        }

        final = state;
        score += BardRewardModel.HorizonScore(state, horizonMs);
        return moves;
    }

    private static bool TryCrossBoundary(IPlanningKernel kernel, ref PlannerState state)
    {
        // 从小到大试：先试最小步（裁决点通常就在眼前几十毫秒），跨过了就交给外层重新挑动作。
        ReadOnlySpan<long> steps = [50, 150, 400, 1_000];
        foreach (var step in steps)
        {
            var wait = PlanAction.Wait(state.NowMs + step);
            if (!kernel.IsLegal(state, wait, out _))
                continue;

            if (kernel.Apply(state, wait, out var crossed, out _))
            {
                state = crossed;
                return true;
            }
        }

        return false;
    }

    private static float Reward(
        IPlanningKernel kernel,
        in PlannerState before,
        in PlanAction action,
        long effectiveAtMs)
    {
        _ = kernel;
        var reward = BardRewardModel.TransitionReward(before, action, before.NowMs, effectiveAtMs);
        return float.IsNaN(reward) ? 0f : reward;
    }

    private static bool TryPickGcd(
        IPlanningKernel kernel,
        in PlannerState state,
        ReadOnlySpan<PlanAction> candidates,
        int count,
        out PlanAction picked)
    {
        picked = default;
        var found = false;
        var bestRank = int.MaxValue;
        for (var index = 0; index < count; index++)
        {
            var action = candidates[index];
            if (action.IsWait || action.Kind != PlanActionKind.Gcd)
                continue;

            var rank = Array.IndexOf(GcdPriority, action.ActionId);
            if (rank < 0 || rank >= bestRank)
                continue;

            if (action.ActionId == 3560 && !ShouldRefresh(state))
                continue;

            if ((action.ActionId is 7406 or 7407) && !ShouldReapply(state, action.ActionId))
                continue;

            if (!kernel.IsLegal(state, action, out _))
                continue;

            bestRank = rank;
            picked = action;
            found = true;
        }

        return found;
    }

    private static bool TryPickOgcd(
        IPlanningKernel kernel,
        in PlannerState state,
        ReadOnlySpan<PlanAction> candidates,
        int count,
        out PlanAction picked)
    {
        picked = default;
        var found = false;
        var bestRank = int.MaxValue;
        for (var index = 0; index < count; index++)
        {
            var action = candidates[index];
            if (action.IsWait || action.Kind != PlanActionKind.Ogcd)
                continue;

            var rank = Array.IndexOf(OgcdPriority, action.ActionId);
            if (rank < 0 || rank >= bestRank)
                continue;

            if (!kernel.IsLegal(state, action, out _))
                continue;

            bestRank = rank;
            picked = action;
            found = true;
        }

        return found;
    }

    // 伶牙俐齿：两条 DoT 都在、且最近的一条进入续期窗口才打（避免空刷）。
    private static bool ShouldRefresh(in PlannerState state)
    {
        if (!TryDotRemaining(state, out var storm, out var caustic))
            return false;

        if (storm <= 0 || caustic <= 0)
            return false;

        return Math.Min(storm, caustic) <= DotRefreshWindowMs;
    }

    // 单条 DoT：没挂才重铺；已挂就等它进入"再不打就掉"的窗口。
    private static bool ShouldReapply(in PlannerState state, int actionId)
    {
        if (!TryDotRemaining(state, out var storm, out var caustic))
            return true;

        var remaining = actionId == 7407 ? storm : caustic;
        if (remaining <= 0)
            return true;

        // 两条都在时不再单独重铺，交给伶牙俐齿（省一个 GCD）。
        var other = actionId == 7407 ? caustic : storm;
        if (other > 0)
            return false;

        return remaining <= DotReapplyWindowMs;
    }

    private static bool TryDotRemaining(in PlannerState state, out long storm, out long caustic)
    {
        storm = 0;
        caustic = 0;
        if (state.EnemyCount <= 0)
            return false;

        ref readonly var enemy = ref state.Enemies[0];
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            ref readonly var slot = ref enemy.Statuses[index];
            if (!slot.IsUsed || !slot.IsActiveAt(state.NowMs))
                continue;

            // 1201 = 风蚀（stormbite），1200 = 毒咬（caustic-bite）。
            if (slot.StatusId == 1201)
                storm = slot.RemainingAtMs(state.NowMs);
            else if (slot.StatusId == 1200)
                caustic = slot.RemainingAtMs(state.NowMs);
        }

        return true;
    }
}
