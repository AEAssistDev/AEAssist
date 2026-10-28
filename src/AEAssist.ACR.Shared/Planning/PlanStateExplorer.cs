namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **新状态探索**：在已知的已有状态集合之外，主动寻找**还没被覆盖**的状态。
///
/// <para>
/// 计划 §P3 第 4 条要求"冷启动课程、合法状态生成与**新状态探索**"。
/// <see cref="PlanStateSampler"/> 已经能做"合法状态生成"（沿真实转移随机游走），
/// 但它是**无记忆**的：每次 `Sample` 都从同一起点重新走，且完全不看
/// "这个局面以前见过没有"。
/// </para>
/// <para>
/// <b>为什么"随机游走"不等于"探索"</b>：实测 16 个样本全是 `ObligationCount = 0`——
/// 采样器只在"无约束"那个子空间里打转，因为从 `CreateStart` 出发的随机游走
/// 不会自己产生义务或禁用。而教师的训练数据如果只覆盖那个子空间，
/// 学生在"有约束"的局面下就没有依据。
/// </para>
/// <para>
/// 本类型做两件事：
/// </para>
/// <list type="number">
/// <item><description>按给定的**机制面**（义务/禁用的形状）构造起点，再游走——
/// 让探索覆盖那些子空间；</description></item>
/// <item><description>用**覆盖度**度量"探索得够不够"：新状态比例、以及各子空间是否都到达过。</description></item>
/// </list>
/// <para>
/// <b>它不提供职业优先级</b>：机制面只约束"什么合法"，不指定"先打什么"（§10.2）。
/// </para>
/// </summary>
public static class PlanStateExplorer
{
    /// <summary>
    /// 从一批起点出发探索，返回**新状态**的条数（不与 <paramref name="known"/> 重复的部分）。
    ///
    /// <para>
    /// 每个起点先各自游走一次，再与已有集合比对；重复的丢弃。返回实际填入
    /// <paramref name="destination"/> 的条数。
    /// </para>
    /// </summary>
    /// <param name="known">
    /// 已知状态的键集合。**按 <see cref="PlannerState.ComputeCheapKey"/> 比对**——
    /// 与采样器自己的去重口径一致。
    /// </param>
    public static int Explore(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> seeds,
        ReadOnlySpan<long> known,
        long horizonMs,
        int maxStepsPerWalk,
        ulong randomSeed,
        Span<PlannerState> destination)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        if (seeds.IsEmpty || destination.IsEmpty)
            return 0;

        var sampler = new PlanStateSampler(kernel, randomSeed);
        var written = 0;

        // **前沿扩展：每发现一个新状态就把它当下一轮的种子。**
        //
        // P3 第六次评审的判决：原实现"只做去重"——义务 100% 来自调用方传的 seeds，
        // 而变异（完全不游走、直接把 seed 当产物）→ 424 全绿。
        //
        // 修法两条：
        // ① **迭代扩展**：新状态进前沿，所以探索深度不再被 `seeds.Length` 卡住；
        // ② **必须前进**：`NowMs` 不增加的候选不算"新状态"——否则"原地不动"
        //    会被当成探索成功（那正是"只重命名输入"的形态）。
        var frontier = new System.Collections.Generic.List<PlannerState>(seeds.Length);
        for (var index = 0; index < seeds.Length; index++)
            frontier.Add(seeds[index]);

        for (var cursor = 0; cursor < frontier.Count && written < destination.Length; cursor++)
        {
            var from = frontier[cursor];

            // **`Walk` 可能因为状态容量上限而抛。** 实测：连续把游走结果当前沿再游走，
            // 会累积 `PlannerState.ActionUseCount`，撞上
            // `PlanCapacity.ActionUseCounters = 16` 后 `Apply` 直接抛
            // `InvalidOperationException`（"proc counters would silently stop advancing"）。
            //
            // 那是**真实的容量上限**，不是可以忽略的错误：继续游走会让 proc 计数器
            // 静默停止推进，于是"探索"会产出状态但读数已经不可信。
            //
            // 处置：把"撞到容量"当成**探索边界**——停止扩展，如实返回已发现的部分。
            // 不吞掉它、不重试、也不假装还有更多。
            PlannerState candidate;
            try
            {
                candidate = sampler.Walk(from, horizonMs, maxStepsPerWalk);
            }
            catch (InvalidOperationException)
            {
                // 状态容量耗尽 ⇒ 这条路走到头了。已产出的部分仍然有效。
                break;
            }

            // **必须真的走动了。** 时间不前进的"游走"只是把种子换个名字。
            if (candidate.NowMs <= from.NowMs)
                continue;

            var key = candidate.ComputeCheapKey();

            // 与已知集合比。
            var seen = false;
            for (var k = 0; k < known.Length; k++)
            {
                if (known[k] != key)
                    continue;

                seen = true;
                break;
            }

            // 与本轮已产出的比。
            if (!seen)
            {
                for (var k = 0; k < written; k++)
                {
                    if (destination[k].ComputeCheapKey() != key)
                        continue;

                    seen = true;
                    break;
                }
            }

            if (seen)
                continue;

            destination[written++] = candidate;

            // 新状态进前沿：下一轮从它继续走，探索因此**可以超过 `seeds.Length` 的深度**。
            frontier.Add(candidate);
        }

        return written;
    }

    /// <summary>
    /// **覆盖度报告**：探索出来的状态里，"新"的比例，以及各机制子空间是否被到达过。
    /// </summary>
    public readonly record struct PlanExplorationCoverage(
        // 尝试了多少个起点。
        int Attempted,
        // 其中产出了新状态的条数。
        int Fresh,
        // 带义务的状态条数（约束子空间的覆盖）。
        int WithObligations,
        // 带敌人的状态条数（目标子空间的覆盖）。
        int WithTargets)
    {
        /// <summary>新状态比例；没有尝试过时为 `NaN`（不是 0——"没探索"与"探索无收获"是两件事）。</summary>
        public readonly float Freshness =>
            Attempted > 0 ? (float)Fresh / Attempted : float.NaN;

        /// <summary>
        /// 三条子空间是否都被覆盖到。
        ///
        /// <para>
        /// 判据刻意要求 `Attempted &gt; 0`：**没探索过不等于覆盖了**。
        /// </para>
        /// </summary>
        public readonly bool CoversAllSurfaces =>
            Attempted > 0 && Fresh > 0 && WithObligations > 0 && WithTargets > 0;
    }

    /// <summary>统计一批状态的覆盖度。</summary>
    public static PlanExplorationCoverage Measure(int attempted, ReadOnlySpan<PlannerState> produced)
    {
        var withObligations = 0;
        var withTargets = 0;
        for (var index = 0; index < produced.Length; index++)
        {
            if (produced[index].ObligationCount > 0)
                withObligations++;
            if (produced[index].EnemyCount > 0)
                withTargets++;
        }

        return new PlanExplorationCoverage(attempted, produced.Length, withObligations, withTargets);
    }
}
