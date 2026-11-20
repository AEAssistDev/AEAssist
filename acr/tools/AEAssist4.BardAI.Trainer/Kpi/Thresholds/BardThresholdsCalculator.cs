using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 相对门槛计算器：参考侧汇总（`brd-kpi-reference-summary` version 2）→ 门槛文件
/// （`brd-thresholds-v1`）。纯函数：不读文件、不读时钟、不建世界，输入只有汇总与几个命令行值。
///
/// 三条硬约束：
///  1. bootstrap 只用逐份值（`metrics[].values` / `perAction[].values`），不从均值或分位数造样本；
///   每行先校验 `|mean(values) − summary.mean| ≤ 1e-5`，不同源就抛（不许静默拿两批数算 CI）。
///  2. `n ≥ 10` 才出线（`explicit_rule`）；不足的写 `insufficient-samples` 且读数全 null。
///  3. 判定粒度与不可比动作取自 <see cref="BardThresholdsJudge"/>，不从汇总推。
/// </summary>
internal static class BardThresholdsCalculator
{
    /// <summary>默认副本映射：三个参考集各对一个 `Schedules/*.json` 的实战轴。</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultFightMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["reference"] = "lindwurm",
            ["reference-101"] = "m1s",
            ["reference-102"] = "m2s",
            // m2s 轴上的开发集（榜单 ranks 22–60）：`reference-102` 是留出集，调参只能看这一份。
            ["reference-102-dev"] = "m2s",
        };

    /// <summary>
    /// summary 的 mean / min / max 与逐份值的最大允许差（防两份不同源的数据拼成一份门槛）。
    /// 三个统计量与 `values` 都按同一个容差校验。
    /// </summary>
    public const double MeanTolerance = 1e-5;

    /// <summary>把一份参考侧汇总折成门槛文件。</summary>
    /// <param name="summary">`eval kpi-reference --json` 的汇总（version 2）。</param>
    /// <param name="gameVersion">游戏版本，只用于文件名与 JSON 的 `gameVersion`。</param>
    /// <param name="generatedOn">生成日期（`YYYY-MM-DD`，由命令行给，不读墙钟）。</param>
    /// <param name="sets">要出线的集；null / 空 = 汇总里的全部集（顺序不变）。</param>
    /// <param name="fightMap">集 → 副本 id；null = <see cref="DefaultFightMap"/>。</param>
    public static BardThresholds Calculate(
        BardReferenceKpiSummary summary,
        string gameVersion,
        string generatedOn,
        IReadOnlyList<string>? sets = null,
        IReadOnlyDictionary<string, string>? fightMap = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        RequireCompatibleSummary(summary);

        var selected = ResolveSets(summary, sets);
        var map = fightMap ?? DefaultFightMap;
        var fights = new List<BardThresholdsFight>(selected.Count);
        for (var index = 0; index < selected.Count; index++)
            fights.Add(BuildFight(selected[index], FightFor(selected[index].Name, map)));

        return new BardThresholds
        {
            GameVersion = gameVersion,
            GeneratedOn = generatedOn,
            FormulaVersion = BardKpiCalculator.FormulaVersion,
            FormulaHash = summary.FormulaHash,
            ResolutionMs = summary.ResolutionMs,
            Fights = fights,
        };
    }

    // schema / 版本 / 公式面三重校验：任何一条不符都说明"这份汇总不是当前构建算出来的"。
    private static void RequireCompatibleSummary(BardReferenceKpiSummary summary)
    {
        if (!string.Equals(summary.Schema, BardReferenceKpiSummary.SchemaName, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"summary schema '{summary.Schema}' is not '{BardReferenceKpiSummary.SchemaName}'.");
        }

        if (summary.Version != BardReferenceKpiSummary.SchemaVersion)
        {
            throw new ArgumentException(
                $"summary version {summary.Version}; this build reads version "
                + $"{BardReferenceKpiSummary.SchemaVersion} (the one that carries per-parse values).");
        }

        var currentHash = BardKpiCalculator.FormulaSurfaceHash();
        if (!string.Equals(summary.FormulaHash, currentHash, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"summary formulaHash '{summary.FormulaHash}' does not match the current "
                + $"BardKpiCalculator ({currentHash}).");
        }

        if (summary.Sets.Count == 0)
            throw new ArgumentException("summary carries no reference sets.");
    }

    // `--sets`：给定就按给定顺序（去重），不给 = 汇总里的全部集（顺序不变）；集名必须在汇总里。
    private static IReadOnlyList<BardReferenceKpiSetSummary> ResolveSets(
        BardReferenceKpiSummary summary,
        IReadOnlyList<string>? requested)
    {
        if (requested is null || requested.Count == 0)
            return summary.Sets;

        var selected = new List<BardReferenceKpiSetSummary>(requested.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < requested.Count; index++)
        {
            var name = requested[index];
            if (!seen.Add(name))
                continue;

            BardReferenceKpiSetSummary? match = null;
            for (var setIndex = 0; setIndex < summary.Sets.Count; setIndex++)
            {
                if (string.Equals(summary.Sets[setIndex].Name, name, StringComparison.Ordinal))
                {
                    match = summary.Sets[setIndex];
                    break;
                }
            }

            if (match is null)
                throw new ArgumentException($"set '{name}' is not present in the summary.");
            selected.Add(match);
        }

        return selected;
    }

    // 集不在映射里就抛：猜一个副本会让门槛挂到错的轴上（不许猜）。
    private static string FightFor(string setName, IReadOnlyDictionary<string, string> map)
    {
        if (!map.TryGetValue(setName, out var fight) || string.IsNullOrWhiteSpace(fight))
        {
            throw new ArgumentException(
                $"set '{setName}' has no fight mapping; add it with --fight-map=<set>=<fight>.");
        }

        return fight;
    }

    private static BardThresholdsFight BuildFight(BardReferenceKpiSetSummary set, string fight)
    {
        var metrics = new List<BardThresholdsMetric>(set.Metrics.Count);
        var byId = new Dictionary<string, BardThresholdsMetric>(StringComparer.Ordinal);
        var metricOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < set.Metrics.Count; index++)
        {
            var row = BuildMetricRow(fight, set.Metrics[index]);
            metrics.Add(row);
            byId[row.Id] = row;
            metricOrder[row.Id] = index;
        }

        // 输出顺序不信任输入：先按父指标的契约顺序，再按动作键 ordinal（契约写死的顺序）。
        var ordered = new List<BardReferenceKpiActionSummary>(set.PerAction);
        ordered.Sort((left, right) =>
        {
            var leftMetric = metricOrder.TryGetValue(left.Metric, out var leftIndex) ? leftIndex : int.MaxValue;
            var rightMetric = metricOrder.TryGetValue(right.Metric, out var rightIndex) ? rightIndex : int.MaxValue;
            return leftMetric != rightMetric
                ? leftMetric.CompareTo(rightMetric)
                : string.CompareOrdinal(left.Action, right.Action);
        });

        var perAction = new List<BardThresholdsAction>(ordered.Count);
        for (var index = 0; index < ordered.Count; index++)
        {
            var action = ordered[index];
            if (!byId.TryGetValue(action.Metric, out var parent))
            {
                throw new InvalidDataException(
                    $"perAction row {fight}/{action.Metric}/{action.Action} has no metric row in the summary.");
            }

            perAction.Add(BuildActionRow(fight, action, parent));
        }

        return new BardThresholdsFight
        {
            Fight = fight,
            Set = set.Name,
            Samples = set.Measured,
            Status = set.Measured < BardThresholds.MinimumSamples
                ? BardThresholds.InsufficientSamplesStatus
                : BardThresholds.MeasuredStatus,
            Metrics = metrics,
            PerAction = perAction,
        };
    }

    private static BardThresholdsMetric BuildMetricRow(string fight, BardReferenceKpiMetricSummary metric)
    {
        var judge = BardThresholdsJudge.ForMetric(metric.Id);
        var direction = metric.Direction;

        // 只报类没有单一 R：先判它，免得被 measured 分支当成可判读数。
        if (string.Equals(direction, "report", StringComparison.Ordinal))
        {
            return new BardThresholdsMetric
            {
                Id = metric.Id,
                Direction = direction,
                Unit = metric.Unit,
                Judge = judge,
                N = metric.N,
                Status = BardThresholds.ReportOnlyStatus,
                Reason = BardThresholds.ReportOnlyReason,
            };
        }

        // 掩码 / 两侧都未测 / 不适用：measured = 0 才有意义（有样本时门槛照出）。
        if (metric.N == 0)
        {
            if (metric.Untested > 0)
            {
                // 「两侧都未测」不是参考侧掩码：世界侧也没有这条的观测面（muse-gcds / control-blocked-gcds）。
                var bothSidesUntested = BardThresholdsJudge.IsBothSidesUntested(metric.Id);
                return new BardThresholdsMetric
                {
                    Id = metric.Id,
                    Direction = direction,
                    Unit = metric.Unit,
                    Judge = judge,
                    N = 0,
                    Status = bothSidesUntested ? BardThresholds.UntestedStatus : BardThresholds.MaskedStatus,
                    Reason = bothSidesUntested ? BardThresholds.UntestedReason : BardThresholds.MaskedReason,
                };
            }

            if (metric.NotApplicable > 0)
            {
                return new BardThresholdsMetric
                {
                    Id = metric.Id,
                    Direction = direction,
                    Unit = metric.Unit,
                    Judge = judge,
                    N = 0,
                    Status = BardThresholds.NotApplicableStatus,
                    Reason = BardThresholds.NotApplicableReason,
                };
            }
        }

        var values = RequireValues(fight, metric.Id, metric.N, metric.Mean, metric.Min, metric.Max, metric.Values);
        if (metric.N < BardThresholds.MinimumSamples)
        {
            return new BardThresholdsMetric
            {
                Id = metric.Id,
                Direction = direction,
                Unit = metric.Unit,
                Judge = judge,
                N = metric.N,
                Status = BardThresholds.InsufficientSamplesStatus,
                Reason = BardThresholds.InsufficientSamplesReason,
            };
        }

        var (low, high) = BardBootstrap.MeanConfidenceInterval(values, BardBootstrap.SeedFor(fight + "|" + metric.Id));
        return new BardThresholdsMetric
        {
            Id = metric.Id,
            Direction = direction,
            Unit = metric.Unit,
            Judge = judge,
            N = metric.N,
            // `r` 取汇总的 6 位均值：与读数表同一份数，避免第 6 位出现两边各round一次的差。
            R = Round(metric.Mean!.Value),
            Min = metric.Min,
            Max = metric.Max,
            Ci95Low = Round(low),
            Ci95High = Round(high),
            Status = BardThresholds.MeasuredStatus,
        };
    }

    private static BardThresholdsAction BuildActionRow(
        string fight,
        BardReferenceKpiActionSummary action,
        BardThresholdsMetric parent)
    {
        var incomparable = BardThresholdsJudge.IsIncomparableAction(action.Action);
        var judge = string.Equals(parent.Judge, BardThresholdsJudge.PerAction, StringComparison.Ordinal) && !incomparable
            ? BardThresholdsJudge.PerAction
            : BardThresholdsJudge.None;

        var values = RequireValues(
            fight, action.Metric + "/" + action.Action, action.N, action.Mean, action.Min, action.Max, action.Values);
        if (action.N < BardThresholds.MinimumSamples)
        {
            return new BardThresholdsAction
            {
                Metric = action.Metric,
                Action = action.Action,
                Direction = parent.Direction,
                Unit = action.Unit,
                Judge = judge,
                N = action.N,
                Status = BardThresholds.InsufficientSamplesStatus,
                Reason = BardThresholds.InsufficientSamplesReason,
            };
        }

        var (low, high) = BardBootstrap.MeanConfidenceInterval(
            values, BardBootstrap.SeedFor(fight + "|" + action.Metric + "|" + action.Action));
        return new BardThresholdsAction
        {
            Metric = action.Metric,
            Action = action.Action,
            Direction = parent.Direction,
            Unit = action.Unit,
            Judge = judge,
            N = action.N,
            R = Round(action.Mean!.Value),
            Min = action.Min,
            Max = action.Max,
            Ci95Low = Round(low),
            Ci95High = Round(high),
            Status = BardThresholds.MeasuredStatus,
            // 不可比动作保留读数，但判定降成 none；原因只在这类行上写。
            Reason = incomparable ? BardThresholdsJudge.IncomparableActionReason : null,
        };
    }

    // 逐份值与 summary 同源校验：缺 values / 个数不符 / 均值或 min/max 不符都抛，不拿两份数据拼门槛。
    private static IReadOnlyList<double> RequireValues(
        string fight,
        string key,
        int n,
        double? mean,
        double? min,
        double? max,
        IReadOnlyList<double>? values)
    {
        if (values is null)
        {
            throw new InvalidDataException(
                $"summary row {fight}/{key} has no per-parse values; version 2 requires values[].");
        }

        if (values.Count != n)
        {
            throw new InvalidDataException(
                $"summary row {fight}/{key}: n={n} but values.Count={values.Count}.");
        }

        if (n == 0)
            return values;

        if (mean is null || min is null || max is null)
        {
            throw new InvalidDataException(
                $"summary row {fight}/{key} has {n} values but no mean/min/max.");
        }

        var computed = MeanOf(values);
        if (Math.Abs(computed - mean.Value) > MeanTolerance)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"summary row {fight}/{key}: mean={mean.Value} disagrees with mean(values)={computed}."));
        }

        if (Math.Abs(min.Value - values[0]) > MeanTolerance)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"summary row {fight}/{key}: min={min.Value} disagrees with values[0]={values[0]}."));
        }

        if (Math.Abs(max.Value - values[^1]) > MeanTolerance)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"summary row {fight}/{key}: max={max.Value} disagrees with values[^1]={values[^1]}."));
        }

        return values;
    }

    private static double MeanOf(IReadOnlyList<double> values)
    {
        var sum = 0d;
        for (var index = 0; index < values.Count; index++)
            sum += values[index];
        return sum / values.Count;
    }

    private static double Round(double value) => Math.Round(value, 6);
}
