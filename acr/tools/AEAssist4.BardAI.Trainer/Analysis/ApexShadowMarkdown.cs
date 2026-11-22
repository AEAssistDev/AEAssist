using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow` 的 Markdown 报告：中文，读数在前、口径在后。
/// </summary>
internal static class ApexShadowMarkdown
{
    /// <summary>写报告。</summary>
    public static void Write(ApexShadowReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        var target = RepositoryPath.Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, Render(report));
    }

    /// <summary>渲染（测试可以直接对着字符串断言）。</summary>
    public static string Render(ApexShadowReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder(16 * 1024);
        var table = report.Table;
        var verdict = report.Verdict;
        var invariant = CultureInfo.InvariantCulture;

        builder.AppendLine("# 绝峰箭可达状态离线表：影子对拍");
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"表的哈希 `{table.Hash}`；{table.Entries} 条、{table.DistinctKeys} 个不同键（粗键 {table.DistinctCoarseKeys} 个），"
            + $"构建 {table.BuildSeconds:0.0} 秒、{table.Replays} 次重放。"));
        builder.AppendLine();

        builder.AppendLine("## 结论");
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"**{VerdictText(verdict.Verdict)}**。{verdict.Rationale}"));
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"- 整场采纳：前缀 {verdict.BaselinePrefix:0.##} → {verdict.AdoptedPrefix:0.##}，实得 "
            + $"{verdict.RealizedDelta:+0.##;-0.##;0}（{verdict.RealizedPercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 离线叠加（上界）：{verdict.OfflineDelta:+0.##;-0.##;0}（{verdict.OfflinePercent:+0.0000;-0.0000;0.0000}%），逐点差额相加、各点互斥。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 逐点提前采纳（原轨迹上只改一个点）：{verdict.EarlyDelta:+0.##;-0.##;0}（{verdict.EarlyPercent:+0.0000;-0.0000;0.0000}%）。"));
        builder.AppendLine(string.Create(
            invariant,
            $"- 分档（本实验的效应量口径，**不是全仓判决线**）：实得 &lt; 0.3% 判「不做」，0.3%~1.5% 判「记入候选」，&gt; 1.5% 判「值得接入」；本次落在 **{verdict.Verdict}**。判决仍是逐副本配对 Δ + 符号检验。"));
        builder.AppendLine();

        builder.AppendLine("## 表");
        builder.AppendLine();
        builder.AppendLine("| 集 | chosen 点 | 入表条目 | 窗口外跳过 | 失败 |");
        builder.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var set in table.PerSet)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {set.Set} | {set.Chosen} | {set.Entries} | {set.Skipped} | {set.Failed} |"));
        }

        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"「窗口外跳过」是指决策时刻已经在前缀窗口之后：伤害不可能倒流到窗口里，这类点对前缀的差额结构性为 0，"
            + $"既测不出正收益、也不该进表（进表只会带来 0 收益的强制）。本次共跳过 {table.PerSet.Sum(static set => set.Skipped)} 个点。"));

        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"文件 `{table.File}`（schema `{table.FileSchema}`），共 {table.Entries} 条；不同键 {table.DistinctKeys} 个、"
            + $"不同粗键 {table.DistinctCoarseKeys} 个；同键重复 {table.Duplicates} 条、同键不同最优序列 {table.Conflicts} 条。"));
        builder.AppendLine();
        builder.AppendLine("键的十一个维度（全部取自 `PlannerState` 现有字段）：");
        builder.AppendLine();
        builder.AppendLine("| 维度 | 来源 | 档数 |");
        builder.AppendLine("|---|---|---:|");
        foreach (var dimension in table.Dimensions)
            builder.AppendLine(string.Create(invariant, $"| `{dimension.Id}` | {dimension.Source} | {dimension.Buckets} |"));
        if (table.ConflictSamples.Length > 0)
        {
            builder.AppendLine();
            builder.AppendLine("同键冲突样本：");
            builder.AppendLine();
            foreach (var sample in table.ConflictSamples)
                builder.AppendLine(string.Create(invariant, $"- `{sample}`"));
        }

        builder.AppendLine();
        builder.AppendLine("## 基线");
        builder.AppendLine();
        builder.AppendLine("| 集 | 轴 | 前缀 | 整场 | 决策哈希 | 施放段 | chosen | missed | 相位窗 | 相位不符 |");
        builder.AppendLine("|---|---|---:|---:|---|---:|---:|---:|---|---:|");
        foreach (var baseline in report.Baselines)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {baseline.Set} | {baseline.Landscape} | {baseline.Prefix:0.##} | {baseline.Whole:0.##} | "
                + $"`{baseline.DecisionHash}` | {baseline.Segments} | {baseline.Chosen} | {baseline.Missed} | "
                + $"{baseline.PhaseWindows} | {baseline.PhaseMismatches} |"));
        }

        builder.AppendLine();
        builder.AppendLine("## 表的命中率");
        builder.AppendLine();
        builder.AppendLine("| 集 | 决策段 | 查表段 | 命中 | 过期 | 强制 | 半路放弃 | 与生产不同 |");
        builder.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var run in report.Shadow)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {run.Set} | {run.Segments} | {run.Lookups} | {run.Hits} | {run.Stale} | {run.Forced} | "
                + $"{run.Abandoned} | {run.Diffs} |"));
        }

        var lookups = report.Shadow.Sum(static run => run.Lookups);
        var hits = report.Shadow.Sum(static run => run.Hits);
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"影子运行一共 {lookups} 个查表段、{hits} 次命中，命中率 "
            + $"{(lookups > 0 ? hits * 100.0 / lookups : 0):0.00}%；"
            + $"过期 {report.Shadow.Sum(static run => run.Stale)} 段（键命中了但当场域里没有表里的第一格）。"));
        builder.AppendLine();

        builder.AppendLine("## 影子差异点");
        builder.AppendLine();
        if (report.Diffs.Length == 0)
        {
            builder.AppendLine("没有差异：表在每一个决策段上的选择都与生产策略相同。");
        }
        else
        {
            builder.AppendLine("| 集 | 段 | 时刻 | 键 | 生产 | 表 | 表的三连 | 表内 Δ | 采纳 | 放弃 |");
            builder.AppendLine("|---|---:|---:|---|---|---|---|---:|---|---|");
            foreach (var diff in report.Diffs)
            {
                builder.AppendLine(string.Create(
                    invariant,
                    $"| {diff.Set} | #{diff.Cast} | {Time(diff.AtMs)} | `{diff.Key}` | {diff.Inner} | {diff.Table} | "
                    + $"{diff.Sequence} | {diff.EntryDelta:+0.##;-0.##;0} | {(diff.Forced ? "是" : "否")} | "
                    + $"{(diff.Abandoned ? "是" : "否")} |"));
            }

            builder.AppendLine();
            builder.AppendLine(string.Create(
                invariant,
                $"其中 {report.Diffs.Count(static diff => diff.Differ)} 条真的不同，"
                + $"{report.Diffs.Count(static diff => diff.Forced)} 条被采纳模式钉住；"
                + $"第一次出现的不同点是 {report.Diffs.FirstOrDefault(static diff => diff.Differ)?.Set ?? "-"} "
                + $"#{report.Diffs.FirstOrDefault(static diff => diff.Differ)?.Cast}。"));
        }

        builder.AppendLine();
        builder.AppendLine("## 采纳之后后续决策点还成立吗");
        builder.AppendLine();
        builder.AppendLine("上界的每一个点都是按**原轨迹**量的；真的改掉一格之后，后面的域、GCD 相位、资源都会变。");
        builder.AppendLine("所以这里做两件事：整场采纳跑一遍（后续点跟着变），再对每一个点单独做「只在这一段起钉住」的整场跑。");
        builder.AppendLine();
        builder.AppendLine("| 集 | 模式 | 前缀 | 整场 | 决策哈希 | 命中 | 强制 | 放弃 | 差异 | Δ | Δ% |");
        builder.AppendLine("|---|---|---:|---:|---|---:|---:|---:|---:|---:|---:|");
        foreach (var run in report.Adoption)
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {run.Set} | {run.Mode} | {run.Prefix:0.##} | {run.Whole:0.##} | `{run.DecisionHash}` | "
                + $"{run.Hits}/{run.Lookups} | {run.Forced} | {run.Abandoned} | {run.Diffs} | "
                + $"{run.Delta:+0.##;-0.##;0} | {run.DeltaPercent:+0.0000;-0.0000;0.0000} |"));
        }

        builder.AppendLine();
        builder.AppendLine("| 集 | 施放 | 表内 Δ | 实得 Δ | 序列 |");
        builder.AppendLine("|---|---:|---:|---:|---|");
        foreach (var early in report.Early.OrderByDescending(static row => row.RealizedDelta))
        {
            builder.AppendLine(string.Create(
                invariant,
                $"| {early.Set} | #{early.Cast} | {early.TableDelta:+0.##;-0.##;0} | "
                + $"{early.RealizedDelta:+0.##;-0.##;0} | {(early.Applied ? early.Sequence : "（未钉住）")} |"));
        }

        var realizedSum = report.Early.Sum(static row => row.RealizedDelta);
        var tableSum = report.Early.Sum(static row => row.TableDelta);
        var diverged = report.Early.Count(static row => Math.Abs(row.RealizedDelta - row.TableDelta) > 1e-6);
        builder.AppendLine();
        builder.AppendLine(string.Create(
            invariant,
            $"逐点提前采纳合计 {realizedSum:+0.##;-0.##;0}，而表里这些点的差额合计 {tableSum:+0.##;-0.##;0}；"
            + $"{diverged}/{report.Early.Length} 个点的实得与表内差额对不上。"));
        builder.AppendLine(string.Create(
            invariant,
            $"整场采纳合计 {verdict.RealizedDelta:+0.##;-0.##;0}（{verdict.RealizedPercent:+0.0000;-0.0000;0.0000}%），"
            + $"离线上界 {verdict.OfflineDelta:+0.##;-0.##;0}（{verdict.OfflinePercent:+0.0000;-0.0000;0.0000}%）。"));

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
        builder.AppendLine("- 表只覆盖 chosen 点（域里有绝峰箭/爆裂箭且当时选中了它）；missed 点没有进表，所以本报告的上界比 `apex-spike.md` 的 +2345 小。");
        builder.AppendLine("- 表按「先到者占键」去重，同键不同最优序列的冲突数在表那一节报；冲突存在时命中哪一条取决于集序。");
        builder.AppendLine(string.Create(
            invariant,
            $"- 运行参数：sets={string.Join(',', report.Options.Sets)} landscape={report.Options.Landscape} "
            + $"prefixMs={report.Options.PrefixMs} slack={report.Options.AdvanceSlackMs} threads={report.Options.Threads} "
            + $"maxReplays={report.Options.MaxReplays} maxPoints={report.Options.MaxPointsPerSet} "
            + $"verifyFull={report.Options.VerifyFullLength}。"));

        builder.AppendLine();
        builder.AppendLine("## 总结");
        builder.AppendLine();
        builder.AppendLine(Summary(report));
        return builder.ToString();
    }

    // 结论一句话。
    private static string VerdictText(string verdict) => verdict switch
    {
        "none" => "不做",
        "candidate" => "记入候选，优先级低于其他",
        _ => "值得接入",
    };

    // 150 字以内的总结。
    private static string Summary(ApexShadowReport report)
    {
        var verdict = report.Verdict;
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"可达状态表 {report.Table.Entries} 条（{report.Table.DistinctKeys} 键），构建 {report.Table.BuildSeconds:0} 秒，"
            + $"影子命中率 {(report.Shadow.Sum(static run => run.Lookups) > 0 ? report.Shadow.Sum(static run => run.Hits) * 100.0 / report.Shadow.Sum(static run => run.Lookups) : 0):0}%"
            + $"、{report.Diffs.Count(static diff => diff.Differ)} 处差异。整场采纳实得 "
            + $"{verdict.RealizedPercent:+0.000;-0.000;0.000}%，离线叠加 "
            + $"{verdict.OfflinePercent:+0.000;-0.000;0.000}%，逐点提前采纳 "
            + $"{verdict.EarlyPercent:+0.000;-0.000;0.000}%。判据落在「{VerdictText(verdict.Verdict)}」。");
        return text;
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
