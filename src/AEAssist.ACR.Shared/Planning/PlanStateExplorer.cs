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

        for (var index = 0; index < seeds.Length && written < destination.Length; index++)
        {
            var candidate = sampler.Walk(seeds[index], horizonMs, maxStepsPerWalk);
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
