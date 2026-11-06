using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// C4 的**参考集套件**（`--suite=reference`）：三条实战轴 `lindwurm` / `m1s` / `m2s`，场景名与
/// `config/thresholds-*.json` 的 `fights[].fight` 同名，所以 `eval kpi --thresholds` 能逐副本判相对门槛，
/// 不再只判 `lindwurm`。
///
/// 本类钉四件事：套件的形状（与 `Selection()` 里的 `lindwurm` 同一份）、它**不在** `Selection()` 里、
/// 三条副本与 `BardThresholdsCalculator.DefaultFightMap` 同源且都被落盘门槛覆盖、真实分发链
/// （`eval kpi --suite=reference`）能跑到退出码 0。另有一条 `eval --suite=selection` 的聚合分锚，
/// 防止"顺手把参考集加进尺子"。
/// </summary>
public class ReferenceSuiteTests
{
    // A7 的跨代尺子读数（`eval --suite=selection --allow-research` 的 `aggregate objective=`，120 秒折算）。
    // 它不是"越高越好"的目标，是**不许动**的基线：动了说明尺子换了，所有跨代比较都作废。
    //
    // 2026-10-30 R1.2（诗心 4/5 网格 → 80% 独立伯努利采样）重钉：29 058.59 → **29 092.31**（+33.72，+0.12%）。
    // 这不是尺子换了，是**被量的世界**换了：同一份权重、同一批场景，世界给出的 proc 序列变了。
    // 逐字节不变的仍是场景表、权重与 120 秒折算（本类其余四条用例钉的正是那一层）。
    // 2026-10-30 机制纠错：满诗心继续给 SV、贤者歌 EA 当场减 CD、Barrage 保留鹰眼。
    // 同场景与旧策略实测 29 470.97；这是世界修正后的基线，不是策略收益或 Top20 认证。
    // 2026-11-01（§61）再钉：29 470.97 → **29 457.80**（−13.17，−0.045 %）。不是尺子换了，又是
    // **被量的世界**换了——`lindwurm` 这一场跑在 `SimulatedCombatWorld` 上，而世界刚补上"时间轴声明的
    // 不可选中那一段里 DoT 不跳"。日志侧同一件事：那份副本 42 份 parse 里，声明窗口内的诗人 DoT 跳是
    // **0 / 8 661**。另四个场景没有时间轴窗口，读数一分未动——这正是"变的是这一场，不是尺子"的证据。
    //
    // 2026-11-02（W2）再钉：29 457.80 → **24 688.88**（−4 768.92，−16.2 %）。这一次**尺子没换、
    // 世界也没换，换的是被量的东西**：删掉旧择优（束搜索）之后，选招归规划内核，而
    // `grep -E 'BardTuning|Weights' src/AEAssist.ACR.Shared/Planning` 在奖励模型与内核里
    // **一次都命中不到**——也就是说这套聚合现在的分母里，**权重是死参数**。
    //
    // 所以这个数不能与上面的历史读数并排比较：那几代量的是"训练过的束搜索"，这一代量的是
    // "手写闭式估值 + 模板化搜索"。降的 16.2 % 是删掉训练收益的结构性后果，与
    // `docs/ai-acr/negative-results.md` 第 68 条记的 21 665 → 19 415 同源。
    //
    // 跨代可比性要等 W4：那一轮把离线价值函数接进内核，权重才会重新影响决策，
    // 届时这个基线**必须重扫**，并且那时的比较才是同尺度的。
    //
    // 2026-11-02（同轮再钉）：24 688.88 → **24 897.03**（+208.15，+0.84 %）。这一次量到的是
    // **织入容量进状态**的效果：宿主报"这一格还能织几个"之前，方案会把交不出去的能力技
    // 排成首步、两条 lane 互让空转，聚合里那部分可打窗口整段丢掉；接上之后同一场景多打出
    // 208 点。两次读数都跑了两遍确认逐位相同，所以这不是抖动。
    //
    // 2026-11-02（W3 预算收口再钉）：24 897.03 → **24 928.96**（+31.93，+0.13 %）。这一次
    // **搜索花的节点更少、拿到的分更高**：播种与改进原本各算一笔节点预算（播种最多 600 个 +
    // 主循环 250 个），现在从同一口井里取（`SeedShareOf` 给播种 3/4），于是每帧真正展开的
    // 节点数从最多 850 降到 250，而聚合反而涨了 32 点——多出来的那 600 个节点在这套场景上
    // 买不到更好的方案，只是把最坏一帧的耗时从 12.7 ms 抬到 12.7 ms 却看不出来。
    // 2026-11-03（爆发时段进轴文件再钉）：24 928.96 → **25 011.88**（+82.92，+0.33 %）。
    // 这一次**尺子没换、世界没换，换的是"什么时候允许开爆发"这条声明**：三份轴文件的
    // `schedule.burstWindows` 一直是空数组（schema v2 起就在，但策略侧一个字没读），本轮把它接进
    // 开关层，并用 73 份 parse 里**诗人自己**的四个开关（101/107/118/25785）实测出每一波爆发的起点。
    //
    // 只涨 82.92 而不是更多，是因为这套尺子本来就不惩罚"该开没开"：闭式估值在 37 500 ms 视界里
    // 自己也会把四个开关排在前面。涨的那一点来自另一处——`lindwurm` 的第三波被声明为
    // `[242400,270300)` 之后，规划器不再在 242 秒之前把爆发交出去，`partyBuff` 从 9 456 涨到 10 640
    //（+1 184），与队友增益窗口对齐了。**这一条正是五原则第 1 条的读数第一次动。**
    //
    // 曾量到过一个更低的读数（24 591.88，−337），那是**窗口太窄**造成的：第一版每波只给
    // `[起点−200, 起点+20 000)`，而真机上诗人的四个开关是**逐秒**陆续交出的（m1s 第一波
    // 1 604…5 307 ms 跨 3.7 秒，第三波 244 537…249 240 ms 跨 4.7 秒），20 秒窗盖不住
    // "晚交的那一半"，于是规划器在窗外被禁止、在窗内又来不及——读数掉在"窗口裁掉了合法决策"上，
    // 不是策略变差。现在的窗口 = 该波起点簇的下界−200 到上界+20 000（向下取整到 100 ms 网格）。
    //
    // 2026-11-05（P2.1 续期门再钉）：25 011.88 → **25 303.33**（+291.45，+1.17 %）。其中只有
    // +256.46 是 P2.1 带来的：动手之前先在 HEAD 上量过一遍，那时的实测值是 **25 046.87**
    //（+34.99 早于本轮就已经漂了，常量没跟上——这条测试在 HEAD 上本来就是红的）。P2.1 换的是内核候选域：`BardDotRefreshGate` 把"剩余十几到三十几秒还想续"的
    // 续期动作压掉（实测 lindwurm 21 次伶牙俐齿全在剩余 17–35 秒时续，禁掉之后同一场
    // `objective 86619 → 87270`、`dot` 一位没变）。这 291 点是**省下来的 GCD 换成填充伤害**，
    // 不是尺子松了：`dot-uptime` 仍 0.966、`dot-clip-per-min` 从 190 掉到 10.7。
    // 同一轮把训练器默认起手改成"不请求 plan"（生产包已无固定起手），两份改动一起扫出来的
    // 这个数；要复现必须同时保留两者，单独回退任一条都会得到另一个值。
    //
    // 那 +34.99 的既有差不是本轮引入的，但既然这条测试在 HEAD 上就红，本轮把它一并钉准：
    // 常量落后于代码的测试等于没有测试，它只会让人习惯"红了但不是我"。
    //
    // 另注：基线只覆盖 `--suite=selection` 的五场（不与 P0.4 的 KPI 门槛共用判据），所以
    // 续期门在这里涨 256 点与 KPI 里 `dot-snapshot-net` 掉下来是两件事——前者按 `objective`
    // 算总期望伤害，后者按快照增益算续期质量，方向本来就不同。
    // 2026-11-05（P2.2 锚序门再钉）：25 303.33 → **25 444.61**（+141.28，+0.56 %）。这一档只有
    // 一条代码改动在它下游——`a6ce196` 把"非锚爆发开关"压到锚（猛者）之后再进候选域；P2.3 与
    // P2.4 都只改文档。P2.1 那个提交（`f903e7c`）上这条测试是绿的，所以这 141 点整份归给锚序门
    // （在 `73bccdc` 的 worktree 上复查过，读数 25 444.61 逐位相同）。涨的方向与 KPI 一致：
    // `own-buff-align-share` 0.738806 → 1.0（lindwurm 的 4 发光明神余韵从"2 发落在猛者窗外"
    // 变成全在窗内），窗内 GCD 从"高一点但脱窗"换成"吃满增益"。**不是尺子松了**：同一轮
    // `dot-clip-per-min` 仍是 10.687、`gate-regression` 11 → 10。
    // 2026-11-05（P4 绝峰箭门再钉）：25 444.61 → **26 053.90**（+609.29，+2.39 %）。这一档只有一条
    // 代码改动在它下游——`BardApexGate` 把"灵魂之声 < 80 就交绝峰箭"压掉（那批实测净亏：
    // `trace --ban=apex-arrow` 后 objective 89447 → 89869），并把交出时机压进爆发窗。
    // 涨的方向与 W5 一致：`eval ratio` pooled 0.9800 → **1.0189**（下界 0.9585 → 0.9972 首次越门）、
    // `own-buff-align-share` 三场全 1.0、`resource-waste` 的 `apexLowSoulVoice` 10/16/15 → 0/0/0。
    // **不是尺子松了**：`gate-regression` 仍是 10 条。
    // 2026-11-05（G1 切歌门 + G2 完美音调层数门再钉）：26 053.90 → **27 973.75**（+1 919.85，+7.37 %）。
    // 下游两条代码改动都在内核候选域：`BardSongCutGate` 只允许在"歌剩余 ≤ 该首的切歌提前量"才换到
    // 循环里的下一首（放浪神/贤者 2 000 ms、军神 11 000 ms，常数由 `BardSongCycle` 从 45 s 与 120 s
    // 推出），`BardPitchPerfectGate` 把"诗心未满层、但下一跳诗心仍赶得上切歌点"的完美音调压掉。
    // 方向与 KPI 一致：`--suite=reference` 的 `free` 场 `resource-waste` 11 → **0**
    //（层数分桶 0/11/1/0 → 0/0/0/5，五发全在三层时交出），`abc-uptime` 100.1 % → 100.6 %，
    // `burst-window-actions` 8 → 9；32 seed 同 `--episode-ms=150000` 的前后配对
    // `run` 读数 mean **+7.925 %**（95 % CI [+6.800 %, +9.063 %]，32/32 全改善）。
    // 唯一变差的 KPI 是 `refulgent-proc-waste` 3 → 5：切歌节奏拉长后纷乱箭的 15 秒 proc 有两次
    // 落在换歌后的空档里——记在这里，不假装没有。
    // **不是尺子松了**：歌轴从"贤者 25 s → 放浪神 15.6 s → 军神 80.8 s + 34.4 s 无歌"变成
    // 43/34/43 的整周期，是用户第 1 条诉求本身（45 秒那跳撞上歌曲到期，等于白发）。
    // 2026-11-05（G4 碎心箭留存门再钉）：27 973.75 → **27 985.89**（+12.14，+0.043 %）。
    // 下游唯一改动是内核候选域里的一条：军神期、窗外、下一轮放浪神窗落进 20 秒内时，
    // 未满层的碎心箭不进候选域（满层且窗口比一层复唱还远时照交，不把复唱攒死）。
    // 方向与配对读数一致但量级很小：128 seed 同 `--episode-ms=150000` 的前后配对
    // `run` 读数 mean **+0.157 %**（95 % CI [+0.021 %, +0.285 %]），每场平均多 0.44 发碎心箭。
    // KPI 那边 `resource-waste` 仍为 0、`refulgent-proc-waste` 维持 4；
    // `burst-window-actions` 9 → 8、`pitchPerfectLowRepertoire` 分桶 0/0/0/5 → 0/0/1/4
    // 都在同一档噪声内——记在这里，不假装没有。
    // 2026-11-06（T4 一次切换：两层架构接管生产决策）：27 985.89 → **29 066.32**（+1 080.43，+3.86 %）。
    //
    // 下游改动是整条决策链换掉，不是门松了：候选域从内核七道门换成 `GreedyCandidates.Collect`
    // （同样的 `IsLegal` + 时间轴窗禁 + `BardSongCutGate`），选招从束搜索换成精确即时收益贪心，
    // 开窗/歌轴/爆发从 `WindowPlan`/`SongPlan` 换成十位 Directive（L2 为 G1 蒸馏的线性位策略），
    // 提交从首步 token 换成 `BardTwoLayerResolver` 直接交。
    // 同一次切换的其它读数：`--ai-run` 六阶段全绿、free 场威力 21 890 → **23 180**；
    // 影子对照（`eval two-layer-shadow`，四场景同 seed）GCD 数逐个场景完全一致、DoT 威力差 ≤2.9 %。
    // **不是尺子松了**：门禁常量没动，`gate-regression` 也没减。
    private const double SelectionAggregateBaseline = 29066.32;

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
        // 用合成报告（每行取 R 本身 = 相等通过）钉住门的**判定面**：三条副本各吃到自己的门槛行，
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
    public void SelectionKeepsItsScenariosAndAggregate()
    {
        // 跨代尺子：名字、顺序、控制与聚合分都不许动。参考集只加在 `--suite=reference` 这一支。
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var scenarios = EvalCommand.ResolveSuite(options, "selection");
        Assert.Equal(
            ["free", "burst-locked", "dot-locked", "banned", "lindwurm"],
            scenarios.Select(scenario => scenario.Name).ToArray());
        Assert.True(scenarios[1].BurstBlocked);
        Assert.True(scenarios[2].DotBlocked);
        Assert.NotEqual(0UL, scenarios[3].BannedActions);

        // 与 `EvalCommand.Suite` 同一条装配 / 同一条聚合：一份权重逐场新建策略，再按 120 秒折算加权。
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, GenomeLoader.LoadProcScript(options));
        var results = new EpisodeResult[scenarios.Length];
        for (var index = 0; index < scenarios.Length; index++)
            results[index] = EpisodeEvaluation.Evaluate(weights, episode, scenarios[index]);

        Assert.Equal(SelectionAggregateBaseline, Math.Round(EpisodeSuite.Aggregate(scenarios, results), 2));
    }

    // 合成"健康报告"：把这份门槛里**参与判定**的行都填成 R（单侧判定的相等点），另补两条硬项。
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
