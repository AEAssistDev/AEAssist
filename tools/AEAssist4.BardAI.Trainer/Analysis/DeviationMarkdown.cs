using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把 <see cref="DeviationReport"/> 渲染成中文 Markdown：口径、自检证据、分类读数、
/// 显著正 delta 明细与逐类结论。JSON 是机读产物，这里是给人看的同一份读数。
/// </summary>
internal static class DeviationMarkdown
{
    /// <summary>渲染成 Markdown 文本。</summary>
    public static string Render(DeviationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var builder = new StringBuilder(16 * 1024);
        builder.AppendLine("# M4 单点偏离反事实测量");
        builder.AppendLine();
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"生成时间：{report.GeneratedAt}；集：{report.Set}；尺子请求：{report.LandscapeRequest}；副本数：{report.Copies}。"));
        builder.AppendLine();
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"前缀口径：只累加 `AtMs < {report.PrefixMs}` 的伤害事件；重放仍跑副本原长。"));
        builder.AppendLine();
        builder.AppendLine("> 重放始终跑副本原长；只在统计侧按 `[0, prefixMs)` 过滤伤害。这样末尾的「快结束」判据不会被提前触发。");
        builder.AppendLine();

        AppendMethod(builder, report);
        AppendVerification(builder, report);
        AppendCategoryTable(builder, report, "跨集分类读数（判定看这张表）", report.OverallCategories, includeSet: false);
        AppendCategoryTable(builder, report, "逐集分类读数（归因用）", report.Categories, includeSet: true);
        AppendTopPositive(builder, report);
        AppendConclusion(builder, report);
        AppendNotes(builder, report);
        return builder.ToString();
    }

    /// <summary>写到文件（目录不存在时创建）。</summary>
    public static void Write(DeviationReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var full = RepositoryPath.Resolve(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(full, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    // 方法：一句话说清「基线一遍 + 逐点强制 + 前缀做差」，并给出成本与预算。
    private static void AppendMethod(StringBuilder builder, DeviationReport report)
    {
        builder.AppendLine("## 方法");
        builder.AppendLine();
        builder.AppendLine("1. 默认策略跑一遍，用只记录不改行为的包装录下每一格：车道、车道内序号、时刻、候选域（动作 id 与 Gain）、选中项。");
        builder.AppendLine("2. 同一条轨迹再跑两遍（一遍默认策略、一遍录制包装），要求决策哈希、整场威力、前缀威力三者逐位相同；否则直接失败，不做静默降级。");
        builder.AppendLine("3. 只采 `atMs < prefixMs` 的决策点：GCD 取候选数 ≥ 3 的格子，oGCD 取 PP / 碎心箭相关且候选数 ≥ 2 的格子；每集每类等距抽至多 "
            + Num(report.MaxPointsPerCategory) + " 个点，每点按 Gain 从高到低取至多 " + Num(report.MaxCandidatesPerPoint) + " 个非选中候选。");
        builder.AppendLine("4. 每个偏离点新建一个强制策略，只在 `(lane, laneIndex)` 命中的那一格改口，其余全部交回默认策略；重放副本原长，读 `[0, prefixMs)` 的前缀威力。");
        builder.AppendLine("5. `delta = 偏离后前缀威力 − 基线前缀威力`。正数 = 基线在该点局部最优但全局不优；负数或零 = 该点已经最优。");
        builder.AppendLine();
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"成本：基线 {report.Sets.Count} 集 × 3 遍 + 计划强制 {report.PlannedReplays} 次 + 可复现抽查 {report.Verification.SpotChecks * 2} 次"
            + $" + 强制回原选择 {report.Verification.IdentityChecks} 次 = 总重放 {report.TotalReplays} 次；"
            + $"墙钟 {report.ElapsedSeconds:0.0} 秒；并行 {report.Threads} 线程。预算上限 {report.MaxReplays} 次强制重放。"));
        builder.AppendLine();
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"噪声线：{report.NoiseLinePercent:0.0}%（仓库口径）。机制 profile：`{report.ProfileId}`，表哈希 `{report.ProfileHash}`。"));
        builder.AppendLine();

        builder.AppendLine("| 集 | 副本时长 | 轴声明总长 | 轴 | 轴哈希 | DoT 相位 |");
        builder.AppendLine("|---|---:|---:|---|---|---:|");
        foreach (var landscape in report.Landscapes)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {landscape.Set} | {Num(landscape.DurationMs)} ms | {Num(landscape.ScheduleLengthMs)} ms | {landscape.Landscape} | `{Short(landscape.ScheduleHash)}` | {Num(landscape.DotPhaseMs)} ms |"));
        }

        builder.AppendLine();
    }

    // 自检证据：三件事都必须是「是」。
    private static void AppendVerification(StringBuilder builder, DeviationReport report)
    {
        var verification = report.Verification;
        builder.AppendLine("## 自检");
        builder.AppendLine();
        builder.AppendLine("| 检查 | 结果 |");
        builder.AppendLine("|---|---|");
        builder.AppendLine($"| 基线两遍逐位相同（决策哈希 + 整场威力 + 前缀威力） | {YesNo(verification.BaselineTwiceIdentical)} |");
        builder.AppendLine($"| 录制包装与默认策略等价 | {YesNo(verification.WrapperMatchesDefault)} |");
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"| 偏离重放抽查可复现（{verification.SpotChecks} 条各跑两遍） | {YesNo(verification.SpotChecksIdentical)} |"));
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"| 强制回原选择逐位复现基线（{verification.IdentityChecks} 条，delta = 0 且哈希相同） | {YesNo(verification.IdentityChecksExact)} |"));
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"| 强制偏离命中判据（精确 {verification.ForceExact} / 目录兜底 {verification.ForceApproximated} / 未命中 {verification.ForceMissed}） | {YesNo(verification.ForceMissed == 0 && verification.ForceApproximated == 0)} |"));
        builder.AppendLine();
        if (verification.IdentityRows.Count > 0)
        {
            builder.AppendLine("强制回原选择的对照（测量链自证）：");
            builder.AppendLine();
            builder.AppendLine("| 集 | 决策点 | 时刻 | 原选择 | 重放前缀 | 基线前缀 | 一致 |");
            builder.AppendLine("|---|---|---:|---|---:|---:|---|");
            foreach (var row in verification.IdentityRows)
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {row.Set} | {row.Lane}#{row.LaneIndex} | {Clock(row.AtMs)} | {row.Action} | {Num(row.FirstPotency)} | {Num(row.SecondPotency)} | {YesNo(row.Identical)} |"));
            }

            builder.AppendLine();
        }
        if (verification.Rows.Count > 0)
        {
            builder.AppendLine("| 集 | 决策点 | 时刻 | 换成 | 第一遍 | 第二遍 | 一致 |");
            builder.AppendLine("|---|---|---:|---|---:|---:|---|");
            foreach (var row in verification.Rows)
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {row.Set} | {row.Lane}#{row.LaneIndex} | {Clock(row.AtMs)} | {row.Action} | {Num(row.FirstPotency)} | {Num(row.SecondPotency)} | {YesNo(row.Identical)} |"));
            }

            builder.AppendLine();
        }

        builder.AppendLine("基线读数：");
        builder.AppendLine();
        builder.AppendLine("| 集 | 整场威力 | 前缀威力 | 参考侧 | R | 决策哈希 | GCD/oGCD 提交 | 录制点数 |");
        builder.AppendLine("|---|---:|---:|---:|---:|---|---:|---:|");
        foreach (var baseline in report.Baselines)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {baseline.Set} | {Num(baseline.PolicyPotency)} | {Num(baseline.PrefixPotency)} | {Num(baseline.ReferencePotency)} | {baseline.Ratio:0.0000} | `{Short(baseline.DecisionHash)}` | {baseline.GcdSubmissions}/{baseline.OgcdSubmissions} | {baseline.RecordedDecisions} |"));
        }

        builder.AppendLine();
    }

    // 分类表；includeSet 决定是否多一列集名。
    private static void AppendCategoryTable(
        StringBuilder builder,
        DeviationReport report,
        string title,
        IReadOnlyList<CategoryRow> rows,
        bool includeSet)
    {
        builder.AppendLine("## " + title);
        builder.AppendLine();
        builder.AppendLine(includeSet
            ? "| 集 | 类别 | 被测点数 | 偏离条数 | 正 delta 数 | 超噪声 | 最大 delta | 最大 delta % | 中位 delta | 中位 % | 判定 |"
            : "| 类别 | 被测点数 | 偏离条数 | 正 delta 数 | 超噪声 | 最大 delta | 最大 delta % | 中位 delta | 中位 % | 判定 |");
        builder.AppendLine(includeSet
            ? "|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|"
            : "|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var row in rows)
        {
            var verdict = Verdict(row);
            if (includeSet)
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {row.Set} | {row.Label} | {row.PointsTested} | {row.DeviationTests} | {row.PositiveDeltas} | {row.AboveNoise} | {Signed(row.MaxDelta)} | {Percent(row.MaxDeltaPercent)} | {Signed(row.MedianDelta)} | {Percent(row.MedianDeltaPercent)} | {verdict} |"));
            }
            else
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {row.Label} | {row.PointsTested} | {row.DeviationTests} | {row.PositiveDeltas} | {row.AboveNoise} | {Signed(row.MaxDelta)} | {Percent(row.MaxDeltaPercent)} | {Signed(row.MedianDelta)} | {Percent(row.MedianDeltaPercent)} | {verdict} |"));
            }
        }

        builder.AppendLine();
        foreach (var row in rows.Where(row => row.Note is not null))
            builder.AppendLine($"- {row.Set} / {row.Label}：{row.Note}");
        if (rows.Any(row => row.Note is not null))
            builder.AppendLine();
    }

    // 显著正 delta 明细：最多 20 条，按 delta 降序；同时给出「即时收益差」帮助判断是估值问题还是多步协同。
    private static void AppendTopPositive(StringBuilder builder, DeviationReport report)
    {
        var rows = report.Points
            .SelectMany(point => point.Deviations.Select(deviation => (Point: point, Deviation: deviation)))
            .Where(row => !double.IsNaN(row.Deviation.Delta) && row.Deviation.DeltaPercent > report.NoiseLinePercent)
            .GroupBy(row => row.Point.Category)
            .SelectMany(group => group.OrderByDescending(row => row.Deviation.Delta).Take(4))
            .OrderByDescending(row => row.Deviation.Delta)
            .Take(20)
            .ToList();

        builder.AppendLine("## 显著正 delta 明细（每类最多 4 条、总计最多 20 条，按 delta 降序）");
        builder.AppendLine();
        if (rows.Count == 0)
        {
            builder.AppendLine("没有超过噪声线的正 delta：单点偏离没有找到「基线这一步换掉就能变强」的证据。");
            builder.AppendLine();
            return;
        }

        builder.AppendLine("| 集 | 决策点 | 时刻 | 类别 | 从 | 换成 | 即时收益差 | delta | delta % | 强制命中 |");
        builder.AppendLine("|---|---|---:|---|---|---|---:|---:|---:|---|");
        foreach (var (point, deviation) in rows)
        {
            var from = point.Selected?.Action ?? "(none)";
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {point.Set} | {point.Lane}#{point.LaneIndex} | {Clock(point.AtMs)} | {CategoryLabel(point.Category)} | {from} | {deviation.Action} | {Signed(deviation.GainDelta)} | {Signed(deviation.Delta)} | {Percent(deviation.DeltaPercent)} | {ForceState(deviation)} |"));
        }

        builder.AppendLine();
        builder.AppendLine("判读：单步实测只能证明「基线这一步换掉更强」，不能单独区分原因是估值还是多步协同。经验上：被换掉的是 DoT 刷新 / PP / 绝峰箭这类带「剩余时间或层数」估值的动作时，优先怀疑该类估值把本就会跳完、本就会兑现的部分重复计入了收益；被换掉的是普通填充而即时收益差已为正（贪心选了高收益）却全局更差时，才更需要多步协同来解释。");
        builder.AppendLine();
    }

    // 结论：逐类一句话，最后给总判定。
    private static void AppendConclusion(StringBuilder builder, DeviationReport report)
    {
        var overall = report.OverallCategories;
        var tested = overall.Where(row => row.PointsTested > 0).ToList();
        var needs = tested.Where(row => row.NeedsSearch).ToList();
        var zero = tested.Where(row => !row.NeedsSearch).ToList();
        var songSwitch = overall.FirstOrDefault(row => row.Category == DeviationCategory.SongSwitch);

        builder.AppendLine("## 结论");
        builder.AppendLine();
        foreach (var row in tested)
        {
            var verdict = row.NeedsSearch
                ? $"最大正 delta {Percent(row.MaxDeltaPercent)} 超过噪声线，**需要精确解**"
                : $"最大正 delta {Percent(row.MaxDeltaPercent)} 在噪声线内，**不需要精确解**";
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- {row.Label}：{row.PointsTested} 点 / {row.DeviationTests} 次偏离，正 delta {row.PositiveDeltas} 条，{verdict}。"));
        }

        if (songSwitch is { PointsTested: 0 })
        {
            builder.AppendLine("- 歌曲切换：**策略没有这类决策**——到点的歌由 `BardScheduleArbiter.TryForce` 直接交出，`IPolicyProvider` 从未被问到。这是架构事实，不是缺测；要测歌曲切换得在排班层做反事实。");
        }

        builder.AppendLine();
        if (needs.Count == 0)
        {
            builder.AppendLine("**总判定：单步贪心在这些类别上已局部最优**（所有正 delta 均在 "
                + Percent(report.NoiseLinePercent) + " 噪声线内）。M4 不需要为这些类别做局部精确解；"
                + "下一步若要继续找收益，应转向多步协同（连续两三步的组合），而不是逐点替代。");
        }
        else
        {
            builder.AppendLine("**总判定：以下类别存在超过噪声线的正 delta，单步贪心不是全局最优：** "
                + string.Join("、", needs.Select(row => row.Label)) + "。"
                + "这类点只有做局部精确解（或至少多步搜索）才可能兑现收益；"
                + "至于根因是「当下少赚、后续多赚」的多步协同，还是该类估值口径的缺陷，"
                + "要看明细里被换掉的动作是否带剩余时间/层数估值——报告只给证据，不替表达式下结论。");
        }

        builder.AppendLine();
    }

    // 口径与取舍说明 + 复现命令。
    private static void AppendNotes(StringBuilder builder, DeviationReport report)
    {
        builder.AppendLine("## 口径与取舍");
        builder.AppendLine();
        foreach (var note in report.Notes)
            builder.AppendLine("- " + note);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "- 本次为初期验证：只统计前 {0:0.0} 秒，覆盖开场爆发与第二轮爆发；重放仍跑副本原长。",
            report.PrefixMs / 1000d));
        builder.AppendLine("- 采样是等距而非前 N 个，避免只测开场；每类上限与全局预算见上表。");
        builder.AppendLine();
        builder.AppendLine("复现：");
        builder.AppendLine();
        builder.AppendLine("```text");
        builder.AppendLine(report.Command);
        builder.AppendLine("```");
        builder.AppendLine();
    }

    // 一行判定。
    private static string Verdict(CategoryRow row)
    {
        if (row.PointsTested == 0)
            return row.Note is null ? "未采样" : "策略无此决策";
        return row.NeedsSearch ? "需要精确解" : "不需要精确解";
    }

    // 类别代号转人读标签。
    private static string CategoryLabel(string category) => DeviationCategory.Label(category);

    // 强制命中状态。
    private static string ForceState(DeviationRow row) =>
        row.ForceApplied ? "精确"
        : row.ForceApproximated ? "同动作兜底"
        : row.ForceMissed ? "未命中"
        : "未知";

    // 毫秒转 mm:ss.f。
    private static string Clock(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(milliseconds);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)span.TotalMinutes:00}:{span.Seconds:00}.{span.Milliseconds / 100}");
    }

    // 整数样式。
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    // 整数样式。
    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    // 小数样式；NaN 显示为破折号。
    private static string Num(double value) => double.IsNaN(value)
        ? "—"
        : value.ToString("0.0", CultureInfo.InvariantCulture);

    // 带符号的差值。
    private static string Signed(double value) => double.IsNaN(value)
        ? "—"
        : value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    // 百分比（入参已是百分点，例如 1.5 表示 1.5%）。
    private static string Percent(double value) => double.IsNaN(value)
        ? "—"
        : value.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) + "%";

    // 是/否。
    private static string YesNo(bool value) => value ? "是" : "否";

    // 哈希只显示前 16 位，表格不至于撑爆。
    private static string Short(string? hash) => string.IsNullOrEmpty(hash)
        ? "—"
        : hash.Length <= 16 ? hash : hash[..16];
}
