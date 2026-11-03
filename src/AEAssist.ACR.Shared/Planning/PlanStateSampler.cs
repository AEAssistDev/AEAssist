namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **合法状态生成器**：从起点出发在真实内核上随机游走，只产出**可达且合法**的状态。
///
/// <para>
/// 它服务 P3 的两条退出条件："冷启动课程"与"合法状态生成与新状态探索"。
/// 没有它，任何"在一批起点上对账"的做法都只能拿 <c>CreateStart()</c> 反复用——
/// 而那些起点全都长一个样（时间 0、满血、量谱全 0），于是"教师质量"只在
/// **一个点上**被量过。
/// </para>
/// <para>
/// <b>为什么不用"随手造一个 PlannerState"</b>：那会造出**不可达**的状态
/// （负 GCD、量谱与歌不自洽、复唱时刻在过去）。在这样的状态上跑 oracle，
/// 得到的 gap 没有意义——它量的是"从一个现实里不存在的局面出发能差多少"。
/// 本生成器只沿 <see cref="IPlanningKernel.IsLegal"/> + <see cref="IPlanningKernel.Apply"/>
/// 的边游走，所以每个产出状态都**至少有一条从起点到它的合法路径**。
/// </para>
/// <para>
/// <b>确定性</b>：随机源是自带的 SplitMix64，种子由调用方给。同一个种子在同一内核上
/// 逐位复现——这是本仓训练/评估路径的硬要求（同 seed 两跑逐位相同）。
/// 不用 <c>System.Random</c>：它的输出在不同 .NET 版本之间没有契约。
/// </para>
/// </summary>
public sealed class PlanStateSampler
{
    private readonly IPlanningKernel _kernel;
    private ulong _state;

    /// <summary>用给定种子构造。<paramref name="seed"/> 为 0 时取一个固定非零值。</summary>
    public PlanStateSampler(IPlanningKernel kernel, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        _kernel = kernel;
        _state = seed == 0 ? 0x9E37_79B9_7F4A_7C15UL : seed;
    }

    /// <summary>
    /// 从 <paramref name="start"/> 出发游走 <paramref name="maxSteps"/> 步以内，返回停下来的状态。
    ///
    /// <para>
    /// 每一步在**合法候选**里等概率取一个（含等待与推进边）。没有合法候选、或触到视界时提前停止。
    /// 提前停止**不是错误**：它说明这个起点走到头了，返回的状态仍然是一个合法状态。
    /// </para>
    /// </summary>
    /// <summary>
    /// 从 <paramref name="start"/> 出发随机游走 <paramref name="maxSteps"/> 步，返回**终点**。
    ///
    /// <para>
    /// **只给终点，不给途经点。** "想让 DoT 有机会被推老"这类需求不能靠加深这一步——
    /// 2026-11-03 实测 `--walk-steps 140` 把离线排序一致率从 0.8138 拉到 0.9452，
    /// 而在线从 `gain 115390 / gcd 242` 崩到 `26409 / gcd 37`：走得越远，交出来的状态
    /// 越不像"开局附近真实会出现的局面"，而生产侧每一场都从开局开始。
    /// 要造"挂着 DoT 且快到期"的局面，用真实转移去预铺（`PlanCurriculum.PrimeTargetDots`），
    /// 不要拿随机游走的深度换。
    /// </para>
    /// </summary>
    /// <param name="start">起点（通常是 <see cref="IPlanningKernel"/> 的起始状态）。</param>
    /// <param name="horizonMs">视界；游走不会越过它。</param>
    /// <param name="maxSteps">最多走几步。</param>
    public PlannerState Walk(in PlannerState start, long horizonMs, int maxSteps)
    {
        var state = start;
        if (maxSteps <= 0)
            return state;

        var candidates = new PlanAction[PlanCapacity.CandidateActions];
        // 合法下标缓冲开在循环外：`stackalloc` 在循环里会**逐轮**占栈，
        // 步数一多就爆（CA2014 抓到的正是这个）。
        Span<int> legal = stackalloc int[PlanCapacity.CandidateActions];

        for (var step = 0; step < maxSteps; step++)
        {
            if (_kernel.IsTerminal(state, horizonMs))
                break;

            var count = _kernel.CandidateActions(state, candidates, out _);
            if (count <= 0)
                break;

            // 收集**合法**候选的下标（`CandidateActions` 已经过滤过一次，但 `IsLegal`
            // 是契约里"能不能打"的权威判据，两处判据必须都过）。
            var legalCount = 0;
            for (var index = 0; index < count; index++)
            {
                if (_kernel.IsLegal(state, candidates[index], out _))
                    legal[legalCount++] = index;
            }

            if (legalCount == 0)
                break;

            var pick = candidates[legal[(int)(NextULong() % (ulong)legalCount)]];
            if (!_kernel.Apply(state, pick, out var next, out _))
                break;

            // **终止判据是"这一发有没有真的改变状态"，不是"时间有没有前进"，也不是 `ValueEquals`。**
            //
            // 评审 P3-2：原来是 `next.NowMs <= state.NowMs` ⇒ break。而真实诗人内核里
            // **28 个合法候选里有 27 个 Apply 之后 `NowMs` 不变**（瞬发动作只抬
            // `AnimationLockRemainingMs`），于是第一步就有 27/28 的概率退出，
            // 采样器在唯一真实域上**恒返回起点**（实测 seed 1/7/42 → `count=1, times=0`）。
            //
            // 但换成 `ValueEquals` 也是**错的**——我自己踩了这个：`PlannerState.ValueEquals`
            // 与 `ComputeCheapKey` **刻意不包含 `NowMs`**（它们比的是"同一局面"，
            // 而时刻由 `PlanStateVersions` 单独承载）。实测玩具内核走一步到 `NowMs=2500`
            // 之后两者仍判等 ⇒ 游走一步都走不动。
            //
            // 正确的判据是"这一发有没有推动**任何**机械量"：要么时刻前进，
            // 要么被 `Apply` 接受后 GCD/动画锁/量谱/复唱里有东西变了。
            // 用一个**只比时刻与几个机械标量**的判据，不用 `ValueEquals`（它不含时刻）。
            //
            // 2026-11-03 试过把这段换成 `ComputeCheapKey`（理由是它含敌人状态槽的
            // `ExpiresAtMs`/`DotSnapshot`，听起来更完整）：**读数逐位不变**
            // （`bundleHash=d9236ce2…`、`dotCoverage rows=39/289`）。
            // 因为给目标上 DoT 的 GCD 本来就会改 `GcdRemainingMs`，旧判据从来没挡住它——
            // `dotCoverage` 低的原因不在这一步。加一项"看起来更对"的判据而不比对逐位读数，
            // 就会把一个不存在的缺陷当成修好了。
            if (next.NowMs == state.NowMs
                && next.GcdRemainingMs == state.GcdRemainingMs
                && next.AnimationLockRemainingMs == state.AnimationLockRemainingMs
                && next.CastRemainingMs == state.CastRemainingMs
                && next.InFlightCount == state.InFlightCount)
            {
                break;
            }

            state = next;
        }

        return state;
    }

    /// <summary>
    /// 从 <paramref name="start"/> 出发，让**机制事件本身**把时间推到当前 DoT 快到期的那几档，
    /// 把途经状态交出来。
    ///
    /// <para>
    /// 存在的理由（2026-11-03 两次实测）：诗人 DoT 持续 45 000 ms，而六格课程的最大视界是
    /// 20 000 ms、`Sample` 又只交**终点** ⇒ 训练集里每一行带 DoT 的状态都是"刚挂上"的
    /// （`dotExpiry` 的 `<30s` 三个桶恒为 0），而 `iron-jaws`（3560）的全部价值就在
    /// "还剩几跳会被顶掉"上，端到端因此发 **0** 次（闭式基线 17 次）。
    /// </para>
    /// <para>
    /// **为什么不靠"游走得更深"。** 试过：`--walk-steps 140` 能把 `dotCoverage` 从
    /// `21/448` 提到 `248/487`、离线排序一致率从 `0.8138` 提到 `0.9452`，
    /// **但在线从 `gain=115390`、`gcd=242` 崩到 `26409`、`gcd=37`**。
    /// 原因不是过拟合，而是**分布变了**：随机策略走得越远，它交出来的状态越不像
    /// "开局附近真实会出现的局面"，而生产侧每一场都从开局开始。
    /// 加深采样是在用"离线更像话"换"在线更不像话"。
    /// </para>
    /// <para>
    /// 本方法走的是另一条路：**推进时间，不做决策**。挂上 DoT 之后一路
    /// <see cref="IPlanningKernel.AdvanceToNextEvent"/>，得到的就是"同一场战斗里
    /// DoT 自然老去"的那些状态——它是可达的、分布内的，而且必然经过快到期那一段。
    /// </para>
    /// </summary>
    /// <param name="start">起点（通常是刚挂上 DoT 的状态）。</param>
    /// <param name="horizonMs">视界；推进不会越过它。</param>
    /// <param name="destination">接收途经状态的缓冲；写满即停。</param>
    public int WalkDotAges(in PlannerState start, long horizonMs, Span<PlannerState> destination)
    {
        if (destination.IsEmpty)
            return 0;

        // 到了这几档就留一个状态：DoT 的决策价值正是在"还剩几跳"上分段。
        ReadOnlySpan<int> thresholds = [40_000, 30_000, 20_000, 10_000, 5_000];
        var next = 0;
        var state = start;
        var written = 0;

        // 步数上限只是防跑飞；正常由 `IsTerminal` 或"快照耗尽"收手。
        for (var step = 0; step < 256 && written < destination.Length; step++)
        {
            if (_kernel.IsTerminal(state, horizonMs))
                break;

            while (next < thresholds.Length && EarliestDotRemaining(state) < thresholds[next])
            {
                destination[written++] = state;
                next++;
                if (written >= destination.Length)
                    return written;
            }

            if (!_kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out _))
                break;

            if (advanced.NowMs <= state.NowMs)
                break;

            state = advanced;
        }

        // 走到视界尽头仍未跨完整段：把最后一个状态也留下，它至少是"更老"的。
        if (written < destination.Length && written == 0)
            destination[written++] = state;

        return written;
    }

    /// <summary>当前状态里最早到期的那条 DoT 还剩多久；没有 DoT 时返回 <see cref="long.MaxValue"/>。</summary>
    private static long EarliestDotRemaining(in PlannerState state)
    {
        var earliest = long.MaxValue;
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            var slot = state.Enemies[enemy];
            if (!slot.IsUsed)
                continue;

            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                var status = slot.Statuses[index];
                if (!status.IsUsed || !status.DotSnapshot.IsLocked || !status.IsActiveAt(state.NowMs))
                    continue;

                var remaining = status.RemainingAtMs(state.NowMs);
                if (remaining < earliest)
                    earliest = remaining;
            }
        }

        return earliest;
    }

    /// <summary>
    /// 从 <paramref name="start"/> 出发生成 <paramref name="count"/> 个**互不相同**的样本状态。
    ///
    /// <para>
    /// 去重按 <see cref="PlannerState.ComputeCheapKey"/>——**不按 <c>ValueEquals</c>**：
    /// 后者逐字段比（含内联数组），而这里要的是"不要拿同一个局面重复量"，
    /// 撞键是允许的（键相等不蕴含状态相等，但那只会让我们少收一个样本，
    /// 不会收进一个坏样本）。
    /// </para>
    /// <para>
    /// 产不满 <paramref name="count"/> 时**如实返回较少的个数**，不补、不重复。
    /// 调用方要据此知道"这个问题的状态空间就那么大"。
    /// </para>
    /// </summary>
    public int Sample(in PlannerState start, long horizonMs, int count, int maxStepsPerWalk, Span<PlannerState> destination)
    {
        if (count <= 0 || destination.IsEmpty)
            return 0;

        var limit = Math.Min(count, destination.Length);
        var written = 0;
        // 每个样本的游走步数递增：短游走给"开局附近"，长游走给"中后期"。
        // 全都用同一个步数会让样本挤在同一深度上，而教师要在各个深度都可信。
        // 尝试次数给足：游走步数是随机的，短步数会撞到同一个状态，`limit * 4` 会产不满。
        for (var attempt = 0; attempt < limit * 32 && written < limit; attempt++)
        {
            var steps = 1 + (int)(NextULong() % (ulong)Math.Max(1, maxStepsPerWalk));
            var state = Walk(start, horizonMs, steps);

            var key = state.ComputeCheapKey();
            var duplicate = false;
            for (var index = 0; index < written; index++)
            {
                if (destination[index].ComputeCheapKey() == key)
                {
                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
                continue;

            destination[written++] = state;
        }

        return written;
    }

    // SplitMix64：一个 64 位状态、无分配、跨平台逐位确定。
    // 不用 `System.Random`：它的算法在不同 .NET 版本之间没有契约，
    // 而"同 seed 两跑逐位相同"是本仓训练/评估路径的硬要求。
    private ulong NextULong()
    {
        _state += 0x9E37_79B9_7F4A_7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
        return z ^ (z >> 31);
    }
}
