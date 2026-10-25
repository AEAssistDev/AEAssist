namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 命令共用的纯数值小工具：均值 / 最小 / 最大 / 中位数，以及报告里统一的四舍五入。
/// 没有状态、没有 IO——`eval --suite=` 与 `fflogs-benchmark` 的读数都从这里算，两处不会各算一套。
/// </summary>
internal static class Stats
{
    internal static double Mean(IReadOnlyList<double> values)
    {
        var total = 0d;
        foreach (var value in values)
            total += value;
        return values.Count == 0 ? 0 : total / values.Count;
    }

    internal static double Min(IReadOnlyList<double> values) => values.Count == 0 ? 0 : values.Min();

    internal static double Max(IReadOnlyList<double> values) => values.Count == 0 ? 0 : values.Max();

    internal static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.OrderBy(static value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2d;
    }

    internal static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);
}
