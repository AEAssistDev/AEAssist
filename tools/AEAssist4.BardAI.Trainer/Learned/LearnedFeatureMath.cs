namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略特征的数值工具（纯函数）：截断、NaN 兜底、毫秒转整数。仅内部使用。
/// </summary>
internal static class LearnedFeatureMath
{
    // double→long 转换的安全上界（约 9e18，低于 long.MaxValue，避免溢出）。
    private const long LongLimitMs = 9_000_000_000_000_000_000L;

    /// <summary>截断到 [-1, 1]；NaN 视作 0。</summary>
    public static double ClampSigned(double value) => double.IsNaN(value) ? 0d : Math.Clamp(value, -1d, 1d);

    /// <summary>截断到 [0, max]；NaN 视作 0。</summary>
    public static double ClampRange(double value, double max) => double.IsNaN(value) ? 0d : Math.Clamp(value, 0d, max);

    /// <summary>
    /// 毫秒转 long：NaN 视作 0；±∞ 与超出安全范围的值饱和到 ±9e18；其余向零截断。
    /// </summary>
    public static long ToLongMs(double ms)
    {
        if (double.IsNaN(ms))
            return 0L;
        if (ms >= LongLimitMs)
            return LongLimitMs;
        if (ms <= -LongLimitMs)
            return -LongLimitMs;
        return (long)ms;
    }
}
