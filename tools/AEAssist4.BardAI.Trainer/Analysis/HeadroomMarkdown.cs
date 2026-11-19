using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 的 Markdown 报告：中文，读数在前、口径在后。
///
/// <para>
/// 每一类的报告单独出一份（`headroom-{category}.md`）；两类合起来的判决写在
/// `artifacts/analysis/headroom.md` 里，由人按这份读数汇总，不在这里自动拼。
/// </para>
/// </summary>
internal static class HeadroomMarkdown
{
    /// <summary>写报告。</summary>
    public static void Write(HeadroomReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        var target = RepositoryPath.Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, Render(report));
    }

    /// <summary>渲染（测试可以直接对着字符串断言）。</summary>
    public static string Render(HeadroomReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder(32 * 1024);
        var invariant = CultureInfo.InvariantCulture;
        var table = report.Table;
        var verdict = report.Verdict;
        var baselineSum = report.BaselinePrefix;

        builder.AppendLine(string.Create(invariant, $"# {report.CategoryLabel}：可兑现余量（`{report.Category}`）"));
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"表的哈希 `{table.Hash}`；{table.Entries} 条、{table.DistinctKeys} 个不同键（粗键 {table.DistinctCoarseKeys} 个），"
            + $"链长 {report.Slots}，构建 {table.BuildSeconds:0.0} 秒、{table.Replays} 次重放。"));
        builder.AppendLine();

        builder.AppendLine("## 结论");
        builder.AppendLine();
        builder.AppendLine(string.Create(invariant, $"**{VerdictText(verdict.Verdict)}**。{verdict.Rationale}"));
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"- 逐点上界（表内差额相加，各点互斥）：{verdict.OfflineDelta:+0.##;-0.##;0}（{verdict.OfflinePercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 单点采纳（原轨迹上只改一个点，仍按原轨迹读后续）：{verdict.EarlyDelta:+0.##;-0.##;0}（{verdict.EarlyPercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 同时采纳整场（键表命中就钉住、后续跟着重跑）：{verdict.RealizedDelta:+0.##;-0.##;0}（{verdict.RealizedPercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 时刻锚定同时采纳（oracle 上界参照，知道每个点在什么时候）：{verdict.OracleDelta:+0.##;-0.##;0}（{verdict.OraclePercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 判据（跑之前写下）：可兑现收益 &lt; {report.Criteria.NoisePercent:0.0}% 判「不做」，"
            + $"{report.Criteria.NoisePercent:0.0}%~{report.Criteria.IntegratePercent:0.0}% 判「低优先级」，"
            + $"&gt; {report.Criteria.IntegratePercent:0.0}% 判「值得接入」；本次落在 **{verdict.Verdict}**。"));
        builder.AppendLine();

        builder.AppendLine("## 这一类的「更好替代」长什么样");
        builder.AppendLine();
        builder.AppendLine(StructureText(report.Category));
        builder.AppendLine();
        var aboveNoise = report.CensusPoints.Where(static point => point.AboveNoise).ToArray();
        if (aboveNoise.Length == 0)
        {
            builder.AppendLine("普查里没有超噪声的点：这一类的每个点都找不到比基线更好的替代。");
        }
        else
        {
            builder.AppendLine("| 结构 | 点数 | 平均 Δ | 最大 Δ | Δ 之和 | 例 |");
            builder.AppendLine("|---|---:|---:|---:|---:|---|");
            foreach (var group in aboveNoise
                .GroupBy(static point => point.Structure, StringComparer.Ordinal)
                .OrderByDescending(static group => group.Sum(static point => point.Delta)))
            {
                var rows = group.ToArray();
                var example = rows.OrderByDescending(static point => point.Delta).First();
                builder.AppendLine(string.Create(
                    invariant,
                    $"| {HeadroomCategory.StructureLabel(group.Key)} | {rows.Length} | "
                    + $"{rows.Average(static point => point.Delta):+0.##;-0.##;0} | "
                    + $"{rows.Max(static point => point.Delta):+0.##;-0.##;0} | "
                    + $"{rows.Sum(static point => point.Delta):+0.##;-0.##;0} | "
                    + $"{example.Set} #{example.Cast} {example.Selected} → {example.Best} |"));
            }

            builder.AppendLine();
            builder.AppendLine(string.Create(
                invariant,
                $"超噪声点 {aboveNoise.Length}/{report.CensusPoints.Length} 个，差额合计 "
                + $"{aboveNoise.Sum(static point => point.Delta):+0.##;-0.##;0}——这是**逐点**的和，不可加，"
                + $"它只说明「每一个点单独看都有余量」，不说明「同时采纳还剩多少」。"));
        }

        builder.AppendLine();
        builder.AppendLine("## 三档读数（按集）");
        builder.AppendLine();
        builder.AppendLine("| 集 | 基线前缀 | 逐点上界 | 单点采纳 | 同时采纳 | Δ% | oracle | Δ% |");
        builder.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var baseline in report.Baselines)
        {
            var adopt = report.Adopt.First(run => string.Equals(run.Set, baseline.Set, StringComparison.Ordinal));
            var oracle = report.Oracle.First(run => string.Equals(run.Set, baseline.Set, StringComparison.Ordinal));
            var offline = report.Points
                .Where(point => string.Equals(point.Set, baseline.Set, StringComparison.Ordinal))
                .Sum(static point => point.Delta);
            var early = report.Early
                .Where(row => string.Equals(row.Set, baseline.Set, StringComparison.Ordinal))
                .Sum(static row => row.RealizedDelta);
            builder.AppendLine(string.Create(
                invariant,
                $"| {baseline.Set} | {baseline.Prefix:0.##} | {offline:+0.##;-0.##;0} | {early:+0.##;-0.##;0} | "
                + $"{adopt.Delta:+0.##;-0.##;0} | {adopt.DeltaPercent:+0.0000;-0.0000;0.0000} | "
                + $"{oracle.Delta:+0.##;-0.##;0} | {oracle.DeltaPercent:+0.0000;-0.0000;0.0000} |"));
        }

        builder.AppendLine(string.Create(
            invariant,
            $"| 合计 | {baselineSum:0.##} | {verdict.OfflineDelta:+0.##;-0.##;0} | {verdict.EarlyDelta:+0.##;-0.##;0} | "
            + $"{verdict.RealizedDelta:+0.##;-0.##;0} | {verdict.RealizedPercent:+0.0000;-0.0000;0.0000} | "
            + $"{verdict.OracleDelta:+0.##;-0.##;0} | {verdict.OraclePercent:+0.0000;-0.0000;0.0000} |"));
        builder.AppendLine();
        builder.AppendLine("判据只看「同时采纳」那一列：逐点上界与单点采纳都按原轨迹量，各点互斥，加起来不是可兑现的收益。");
        builder.AppendLine();

        builder.AppendLine("## 普查（点面规模）");
        builder.AppendLine();
        builder.AppendLine("| 集 | 窗口内点 | 有正替代 | 超噪声 | 逐点差额和 | 占该集前缀 | 窗口外跳过 |");
        builder.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var census in report.Census)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {census.Set} | {census.Points} | {census.Positive} | {census.AboveNoise} | "
                + $"{census.SumDelta:+0.##;-0.##;0} | {census.SumDeltaPercent:+0.0000;-0.0000;0.0000}% | {census.OutsideWindow} |"));
        }

        builder.AppendLine();
        builder.AppendLine("普查用 1 槽、不建表：它的唯一作用是认定命中点（正替代超噪声线）并报出这一类的点面规模；"
            + "命中点之外的差额不进表、不进委托。");
        builder.AppendLine();

        builder.AppendLine("## 逐点明细（超噪声点）");
        builder.AppendLine();
        if (aboveNoise.Length == 0)
        {
            builder.AppendLine("无。");
        }
        else
        {
            builder.AppendLine("| 集 | 施放 | 时刻 | 窗内 | 选中 | 域 | 替代 | 差额 | Δ% | 结构 |");
            builder.AppendLine("|---|---:|---:|---|---|---:|---|---:|---:|---|");
            foreach (var point in aboveNoise.OrderByDescending(static point => point.Delta))
            {
                builder.AppendLine(string.Create(
                    invariant,
                    $"| {point.Set} | #{point.Cast} | {Time(point.AtMs)} | {(point.InBurstWindow ? "是" : "否")} | "
                    + $"{point.Selected} | {point.Domain} | {point.Best} | {point.Delta:+0.##;-0.##;0} | "
                    + $"{point.DeltaPercent:+0.0000;-0.0000;0.0000} | {HeadroomCategory.StructureLabel(point.Structure)} |"));
            }
        }

        builder.AppendLine();
        builder.AppendLine("## 表");
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"文件 `{table.File}`（schema `{table.FileSchema}`），{table.Entries} 条、{table.DistinctKeys} 个键、"
            + $"同键重复 {table.Duplicates} 条、同键不同最优序列 {table.Conflicts} 条。"));
        builder.AppendLine();
        builder.AppendLine("| 集 | 施放 | 时刻 | 域 | 基线 | 表值 | Δ | 叶子 | 链 |");
        builder.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var point in report.Points)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {point.Set} | #{point.Cast} | {Time(point.AtMs)} | {point.Domain} | {point.Baseline:0.##} | "
                + $"{point.Best:0.##} | {point.Delta:+0.##;-0.##;0} | {point.Leaves} | {point.Sequence} |"));
        }

        builder.AppendLine();
        builder.AppendLine("## 基线");
        builder.AppendLine();
        builder.AppendLine("| 集 | 轴 | 前缀 | 整场 | 决策哈希 | 施放段 | 本类点 | 相位窗 | 相位不符 |");
        builder.AppendLine("|---|---|---:|---:|---|---:|---:|---|---:|");
        foreach (var baseline in report.Baselines)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {baseline.Set} | {baseline.Landscape} | {baseline.Prefix:0.##} | {baseline.Whole:0.##} | "
                + $"`{baseline.DecisionHash}` | {baseline.Segments} | {baseline.CategoryPoints} | "
                + $"{baseline.PhaseWindows} | {baseline.PhaseMismatches} |"));
        }

        builder.AppendLine();
        builder.AppendLine("## 命中率");
        builder.AppendLine();
        builder.AppendLine("| 集 | 模式 | 查表段 | 命中 | 过期 | 强制 | 半路放弃 | 与生产不同 |");
        builder.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|");
        foreach (var run in report.Shadow.Concat(report.Adopt))
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {run.Set} | {run.Mode} | {run.Lookups} | {run.Hits} | {run.Stale} | {run.Forced} | "
                + $"{run.Abandoned} | {run.Diffs} |"));
        }

        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"影子一共 {report.Shadow.Sum(static run => run.Lookups)} 个查表段、"
            + $"{report.Shadow.Sum(static run => run.Hits)} 次命中；"
            + $"影子必须与基线逐位相同（见自检），否则装饰器已经改变了轨迹。"
            + $"oracle 的 {report.Oracle.Sum(static run => run.AnchorMisses)} 个锚点没落在它该落的那一段上。"));
        builder.AppendLine();

        builder.AppendLine("## 逐点提前采纳");
        builder.AppendLine();
        builder.AppendLine("| 集 | 施放 | 表内 Δ | 实得 Δ | 钉住 | 链 |");
        builder.AppendLine("|---|---:|---:|---:|---|---|");
        foreach (var early in report.Early.OrderByDescending(static row => row.RealizedDelta))
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {early.Set} | #{early.Cast} | {early.TableDelta:+0.##;-0.##;0} | "
                + $"{early.RealizedDelta:+0.##;-0.##;0} | {(early.Applied ? "是" : "否")} | {early.Sequence} |"));
        }

        var diverged = report.Early.Count(static row => Math.Abs(row.RealizedDelta - row.TableDelta) > 1e-6);
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"逐点提前采纳合计 {verdict.EarlyDelta:+0.##;-0.##;0}，表里这些点的差额合计 "
            + $"{report.Early.Sum(static row => row.TableDelta):+0.##;-0.##;0}；" + $"{diverged}/{report.Early.Length} 个点的实得与表内差额对不上。"));
        builder.AppendLine();

        builder.AppendLine("## 自检");
        builder.AppendLine();
        builder.AppendLine("| 项 | 通过 | 读数 |");
        builder.AppendLine("|---|---|---|");
        foreach (var check in report.Verification)
            builder.AppendLine(string.Create(invariant, $"| {check.Name} | {(check.Ok ? "是" : "否")} | {check.Detail} |"));

        builder.AppendLine();
        builder.AppendLine("## 口径与限制");
        builder.AppendLine();
        foreach (var note in report.Notes)
            builder.AppendLine($"- {note}");
        builder.AppendLine(string.Create(
            invariant,
            $"- 运行参数：{report.Command}（sets={string.Join(',', report.Sets)} landscape={report.Landscape} "
            + $"prefixMs={report.PrefixMs} slack={report.AdvanceSlackMs} threads={report.Threads} "
            + $"maxReplays={report.MaxReplays} slots={report.Slots} verifyFull={report.VerifyFullLength}）。"));

        builder.AppendLine();
        builder.AppendLine("## 总结");
        builder.AppendLine();
        builder.AppendLine(Summary(report));
        return builder.ToString();
    }

    // 这一类的替代结构为什么长这样：结论与机制，不写过程。
    private static string StructureText(string category) => category switch
    {
        HeadroomCategory.DotRefresh =>
            "DoT 刷新的「更好替代」有两种，都受同一条约束：一个 GCD 只有一格。其一是在这一格改打别的"
            + "（填充、另一条 DoT、绝峰箭/爆裂箭），把刷新挪到下一格——省下的是一格 GCD 的机会成本；"
            + "其二是同一发 DoT 换个目标（多目标时刷新另一只）。两者互斥：同一格里只能选一个动作，"
            + "而且把刷新挪后会让下一次刷新也整体后移，所以逐点差额相加一定会高估。",
        HeadroomCategory.BurstGcd =>
            "爆发窗内 GCD 槽的「更好替代」在窗内是**换顺序与取舍**：窗内可打的 GCD 就那几发"
            + "（窗口 GCD、爆发资源转化出来的那几发、填充），把某一发提前或推后，换的是它们在窗内的"
            + "先后与是否被挤出窗——不是换成窗外的动作（窗外动作在窗内本来就打不出去），也不是换目标"
            + "（单体目标不变）。因此它的收益上限由「窗内这几发 GCD 的全排列」决定，而不是由"
            + "「每格各自最优」决定；一个窗只有固定几格，两点同时改就会互相挤掉。",
        _ => "",
    };

    // 结论一句话。
    private static string VerdictText(string verdict) => verdict switch
    {
        "none" => "不做",
        "candidate" => "低优先级",
        _ => "值得接入",
    };

    // 150 字以内的总结。
    private static string Summary(HeadroomReport report)
    {
        var verdict = report.Verdict;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{report.CategoryLabel}：普查 {report.CensusPoints.Length} 点，超噪声 {report.CensusPoints.Count(static point => point.AboveNoise)} 点；"
            + $"逐点上界 {verdict.OfflinePercent:+0.000;-0.000;0.000}%，单点采纳 {verdict.EarlyPercent:+0.000;-0.000;0.000}%，"
            + $"同时采纳整场 {verdict.RealizedPercent:+0.000;-0.000;0.000}%（oracle {verdict.OraclePercent:+0.000;-0.000;0.000}%）。"
            + $"判据落在「{VerdictText(verdict.Verdict)}」。");
    }

    // 毫秒转 m:ss.mmm。
    private static string Time(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(milliseconds);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)span.TotalMinutes}:{span.Seconds:00}.{span.Milliseconds:000}");
    }
}
