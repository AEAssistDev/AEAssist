using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器入口。子命令：
///   baseline — 手写先验跑一场，确认跑道/调度/记账都通；
///   train    — ES 搜索，产出权重文件；
///   eval     — 载入权重跑若干场，给报告与模拟器对照；
///   run      — 按 seed 跑通用 episode；
///   trace    — 打一版权重的逐发时间线（人工核对循环长什么样）；
///   bundle   — 把权重与候选空间哈希打成可拒绝的交付文件；
///   fflogs-* — 国服 FFLogs 参考循环 / boss 轴的导入；
///   fflogs-v2-* — FFLogs v2（OAuth + GraphQL）下载完整事件流并跑探针（不建世界、不认 `CliOptions`）；
///   death-recovery — P2.5 死亡/复活恢复矩阵：boss × 死亡时刻 × 目标数，逐格对同窗无死亡基线；
///   ogcd-loss — P4 测量：每 boss 一场默认臂，统计 SecondOgcd 的 planned/recovered/replaced/lost。
///
/// 除 `trace` 外默认都跑**四个场景**（正常 / 关爆发 / 关 DoT / 禁用技能）：
/// 训练与评测必须看同一组局面，否则"受限时还能不能打"没有任何读数。
/// </summary>
internal static class Program
{
    // `eval` 认识的全部子命令；不在里面的裸参数必须退出 2（不能悄悄退化成 plain eval）。
    private static readonly HashSet<string> KnownEvalSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "kpi", "decisions", "prices", "utility", "ceiling", "structure", "kpi-reference", "kpi-thresholds",
    };

    // `internal` 而不是 `private`：测试要按真实分发链断言退出码（例如 `eval kpi-thresholds`
    // 缺 `--generated-on` 必须是 2），只放行测试程序集，入口行为不变。
    internal static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "help";
        // B5：构建期导出只读动作表，不建世界、不读 profile，先于 CLI/训练器初始化接走。
        if (string.Equals(mode, "facts-export", StringComparison.Ordinal))
            return FactsExportCommand.Run(args[1..]);
        if (string.Equals(mode, "fidelity", StringComparison.Ordinal))
        {
            TrainingWorld.Configure(allowResearch: true);
            return FidelityCommand.Run(args[1..]);
        }
        if (args.Length == 0 || mode is "help" or "--help" or "-h")
            return Help();

        // FFLogs v2 的两条命令**不建世界**，参数面与 `CliOptions` 完全不同；放进那套解析会让每个
        // 既有子命令都多背几个开关，所以在它之前分发。
        if (FflogsV2Command.Handles(mode))
            return FflogsV2Command.Run(mode, args);

        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        // C5：扰动的唯一入口是训练。守卫放在**所有早分发之前**（kpi-reference / kpi-thresholds /
        // `eval kpi` / `eval ceiling`），否则那些命令会静默忽略它并退出 0——"有没有扰动"必须能从
        // 命令行读出来，评估路径也必须是未扰动的那一条（`docs/contracts/trajectory-v1.md`）。
        if (options.PerturbSeed is not null && !string.Equals(mode, "train", StringComparison.Ordinal))
        {
            Console.Error.WriteLine(
                $"--perturb is only supported by 'train' (got '{mode}'); the evaluation path never perturbs.");
            return 2;
        }

        // C3：队友 buff 相位同一条边界——它是**训练侧**输入，评估路径继续走写死的 5 秒支援窗
        //（`EpisodeOptions.PartyBuffs` 默认 null）。守卫放在所有早分发之前（与 --perturb 同一条理由），
        // 否则 `eval kpi` / `eval ceiling` / `trace` 会静默忽略它并退出 0。
        if (options.PartyBuffsPath is not null && !string.Equals(mode, "train", StringComparison.Ordinal))
        {
            Console.Error.WriteLine(
                $"--party-buffs is only supported by 'train' (got '{mode}'); the evaluation path keeps the "
                + "hard-coded party phase.");
            return 2;
        }

        // A7 的两个开关只属于 `eval kpi`：守卫必须在**所有早分发之前**，否则 `kpi-reference` /
        // `kpi-thresholds` 会静默忽略它们并退出 0（`kpi-thresholds` 还可能顺手写 tracked 的 config/）。
        // D3 的 `--prices` 只服务"真的跑 episode"的命令；其它命令静默忽略会让人以为价格层生效了。
        if (options.PricesPath is not null && mode is not ("eval" or "run" or "trace" or "baseline"))
        {
            Console.Error.WriteLine(
                $"--prices is only supported by eval / run / trace / baseline (got '{mode}').");
            return 2;
        }
        // D4 的 `--utility` 同一条守卫：只有真的跑 episode 的命令收它；消费与生产分开
        // （`eval utility` 生产一份，`--utility=` 消费一份）。
        if (options.UtilityPath is not null && mode is not ("eval" or "run" or "trace" or "baseline"))
        {
            Console.Error.WriteLine(
                $"--utility is only supported by eval / run / trace / baseline (got '{mode}').");
            return 2;
        }
        // `eval <subcommand>` 里只有不带 subcommand 的 plain `eval` 才是"跑 episode"。其余子命令
        // （kpi / decisions / prices / utility / ceiling / kpi-reference / kpi-thresholds）共享
        // `options.Episode`，`--prices` / `--utility` 静默生效会改 KPI / 决策读数（B6–E1 复核 M1）；
        // 未知子命令则必须退出 2，而不是被当成 plain eval 跑掉（M2）。
        var evalSub = mode == "eval" && args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)
            ? args[1]
            : null;
        if (evalSub is not null)
        {
            if (!KnownEvalSubcommands.Contains(evalSub))
                return UnknownCommand("eval " + evalSub);
            if (evalSub is not ("ceiling" or "utility")
                && (options.PricesPath is not null || options.UtilityPath is not null))
            {
                Console.Error.WriteLine(
                    $"--prices / --utility are only consumed by plain eval / run / trace / baseline; "
                    + $"'eval {evalSub}' must not carry a leaf layer (it would change the reading).");
                return 2;
            }
        }

        // D4 第二轮：`--utility-model` 只选**拟合**哪种模型，属于 `eval utility` 的开关；
        // 其它命令静默忽略会让"优势模型"看起来生效了。
        var isUtilityCommand = mode == "eval" && args.Length > 1
            && args[1].Equals("utility", StringComparison.OrdinalIgnoreCase);
        if (options.UtilityModelSpecified && !isUtilityCommand)
        {
            Console.Error.WriteLine(
                "--utility-model is only supported by 'eval utility' (it selects the model that gets fitted).");
            return 2;
        }

        var isKpiCommand = mode == "eval" && args.Length > 1
            && args[1].Equals("kpi", StringComparison.OrdinalIgnoreCase);
        if (!isKpiCommand && (options.ThresholdsPath is not null || options.FailOnRegression))
        {
            Console.Error.WriteLine(
                $"--thresholds and --fail-on-regression are only supported by 'eval kpi' (got '{mode}').");
            return 2;
        }

        // D1 的两个开关只属于 `eval decisions`：静默忽略会让"两跑校验 / 后悔评估"看起来做了。
        var isDecisionsCommand = mode == "eval" && args.Length > 1
            && args[1].Equals("decisions", StringComparison.OrdinalIgnoreCase);
        if (!isDecisionsCommand && (options.VerifyDecisions || options.RegretLimit > 0))
        {
            Console.Error.WriteLine(
                $"--verify and --regret are only supported by 'eval decisions' (got '{mode}').");
            return 2;
        }

        // 参考侧 KPI 只读 v2 事件缓存，不建世界、不碰机制 profile：在 `TrainingWorld.Configure`
        // 之前分发，免得被研究口径门拦住（它的输入里没有任何世界读数）。
        if (mode == "eval" && args.Length > 1 && args[1].Equals("kpi-reference", StringComparison.OrdinalIgnoreCase))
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

        // 相对门槛（A6）同样只读汇总 JSON / 不建世界：与 `eval kpi-reference` 同一条分发点。
        if (mode == "eval" && args.Length > 1 && args[1].Equals("kpi-thresholds", StringComparison.OrdinalIgnoreCase))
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

        // 机制 profile 是**训练口径的一部分**：研究 profile 只有显式 --allow-research 才放行，
        // 哈希与技能表对不上时连研究模式也不放行（见 `docs/contracts/mechanics.md`）。
        // 读不到 profile（源码树不在）也走同一个出口，不把栈打给用户。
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
            // C3：装载训练侧的队友 buff 相位源。守卫已经拒绝所有非 train 的命令，坏文件在这里抛
            // `InvalidDataException`（下面的 catch → 退出码 2），不静默退回写死的 5 秒。
            if (options.PartyBuffsPath is not null)
                options.ApplyPartyBuffPhase();

            // 脚本化运气是**重放/评测专用的输入**：training 的运气组（P3）还没有接，静默忽略这个开关
            // 会让人以为"训练时用了同一份运气"——所以除这两条命令之外当场拒绝。
            if (options.ProcScriptPath is not null && mode is not ("eval" or "fflogs-benchmark"))
                throw new ArgumentException("--proc-script is only supported by eval and fflogs-benchmark.");

            // `--fail-below` 是 `eval` 的自动门：其它子命令的退出码有自己的含义（`death-recovery`
            // 的失败格），收下这个开关只会让人以为门生效了。
            if (options.FailBelow is not null && mode is not "eval")
                throw new ArgumentException("--fail-below is only supported by eval.");
            if (options.LeadTime && mode is not "eval")
                throw new ArgumentException("--lead-time is only supported by eval.");

            // `eval ceiling` 是 eval 域下的独立命令（D0 一步改进下界）：它自己建基线/候选续跑，
            // 不跑 EvalCommand 的分数路径。与 `eval kpi` 同一种"第二个参数就是子命令"的分发。
            if (mode == "eval" && args.Length > 1
                && args[1].Equals("ceiling", StringComparison.OrdinalIgnoreCase))
            {
                // D3：`eval ceiling` 不消费价格层（它测的是 D0 一步改进），静默忽略会让"带价格的天花板"
                // 看起来测过了。D4 的价值层同理：ceiling 测的是无价值叶子。
                if (options.PricesPath is not null)
                    throw new ArgumentException("--prices is not consumed by eval ceiling (D0 measures the plain leaf).");
                if (options.UtilityPath is not null)
                    throw new ArgumentException("--utility is not consumed by eval ceiling (D0 measures the plain leaf).");
                return CeilingCommand.Run(options);
            }

            // `eval utility`（D4）：探索数据集 + 拟合值迭代 + 诱导策略 + 三条判据。
            // 它**生产**一份 `utility.json`（用 `--utility=` 去消费它），所以自己不收 `--utility`。
            if (mode == "eval" && args.Length > 1
                && args[1].Equals("utility", StringComparison.OrdinalIgnoreCase))
            {
                if (options.UtilityPath is not null)
                {
                    throw new ArgumentException(
                        "eval utility fits a value function; it does not consume --utility (use --utility=<path> on eval/run/trace/baseline).");
                }

                if (options.PricesPath is not null)
                {
                    throw new ArgumentException(
                        "eval utility does not consume --prices; the value layer and the price layer are separate opt-ins.");
                }

                return UtilityCommand.Run(options);
            }

            // `eval structure`（D6）：四个结构整数的坐标搜索；写 brd-structure-v1 报告。
            if (mode == "eval" && args.Length > 1
                && args[1].Equals("structure", StringComparison.OrdinalIgnoreCase))
            {
                return StructureCommand.Run(options);
            }

            // `eval prices`（D3）：配对扰动 + NNLS，写 prices.json / fit 报告 / Prices.g.cs。
            if (mode == "eval" && args.Length > 1
                && args[1].Equals("prices", StringComparison.OrdinalIgnoreCase))
            {
                if (options.UtilityPath is not null)
                    throw new ArgumentException("eval prices does not consume --utility (it fits shadow prices).");
                return PriceCommand.Run(options);
            }

            // `eval decisions`（D1）：重放参考集、导出决策点数据集 + 一致率/后悔分桶。
            if (isDecisionsCommand)
                return DecisionsCommand.Run(options);

            // `eval kpi` 是 eval 域下的独立命令：它需要强制 CollectKpi 并改走 KPI 计算器，
            // 不跑 EvalCommand 的分数路径。`kpi` 只认第二个参数，避免把权重文件叫 kpi 时误分发；
            // A7 开关的守卫已经在 `CliOptions.Parse` 之后统一做过（早分发之前）。
            if (isKpiCommand)
                return KpiCommand.Run(options);

            var exitCode = mode switch
            {
                "baseline" => EvalCommand.Baseline(options),
                "train" => TrainCommand.Train(options),
                "eval" => EvalCommand.Eval(options),
                "run" => EpisodeCommands.RunEpisode(options),
                "fflogs-benchmark" => BenchmarkCommand.FflogsBenchmark(options),
                "fit" => NotYetImplemented(
                    "fit value 尚未实现（计划步骤 9，E1 演练确认）：没有 rollout 采样 / V 特征 / 目标 / 拟合 / 留出；"
                    + "不要用 `eval fit` 退化（那会悄悄跑成普通 eval）。"),
                "fit-terminal-value" => throw new NotSupportedException(
                    "已删除 S3b：V 实测 −3.01 %（aggregate 28 723.04），fit-terminal-value 不再存在。"),
                "dot-timing" => throw new NotSupportedException(
                    "已删除 X2：dot-timing 实验（DotTimingExperiment）不再存在；用 eval decisions / fidelity 的读数。"),
                "window-order" => throw new NotSupportedException(
                    "已删除 X2：window-order 实验（WindowOrderExperiment）不再存在；用 eval ceiling / decisions 的读数。"),
                "intent-match" => throw new NotSupportedException(
                    "已删除 X2：intent-match 实验（IntentMatch / BardIntentClass）不再存在；用 eval decisions 的一致率。"),
                "bundle" => EpisodeCommands.ExportBundle(options),
                "trace" => EpisodeCommands.Trace(options),
                "death-recovery" => DeathRecoveryMatrix.Run(options),
                "ogcd-loss" => OgcdLossRunner.Run(options),
                _ => UnknownCommand(mode),
            };

            return exitCode;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            // 参数/数据文件校验失败走退出码 2，不把栈打给用户（与 profile 门同一个出口）。
            // `InvalidDataException` 来自 `--schedule`/`--proc-script` 的严格解析：坏文件是用户输入错，不是崩溃。
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    // 尚未实现的命令：明确 stderr + 退出 2。用未捕获的 NotSupportedException 会让进程以
    // 未处理异常结束（退出码变成 -1），脚本读不出「没跑」和「跑挂了」的区别。
    private static int NotYetImplemented(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    // 未知子命令必须**非零退出**：`fit value` 这种拼错/未实现的命令如果只是打 help 再返回 0，
    // 脚本会把「什么都没跑」当成成功（E1 演练在 steps 9/10 上就是这么被它骗过一次）。
    private static int UnknownCommand(string mode)
    {
        Console.Error.WriteLine($"unknown command '{mode}'; run without arguments for the command list.");
        return 2;
    }

    private static int Help()
    {
        Console.WriteLine("""
            AEAssist4.BardAI.Trainer

              baseline [--episode-ms=150000] [--weights=path] [--schedule=free|demo|immune]
                       [--opener=none|prepull|3g100|…] [--rotation=ai|handwritten]
                       [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage]
              train    [--generations=200] [--population=24] [--sigma=0.05] [--lr=0.05]
                       [--episode-ms=150000] [--threads=N] [--seed=N] [--perturb=<seed>] [--weights=path]
                       [--party-buffs=path] [--party-buffs-quantile=p25|p50|p75]
                       [--free-only] [--opener=none|prepull|3g100|…] [--schedule=free|demo|immune]
                       [--death-family] [--ruler=off|from:to] [--sigma-scale=off|auto|path]
                       [--lookahead=beam] [--beam-depth=N] [--beam-width=N]
                       [--ogcd-per-slot=N] [--gcd-branches=N]
                       [--out=artifacts/bard-ai/genome.json] [--export=path]
                       --perturb=<seed> (C5): training-only world perturbation with a fixed seed. Each
                       (seed, scene) derives four applied offsets from a SplitMix64 stream (no System.Random,
                       ordinal FNV-1a over the scene name): DoT tick phase +-1.5s, GCD recast +-100ms,
                       party support window start +-2s, target lifetime +-min(2s, 5% of its declared
                       lifespan). The submission-delay offset (+-100ms) is generated but NOT applied:
                       BardPolicyOptions has no decision-lead knob and the 100ms pump cadence is production
                       timing, so it is reported as not-applied. eval / eval kpi / run / trace / baseline
                       reject --perturb with exit 2: the evaluation path never perturbs (trajectory-v1).
                       --party-buffs=<path> (C3): training-only party-buff phase. Loads one
                       brd-party-buffs-v1 <fight>.json, takes the chosen fixed quantile (default p50) of
                       the per-parse earliest firstStarts over teammate statuses with n >= minSamples, and
                       writes it to the world's SimulatedPartySpec.SupportStartMs. Scenarios without a
                       matching fight (lindwurm / m1s / m2s plus <fight>-<killScale> variants) fall back
                       to the default 5000ms and are listed in the train log. The policy observation
                       constant (BardObservation.PartyBuffStartMs) is unchanged this round. eval / eval kpi /
                       run / trace / baseline reject --party-buffs with exit 2.
              fidelity --set=reference|reference-101|reference-102 [--fight=lindwurm|m1s|m2s]
                       --generated-on=YYYY-MM-DD [--all] [--report-only]
                       [--thresholds=config/fidelity-thresholds.json] [--out=path]
                       B6 event-level fidelity: replays the reference set's casts through the world and
                       pairs casts / DoT windows / buff intervals against the log, then reads
                       config/fidelity-thresholds.json (brd-fidelity-thresholds-v1) and prints a per-fight
                       PASS/FAIL table. --fight defaults to the set's fight (reference=lindwurm,
                       reference-101=m1s, reference-102=m2s). --all runs all three sets and also writes
                       artifacts/reports/fidelity/summary.json. --generated-on is required and is never
                       read from the clock, so two runs of the same inputs are byte-identical.
                       Controls: identity (canonical accepted attempts fed back as the log; cast and DoT
                       must be >= 99 %) and shift300 (all cast times +300 ms; cast must fall below the
                       fight threshold). Exit: 0 pass / 1 a measured rate is below its fight threshold
                       (skipped by --report-only) / 2 bad arguments or files.

              eval     --weights=path [--repeats=3] [--episode-ms=150000] [--schedule=free|demo|immune|mix1..mix8|<boss-id>]
                       [--opener=none|prepull|3g100|…] [--rotation=ai|handwritten]
                       [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage] [--no-timeline]
                       [--suite=train|heldout|selection|reference|death] [--against=path] [--prices=path]
                       [--proc-script=path] [--fail-below=<score>] [--lead-time] [--lead-time-json=path]
                       [--lookahead=beam]
                       [--beam-depth=N] [--beam-width=N] [--ogcd-per-slot=N] [--gcd-branches=N]
                        --fail-below=<score>：可选门（opt-in），报完分数之后再判（eval 判 average objective，
                        --suite 判 aggregate objective）；分数严格小于它 -> 退出码 1（相等通过），并在退出前
                        打一行原因；不给这个开关时 eval 仍恒返回 0。
                        --lead-time：打印 B4 提交提前量表（gcdReady − decisionReady / finalDecision），
                        并落 artifacts/reports/lead-time/<scope>.json；不给时输出逐字节不变。
                        --lead-time-json=<path>：改报告落点。
              eval kpi [--json=path] [--tag=name] [--thresholds=<path>] [--fail-on-regression]
                       Five-principles KPI table for the AI policy (forces CollectKpi): per-episode
                       metrics, per-action idle rows, burst windows, and explicit untested items
                       (muse-gcds / control-blocked-gcds / threshold fallbacks are never written as 0).
                       --json writes the deterministic brd-kpi-v1 contract JSON; --tag labels a
                       baseline round. Rejects --rotation=handwritten (no KPI observation) and
                       --fail-below.
                       --thresholds=<path>: A7 read-only gate against a brd-thresholds-v1 JSON
                       (default: discover exactly one config/thresholds-*.json). Only scenarios whose
                       name matches fights[].fight are compared; with --suite=selection that is
                       lindwurm only, so use --suite=reference for the three-fight gate
                       (lindwurm / m1s / m2s, the same fights as BardThresholdsCalculator.DefaultFightMap).
                       Synthetic scenarios print no-reference. Rows print PASS/REGRESSION/SKIP/MISSING;
                       judge=none and non-measured rows are skipped, missing rows are reported but never regress.
                       Hard items are always judged per fight: control-violations > 0, dot-uptime < 0.95
                       (not for a scenario with DoT disabled). Exit is 0 in read-only mode.
                       --fail-on-regression: same comparison, but exit 1 when any row regresses.
                       Read-only in CI until B6 (world fidelity); see docs/ai-acr/evaluation.md.
              eval kpi-reference [--sets=reference,reference-101,reference-102] [--out=artifacts/fflogs]
                       [--json=artifacts/reports/kpi/reference-summary.json] [--limit=N] [--require-full]
                       Reference side of the same five-principles KPI: FFLogs v2 events + a frame replay
                       feed the SAME BardKpiCalculator and BardKpiInput shape (no world, no sampler).
                       Each measured parse writes <out>/<set>/kpi-<code>-f<fight>.json; the summary
                       JSON carries per-metric n/mean/range for A6. Params without the facts the logs
                       cannot carry (hostile count, snapshot multipliers, gauges) are masked as untested
                       with a fixed reason, never filled with 0. Skipped parses are listed per rank.
                       Exit: 0 ok / 1 missing with --require-full / 2 a set measured nothing.
               eval kpi-thresholds --summary=<path> --version=7.5 --generated-on=YYYY-MM-DD
                       [--sets=reference,reference-101,reference-102]
                       [--fight-map=reference=lindwurm,reference-101=m1s,reference-102=m2s]
                       [--out=artifacts/reports/kpi/thresholds-7.5.json]
                       [--config-out=config/thresholds-7.5.json] [--against=<old summary|old thresholds>]
                       Turns the reference summary (version 2, per-parse values) into the relative
                       thresholds contract (brd-thresholds-v1): per fight x metric / per-action R,
                       sample count, and a deterministic 95% bootstrap CI over the per-parse values.
                       n >= 10 is required (otherwise insufficient-samples, all readings null);
                       masked / not-applicable / report-only rows carry a status, never a fake 0.
                       Writes the same bytes to --out and --config-out (the latter is committed for
                       A7's CI). --generated-on is required and never read from the clock, so two
                       runs are byte-identical. --against only prints: an old v2 summary gives a
                       two-sample mean-difference CI; a v1 summary or an old thresholds JSON gives
                       point differences labelled no-samples. Exit: 0 ok / 2 bad arguments or input
                       (summary version != 2, formulaHash mismatch, values disagree with mean).
              eval ceiling --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--decisions=N]
                       [--subsample=0.25] [--workers=N] [--out=artifacts/reports/ceiling]
                       [--weights=path]
                       D0 one-step improvement (brd-ceiling-v1). The real D0 is a sequential greedy
                       policy: at each decision frame of the CURRENT trajectory, evaluate every
                       candidate by continuing with the production policy to fight end (Q(s,a) =
                       final ExpectedDamage + PartyBuffDamage), apply the argmax GCD, advance, and
                       re-evaluate at the next frame. D0 gain = the whole greedy episode vs the
                       baseline episode. D0b = the same arm, but every stride-th decision frame
                       (--subsample=0.25 => every 4th) uses a 16-wide beam continuation for that
                       evaluation; D0b - D0 compares the two whole episodes. The report also keeps
                       D0SumOfAdvantages = sum_s(max_a Q(s,a) - baseline) against the same baseline;
                       those per-frame differences are NOT additive, so that arm is labelled an upper
                       bound and is not the gate.
                       Candidates are the policy's own ready GCD surface at s (GcdCandidateSnapshot,
                       capped at 20, deterministic order); oGCDs stay with the production policy in
                       the continuation (the package exposes no per-frame oGCD option list and is not
                       modified). Combined = sum(w*v*(120000/duration))/sum(w) with Selection's weights
                       (free 2.0, lindwurm 1.5) - the EpisodeSuite.Aggregate formula.
                       Gate (reported, not an exit code): sequential combined D0 >= +0.3% AND the
                       sequential episode's dotUptime >= 95% AND ControlViolations = 0. --generated-on
                       is required and never read from the clock; --out is a directory (writes
                       ceiling.json + ceiling.md). Exit: 0 measured / 2 bad arguments or files.
              eval prices --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--price-stride=4]
                       [--price-max-states=48] [--holdout-every=5] [--workers=N]
                       [--out=artifacts/prices] [--weights=path]
                       D3 shadow-price fit (brd-prices-v1): at each sampled decision frame of the
                       production trajectory, perturb ONE feature by +-1 unit (SoulVoice +-1 point,
                       Repertoire +-1 stack, DoT remaining +-3000ms, party-support window +-3000ms,
                       GCD opportunity = production continuation vs skipping this GCD), run both full
                       continuations through the SAME ceiling assembly (BardPolicy + PolicyRotationHost
                       + BardEpisodeRunner; no second world driver) and fit y = Q(+) - Q(-),
                       A = the observed dx with NNLS (beta >= 0). Writes prices.json + fit.json /
                       fit.md + Prices.g.cs; an unfitted coefficient stays null in prices.json,
                       suppresses Prices.g.cs and exits 1. The prices layer is OPT-IN: load it with
                       --prices=<path> (eval / run / trace / baseline only; eval ceiling rejects it).
               eval utility --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--out=artifacts/utility]
                       [--utility-max-states=N] [--utility-stride=N] [--utility-mc-states=N]
                       [--utility-iterations=N] [--utility-lambda=L] [--utility-holdout-every=N]
                       [--utility-ruler=off|from:to] [--utility-model=state|advantage]
                       [--workers=N] [--weights=path]
                       D4 renewal value (brd-utility-v1). --utility-model=state (default) is round 1
                       (fitted value iteration over 44 state features; unchanged bytes / utilityHash).
                       state: V_{k+1}(s) = max_a [r + V_k(s')], gamma = 1, episodic, linear/ridge over
                       44 features. advantage: Q(s,a) = 44 state features + 21 action features (class
                       indicators + interactions such as dot remaining x is-refresh), fitted by ridge on
                       the per-action Monte-Carlo Q rows; the leaf is Damage + max_a Q(s_leaf, a), and
                       argmax_a Q = argmax_a (Q - V) so the ranking is action-conditioned.
                       Sampling walks the production decision frames of the training family (11 scenes
                       incl. free + lindwurm) and records (features(s), a, r, features(s'), done) with the
                       THREE CANDIDATE-ELIGIBILITY GATES OFF (the diagnostic GCD surface from
                       CopyGcdCandidates) plus the Monte-Carlo Q rows. Writes deterministic utility.json +
                       Utility.g.cs plus fit.json / fit.md. The induced policy runs free + lindwurm;
                       gates: (1) combined gain >= 80% of D0's +0.621% (+0.4968%), (2) paired-seed ci95
                       lower > 0, (3) dotUptime >= 95%. Gates are reported, not an exit code. Defaults are
                       a REDUCED ROUND (max-states 240, stride 4, mc-states 12, ruler 0:8): a full round
                       sets max-states 0 / stride 1 / mc-states ~400 / ruler 0:40 and takes hours.
                       --generated-on is required and never read from the clock; utility.json has no wall
                       clock (same inputs -> same bytes).
              eval structure --generated-on=YYYY-MM-DD [--seeds=0:1] [--workers=N]
                       [--out=artifacts/reports/structure] [--weights=path]
                       [--beam-depth=N] [--beam-width=N] [--ogcd-per-slot=N] [--gcd-branches=N]
                       D6 structure-parameter search (brd-structure-v1): the four integers of the beam
                       search (depth, beam width, oGCD budget per slot, GCD branches) are searched by
                       coordinate descent, two rounds, one coordinate at a time. Each candidate is
                       evaluated on the Training family (11 scenes x --seeds paired generation seeds;
                       default 0:1 = one generation, the largest sample that still fits the 20s/config
                       wall-clock budget on a 20-core box; --seeds=0:3 triples it and the heavy configs
                       then fail the wall-clock gate)
                       against the incumbent and gets a paired 95% bootstrap lower bound; the winner of
                       a coordinate is promoted only when the training relative gain exceeds the 0.3%
                       noise line, the paired lower bound is > 0, the per-config wall clock is <= 20s and
                       neither Selection nor HeldOut (mix5..8) degrades by more than 0.5%. Starting values
                       are the current --beam-depth/--beam-width/--ogcd-per-slot/--gcd-branches (default
                       8/8/2/6), so a run with no new flags searches around today's values. When two
                       rounds all land inside the noise line the report freezes the current values and
                       writes "不再搜". Writes structure.json + structure.md under --out; gates are
                       reported, not an exit code. --generated-on is required and never read from the
                       clock; wallClockMs is the only field that is not byte-reproducible.
              eval decisions --sets=reference,reference-101,reference-102 --generated-on=YYYY-MM-DD
                       [--in=artifacts/fflogs] [--out=artifacts/reports/decisions] [--limit=N]
                       [--step-ms=100] [--workers=N] [--weights=path] [--verify] [--regret=N]
                       D1 decision-point dataset (brd-decisions-v1). Each reference set maps to one
                       fight (reference=lindwurm, reference-101=m1s, reference-102=m2s, the same map
                       eval kpi-thresholds uses). Every parse is replayed through the forced-timing
                       B6 replay host (FidelityRotationHost + the production scheduler) and, at every
                       decidable GCD decision frame (GCD ready AND the log's GCD cast accepted by the
                       world), it records t / logT, the state the policy sees, the policy's own ready
                       GCD surface (the same surface eval ceiling uses), the action it would submit and
                       the human's action. Non-decidable GCD cycles are listed per class: the four plan
                       classes (no-target / untargetable / dead / stop) plus gcd-not-ready / unmapped /
                       unsubmitted / rejected, reported separately and never folded into the four.
                       Writes <out>/<fight>.jsonl + <out>/summary.json with a fixed key order; no
                       wall clock is written, so two runs of the same inputs are byte-identical.
                       --verify replays every parse a second time and compares the whole JSONL plus 10
                       sampled decision frames. Gate: decisions == decidable GCD cycles (partition) ==
                       world-accepted GCD submissions; any mismatch exits 1. Read-only: the policy, the
                       world, the threshold files and the evaluation path are not modified.
              run      --seed=N [--seeds=from:to] [--split=train|validation|sealed|stress]
                       [--trace-jsonl=path] [--bootstrap] [--against=path] [--episode-ms=...]
                       [--opener=...] [--runway=...] [--weights=path]
                       [--lookahead=beam] [--beam-depth=N] [--beam-width=N]
                       逐 seed 跑确定性场景（seed 是场景变体 id，不是随机数）；sealed/stress 只读。
              fflogs-benchmark --in=artifacts/fflogs/reference [--axis=lindwurm]
                       [--out=artifacts/fflogs/benchmark/lindwurm.json] [--weights=path]
                       [--proc-script=derived|off|path]
                       Replay the top-20 reference sequences on the axis schedule and report total
                       potency per parse under TWO pricing bases: sim-priced (the replay's world
                       ledger; the AI ratio and every gate use this one) and recordedBase (recorded
                       casts priced at BASE skill-table values: no DoT ticks, no Pitch Perfect /
                       Apex / Shadowbite tiers; reference only, never a gate).
                       Also reports mean/median, submission counters (submitted/delayed/
                       dropped/skipped), GCD and oGCD channel submission separately, plus one policy
                       arm at the median duration, the basis ratio (recordedBase/simPriced) and the
                       AI ratio (policy/simPriced) as two separately labelled numbers.
                       --weights loads an explicit 10-dim genome; any other length (including the
                       removed 388-dim layout) is rejected. Without it the package prior is used.
                       --proc-script: derived (default) derives Hawks Eye / Repertoire per parse from
                       the recorded casts; off uses the world's built-in cadence (pre-P1 behaviour);
                       a path loads an explicit JSON script for the replay arm.
              bundle   [--weights=path] [--out=artifacts/bard-ai/policy.bundle.json]
                       把权重 + 它所属的候选空间哈希打成一个可拒绝的交付文件。
                       不给 --weights 时导出包内嵌的那一份；打印 bundle/catalog 哈希。
              trace    --weights=path [--episode-ms=150000] [--schedule=free|demo|immune|mix1..mix4]
                       [--opener=none|prepull|3g100|…] [--rotation=ai|handwritten]
                       [--lock-burst] [--lock-dot] [--ban=apex-arrow,barrage]
               death-recovery --weights=path --allow-research [--out=artifacts/reports/death-recovery]
                        [--bosses=lindwurm,m1s,m2s] [--death-ms=8000]
                        P2.5 death/recovery matrix: every boss x death time (0/30/60/100/120/130/180/300 s)
                        x targets (1/2). Each cell runs a death episode (death window [t, t+death-ms),
                        death wins over overlapping windows; the covered segments are trimmed or split)
                        plus a no-death baseline at the same boss/targets/duration and over the SAME
                        30 s window after the resurrection edge. Gates: post/baseline >= 0.85,
                        recoveryGcds in [0,6] (-1 = not recovered), reopenedBurst == 0 for
                        BurstJustOpened, DeathCount == 1 and ResurrectionCount == 1. Cells whose boss
                        length cannot hold death+window+30 s are reported as skipped. Writes
                        report.md and report.json under --out; exits 1 on any failed cell. Read-only:
                        no policy, mask or weight change.
               ogcd-loss --weights=path --allow-research [--out=artifacts/reports/ogcd-loss]
                        [--bosses=lindwurm,m1s,m2s] [--targets=1|2]
                        P4 measurement: one default-arm episode per boss (Model + Beam 8/8 +
                        WindowPlan.Auto + SongPlan.Auto + opener 3g100, same assembly as
                        `eval --schedule=<boss>`), counting the `SecondOgcd` planned by
                        `BardSequenceSearch`: planned (GCD cycles whose decision carried a second
                        oGCD), recovered (that action was submitted in the cycle), replaced (another
                        oGCD was submitted first), lost (neither happened). Per-boss rates and
                        per-action buckets (heartbreak-shot / rain-of-death / sidewinder /
                        refulgent-arrow / other). Writes report.md and report.json. Read-only: the
                        diagnostic never feeds back into the decision, score or search buffers.

            场景：不给限制参数时 baseline/eval 跑全部四个场景（正常/关爆发/关 DoT/禁用）；
            trace 只跑正常场景。给了任一限制参数就只跑那一个组合。
            时间轴：free = 木桩全程可打（默认，150 秒）；demo = 十分钟、六段"上天/锁行动"（策略看得见）；
            immune = demo 之上再加两段免疫（能打、伤害不结算，策略看不见）；此外 `Schedules/*.json`
            里的 boss 轴（实战标定，一个 boss 一份）按 id 取用——例如 lindwurm = 国服 FFLogs encounter 104
            前 20 诗人标定的实战时间轴（209.9~221.5s 一段 Untargetable，总长 390 秒）。
            给了非 free 的时间轴而没给 --episode-ms 时，时长按"最后一个窗口 + 1 分钟"自动取。
            起手：默认 3g100（生产同款固定序列）；`prepull` = 只钉住倒计时 1.5 秒的狂风蚀箭、
            其余交给策略；`none` = 连那一发也不钉。
            rotation：ai（默认）或 handwritten（手写 3G 起手 + 优先级表，对照臂，不需要 --weights）。
            suite=selection：训练器跨代选优用的**固定选择集**（free/burst-locked/dot-locked/banned/lindwurm，
            见 docs/contracts/objective-v2.md §3）；轮换禁用与 mix* 只服务候选 fitness。
            suite=reference：C4 的**三副本参考集**（lindwurm/m1s/m2s 各一场，场景名与
            config/thresholds-*.json 的 fights[].fight 同名）；只给 `eval kpi --thresholds` 判相对门槛，
            不进 Selection()、不参与选优，读数与 suite=selection 里同名的那一场逐位一致。
            suite=death：三条显式死亡时点（death-burst/death-song/death-empty），看 resurrected=/recovery=。
            --death-family：train 的候选 fitness 改用 TrainingWithDeaths()（shipped 训练族 + 三条死亡轴，14 场）；
            选优仍然是上面的固定选择集，shipped 训练族 Training 一个字不改。
            --ruler：每代选优前，在**这批 seed** 上把"这一代最好的候选"与"现任"各跑一遍（默认 0:40，
            40 个 training seed），只有配对差值的 95% 下界 > 0 才换现任，并打印 n / n_eff。
            off = 退回 2026-10-25 之前的行为（选择集分数严格变大就换——那道门只有 1 个样本，
            读数抖动 0.14% 时也照样换，见 tools/AEAssist4.BardAI.Trainer/AGENTS.md 的 P0.2）。
            --sigma-scale: per-dimension step size for train (P2). off (default) = isotropic noise,
            byte-identical to the pre-P2 sampler. auto = measure every one of the 10 dimensions on 3
            fixed scenes (free / burst-locked / banned, +/-sigma, 60 episode runs, --threads,
            progress every 50 dims), whiten to a mean-1 scale and cache it to
            artifacts/bard-ai/sigma-scale.json (atomic: .tmp then move). A path loads that cache
            instead of measuring. Tell() still accumulates in the unscaled parameter space.
            --plans（已删除）：plan 层（Burst / DotRefresh / HoldForPartyBuff）随 X0 整目录删除；
            传这个开关会抛 NotSupportedException。
            --gcd-arbitration（已删除）：GCD lane 的仲裁臂随 plan 层一起在 X0 删除；
            传这个开关会抛 NotSupportedException。
            --dot-pricing（已删除）：Legacy 的 8 秒窗口定价口径已随 A8b-2 删除，三条 DoT 恒按倍率快照
            口径定价；传这个开关会抛 NotSupportedException。
            --policy（已删除）：P2 的决策通道已随 A8b-4 删除；只剩目标口径的纯伤害仲裁
            score(a) = ObjectiveDamage(a)（= ExpectedDamage(a) ×（团辅 ? 1+θ : 1），θ 见
            `BardTuning.PartyBuffWeight`），**不改 mask、不改布局、不加塑形项**；
            传这个开关会抛 NotSupportedException。
            P2 的机会成本式（D − HoldGain）已撤：`HoldGain` 对直伤是整体缩放、argmax 与纯伤害同序，
            留不住任何东西，现在只作诊断。
            --lookahead=beam（P3，S3 已删除 greedy）：唯一的通道是短视界束搜索
            （`BardSequenceSearch`：8 个 GCD 槽 / 束宽 8，槽内两发 oGCD，节点分 = 累计伤害 + 终止存量）。
            beam 仍接受（大小写不敏感），只为旧脚本不炸；greedy 与其它值一律抛 NotSupportedException
            （单格 ObjectiveDamage 的对照臂已随 S3 删除，读数见 docs/ai-acr/negative-results.md）。
            --beam-depth / --beam-width（P4b）：束搜索的深度（GCD 槽数）与束宽，只在 beam 臂下有效。
            默认 8 / 8（= 包内默认）。它们只服务"视界够不够长"的扫描：实测 8→20 槽 aggregate 不动
            （27 577 → 27 565），所以默认保持 8 / 8。
            --song-plan（B）：模型臂的歌轴。off（默认）= 只在"没有歌在唱"时唱歌，三首依次跑满 45 秒
            （周期约 136 秒），与改造前**逐位相同**；auto = 放浪神复唱就绪（120 秒）且规划窗 t_w 落在
            [now − 1 000, now + 45 000 − 2 500] 时重唱放浪神（可以顶掉当前歌），周期回到约 120 秒。
            只在 --lookahead=beam --window-plan=auto 下有效（没有 t_w 时这一档不开）。
            --ogcd-hold（已删除）：B1b 起 oGCD 选法改成集合枚举，"这一发留不留"由束搜索的节点分裁决，
            旧的"从尾部少取"变体（off / auto）不再存在；传这个开关会抛 NotSupportedException。
            --ogcd-commit（已删除，S4）：B1d 实测承诺与关闭它时 planned/recovered/replaced/lost 逐位相同，
            是冗余的执行通道；第二发由下一帧的正常选择提交。传这个开关会抛 NotSupportedException。
            --terminal-value（已删除，S3b）：学习版终端价值 V 实测 −3.01 %（aggregate 28 723.04）、
            `lindwurm` dotUptime 90.6 %，整条臂连同 `fit-terminal-value` 命令一起删除；
            传这个开关或命令都会抛 NotSupportedException。
            --proc-script：把鹰眼/诗心从"世界自己掷"变成显式输入（只 eval 与 fflogs-benchmark 收）：
            fflogs-benchmark 上 derived（默认）= 逐 parse 从记录推导、off = 世界内置节拍、<path> = 显式文件；
            eval 只收 <path>（没有记录可推）。derived 的诗心按最大值假设（每跳都给，assumption=repertoire:full），
            因为国服 v1 没有 buff/damage 事件——重放因此把 Pitch Perfect 按最高档计价，这是假设不是读数。
            显式 JSON 形如 {"hawksEyeAfterWeaponUse":[3,7],"repertoirePerSong":[[true,false,true],[true]]}：
            序号是 1-based 的**武器技能**提交序号；逐次判定数组按**第几首歌**（按唱计）分，true = 这次判定给 1 层。
            字段缺省 = 那个接缝仍用内置节拍；整份不给 = 行为与以前逐位相同。

            机制：当前唯一 profile 是 7.x 100 级口径（deployable=true，B6 保真度阈值见
            test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json 与
            docs/contracts/brd-fidelity-v1.md）；默认路径不再要求 --allow-research。
            profile 的 tableHash 与技能表对不上时，--allow-research 也不放行。
            """);
        return 0;
    }
}
