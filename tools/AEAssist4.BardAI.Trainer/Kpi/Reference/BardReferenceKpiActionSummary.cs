namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 汇总 JSON 里"一个指标 × 一个动作"的读数（`sets[].perAction`）。
/// **指标级读数在真副本上会被"本场不该按的技能"占住**（例如单体场次里的死亡箭雨永远满层），
/// 所以 A6 要能按动作逐条比：这一节把每个指标下的**全部**逐动作行都摊开，不只挑空转类。
/// `n` 只数真的带这一行的报告；缺这行的报告（例如没出手过的技能没有 `first-use-offset` 行）不计数。
/// </summary>
internal sealed class BardReferenceKpiActionSummary
{
    /// <summary>父指标 id。</summary>
    public required string Metric { get; init; }

    /// <summary>动作键（`BardActions` 的 `Key`，例如 `rain-of-death`）。</summary>
    public required string Action { get; init; }

    /// <summary>单位（与父指标同一套）。</summary>
    public required string Unit { get; init; }

    /// <summary>样本数。</summary>
    public required int N { get; init; }

    /// <summary>均值（n = 0 时 null）。</summary>
    public required double? Mean { get; init; }

    /// <summary>最小值。</summary>
    public required double? Min { get; init; }

    /// <summary>最大值。</summary>
    public required double? Max { get; init; }

    /// <summary>中位数。</summary>
    public required double? Median { get; init; }

    /// <summary>p10（nearest-rank）。</summary>
    public required double? P10 { get; init; }

    /// <summary>p90（nearest-rank）。</summary>
    public required double? P90 { get; init; }

    /// <summary>逐份 measured 值（升序、6 位取整）；与指标行同一套取整。字段名 `values`。</summary>
    public IReadOnlyList<double> Values { get; init; } = [];

    /// <summary>从一组值算这一行；统计口径复用 <see cref="BardReferenceKpiMetricSummary"/>（同一份取整）。</summary>
    public static BardReferenceKpiActionSummary From(string metric, string action, string unit, List<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        // 方向只影响指标行的 `direction` 字段；逐动作行不带方向，这里给什么都不会落进 JSON。
        var stats = BardReferenceKpiMetricSummary.From(
            metric, unit, BardKpiDirection.Report, values, values.Count, untested: 0, notApplicable: 0);
        return new BardReferenceKpiActionSummary
        {
            Metric = metric,
            Action = action,
            Unit = unit,
            N = stats.N,
            Mean = stats.Mean,
            Min = stats.Min,
            Max = stats.Max,
            Median = stats.Median,
            P10 = stats.P10,
            P90 = stats.P90,
            Values = stats.Values,
        };
    }
}
