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

    // 只读研究面：各自解析参数，参数面与 `CliOptions` 不重叠，所以在解析之前分发。
    private static readonly Dictionary<string, Func<string[], int>> AnalyzeCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deviation"] = Analysis.DeviationCommand.Run,
        ["apex"] = Analysis.ApexSpikeCommand.Run,
        ["apex-shadow"] = Analysis.ApexShadowCommand.Run,
        ["headroom"] = Analysis.HeadroomCommand.Run,
        ["priority-facts"] = Analysis.PriorityFactsCommand.Run,
        ["priority-model"] = Analysis.PriorityModelCommand.Run,
        ["gene-miner"] = Analysis.GeneMinerCommand.Run,
        ["death-loss"] = Analysis.DeathLossCommand.Run,
        ["inventory"] = Analysis.InventoryCommand.Run,
        ["gaps"] = Analysis.GapsCommand.Run,
        ["opportunity"] = Analysis.OpportunityCommand.Run,
        ["dot-refresh"] = Analysis.DotRefreshCommand.Run,
        ["dot-ledger"] = Analysis.DotLedgerCommand.Run,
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
        if (string.Equals(mode, "ai-run", StringComparison.Ordinal))
            return AiRunCheck.RunCommand(args[1..]);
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

        // `solve response`：给副本轴求应对轴（爆发窗落位）。
        if (string.Equals(mode, "solve", StringComparison.Ordinal))
            return Solver.ResponseSolveCommand.Run(args);

        if (string.Equals(mode, "analyze", StringComparison.Ordinal))
        {
            return args.Length > 1 && AnalyzeCommands.TryGetValue(args[1], out var analyze)
                ? analyze(args)
                : UnknownCommand(args.Length > 1 ? "analyze " + args[1] : "analyze");
        }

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
            // 参数/数据校验失败统一走退出码 2，不把栈打给用户。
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

            生产链路
              baseline [--episode-ms=150000] [--schedule=free|demo|immune] [--opener=none|2g100|3g100|4g100]
                       [--rotation=ai|handwritten] [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage]
              eval     [--repeats=3] [--episode-ms=150000] [--schedule=…] [--opener=…] [--rotation=…]
                       [--suite=train|heldout|selection|reference|death|phase] [--threads=N]
                       [--proc-script=path] [--fail-below=<score>] [--worst-weight=..] [--stdev-weight=..]
                       [--fail-on-floors] [--lead-time] [--lead-time-json=path] [--no-timeline]
              run      --seed=N [--seeds=from:to] [--split=train|validation|sealed|stress] [--trace-jsonl=path]
              trace    [--episode-ms=150000] [--schedule=free|demo|immune|mix1..mix4] [--opener=…] [--ban=…]

            评测与门禁
              ai-run [--config=Debug|Release] [--acr-dir=<path>]
                       诗人 AI 六阶段端到端无头验收（自由/关爆发/关 DoT/禁用技能/定时抑制/倒计时开怪）。
              eval kpi [--json=path] [--tag=name] [--thresholds=<path>] [--fail-on-regression]
                       五原则 KPI 表；默认只读，--fail-on-regression 才判红。
              eval kpi-reference [--sets=reference,reference-101,reference-102] [--out=artifacts/fflogs]
                       [--json=artifacts/reports/kpi/reference-summary.json] [--limit=N] [--require-full]
              eval kpi-thresholds --summary=<path> --version=7.5 --generated-on=YYYY-MM-DD
                       [--sets=…] [--fight-map=…] [--out=…] [--config-out=…] [--against=<path>]
              eval scenario --allow-research [--sets=reference-102,…] [--copies=N] [--landscape=auto|free|<boss-id>]
                       [--window=<ms>]；写 artifacts/reports/scenario/scenario-report.json。
              eval scenario --paired=<baseline.json>,<candidate.json> [--window=<ms>] [--paired-out=<path>]
                       [--baseline=<snapshot 或 scenario-v1 报告>] [--paired-allow-same] [--snapshot-out=<path>]
                       配对判决：逐副本取 Δ_i = R_cand(i) − R_base(i)；两侧指纹相同退 2。
              fidelity --set=reference|reference-101|reference-102 [--fight=lindwurm|m1s|m2s]
                       --generated-on=YYYY-MM-DD [--all] [--report-only] [--thresholds=…] [--out=path]
              death-recovery --allow-research [--out=artifacts/reports/death-recovery]
                       [--bosses=lindwurm,m1s,m2s] [--death-ms=8000] [--matrix=default|extended]

            只读研究面（不改生产策略）
              analyze deviation     单点偏离：强制换候选重放，读前缀威力差。
              analyze apex          apex/blast 三槽穷举，只量上界。
              analyze apex-shadow   可达状态离线表 + 影子/采纳对拍。
              analyze headroom      --category=dot-refresh|burst-gcd：一类的可兑现余量。
              analyze priority-facts  动作效果账 + 授予/量谱/依赖图 + 复唱折算（不建世界）。
              analyze priority-model  单副本前瞻模型 + beam 求解 + 每 GCD 重解对拍。
              analyze gene-miner      悔值 ledger → 基因候选 → 逐候选配对验证。
              analyze death-loss      死亡网格 × 无死亡孪生，出 loss 归因（不是 regret）。
              analyze inventory       窗口库存账：到手量 vs 窗间库存下界（--from-log=path 可只读一份日志）。
              analyze gaps            机制缺口队列：窗间消费按充能攒层区折成可省层数并排序。
              analyze opportunity     oGCD charge-pool upper bounds: phase stability, best casts/window, gross potency/cycle.
              search table         用配对重放当裁判，坐标上升学「状态桶 → 动作优先级」表。
              search genome        六项结构基因的两列表 + 维度账目 + 组合规模（只读，不跑评估）。
              search run           [--optimizer=coordinate|discrete|cmaes] [--generations=N] [--max-points=N]
              solve response       给副本轴求应对轴（爆发窗落位），写 bard-response-v1。
              各命令的完整参数面见 acr/tools/AEAssist4.BardAI.Trainer/AGENTS.md 与用法报错。

            数据与导出
              fflogs-benchmark --in=artifacts/fflogs/reference [--axis=lindwurm] [--out=…] [--proc-script=…]
              fflogs-v2-*   国服 FFLogs v2 事件下载 / 导入（不建世界）。
              facts-export --out=artifacts/codegen/facts.json — 导出只读动作表供 Codegen 校验。

            口径
              场景：不给限制参数时 baseline/eval 跑全部四个场景（正常/关爆发/关 DoT/禁用），trace 只跑正常。
              时间轴：free = 木桩全程可打（默认 150 秒）；demo = 十分钟六段「上天/锁行动」；immune = demo 加两段免疫；
              此外 Schedules/*.json 里的 boss 轴按 id 取用。suite=selection/reference/phase/death 是固定族。
              起手：默认 none（生产不声明固定序列）；2g100/3g100/4g100 是离线对照臂。
              --allow-research：研究口径显式放行；profile 的 tableHash 不匹配时也不放行。
              --window：只把伤害统计截到前缀 [0, N ms)，重放长度不变；不给 = 整场。
              退出码：0 通过，1 完成但门禁未达标，2 用法错误/参数非法/数据缺失。
            """);
        return 0;
    }
}
