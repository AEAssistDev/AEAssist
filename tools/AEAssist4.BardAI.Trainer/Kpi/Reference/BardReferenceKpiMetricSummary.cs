using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 汇总 JSON 里一个集 × 一个指标的读数：样本数 + 三个计数 + 六个统计量 + 逐份值。
/// `n` 只数 measured 的行；untested / notApplicable 各有一个计数，读者能自己把 n 与 parses 对上。
/// 浮点统一 <c>Math.Round(v, 6)</c>；`n = 0` 时六个统计量都是 null、<see cref="Values"/> 是空数组。
/// **`values` 是 bootstrap 的唯一输入**：它是逐份 measured 值（升序），不是从统计量反推的假样本。
/// </summary>
internal sealed class BardReferenceKpiMetricSummary
{
    /// <summary>契约指标 id。</summary>
    public required string Id { get; init; }

    /// <summary>契约单位。</summary>
    public required string Unit { get; init; }

    /// <summary>方向（`higher` / `lower` / `report`）。</summary>
    public required string Direction { get; init; }

    /// <summary>参与统计的样本数（= <see cref="Measured"/>）。</summary>
    public required int N { get; init; }

    /// <summary>这一集里该指标 status = measured 的报告数。</summary>
    public required int Measured { get; init; }

    /// <summary>这一集里该指标 status = untested 的报告数（含参考侧掩码）。</summary>
    public required int Untested { get; init; }

    /// <summary>这一集里该指标 status = not-applicable 的报告数。</summary>
    public required int NotApplicable { get; init; }

    /// <summary>均值（n = 0 时 null）。</summary>
    public required double? Mean { get; init; }

    /// <summary>最小值。</summary>
    public required double? Min { get; init; }

    /// <summary>最大值。</summary>
    public required double? Max { get; init; }

    /// <summary>中位数（偶数个取中间两个的均值）。</summary>
    public required double? Median { get; init; }

    /// <summary>p10（nearest-rank）。</summary>
    public required double? P10 { get; init; }

    /// <summary>p90（nearest-rank）。</summary>
    public required double? P90 { get; init; }

    /// <summary>
    /// 逐份 measured 值（升序、6 位取整）；`n = 0` 时是空数组。字段名 `values`。
    /// 读方不许拿 mean / 分位数造样本（A6 的 bootstrap 只对这份重采样）。
    /// </summary>
    public IReadOnlyList<double> Values { get; init; } = [];

    /// <summary>从一组 measured 值算这一行；<paramref name="values"/> 会被就地排序（调用方传入副本）。</summary>
    public static BardReferenceKpiMetricSummary From(
        string id,
        string unit,
        BardKpiDirection direction,
        List<double> values,
        int measured,
        int untested,
        int notApplicable)
    {
        ArgumentNullException.ThrowIfNull(values);
        var directionToken = direction switch
        {
            BardKpiDirection.Higher => "higher",
            BardKpiDirection.Lower => "lower",
            _ => "report",
        };

        if (values.Count == 0)
        {
            return new BardReferenceKpiMetricSummary
            {
                Id = id,
                Unit = unit,
                Direction = directionToken,
                N = 0,
                Measured = measured,
                Untested = untested,
                NotApplicable = notApplicable,
                Mean = null,
                Min = null,
                Max = null,
                Median = null,
                P10 = null,
                P90 = null,
                Values = [],
            };
        }

        values.Sort();
        var sum = 0d;
        for (var index = 0; index < values.Count; index++)
            sum += values[index];
        var snapshot = new double[values.Count];
        for (var index = 0; index < values.Count; index++)
            snapshot[index] = Round(values[index]);

        return new BardReferenceKpiMetricSummary
        {
            Id = id,
            Unit = unit,
            Direction = directionToken,
            N = values.Count,
            Measured = measured,
            Untested = untested,
            NotApplicable = notApplicable,
            Mean = Round(sum / values.Count),
            Min = Round(values[0]),
            Max = Round(values[^1]),
            Median = Round(MedianOf(values)),
            P10 = Round(NearestRank(values, 10)),
            P90 = Round(NearestRank(values, 90)),
            Values = snapshot,
        };
    }

    private static double MedianOf(List<double> sorted) => sorted.Count % 2 == 1
        ? sorted[sorted.Count / 2]
        : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2d;

    // nearest-rank：rank = ceil(p/100 × n)，取第 rank 个（1 起）。
    private static double NearestRank(List<double> sorted, int percent)
    {
        var rank = (int)Math.Ceiling(percent / 100d * sorted.Count);
        var index = Math.Clamp(rank - 1, 0, sorted.Count - 1);
        return sorted[index];
    }

    private static double Round(double value) => Math.Round(value, 6);

    /// <summary>一行摘要（控制台 / 报告用）：`id n=20 mean=0.98 [0.93..1.02]`。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Id} n={N} mean={Format(Mean)} [{Format(Min)}..{Format(Max)}]");

    private static string Format(double? value) =>
        value is { } number ? number.ToString("0.######", CultureInfo.InvariantCulture) : "n/a";
}
