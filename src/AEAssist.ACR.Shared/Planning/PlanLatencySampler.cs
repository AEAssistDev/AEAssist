using System.Diagnostics;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一次基准的读数分布**：p50 / p95 / p99 / 最大值，加上分配量。
///
/// <para>
/// 分位数而不是平均值，因为实时性的问题是**尾部**：一次决策平均 3ms、
/// 但每 100 帧有一次 30ms，那一帧就会漏掉窗口，而平均值完全看不出来。
/// </para>
/// </summary>
public readonly record struct PlanLatencyDistribution(
    // 样本数。
    int Count,
    // 分位数（微秒）。
    double P50Microseconds,
    double P95Microseconds,
    double P99Microseconds,
    double MaxMicroseconds,
    // 每次决策的平均分配字节数。
    double MeanAllocatedBytes)
{
    /// <summary>一行可读读数（不含中文，进 CLI）。</summary>
    public readonly string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"n={Count} p50={P50Microseconds / 1000:F2}ms p95={P95Microseconds / 1000:F2}ms "
        + $"p99={P99Microseconds / 1000:F2}ms max={MaxMicroseconds / 1000:F2}ms "
        + $"alloc={MeanAllocatedBytes:F0}B");
}

/// <summary>
/// **性能基准的采样器**：把一串耗时读数折成分位数。
///
/// <para>
/// 它与 <see cref="PlanDeadline"/> 的分工：那个是**运行时**的预算（搜索用它决定何时停），
/// 本类型是**测量**工具（跑完之后统计）。两者都用微秒，但一个在热路径里、一个不在。
/// 它与 <see cref="PlanDeadline"/> 的分工：那个是**运行时**的预算（搜索用它决定何时停），
/// 本类型是**测量**工具（跑完之后统计）。两者都用微秒，但一个在热路径里、一个不在。
/// </para>
/// <para>
/// <b>关于 `AEAS0008`：本类型**没有豁免**，这是一个容易踩的坑。</b>
/// 我原先在这里写"它不在帧内跑，所以允许 `Stopwatch`"——**那句话是错的**。
/// 评审实测：在 `src/AEAssist.ACR.Shared` 里写一个 `Stopwatch.StartNew()`，
/// `AEAssist.ACR.BardAI` 立刻构建失败（`error AEAS0008`）。
/// 分析器把允许调用的所有者硬编码为 `AEAssist4.Framework.Services.Clock`，
/// **不存在任何"测量工具"例外**。
/// </para>
/// <para>
/// 本文件现在之所以干净，只是因为它**只使用 `Stopwatch` 类型做参数**、从不调 `StartNew`。
/// 计时发生在 `tools/AEAssist4.Planner.Cli`（不在分析器的扫描范围内）。
/// **不要在共享核心里加 `StartNew`**：那会破坏 ACR 包构建，而不是被豁免。
/// </para>
/// </summary>
public static class PlanLatencySampler
{
    /// <summary>
    /// 把读数折成分位数。
    /// </summary>
    /// <param name="microseconds">各次耗时（微秒）。会被就地排序。</param>
    /// <param name="meanAllocatedBytes">可选：每次决策的平均分配字节数。</param>
    public static PlanLatencyDistribution Summarize(
        double[] microseconds,
        double meanAllocatedBytes = 0)
    {
        ArgumentNullException.ThrowIfNull(microseconds);
        if (microseconds.Length == 0)
            return new PlanLatencyDistribution(0, 0, 0, 0, 0, meanAllocatedBytes);

        // 复制再排序：调用方的数组不该被这个函数改掉顺序（它可能还要用于别的统计）。
        var sorted = (double[])microseconds.Clone();
        Array.Sort(sorted);

        return new PlanLatencyDistribution(
            Count: sorted.Length,
            P50Microseconds: Quantile(sorted, 0.50),
            P95Microseconds: Quantile(sorted, 0.95),
            P99Microseconds: Quantile(sorted, 0.99),
            MaxMicroseconds: sorted[^1],
            MeanAllocatedBytes: meanAllocatedBytes);
    }

    /// <summary>
    /// **最近秩法**取分位数：`ceil(q * n) - 1`。
    ///
    /// <para>
    /// 用最近秩而不是插值，理由是这个数会被拿去和"一帧多少毫秒"比较——
    /// 一个**真实观测到的**读数比一个插值出来的数更适合当"最坏情况"。
    /// 插值会造出一个从未发生过的耗时，而实时性讨论的对象恰恰是"实际会发生多慢"。
    /// </para>
    /// </summary>
    private static double Quantile(double[] sorted, double quantile)
    {
        if (sorted.Length == 1)
            return sorted[0];

        var rank = (int)Math.Ceiling(quantile * sorted.Length) - 1;
        var index = Math.Clamp(rank, 0, sorted.Length - 1);
        return sorted[index];
    }
}
