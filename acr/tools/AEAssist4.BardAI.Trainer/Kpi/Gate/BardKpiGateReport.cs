namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 只读门的汇总：逐行判定 + 各状态计数。计数按行（硬项与相对门槛各占一行，<c>dot-uptime</c> 会各出现一次），<c>missing</c> 与 <c>skip</c> 分开计；
/// <see cref="HasRegression"/> 决定 <c>--fail-on-regression</c> 的退出码，<c>below-mean</c>（比 <c>R</c> 差但仍在 95 % CI 内）不算回归。
/// </summary>
internal sealed class BardKpiGateReport
{
    /// <summary>逐行判定（顺序 = 场景顺序；场景内先阈值行、后硬项）。</summary>
    public required IReadOnlyList<BardKpiGateRow> Rows { get; init; }

    /// <summary>`pass` 行数。</summary>
    public required int Pass { get; init; }

    /// <summary>`below-mean` 行数（比 `R` 差、但在 95 % CI 内；只报不判红）。</summary>
    public required int BelowMean { get; init; }

    /// <summary>`regression` 行数。</summary>
    public required int Regression { get; init; }

    /// <summary>`skip` 行数（不含 `missing`）。</summary>
    public required int Skip { get; init; }

    /// <summary>`no-reference` 行数（合成场景）。</summary>
    public required int NoReference { get; init; }

    /// <summary>`missing` 行数（报告里没有这一行，提示人工看）。</summary>
    public required int Missing { get; init; }

    /// <summary>是否有回归；`--fail-on-regression` 只在它为真时退出 1。</summary>
    public bool HasRegression => Regression > 0;

    /// <summary>按行的状态算计数；顺序原样保留。</summary>
    public static BardKpiGateReport From(IReadOnlyList<BardKpiGateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var pass = 0;
        var belowMean = 0;
        var regression = 0;
        var skip = 0;
        var noReference = 0;
        var missing = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            switch (rows[index].Status)
            {
                case BardKpiGate.PassStatus:
                    pass++;
                    break;
                case BardKpiGate.BelowMeanStatus:
                    belowMean++;
                    break;
                case BardKpiGate.RegressionStatus:
                    regression++;
                    break;
                case BardKpiGate.MissingStatus:
                    missing++;
                    break;
                case BardKpiGate.NoReferenceStatus:
                    noReference++;
                    break;
                default:
                    skip++;
                    break;
            }
        }

        return new BardKpiGateReport
        {
            Rows = rows,
            Pass = pass,
            BelowMean = belowMean,
            Regression = regression,
            Skip = skip,
            NoReference = noReference,
            Missing = missing,
        };
    }
}
