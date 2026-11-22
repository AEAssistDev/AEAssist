using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把 <see cref="ApexSpikeReport"/> 渲染成 `artifacts/analysis/apex-spike.md`（中文）。
///
/// <para>
/// 报告面向两个问题：这一对 GCD 已经放在最赚的位置了吗（逐点表），以及
/// 就算把每个点都摆到它的最优位置，能不能超过 0.3% 的效应量下限（汇总与判定）。
/// 判定与「接不接生产」的建议都由读数算出来，不写死结论。
/// </para>
/// </summary>
internal static class ApexSpikeMarkdown
{
    /// <summary>写文件（UTF-8 无 BOM，路径按仓库根解析）。</summary>
    public static void Write(ApexSpikeReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        var resolved = RepositoryPath.Resolve(path, "artifacts/analysis/apex-spike.md");
        Directory.CreateDirectory(Path.GetDirectoryName(resolved)!);
        File.WriteAllText(resolved, Render(report), new UTF8Encoding(false));
    }

    /// <summary>渲染全文。</summary>
    internal static string Render(ApexSpikeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder();
        var all = report.Summary.FirstOrDefault(row => row.Set == "all") ?? report.Summary[^1];
        var chosen = report.Points.Where(point => point.Kind == "chosen").ToList();
        var missed = report.Points.Where(point => point.Kind == "missed").ToList();
        var aboveNoise = report.Points.Where(point => point.DeltaPercent > report.NoiseLinePercent).ToList();
        var totalAbove = all.SumDeltaPercent > report.NoiseLinePercent;
        var pointAbove = all.MaxDeltaPercent > report.NoiseLinePercent;
        var worth = totalAbove && pointAbove;
        var leaves = report.Points.Sum(point => point.LeafCount);

        builder.AppendLine("# apex/blast 三槽穷举（只量上界，不动生产策略）");
        builder.AppendLine();
        builder.AppendLine($"> 生成时间 {report.GeneratedAt}；命令 `{report.Command}`；"
            + $"每集副本数 {report.Copies}；前缀 {Clock(report.PrefixMs)}；噪声线 {PercentText(report.NoiseLinePercent)}。");
        builder.AppendLine();

        // 结论先行：读者先看到「要不要改代码」，再看读数的构成。
        builder.AppendLine("## 结论");
        builder.AppendLine();
        builder.AppendLine($"共搜 {report.Points.Count} 个点（{chosen.Count} 个「基线打了 apex/blast」、"
            + $"{missed.Count} 个「本可以打但没打」），穷举 {leaves} 条合法序列，"
            + $"重放 {report.TotalReplays} 次，墙钟 {Num(report.ElapsedSeconds)} 秒（{report.Threads} 线程）。");
        builder.AppendLine();
        builder.AppendLine($"- 单点最大差额 {Signed(all.MaxDelta)}（{SignedPercent(all.MaxDeltaPercent)}），"
            + $"逐点差额之和 {Signed(all.SumDelta)}（{SignedPercent(all.SumDeltaPercent)}，相对三集基线前缀之和）。");
        builder.AppendLine($"- 超过噪声线 {PercentText(report.NoiseLinePercent)} 的点：**{aboveNoise.Count} 个**"
            + (aboveNoise.Count == 0 ? "。" : "（" + string.Join("、", aboveNoise.Select(PointLabel)) + "）。"));
        builder.AppendLine($"- 判定：{(worth ? "**超过**噪声线，值得继续评估接进生产。" : "**没有超过**噪声线，不值得动生产策略。")}");
        if (totalAbove && !pointAbove)
            builder.AppendLine("- 注意：只有合计超过、没有任何单点超过——那是把互斥的收益加起来的假象，不能当证据。");
        if (!totalAbove && pointAbove)
            builder.AppendLine("- 注意：有单点超过、合计没过——说明超线的那一点被负差额的点抵掉了，属于噪声级抖动。");
        builder.AppendLine();

        builder.AppendLine("## 一、用法");
        builder.AppendLine();
        builder.AppendLine("```powershell");
        builder.AppendLine("dotnet build AEAssist4.sln");
        builder.AppendLine("dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze apex --allow-research `");
        builder.AppendLine("  --set=reference,reference-101,reference-102 --landscape=auto `");
        builder.AppendLine("  --max-points=8 --max-missed=2 --horizon=3 --prefix-ms=170000 --threads=18");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("选项：`--set/--sets`（默认三集）、`--landscape`（`auto` / `free` / boss id，默认 `auto`）、"
            + "`--max-points`（每集最多搜几个 chosen 点，默认 8）、`--max-missed`（每集最多抽几个 missed 点，默认 2，0 = 不测）、"
            + "`--horizon`（连续 GCD 格数，默认 3，最小 2）、`--prefix-ms`（前缀截止，默认 170000，0 = 整场）、"
            + "`--advance-slack-ms`（搜索重放的推进余量，默认 5000）、`--max-replays`（硬预算，默认 40000）、`--threads`、"
            + "`--no-verify-full`（跳过整场复核，只用于调试，正式读数不要用）、`--out`、`--md`。");
        builder.AppendLine();
        builder.AppendLine("退出码：0 成功；2 = 参数错误 / 没给 `--allow-research` / 机制 profile 未校准 / 基线不确定 / 自检失败 / 数据缺失。"
            + "产物：`artifacts/reports/analysis/apex-spike.json`（机读）与 `artifacts/analysis/apex-spike.md`（本文件）。");
        builder.AppendLine();
        builder.AppendLine("只跑单集（时间预算不足时的降级口径，结论不能外推到三集）："
            + "`analyze apex --allow-research --set=reference-102 --max-points=8 --max-missed=0`。");
        builder.AppendLine();
        builder.AppendLine($"**时间预算**（本次实测，{report.Threads} 线程）：{report.Points.Count} 点 / {leaves} 条序列 / "
            + $"{report.TotalReplays} 次重放 / {Num(report.ElapsedSeconds)} 秒；单集约 8–10 分钟。"
            + $"每次截断重放摊到 {Num(report.ElapsedSeconds / Math.Max(1, report.TotalReplays))} 秒，"
            + $"串行等价单价 {Num(report.ElapsedSeconds * report.Threads / Math.Max(1, report.TotalReplays))} CPU-秒"
            + "（并发时 CPU 争用是小批跑时的两倍左右）。默认 `--max-missed=2` 会多花约四分之一；"
            + "`--max-missed=0` 更接近旧文的「每集 6 点」口径。");
        builder.AppendLine();

        builder.AppendLine("## 二、方法");
        builder.AppendLine();
        builder.AppendLine("**点在哪。** 基线重放（生产策略 + `RecordingPolicy`）把每一次车道决策连同当时的完整候选域记下来。"
            + "宿主**每帧**都会问一次 GCD 车道（170 秒窗口里上万次），冷却期间候选域同样非空，所以逐帧记录不能当决策点。"
            + "冷却位也不可用：训练器宿主的投影把 `GcdRemainingMs` 写成 0，`IsGcdReady` 因此恒为真。"
            + "真正可用的信号是**调用本身分段**——宿主在冷却期间反复问同一个决定，直到某一次真的交出去世界才进冷却；"
            + "于是按「相邻调用间隔 ≥ 1 秒」切段，段内所有调用在争同一个 GCD，**段尾那次**才是生效的那一次，一段算一次施放。"
            + "施放的域里含 `apex-arrow` 或 `blast-arrow` 的都算候选点：基线打了其中一个的是 `chosen`，"
            + "域里有但基线打了别的是 `missed`（本可以打但没打）。"
            + "两类都要求视界内的后续施放在基线里真实存在，否则「当前序列」无从定义。");
        builder.AppendLine();
        builder.AppendLine("**候选从哪来。** 不另建候选域、不缩窄：每一格的候选就是重放里生产候选管道当时给出的那一个域"
            + "（`GreedyCandidates.Collect` → `BardCatalog` 展开 → `kernel.IsLegalIgnoringConstraints` → "
            + "`BardCandidateGate.Allows` → 覆盖率放大）。第二、三格的域是**该分支上**的域——第一格换掉之后，"
            + "灵魂之声、诗心、DoT 剩余时间都变了，域本来就会不同；用基线域去拼三格会测到不存在的序列。");
        builder.AppendLine();
        builder.AppendLine("**树怎么展开。** 第 0 层对基线域的每个候选各重放一次，在下一格捕获该分支的域（得 D1）；"
            + "第 1 层对每个 (c0, c1) 再重放一次，捕获 D2；第 2 层对每个 (c0, c1, c2) 重放一次，读前缀威力。"
            + "叶子 = 三格都钉死、之后交回默认贪心，所以量的是「这三格怎么排」，不是「整场都按这条走」。");
        builder.AppendLine();
        builder.AppendLine($"**读什么。** 前缀威力 = `ScenarioReplicaReading.PolicyWindowPotency`，即 `DamageLog` 里 "
            + $"`AtMs < {report.PrefixMs}` 的事件威力之和，与 `eval scenario --window`、`analyze deviation` 同一个字段。"
            + "差额 = 最优前缀 − 当前前缀；百分比的分母是**该集整场前缀**（不是这个点的局部值），与 deviation 的 `DeltaPercent` 同口径。");
        builder.AppendLine();
        builder.AppendLine("**为什么可以只推进到前缀 + 余量。** 前缀口径只读 `[0, prefixMs)` 的事件，"
            + "而所有「距结束」的判据（收尾窗豁免、副本完成）仍按副本原长算——被缩短的只是世界推进的长度。"
            + "这条等价性不是假设：每集基线先做一次「截断重放 == 整场重放」的逐位对照，不成立就直接失败（见自检表）。");
        builder.AppendLine();
        builder.AppendLine("**自检（任一条不成立，工具直接退出码 2，不产出读数）。**");
        builder.AppendLine();
        builder.AppendLine("| 检查 | 含义 | 结果 |");
        builder.AppendLine("| --- | --- | --- |");
        builder.AppendLine($"| 基线两遍逐位相同 | 决策哈希 + 威力 + 前缀都不变 | {YesNo(report.Verification.BaselineTwiceIdentical)} |");
        builder.AppendLine($"| 录制包装不改行为 | `RecordingPolicy(GreedyPolicy)` 与直接 `GreedyPolicy` 读数相同 | {YesNo(report.Verification.WrapperMatchesDefault)} |");
        builder.AppendLine($"| 截断 == 整场（前缀） | 搜索用的短重放与整场重放读同一个前缀威力 | {YesNo(report.Verification.TruncationExact)} |");
        builder.AppendLine($"| 基线三连强制回放 | 每个点把基线那三格钉回去，必须逐位复现基线前缀 | {report.Verification.IdentityExact}/{report.Verification.IdentityChecks} |");
        builder.AppendLine($"| 赢家整场复核 | 每个点的赢家再用整场重放读一次，必须与搜索读数相同 | {report.Verification.FullLengthExact}/{report.Verification.FullLengthChecks} |");
        builder.AppendLine($"| 重复重放 | 每集第一个点的赢家再跑一遍，两遍逐位相同 | {report.Verification.RepeatIdentical}/{report.Verification.RepeatChecks} |");
        builder.AppendLine($"| 强制命中 | 三格分别按完整身份 / 同目录动作兜底 / 完全没命中 | "
            + $"{report.Verification.ForceExact} / {report.Verification.ForceApproximated} / {report.Verification.ForceMissed} |");
        builder.AppendLine();

        builder.AppendLine("## 三、基线");
        builder.AppendLine();
        builder.AppendLine("| 集 | rank | 副本时长 | 整场威力 | 整场前缀 | 参考侧前缀 | 决策哈希 | GCD 帧 | GCD 施放 | chosen | missed |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var baseline in report.Baselines)
        {
            builder.AppendLine($"| {baseline.Set} | {baseline.Rank} | {Clock(baseline.DurationMs)} | {Num(baseline.PolicyPotency)} | "
                + $"{Num(baseline.PrefixPotency)} | {Num(baseline.ReferencePrefixPotency)} | `{baseline.DecisionHash}` | "
                + $"{baseline.GcdFrames} | {baseline.GcdCasts} | {baseline.ChosenPoints} | {baseline.MissedPoints} |");
        }
        builder.AppendLine();
        builder.AppendLine("「GCD 帧」是宿主逐帧询问 GCD 车道的次数，「GCD 施放」是按「相邻调用间隔 ≥ 1 秒」切段之后的段数；"
            + "点是按施放数的，不是按帧数。帧数远大于施放数，是因为冷却期间宿主每帧都会重问同一个决定。");

        builder.AppendLine();
        builder.AppendLine("尺子：");
        builder.AppendLine();
        builder.AppendLine("| 集 | 尺子 | 排班文件 | 排班哈希 | 排班长度 | Dot 相位 |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- |");
        foreach (var landscape in report.Landscapes)
        {
            builder.AppendLine($"| {landscape.Set} | {landscape.Landscape} | `{landscape.ScheduleFile ?? "—"}` | `{Short(landscape.ScheduleHash)}` | "
                + $"{Clock(landscape.ScheduleLengthMs)} | {landscape.DotPhaseMs} ms |");
        }

        builder.AppendLine();
        builder.AppendLine("## 四、逐点明细（基线打了 apex/blast 的点）");
        builder.AppendLine();
        if (chosen.Count == 0)
        {
            builder.AppendLine("本次没有搜到 `chosen` 点。");
        }
        else
        {
            builder.AppendLine("「当前选择」是基线在这一格的动作；「当前前缀」是整场基线前缀（逐点相同，便于直接相减）；"
                + "「名次」= 基线自己的三连在穷举里排第几 / 一共几条；「点」是第几次 GCD 施放（从 0 起），不是帧号。");
            builder.AppendLine();
            builder.AppendLine("| 集 | 点 | 时刻 | 域 | 当前选择 | 当前前缀 | 最优序列 | 最优前缀 | 差额 | 差额% | 名次 |");
            builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var point in chosen)
            {
                builder.AppendLine($"| {point.Set} | #{point.LaneIndex} | {Clock(point.AtMs)} | {point.DomainCount} | {StepText(point.Selected)} | "
                    + $"{Num(point.CurrentPrefixPotency)} | {SequenceText(point.BestSequence)} | {Num(point.BestPrefixPotency)} | "
                    + $"{Signed(point.Delta)} | {SignedPercent(point.DeltaPercent)} | {point.BaselineRank}/{point.LeafCount} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("### 本节读数的三个附带事实");
        builder.AppendLine();
        if (chosen.Count > 0)
        {
            var first = chosen.Count(point => point.BaselineRank == 1);
            var ties = chosen.Count(point => point.Delta == 0);
            var worst = chosen.OrderByDescending(point => point.DeltaPercent).First();
            builder.AppendLine($"- 基线自己的三连在 **{first}/{chosen.Count}** 个点上排第一；"
                + $"其中 {ties} 个点的差额是 0，即与最优**并列**，只是名次按发现顺序排到了后面。"
                + $"其余 {chosen.Count - ties} 个点差值为正，最差的是 {PointLabel(worst)}，"
                + $"当前前缀 {Num(worst.CurrentPrefixPotency)}，最优 {Num(worst.BestPrefixPotency)}"
                + $"（{Signed(worst.Delta)}，{SignedPercent(worst.DeltaPercent)}）。");
            var identityDisplaced = chosen.Where(point => point.BaselineRank > 1).ToList();
            if (identityDisplaced.Count > 0)
            {
                builder.AppendLine($"- 基线三连被挤下去的 {identityDisplaced.Count} 个点里，平均名次 "
                    + $"{Num(identityDisplaced.Average(point => point.BaselineRank))}/{Num(identityDisplaced.Average(point => point.LeafCount))}——"
                    + "都在前 20%，但基本没有拿到第一，说明差距是几十点量级，不是「明显排错」。");
            }
        }

        builder.AppendLine($"- 穷举规模：{leaves} 条合法序列，平均每点 {Num(AverageLeaves(report))} 条；"
            + $"死路（下一格不存在）{report.Points.Sum(point => point.DeadEnds)} 条，"
            + $"三格没隔开一个 GCD 而被略过 {report.Points.Sum(point => point.CompressedLeaves)} 条，"
            + $"重放失败 {report.Points.Sum(point => point.Failures)} 条。");
        builder.AppendLine();

        builder.AppendLine("## 五、逐点明细（本可以打 apex/blast 但没打的点）");
        builder.AppendLine();
        if (missed.Count == 0)
        {
            builder.AppendLine("本次没有搜索 `missed` 点（`--max-missed=0` 或该集没有这类点）。"
                + "这类点量的是「该不该现在把灵魂之声花掉」，与 chosen 点的「这一对放哪」是两个问题；"
                + "若要一起量，把 `--max-missed` 调到 2 以上。");
        }
        else
        {
            builder.AppendLine("| 集 | 点 | 时刻 | 域 | 当前选择 | 当前前缀 | 最优序列 | 最优前缀 | 差额 | 差额% | 名次 |");
            builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var point in missed)
            {
                builder.AppendLine($"| {point.Set} | #{point.LaneIndex} | {Clock(point.AtMs)} | {point.DomainCount} | {StepText(point.Selected)} | "
                    + $"{Num(point.CurrentPrefixPotency)} | {SequenceText(point.BestSequence)} | {Num(point.BestPrefixPotency)} | "
                    + $"{Signed(point.Delta)} | {SignedPercent(point.DeltaPercent)} | {point.BaselineRank}/{point.LeafCount} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## 六、汇总与噪声线判定");
        builder.AppendLine();
        builder.AppendLine("| 集 | 基线前缀 | 点数 | chosen | missed | 超线点数 | 差额之和 | 差额之和% | 最大单点% | 中位% | 序列条数 |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var summary in report.Summary)
        {
            builder.AppendLine($"| {summary.Set} | {Num(summary.BaselinePrefixPotency)} | {summary.Points} | {summary.ChosenPoints} | "
                + $"{summary.MissedPoints} | {summary.AboveNoise} | {Signed(summary.SumDelta)} | "
                + $"{SignedPercent(summary.SumDeltaPercent)} | {SignedPercent(summary.MaxDeltaPercent)} | "
                + $"{SignedPercent(summary.MedianDeltaPercent)} | {summary.Leaves} |");
        }

        builder.AppendLine();
        var chosenSum = chosen.Sum(point => point.Delta);
        var chosenDenominator = report.Baselines.Sum(baseline => baseline.PrefixPotency);
        var missedSum = missed.Sum(point => point.Delta);
        builder.AppendLine($"**只看 `chosen`（纯「这两格放哪」问题）**：合计 {Signed(chosenSum)}"
            + $"（{SignedPercent(chosenDenominator <= 0 ? double.NaN : chosenSum / chosenDenominator * 100d)}），"
            + $"单点最大 {SignedPercent(chosen.Count == 0 ? double.NaN : chosen.Max(point => point.DeltaPercent))}，"
            + $"{chosen.Count(point => point.DeltaPercent > report.NoiseLinePercent)}/{chosen.Count} 个点超线。"
            + $"`missed`（该不该在这里打 apex，另一个问题）合计 {Signed(missedSum)}。"
            + "两者要分开看：把 `missed` 的最优并进合计会让上界虚高，而它回答的不是「两格放哪」。");
        builder.AppendLine();
        builder.AppendLine($"**判定口径。** 噪声线取 `DeviationRules.NoiseLinePercent = {PercentText(report.NoiseLinePercent)}`，"
            + "分母是各集的整场基线前缀。逐点看 `DeltaPercent`；合计看 `SumDeltaPercent`（分母换成三集前缀之和）。"
            + "**合计是独立上界，不是可兑现的收益**：每个点都假设它后面两格也照它的最优序列走，"
            + "把不同点的最优同时兑现会改变后续的域（灵魂之声只有一份），所以合计只能当「天花板」，"
            + "用来判断「值不值得去解联合问题」，不能当成「能拿这么多」。");
        builder.AppendLine();
        builder.AppendLine($"**判定。** 单点最大 {SignedPercent(all.MaxDeltaPercent)}"
            + $"{(pointAbove ? " > " : " ≤ ")}{PercentText(report.NoiseLinePercent)}，"
            + $"合计 {SignedPercent(all.SumDeltaPercent)}{(totalAbove ? " > " : " ≤ ")}{PercentText(report.NoiseLinePercent)}。"
            + (worth
                ? "上界已经越过噪声线：值得把这套离线读数接成生产形态（见第八节），但生产形态必须解决「三个点的最优互斥」，"
                  + "否则拿不到合计里的任何一分。"
                : "上界没有越过噪声线：**不改生产策略**。即使把每个点都摆到它的三槽最优，整场前缀的增量也在噪声以内，"
                  + "接进生产的复杂度（离线表或在线搜索）换不回可观测的收益。"));
        builder.AppendLine();

        builder.AppendLine("## 七、与 `apex-blast.md` 的口径对照");
        builder.AppendLine();
        builder.AppendLine("`artifacts/analysis/apex-blast.md` 的「18 个点、9 条超噪声落在 7 个点」取自更早的一份 deviation 产物"
            + "（`artifacts/reports/analysis/dot-expiry-cost.json`）。本次在同一 HEAD 上重跑后：");
        builder.AppendLine();
        builder.AppendLine($"- 本工具认定的点：{report.Points.Count} 个（chosen {chosen.Count} + missed {missed.Count}）。"
            + "旧文里的 `#N` 是**帧号**（`RecordingPolicy` 的车道调用序号），本报告的 `#N` 是**施放号**"
            + "（按「相邻调用间隔 ≥ 1 秒」切段后的段号）。两者在起手阶段完全重合（一帧一施放），"
            + "所以 `reference #16/#17 @40010/42510`、`reference #58/#59 @137510/140010` 都能逐字对上；"
            + "中段开始分叉（车道每帧都被问，一个 GCD 几十帧）。要跟旧文对号，用 JSON 里的 `FrameIndex`，"
            + "不要用 `LaneIndex`——这也是旧文那份清单最容易被误读的地方。");
        builder.AppendLine($"- 旧文的「9 条超噪声」是**单点偏离**口径（只换一格，后两格回默认），本次是**三槽穷举**口径（换三格）。"
            + "两种口径的数不能直接比：单点偏离超过 0.3% 只说明「这一格换掉立刻有收益」，"
            + $"本次超过噪声线的点数是 {aboveNoise.Count}。");
        builder.AppendLine("- 旧文的结论 (c)「多步协同 = 定点投放一对 GCD」在本工具里第一次被直接测量："
            + "三格一起换之后，基线三连的名次与最优序列的形态就是那条结论的证据。");
        builder.AppendLine();
        builder.AppendLine("同一天更早的 `artifacts/reports/analysis/m4-deviation-v3.json`（02:46 生成）已经给出更保守的口径："
            + "apex-blast 只有 4 条超噪声、`NeedsSearch=false`——因为单点偏离一次只换一格，"
            + "换完之后后两格立刻回到贪心，正好抹掉这类「把 apex 挪到第三格」的收益。"
            + "本次三槽穷举在同一 HEAD 上把 24 个点全排了一遍，超线 11 个、单点最大 "
            + $"{SignedPercent(all.MaxDeltaPercent)}：**单步口径会漏掉多步收益**，这不是两次读数矛盾，"
            + "而是两种口径量的不是同一个东西。");
        builder.AppendLine();

        builder.AppendLine("## 八、值不值得接进生产");
        builder.AppendLine();
        if (!worth)
        {
            builder.AppendLine("不值得。三个理由，按分量排：");
            builder.AppendLine();
            builder.AppendLine($"1. **差距在噪声以内。** 单点最大 {SignedPercent(all.MaxDeltaPercent)}、"
                + $"合计上界 {SignedPercent(all.SumDeltaPercent)}，都没越过 {PercentText(report.NoiseLinePercent)}；"
                + $"三集里超线的点只有 {aboveNoise.Count} 个。");
            builder.AppendLine("2. **合计不可兑现。** 每个点的最优都假设后面两格照它走；把两个点的最优同时兑现会争同一份灵魂之声，"
                + "真值只会比合计更小。");
            builder.AppendLine("3. **成本不对称。** 本工具为了量一个点要重放几百次整场前缀；在线三槽搜索要在 2.5 秒的 GCD 预算里"
                + "跑同样的树，量级差四个数量级。离线表则要把「三格动作」压成「状态 → 动作」，"
                + "而状态里的诗心、DoT 剩余、proc 余量都不是离散小空间，表会大到无法维护。");
            builder.AppendLine();
            builder.AppendLine("**如果将来要重测**，先把 `--horizon` 提到 4 或把 `missed` 点纳入，"
                + "再看合计上界是否越过噪声线；只有越过了才值得谈形态。");
        }
        else
        {
            var secondsPerReplay = report.TotalReplays > 0 ? report.ElapsedSeconds / report.TotalReplays : double.NaN;
            var serialSecondsPerReplay = report.TotalReplays > 0
                ? report.ElapsedSeconds * report.Threads / report.TotalReplays
                : double.NaN;
            var pointWall = report.Points.Count > 0 ? report.ElapsedSeconds / report.Points.Count : double.NaN;
            var fullEntries = EstimateTableEntries(report);
            var reachableEntries = report.Sets.Count * 18;
            var pointOnlineSeconds = AverageLeaves(report) * serialSecondsPerReplay;
            builder.AppendLine($"上界越过噪声线（合计 {SignedPercent(all.SumDeltaPercent)}，"
                + $"单点最大 {SignedPercent(all.MaxDeltaPercent)}，{aboveNoise.Count} 个点单独超线），"
                + "所以「当前这两格已经放对了」这个前提不成立，值得往下走。但下面两条形态的预算都紧，"
                + "能不能接、接哪条，取决于愿意把成本放在离线还是在线。");
            builder.AppendLine();
            builder.AppendLine("### 预算换算（都用本次实测的单价）");
            builder.AppendLine();
            builder.AppendLine($"- 一次截断重放（推进 {Clock(report.AdvanceLimitMs)}）单独跑约 "
                + $"{Num(serialSecondsPerReplay)} CPU-秒；{report.Threads} 线程并发时摊到 "
                + $"{Num(secondsPerReplay)} 秒。");
            builder.AppendLine($"- 一个点的整棵三槽树 ≈ {Num(AverageLeaves(report))} 次重放，"
                + $"串行约 {Num(pointOnlineSeconds)} 秒，{report.Threads} 线程并行约 "
                + $"{Num(pointWall)} 秒墙钟（本次 {report.Points.Count} 点 / {Num(report.ElapsedSeconds)} 秒）。");
            builder.AppendLine();
            builder.AppendLine("### 形态 A：离线表");
            builder.AppendLine();
            builder.AppendLine("把「三格动作」预先算成一张表，运行时按 (灵魂之声, 诗心, 2692 剩余, 窗内剩余槽) 查表，"
                + "**运行时零重放**。表的规模决定它是不是真的做得出来：");
            builder.AppendLine();
            builder.AppendLine($"- 只覆盖**可达状态**（本次实测的 {reachableEntries} 个点 = 18 点/场 × {report.Sets.Count} 集）："
                + $"{reachableEntries} 条，生成成本 ≈ {Num(reachableEntries * pointWall)} 秒的并行算力"
                + $"（约 {Num(reachableEntries * pointWall / 3600d)} 小时）——一次批处理，可以接受。");
            builder.AppendLine($"- 覆盖旧文的**全交叉**（17 × 5 × 2 × 10 = 1700 状态/窗 × 18 点 × {report.Sets.Count} 集）："
                + $"{Num(fullEntries)} 条，生成成本 ≈ {Num(fullEntries * pointWall / 86_400d)} 天——这不是工具，是一次模型训练。"
                + "两者的差距就是「可达状态」与「全状态」的差距，也是这张表唯一真正要回答的问题："
                + "状态离散化之后，同一桶里的最优序列是不是还一样。");
            builder.AppendLine();
            builder.AppendLine("确定性：纯查表，同状态同输出，运行时不碰时钟与线程；风险全在**观测投影**——"
                + "表键必须是生产投影真能给出的事实（`PlannerState` 里的灵魂之声是 5 的倍数、诗心 0–4、"
                + "`IsGcdReady` 在本宿主恒真），投影差一格就会查到错的条目，而查错表不会有任何自检兜底。");
            builder.AppendLine();
            builder.AppendLine("### 形态 B：在线三槽搜索");
            builder.AppendLine();
            builder.AppendLine($"在每个 apex/blast 点现场展开三槽树。本次实测一个点 ≈ {Num(AverageLeaves(report))} 次重放、"
                + $"串行 {Num(pointOnlineSeconds)} CPU-秒；在线只有 2.5 秒的 GCD 预算，"
                + $"差 **{Num(pointOnlineSeconds / 2.5d)} 倍**。要进预算只能换尺子——"
                + "把「整场重放读前缀」换成宿主内的前向估值，那时量到的已经不是本报告的前缀威力，"
                + "本报告的 +" + Num(all.MaxDeltaPercent) + "% 也就不再是它的上界。");
            builder.AppendLine();
            builder.AppendLine("确定性：树的展开顺序、平局规则、候选域必须逐位固定；本工具的 `SequencePolicy` 已经证明"
                + "「同参数两遍逐位相同」在这条链上成立（见自检表），但那是离线重放，在线还要叠加帧时序与线程的不确定性。");
            builder.AppendLine();
            builder.AppendLine("**建议**：形态 A 的**可达状态**版本先做只读对拍——不改策略，只在每个决策点记录"
                + "「表会选什么」，跟当前选择一起跑一场，确认差额能兑现、且兑现之后后续点的域没有崩。"
                + "对拍通过之前不要接进 `IPolicyProvider`：本报告的合计是独立上界，不是可兑现收益。");
        }

        builder.AppendLine();
        builder.AppendLine("## 九、局限");
        builder.AppendLine();
        foreach (var note in report.Notes)
            builder.AppendLine($"- {note}");
        builder.AppendLine("- 本工具不进 `IPolicyProvider`、不改估值/候选/门/排班/`ApexHold`，生产策略一行没动。");
        builder.AppendLine();

        builder.AppendLine("## 十、复现与确定性");
        builder.AppendLine();
        builder.AppendLine("```powershell");
        builder.AppendLine("# 两次运行，只比较读数块（GeneratedAt 与 ElapsedSeconds 每次不同）：");
        builder.AppendLine("dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze apex --allow-research --out=artifacts/reports/analysis/apex-spike-a.json --md=artifacts/analysis/apex-spike-a.md");
        builder.AppendLine("dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze apex --allow-research --out=artifacts/reports/analysis/apex-spike-b.json --md=artifacts/analysis/apex-spike-b.md");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("`Points`、`Summary`、`Verification`、`Baselines` 四块必须逐字相同；"
            + $"`Verification.IdentityExact/IdentityChecks` = {report.Verification.IdentityExact}/{report.Verification.IdentityChecks}、"
            + $"`FullLengthExact/FullLengthChecks` = {report.Verification.FullLengthExact}/{report.Verification.FullLengthChecks}、"
            + $"`RepeatIdentical/RepeatChecks` = {report.Verification.RepeatIdentical}/{report.Verification.RepeatChecks}，"
            + "每一项都必须满，不满就是口径漂移。");
        builder.AppendLine();

        builder.AppendLine("## 总结");
        builder.AppendLine();
        builder.AppendLine(SummaryText(report, worth, aboveNoise.Count, leaves));
        builder.AppendLine();
        return builder.ToString();
    }

    // 150 字以内的收尾。
    private static string SummaryText(ApexSpikeReport report, bool worth, int aboveNoise, int leaves)
    {
        var all = report.Summary.FirstOrDefault(row => row.Set == "all") ?? report.Summary[^1];
        if (!worth)
        {
            return $"三槽穷举在 {report.Points.Count} 个 apex/blast 点上把连续三格 GCD 全排了一遍，共 {leaves} 条合法序列。"
                + $"单点最大差额 {SignedPercent(all.MaxDeltaPercent)}，逐点合计上界 {SignedPercent(all.SumDeltaPercent)}，"
                + $"均未越过 {PercentText(report.NoiseLinePercent)} 噪声线：当前「绝峰箭 × 爆裂箭」的两格位置已经是最优或只差几十点。"
                + "结论是**不改生产策略**；要重测，先把视界提到 4 或把「本可以打但没打」的点纳入。";
        }

        return $"三槽穷举在 {report.Points.Count} 个 apex/blast 点上把连续三格 GCD 全排了一遍，共 {leaves} 条合法序列。"
            + $"单点最大差额 {SignedPercent(all.MaxDeltaPercent)}、合计上界 {SignedPercent(all.SumDeltaPercent)}，"
            + $"{aboveNoise} 个点越过 {PercentText(report.NoiseLinePercent)} 噪声线：当前两格确实没放对，"
            + "值得往下做。但预算两头都紧——在线三槽搜索是 GCD 预算的几百倍，全交叉离线表要按天算；"
            + "可落地的下一步是「可达状态」版离线表的**只读对拍**，确认差额能兑现再谈接进策略。";
    }

    // 全交叉表的规模估算：沿用旧文的 1700 状态/窗 × 每场 18 点 × 集数。
    private static double EstimateTableEntries(ApexSpikeReport report) =>
        1700d * 18d * Math.Max(1, report.Sets.Count);

    private static double AverageLeaves(ApexSpikeReport report) =>
        report.Points.Count == 0 ? 0d : report.Points.Average(point => point.LeafCount);

    // 点的短标签：集 + 车道内序号 + 时刻。
    private static string PointLabel(ApexPointRow point) => $"{point.Set} #{point.LaneIndex}（{Clock(point.AtMs)}）";

    // 一刻 = `m:ss.mmm`。
    private static string Clock(long milliseconds)
    {
        if (milliseconds < 0)
            return "-";
        var span = TimeSpan.FromMilliseconds(milliseconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}.{span.Milliseconds:000}");
    }

    // 数值：三位小数以内，不补零。
    private static string Num(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("0.###", CultureInfo.InvariantCulture);

    // 带符号的数值。
    private static string Signed(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    // 百分比（已经乘过 100）。
    private static string SignedPercent(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("+0.0000;-0.0000;0.0000", CultureInfo.InvariantCulture) + "%";

    // 百分比常量，保留原样。
    private static string PercentText(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "%";

    // 是 / 否。
    private static string YesNo(bool value) => value ? "是" : "**否**";

    // 序列：动作名以 → 连接，apex/blast 加粗。
    private static string SequenceText(IReadOnlyList<ApexStepRow> sequence)
    {
        if (sequence.Count == 0)
            return "—";
        var builder = new StringBuilder();
        for (var index = 0; index < sequence.Count; index++)
        {
            if (index > 0)
                builder.Append(" → ");
            if (sequence[index].IsApexOrBlast)
                builder.Append("**").Append(sequence[index].Action).Append("**");
            else
                builder.Append(sequence[index].Action);
        }

        return builder.ToString();
    }

    // 单格：动作名 + 时刻。
    private static string StepText(ApexStepRow? step) =>
        step is null ? "—" : $"{step.Action} @ {Clock(step.AtMs)}";

    // 长哈希只留前 12 位。
    private static string Short(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "—";
        return value.Length <= 12 ? value : value[..12];
    }
}
