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
