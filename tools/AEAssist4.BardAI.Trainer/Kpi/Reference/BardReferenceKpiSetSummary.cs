namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 汇总 JSON 里的一个参考集：跑了多少条、出报告多少条、缺多少条、逐条跳过原因、逐指标统计。
/// 指标顺序 = 契约顺序（取自第一条 measured 报告）；集内一条都没测出来时是空数组——
/// 那种集退出码是 2，不是"0 条也算通过"。
/// </summary>
internal sealed class BardReferenceKpiSetSummary
{
    /// <summary>集名（`reference` / `reference-101` / `reference-102`）。</summary>
    public required string Name { get; init; }

    /// <summary>这一集的参考序列条数（**总数**，不受 `--limit` 影响）。</summary>
    public required int Parses { get; init; }

    /// <summary>实际跑过的条数（`--limit` 之后；不给 `--limit` 时等于 <see cref="Parses"/>）。</summary>
    public required int Considered { get; init; }

    /// <summary>出了报告的条数。</summary>
    public required int Measured { get; init; }

    /// <summary>
    /// 没出报告的条数 = <see cref="Parses"/> − <see cref="Measured"/>：**含 `--limit` 没跑的**，
    /// 这样 `--require-full --limit=1` 不会假绿（`<see cref="Skipped"/>` 只列跑过且跳过的）。
    /// </summary>
    public required int Missing { get; init; }

    /// <summary>逐条跳过原因（按 rank 升序）。</summary>
    public IReadOnlyList<BardReferenceKpiSkippedParse> Skipped { get; init; } = [];

    /// <summary>逐指标统计（顺序 = 契约顺序）。</summary>
    public IReadOnlyList<BardReferenceKpiMetricSummary> Metrics { get; init; } = [];

    /// <summary>
    /// 逐指标 × 逐动作统计（顺序 = 指标顺序、动作键 ordinal）。指标级读数会被"本场不该按的技能"占住，
    /// 所以 A6 比相对门槛时要能落到动作这一层。
    /// </summary>
    public IReadOnlyList<BardReferenceKpiActionSummary> PerAction { get; init; } = [];

    /// <summary>用一个集里所有 measured 的报告算这一节；每条 <paramref name="reports"/> 都已算完。</summary>
    /// <param name="name">集名。</param>
    /// <param name="parses">序列总条数。</param>
    /// <param name="considered">实际跑过的条数（`--limit` 之后）。</param>
    /// <param name="reports">出了报告的那些（按 rank 升序）。</param>
    /// <param name="skipped">跑过但跳过的那些（按 rank 升序）。</param>
    public static BardReferenceKpiSetSummary From(
        string name,
        int parses,
        int considered,
        IReadOnlyList<BardKpiReport> reports,
        IReadOnlyList<BardReferenceKpiSkippedParse> skipped)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(skipped);

        var metrics = new List<BardReferenceKpiMetricSummary>();
        var perAction = new List<BardReferenceKpiActionSummary>();
        if (reports.Count > 0)
        {
            // 指标顺序与单位 / 方向取第一条报告（同一计算器，所有报告的指标行同序同形）；
            // 之后按 id 取值。缺行 = 装配 bug，当场抛，不静默少一列。
            var template = reports[0];
            for (var index = 0; index < template.Metrics.Count; index++)
            {
                var id = template.Metrics[index].Id;
                var values = new List<double>(reports.Count);
                var measured = 0;
                var untested = 0;
                var notApplicable = 0;
                for (var reportIndex = 0; reportIndex < reports.Count; reportIndex++)
                {
                    var metric = reports[reportIndex].Metric(id)
                        ?? throw new InvalidOperationException(
                            $"Reference KPI report {reportIndex} is missing metric '{id}' (assembly bug).");
                    switch (metric.Status)
                    {
                        case BardKpiStatus.Measured when metric.Value is { } value:
                            measured++;
                            values.Add(value);
                            break;
                        case BardKpiStatus.Measured:
                            throw new InvalidOperationException(
                                $"Reference KPI metric '{id}' is measured without a value (assembly bug).");
                        case BardKpiStatus.Untested:
                            untested++;
                            break;
                        default:
                            notApplicable++;
                            break;
                    }
                }

                metrics.Add(BardReferenceKpiMetricSummary.From(
                    id, template.Metrics[index].Unit, template.Metrics[index].Direction,
                    values, measured, untested, notApplicable));

                CollectPerAction(id, reports, perAction);
            }
        }

        return new BardReferenceKpiSetSummary
        {
            Name = name,
            Parses = parses,
            Considered = considered,
            Measured = reports.Count,
            Missing = Math.Max(0, parses - reports.Count),
            Skipped = skipped,
            Metrics = metrics,
            PerAction = perAction,
        };
    }

    // 逐动作行：同一个指标下按动作键 ordinal 排序，所有带该行的报告都参与（缺行不计数）。
    private static void CollectPerAction(
        string metric,
        IReadOnlyList<BardKpiReport> reports,
        List<BardReferenceKpiActionSummary> destination)
    {
        var values = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var reportIndex = 0; reportIndex < reports.Count; reportIndex++)
        {
            var rows = reports[reportIndex].PerAction;
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var row = rows[rowIndex];
                if (!string.Equals(row.Metric, metric, StringComparison.Ordinal))
                    continue;
                if (!values.TryGetValue(row.Action, out var bucket))
                {
                    bucket = new List<double>(reports.Count);
                    values[row.Action] = bucket;
                    units[row.Action] = row.Unit;
                }

                bucket.Add(row.Value);
            }
        }

        foreach (var pair in values)
            destination.Add(BardReferenceKpiActionSummary.From(metric, pair.Key, units[pair.Key], pair.Value));
    }
}
