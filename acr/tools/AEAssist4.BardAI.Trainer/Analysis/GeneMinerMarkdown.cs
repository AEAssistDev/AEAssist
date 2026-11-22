using System.Globalization;
using System.Text;

using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把一次 `analyze gene-miner` 的读数渲染成 markdown：三节固定顺序（模式表 / 候选与配对 / 缺机制的模式），
/// 同一份读数逐字节相同（耗时只打控制台，不进文件）。
///
/// <para>
/// 中文文案只出现在这一层：数据层（模式、族、候选、配对读数）全是不带文案的值，
/// 所以"报告换了措辞"不会碰判据，"判据改了"也不会顺手改掉措辞。
/// </para>
/// </summary>
internal static class GeneMinerMarkdown
{
    // 数值格式：regret 与 objective 用同一档小数位，负数带符号——报告里"退化"要一眼看得见。
    private const string RegretFormat = "0.###";
    private const string ObjectiveFormat = "0.##";
    private const string PercentFormat = "+0.000%;-0.000%;0.000%";
    private const string SignedFormat = "+0.###;-0.###;0";

    /// <summary>写到 <paramref name="path"/>，返回实际写入的路径。</summary>
    public static string Write(GeneMinerReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>渲染成 markdown 文本。</summary>
    public static string Render(GeneMinerReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder(64_000);
        AppendHeader(text, report);
        AppendPatterns(text, report);
        AppendCandidates(text, report);
        AppendMechanisms(text, report);
        return text.ToString();
    }

    // 表头：这次跑的 ledger 口径、生效门槛、漏斗、动作族定义、注入面、场景与判定规则。
    private static void AppendHeader(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("# 基因挖掘（analyze gene-miner）\n\n");
        text.Append("账本来自 `analyze priority-model --rollout-lanes=Gcd+Ogcd` 的主回放档（车道 `Gcd+Ogcd`、");
        text.Append("视野 8、贪心续打）：同一套模型在同一状态上给「贪心选择」与「重解最优」各打一次分，");
        text.Append("`regret = 重解最优期望 − 贪心期望`。本命令把账本逐条聚成模式、把模式翻成**今天策略真能吃下的**");
        text.Append("基因候选，再跑配对 episode（有基因 / 无基因，同场景、同运气脚本、同扰动）判接受与否。\n\n");

        var ledgerLine = string.Create(
            invariant,
            $"账本：副本 `{report.Set}` 第 {report.Rank} 条（{report.DurationMs} ms），轴 `{report.Landscape}`；"
            + $"决策点 {report.LedgerCount} 条（GCD {report.LedgerGcd} / oGCD {report.LedgerOgcd}），"
            + $"可评 {report.LedgerScored} / 不可评 {report.LedgerUnscored}，负 regret {report.LedgerNegatives} 条，"
            + $"可评条目总 regret {report.LedgerTotalRegret.ToString(RegretFormat, invariant)}。");
        text.Append(ledgerLine).Append("\n\n");

        var horizonList = string.Join(", ", report.Horizons);
        var gateLine = string.Create(
            invariant,
            $"门槛（本次生效，默认值写死在这里）：`--min-support={report.MinSupport}`（支持度 = 可评条目数）、"
            + $"`--min-mean-regret={report.MinMeanRegret.ToString(RegretFormat, invariant)}`（平均 regret 必须**严格大于**它）、"
            + $"`--top={report.TopPatterns}`、`--max-candidates={report.MaxCandidates}`、"
            + $"`--diagnostic-candidates={report.DiagnosticCandidates}`、"
            + $"`--horizon-check={horizonList}`、`--perturb={(report.PerturbSeed?.ToString(invariant) ?? "off")}`。");
        text.Append(gateLine).Append("\n\n");

        AppendFunnel(text, report);

        text.Append("**动作族**（判据 = 包内动作标签与动作种类，不按动作名单硬编码；判据顺序就是下表顺序）：\n\n");
        text.Append("| 族 | 判据 |\n|---|---|\n");
        foreach (var family in Families)
            text.Append(string.Create(invariant, $"| `{GeneFamilies.Name(family)}` | {RuleOf(family)} |\n"));
        text.Append('\n');

        text.Append("**模式键** = `车道 贪心族>重解族 相位桶 贪心动作>重解动作`。相位桶沿用账本口径：");
        text.Append("`song=WM|MB|AP|none` × 相对团辅窗头的 2.5 秒槽位（`slot=0..8`，窗外 `outside`）。\n\n");

        text.Append("**候选的注入面**（只有两处，都在 `BardPolicyOptions` 上，生产策略一行不改）：\n\n");
        text.Append("- `weave-order` → `Policy` 换成一个包装生产贪心的 `IPolicyProvider`，只在 oGCD 车道、");
        text.Append("且贪心已经选出一个属于被覆盖族/动作的候选时改口；\n");
        text.Append("- `burst-offset` / `apex-hold` / `song-cut-lead` → `Schedule` 给出厂排班的一份副本，");
        text.Append("只改对应那一件的 `GcdOffset` / 两个门槛 / 切点提前量。\n\n");

        var kinds = string.Create(
            invariant,
            $"本账本实际产出的候选按种类：`weave-order` {KindCount(report, GeneCandidateKind.WeaveOrder)}、"
            + $"`burst-offset` {KindCount(report, GeneCandidateKind.BurstOffset)}、"
            + $"`apex-hold` {KindCount(report, GeneCandidateKind.ApexHold)}、"
            + $"`song-cut-lead` {KindCount(report, GeneCandidateKind.SongCutLead)}"
            + $"（`weave-order` 另见第二节诊断档）。`song-cut-lead` 恒为 0 的原因：歌是 oGCD，"
            + $"账本里不会出现 GCD 车道的歌，这一档基因在今天的账本上没有触发条件。\n\n");
        text.Append(kinds);

        var sceneList = string.Join("`, `", report.Scenes);
        var axisNote = report.AxisScene is null
            ? "没有额外场次"
            : string.Create(invariant, $"最后一场 `{report.AxisScene}` 是账本自己跑的那条轴");
        var sceneLine = string.Create(
            invariant,
            $"配对场景（{report.Scenes.Count} 场，权重见逐场表）：`{sceneList}`。"
            + $"其中前五场是 `EpisodeScenarios.Selection()`（木桩 + 关爆发 + 关 DoT + 禁用 + 窗口）；"
            + $"{axisNote}"
            + $"——账本里的先后之争只在它的时间结构里出现，不加这一场，weave-order 类基因会一次都不触发，"
            + $"读数会把「没测到」写成「没用」。\n\n");
        text.Append(sceneLine);
        text.Append("判定 = 加权聚合 ≥ 0 **且** 最差场次不退化；");
        text.Append("objective 与 M0 全部读数（`weaveDenied` / `noteSkipped` 两列 / `dotSnapshot` 倍率直方图 /");
        text.Append("`dotAliveMs` / `ppStacks`）逐位相同的候选记「无效」，不计入接受也不计入否决。\n\n");
    }

    // 漏斗：每条模式一个终态，各终态条数相加必须等于模式总数——这是"122 条为什么只有 8 条结论"的账。
    private static void AppendFunnel(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        var mechanism = report.NotExecutablePatternCount;
        var total = report.PassingPatternCount
                    + report.SupportRejectedPatternCount
                    + report.MeanRejectedPatternCount
                    + report.UnscoredPatternCount
                    + report.NoDifferencePatternCount
                    + mechanism;
        var sumNote = total == report.RawPatternCount
            ? "，等于模式总数"
            : string.Create(invariant, $"，与总数差 {report.RawPatternCount - total} 条（报告有 bug）");
        // 过门模式数与候选数不是一回事：多条同参数模式会合并成一个候选（例如 C01 由 song=AP 与 song=MB 两条合成）。
        var candidateIds = string.Join(", ", report.Candidates.Select(static item => item.Id));
        var gatedNote = report.PassingPatternCount == 0
            ? "过门模式 0；"
            : string.Create(
                invariant,
                $"过门模式 {report.PassingPatternCount}（合并为 {report.Candidates.Count} 个候选 {candidateIds}）；");
        var funnel = string.Create(
            invariant,
            $"**模式漏斗**（每条模式只落一个终态，按判据顺序取第一个不满足的）：聚出 {report.RawPatternCount} 条 → "
            + $"{gatedNote}"
            + $"支持度不足 {report.SupportRejectedPatternCount}（其中可执行、只是账本还没覆盖到 {report.UnderCovered.Count} 条）；"
            + $"平均 regret 没过门 {report.MeanRejectedPatternCount}；"
            + $"无可评条目 {report.UnscoredPatternCount}；"
            + $"贪心与重解同动作（零差异）{report.NoDifferencePatternCount}；"
            + $"过门但无机制 {mechanism}。相加 {total} 条{sumNote}。\n\n");
        text.Append(funnel);
    }

    // 第一节：模式表。
    private static void AppendPatterns(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("## 模式表\n\n");
        text.Append("按总 regret 降序（同值按可评条数、再按键序）；`条数` 含不可评条目，`可评条数` 是支持度。");
        text.Append("`状态` = 该模式的终态（与上面的漏斗同一套口径）。\n\n");
        text.Append("| 模式键 | 条数 | 可评条数 | 平均 regret | 总 regret | 出现时刻范围 | 状态 |\n");
        text.Append("|---|---:|---:|---:|---:|---|---|\n");

        var shown = Math.Min(report.TopPatterns, report.Fates.Count);
        for (var index = 0; index < shown; index++)
        {
            var fate = report.Fates[index];
            var pattern = fate.Pattern;
            text.Append(string.Create(
                invariant,
                $"| `{pattern.Key}` | {pattern.Count} | {pattern.ScoredCount} | "
                + $"{FormatRegret(pattern.MeanRegret)} | {FormatRegret(pattern.TotalRegret)} | "
                + $"{Seconds(pattern.MinAtMs)}..{Seconds(pattern.MaxAtMs)} | {StatusOf(fate.Status)} |\n"));
        }

        if (shown == 0)
            text.Append("| （没有模式：账本为空） | 0 | 0 | n/a | n/a | n/a | n/a |\n");
        text.Append('\n');
        var shownLine = string.Create(
            invariant,
            $"表里列 {shown}/{report.RawPatternCount} 行（`--top` 放宽即可看全量）。\n\n");
        text.Append(shownLine);

        AppendUnderCovered(text, report);
    }

    // 可执行但过不了支持度门：这是"ledger 还没覆盖到"，不是"没有机制"，必须与下一节分开。
    private static void AppendUnderCovered(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        var underCovered = report.UnderCovered;
        if (underCovered.Count == 0)
            return;

        var count = Math.Min(underCovered.Count, report.TopPatterns);
        var head = string.Create(
            invariant,
            $"**覆盖不足（可执行、只是可评条数不到 {report.MinSupport} 条，本次不产生候选）**："
            + $"{underCovered.Count} 条，按总 regret 取前 {count} 条。"
            + $"它们**不是**等机制：再攒够条数就会自动变成候选。\n\n");
        text.Append(head);
        text.Append("| 模式键 | 可评条数 | 缺口 | 平均 regret | 总 regret | 可对应的基因种类 |\n");
        text.Append("|---|---:|---:|---:|---:|---|\n");
        for (var index = 0; index < count; index++)
        {
            var pattern = underCovered[index];
            var draft = GeneCandidateBuilder.Classify(pattern);
            text.Append(string.Create(
                invariant,
                $"| `{pattern.Key}` | {pattern.ScoredCount} | {report.MinSupport - pattern.ScoredCount} | "
                + $"{FormatRegret(pattern.MeanRegret)} | {FormatRegret(pattern.TotalRegret)} | "
                + $"`{KindName(draft?.Kind)}` |\n"));
        }

        text.Append('\n');
    }

    // 第二节：候选与配对验证。
    private static void AppendCandidates(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("## 候选基因与配对验证\n\n");

        var control = report.Control;
        string controlLine;
        if (control.Scenes == 0)
        {
            controlLine = "**包装器等价性对照**：未跑（场景表为空）。\n\n";
        }
        else
        {
            var detail = control.Detail is null ? string.Empty : string.Create(invariant, $"：`{control.Detail}`");
            var same = control.Equivalent ? "**逐位相同**" : "**不同**";
            var consequence = control.Equivalent
                ? "包装器自身不改语义，后面 weave-order 候选的读数可以归因给基因。"
                : "包装器自身就改了语义，后面 weave-order 候选的读数不能归因给基因。";
            controlLine = string.Create(
                invariant,
                $"**包装器等价性对照**（装上 `weave-order` 包装器、参数为空、一次都不该改口）："
                + $"{control.Scenes} 场读数与无基因臂{same}"
                + $"（差异场次 {control.Differences}{detail}，改口 {control.Applied} 次）。{consequence}\n\n");
        }

        text.Append(controlLine);

        if (report.Candidates.Count == 0)
        {
            var empty = string.Create(
                invariant,
                $"验收档没有候选：{(report.GatedPatternCount == 0 ? "没有模式过门" : $"{report.GatedPatternCount} 条过门模式全部只能等机制")}，"
                + $"被 `--max-candidates` 截掉的 {report.DroppedCandidates} 个。"
                + $"下面只有诊断档（支持度门放宽到 1）的证据。\n\n");
            text.Append(empty);
            AppendDiagnostics(text, report);
            return;
        }

        var summary = string.Create(
            invariant,
            $"共 {report.Candidates.Count} 个候选（按总 regret 排序，超出 `--max-candidates` 的 {report.DroppedCandidates} 个未验证）："
            + $"接受 {report.AcceptedCount}、否决 {report.RejectedCount}、无效（objective 与 M0 全部读数逐位相同、判不了）{report.InertCount}。\n\n");
        text.Append(summary);

        foreach (var item in report.Candidates)
            AppendCandidate(text, item, report);

        AppendDiagnostics(text, report);
    }

    private static void AppendCandidate(StringBuilder text, GeneCandidateReport item, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        var candidate = item.Candidate;
        var pair = item.Pair;

        text.Append(string.Create(
            invariant,
            $"### {item.Id} `{candidate.KindName}` `{candidate.Parameter}`（{VerdictOf(pair)}）\n\n"));
        var facts = string.Create(
            invariant,
            $"- 触发：{TriggerOf(candidate)}\n"
            + $"- 参数：{candidate.Parameter}\n"
            + $"- 依据：{candidate.Support} 条可评（{candidate.Evidence.Count} 条模式），"
            + $"总 regret {candidate.TotalRegret.ToString(RegretFormat, invariant)}；{candidate.EvidenceSummary}\n"
            + $"- 相位桶：`{string.Join("`, `", candidate.Phases)}`\n");
        text.Append(facts);
        if (candidate.Order is not null)
        {
            text.Append(string.Create(
                invariant,
                $"- 注入计数：有基因臂 oGCD 车道改口 {pair.Applied} 次\n"));
        }

        text.Append('\n');
        AppendSceneTable(text, pair);
        AppendVerdict(text, item, report);
    }

    // 逐场读数：objective 两臂 + Δ；观测读数（`dotSnapshot` 给倍率直方图，存活毫秒另起一列）。
    private static void AppendSceneTable(StringBuilder text, GenePairResult pair)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("| 场次 | 权重 | objective 无基因 | objective 有基因 | Δ | Δ% | weaveDenied | noteSkipped song | noteSkipped burst | dotSnapshot（倍率:占比） | dotAlive ms | ppStacks 1/2/3 |\n");
        text.Append("|---|---:|---:|---:|---:|---:|---|---|---|---|---:|---|\n");
        foreach (var reading in pair.Scenes)
        {
            text.Append(string.Create(
                invariant,
                $"| `{reading.Scene}` | {reading.Weight.ToString("0.0#", invariant)} | "
                + $"{reading.BaselineObjective.ToString(ObjectiveFormat, invariant)} | "
                + $"{reading.GeneObjective.ToString(ObjectiveFormat, invariant)} | "
                + $"{reading.Delta.ToString(SignedFormat, invariant)} | "
                + $"{reading.DeltaPercent.ToString(PercentFormat, invariant)} | "
                + $"{reading.WeaveDeniedBaseline}→{reading.WeaveDeniedGene} | "
                + $"{reading.NoteSkippedSongBaseline}→{reading.NoteSkippedSongGene} | "
                + $"{reading.NoteSkippedBurstBaseline}→{reading.NoteSkippedBurstGene} | "
                + $"{Histogram(reading.DotBucketsBaseline, reading.DotAliveBaseline)} → "
                + $"{Histogram(reading.DotBucketsGene, reading.DotAliveGene)} | "
                + $"{reading.DotAliveBaseline}→{reading.DotAliveGene} | "
                + $"{reading.PpBaseline1}/{reading.PpBaseline2}/{reading.PpBaseline3}→"
                + $"{reading.PpGene1}/{reading.PpGene2}/{reading.PpGene3} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendVerdict(StringBuilder text, GeneCandidateReport item, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        var pair = item.Pair;
        text.Append(string.Create(
            invariant,
            $"- 聚合：无基因 {pair.BaselineAggregate.ToString(ObjectiveFormat, invariant)} → "
            + $"有基因 {pair.GeneAggregate.ToString(ObjectiveFormat, invariant)}"
            + $"（{pair.AggregateDelta.ToString(SignedFormat, invariant)}，"
            + $"{pair.AggregatePercent.ToString(PercentFormat, invariant)}）\n"));
        text.Append(string.Create(
            invariant,
            $"- 最差场次：`{pair.WorstScene}` {pair.WorstDelta.ToString(SignedFormat, invariant)}\n"));
        text.Append(string.Create(invariant, $"- 三集变化：{Classes(pair.Classes)}\n"));
        if (AxisReading(pair, report.AxisScene) is { } axis)
        {
            text.Append(string.Create(
                invariant,
                $"- 账本轴：`{axis.Scene}` {axis.Delta.ToString(SignedFormat, invariant)}"
                + $"（{axis.DeltaPercent.ToString(PercentFormat, invariant)}）—— 账本自己那条轴，不计入三集\n"));
        }

        text.Append(string.Create(invariant, $"- 判定：**{VerdictOf(pair)}**——{ReasonOf(pair, pair.Scenes.Count)}\n\n"));

        if (!pair.Judged || pair.Accepted)
            return;

        // 被否的候选要给一段能整段搬进 `negative-results.md` 的读法：理由 + 配对读数 + 三集变化。
        text.Append("**可搬进 `acr/docs/ai-acr/negative-results.md`**：\n\n");
        text.Append(string.Create(
            invariant,
            $"- 候选：`{item.Id}` `{item.Candidate.KindName}` `{item.Candidate.Parameter}`。\n"));
        text.Append(string.Create(invariant, $"- 否定理由：{ReasonOf(pair, pair.Scenes.Count)}。\n"));
        var readings = string.Join(
            "，",
            pair.Scenes.Select(reading => string.Create(
                invariant,
                $"`{reading.Scene}` {reading.Delta.ToString(SignedFormat, invariant)}"
                + $"（{reading.DeltaPercent.ToString(PercentFormat, invariant)}）")));
        text.Append(string.Create(invariant, $"- 配对读数：{readings}。\n"));
        text.Append(string.Create(
            invariant,
            $"- 三集变化：{Classes(pair.Classes)}（三集 = 木桩 / 受限三场 / 窗口场，类内按同一份权重聚合）。\n"));
        if (AxisReading(pair, report.AxisScene) is { } axisScene)
        {
            text.Append(string.Create(
                invariant,
                $"- 账本轴：`{axisScene.Scene}` {axisScene.Delta.ToString(SignedFormat, invariant)}"
                + $"（{axisScene.DeltaPercent.ToString(PercentFormat, invariant)}），不计入三集。\n"));
        }

        text.Append('\n');
    }

    // 诊断档：验收档一个 weave-order 候选都没有时，这一档负责证明包装器真的会改口。
    private static void AppendDiagnostics(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("### 诊断档（支持度门放宽到 1，强制 weave-order 候选）\n\n");
        if (report.Diagnostics.Count == 0)
        {
            text.Append("未跑：`--diagnostic-candidates=0` 或账本里没有 weave-order 模式。\n\n");
            return;
        }

        var head = string.Create(
            invariant,
            $"这一档**不是验收档**：门槛写成 1 只是为了把 `weave-order` 模式凑出候选，让包装器在真实 episode 里执行一次。"
            + $"共 {report.Diagnostics.Count} 个，其中改过口的 {report.DiagnosticInjectedCount} 个、"
            + $"被判否决的 {report.DiagnosticRejectedCount} 个。判定规则与验收档相同。\n\n");
        text.Append(head);

        text.Append("| 候选 | 参数 | 改口次数 | 聚合 Δ | 聚合 Δ% | 最差场次 | 判定 |\n");
        text.Append("|---|---|---:|---:|---:|---|---|\n");
        foreach (var item in report.Diagnostics)
        {
            var pair = item.Pair;
            text.Append(string.Create(
                invariant,
                $"| `{item.Id}` | `{item.Candidate.Parameter}` | {pair.Applied} | "
                + $"{pair.AggregateDelta.ToString(SignedFormat, invariant)} | "
                + $"{pair.AggregatePercent.ToString(PercentFormat, invariant)} | "
                + $"`{pair.WorstScene}` {pair.WorstDelta.ToString(SignedFormat, invariant)} | "
                + $"{VerdictOf(pair)} |\n"));
        }

        text.Append('\n');
        foreach (var item in report.Diagnostics)
        {
            var pair = item.Pair;
            var readings = string.Join(
                "，",
                pair.Scenes.Select(reading => string.Create(
                    invariant,
                    $"`{reading.Scene}` {reading.Delta.ToString(SignedFormat, invariant)}")));
            text.Append(string.Create(
                invariant,
                $"- `{item.Id}` 逐场 Δ：{readings}；{M0Of(pair)}。\n"));
        }

        text.Append('\n');
    }

    // 第三节：过了门但还缺机制的模式。
    private static void AppendMechanisms(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("## 等 M4 机制的模式\n\n");
        if (report.Mechanisms.Count == 0)
        {
            text.Append("没有：通过门槛的模式全部落进了四档基因。\n\n");
            return;
        }

        var scored = 0;
        var regret = 0d;
        var dotApplied = 0;
        var dotRefresh = 0;
        foreach (var mechanism in report.Mechanisms)
        {
            var pattern = mechanism.Evidence[0];
            scored += pattern.ScoredCount;
            if (!double.IsNaN(pattern.TotalRegret))
                regret += pattern.TotalRegret;
            if (IsDotRefresh(pattern.GreedyKey) || IsDotRefresh(pattern.BestKey))
                dotRefresh++;
            else
                dotApplied++;
        }

        text.Append("这些模式过了门槛，但要表达它们需要的机制今天不存在（窗尾伶牙俐齿的候选集、诗心持层、");
        text.Append("weave 槽序号、GCD 车道的估值排序），硬塞进四档基因只会把一条错读数伪装成一条结论。\n\n");

        var scoredPercent = report.LedgerScored > 0 ? scored * 100d / report.LedgerScored : double.NaN;
        var regretPercent = report.LedgerTotalRegret > 0 ? regret * 100d / report.LedgerTotalRegret : double.NaN;
        var totals = string.Create(
            invariant,
            $"合计：{report.Mechanisms.Count} 条模式，可评 {scored}/{report.LedgerScored} 条"
            + $"（{scoredPercent.ToString("0.0", invariant)}%），"
            + $"总 regret {regret.ToString(RegretFormat, invariant)}/{report.LedgerTotalRegret.ToString(RegretFormat, invariant)}"
            + $"（{regretPercent.ToString("0.0", invariant)}%）。\n\n");
        text.Append(totals);

        var semantics = string.Create(
            invariant,
            $"DoT 语义：这 {report.Mechanisms.Count} 条里 {dotApplied} 条是**施加/提前重挂**（`Dot` 标签，例如 `stormbite`）、"
            + $"{dotRefresh} 条是**续期**（`DotRefresh` 标签，`iron-jaws`）。两者不是同一件事：施加是「现在种一条新的 DoT」，"
            + $"续期是「把已有 DoT 的剩余时间接上去」；四档基因都不表达 GCD 车道的候选排序，所以两类都只能等机制。\n\n");
        text.Append(semantics);

        text.Append("**视野对照（这批模式是不是 horizon 伪影）**：模型有建模 DoT 快照，但只把 DoT 存量截到视野内的 GCD 数；");
        text.Append("模型自己的报告（`analyze priority-model`）已经把「视野截断」列为那 −8.1% 里最大的一块。");
        text.Append("所以判据是「把视野拉长后这些模式还在不在」，而不是「它们的 regret 有多大」。\n\n");
        if (report.HorizonRows.Count == 0)
        {
            text.Append("本次没跑视野对照（`--horizon-check` 只有主视野）。\n\n");
        }
        else
        {
            AppendHorizonTable(text, report);
            AppendHorizonVerdict(text, report);
        }

        text.Append("| 模式键 | 条数 | 可评条数 | 平均 regret | 总 regret | 为什么等机制 |\n");
        text.Append("|---|---:|---:|---:|---:|---|\n");
        foreach (var mechanism in report.Mechanisms)
        {
            var pattern = mechanism.Evidence[0];
            text.Append(string.Create(
                invariant,
                $"| `{pattern.Key}` | {pattern.Count} | {pattern.ScoredCount} | "
                + $"{FormatRegret(pattern.MeanRegret)} | {FormatRegret(pattern.TotalRegret)} | "
                + $"{MechanismOf(mechanism.Mechanism, pattern)} |\n"));
        }

        text.Append('\n');
    }

    // 视野对照的结论行：这批模式在最长视野里还在不在，以及合计 regret 怎么变。
    // 结论由读数算出来，不写成固定文案——换了视野档或换了 ledger，这行跟着变。
    private static void AppendHorizonVerdict(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        var mainHorizon = report.Horizons[0];
        var longHorizon = report.Horizons[report.Horizons.Count - 1];
        var survived = 0;
        var covered = 0;
        var mainTotal = 0d;
        var longTotal = 0d;
        foreach (var mechanism in report.Mechanisms)
        {
            var key = mechanism.Evidence[0].Key;
            GeneHorizonRow? row = null;
            foreach (var candidate in report.HorizonRows)
            {
                if (!string.Equals(candidate.Key, key, StringComparison.Ordinal))
                    continue;
                row = candidate;
                break;
            }

            if (row is not { } found)
                continue;
            covered++;
            var (_, supportMain, totalMain) = found.At(mainHorizon);
            var (_, supportLong, totalLong) = found.At(longHorizon);
            _ = supportMain;
            if (supportLong > 0)
                survived++;
            if (!double.IsNaN(totalMain))
                mainTotal += totalMain;
            if (!double.IsNaN(totalLong))
                longTotal += totalLong;
        }

        var percent = mainTotal > 0 ? (longTotal - mainTotal) / mainTotal : double.NaN;
        var change = double.IsNaN(percent)
            ? "n/a"
            : string.Create(invariant, $"{percent * 100:+0.0;-0.0;0.0}%");
        var verdict = survived == covered
            ? string.Create(
                invariant,
                $"这 {covered} 条在 h{longHorizon} **仍全部可评**：不是纯视野伪影，"
                + $"修机制之后回头验证它们仍然值得。")
            : string.Create(
                invariant,
                $"这 {covered} 条里只有 {survived} 条在 h{longHorizon} 仍可评："
                + $"其余的在长视野下消失，视作视野伪影处理，不要为它们改机制。");
        text.Append(string.Create(
            invariant,
            $"视野结论：{verdict}同一批模式合计 h{mainHorizon} {FormatRegret(mainTotal)} → "
            + $"h{longHorizon} {FormatRegret(longTotal)}（{change}）。\n\n"));

        // 残余不确定性：上面那句只说「还在」，不说「缺口有多大」。模型的 DoT 存量只截到视野内的 GCD 数，
        // 视野外的跳数没有折进候选分，所以合计 regret 只能当下界读，不能当真实缺口读。
        text.Append(string.Create(
            invariant,
            $"存在性结论成立（h{longHorizon} 下这 {covered} 条仍全部可评），但**幅度**仍受视野截断低估——"
            + $"模型只把视野内的 DoT 跳数计入（`PriorityModel.cs:129-132`、`PriorityRolloutPolicy.cs:384`），"
            + $"视野外的跳数没有折算进候选分，所以 {FormatRegret(mainTotal)} → {FormatRegret(longTotal)} "
            + $"这个 {change} 既不能读成「全部伪影」，也不能读成「真实缺口只有 {FormatRegret(longTotal)}」。\n\n"));
    }

    // 视野对照表：每行一条等机制模式（+ 最后一行族对合计），列按视野档展开。
    private static void AppendHorizonTable(StringBuilder text, GeneMinerReport report)
    {
        var invariant = CultureInfo.InvariantCulture;
        text.Append("| 模式键 |");
        foreach (var horizon in report.Horizons)
            text.Append(string.Create(invariant, $" h{horizon} 可评 | h{horizon} 总 regret |"));
        text.Append('\n');
        text.Append("|---|");
        foreach (var horizon in report.Horizons)
        {
            _ = horizon;
            text.Append("---:|---:|");
        }

        text.Append('\n');
        var summaryKey = GeneMinerExperiment.BuildDotSummaryKey();
        foreach (var row in report.HorizonRows)
        {
            // 合计行是**全部** gcd dot 模式（不止上面这 6 条机制模式），必须标出来，
            // 否则 137→160 会被读成 6 条模式的可评数在涨。
            var label = string.Equals(row.Key, summaryKey, StringComparison.Ordinal)
                ? string.Create(invariant, $"`{row.Key}`（全部 gcd dot 模式，不止上面这 {report.Mechanisms.Count} 条）")
                : string.Create(invariant, $"`{row.Key}`");
            text.Append(string.Create(invariant, $"| {label} |"));
            foreach (var horizon in report.Horizons)
            {
                var point = row.At(horizon);
                text.Append(string.Create(
                    invariant,
                    $" {point.Support} | {FormatRegret(point.TotalRegret)} |"));
            }

            text.Append('\n');
        }

        text.Append('\n');
    }

    // 触发的读法：车道 + 族对 + 相位桶 + 具体动作对（动作对可能因为族级基因而有多条）。
    private static string TriggerOf(GeneCandidate candidate)
    {
        var invariant = CultureInfo.InvariantCulture;
        var lead = candidate.Evidence[0];
        var distinct = candidate.Evidence
            .Select(static pattern => pattern.ActionPair)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var pairs = string.Join(
            "、",
            distinct.Take(4).Select(pair => string.Create(invariant, $"`{pair}`")));
        if (distinct.Count > 4)
            pairs += " 等";
        return string.Create(
            invariant,
            $"`{lead.Lane}` 车道：贪心族 {GeneFamilies.Name(lead.GreedyFamily)} → 重解族 "
            + $"{GeneFamilies.Name(lead.BestFamily)}；动作对 {pairs}");
    }

    private static string VerdictOf(GenePairResult pair) =>
        pair.Inert ? "无效" : pair.Accepted ? "接受候选" : "否决";

    // 判定理由：接受说清两条门都过了，否决逐条点名哪一条没过，无效说明读数逐位相同。
    private static string ReasonOf(GenePairResult pair, int sceneCount)
    {
        var invariant = CultureInfo.InvariantCulture;
        if (pair.Inert)
        {
            return string.Create(
                invariant,
                $"{sceneCount} 场配对的 objective 与 M0 全部读数都与无基因臂逐位相同"
                + $"（改口 {pair.Applied} 次，未产生任何差异）：不能判接受，也不能判否决");
        }

        if (pair.Accepted)
        {
            return string.Create(
                invariant,
                $"聚合 {pair.AggregateDelta.ToString(SignedFormat, invariant)}"
                + $"（{pair.AggregatePercent.ToString(PercentFormat, invariant)}），"
                + $"最差场次 `{pair.WorstScene}` {pair.WorstDelta.ToString(SignedFormat, invariant)}");
        }

        var reasons = new List<string>(2);
        if (pair.AggregateDelta < 0)
        {
            reasons.Add(string.Create(
                invariant,
                $"聚合变化 {pair.AggregateDelta.ToString(SignedFormat, invariant)}"
                + $"（{pair.AggregatePercent.ToString(PercentFormat, invariant)}）为负"));
        }

        if (pair.WorstDelta < 0)
        {
            reasons.Add(string.Create(
                invariant,
                $"最差场次 `{pair.WorstScene}` 退化 {pair.WorstDelta.ToString(SignedFormat, invariant)}"));
        }

        return string.Join("；", reasons);
    }

    // 诊断档的观测一行：这里只留最可能与 weave-order 相关的两项。
    private static string M0Of(GenePairResult pair)
    {
        var invariant = CultureInfo.InvariantCulture;
        var parts = new List<string>(pair.Scenes.Count);
        foreach (var reading in pair.Scenes)
        {
            if (reading.SameAsBaseline)
                continue;
            parts.Add(string.Create(
                invariant,
                $"`{reading.Scene}` weaveDenied {reading.WeaveDeniedBaseline}→{reading.WeaveDeniedGene}"
                + $"、ppStacks {reading.PpBaseline1}/{reading.PpBaseline2}/{reading.PpBaseline3}→"
                + $"{reading.PpGene1}/{reading.PpGene2}/{reading.PpGene3}"));
        }

        return parts.Count == 0 ? "M0 五项与无基因臂逐位相同" : $"M0 有变化的场次：{string.Join("；", parts)}";
    }

    // 等机制的理由：先按分类说，`DotTrade` 再按"施加 vs 续期"分开——两者需要的机制不是同一件东西。
    private static string MechanismOf(GeneMechanismReason? reason, GenePattern pattern) => reason switch
    {
        GeneMechanismReason.DotTrade => IsDotRefresh(pattern.GreedyKey) || IsDotRefresh(pattern.BestKey)
            ? "DoT **续期**（`DotRefresh`）与另一发 GCD 的取舍：四条基因都不表达 GCD 车道的候选排序；要现成的「窗尾续期」候选集才谈得上表达"
            : "DoT **施加/提前重挂**（`Dot`）与另一发 GCD 的取舍：四条基因都不表达 GCD 车道的候选排序",
        GeneMechanismReason.ProcTrade => "proc GCD 与其它 GCD 的取舍（proc 保留）：四条基因都不表达 GCD 车道的候选排序",
        _ => "GCD 车道该打哪一发由估值排序决定：四条基因都不表达这一维"
    };

    // 动作是否带 `DotRefresh` 标签（= 续期，`iron-jaws`），否则按施加/重挂读。
    private static bool IsDotRefresh(string key)
    {
        if (!BardActions.TryParseKey(key, out var action))
            return false;
        return (BardActions.Of(action).Tags & BardActionTag.DotRefresh) != 0;
    }

    private static string StatusOf(GenePatternStatus status) => status switch
    {
        GenePatternStatus.Passing => "候选",
        GenePatternStatus.NotExecutable => "等机制",
        GenePatternStatus.Support => "支持不足",
        GenePatternStatus.Mean => "均悔值≤门",
        GenePatternStatus.Unscored => "无条目可评",
        _ => "零差异"
    };

    private static int KindCount(GeneMinerReport report, GeneCandidateKind kind)
    {
        var count = 0;
        foreach (var candidate in report.Candidates)
        {
            if (candidate.Candidate.Kind == kind)
                count++;
        }

        return count;
    }

    private static string KindName(GeneCandidateKind? kind) => kind switch
    {
        GeneCandidateKind.WeaveOrder => "weave-order",
        GeneCandidateKind.BurstOffset => "burst-offset",
        GeneCandidateKind.ApexHold => "apex-hold",
        GeneCandidateKind.SongCutLead => "song-cut-lead",
        _ => "needs-mechanism"
    };

    // `dotSnapshot` 的读法：倍率两位小数 + 占 DoT 存活时间的百分比，档与档之间空格分隔。
    private static string Histogram(IReadOnlyList<DotSnapshotBucket> buckets, long aliveMs)
    {
        if (aliveMs <= 0 || buckets.Count == 0)
            return "n/a";
        var invariant = CultureInfo.InvariantCulture;
        return string.Join(
            " ",
            buckets.Select(bucket => string.Create(
                invariant,
                $"{bucket.Multiplier.ToString("0.00", invariant)}:"
                + $"{(bucket.Ms * 100d / aliveMs).ToString("0.0", invariant)}%")));
    }

    // 族定义：表头逐行渲染（顺序 = 判据顺序）。
    private static readonly GeneFamily[] Families =
    [
        GeneFamily.Song,
        GeneFamily.Dot,
        GeneFamily.Buff,
        GeneFamily.Proc,
        GeneFamily.Defensive,
        GeneFamily.DamageOgcd,
        GeneFamily.FillerGcd,
        GeneFamily.None,
        GeneFamily.Other
    ];

    private static string RuleOf(GeneFamily family) => family switch
    {
        GeneFamily.Song => "`BardActionTag.Song`：三首歌之间切换",
        GeneFamily.Dot => "`Dot` / `DotRefresh`：上毒与续毒（含伶牙俐齿）",
        GeneFamily.Buff => "`BurstBuff` / `BurstCooldown`：猛者、战斗之声、光明神、纷乱箭",
        GeneFamily.Proc => "`BardActionTag.Proc`：吃 proc 的 GCD（辉煌箭、爆裂箭、共鸣箭、返场余音、影噬箭）",
        GeneFamily.Defensive => "`BardActionTag.Defensive`：减伤与自愈",
        GeneFamily.DamageOgcd => "有威力的 oGCD：侧风、九天、心碎、死亡雨、巅峰箭",
        GeneFamily.FillerGcd => "不带 Dot / Proc 标签的 GCD：爆发射击、绝峰箭、广域箭与其它填充",
        GeneFamily.None => "`idle`：贪心这一帧没有出手，没有可覆盖的对象",
        _ => "键不在包内动作表里（例如 `action:N`）：只能按具体动作对表达"
    };

    private static string Classes(IReadOnlyList<GeneSceneClassDelta> classes)
    {
        var invariant = CultureInfo.InvariantCulture;
        return string.Join(
            "、",
            classes.Select(item => string.Create(
                invariant,
                $"{ClassOf(item.Name)} {item.Delta.ToString(SignedFormat, invariant)}"
                + $"（{item.Percent.ToString(PercentFormat, invariant)}，{item.Scenes} 场）")));
    }

    private static string ClassOf(string name) => name switch
    {
        "training" => "木桩",
        "window" => "窗口",
        _ => "受限"
    };

    // ledger 那条轴的读数：场景名不在三集口径里，但报告要给一行（它常常是唯一会触发基因的场次）。
    private static GeneSceneReading? AxisReading(GenePairResult pair, string? axisScene)
    {
        if (axisScene is null)
            return null;
        foreach (var reading in pair.Scenes)
        {
            if (string.Equals(reading.Scene, axisScene, StringComparison.Ordinal))
                return reading;
        }

        return null;
    }

    private static string FormatRegret(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString(RegretFormat, CultureInfo.InvariantCulture);

    private static string Seconds(long milliseconds) => string.Create(
        CultureInfo.InvariantCulture,
        $"{milliseconds / 1_000d:0.0}s");
}
