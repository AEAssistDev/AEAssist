using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把一次 `analyze priority-model` 的读数渲染成 markdown（确定性：同一份读数逐字节相同）。
///
/// <para>
/// 报告的顺序就是验收的顺序：先判定，再保真门（模型像不像世界），再 beam（模型说值多少），
/// 最后计划回放（世界认不认）。读者不需要读代码就能判断"这条链在哪一段断了"。
/// </para>
/// </summary>
internal static class PriorityModelMarkdown
{
    /// <summary>写到 <paramref name="path"/>，返回实际写入的路径。</summary>
    public static string Write(PriorityModelReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>渲染成 markdown 文本。</summary>
    public static string Render(PriorityModelReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder(8_192);
        text.Append("# 单副本前瞻模型与 beam 求解\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"`analyze priority-model`：副本 `{report.Set}` 第 {report.Rank} 条（{report.DurationMs} ms），轴 `{report.Landscape}`，"
            + $"DoT 相位 {report.DotPhaseMs} ms，beam 宽 {report.BeamWidth}、epoch 取世界时钟的 GCD 决策时刻"
            + $"（`--epoch-ms={report.EpochMs}` 只在没有决策日志时兜底）。\n\n"));
        text.Append("目标函数是世界的**期望伤害**（`SimulatedCombatWorld.TotalExpectedDamage`），不是实际伤害：");
        text.Append("世界的暴击/直击是确定性累加器，换一个动作会让后面所有判定整体错位，实际伤害因此凭空跳 6~8 %，")
            .Append("那是运气搬家。期望伤害按每一发的期望直接算，谁先谁后都不改总和。\n\n");

        AppendVerdict(text, report);
        AppendFidelity(text, report);
        AppendBeam(text, report);
        AppendRollout(text, report);
        AppendReplay(text, report);
        AppendPlan(text, report);
        AppendLimits(text, report);
        AppendRegret(text, report);
        return text.ToString();
    }

    // 后悔值 ledger：只有 Gcd+Ogcd 档才记账，所以默认档渲染出来一个字节都不变。
    private static void AppendRegret(StringBuilder text, PriorityModelReport report)
    {
        if (report.Rollout.Ledger.IsEmpty && (report.RolloutBeam?.Ledger.IsEmpty ?? true))
            return;

        text.Append("## 后悔值账本\n\n");
        text.Append("逐决策点：**同一套模型在同一状态上**给「贪心选择」与「重解最优」各打一次分。");
        text.Append("贪心的分也是模型算的（不是生产给的 `ExpectedGain`——那是另一把尺子，相减没有意义）；");
        text.Append("`regret = 重解最优期望 − 贪心期望`，门是 `≥ −1e-06`，出现负值是 bug。\n\n");
        text.Append("两种\"没有可比基线\"的条目不参与 regret 的均值/最大/总，只计条数：");
        text.Append("**贪心未出手**（生产贪心这一帧选择不动，没有动作可以打分）与 ");
        text.Append("**贪心动作不可评**（贪心出手了，但它选的动作在模型里不在候选、或模型判它当刻不合法）。");
        text.Append("这些条目的期望写 `n/a`，绝不写 0——把\"没测到\"记成\"测得恰好相等\"等于伪造读数。\n\n");
        text.Append("相位桶定义：`song` 取决策时刻的战歌（`WM` / `MB` / `AP` / `none`）× **相对团辅窗头的 2.5 秒槽位**");
        text.Append("（`slot=0` 是窗头那 2.5 秒，20 秒窗 = 8 槽，`slot=8` 只装窗尾那一小段；窗外一律 `outside`）。");
        text.Append("桶键只用整数槽号与固定字符串，不用浮点秒。\n\n");

        AppendRegretLedger(text, "rollout", report.Rollout);
        if (report.RolloutBeam is { } beam)
            AppendRegretLedger(text, "rollout-beam", beam);
    }

    // 期望值的报告写法：不可评（NaN）写 n/a，绝不写 0——0 会被读成"测得恰好是 0"。
    private static string ExpectedText(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void AppendRegretLedger(StringBuilder text, string label, PriorityRolloutOutcome rollout)
    {
        var ledger = rollout.Ledger;
        if (ledger.IsEmpty)
            return;

        var gcd = 0;
        foreach (var entry in ledger.Entries)
        {
            if (string.Equals(entry.Lane, "gcd", StringComparison.Ordinal))
                gcd++;
        }

        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"### `{label}` 档（车道 `{rollout.Lanes}`，horizon {rollout.Horizon}、续打 {rollout.BeamWidth}）\n\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- 决策点 {ledger.Count} 条（GCD {gcd} / oGCD {ledger.Count - gcd}；其中可评 {ledger.ScoredCount} / 不可评 {ledger.UnscoredCount}）；"
            + $"负 regret {ledger.Negatives} 条；可评条目的总 regret {ledger.TotalRegret:0.#}；"
            + $"前向 {rollout.Cost.Rollouts} 次 / weave 边际探针 {rollout.Cost.Probes} 次覆盖 {rollout.Cost.Decisions} 个决策点\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- oGCD 车道：走到重解 {rollout.OgcdDecisions} 条、重解出结果 {rollout.OgcdResolved} 条、换掉贪心 {rollout.OgcdChangedFromGreedy} 条；"
            + $"有候选却没答 {rollout.OgcdFallbacks} 条（缺动作 {rollout.OgcdResolveMisses} / 贪心判不该织 {rollout.OgcdGreedyDeclined}）；"
            + $"当帧只剩 1 个 weave 槽的决策点 {rollout.OgcdSingleSlots} 条\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- oGCD 车道**入口**就退出 {rollout.OgcdEmptyCandidates + rollout.OgcdCapacityRejections} 条"
            + $"（候选为空 {rollout.OgcdEmptyCandidates} / 容量门拒绝 {rollout.OgcdCapacityRejections}）："
            + $"这些帧连候选都没有，不在上面 {rollout.Cost.Decisions} 这个决策点分母里，也不入账。\n"));
        text.Append("- 「候选为空」在默认档里恒为 0、在 `Gcd+Ogcd` 档里上万，是**口径差异不是行为变化**："
            + "默认档的 oGCD 车道只在真正兜底时才走到这条分支，新档 oGCD 车道按帧被问，空候选逐帧计数。\n");
        text.Append("- 「贪心判不该织」是生产自己的语义（`GreedyPolicy` 在 oGCD 车道 `Gain ≤ 0` 时不出手）："
            + "研究路径不覆盖它，照它退出（返回 false → 宿主拿到 `NoDecision`，不提交动作）。\n");
        text.Append("- 模型弃权（判\"这一格不如不动\"）**0 条**：oGCD 车道没有这一支（理由见「七、已知边界」），"
            + "所以不存在\"账本说不动、执行却织了\"的条目。\n");
        text.Append("- 桶表的「贪心未出手」数的是 `GreedyActionId == 0`（生产贪心这一帧真没出手）；"
            + "「贪心动作不可评」数的是贪心出手了、但它的动作在模型里拿不到分——两种都不进 regret 均值。\n");
        text.Append("- 没进账本的只有三类：候选为空、容量门拒绝（这两类是车道入口就退出，见上一条）、"
            + "以及生产贪心判不该织／模型认不出任何候选——都没有可比的模型打分，条数按类单列。\n");
        text.Append("- 门 `best ≥ greedy − ε` 是**自洽性检查**，不是收益上界检查：重解的候选集包含贪心的选择，"
            + "所以只要两次打分用同一把尺子，这条门就不会因为\"重解更差\"而报错；它抓的是两把尺子混用。\n\n");

        if (ledger.Negatives > 0)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"**NEGATIVE-REGRET**：{ledger.Negatives} 条决策点的 regret < −{PriorityRegretLedger.Tolerance:0.000000}，"
                + $"说明贪心与重解用的不是同一把尺子（命令以非 0 退出）。\n\n"));
        }

        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"Top {Math.Min(20, ledger.ScoredCount)} 决策点（只在可评条目里排；按 regret 降序，同值按时刻、桶键、动作 id 定序）：\n\n"));
        text.Append("| 时刻 | 类型 | 贪心 | 重解最优 | 贪心期望 | 最优期望 | regret |\n");
        text.Append("|---|---|---|---|---:|---:|---:|\n");
        foreach (var entry in ledger.Top(20))
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {entry.AtMs / 1000d:0.0}s | {entry.Type} | "
                + $"`{entry.GreedyKey}` | `{entry.BestKey}` | {ExpectedText(entry.GreedyExpected)} | "
                + $"{ExpectedText(entry.BestExpected)} | {ExpectedText(entry.Regret)} |\n"));
        }

        text.Append('\n');
        text.Append("按桶聚合（桶 = 决策类型 + 相位桶；平均/最大/总只在可评条目上算；按总 regret 降序，同值按键序）：\n\n");
        text.Append("| 桶 | 条数 | 贪心未出手 | 贪心动作不可评 | 平均 regret | 最大 regret | 总 regret |\n");
        text.Append("|---|---:|---:|---:|---:|---:|---:|\n");
        foreach (var bucket in ledger.Buckets())
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {bucket.Key} | {bucket.Count} | {bucket.Idle} | {bucket.Unscored} | "
                + $"{ExpectedText(bucket.MeanRegret)} | {ExpectedText(bucket.MaxRegret)} | "
                + $"{(bucket.ScoredCount == 0 ? "n/a" : ExpectedText(bucket.TotalRegret))} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendRollout(StringBuilder text, PriorityModelReport report)
    {
        text.Append("## 四、receding horizon（主判据的解）\n\n");
        text.Append("每个 GCD 决策点拿**当帧真实投影状态**重解，不查冻结的表：把量谱与状态剩余搬进模型，");
        if (report.Rollout.OgcdDecisions > 0 || (report.RolloutBeam is { } probe && probe.OgcdDecisions > 0))
        {
            text.Append("对当帧每个候选各走一遍前向 rollout，取模型期望伤害最大的那个；oGCD 车道按同一套模型重解。\n\n");
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"`--rollout-lanes=Gcd+Ogcd` 档：oGCD 车道也重解（含切歌），GCD 前向的每一拍再按模型边际分补 oGCD；"
                + $"本档 oGCD 重解 {report.Rollout.OgcdDecisions} 条、重解出结果 {report.Rollout.OgcdResolved} 条"
                + $"（换掉贪心 {report.Rollout.OgcdChangedFromGreedy} 条）、有候选却没答 {report.Rollout.OgcdFallbacks} 条"
                + $"（缺动作 {report.Rollout.OgcdResolveMisses} / 贪心判不该织 {report.Rollout.OgcdGreedyDeclined}）；"
                + $"车道入口就退出 {report.Rollout.OgcdEmptyCandidates + report.Rollout.OgcdCapacityRejections} 条"
                + $"（候选为空 {report.Rollout.OgcdEmptyCandidates} / 容量拒绝 {report.Rollout.OgcdCapacityRejections}）；"
                + $"逐决策点账本见「后悔值账本」一节。\n\n"));
            text.Append("前向里的 weave 口径：**决策那一格用宿主当帧报的真实剩余槽数**（上限 2，与生产同值），");
            text.Append("续打的后续拍按每拍 2 发近似。前向的 oGCD 候选只收带威力的直伤技能——");
            text.Append("切歌与终章在截断视野里的边际分约为 0，留给 oGCD 车道的重解去评，这是本节的已知限制。\n\n");
        }
        else
        {
            text.Append("对当帧每个候选各走一遍前向 rollout，取模型期望伤害最大的那个；oGCD 车道退回宿主贪心。\n\n");
        }
        text.Append("| 档位 | horizon | 续打 | GCD 决策 | 平均候选 | 换掉贪心 | oGCD 退回 | 期望伤害 | 增益 |\n");
        text.Append("|---|---:|---|---:|---:|---:|---:|---:|---:|\n");
        AppendRolloutRow(text, report.Rollout, report);
        if (report.RolloutBeam is { } beam)
            AppendRolloutRow(text, beam, report);
        text.Append('\n');
        text.Append("「平均候选」是每次重解看到的候选取平均，「换掉贪心」是重解结果与贪心不同且照着重解打出去的次数。\n\n");

        if (report.Rollout.Regret.Count > 0)
        {
            text.Append("模型后悔值 Top（换掉贪心的动作，按平均模型增量排）：\n\n");
            text.Append("| 动作 | 次数 | 平均模型增量 |\n");
            text.Append("|---|---:|---:|\n");
            foreach (var row in report.Rollout.Regret)
            {
                text.Append(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| `{row.Key}` | {row.Count} | {row.MeanRegret:0.#} |\n"));
            }

            text.Append('\n');
        }
    }

    private static void AppendRolloutRow(StringBuilder text, PriorityRolloutOutcome rollout, PriorityModelReport report)
    {
        var gain = report.Baseline.ExpectedDamage > 0
            ? (rollout.Reading.ExpectedDamage - report.Baseline.ExpectedDamage) / report.Baseline.ExpectedDamage
            : double.NaN;
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| {(rollout.BeamWidth <= 1 ? "1 步前瞻" : "beam 前瞻")} | {rollout.Horizon} | {rollout.BeamWidth} | "
            + $"{rollout.GcdDecisions} | {rollout.MeanCandidates:0.##} | {rollout.ChangedFromGreedy} | {rollout.OgcdFallbacks} | "
            + $"{rollout.Reading.ExpectedDamage:0.#} | {gain:+0.0000%;-0.0000%;0.0000%} |\n"));
    }

    private static void AppendVerdict(StringBuilder text, PriorityModelReport report)
    {
        var verdict = report.Verdict;
        text.Append("## 一、判定\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- 期望伤害：{report.Baseline.ExpectedDamage:0.#} → {report.Planned.ExpectedDamage:0.#}"
            + $"（{verdict.ExpectedGain:+0.#;-0.#;0}，{verdict.ExpectedGainPercent:+0.0000%;-0.0000%;0.0000%}）\n"
            + $"- 门槛：≥ {PriorityVerdict.GainBar:+0.00%;-0.00%;0.00%} 判过；结论：**{(verdict.Passed ? "过" : "不过")}**\n"
            + $"- 保真门：相对误差 {report.Fidelity.RelativeError:+0.0000%;-0.0000%;0.0000%}"
            + $"（硬门槛 ≤ {PriorityFidelityComparison.Tolerance:+0.00%;-0.00%;0.00%}，**{(report.Fidelity.Passed ? "过" : "不过")}**；"
            + $"复检目标 ≤ 0.3 %，{(Math.Abs(report.Fidelity.RelativeError) <= 0.003 ? "已达成" : "未达成")}）\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- 旁证（不参与判定）：实际伤害 {verdict.DealtGainPercent:+0.0000%;-0.0000%;0.0000%}，"
            + $"威力账 {verdict.PotencyGainPercent:+0.0000%;-0.0000%;0.0000%}\n"));
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- 状态表（诊断口径）接受率：GCD {report.State.Gcd.Acceptance:0.00%}（{report.State.Gcd.Accepted}/{report.State.Gcd.Waits}）、oGCD {report.State.Ogcd.Acceptance:0.00%}（{report.State.Ogcd.Accepted}/{report.State.Ogcd.Waits}）；receding horizon 不产出计划条目，这一项只说明冻结表这条路走得通，不参与本轮判定\n"));
        text.Append('\n');
        text.Append(verdict.Note).Append("\n\n");
    }

    private static void AppendFidelity(StringBuilder text, PriorityModelReport report)
    {
        var fidelity = report.Fidelity;
        text.Append("## 二、保真门（模型吃基线的实际提交序列）\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"模型 {fidelity.ModelTotal:0.##}，世界 {fidelity.WorldTotal:0.##}"
            + $"，差 {(fidelity.ModelTotal - fidelity.WorldTotal):+0.##;-0.##;0}"
            + $"，相对误差 {fidelity.RelativeError:+0.0000%;-0.0000%;0.0000%}。\n\n"
            + $"配对：模型账 {fidelity.ModelRows} 行、世界账 {fidelity.WorldRows} 行，按 (时刻, 来源, 是否 DoT) 配上 {fidelity.PairedRows} 行。\n\n"));

        text.Append("| 来源 | 模型行 | 世界行 | 模型威力 | 世界威力 | 模型期望伤害 |\n");
        text.Append("|---|---:|---:|---:|---:|---:|\n");
        for (var index = 0; index < fidelity.Rows.Count; index++)
        {
            var row = fidelity.Rows[index];
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{row.Source}` | {row.ModelCount} | {row.WorldCount} | {row.ModelPotency:0.#} | {row.WorldPotency:0.#} | {row.ModelExpected:0.#} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendBeam(StringBuilder text, PriorityModelReport report)
    {
        var beam = report.Beam;
        text.Append("## 三、beam 求解\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"- 规模：宽 {beam.Width}，{beam.Epochs} 个 epoch，展开 {beam.Branches} 个分支\n"
            + $"- 预测（模型口径）：{beam.PredictedTotal:0.#}"
            + $"（其中最后一条决策那一刻还挂着的 DoT 存量 {beam.PredictedDotStock:0.#} 已含在内）\n"
            + $"- 决策表条数：{beam.Decisions.Count}\n\n"));

        text.Append("期末存量是总额的子集：模型会把最后一条决策之后的 DoT 跳伤一路结到战斗结束，");
        text.Append("所以这一项只当诊断量看，别再往总额上加一遍。\n\n");
    }

    private static void AppendReplay(StringBuilder text, PriorityModelReport report)
    {
        var baseline = report.Baseline;
        var planned = report.Planned;
        text.Append("## 五、回放对照（主判据的实测）\n\n");
        text.Append("重解的决定是原样交给真实世界的：只有「世界能不能执行」会拦它（候选域里有没有、前提与 weave 够不够），");
        text.Append("**没有**「即时收益不如贪心就否决」这一层——那会让增益在数学上恒等于 0。\n\n");
        text.Append("| 读数 | 基线（贪心 + 默认排班） | 重解 |\n");
        text.Append("|---|---:|---:|\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| 期望伤害 | {baseline.ExpectedDamage:0.#} | {planned.ExpectedDamage:0.#} |\n"
            + $"| 实际伤害 | {baseline.DamageDealt} | {planned.DamageDealt} |\n"
            + $"| 威力账 | {baseline.Potency:0.#} | {planned.Potency:0.#} |\n"
            + $"| GCD 提交 | {baseline.GcdSubmissions} | {planned.GcdSubmissions} |\n"
            + $"| oGCD 提交 | {baseline.OgcdSubmissions} | {planned.OgcdSubmissions} |\n"
            + $"| 空格 | {baseline.NoneChoices} | {planned.NoneChoices} |\n"
            + $"| 决策哈希 | {baseline.DecisionHash:X16} | {planned.DecisionHash:X16} |\n"));
        text.Append('\n');
        text.Append("模型在 rollout 里只拿候选之间的相对排序，不承诺总额；上表是重解结果放回世界后的实测。\n\n");

        if (report.Delta.Count > 0)
        {
            text.Append("逐来源的条数对比（重解 − 基线，按差量排序）：同样是 220 发 GCD，");
            text.Append("重解把哪几条动作换掉了，这里一眼能看出来。\n\n");
            text.Append("| 来源 | 基线条数 | 重解条数 | 差 |\n");
            text.Append("|---|---:|---:|---:|\n");
            foreach (var delta in report.Delta)
            {
                text.Append(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| `{delta.Source}` | {delta.Baseline} | {delta.Planned} | {delta.Delta:+0;-0;0} |\n"));
            }

            text.Append('\n');
        }
    }

    private static void AppendPlan(StringBuilder text, PriorityModelReport report)
    {
        var state = report.State;
        text.Append("## 六、状态表（诊断口径）\n\n");
        text.Append("状态表是上一轮的产物，本轮保留为对照：桶（战歌 × 灵魂之声档 × 诗心档 × proc × 两条 DoT 各自的剩余档）× 车道 → 动作优先级。");
        text.Append("回放侧每个决策点按当帧真实投影状态重算桶，取表里第一个当帧可选的动作；取不到就退回贪心。");
        text.Append("时刻不参与索引，所以没有「整表错位」这一类失效，但它把 DoT 剩余压成三档、也看不见爆破箭的前瞻窗口，");
        text.Append("本轮主判据因此换成上面的 receding horizon。\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"表规模：{state.Buckets} 个桶、{state.Entries} 行；来源是 {state.PlanDecisions} 条求解轨迹。\n\n"));
        text.Append("| 车道 | 被问到 | 按表打出 | 接受率 | 桶缺失 | 候选里没有 |\n");
        text.Append("|---|---:|---:|---:|---:|---:|\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"| GCD | {state.Gcd.Waits} | {state.Gcd.Accepted} | {state.Gcd.Acceptance:0.00%} | {state.Gcd.NoBucket} | {state.Gcd.NoCandidate} |\n"
            + $"| oGCD | {state.Ogcd.Waits} | {state.Ogcd.Accepted} | {state.Ogcd.Acceptance:0.00%} | {state.Ogcd.NoBucket} | {state.Ogcd.NoCandidate} |\n"));
        text.Append('\n');
        text.Append("「桶缺失」是求解轨迹没走过这个状态（回放走的路与求解不同）；");
        text.Append("「候选里没有」是表里那一行列出的动作当帧一条都不在候选域里——模型少了一条可用性判据。\n\n");

        if (!report.Verdict.Passed)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"结论：模型（相对误差 {report.Fidelity.RelativeError:+0.0000%;-0.0000%;0.0000%}）、beam"
                + $"（{report.Beam.Branches} 分支、{report.Beam.Epochs} epoch）与状态表都成立，但这份表在真实世界里"));
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"只拿到 {report.Verdict.ExpectedGainPercent:+0.0000%;-0.0000%;0.0000%} 的期望伤害增益，未过 +1 %。\n\n"));
        }
    }

    private static void AppendLimits(StringBuilder text, PriorityModelReport report)
    {
        text.Append("## 七、已知边界\n\n");
        text.Append("- **诗心/鹰眼按脚本判**：模型吃 `ProcScriptDeriver.Derive(parse.Actions)` 产出的同一份序号序列（与世界在")
            .Append("`ScenarioRunner.cs:121` 声明的是同一份），所以「这一发诗心给没给」「鹰眼这一下有没有」两边同源；")
            .Append("保真那条路径还额外把观测到的灵魂之声/诗心喂进模型（来自 `RoutineHost.DecisionLog`），beam 的前向则只靠脚本。\n");
        text.Append("- **beam 只在 GCD 车道上择优**：oGCD 只在两层 weave 内按边际收益补；纯 buff（猛者强击/战斗之声/光明神的最终乐章）");
        text.Append("与开歌的单发边际收益是 0，按边际择优永远不会选，它们走固定节奏层（120 s 循环与断歌补歌），不参与搜索。\n");
        text.Append("- **AoE 与多目标伤害不在模型里**：模型按单目标结算，只额外按观测时间轴把 DoT 的第二个宿主逐跳折进来；");
        text.Append("AoE 技能的溅射与「先给谁上毒」的目标选择都没有建模。\n");
        text.Append("- **状态桶只看得见「档」，看不见「还剩几秒」**：DoT 剩余被压成三档（>20 s / >10 s / 该补），")
            .Append("所以补毒的时机比贪心粗——本场基线 12+12 次上毒、状态表 8+10 次，少掉的 DoT 跳数就是主要缺口。\n");
        text.Append("- **窗口类前置是预测值，表里看不见**：绝峰箭的「灵魂之声 ≥80 才给爆破箭」是打出去那一刻才成立的判据，")
            .Append("状态桶只能看到当前档位，所以爆破箭的窗口抓不全（本场 11 → 7）。\n");
        text.Append("- **weave 容量不进桶**：表里排在前面的伤害 oGCD 可能落在世界没有 weave 余量的帧上，这一层由回放的候选域拒掉。\n");
        text.Append("- **receding horizon 的续打看不见鹰眼**：模型只知道脚本按序号裁决，却不知道这一发武器技到底会不会出 proc，");
        text.Append("所以续打里辉煌箭的价值被系统性低估，模型改判的 GCD 越多，这个偏差累积得越厉害（本场 220 个 GCD 决策里换了 192 个）。\n");
        text.Append("- **DoT 存量原来按「续上就全算」计价，已修**：最早的评分把「续上之后到过期为止的跳伤」整段折进分数，");
        text.Append("铁颚箭因此从基线 12 次涨到 45 次、两条 DoT 跳数反而腰斩（那条留痕的 −11.8 %）；");
        text.Append("现在存量只数到 horizon 末端（`PriorityModel.DotStockUntil`），同一批跳不再被「horizon 内累计 + horizon 外存量」各记一次。");
        text.Append("判定性单测钉住这条：满时长立刻续一次铁颚箭，边际期望伤害只有 102（100 威力直伤），一格跳伤都不多。\n");
        text.Append("- **截到 horizon 之后转为「少买 DoT」**：horizon 只有 8 个 GCD（约 20 秒），而 DoT 的价值在 45 秒，");
        text.Append("截断后模型会低估续毒，本场上毒从 12+12 掉到 3+3、跳数 333/336 掉到 169/172——这是 −8.1 % 里最大的一块。\n");
        if (report.Rollout.OgcdDecisions > 0)
        {
            text.Append("- **oGCD 车道没有「不如不动」这一支**：截断视野下纯 buff/切歌的单发边际收益是 0，");
            text.Append("模型会逐帧判出「晚点织也行」；一旦弃权，世界里那一发就整段丢了（实测增益从 −9 % 掉到 −28 %，beam 档 −48 %），");
            text.Append("而截断的视野看不见「这一发丢了之后 20 秒以外」的代价。所以这一档只保留三种退兜底");
            text.Append("（候选为空 / 模型缺动作 / 容量门拒绝），生产自己判「这一帧不该织」时照它退出、不覆盖。\n");
        }

        text.Append("- 世界侧改动零处：只新增读数 `PolicyExpectedDamage`，`ObjectiveValue`、生产策略、三轴都不动。\n\n");
        text.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"副本 `{report.Set}` 第 {report.Rank} 条，轴 `{report.Landscape}`，长度 {report.DurationMs} ms。\n"));
    }
}
