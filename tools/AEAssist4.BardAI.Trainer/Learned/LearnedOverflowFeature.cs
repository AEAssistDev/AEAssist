namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略（计划 §2 "溢出"特征）：距溢出 ÷ 距窗口。比值 &lt; 1 即"窗口到来之前先溢出"。
/// </summary>
public static class LearnedOverflowFeature
{
    /// <summary>距溢出无穷（不会溢出）或超出时按此值封顶（毫秒，2 分钟）。</summary>
    public const double OverflowCapMs = 120_000d;

    /// <summary>
    /// 距溢出 ≤ 0（已经溢出）返回 0；距溢出无穷按 <see cref="OverflowCapMs"/> 封顶；
    /// 距窗口不足 1 ms 按 1 ms 计，保证结果有限。
    /// </summary>
    public static double OverflowToWindowRatio(double distanceToOverflowMs, double distanceToWindowMs)
    {
        if (double.IsNaN(distanceToOverflowMs) || distanceToOverflowMs <= 0d)
            return 0d;
        var overflow = double.IsInfinity(distanceToOverflowMs)
            ? OverflowCapMs
            : Math.Min(distanceToOverflowMs, OverflowCapMs);
        var window = double.IsNaN(distanceToWindowMs) ? 1d : Math.Max(distanceToWindowMs, 1d);
        return overflow / window;
    }
}
