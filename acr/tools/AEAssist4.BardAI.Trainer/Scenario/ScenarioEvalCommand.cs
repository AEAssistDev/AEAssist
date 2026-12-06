using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// `eval scenario`（场景闭环 L1 基线）：对 --sets 指定的集各取前 --copies 个副本跑闭环，
/// 口径与贪心基线逐项一致，所以两者的 R 可以直接相减。
/// 参数：--sets=a,b,c、--copies=N、--out=路径、--landscape=auto|free|&lt;boss-id&gt;、
/// --window=&lt;ms&gt;、--constraint-profile=all|none|hard+order+prune（三种约束作用各自开关，默认为全开）。
///
/// `--landscape` 决定尺子：`free` = 旧口径（全程可打、单目标、DoT 相位 0）；`auto`（默认）= 按 `DefaultFightMap`
/// 从集名推 boss id 再读 `Schedules/&lt;id&gt;.json`；`&lt;boss-id&gt;` = 显式指定轴。映射缺失或轴读不到一律退出码 2。
///
/// `--window` 决定统计口径：给了就把两侧威力都截到 <c>[0, N ms)</c> 上累计
/// （<c>R_window = 策略前缀威力 / 参考前缀威力</c>），不给就是整场。重放长度不随它改变——只在统计侧过滤，
/// 截断重放会让「战斗快结束」的判据提前成立。整场 `Ratio` 与前缀 `WindowRatio` 是两个字段，互不覆盖。
///
/// `--constraint-profile` 决定约束面开哪几档：`hard`（硬过滤：关掉就会交出不合法动作）、`order`（搜索排序：
/// 关掉只是排序退化成纯收益）、`prune`（启发式裁剪：关掉应得到纯合法集）。它存在是为了归因。
///
/// 配对模式（`--paired=a,b` / `--baseline=` / `--snapshot-out=`）转给 <see cref="PairedScenarioCommand"/>，
/// 复用本命令的脚手架，尺子只解析一次（两侧共用），所以 Δ 里不会混进分母变化。
/// 退出码：参数错误 / 数据缺失 → 2；否则 0（读数写在报告里）。
/// </summary>
internal static class ScenarioEvalCommand
{
    // 报告落盘用的 JSON 选项；`internal` 只为让测试用同一份选项断言字段形状（null 必须写出来）。
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/scenario/scenario-report.json";

    /// <summary>入口（args[0] = "eval"，args[1] = "scenario"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string[] sets;
        int copies;
        string landscape;
        BardConstraintProfile profile;
        long? windowMs;
        int? stepMs;
        int threads;
        PairedPlan? paired = null;
        CliOptions options;
        // 集 → 尺子来源。在解析阶段就把轴读出来：映射缺失 / 轴文件读不到都属于参数错误（退出码 2），
        // 且绝不允许静默退回 free——尺子被悄悄换掉时读数看起来完全正常，那是最坏的一种错。
        var sources = new Dictionary<string, LandscapeSource>(StringComparer.Ordinal);
        try
        {
            var split = SplitArgs(
                args, out sets, out copies, out landscape, out profile, out windowMs, out stepMs, out threads, out var pairedRequest);
            // 配对模式的准备（读装配、指纹守卫、导出快照）放在 CliOptions 之前：
            // 它不碰世界与数据，所以"两侧其实没换"这类错误能在加载任何 parse 之前报出来。
            if (pairedRequest is not null)
            {
                paired = PairedScenarioCommand.Prepare(pairedRequest);
                if (paired.SnapshotOnly)
                    return 0;
            }

            options = CliOptions.Parse(split);
            foreach (var set in sets)
                sources[set] = LandscapeSource.Resolve(set, landscape);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var outPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);

        // 配对模式到此才跑：装配与指纹都已确认，尺子也只解析了一次（两侧共用）。
        if (paired is not null)
            return PairedScenarioCommand.Execute(paired, sets, copies, sources, profile, windowMs, stepMs, threads);

        var overallStamp = ScenarioTiming.Stamp();
        // 计时器每线程一份、汇总时加锁：并行下阶段表记的是各副本 CPU 之和（不是墙钟），
        // 所以并行也照样开计时（share 的分母仍是墙钟，会超过 100%）。
        PumpTiming.Enabled = ScenarioTiming.Enabled;
        ScenarioTiming.SummedAcrossThreads = threads > 1;
        if (threads > 1)
            Console.WriteLine($"scenario threads={threads}");
        var summaries = new List<ScenarioSetSummary>();
        // 重放长度 vs 副本原长：只有逐副本相等，控制台才敢说「前缀只是统计侧过滤、没有截断」。
        var lengthChecks = new Dictionary<string, (long ParseMs, long ReplayMs)>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            var loadStamp = ScenarioTiming.Stamp();
            var parses = LoadParses(dataRoot, set);
            ScenarioTiming.Since("0.load-parses", loadStamp);
            if (parses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                return 2;
            }

            var source = sources[set];
            var freeScale = ScenarioLandscape.Free();
            var replicas = new List<ScenarioReplicaReading>();
            // 一集的审计：逐副本一份（各自记各自的选择），再累计进这一集的总表。
            var audit = new BardDecisionAudit();
            var taken = parses.Take(copies).ToList();
            var replicaAudits = new BardDecisionAudit[taken.Count];
            // 副本之间没有共享状态，唯一被共享的是这张下标表：结果按下标写回，
            // 汇总与控制台顺序与串行逐位相同（见 `ReplicaReplay`）。
            var readings = ReplicaReplay.Run(taken.Count, threads, index =>
            {
                var parse = taken[index];
                // 参考相位与多目标落点逐 parse 从它自己的日志推：同一个集的不同副本，DoT 全局时钟的对齐点不同。
                var scale = source.Schedule is null
                    ? freeScale
                    : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);
                var replicaAudit = new BardDecisionAudit();
                replicaAudits[index] = replicaAudit;
                return ScenarioRunner.Run(
                    parse,
                    set,
                    landscape: scale,
                    constraintProfile: profile,
                    audit: replicaAudit,
                    windowMs: windowMs,
                    stepMs: stepMs);
            });
            for (var index = 0; index < readings.Length; index++)
            {
                replicas.Add(readings[index]);
                var check = lengthChecks.GetValueOrDefault(set);
                lengthChecks[set] = (check.ParseMs + taken[index].DurationMs, check.ReplayMs + readings[index].DurationMs);
                audit.Add(replicaAudits[index]);
            }

            var summarizeStamp = ScenarioTiming.Stamp();
            summaries.Add(Summarize(set, replicas, source, audit, profile.ToString(), windowMs));
            ScenarioTiming.Since("5.summarize", summarizeStamp);
        }

        var heldOut = summaries.FirstOrDefault(s => s.Set == ScenarioConstants.HeldOutSet);
        IReadOnlyList<ScenarioActionRow> table = heldOut is null ? new List<ScenarioActionRow>() : ActionTable(heldOut.Replicas);
        // 只要有一集真的挂了轴，"闭环 targets=1" 那句话就与这次读数不符，必须换成当前口径。
        var landscapeBound = sources.Values.Any(source => source.Schedule is not null);
        var report = new ScenarioReport(
            Schema: "scenario-v1",
            Policy: "无显式策略：宿主只跑「目录全动作展开 + 约束集过滤」的候选域，选择规则由 IPolicyProvider 提供（默认即时收益贪心）。",
            L1: "GreedyPolicy：取最大即时 Gain，并列按目录序号；oGCD 最优 ≤ 0 不织；填充 GCD 永不 Hold。",
            AoeMode: AoeHandlingScope.Current.ToString(),
            AoeNote: landscapeBound
                ? "AoE 仍按单体结算（SingleTargetUniform）；时间轴窗与 boss2/add 落点已接进重放（--landscape），策略侧目标选择按候选 PlanTarget 的 ObjectId 锁定（与生产执行面同口径）。"
                : "AoE 按单体结算（SingleTargetUniform）；≥3 目标替换规则本次不生效（闭环 targets=1）。",
            BootstrapResamples: ScenarioConstants.BootstrapResamples,
            BootstrapSeed: ScenarioConstants.BootstrapSeed,
            Sets: summaries,
            HeldOutActionTable: table,
            Deviations: Deviations(landscapeBound, windowMs),
            ConstraintProfile: profile.ToString(),
            WindowMs: windowMs,
            ScheduleHash: RoutineHost.ScheduleHash,
            SongCutWeaveLeadMs: RoutineHost.Parameters.SongCutWeaveLeadMs,
            BurstStepSkipGraceMs: RoutineHost.Parameters.BurstStepSkipGraceMs,
            ProfileHash: ProfileFingerprint.Default);

        var serializeStamp = ScenarioTiming.Stamp();
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        ScenarioTiming.Since("6.serialize", serializeStamp);
        // 排班指纹与剖面指纹单列一行：控制台读数要能自己说清"这一跑用的是哪版尺子"。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"scenario policy scheduleHash={RoutineHost.ScheduleHash} "
            + $"profileHash={ProfileFingerprint.Default} "
            + $"songCutWeaveLeadMs={RoutineHost.Parameters.SongCutWeaveLeadMs} "
            + $"burstStepSkipGraceMs={RoutineHost.Parameters.BurstStepSkipGraceMs}"));
        foreach (var summary in summaries)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario set={summary.Set} copies={summary.Copies} median={summary.Median:0.####} "
                + $"lower95={summary.LowerOneSided95:0.####} upper95={summary.UpperOneSided95:0.####} "
                + $"violations={summary.ControlViolations} completed={summary.Completed}/{summary.Copies} "
                + $"targetFallbacks={summary.TargetFallbacks} "
                + $"selfShapedHostile={summary.SelfShapedHostileCasts} ratio={summary.Ratio:0.####}"));
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario scale set={summary.Set} landscape={summary.Landscape} "
                + $"axis={summary.ScheduleFile ?? "-"} sha256={summary.ScheduleHash ?? "-"} "
                + $"axisLengthMs={summary.ScheduleLengthMs} targetsBound={summary.TargetsBound}/{summary.Copies} "
                + $"dotPhaseMs={summary.DotPhaseMsMin}..{summary.DotPhaseMsMax}(n={summary.DotPhaseMsDistinct}) "
                + $"refPotency={summary.ReferencePotency:0.##} policyPotency={summary.PolicyPotency:0.##} "
                + $"refPer120s={summary.ReferencePer120s:0.##} policyPer120s={summary.PolicyPer120s:0.##}"));
            // 策略侧的轴读数单独一行：`timelineEvents` 是峰值（0 = 策略一格都没读到轴，没接线时也是 0），
            // `combatEndEvent` 是轴声明的终点在事件表里的落点（空 = 轴没写总长或终点已过）。
            // 标量 `combatEndMs` 与它并列：声明总长仍在未来时两者同值（标量来源 `Estimated`）；重放越过
            // 声明终点后标量回到空，而 `combatEndEvent` 记的是落过的时刻（不回落）。
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario timeline set={summary.Set} "
                + $"timelineEvents={MinOf(summary.Replicas, row => row.TimelineEventCount)} "
                + $"timelineEventsAtEnd={MinOf(summary.Replicas, row => row.TimelineEventsAtEnd)} "
                + $"combatEndEventMs={Text(summary.Replicas.Select(row => row.CombatEndEventMs).FirstOrDefault(value => value is not null))} "
                + $"combatEndMs={Text(summary.Replicas.Select(row => row.CombatEndMs).FirstOrDefault(value => value is not null))} "
                + $"burstEdges={Edges(summary.Replicas)}"));
            // 前缀口径单独一行：整场 R 与前缀 R 必须同时可读（只报一个就分不清是哪边变差了）。
            if (summary.WindowMs is { } window)
            {
                // 截断与否由实际长度算出：重放长度与副本原长逐副本相等才写 false。
                var lengths = lengthChecks.GetValueOrDefault(summary.Set);
                // 原长读不到（0）时不假装比较过：宁可写「原长未知」，也不写一个恒假的 truncated。
                var comparable = lengths.ParseMs > 0;
                var truncated = comparable && lengths.ReplayMs != lengths.ParseMs;
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"scenario window set={summary.Set} windowMs={window} "
                    + $"windowMedian={Text(summary.WindowMedian)} "
                    + $"windowLower95={Text(summary.WindowLowerOneSided95)} "
                    + $"windowUpper95={Text(summary.WindowUpperOneSided95)} "
                    + $"ratio={summary.Ratio:0.####} windowRatio={Text(summary.WindowRatio)} "
                    + $"refPotency={summary.ReferencePotency:0.##} refWindowPotency={Text(summary.ReferenceWindowPotency)} "
                    + $"policyPotency={summary.PolicyPotency:0.##} policyWindowPotency={Text(summary.PolicyWindowPotency)} "
                    + $"replayLengthMs={lengths.ReplayMs} parseLengthMs={lengths.ParseMs} "
                    + $"truncated={(comparable ? truncated.ToString().ToLowerInvariant() : "unknown")}"));
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"前缀口径 [0, {window} ms)，重放长度 {lengths.ReplayMs} ms"
                    + $"（副本原长 {lengths.ParseMs} ms，{(comparable ? (truncated ? "已截断" : "未截断") : "原长未知")}）"));
            }
            var boss2Potency = summary.Replicas.Sum(replica => replica.ReferenceBoss2Potency);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario multi set={summary.Set} "
                + $"boss2Actions={summary.Replicas.Sum(replica => replica.ReferenceBoss2Actions)} "
                + $"boss2Potency={boss2Potency:0.##} "
                + $"boss2Share={(summary.ReferencePotency > 0 ? boss2Potency / summary.ReferencePotency : 0d):0.####} "
                + $"addDotActions={summary.Replicas.Sum(replica => replica.ReferenceAddDotActions)} "
                + $"addDotDamage={summary.Replicas.Sum(replica => replica.ReferenceAddDotDamage)} "
                + $"policyAddDotActions={summary.Replicas.Sum(replica => replica.PolicyAddDotActions)} "
                + $"policyAddDotDamage={summary.Replicas.Sum(replica => replica.PolicyAddDotDamage)} "
                + $"suppressed=untargetable:{summary.Replicas.Sum(replica => replica.SuppressedUntargetable)} "
                + $"invulnerable:{summary.Replicas.Sum(replica => replica.SuppressedInvulnerable)} "
                + $"actionLocked:{summary.Replicas.Sum(replica => replica.SuppressedActionLocked)}"));
            // 参考序列的提交账：账不闭合或提交率 < 90 % 时 aiRatio 不能直接读。
            // 这一行是"能不能读这一集的 R"的唯一凭据，所以它恒打印，不藏进 --verbose。
            var replayReadable = summary.ReferenceSubmissionRate >= ScenarioConstants.ReferenceSubmissionFloor;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario replay set={summary.Set} submitted={summary.ReplaySubmitted} dropped={summary.ReplayDropped} skipped={summary.ReplaySkipped} total={summary.ReplayTotal} rate={summary.ReferenceSubmissionRate:0.####} reconciled={(summary.ReplayReconciled ? "yes" : "no")} readable={(replayReadable ? "yes" : "no")}"));
            if (!replayReadable)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"参考侧重放提交率 {summary.ReferenceSubmissionRate:P1} 低于 {ScenarioConstants.ReferenceSubmissionFloor:P0}："
                    + $"set={summary.Set} 的 aiRatio 不能直接读（objective-v2 §6）。"));
            }
            // 决策序列指纹：证明"改造前后逐位相同"用的就是这一列（R 相同可以靠不同序列凑出来）。
            var hashes = summary.Replicas.Select(replica => replica.DecisionHash).Distinct().OrderBy(value => value).ToList();
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"scenario hash set={summary.Set} distinct={hashes.Count} "
                + $"first=0x{(hashes.Count == 0 ? 0UL : hashes[0]):X16} "
                + $"profile={summary.ConstraintProfile}"));
            foreach (var row in summary.CandidateTable ?? [])
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"candidates set={summary.Set} action={row.Action} id={row.ActionId} lane={row.Lane} "
                    + $"offered={row.Offered} admitted={row.Admitted} selected={row.Selected} forced={row.Forced} "
                    + $"maxCoverage={row.MaxCoverage} unknownGain={row.UnknownGain} "
                    + $"blocked={(row.Blocked.Length == 0 ? "-" : row.Blocked)}"));
            }
        }

        Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
        // 分项计时只在 AEASSIST_PERF=1 时打印，其余情况一行都不多。
        ScenarioTiming.Report(Console.Out, overallStamp);
        return 0;
    }

    // 拆分参数：--sets / --copies / --landscape / --constraint-profile / --window / --step-ms 与配对开关由本命令处理，
    // 其余原序交给 CliOptions（它只认自己那张表，未知开关一律拒）。
    private static string[] SplitArgs(
        string[] args,
        out string[] sets,
        out int copies,
        out string landscape,
        out BardConstraintProfile profile,
        out long? windowMs,
        out int? stepMs,
        out int threads,
        out PairedRequest? paired)
    {
        sets = [ScenarioConstants.HeldOutSet, .. ScenarioConstants.TrainSets];
        copies = 20;
        stepMs = null;
        threads = ReplicaReplay.DefaultThreads;
        landscape = "auto";
        profile = BardConstraintProfile.Default;
        // null = 没请求前缀口径（整场就是尺子）；不写 0 或"整场时长"：那会让两种口径在报告里长得一样。
        windowMs = null;
        paired = null;
        var remaining = new List<string>();
        foreach (var arg in args.Skip(2))
        {
            if (arg.StartsWith("--sets=", StringComparison.Ordinal))
            {
                sets = arg["--sets=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (sets.Length == 0)
                    throw new ArgumentException("--sets expects a comma-separated list.");
            }
            else if (arg.StartsWith("--copies=", StringComparison.Ordinal))
            {
                if (!int.TryParse(arg["--copies=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out copies) || copies <= 0)
                    throw new ArgumentException($"--copies expects a positive integer, got '{arg["--copies=".Length..]}'.");
            }
            else if (arg.StartsWith("--step-ms=", StringComparison.Ordinal))
            {
                var text = arg["--step-ms=".Length..];
                // 0 与负数不是"关掉步进"，是写错了；静默退回默认值会让"用了哪个步长"从读数里消失。
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var step) || step <= 0)
                    throw new ArgumentException($"--step-ms expects a positive number of milliseconds, got '{text}'.");
                stepMs = step;
            }
            else if (string.Equals(arg, "--step-ms", StringComparison.Ordinal))
            {
                throw new ArgumentException("--step-ms expects a positive number of milliseconds, e.g. --step-ms=10.");
            }
            else if (arg.StartsWith("--threads=", StringComparison.Ordinal))
            {
                threads = ReplicaReplay.Parse(arg["--threads=".Length..]);
            }
            else if (string.Equals(arg, "--threads", StringComparison.Ordinal))
            {
                throw new ArgumentException("--threads expects a positive integer, e.g. --threads=8 (1 = serial).");
            }
            else if (arg.StartsWith("--landscape=", StringComparison.Ordinal))
            {
                landscape = arg["--landscape=".Length..].Trim();
                if (landscape.Length == 0)
                    throw new ArgumentException("--landscape expects 'auto', 'free' or a schedule id.");
            }
            else if (arg.StartsWith("--constraint-profile=", StringComparison.Ordinal))
            {
                var text = arg["--constraint-profile=".Length..];
                if (!BardConstraintProfile.TryParse(text, out profile))
                    throw new ArgumentException($"--constraint-profile expects all|none or a subset of hard/order/prune, got '{text}'.");
            }
            else if (arg.StartsWith("--window=", StringComparison.Ordinal))
            {
                var text = arg["--window=".Length..];
                // 0 与负数不是"关掉前缀"，是写错了：静默退化成整场会让读数看着完全正常。
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var window) || window <= 0)
                    throw new ArgumentException($"--window expects a positive number of milliseconds, got '{text}'.");
                windowMs = window;
            }
            else if (string.Equals(arg, "--window", StringComparison.Ordinal))
            {
                throw new ArgumentException("--window expects a positive number of milliseconds, e.g. --window=170000.");
            }
            else if (arg.StartsWith("--paired=", StringComparison.Ordinal))
            {
                var text = arg["--paired=".Length..];
                var sides = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (sides.Length != 2)
                {
                    throw new ArgumentException(
                        $"--paired expects two comma-separated assembly files, got '{text}'. "
                        + "Pass --paired=<baseline>,<candidate>; for a one-sided swap use --baseline=<file>.");
                }

                paired ??= new PairedRequest();
                paired.BaselinePath = sides[0];
                paired.CandidatePath = sides[1];
            }
            else if (arg.StartsWith("--baseline=", StringComparison.Ordinal))
            {
                var text = arg["--baseline=".Length..].Trim();
                if (text.Length == 0)
                    throw new ArgumentException("--baseline expects an assembly snapshot or a scenario-v1 report path.");
                paired ??= new PairedRequest();
                paired.BaselinePath = text;
            }
            else if (arg.StartsWith("--snapshot-out=", StringComparison.Ordinal))
            {
                var text = arg["--snapshot-out=".Length..].Trim();
                if (text.Length == 0)
                    throw new ArgumentException("--snapshot-out expects a path.");
                paired ??= new PairedRequest();
                paired.SnapshotPath = text;
            }
            else if (arg.StartsWith("--paired-out=", StringComparison.Ordinal))
            {
                var text = arg["--paired-out=".Length..].Trim();
                if (text.Length == 0)
                    throw new ArgumentException("--paired-out expects a path.");
                paired ??= new PairedRequest();
                paired.OutputPath = text;
            }
            else if (string.Equals(arg, "--paired-allow-same", StringComparison.Ordinal))
            {
                paired ??= new PairedRequest();
                paired.AllowSame = true;
            }
            else
            {
                remaining.Add(arg);
            }
        }

        paired?.Validate();
        return remaining.ToArray();
    }

    // 汇总一集：R 的中位与 bootstrap 上下界（与贪心基线同种子、同重采样数）、违规与完成数、目标回退计数，
    // 外加这集用的尺子与两侧总威力（分母变了多少，看 refPotency 与 refPer120s 两列）。
    private static ScenarioSetSummary Summarize(
        string set,
        IReadOnlyList<ScenarioReplicaReading> replicas,
        LandscapeSource source,
        BardDecisionAudit audit,
        string profileText,
        long? windowMs)
    {
        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var summary = RatioBootstrap.Summarize(ratios, ScenarioConstants.BootstrapSeed, ScenarioConstants.BootstrapResamples);
        // 前缀比值单独做一份分布：窗口 ≥ 时长时它与上面那份逐位相同，但那是因为口径退化，不是巧合，
        // 所以两份都留着，让"退化了"这件事在报告里看得见。
        var windowRatios = replicas
            .Where(r => r.Error is null && r.WindowRatio is { } value && !double.IsNaN(value))
            .Select(r => r.WindowRatio!.Value)
            .ToList();
        var windowSummary = windowMs is null
            ? null
            : RatioBootstrap.Summarize(windowRatios, ScenarioConstants.BootstrapSeed, ScenarioConstants.BootstrapResamples);
        var phases = replicas.Select(replica => replica.DotPhaseMs).Distinct().OrderBy(value => value).ToList();
        // 归一威力按"总威力 ÷ 总可计时长"算：逐副本先归一再加权会把短副本的噪声放大。
        var activeMs = replicas.Sum(replica => replica.ActiveMs);
        var referencePotency = replicas.Sum(replica => replica.ReferencePotency);
        var policyPotency = replicas.Sum(replica => replica.PolicyPotency);
        var referenceWindowPotency = windowMs is null
            ? (double?)null
            : replicas.Sum(replica => replica.ReferenceWindowPotency ?? 0d);
        var policyWindowPotency = windowMs is null
            ? (double?)null
            : replicas.Sum(replica => replica.PolicyWindowPotency ?? 0d);
        // 参考侧提交账：四档求和后必须闭合（每个副本的重放都把自己序列的每一行记成一档）。
        // 提交率用 `total` 作分母：`skipped` 里的那些行（未映射动作、冲刺/道具）本来就不进模拟，
        // 但它们仍然让"参考这一侧到底被复现了多少"变低，所以不进分母才是自欺。
        var replaySubmitted = replicas.Sum(replica => replica.ReplaySubmitted);
        var replayDropped = replicas.Sum(replica => replica.ReplayDropped);
        var replaySkipped = replicas.Sum(replica => replica.ReplaySkipped);
        var replayTotal = replicas.Sum(replica => replica.ReplayTotal);
        return new ScenarioSetSummary(
            set,
            replicas.Count,
            summary.Median,
            summary.LowerOneSided95Median,
            summary.UpperOneSided95Median,
            replicas.Sum(replica => replica.ControlViolations),
            replicas.Count(replica => replica.Completed && replica.Error is null),
            replicas.Sum(replica => replica.NoneChoices),
            replicas.Sum(replica => replica.TargetFallbacks),
            replicas,
            source.Name,
            source.AxisFile,
            source.Hash,
            source.Schedule?.LengthMs ?? 0,
            phases.Count == 0 ? 0 : phases[0],
            phases.Count == 0 ? 0 : phases[^1],
            phases.Count,
            replicas.Count(replica => replica.TimelineTargetsBound == true),
            referencePotency,
            policyPotency,
            activeMs <= 0 ? 0d : referencePotency / activeMs * 120_000,
            activeMs <= 0 ? 0d : policyPotency / activeMs * 120_000,
            replicas.Sum(replica => replica.SelfShapedHostileCasts),
            CandidateTable(audit),
            profileText,
            referencePotency > 0 ? policyPotency / referencePotency : double.NaN,
            windowMs,
            windowSummary is { } boot ? boot.Median : null,
            windowSummary is { } low ? low.LowerOneSided95Median : null,
            windowSummary is { } high ? high.UpperOneSided95Median : null,
            referenceWindowPotency,
            policyWindowPotency,
            referenceWindowPotency is { } refWindow && policyWindowPotency is { } policyWindow
                ? refWindow > 0 ? policyWindow / refWindow : double.NaN
                : null,
            replaySubmitted,
            replayDropped,
            replaySkipped,
            replayTotal,
            replayTotal <= 0 ? 0d : (double)replaySubmitted / replayTotal,
            replaySubmitted + replayDropped + replaySkipped == replayTotal);
    }

    // 可空的读数统一按小数格式化：null 打 "-"，与真实的 0 区分开。
    private static string Text(double? value) =>
        value is { } number ? number.ToString("0.####", CultureInfo.InvariantCulture) : "-";

    // 可空的毫秒读数：同样 null 打 "-"；0 是一个合法时刻，不能与"没有这条读数"混在一起。
    private static string Text(long? value) =>
        value is { } number ? number.ToString(CultureInfo.InvariantCulture) : "-";

    // 一集的整数字段取各副本最小值：副本数 > 1 时"这一集读到轴"要求每个副本都读到，
    // 任一副本掉回 0 就该在这一列上看见 0，而不是被别的副本平均掉。
    private static int MinOf(IReadOnlyList<ScenarioReplicaReading> replicas, Func<ScenarioReplicaReading, int> select) =>
        replicas.Count == 0 ? 0 : replicas.Min(select);

    // 爆发窗沿压成紧凑文本：`2000+ 25400- 122600+`（`+` 开 / `-` 关）；没接轴时打 "-"。
    private static string Edges(IReadOnlyList<ScenarioReplicaReading> replicas)
    {
        var edges = replicas.Select(replica => replica.BurstEdges).FirstOrDefault(value => value is { Count: > 0 });
        return edges is null
            ? "-"
            : string.Join(' ', edges.Select(edge => string.Create(
                CultureInfo.InvariantCulture, $"{edge.AtMs}{(edge.Open ? '+' : '-')}")));
    }

    // 逐目录动作的审计表：**每一个**动作一行，包括零次的（零次才是要看的东西）。
    // 表里不筛"有施放的"——筛掉零次就等于把这张表唯一的目的筛掉了。
    private static List<ScenarioCandidateRow> CandidateTable(BardDecisionAudit audit)
    {
        var rows = new List<ScenarioCandidateRow>(BardCatalog.Count);
        for (var index = 0; index < BardCatalog.Count; index++)
        {
            var catalog = BardCatalog.At(index);
            ref readonly var definition = ref BardActions.Of(catalog);
            rows.Add(new ScenarioCandidateRow(
                definition.Key.Value,
                (int)definition.CanonicalId,
                BardCatalog.LaneOf(catalog) is PlanActionKind.Gcd ? "gcd" : "ogcd",
                audit.Offered(catalog),
                audit.Admitted(catalog),
                audit.Selected(catalog),
                audit.Forced(catalog),
                DescribeBlocked(audit, catalog),
                audit.MaxCoverage(catalog),
                audit.UnknownGain(catalog)));
        }

        return rows;
    }

    // 把"被谁挡住"压成一行：先按拒绝原因（机制/硬过滤/裁剪…），再按来源族（哪一条约束）。
    private static string DescribeBlocked(BardDecisionAudit audit, BardAction catalog)
    {
        var parts = new List<string>(4);
        for (var reason = (int)BardCandidateRejection.None + 1; reason < BardDecisionAudit.ReasonCount; reason++)
        {
            var count = audit.Rejected(catalog, (BardCandidateRejection)reason);
            if (count > 0)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{(BardCandidateRejection)reason}={count}"));
        }

        for (var tag = (int)BardConstraintTag.None + 1; tag < BardDecisionAudit.TagCount; tag++)
        {
            var count = audit.RejectedByTag(catalog, (BardConstraintTag)tag);
            if (count > 0)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{(BardConstraintTag)tag}={count}"));
        }

        return string.Join(',', parts);
    }

    // 按动作合并 held-out 各副本的施放次数与威力（策略 vs 参考），威力差按策略减参考。
    private static List<ScenarioActionRow> ActionTable(IReadOnlyList<ScenarioReplicaReading> replicas)
    {
        var policy = new Dictionary<(string Name, bool IsDot), (int Casts, double Potency)>();
        var reference = new Dictionary<(string Name, bool IsDot), (int Casts, double Potency)>();
        foreach (var replica in replicas)
        {
            foreach (var tally in replica.PolicyActions)
                Accumulate(policy, (tally.Action, tally.IsDot), tally.Casts, tally.Potency);
            foreach (var tally in replica.ReferenceActions)
                Accumulate(reference, (tally.Action, tally.IsDot), tally.Casts, tally.Potency);
        }

        var keys = policy.Keys.Concat(reference.Keys).Distinct().OrderBy(k => k.Name, StringComparer.Ordinal).ToList();
        var rows = new List<ScenarioActionRow>(keys.Count);
        foreach (var key in keys)
        {
            var p = policy.GetValueOrDefault(key);
            var r = reference.GetValueOrDefault(key);
            rows.Add(new ScenarioActionRow(key.Name, key.IsDot, p.Casts, r.Casts, p.Potency, r.Potency, p.Potency - r.Potency));
        }

        return rows;
    }

    private static void Accumulate(Dictionary<(string Name, bool IsDot), (int Casts, double Potency)> map, (string Name, bool IsDot) key, int casts, double potency)
    {
        var current = map.GetValueOrDefault(key);
        map[key] = (current.Casts + casts, current.Potency + potency);
    }

    // 进程内只读缓存：ScenarioLandscape.Bind 不再就地改写 FflogsReferenceSequence，
    // 按规范化路径与文件大小/修改时间缓存参考序列，消除搜索循环中的重复读盘与反序列化。
    private static readonly ConcurrentDictionary<ParsesCacheKey, IReadOnlyList<FflogsReferenceSequence>> ParsesCache = new();

    private readonly record struct ParsesCacheKey(string NormalizedPath, long Length, long LastWriteTicks);

    // 读取某集的 parse，按 Rank 升序；文件缺失时返回空列表（调用方据此报错，不补数）。
    // internal：配对模式（`--paired`）必须与单侧读数读**同一份** parse，不能再写一份加载逻辑。
    internal static IReadOnlyList<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.GetFullPath(Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName));
        var info = new FileInfo(path);
        if (!info.Exists)
            return [];

        var key = new ParsesCacheKey(path, info.Length, info.LastWriteTimeUtc.Ticks);
        if (ParsesCache.TryGetValue(key, out var cached))
            return cached;

        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        IReadOnlyList<FflogsReferenceSequence> frozen = sequences.ToArray();
        return ParsesCache.GetOrAdd(key, frozen);
    }

    private static IReadOnlyList<string> Deviations(bool landscapeBound, long? windowMs)
    {
        var items = new List<string>
        {
            "场景宿主不训练、不积攒、不溢出预测、不爆发规划：策略出口是空壳，读数只反映 L1 的精确威力算术。",
            "闭环候选的 Timing 偏移未实现：同一动作即时施放（与 P2-c 同口径）。",
            landscapeBound
                ? "多目标两侧同口径：策略侧 Submit 按候选 PlanTarget.Enemy.ObjectId 锁定目标（与 BardResolver.HostileTarget 一致），候选带不出 ObjectId 时才退回当前目标并计入 targetFallbacks。"
                : "AoE ≥3 目标替换规则本次不生效（闭环 targets=1，按单体结算）；多目标 Gain 差分只在 targets=1 上有读数。",
            "KPI 五原则未测（宿主未接 BardKpiSampler），不以 0 代替。",
            "药水不在决策目录（PotionEntry.CanonicalId == 0），本次不评估药水时点。",
            "L1 只比较即时 Gain，不含视界尾值（HorizonScore）；标量 CombatEndMs 只由轴的声明总长填（Estimated/Inferred，不是击杀时刻），且 L1 与贪心都不读它——它只对搜索/估值路径生效。",
        };
        if (landscapeBound)
        {
            items.Add("轴声明总长之后的长尾不在轴覆盖内：那一段退回无窗口的木桩（报告里 axisLengthMs 对副本 DurationMs 即缺口）。");
            items.Add("参考相位按每条 parse 的第一次 DoT 跳对齐；事件缓存缺失的 parse 相位为 0，且目标级绑定不生效（targetsBound 会掉）。");
        }

        // 前缀口径生效时把口径本身写进报告：读数离开这句话就分不清是整场还是前缀，
        // 也分不清重放有没有被截断（这里没有截断：重放长度仍是副本原长）。
        if (windowMs is { } window)
            items.Add($"前缀口径 [0, {window} ms)，重放长度未截断；整场 Ratio 与前缀 WindowRatio 是两个字段，窗口 ≥ 副本时长时两者相同。");

        return items;
    }
}
