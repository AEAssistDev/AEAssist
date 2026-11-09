using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// C4 的参考集套件（`--suite=reference`）：三条实战轴 `lindwurm` / `m1s` / `m2s`，场景名与
/// `config/thresholds-*.json` 的 `fights[].fight` 同名，所以 `eval kpi --thresholds` 能逐副本判相对门槛，
/// 不再只判 `lindwurm`。
///
/// 本类钉四件事：套件的形状（与 `Selection()` 里的 `lindwurm` 同一份）、它不在 `Selection()` 里、
/// 三条副本与 `BardThresholdsCalculator.DefaultFightMap` 同源且都被落盘门槛覆盖、真实分发链
/// （`eval kpi --suite=reference`）能跑到退出码 0。另有一条 `eval --suite=selection` 的聚合分锚，
/// 防止"顺手把参考集加进尺子"。
/// </summary>
public class ReferenceSuiteTests
{
    // 历史：`eval --suite=selection --allow-research` 的 `aggregate objective=`（120 秒折算）曾被当作
    // "不许动的基线"。2026-11-10 起它不再参与判定（用户口径：KPI 一律对国服 FFLogs 同副本的统计，
    // 不自建基线）。下面的读数只留作历史记录；现在的判据是 `config/fflogs-top20.json` 的每 120 秒威力。
    //
    // 当前基线 29 173.39，量的是两层架构接管生产决策后的口径：候选域 `GreedyCandidates.Collect`
    // （含诗心 / 碎心箭 / 爆发锚三道资源门）、精确即时收益贪心、十位 Directive（L2 线性位策略）、
    // `BardTwoLayerResolver` 直接提交。此前不同估值口径的读数不能与它并排比较。
    // 2026-11-07 接入三道资源门：29 066.32 → 29 173.39（+0.37 %），同日 HEAD 上复测前值无误，
    // 增量只来自候选域改动（见 docs/ai-acr/negative-results.md §95）。
    //
    // 同一轮切换的旁证：`--ai-run` 六阶段全绿、free 场威力 21 890 → 23 180；影子对照
    // （`eval two-layer-shadow`，四场景同 seed）GCD 数逐个场景一致、DoT 威力差 ≤2.9 %。
    // 门禁常量没动，`gate-regression` 也没减。
    //
    // 基线只覆盖 `--suite=selection` 的五场，不与 KPI 门槛共用判据：KPI 的 `dot-snapshot-net`
    // 按快照增益算续期质量，这里按 `objective` 算总期望伤害，方向本来就不同。
    // 2026-11-08：生产 L1 接上 DoT 续期门 + 伶牙俐齿的"省一个 GCD"估值，五场聚合 29 173.39 → 29 274.61。
    // 2026-11-08 晚：切歌门的"到点即唱"升成 Fire（不再等近零边距的 Song 位），29 274.61 → 29 664.18。
    // 2026-11-08 深夜：歌轴周期改由时间轴的爆发窗间隔推（`BardSongCycle.LayoutFor`）。五场里只有 lindwurm
    // 带时间轴爆发窗（起点 1 000 / 122 200 / 242 400 / 363 300，间隔约 121.2 秒），军神段 34 → 35.2 秒，
    // lindwurm 105 092 → 104 639、聚合 29 664.18 → 29 632.03（−0.11 %，是"跟着副本周期排"的代价，
    // 不是抖动；其余四场没有时间轴，读数逐位不变）。
    // 2026-11-08 真机复测后：DoT 加"任何歌 3 秒地板 + 三 buff 窗内重拍"，绝峰箭接上 ≥80 门槛
    //（但不再"窗外一律憋着"）。lindwurm 104 639 → 104 784（+145，DoT 在轴上少断一次），
    // 其余四场逐位不变，聚合 29 632.03 → 29 642.31。
    // 2026-11-08 爆发药接线（`BardPotionRule`）：五场各多一次 30 秒 10% 增伤覆盖，
    // free 30 835、burst-locked 21 930、dot-locked 22 380、banned 19 070、lindwurm 77 750，
    // 聚合 29 642.31 → 29 923.27（+281）；终局爆发 7 秒急救在这五场里不触发，读数不变。
    // 2026-11-08：删除候选域的资源门（爆发锚 / 诗心 / 碎心 / 绝峰 / DoT 续期）后，L1 选择套件聚合 -0.2%；
    // 两层读数（入包模型对照）持平，故接受新基线。旧值 29923.27。
    // 2026-11-09：**这一格在 5648da34 上已经对不上了**，不是本轮引入的。那一版把安全门改成强制伶牙俐齿
    // （用户决策 Q3）、起手相位去重（Q4），同一棵树上同一份 39×10 模型读到 27 234.68。
    // 本轮歌拆三位（55×12，`BardDirective.BitCount` 10 → 12）重训后的模型读到 29 090.84，
    // 即"强制伶牙俐齿"的代价在换模型后收回 1 856（−6.4 % → −2.6 %），剩下的差额归安全门本身。
    // 两个候选模型（`--hold-ms=15000` 与 `45000`）在这一格上逐位相同，所以这里钉的是"安全门之后的口径"。
    // 2026-11-09 晚：安全层不再"一条快断就整发伶牙俐齿"——两条里只有一条掉进 3 秒时用那条自己的
    // 续期动作（烈毒咬箭 / 狂风蚀箭），两条都在 3 秒内才用伶牙俐齿合并。省下的存量
    //（`dot-clip-per-min` 三场 14.4 / 28.2 / 16.2 → 9.3 / 14.2 / 8.8 s/min，全部从 REGRESSION 转 PASS，
    // 其中 m2s 8.8 vs 参考 8.8 持平、m1s 14.2 vs 10.8 仍是 BELOW-MEAN）换掉的是部分相位对齐：
    // 五场聚合 29 090.84 → 28 903.80（−0.64 %）。对齐窗口试过 8 / 11 / 12 / 20 秒，KPI 都退化，故不保留。
    // 2026-11-09 夜：第 8 位（原共鸣箭）退休——共鸣箭改走 L1 排序，位灭了也照打。150 秒 trace 里
    // 0 → 2 发（起手 15.1 秒 + 138.0 秒），KPI 的 `burst-window-actions` 18/25/25 → 14/23/22、
    // `own-buff-align-share` 0.45/0.40/0.42 → 0.59/0.54/0.58，回归条数 19（不变）而 PASS 38 → 39；
    // 这一格 28 903.80 → 29 574.03（+2.3 %，每发 640 顶掉 220 的填充）。
    // 2026-11-09 深夜：增伤窗前的短蓄（`BardWindowHold`，只压绝峰/爆破/碎心/侧风/死亡箭雨，≤15 秒）。
    // 窗口相位取队友支援窗的固定 120 秒周期（5–25 秒），不是"下一个爆发键的复唱"（那个读数在用掉之前是 unknown）。
    // KPI：`burst-window-actions` 14/23/22 → 9/14/18、`own-buff-align-share` 0.59/0.54/0.58 → 0.71/0.68/0.61，
    // 回归 19 → 18；代价是整场期望伤害 −0.38 %（29 574.03 → 29 462.74）——把载荷从窗外挪进窗内，
    // 窗口里的 GCD 更贵、总 GCD 不变，所以是"重排"不是"多打"。
    // 再接一步：灵魂之声没封顶时，绝峰箭与爆裂箭的等待上限放宽到窗前的 45 秒（`SoulVoiceHorizonMs`）。
    // 这两发的伤害随灵魂之声线性走，攒满 100 点封顶，所以"窗前等半分钟"只花时间不花资源；
    // KPI 回归 18 → 17、`own-buff-align-share` 三条全部转 PASS，`burst-window-actions` 9/14/18 → 7/15/12，
    // 共付 −0.48 %（29 462.74 → 29 322.30）。整周期等待的版本回归 16 但聚合 29 082.91（−1.29 %），
    // 30 秒的版本回归 17、聚合 29 322.30 同这一版，取 45 秒是为了让"窗里灵魂之声还不够 80"的那几发仍能提前打。
    // 2026-11-10 凌晨：安全层允许伶牙俐齿**提前一格**合并两条 DoT（`BardSafetyPolicy.MergeAlignMs`）。
    // 两条 DoT 在起手上就差一个 GCD、此后相位差一直保持，严格按 3 秒判就只能永远单补，
    // 既交不出伶牙俐齿（`burst-window-actions` 每窗欠一发），相位也永远错开。容差 = 一个 GCD 时：
    // KPI 回归 14 → 13（lindwurm `buff-covered-gcds` 28 → 29 转 PASS），`burst-window-actions`
    // 7/15/11 → 6/15/11，`dot-clip-per-min` lindwurm 不变、m2s 7.53 → 8.24（仍 PASS），
    // 这一格 29 322.30 → 29 461.71（+0.48 %：一格 GCD 从轻续期换成重填充）。
    // 2026-11-10 凌晨（第 15 轮）：单条 DoT 不许提前重铺，到期才补（`GreedyCandidates` 的
    // `singleDotRefresh` 判据，读 `BardDotRefreshGate.DotRemaining`）。位亮着时 L1 会为快照在还剩
    // 十几秒时单补一条：这条的整段作废，两条的相位被拉开超过一个 GCD，之后安全层只能单补。
    // `burst-window-actions` 6/15/11 → 5/15/11 且 m2s `buff-covered-gcds` 29 → PASS；
    // 代价是 m1s `dot-snapshot-net` 621.66 → 555.63（跌破 610.7，新红一条），窗内那几次提前续期
    // 确实换到了更高的倍率。回归条数仍是 13，这一格 29 461.71 → 29 503.36（+0.14 %）。
    // 2026-11-10 凌晨（第 17 轮）：返场余音、光明神、纷乱箭也纳入窗前的短蓄
    // （`BardWindowHold.IsBurstLoaded`）。实测光明神会早到窗开前 12 秒（复唱 110 秒 < 周期 120 秒），
    // 3863 一路在窗外被返场余音花掉，KPI 窗里就少一发 640。等窗之后 `burst-window-actions`
    // 5/10/10 → 6/10/9、m2s `buff-covered-gcds` 29 → PASS，`below-mean` 3 → 1，
    // 这一格 29 503.36 → 29 743.75（+0.81 %）。
    // 2026-11-10 凌晨（第 20 轮）：充能已满（复唱停了）的碎心 / 死亡箭雨不再为窗前的短蓄压着，
    // 窗外直接交出去让它重新转起来（`BardWindowHold.IsChargeFull`）。KPI 13 条一位不变，
    // 只有这一格 29 743.75 → 29 749.78（+0.02 %：多发了一发本该压到窗里的碎心）。
    // 2026-11-10 凌晨（第 26 轮）：窗的相位是假设的（每 120 秒 [5 s, 25 s)），而我们自己的三条增伤
    // 常晚一到两个 GCD 才全落地（实测 lindwurm 第二窗开在 125.9 秒、第三窗 245.6 秒）。那一段里交出去的
    // 绝峰 / 爆裂被 KPI 算在窗外：`burst-window-actions` 的 6 个窗里有 6 个缺 apex。窗内再加一道
    // "实测的增伤是否都挂着"（`BardWindowHold.OwnBurstBuffsUp`），只压灵魂之声载荷这一对：
    // 6/10/9 → 5/7/8，apex 只在开场窗缺席（那里本来就不计期望）；代价是 `dot-snapshot-net`
    // 336.75 → 311.43、555.63 → 538.38（两条都已经是红的），这一格 29 749.78 → 29 768.88（+0.06 %）。
    // 2026-11-10 清晨（第 28 轮）：DoT 周期 42.5 秒与窗周期 120 秒不同相，14 个窗里 9 个缺伶牙俐齿
    // （`burst-window-actions` 的唯一主项）。在窗刚开的那一格（`BardSafetyPolicy.PinWindowAgeMs`）
    // 无条件整对重铺一次，把周期钉成"从窗起算的 40 秒"，之后每 120 秒的三次重铺必有一次落在窗开：
    // `dot-snapshot-net` 336.75 → 476.03、538.38 → 556.88，`burst-window-actions` lindwurm 6 → 5，
    // `dot-clip-per-min` 三场仍全 PASS（8.2/7.4、5.7/5.4、4.4/8.6），回归条数仍是 13；
    // 这一格 29 768.88 → 29 766.93（−0.007 %，噪声量级：多发的那几发伶牙俐齿抵掉了自己的 GCD）。
    // 2026-11-10 清晨（第 31 轮）：切歌点常常正好落在"GCD 就绪、正等下一发 GCD"那一段，而宿主的 oGCD
    // 车道在那一段是关着的（起手契约要求如此），于是这一发被推到歌过期之后、整首白丢——m2s 军神
    // `idle-aligned` 2.05（参考 0.92）。`BardSongCutGate.WeaveLeadMs = 2_500` 让切点提前一个 GCD 进
    // 候选域，等于把它挪到上一个 GCD 的织入窗里：KPI 回归 13 → 7（m2s 军神 2.05 → 1.004、m1s 军神
    // 0.81 → 0.698 转 PASS，m1s `burst-window-actions` 8 → 6），这一格 29 766.93 → 29 835.57（+0.23 %）。
    // 2026-11-10 清晨（第 32 轮）：切点提前一格之后，m2s 的歌开始稳定落进窗口开的那两格里，
    // 但多目标场景的 DoT 相位钉死一直卡在 1.5 秒内——窗口其实在开窗后两秒才稳定（团辅三条
    // 不是同一帧落地）。`PinWindowAgeMs = 2_000` 让钉相位跨过一个 GCD：m2s 五窗的伶牙俐齿
    // 从全缺变成全齐（`burst-window-actions` 12 → PASS）、lindwurm 4 → 3、`dot-snapshot-net`
    // 445 → 509，代价是 m2s `dot-clip-per-min[stormbite]` 9.30（参考 7.82）翻红；这一格
    // 29 835.57 → 29 841.34（+0.02 %）。
    // 外部参考只有一份：`config/fflogs-top20.json` 是从 20 份国服 FFLogs parse 重放（simPriced）出来的
    // 每 120 秒威力。判定口径是"不低于 FFLogs top-20 的平均"，不是"不低于我们上一轮"。
    private const double MinimumFflogsRatio = 1.0;

    private static CliOptions ParsedReference() => CliOptions.Parse(["eval", "--suite=reference"]);

    [Fact]
    public void TheSuiteDispatchesToTheThreeFightScenarios()
    {
        // `--suite=reference` 与其它套件走同一份 `ResolveSuite`（`eval` 与 `eval kpi` 共用）。
        var options = ParsedReference();
        Assert.Equal("reference", options.SuiteName);

        var scenarios = EvalCommand.ResolveSuite(options, "reference");
        Assert.Equal(["lindwurm", "m1s", "m2s"], scenarios.Select(scenario => scenario.Name).ToArray());

        // 与 `Selection()` 里的 `lindwurm` 同一形状：跑完整条轴、默认单目标、无控制、无禁用、无运气脚本。
        foreach (var scenario in scenarios)
        {
            Assert.Same(FightSchedules.Resolve(scenario.Name), scenario.Schedule);
            Assert.Equal(FightSchedules.DurationFor(scenario.Schedule!), scenario.DurationMs);
            Assert.False(scenario.BurstBlocked);
            Assert.False(scenario.DotBlocked);
            Assert.Equal(0UL, scenario.BannedActions);
            Assert.Null(scenario.ProcScript);
            Assert.Equal(1.0, scenario.FitnessWeight!.Value);
        }
    }

    [Fact]
    public void TheReferenceFightsAreTheThresholdFightMap()
    {
        // 集 → 副本的映射只有 `BardThresholdsCalculator.DefaultFightMap` 一处；套件的三个名字必须与
        // 它的三个值同源，否则门槛换了副本、套件还指着旧名字（KPI 门会退回 no-reference）。
        var mapFights = BardThresholdsCalculator.DefaultFightMap.Values
            .OrderBy(fight => fight, StringComparer.Ordinal).ToArray();
        var suiteFights = EpisodeScenarios.ReferenceFightNames
            .OrderBy(fight => fight, StringComparer.Ordinal).ToArray();
        Assert.Equal(mapFights, suiteFights);

        // 已落盘的门槛必须覆盖每一个参考集副本（这就是"不再打 no-reference"的直接判据）。
        var path = Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json");
        var thresholds = KpiGateThresholdsFile.LoadFile(path);
        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
            Assert.NotNull(BardKpiGateThresholds.FindFight(thresholds, fight));
    }

    [Fact]
    public void EveryReferenceFightIsJudgedAgainstTheCommittedThresholds()
    {
        // 用合成报告（每行取 R 本身 = 相等通过）钉住门的判定面：三条副本各吃到自己的门槛行，
        // 且硬项（control-violations / dot-uptime）逐副本各判一次。真实读数不在这里，在 eval kpi。
        var thresholds = KpiGateThresholdsFile.LoadFile(
            Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json"));
        var scenarios = new BardKpiGateScenario[EpisodeScenarios.ReferenceFightNames.Count];
        for (var index = 0; index < scenarios.Length; index++)
        {
            var fight = EpisodeScenarios.ReferenceFightNames[index];
            scenarios[index] = new BardKpiGateScenario(fight, HealthyReport(thresholds, fight), DotBlocked: false);
        }

        var report = BardKpiGate.Evaluate(scenarios, thresholds);
        Assert.Equal(0, report.NoReference);
        Assert.Equal(0, report.Missing);
        Assert.Equal(0, report.Regression);
        Assert.Equal(0, report.BelowMean);
        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
        {
            var rows = report.Rows.Where(row => string.Equals(row.Scenario, fight, StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(rows);
            Assert.Contains(rows, row => string.Equals(row.Status, BardKpiGate.PassStatus, StringComparison.Ordinal));
            // 硬项各一行，且与阈值无关：control-violations = 0、dot-uptime = 1.0 都通过。
            var hard = rows.Where(row => string.Equals(row.Judge, BardKpiGate.HardJudge, StringComparison.Ordinal))
                .Select(row => row.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.Equal(["control-violations", "dot-uptime"], hard);
        }
    }

    [Fact]
    public void EvalKpiAcceptsTheReferenceSuite()
    {
        // 真实分发链（三场共约 1470 模拟秒）：退出码 0 = 只读门跑通，没有因未知套件名退出 2。
        // 行级判定在上面那条纯函数用例里；这条只证明命令行收得下 `--suite=reference`。
        Assert.Equal(0, Program.Main(
        [
            "eval", "kpi", "--allow-research", "--suite=reference",
            "--thresholds=config/thresholds-7.5.json",
        ]));
    }

    [Fact]
    public void SelectionKeepsItsScenarioShapes()
    {
        // 尺子的形状不许动：名字、顺序、控制。参考集只加在 `--suite=reference` 这一支。
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var scenarios = EvalCommand.ResolveSuite(options, "selection");
        Assert.Equal(
            ["free", "burst-locked", "dot-locked", "banned", "lindwurm"],
            scenarios.Select(scenario => scenario.Name).ToArray());
        Assert.True(scenarios[1].BurstBlocked);
        Assert.True(scenarios[2].DotBlocked);
        Assert.NotEqual(0UL, scenarios[3].BannedActions);
    }

    [Fact]
    public void LindwurmKeepsUpWithTheFflogsTop20()
    {
        // 这条替换掉原来的"聚合分基线"：唯一判据是国服 FFLogs 同副本 top-20 的每 120 秒威力
        // （`config/fflogs-top20.json`，由 `fflogs-benchmark` 在同一套模拟世界里重放得出）。
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var scenarios = EvalCommand.ResolveSuite(options, "selection");
        var lindwurm = scenarios.Single(scenario => scenario.Name == "lindwurm");

        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, GenomeLoader.LoadProcScript(options));
        var result = EpisodeEvaluation.Evaluate(weights, episode, lindwurm);

        var reference = FflogsTop20.PotencyPer120s("lindwurm");
        var ours = result.TotalPotency * 120_000d / Math.Max(1, result.ActiveMs);
        Assert.True(
            ours >= reference * MinimumFflogsRatio,
            $"lindwurm 每 120 秒威力 {ours:0.0} 低于 FFLogs top-20 的 {reference:0.0}"
            + $"（potency={result.TotalPotency:0}, active={result.ActiveMs}ms）");
    }

    [Fact]
    public void ThresholdsAreFflogsStatisticsNotOurOwnBaseline()
    {
        // 门槛文件必须逐副本、逐指标都来自 FFLogs 统计：每个副本的样本数达到 `minSamples`，
        // 参与判定的每一项都带 `n`、`r` 与 95 % bootstrap 区间，被掩码的项不许带判定
        // （否则就是拿"没有参考"冒充参考）。公式哈希也要与当前计算面一致，否则那份统计
        // 与我们的读数是两套口径，比不出东西。
        var path = Path.Combine(RepositoryRoot.Find(), "config", "thresholds-7.5.json");
        var thresholds = KpiGateThresholdsFile.LoadFile(path);

        Assert.Equal(BardKpiCalculator.FormulaSurfaceHash(), thresholds.FormulaHash);

        foreach (var fight in EpisodeScenarios.ReferenceFightNames)
        {
            var row = BardKpiGateThresholds.FindFight(thresholds, fight);
            Assert.NotNull(row);
            Assert.True(
                row!.Samples >= thresholds.MinSamples,
                $"fight '{fight}' 只有 {row.Samples} 份 parse，低于 minSamples={thresholds.MinSamples}");
            Assert.Equal(BardKpiReferenceSetFor(fight), row.Set);

            foreach (var metric in row.Metrics)
            {
                if (string.Equals(metric.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                    continue;

                Assert.True(metric.N >= thresholds.MinSamples, $"'{fight}/{metric.Id}' 的样本数 {metric.N}");
                Assert.NotNull(metric.R);
                Assert.NotNull(metric.Ci95Low);
                Assert.NotNull(metric.Ci95High);
                Assert.True(metric.Ci95Low!.Value <= metric.R!.Value, $"'{fight}/{metric.Id}' 的 ci95Low 高于均值");
                Assert.True(metric.R.Value <= metric.Ci95High!.Value, $"'{fight}/{metric.Id}' 的 ci95High 低于均值");
            }

            foreach (var action in row.PerAction)
            {
                if (string.Equals(action.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                    continue;
                Assert.True(action.N >= thresholds.MinSamples, $"'{fight}/{action.Metric}[{action.Action}]' 的样本数 {action.N}");
                Assert.NotNull(action.R);
                Assert.NotNull(action.Ci95Low);
                Assert.NotNull(action.Ci95High);
                Assert.True(action.Ci95Low!.Value <= action.R!.Value, $"'{fight}/{action.Metric}[{action.Action}]' 的 ci95Low 高于均值");
                Assert.True(action.R.Value <= action.Ci95High!.Value, $"'{fight}/{action.Metric}[{action.Action}]' 的 ci95High 低于均值");
            }
        }
    }

    // 每个副本对应哪一份 FFLogs 参考集：与 `BardThresholdsCalculator` 的映射一致，
    // 改映射必须同时改这里，否则门槛文件可以悄悄换成另一个副本的统计。
    private static string BardKpiReferenceSetFor(string fight) => fight switch
    {
        "m1s" => "reference-101",
        "m2s" => "reference-102",
        _ => "reference",
    };

    // 合成"健康报告"：把这份门槛里参与判定的行都填成 R（单侧判定的相等点），另补两条硬项。
    // 目的只是让门把三条副本都判一遍，不声称任何真实读数。
    private static BardKpiReport HealthyReport(BardThresholds thresholds, string fight)
    {
        var thresholdsFight = BardKpiGateThresholds.FindFight(thresholds, fight)
            ?? throw new InvalidOperationException($"no thresholds for fight '{fight}'.");
        var metrics = new List<BardKpiMetric>(thresholdsFight.Metrics.Count + 2);
        foreach (var row in thresholdsFight.Metrics)
        {
            if (!string.Equals(row.Judge, BardThresholdsJudge.Metric, StringComparison.Ordinal)
                || !string.Equals(row.Status, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
                || row.R is not { } reference)
            {
                continue;
            }

            metrics.Add(BardKpiMetric.Measured(row.Id, DirectionOf(row.Direction, row.Id), reference, row.Unit));
        }

        metrics.Add(BardKpiMetric.Measured("control-violations", BardKpiDirection.Lower, 0, "count"));
        metrics.Add(BardKpiMetric.Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio"));

        var perAction = new List<BardKpiActionMetric>(thresholdsFight.PerAction.Count);
        foreach (var row in thresholdsFight.PerAction)
        {
            if (!string.Equals(row.Judge, BardThresholdsJudge.PerAction, StringComparison.Ordinal)
                || !string.Equals(row.Status, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
                || row.Action is null
                || row.R is not { } reference)
            {
                continue;
            }

            perAction.Add(new BardKpiActionMetric(row.Metric, row.Action, reference, row.Unit));
        }

        return new BardKpiReport
        {
            Scenario = fight,
            FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
            Metrics = metrics,
            PerAction = perAction,
        };
    }

    private static BardKpiDirection DirectionOf(string direction, string id) => direction switch
    {
        "higher" => BardKpiDirection.Higher,
        "lower" => BardKpiDirection.Lower,
        _ => throw new InvalidDataException($"threshold row '{id}' has direction '{direction}'."),
    };
}
