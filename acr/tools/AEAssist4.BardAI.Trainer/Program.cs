using AEAssist4.CombatRoutine.Training;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器入口：只保留生产两层链路、发布门禁与数据管道所需的子命令。
/// 判负方向的结论见 <c>docs/ai-acr/negative-results.md</c>，对应的命令与实现不在本工程。
/// </summary>
internal static class Program
{
    // `eval` 认识的全部子命令；不在里面的裸参数必须退出 2，不能悄悄退化成 plain eval。
    private static readonly HashSet<string> KnownEvalSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "kpi", "kpi-reference", "kpi-thresholds", "scenario",
    };

    // `internal` 而不是 `private`：测试要按真实分发链断言退出码。
    internal static int Main(string[] args)
    {
        // 职业数据由包提供：所有子命令（含 facts-export）都从注册表读动作表与量谱模型。
        JobPacks.RegisterAll();
        var mode = args.Length > 0 ? args[0] : "help";

        // 构建期导出只读动作表，不建世界、不读 profile，先于 CLI/训练器初始化接走。
        if (string.Equals(mode, "facts-export", StringComparison.Ordinal))
            return FactsExportCommand.Run(args[1..]);
        if (string.Equals(mode, "fidelity", StringComparison.Ordinal))
        {
            TrainingWorld.Configure(allowResearch: true);
            return FidelityCommand.Run(args[1..]);
        }
        if (args.Length == 0 || mode is "help" or "--help" or "-h")
            return Help();

        // `eval scenario` 的参数面与 CliOptions 不同，在解析之前分发。
        if (mode == "eval" && args.Length > 1 && args[1].Equals("scenario", StringComparison.OrdinalIgnoreCase))
            return Scenario.ScenarioEvalCommand.Run(args);

        // `search table`：用配对重放当裁判学「状态桶 → 动作优先级」表（只写表与报告，不进生产策略）。
        if (string.Equals(mode, "search", StringComparison.Ordinal)
            && args.Length > 1
            && args[1].Equals("table", StringComparison.OrdinalIgnoreCase))
        {
            return Analysis.PriorityTableCommand.Run(args);
        }

        // `search run`：自己和自己比的自主探索，参数面同样不在 CliOptions 里。
        if (string.Equals(mode, "search", StringComparison.Ordinal))
            return Search.SearchCommand.Run(args);

        // `solve response`：给副本轴求应对轴（爆发窗落位），参数面同样不在 CliOptions 里。
        if (string.Equals(mode, "solve", StringComparison.Ordinal))
            return Solver.ResponseSolveCommand.Run(args);

        // `analyze deviation` 的参数面（--set / --max-points / --prefix-ms …）也不在 CliOptions 里。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("deviation", StringComparison.OrdinalIgnoreCase))
            return Analysis.DeviationCommand.Run(args);

        // `analyze apex` 同族：三槽穷举，参数面也与 CliOptions 不重叠（研究工具，只量上界）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("apex", StringComparison.OrdinalIgnoreCase))
            return Analysis.ApexSpikeCommand.Run(args);

        // `analyze apex-shadow`：可达状态离线表 + 影子/采纳对拍（只读，默认不接进生产策略）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("apex-shadow", StringComparison.OrdinalIgnoreCase))
            return Analysis.ApexShadowCommand.Run(args);

        // `analyze headroom`：同一套表/影子/采纳，换个类别问「还有没有余量」（只读）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("headroom", StringComparison.OrdinalIgnoreCase))
            return Analysis.HeadroomCommand.Run(args);

        // `analyze priority-facts`：纯事实优先级表（只读，不建世界、不过 profile 门）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("priority-facts", StringComparison.OrdinalIgnoreCase))
            return Analysis.PriorityFactsCommand.Run(args);

        // `analyze priority-model`：单副本前瞻模型 + beam 求解 + 回放验证（只读，跑两次真实回放）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("priority-model", StringComparison.OrdinalIgnoreCase))
            return Analysis.PriorityModelCommand.Run(args);

        // `analyze gene-miner`：从悔值 ledger 挖模式 → 基因候选 → 逐候选配对验证（只读研究路径）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("gene-miner", StringComparison.OrdinalIgnoreCase))
            return Analysis.GeneMinerCommand.Run(args);

        // `analyze death-loss`：死亡网格 × 孪生的损失归因（按相位/保持/首曲分组；只读）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("death-loss", StringComparison.OrdinalIgnoreCase))
            return Analysis.DeathLossCommand.Run(args);

        // `analyze inventory`：窗口库存账（每窗起点各资源到手量 vs 窗间库存下界；只读研究路径，不改判据）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("inventory", StringComparison.OrdinalIgnoreCase))
            return Analysis.InventoryCommand.Run(args);

        // `analyze gaps`：缺口队列（把账本的窗间消费按充能攒层区折成"本来省得下的层数"再排序；只读）。
        if (mode == "analyze" && args.Length > 1 && args[1].Equals("gaps", StringComparison.OrdinalIgnoreCase))
            return Analysis.GapsCommand.Run(args);

        // FFLogs v2 下载/导入不建世界，参数面与 CliOptions 完全不同。
        if (FflogsV2Command.Handles(mode))
            return FflogsV2Command.Run(mode, args);

        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            // 参数/数据校验失败与墓碑开关统一走退出码 2，不把栈打给用户。
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var evalSub = mode == "eval" && args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)
            ? args[1]
            : null;
        if (evalSub is not null && !KnownEvalSubcommands.Contains(evalSub))
            return UnknownCommand("eval " + evalSub);

        var isKpiCommand = evalSub is not null && evalSub.Equals("kpi", StringComparison.OrdinalIgnoreCase);
        if (!isKpiCommand && (options.ThresholdsPath is not null || options.FailOnRegression))
        {
            Console.Error.WriteLine(
                $"--thresholds and --fail-on-regression are only supported by 'eval kpi' (got '{mode}').");
            return 2;
        }
        if (options.VerifyDecisions || options.RegretLimit > 0)
        {
            Console.Error.WriteLine(
                $"--verify and --regret have no counterpart in the scenario chain (got '{mode}').");
            return 2;
        }

        // 参考侧 KPI 与相对门槛只读汇总 JSON，不建世界，在 profile 门之前分发。
        if (evalSub is not null && evalSub.Equals("kpi-reference", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return ReferenceKpiCommand.Run(options);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
            {
                Console.Error.WriteLine(exception.Message);
                return 2;
            }
        }
        if (evalSub is not null && evalSub.Equals("kpi-thresholds", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return ThresholdsCommand.Run(options);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
            {
                Console.Error.WriteLine(exception.Message);
                return 2;
            }
        }

        // 机制 profile 是训练口径的一部分：研究 profile 只有显式 --allow-research 才放行。
        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            if (options.ProcScriptPath is not null && mode is not ("eval" or "fflogs-benchmark"))
                throw new ArgumentException("--proc-script is only supported by eval and fflogs-benchmark.");
            if (options.FailBelow is not null && mode is not "eval")
                throw new ArgumentException("--fail-below is only supported by eval.");
            if (options.TailWeightsGiven && mode is not "eval")
                throw new ArgumentException("--worst-weight / --stdev-weight are only supported by eval.");
            if (options.FailOnFloors && mode is not "eval")
                throw new ArgumentException("--fail-on-floors is only supported by eval.");
            if (options.LeadTime && mode is not "eval")
                throw new ArgumentException("--lead-time is only supported by eval.");

            if (isKpiCommand)
                return KpiCommand.Run(options);

            return mode switch
            {
                "baseline" => EvalCommand.Baseline(options),
                "eval" => EvalCommand.Eval(options),
                "run" => EpisodeCommands.RunEpisode(options),
                "trace" => EpisodeCommands.Trace(options),
                "fflogs-benchmark" => BenchmarkCommand.FflogsBenchmark(options),
                "death-recovery" => DeathRecoveryMatrix.Run(options),
                _ => UnknownCommand(mode),
            };
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    // 未知子命令必须非零退出，否则脚本会把「什么都没跑」当成成功。
    private static int UnknownCommand(string mode)
    {
        Console.Error.WriteLine($"unknown command '{mode}'; run without arguments for the command list.");
        return 2;
    }

    private static int Help()
    {
        Console.WriteLine("""
            AEAssist4.BardAI.Trainer — 诗人决策链路的训练与验收

              baseline [--episode-ms=150000] [--schedule=free|demo|immune]
                        [--opener=none|3g100|…] [--rotation=ai|handwritten]
                        [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage]
              eval     [--repeats=3] [--episode-ms=150000] [--schedule=free|demo|immune|mix1..mix8|<boss-id>]
                        [--opener=none|3g100|…] [--rotation=ai|handwritten]
                        [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage] [--no-timeline]
                        [--suite=train|heldout|selection|reference|death|phase]
                        [--threads=N] [--proc-script=path] [--fail-below=<score>] [--lead-time] [--lead-time-json=path]
                        [--worst-weight=<coef>] [--stdev-weight=<coef>] [--fail-on-floors]
              eval kpi [--json=path] [--tag=name] [--thresholds=<path>] [--fail-on-regression]
                        五原则 KPI 表；默认只读，--fail-on-regression 才判红。
              eval kpi-reference [--sets=reference,reference-101,reference-102] [--out=artifacts/fflogs]
                        [--json=artifacts/reports/kpi/reference-summary.json] [--limit=N] [--require-full]
              eval kpi-thresholds --summary=<path> --version=7.5 --generated-on=YYYY-MM-DD
                        [--sets=...] [--fight-map=...] [--out=...] [--config-out=...] [--against=<path>]
              eval scenario --allow-research [--sets=reference-102,...] [--copies=N]
                        [--landscape=auto|free|<boss-id>] [--window=<ms>]
                        held-out 中位 R ≥ 1.0；写 artifacts/reports/scenario/scenario-report.json。
              eval scenario --paired=<baseline.json>,<candidate.json> [--window=<ms>] [--paired-out=<path>]
                        [--baseline=<snapshot 或 scenario-v1 报告>] [--paired-allow-same]
                        [--snapshot-out=<path>]（导出当前装配后退出）
                        配对判决：同 parse 上跑两侧，逐副本取 Δ_i = R_cand(i) − R_base(i)；两侧指纹相同退 2。
              analyze deviation --allow-research [--set=reference,reference-101,reference-102]
                        [--landscape=auto|free|<boss-id>] [--max-points=N] [--max-candidates=N]
                        [--max-replays=N] [--prefix-ms=N] [--threads=N] [--out=path] [--md=path]
                        M4 单点偏离：逐点强制换成其它候选并重放，读前 N 秒前缀威力差。
              analyze apex --allow-research [--set=reference,reference-101,reference-102]
                        [--landscape=auto|free|<boss-id>] [--max-points=N] [--max-missed=N]
                        [--horizon=3] [--prefix-ms=N] [--advance-slack-ms=N] [--max-replays=N]
                        [--threads=N] [--no-verify-full] [--out=path] [--md=path]
                        apex/blast 三槽穷举：连续三格 GCD 全排，读前 N 秒前缀威力差（只量上界）。
              analyze apex-shadow --allow-research [--set=reference,reference-101,reference-102]
                        [--landscape=auto|free|<boss-id>] [--max-points=N] [--prefix-ms=N]
                        [--advance-slack-ms=N] [--max-replays=N] [--threads=N] [--no-verify-full]
                        [--table=path] [--out=path] [--md=path]
                        可达状态离线表 + 影子/采纳对拍：表会选什么、全部采纳后前缀威力是多少（只读）。
              analyze headroom --allow-research --category=dot-refresh|burst-gcd
                        [--set=reference,reference-101,reference-102] [--landscape=auto|free|<boss-id>]
                        [--slots=2] [--max-points=N] [--prefix-ms=N] [--advance-slack-ms=N]
                        [--max-replays=N] [--threads=N] [--no-verify-full]
                        [--table=path] [--out=path] [--md=path]
                        一类的可兑现余量：普查 → 可达状态表 → 影子 → 同时采纳整场重跑（只读）。
              analyze priority-facts [--out=artifacts/analysis/priority-facts.md]
                        动作效果账 + 三张声明表：授予/量谱/依赖图、复唱折算率、静态投影（只读）。
              analyze priority-model --allow-research [--set=reference-101] [--rank=1]
                        [--landscape=auto|free|<boss-id>] [--beam=32] [--epoch-ms=0] [--step-ms=0]
                        [--horizon=8] [--rollout-beam=16] [--out=artifacts/analysis/priority-model.md]
                        单副本前瞻模型（期望伤害）+ beam 求解 + 每 GCD 重解回放对拍（只读，不动生产策略）。
              analyze gene-miner --allow-research [--min-support=5] [--min-mean-regret=0] [--top=20]
                        [--max-candidates=8] [--perturb=N] [--set=reference-101] [--rank=1]
                        [--landscape=auto] [--step-ms=0] [--out=artifacts/analysis/gene-miner.md]
                        账本 → 模式 → 四类基因候选 → 逐候选配对 episode：只读研究路径，生产策略零改动。
              analyze death-loss --allow-research [--top=10] [--verdict-margin=1]
                        [--opener=none|2g100|3g100|4g100] [--out=artifacts/reports/death-loss]
                        死亡网格 × 无死亡孪生：按 (相位 × 是否维持 × 首曲) 分组比 lossVsTwin，出改判清单。
                        这是 LOSS ATTRIBUTION，不是 regret（真 rollout 的候选面里没有恢复期那三个动作）；
                        建议只映射到既有 gate 的位置，本阶段不改任何默认值。
                        --opener 默认 none（与 eval --suite=death 同口径，两份孪生读数才逐位对得上）；
                        death-recovery 矩阵用的是 3g100，那是它自己的口径。
              analyze inventory --allow-research [--sets=selection|reference,reference-101,...]
                        [--copies=20] [--step-ms=100] [--out=artifacts/reports/inventory/inventory-report.json]
                        窗口库存账：每个爆发窗起点上各资源的实际到手量 vs 窗间观测到的库存下界，
                        缺口分「产出约束」与「选择造成」两种，并给出窗间被花掉的次数（只读，不改判据）。
                        下界取「逐帧观测到的增量」与「窗头到手 + 窗间花掉」里大的那个（不钳上限：
                        窗间长出来的份数可以超过池上限，判「攒不满」是拿它与 cap 比）。
                        窗从团辅实际施放时刻推（101/118/25785 的 [施放, +状态时长) 并集连通分量），
                        因此战斗轴 <none> 的木桩/真机日志同样成立。
                        --sets=selection 走 episode 探针，其余名字走 fflogs replay 探针；
                        两把尺子不可比，每组头用 probe=episode|replay 与 stepMs= 标出来。
                        --from-log=path：只读这一份日志（不跑场景、不读战斗轴），头改用 probe=log；
                        窗口照旧从 101/118/25785 的施放推，窗内/窗外发数是精确值；c 取 chgBefore，
                        缺失（2026-11-24 之前的日志）时所有需要 c 的列写 unknown，不当失败。
              analyze gaps --allow-research [--sets=selection|reference,reference-101,...]
                        [--copies=20] [--step-ms=100] [--out=artifacts/reports/inventory/gaps-report.json]
                        机制缺口队列：把账本里每个 (场景, 窗, 资源) 的窗间消费按充能攒层区折算成
                        「本来省得下的层数」（bankableCharges），再按窗内倍率折成威力排序（只读，不改判据）。
                        攒层区 = cap × 单层复唱（职业事实）：从零层攒满要这么久，所以只有窗头前这一段里的
                        消费补不回来；再往前会溢出，照打不亏。这一列忽略军神歌诗心对碎心箭复唱组的推进
                        （真实攒层区更短），因此是上界：宁可多报不漏报。
                        actionable = kind==headroom && !inconsistent && bankableCharges > 0；
                        potencyAtStake 只在倍率读得到时给，读不到写 null（不猜）。队列只陈述事实与算式，
                        不给「该改哪一行」的建议；同一输入两次运行逐字节相同（报告里没有时间戳）。
                        --from-log=path：只读这一份日志（不跑场景），probe=log；给 c 的只有 chgBefore，
                        缺失时两列充能写 unknown（不是 0）。
              search table [--dev=reference-101:1,reference:1,reference-102:1] [--dev-copies=1]
                        [--budget=300]
                        [--max-rounds=6] [--hot=12] [--hot-tiers=<n>] [--sets=reference,reference-101,reference-102]
                        [--copies=20] [--landscape=auto|free|<boss-id>] [--constraint-profile=all]
                        [--threads=8] [--window=<ms>] [--step-ms=0]
                        [--table=artifacts/analysis/priority-table.json] [--resume]
                        [--out=artifacts/analysis/priority-table.md] [--run=<label>]
                        [--hard-set=artifacts/self-play/default/hard-set.json]
                        用配对重放的加权威力（`PolicyObjectiveValue`，与生产 objective 同货币）当裁判，
                        坐标上升学「状态桶 → 动作优先级」表，再跑三轴 20 副本与 G1–G4。
                        判据只有一个：`--judge` 已移除（世界结算伤害与期望伤害只作诊断列）。
                        判据 v2：dev 副本逐条 Δ ≥ 0 且合并均值 > +0.10 % 才接受一条交换（`--dev-copies=5` 时
                        每条 dev 集取 rank 1..5，共 15 条副本，每条提议重放 15 条，另加每轮两侧基线各 15 条）；`--table` 同时是 `--resume` 的读入位置。
              search genome [--space=acr/config/search-space.json] [--allow-research]
                        六项结构基因的两列表 + declared/searchable 维度账目 + 离散组合总数 + 联合空间规模（只读，不跑评估）。
                        `--space` 里给的取值**覆盖**基因组声明的域，不是白名单：只声明一个旋钮时，其余旋钮仍按基因组默认域参与枚举。
                        `--space` 里写 pending 维度（无消费者的基因）会被单独点名拒绝，不与「拼错旋钮」共用一句话。
              search run … [--optimizer=coordinate|discrete|cmaes] [--generations=N] [--seed=N]
                        [--max-points=N] [--genome-report=path]
                        cmaes 只搜连续基因、discrete 只穷举离散基因，两者都拿 episode 套餐聚合当适能：
                        每代一行账目（`best` 是冠军分、`candidateBest` 是本代候选中最大分），
                        同一条命令两次运行逐字节相同；coordinate（默认）行为不变。
                        `--max-points=1` 取「每个离散维的第一个取值」，`--max-points` 少于组合总数时按确定性顺序截断并报告截断数。
              run      --seed=N [--seeds=from:to] [--split=train|validation|sealed|stress]
                        [--trace-jsonl=path] [--episode-ms=...] [--opener=...] [--runway=...]
              trace    [--episode-ms=150000] [--schedule=free|demo|immune|mix1..mix4]
                        [--opener=...] [--rotation=ai|handwritten] [--lock-burst] [--lock-dot] [--ban=...]
              fflogs-benchmark --in=artifacts/fflogs/reference [--axis=lindwurm]
                        [--out=artifacts/fflogs/benchmark/lindwurm.json] [--proc-script=derived|off|path|dir]
              fflogs-v2-*  — 国服 FFLogs v2 事件下载 / 导入（不建世界）。
              facts-export --out=artifacts/codegen/facts.json — 导出只读动作表供 Codegen 校验。
              fidelity --set=reference|reference-101|reference-102 [--fight=lindwurm|m1s|m2s]
                        --generated-on=YYYY-MM-DD [--all] [--report-only]
                        [--thresholds=config/fidelity-thresholds.json] [--out=path]
              death-recovery --allow-research [--out=artifacts/reports/death-recovery]
                        [--bosses=lindwurm,m1s,m2s] [--death-ms=8000]
                        [--matrix=default|extended]

            场景：不给限制参数时 baseline/eval 跑全部四个场景（正常/关爆发/关 DoT/禁用）；
            trace 只跑正常场景。给了任一限制参数就只跑那一个组合。
            时间轴：free = 木桩全程可打（默认，150 秒）；demo = 十分钟、六段「上天/锁行动」；
            immune = demo 之上再加两段免疫；此外 Schedules/*.json 里的 boss 轴按 id 取用。
            起手：默认 none（= 生产不声明固定序列）；2g100/3g100/4g100 = 离线对照臂的固定序列。
            rotation：ai（默认）或 handwritten（手写 3G 起手 + 优先级表，对照臂）。
            suite=selection：固定选择集；suite=reference：三副本参考集；suite=phase：相位压力族（GCD 2415/2500 × 团辅窗 ±2 秒 × DoT 相位 ±1 秒，八场，只测量不选优）；
            suite=death：三条固定死亡轴 + T9 网格（死亡时刻 × 死亡时长 × 轴长，含窗口内剩 15 秒复活 /
            窗口前 10 秒复活 / 贤者刚落地就死三个关键采样点），死亡只经 FightSchedule 的 PlayerDead 段注入。
            eval --suite=death 在原有的 aggregate/tail/floors 三行之后**追加**一块 lossVsTwin 读数：
            每格同时跑同轴无死亡孪生，报 mean/worst 与同公式 tail；那是 loss 尺度（孪生 objective − 死亡
            objective），不是 objective 尺度，也不进 --fail-below / --fail-on-floors 的判定。
            三根轴里只有 GCD 与 DoT 带适应度压力，团辅窗平移是诊断轴（不进 raw potency 目标）。
            --worst-weight / --stdev-weight：eval --suite= 尾部读数（tail score=）的两个系数，
            默认 0.5 / 0.5，允许 0；只影响那一行的打印，不改 objective、不改判优。
            >1 表示把读数外推到 worst 之下（score 会低于 worst 本身）。
            --fail-on-floors：让 eval 的硬下限门真的咬人（默认关 = advisory，退出码只看 --fail-below）；
            打开后任一条门 FAIL → 退出码 1。
            --allow-research：研究口径显式放行；profile 的 tableHash 不匹配时也不放行。
            --window：只把两侧的伤害统计截到前缀 [0, N ms) 上（R_window = 策略前缀 / 参考前缀），
            重放长度不变（仍跑完整副本，不截断）；不给 = 整场口径。报告里 WindowMs 为 null 表示整场，
            Ratio 与 WindowRatio 是两个字段；窗口 ≥ 副本时长时两者逐位相等。
            """);
        return 0;
    }
}
