using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一段"做了什么"：动作 id + 生效时刻；等待步记录为 <c>ActionId = 0</c>。</summary>
internal readonly record struct OracleMove(int ActionId, PlanActionKind Kind, long AtMs);

/// <summary>束搜索的一条路径（不可变链，展开时只追加，不复制整条历史）。</summary>
internal sealed class OraclePath
{
    public OraclePath(OracleMove move, OraclePath? previous)
    {
        Move = move;
        Previous = previous;
    }

    public OracleMove Move { get; }

    public OraclePath? Previous { get; }

    /// <summary>把链摊平成时间序（根在前）。</summary>
    public List<OracleMove> Materialize()
    {
        var moves = new List<OracleMove>();
        for (var link = this; link is not null; link = link.Previous)
            moves.Add(link.Move);
        moves.Reverse();
        return moves;
    }
}

/// <summary>
/// 150 秒木桩的束搜索：**按决策步推进，而不是对整段视界做 best-first**。
///
/// <para>
/// `PlanDeadlineSearch` 是给在线规划器用的（视界 1–3 秒、节点预算几百）。把它直接套在 150 秒上，
/// 分支因子 × 深度会立刻吃穿预算，交出来的是"每一步都推进、一发都不打"的退化解——那不是上界，
/// 是搜索没走进去。这里改成宽度受限的逐层推进：每一层对前沿里的每个状态展开**完整候选域**
/// （内核关掉战术剪枝）里的一发，外加"按事件推进"边，按"累计收益 + 视界内已挂 DoT 存量"排序后
/// 只留前 <see cref="BeamWidth"/> 条。
/// </para>
/// <para>
/// 排序键里不放任何"战术偏好"：收益全部来自 <see cref="BardRewardModel.TransitionReward"/>，
/// 与回放侧同一套算术；确定性靠"分数相同比状态键、再比时间"。
/// </para>
/// </summary>
internal static class BardOracleBeam
{
    /// <summary>
    /// 束宽。计划要求 1000–2000。
    ///
    /// <para>
    /// 实测**不是越宽越好**：512 得 23 853 分 / 世界威力 18 540，2 000 得 22 423 / 15 660。
    /// 原因在排序启发式（见 <see cref="Estimate"/>）——它决定"留哪些路径"，宽度只放大它的偏差。
    /// 所以在启发式定标之前，宽度读数只能当敏感性证据，不能当"更优"。
    /// </para>
    /// </summary>
    public const int BeamWidth = 1_000;

    /// <summary>
    /// 层数硬上限。一层最多推进一个 GCD（2.5 秒），150 秒需要 60 层；加上"只走动画锁"的等待层
    /// （600 ms）也就 ~250 层。原来写 1 800 的后果是一次跑不动的高预算搜索（实测 >20 分钟），
    /// 而超出这个层数的前沿已经没有新的决策点。
    /// </summary>
    private const int MaxRounds = 400;

    /// <summary>每格 GCD 的编织上限：与真机的两个能力技插槽一致。</summary>
    private const int MaxWeavesPerGcd = 2;

    /// <summary>一次搜索的结果。</summary>
    public sealed record Outcome(
        bool Complete,
        float Score,
        List<OracleMove> Moves,
        int Rounds,
        long TruncatedRounds);

    /// <summary>从 <paramref name="start"/> 走到 <paramref name="horizonMs"/>，返回最好的一条路径。</summary>
    public static Outcome Search(IPlanningKernel kernel, in PlannerState start, long horizonMs)
    {
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var frontier = new List<OracleNode> { new(start, 0f, null) };
        Outcome? best = null;
        var truncatedRounds = 0L;

        for (var round = 0; round < MaxRounds; round++)
        {
            var expanded = new List<OracleNode>(frontier.Count * 8);

            foreach (var node in frontier)
            {
                // 走到视界，或"再等一个 GCD 就越界"——后者是终点附近的正常收尾：
                // 最后半格没有可交的动作，不代表方案没走完。
                var slack = Math.Max(1_000L, node.State.GcdDurationMs);
                if (node.State.NowMs >= horizonMs || node.State.NowMs + slack > horizonMs)
                {
                    var score = node.Score + BardRewardModel.HorizonScore(node.State, horizonMs);
                    if (best is null || score > best.Score)
                    {
                        best = new Outcome(
                            true, score, node.Path?.Materialize() ?? [], round, truncatedRounds);
                    }

                    continue;
                }

                Expand(kernel, node, horizonMs, candidates, expanded);
            }

            if (expanded.Count == 0)
                break;

            // 同状态只留最高分（`ComputeCheapKey` 是内核定义的状态等价键）。
            var trimmed = TrimToBeam(expanded, horizonMs);
            if (trimmed.Truncated)
                truncatedRounds++;
            frontier = trimmed.Nodes;
        }

        return best ?? new Outcome(false, 0f, [], 0, truncatedRounds);
    }

    private static void Expand(
        IPlanningKernel kernel,
        OracleNode node,
        long horizonMs,
        Span<PlanAction> candidates,
        List<OracleNode> destination)
    {
        var count = kernel.CandidateActions(node.State, candidates, out _);

        // 团辅是**硬要求**：单体木桩的自身伤害账里，战斗之声/光明神/猛者强击的即时威力近乎为零，
        // 纯最大化伤害的方案会把它们永远排掉（真机 "battle-voice=0" 就是这么来的）。
        // 这里把"已就绪就必打"写成搜索约束：只要这三件里有一件现在**真能落下去**，本轮就只展开它们；
        // 一件都落不下去（编织窗口已满、动画锁未结束）时不加约束，否则前沿会在一层里全部枯死。
        var mandatoryApplied = false;
        for (var index = 0; index < count && !mandatoryApplied; index++)
        {
            var action = candidates[index];
            mandatoryApplied = IsMandatoryBurst(action)
                && kernel.Apply(node.State, action, out _, out _);
        }

        for (var index = 0; index < count; index++)
        {
            var action = candidates[index];
            if (mandatoryApplied && !IsMandatoryBurst(action))
                continue;
            // 只走"包认得、且不带防御标签"的动作：内核的候选域还会给出职业职能技能
            // （repelling-shot / second-wind / 职能控制）——它们零威力却要动画锁，
            // 在纯伤害账里只会白占编织窗口（实测 150 秒的 oGCD 有一半消耗在这些上）。
            if (!action.IsWait
                && (!BardActions.TryFindByCanonicalId((uint)action.ActionId, out var known)
                    || BardActions.Of(known).Tags.HasFlag(BardActionTag.Defensive)))
                continue;
            if (!kernel.Apply(node.State, action, out var next, out var effectiveAtMs))
                continue;

            // 每格 GCD 最多两次编织：搜索原本允许能力技首尾相接（等待边只等动画锁），
            // 排出来的方案里出现过 2.5 秒内三发碎心箭 —— 世界里前两发之后就进复唱，第三发必丢。
            // 这条约束把"方案自认为能织几发"和"世界真的能织几发"对齐。
            var isWeave = action.Kind == PlanActionKind.Ogcd;
            if (isWeave && node.Weaves >= MaxWeavesPerGcd)
                continue;

            var reward = BardRewardModel.TransitionReward(
                node.State, action, node.State.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                continue;

            var move = new OracleMove(
                action.IsWait ? 0 : action.ActionId,
                action.Kind,
                effectiveAtMs);
            var weaves = action.Kind == PlanActionKind.Gcd
                ? 0
                : isWeave ? node.Weaves + 1 : node.Weaves;
            destination.Add(new OracleNode(
                next,
                node.Score + reward,
                new OraclePath(move, node.Path),
                weaves));
        }

        // 时间只能经"等待"前进，而内核自带的等待是"等到下一个 GCD 就绪"——那一步会跨过整个
        // 编织窗口，于是能力技在搜索里几乎排不进去（实测 150 秒只有 19 发 oGCD）。
        // 这里补一条"让动画锁走完"的等待（600 ms），它才是真实玩法里连续织入的时间粒度。
        if (node.State.AnimationLockRemainingMs > 0)
        {
            var lockAtMs = node.State.NowMs + node.State.AnimationLockRemainingMs;
            var lockWait = PlanAction.Wait(lockAtMs);
            if (kernel.IsLegal(node.State, lockWait, out _)
                && kernel.Apply(node.State, lockWait, out var unlocked, out var lockAtMsEffective))
            {
                var passive = BardRewardModel.PassiveValueOver(
                    node.State, node.State.NowMs, lockAtMsEffective);
                if (!float.IsNaN(passive))
                {
                    destination.Add(new OracleNode(
                        unlocked,
                        node.Score + passive,
                        new OraclePath(new OracleMove(0, PlanActionKind.Ogcd, lockAtMsEffective), node.Path)));
                }
            }
        }

        // 时间只能经"等待"候选前进：`AdvanceToNextEvent` 会一步跳到下一个到期/充能事件
        // （常常是 20–45 秒），把中间的 GCD 全部跳过——实测那样只排出 12 个 GCD。
    }

    private static bool IsMandatoryBurst(PlanAction action) =>
        !action.IsWait && action.ActionId is 101 or 118 or 25785;

    private static (List<OracleNode> Nodes, bool Truncated) TrimToBeam(
        List<OracleNode> expanded,
        long horizonMs)
    {
        var byKey = new Dictionary<(long State, long NowMs), OracleNode>(expanded.Count);
        foreach (var node in expanded)
        {
            var key = (node.State.ComputeCheapKey(), node.State.NowMs);
            if (byKey.TryGetValue(key, out var previous))
            {
                if (node.Score <= previous.Score)
                    continue;
                byKey[key] = node;
            }
            else
            {
                byKey[key] = node;
            }
        }

        var ranked = byKey.Values.ToList();
        var truncated = ranked.Count > BeamWidth;
        ranked.Sort((left, right) => CompareNodes(left, right, horizonMs));
        if (truncated)
            ranked.RemoveRange(BeamWidth, ranked.Count - BeamWidth);
        return (ranked, truncated);
    }

    private static int CompareNodes(OracleNode left, OracleNode right, long horizonMs)
    {
        var byScore = Estimate(right, horizonMs).CompareTo(Estimate(left, horizonMs));
        if (byScore != 0)
            return byScore;
        var byNow = left.State.NowMs.CompareTo(right.State.NowMs);
        if (byNow != 0)
            return byNow;
        return left.State.ComputeCheapKey().CompareTo(right.State.ComputeCheapKey());
    }

    // 排序用的启发式：累计收益 + **视界内已挂 DoT 的剩余跳伤** + **当前增伤乘区的存量**。
    //
    // 只按累计收益排序会让"现在补一次 DoT / 开一个爆发开关"永远输给"立刻打一发 220"——
    // 它们的收益要几十秒才结清，而束每一层都在裁剪，等不到结清就被丢掉了
    // （实测：只有 4 次 DoT 刷新、覆盖率 55%；团辅一次都没开）。
    // `HorizonScore` 补 DoT 存量，`ProductAt(now) - 1` 补"buff 还挂着"的即时乘区存量。
    // 它只决定"留哪 512 条"，不影响分数本身（分数始终是 ledger + 终点存量），所以不是第二套算术。
    private static float Estimate(OracleNode node, long horizonMs)
    {
        if (NoStockEstimate)
            return node.Score + BardRewardModel.HorizonScore(node.State, horizonMs);

        var now = node.State.NowMs;
        var gcdsLeft = Math.Max(0, (horizonMs - now) / Math.Max(1L, node.State.GcdDurationMs));
        var capped = Math.Min(12f, gcdsLeft);
        var product = BardDamageModifiers.ProductAt(node.State, now);
        var buffStock = float.IsNaN(product) ? 0f : Math.Max(0f, product - 1f) * 220f * capped;

        // 战斗之声那一类改的是**发动率**（直击/暴击），不在 `BardDamageModifiers` 里，
        // 于是它的瞬时乘区看起来是 1.0、候选排序里永远是零分。这里用同一个
        // `BardRateModifiers.ExpectedFactorAt` 的增量补回来（只用于排序）。
        var rate = BardRateModifiers.ExpectedFactorAt(node.State, now);
        var rateStock = float.IsNaN(rate)
            ? 0f
            : Math.Max(0f, rate / BardRateModifiers.BaseExpectedFactor - 1f) * 220f * capped;

        // 歌与资源不走 `DirectRewardOf`（它们的威力是 0，价值全在后续的诗心/尾声），
        // 只靠瞬时收益排序时永远会被剪掉。这里的折算只用于**排序**：
        // 一首歌约每 GCD 0.2 层诗心、每层按 100 威力；尾声每层 250 威力；诗心按 1/2/3 层的分档。
        var songStock = Gauge(node.State, PlanGaugeField.ActiveSong) > 0 ? 0.2f * 100f * capped : 0f;
        var coda = Gauge(node.State, PlanGaugeField.CodaMage)
            + Gauge(node.State, PlanGaugeField.CodaArmy)
            + Gauge(node.State, PlanGaugeField.CodaWanderer);
        var codaStock = coda * 250f;
        var repertoireStock = Gauge(node.State, PlanGaugeField.Repertoire) switch
        {
            0 => 0f,
            1 => 100f,
            2 => 220f,
            _ => 360f,
        };

        return node.Score
            + BardRewardModel.HorizonScore(node.State, horizonMs)
            + buffStock
            + rateStock
            + songStock
            + codaStock
            + repertoireStock;
    }

    // 对照实验开关：只按累计收益 + 到视界的 DoT 结清排序，不带任何存量项。
    // 用来量"手写存量项到底是在帮忙还是在把路带偏"（束越宽越差时，答案通常是后者）。
    private static readonly bool NoStockEstimate =
        Environment.GetEnvironmentVariable("BARD_ORACLE_NO_STOCK") is not null;

    private static int Gauge(in PlannerState state, PlanGaugeField field) =>
        state.TryGetGauge(field, out var value) ? value : 0;
}

/// <summary>束搜索的节点：状态 + 累计收益 + 路径链。</summary>
internal sealed class OracleNode
{
    public OracleNode(in PlannerState state, float score, OraclePath? path, int weaves = 0)
    {
        State = state;
        Score = score;
        Path = path;
        Weaves = weaves;
    }

    public PlannerState State { get; }

    /// <summary>本 GCD 内已经织入的能力技数（0..2）。</summary>
    public int Weaves { get; }

    public float Score { get; }

    public OraclePath? Path { get; }
}
