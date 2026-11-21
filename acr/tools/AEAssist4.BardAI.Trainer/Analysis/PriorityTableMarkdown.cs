using System.Globalization;
using System.Text;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把一次 `search table` 的读数渲染成 markdown（顺序就是验收顺序：先判、再学习过程、再表、再三轴、再 G4、最后局限）。
///
/// <para>
/// 报告要把"没兑现"的原因读出来而不是含糊过去：没有接受项时给出被拒原因分布与"离门槛多近"，
/// 有接受项但 20 副本判负时点名是哪一集哪一道门。读者不必重跑就能判断该继续学表还是该转向别的假设。
/// 顶部固定写清"这是第几次运行、判据是哪一版"，免得两次不同判据的报告被当成同一件事。
/// </para>
/// </summary>
internal static class PriorityTableMarkdown
{
    /// <summary>写入文件，返回路径。</summary>
    public static string Write(PriorityTableReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>渲染成 markdown 文本。</summary>
    public static string Render(PriorityTableReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder(16_384);
        text.Append("# 状态桶 → 动作优先级表（模拟器当裁判）\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"运行标签 `{report.Options.Run}`，判据 **v2**：dev 副本 **逐条 Δ ≥ 0** 且**合并均值 > +0.10 %** 才接受一条交换（v1 用中位，n=3 时它等价于「至少两条各自涨 >0.10 %」，已弃用）。\n\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"dev `{report.Options.Dev}`（`--dev-copies={report.Options.DevCopyCount}`，实际 {report.Options.DevCopies.Count} 条副本），"
            + $"预算 {report.Options.Budget} 次重放（实际 {report.Search.Evaluations} 次），"
            + $"轴 `{report.Options.Landscape}`，约束档 基线 `{report.Options.Profile}` / 候选侧 `{report.Options.CandidateProfile}`，"
            + $"换序深度 {report.Options.PromoteDepth}，扣住提议 {(report.Options.HoldMoves ? "开" : "关")}，"
            + $"起点 {(report.Options.Resume ? "读已有表" : "空表")}。\n\n"));
        if (report.Options.CandidateProfile != report.Options.Profile)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"**两侧不同档**：基线侧仍走生产贪心（`{report.Options.Profile}` 的启发式裁剪），"
                + $"候选侧换成 `{report.Options.CandidateProfile}`——差值的来源因此不只是换序，还包括"
                + $"「生产贪心根本看不到、被 `BardPruneRules` 裁掉的动作」重新进入候选域。\n\n"));
        }
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"表落 `{report.TablePath}`（SHA-256 `{report.TableHash}`，{report.Search.Table.BucketCount} 桶 / "
            + $"{report.Search.Table.EntryCount} 条目），耗时 {Elapsed(report.Elapsed)}。\n\n"));
        var judgeSource = report.Options.JudgeDamage ? "PolicyDamageDealt" : "PolicyExpectedDamage";
        var judgeNote = report.Options.JudgeDamage
            ? "世界结算伤害：含队伍支援窗、增伤、暴击/直击；判据换了，生产 `ObjectiveValue` 仍是原始威力，不随之改变"
            : "确定性期望伤害；生产 `ObjectiveValue` 是原始威力，两者都不含队伍窗";
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"学习判据读 `{judgeSource}`（{judgeNote}）；验收再走三轴 20 副本与 G1–G4。\n\n"));
        text.Append("判据只用**配对重放**的读数（两侧同集同副本同种子，差值来自策略）；");

        AppendVerdict(text, report);
        AppendLearning(text, report);
        AppendShape(text, report);
        AppendSets(text, report);
        AppendHardSet(text, report);
        AppendLimits(text, report);
        return text.ToString();
    }

    private static void AppendVerdict(StringBuilder text, PriorityTableReport report)
    {
        text.Append("## 一、结论\n\n");
        text.Append(report.Proposable
            ? "**判「可提案」**：四道门全过，且三轴没有一集显著为负。\n\n"
            : "**判负**：不满足「四门全过且三轴无任一集显著为负」，或表本身是空的。\n\n");

        text.Append("| 门 | 集 | 判 | 读数 |\n");
        text.Append("|---|---|---|---|\n");
        foreach (var set in report.Sets)
        {
            var eval = set.Readings.Eval;
            AppendGateRow(text, "G1 威力", set.Set, set.Match.Potency, eval.PotencyDelta);
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| G2 伤害 | `{set.Set}` | {set.DamageGate.Status} | {set.DamageGate.Detail} |\n"));
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| G3 原则 | `{set.Set}` | {(set.Match.Principles.Passed ? "pass" : "fail")} | {set.Match.Principles.Detail} |\n"));
        }

        if (report.HardSet is { } hard)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| G4 hard set | `{report.HardSet.Path}` | {(hard.Verdict.Passed ? "pass" : "fail")} | {hard.Verdict.Detail} |\n"));
        }
        else
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| G4 hard set | `{report.Options.HardSetPath}` | skipped | 文件不存在：没跑 G4（不参与总判决） |\n"));
        }

        text.Append("\n### 结论依据\n\n");
        foreach (var note in report.Notes)
            text.Append(string.Create(CultureInfo.InvariantCulture, $"- {note}\n"));
        text.Append('\n');
    }

    private static void AppendGateRow(StringBuilder text, string gate, string set, GateVerdict verdict, PairedDelta delta)
    {
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| {gate} | `{set}` | {(verdict.Passed ? "pass" : "fail")} | median={Absolute(delta.Median)} "
            + $"pos={delta.Positive} neg={delta.Negative} p={delta.SignTestPValue:0.####} |\n"));
    }

    private static void AppendLearning(StringBuilder text, PriorityTableReport report)
    {
        var search = report.Search;
        text.Append("## 二、学习过程\n\n");
        if (report.Options.CandidateProfile == report.Options.Profile)
        {
            text.Append("基线 = `GreedyPolicy` + 默认排班；起点是空表（空表 = 逐条退回贪心，所以起点与基线逐位相同）。\n");
        }
        else
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"基线 = `GreedyPolicy` + 默认排班（`{report.Options.Profile}`）；起点是空表，但候选侧在 `{report.Options.CandidateProfile}` 下重放，"
                + $"空表只表示「逐条退回宿主贪心」，**不**表示起点与基线逐位相同——起点本身已经换了候选域。\n"));
        }
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"共 {search.Steps.Count} 条提议：{search.Accepted.Count} 接受 / {search.Rejected.Count} 拒绝；"
            + $"其中 Δ 不为 0 的 {search.NonZeroSteps} 条、**提交序列**有变化的 {search.DecisionChangingSteps} 条。\n"));
        text.Append("提交序列 = `DecisionHash` 的输入：宿主每次 `Submit` 记下的「（时刻, 动作 id）」按提交顺序做 FNV-1a。"
            + "它含零伤害动作（例如往空闲 weave 槽里塞一发 Nature's Minne），也含「同一个动作换了个时刻」——"
            + "所以「提交序列变了、Δ期望恰好为 0」不是矛盾，而是这一族的常态（见「六、局限」）。\n");
        text.Append("「决策没变」与「改了但没赚」是两件事，下面分开报。\n\n");

        text.Append("| dev | 基线期望伤害 | 最终期望伤害 | Δ期望 | Δ威力 | 决策改变 |\n");
        text.Append("|---|---:|---:|---:|---:|---|\n");
        for (var index = 0; index < search.Baseline.Count; index++)
        {
            var baseline = search.Baseline[index];
            var final = search.Final[index];
            var expectedDelta = final.Reading.PolicyExpectedDamage - baseline.Reading.PolicyExpectedDamage;
            var expectedPercent = baseline.Reading.PolicyExpectedDamage > 0
                ? expectedDelta / baseline.Reading.PolicyExpectedDamage
                : double.NaN;
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{baseline.Copy}` | {baseline.Reading.PolicyExpectedDamage:0.#} | {final.Reading.PolicyExpectedDamage:0.#} | "
                + $"{Percent(expectedPercent)} | {final.Reading.PolicyPotency - baseline.Reading.PolicyPotency:+0.###;-0.###;0} | "
                + $"{(final.Reading.DecisionHash != baseline.Reading.DecisionHash ? "yes" : "no")} |\n"));
        }

        text.Append('\n');

        text.Append("### 学习期注入账\n\n");
        var stats = report.LearningStats;
        text.Append("最后一轮记录时，表策略两条车道被问到的次数与实际用法（说明这张表真的进了决策路径，不是没人读的文件）。\n\n");
        text.Append("| 车道 | 命中表 | 扣住 | 桶缺失→退路 | 候选不在表→退路 | 共问 |\n");
        text.Append("|---|---:|---:|---:|---:|---:|\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| gcd | {stats.Gcd.Accepted} | {stats.Gcd.Held} | {stats.Gcd.NoBucket} | {stats.Gcd.NoCandidate} | {stats.Gcd.Waits} |\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| ogcd | {stats.Ogcd.Accepted} | {stats.Ogcd.Held} | {stats.Ogcd.NoBucket} | {stats.Ogcd.NoCandidate} | {stats.Ogcd.Waits} |\n"));
        text.Append('\n');
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"绝峰箭出现在 GCD 候选域里的比例：{Percent(search.ApexOfferRate)}（{search.ApexOffered}/{search.GcdDecisions} 条 GCD 决策）。这条不是为了判表，而是为了定位上限：被上游资格门挡在域外的报价，表再怎么排次序也补不回来。\n\n"));

        if (search.Accepted.Count > 0)
        {
            text.Append("### 接受项\n\n");
            text.Append("| 轮 | 桶 | 车道 | 换前 | 换后 | 逐 dev Δ | 中位 | 合并均值 | 决策变了 |\n");
            text.Append("|---:|---|---|---|---|---|---:|---:|---:|\n");
            foreach (var step in search.Accepted)
            {
                text.Append(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {step.Round} | `{step.Bucket}` | {(step.IsGcd ? "gcd" : "ogcd")} | {Actions(step.Before)} | "
                    + $"{Actions(step.After)} | {string.Join(" / ", step.DeltasPercent.Select(Percent))} | "
                    + $"{Percent(step.MedianPercent)} | {Percent(step.MeanPercent)} | {step.ChangedCopies}/{step.Deltas.Count} |\n"));
            }

            text.Append('\n');
        }

        text.Append("### 被拒原因\n\n");
        var rejected = search.Rejected
            .GroupBy(step => step.Reason, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .ToList();
        if (rejected.Count == 0)
        {
            text.Append("没有被拒的提议。\n\n");
        }
        else
        {
            text.Append("| 原因 | 次数 | 其中决策未变 | 示例桶（Δ 中位 / 合并均值） |\n");
            text.Append("|---|---:|---:|---|\n");
            foreach (var group in rejected)
            {
                var sample = group.OrderByDescending(step => step.MeanPercent).First();
                text.Append(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {group.Key} | {group.Count()} | {group.Count(step => step.ChangedCopies == 0)} | "
                    + $"`{sample.Bucket}` {(sample.IsGcd ? "gcd" : "ogcd")} "
                    + $"（{Percent(sample.MedianPercent)} / {Percent(sample.MeanPercent)}） |\n"));
            }

            text.Append('\n');
        }

        // 被拒提议里最接近接受的那几条：只看"被拒了多少条"看不出是"差一点"还是"差很远"。
        var closest = search.Rejected
            .OrderByDescending(step => step.MeanPercent)
            .ThenBy(step => step.Bucket, StringComparer.Ordinal)
            .ThenBy(step => step.IsGcd)
            .Take(5)
            .ToList();
        if (closest.Count > 0)
        {
            text.Append("### 最接近被接受的提议\n\n");
            text.Append("按**合并均值**从高到低取前 5 条（全是被拒的）。它们回答「离 +0.10 % 的门槛差多远」，\n");
            text.Append("也顺带说明被拒是因为「有 dev 亏」还是「均值不够」——两种拒法的下一步不同。\n\n");
            text.Append("| 桶 | 车道 | 换前 | 换后 | 逐 dev Δ | 中位 | 合并均值 | 决策变了 | 拒因 |\n");
            text.Append("|---|---|---|---|---|---:|---:|---:|---|\n");
            foreach (var step in closest)
            {
                text.Append(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| `{step.Bucket}` | {(step.IsGcd ? "gcd" : "ogcd")} | {Actions(step.Before)} | {Actions(step.After)} | "
                    + $"{string.Join(" / ", step.DeltasPercent.Select(Percent))} | {Percent(step.MedianPercent)} | "
                    + $"{Percent(step.MeanPercent)} | {step.ChangedCopies}/{step.Deltas.Count} | {step.Reason} |\n"));
            }

            text.Append('\n');
        }

        text.Append("### 轮次\n\n");
        text.Append("| 轮 | 提议 | 接受 | 拒绝 | 接受项 Δ中位的中位 | 接受项合并均值的中位 |\n");
        text.Append("|---:|---:|---:|---:|---:|---:|\n");
        foreach (var round in search.Rounds)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {round.Round} | {round.Proposals} | {round.Accepted} | {round.Rejected} | "
                + $"{(round.MedianGainPercent is { } median ? Percent(median) : "-")} | "
                + $"{(round.MeanGainPercent is { } mean ? Percent(mean) : "-")} |\n"));
        }

        text.Append('\n');
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"预算用量 {search.Evaluations}/{search.Budget} 次重放{(search.Truncated ? "（预算耗尽，剩余提议未试）" : string.Empty)}。\n\n"));
    }

    private static void AppendShape(StringBuilder text, PriorityTableReport report)
    {
        text.Append("## 三、表的形状\n\n");
        var table = report.Search.Table;
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"桶数 {table.BucketCount}、条目数 {table.EntryCount}。桶键写法 `s<歌>-v<灵魂之声档>-r<诗心档>-p<proc>-d<DoT档>-f<自身增伤>-b<爆发窗档>-e<目标数档>-w<weave档>-n<窗距离档>`。\n\n"));
        text.Append("| 维 | 档 |\n");
        text.Append("|---|---|\n");
        text.Append("| 战歌 | 无 / 贤者 / 军神 / 放浪（4） |\n");
        text.Append("| 灵魂之声 | 0 / 1–39 / 40–79 / 80–100（4） |\n");
        text.Append("| 诗心 | 0 / 1 / 2 / ≥3（4） |\n");
        text.Append("| 鹰眼 proc | 无 / 有（2） |\n");
        text.Append("| 两条 DoT 剩余 | 断 / <7 s / 7–20 s / >20 s，取更差（4） |\n");
        text.Append("| 自身增伤状态 | 125/141/2216/2217/2218/2964 都不在 / 有一个在（2） |\n");
        text.Append("| 爆发窗 | 时间轴未声明 / 窗外 / 窗内（3） |\n");
        text.Append("| 目标数 | 1 / 2 / ≥3（3） |\n");
        text.Append("| weave 空位 | 0 格 / 1 格 / ≥2 格或宿主没报读数（3） |\n");
        text.Append("| 窗距离 | 窗内（0）/ 距下一窗起点 ≤1 GCD / ≤3 GCD / >3 GCD / 不可知（5） |\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"\n键空间 4×4×4×2×4×2×3×3×3×5 = {PriorityBucket.SpaceSize}；表行数上限 {PriorityBucket.MaxBuckets}，只保留回放里真走过的桶（表里没有的桶逐条退回贪心）。\n\n"));

        // 新维度的命中分布：决策次数与表行数分开报——前者证明"走到过"，后者证明"真的分开记账了"。
        var distanceBuckets = report.Search.DistanceTierBuckets;
        var occurrences = report.Search.DistanceTierOccurrences;
        text.Append("窗距离档的命中分布（学习期最后一轮）：\n\n");
        text.Append("| 档 | 表行数 | 决策次数 |\n");
        text.Append("|---|---:|---:|\n");
        for (var tier = 0; tier < PriorityBucket.BurstDistanceTierCount; tier++)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {PriorityBucket.BurstDistanceTierLabel(tier)} | {distanceBuckets[tier]} | {occurrences[tier]} |\n"));
        }

        text.Append('\n');
        if (table.BucketCount > 0)
        {
            text.Append("学到的桶（前 20）：\n\n");
            foreach (var key in table.Keys.Take(20))
                text.Append(string.Create(CultureInfo.InvariantCulture, $"- `{key}`\n"));
            text.Append('\n');
        }
    }

    private static void AppendSets(StringBuilder text, PriorityTableReport report)
    {
        text.Append("## 四、三轴 20 副本配对\n\n");
        text.Append("同一 parse 上跑两侧（表策略 vs 贪心），逐副本取差再汇总；符号检验是双侧精确检验。\n\n");
        text.Append("| 集 | n | ΔR 中位 | Δ威力 中位 | Δ伤害 中位 | Δ期望 中位 | 决策改变 |\n");
        text.Append("|---|---:|---:|---:|---:|---:|---:|\n");
        foreach (var reading in report.Sets)
        {
            var eval = reading.Readings.Eval;
            var expected = reading.Readings.ExpectedDelta;
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{reading.Set}` | {eval.Copies} | {Percent(eval.RatioDelta.Median)} | {Absolute(eval.PotencyDelta.Median)} | "
                + $"{Absolute(eval.DamageDelta.Median)} | {Absolute(expected.Median)} | {eval.DecisionChanges} |\n"));
        }

        text.Append("\n### 符号检验\n\n");
        text.Append("| 集 | 轴 | pos | neg | zero | p |\n");
        text.Append("|---|---|---:|---:|---:|---:|\n");
        foreach (var reading in report.Sets)
        {
            var eval = reading.Readings.Eval;
            AppendSignRow(text, reading.Set, "威力", eval.PotencyDelta);
            AppendSignRow(text, reading.Set, "伤害", eval.DamageDelta);
            AppendSignRow(text, reading.Set, "期望", reading.Readings.ExpectedDelta);
        }

        text.Append("\n### 逐门读数\n\n");
        foreach (var reading in report.Sets)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"- `{reading.Set}` G1 {Verdict(reading.Match.Potency)}：{reading.Match.Potency.Detail}\n"));
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"- `{reading.Set}` G2 {reading.DamageGate.Status}：{reading.DamageGate.Detail}\n"));
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"- `{reading.Set}` G3 {Verdict(reading.Match.Principles)}：{reading.Match.Principles.Detail}\n"));
        }

        text.Append('\n');
    }

    private static void AppendSignRow(StringBuilder text, string set, string axis, PairedDelta delta)
    {
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| `{set}` | {axis} | {delta.Positive} | {delta.Negative} | {delta.Zero} | {delta.SignTestPValue:0.####} |\n"));
    }

    private static void AppendHardSet(StringBuilder text, PriorityTableReport report)
    {
        text.Append("## 五、G4 hard set\n\n");
        if (report.HardSet is not { } hard)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"`{report.Options.HardSetPath}` 不存在 → **skipped**（本仓当前没有生成过 hard set）。\n\n"));
            return;
        }

        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"`{hard.Path}`：{hard.Observations.Count} 个硬点，判决 {(hard.Verdict.Passed ? "pass" : "fail")}（{hard.Verdict.Detail}）。\n\n"));
        text.Append("| 硬点 | Δ威力 |\n");
        text.Append("|---|---:|\n");
        foreach (var observation in hard.Observations)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {observation.Entry.Describe()} | {observation.DeltaPotency:+0.###;-0.###;0} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendLimits(StringBuilder text, PriorityTableReport report)
    {
        text.Append("## 六、局限与读法\n\n");
        text.Append("- 桶里没有「队伍支援窗」：它在世界侧（`SimulatedPartySpec` 的 120 s 周期乘区），");
        text.Append("`PlannerState` 不暴露任何字段。桶用「自身增伤状态 + 声明爆发窗 + 窗距离」代替，是最近似的可见代理；");
        text.Append("free 轴上 `BurstWindowKnown=false`，爆发窗档恒为「未声明」、窗距离档恒为「不可知」，只有带轴集才带信息。\n");
        text.Append("- 窗距离档用的是 `PlannerState.NextBurstInMs`（时间轴投影进状态的「距下一窗起点还有多少毫秒」），");
        text.Append("边界切在当帧 `GcdDurationMs` 的 1 倍与 3 倍（没有读数时退回 2500 ms）——所以「窗前一拍」在加速装下按真实 GCD 判，");
        text.Append("不是固定毫秒。它的粒度只到档：同一档里窗前 2.4 s 与 0.1 s 仍然同桶，这一维不解决「最后一毫秒」的取舍。\n");
        text.Append("- 这套桶与 S2 的 `PriorityStateBucket` **不是同一套档位**：S2 用 DoT 10 s/20 s 两刀、没有团辅/目标数/weave 维（106 桶）；");
        text.Append("S3 按任务书用 DoT 7 s/20 s，并补了增伤、爆发窗、目标数、weave、窗距离五维。名字相近不代表可以直接对读。\n");
        text.Append("- dev 含 `reference-102`：它在 `ScenarioConstants` 里登记为封存集，");
        text.Append("但本轮协议（m00001）指定三条轴既是 dev 又是验收轴，所以本报告里 `reference-102` 的读数是**样本内**的，");
        text.Append("不能再当「封存集证据」。\n");
        text.Append("- 接受判据是**相对当前表**的 Δ（坐标上升单调），报告里的 dev 表是**相对贪心基线**的 Δ；两者口径不同，不能横向比。\n");
        text.Append("- G2 在决策逐位相同时记 `skip`：同一串决策打出的实际伤害当然完全相同，拿它判负没有信息量；");
        text.Append("`SelfPlayJudge` 的共享语义（决策变了才要求 median ΔDamage > 0）没有改，解释只在本报告这一侧。\n");
        text.Append("- `DecisionHash` 是**提交指纹**，不是伤害序列：`RoutineHost.Submit` 每选中一个动作就记一条（时刻, 动作 id），"
            + "零伤害动作也记、同一动作换个时刻也变。实测一例：把 `7408`（Nature's Minne，0 威力）提到一个贪心选择「什么都不做」的 oGCD 桶首位，"
            + "三条 dev 里共多出 3 发提交、伤害动作的多重集不变，于是提交序列变了而 Δ期望恰好为 0.0000 %。"
            + "「决策变了但没赚」在这一族里的真实含义是「换了提交，但没换到伤害动作的集合」。\n");
        text.Append("- 表的语义只有次序，没有收益/权重：一条交换被接受，只说明 dev 副本的期望伤害没降且合并均值过线，");
        text.Append("不代表这个桶在所有副本上都对。\n\n");
        text.Append("## 七、复现\n\n");
        text.Append("```powershell\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search table --dev={report.Options.Dev} "
            + $"--dev-copies={report.Options.DevCopyCount} "
            + $"--budget={report.Options.Budget} --max-rounds={report.Options.MaxRounds} --hot={report.Options.Hot} "
            + $"--sets={report.Options.Sets} --copies={report.Options.Copies} --landscape={report.Options.Landscape} "
            + $"--constraint-profile={report.Options.Profile} --candidate-profile={report.Options.CandidateProfile} "
            + $"--judge={(report.Options.JudgeDamage ? "damage" : "expected")} "
            + $"--promote-depth={report.Options.PromoteDepth} --moves={(report.Options.HoldMoves ? "promote+hold" : "promote")} "
            + $"--table={report.Options.TablePath} --out={report.Options.OutputPath} --run={report.Options.Run}\n"));
        text.Append("```\n\n");
        text.Append("同一组参数重跑应得到逐字节相同的表（同一个 SHA-256）与除耗时行外相同的本报告。\n");
    }

    // 桶键里的动作序列：空列表写成 (empty)，否则用动作 id——名次要靠动作表翻译，报告不该自带一份会漂的翻译表。
    private static string Actions(IReadOnlyList<uint> actions) =>
        actions.Count == 0 ? "(empty)" : string.Join(" > ", actions.Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private static string Percent(double value) =>
        double.IsNaN(value) ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{value:+0.0000%;-0.0000%;0.0000%}");

    // 绝对量（威力/伤害/期望的点数差）不能用百分比格式：0.539 % 的比率差换成功力是几十到几百点。
    private static string Absolute(double value) =>
        double.IsNaN(value) ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{value:+0.#;-0.#;0.#}");

    private static string Verdict(GateVerdict verdict) => verdict.Passed ? "pass" : "fail";

    private static string Elapsed(TimeSpan elapsed) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)elapsed.TotalMinutes}m{elapsed.Seconds:00}s");
}
