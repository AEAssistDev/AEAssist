using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;

using AEAssist4.BardAI.Trainer.Search;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Solver;

/// <summary>
/// `solve response`：给一份**只有 Boss/怪物信息的副本轴**，自己试出"爆发窗该落在哪、自己的爆发怎么排"，
/// 写成应对轴（`bard-response-v1`）。
///
/// <para>
/// 两段。第一段换**世界**：装配恒为出厂（<see cref="PolicyAssembly.Default"/>），每次只把候选轴的
/// <c>burstWindows</c> 换掉，再用 <see cref="AxisEvaluator"/> 在同一批副本上与原轴逐副本相减；
/// 判据用**我方威力**（<c>ΔPolicyPotency</c> 的中位与符号检验）——窗位一挪，参考侧威力本来就会变，
/// 拿 Ratio 当目标函数等于让分母跟着候选动。一条窗位都没过闸时保留原轴的窗继续往下走。
/// </para>
/// <para>
/// 第二段换**装配**：世界（轴）钉死在第一段的冠军上，用 <see cref="PairedEvaluator"/> 的
/// <c>axisFile</c> 解"什么时候开自己的爆发"——歌轴切点、窗头槽位、绝峰箭门槛，判据同样两道闸。
/// 两段各自成立才写文件：`adopted = 窗位过闸 || 装配有接受项`。
/// </para>
/// <para>
/// 三道闸与 `search run` 同源：fit 集上显著为正、select 集上不劣、verify 集只报告不回灌
/// （verify 读的是**合并后**的"轴 + 装配"对"原轴 + 出厂"）。任何一条不过就不写应对轴文件——
/// "搜出来的东西"与"采用的东西"必须分开。
/// </para>
/// <para>
/// 用法：
/// <code>
/// solve response --axis=m2s --generated-on=2026-11-19
///                [--fit=reference] [--select=reference-101] [--verify=reference-102]
///                [--copies=10] [--threads=8] [--budget=12]
///                [--shifts=0,5000,10000,15000] [--cycles=115000,120000,125000]
///                [--space=acr/config/search-space.json] [--no-solve-assembly] [--party=default|follow]
///                [--out=acr/config/responses/m2s.json] [--log=artifacts/search/response-m2s.jsonl]
/// </code>
/// 退出码：0 跑完（有没有冠军都算跑完）；2 参数错误 / 数据缺失 / 轴读不动。
/// </para>
/// </summary>
internal static class ResponseSolveCommand
{
    /// <summary>求解器名（写进应对轴的 `solver.name`）。</summary>
    public const string SolverName = "bard-response-solve-v1";

    /// <summary>账目默认前缀；实际文件名是 `<前缀>-<轴 id>.jsonl`。</summary>
    public const string DefaultLogPrefix = "artifacts/search/response";

    /// <summary>应对轴默认目录（设计文档约定的落点）。</summary>
    public const string DefaultOutDirectory = "acr/config/responses";

    /// <summary>入口。</summary>
    /// <param name="args">完整命令行（`solve response …`）。</param>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length < 2 || !string.Equals(args[1], "response", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("usage: solve response --axis=<schedule-id> --generated-on=<yyyy-mm-dd> [--fit=…] …");
            return 2;
        }

        try
        {
            return Execute(Request.Parse(args[2..]));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int Execute(Request request)
    {
        var axisPath = request.AxisFile ?? Path.Combine(TrainingWorld.SchedulesDirectory, request.AxisId + ".json");
        var axis = LandscapeSource.FromFile(axisPath, request.AxisFile is null ? request.AxisId : null);
        var schedule = axis.Schedule ?? throw new ArgumentException($"axis '{axisPath}' declares no schedule body.");
        var axisId = axis.Name;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"solve axis={axisId} file={RepositoryPath.Display(axisPath)} length={schedule.LengthMs}ms "
            + $"windows={schedule.Timeline.BurstWindows.Count} fit={request.FitSet}@{request.FitOffset} "
            + $"select={request.SelectSet}@{request.SelectOffset} "
            + $"copies={request.Copies} budget={request.Budget} threads={request.Threads} party={(request.PartyFollowsAxis ? "follow" : "default")}"));

        var plans = WindowPlacer.Candidates(
            schedule.Timeline.BurstWindows,
            schedule,
            request.Shifts,
            request.Cycles,
            request.Budget);
        if (plans.Count == 0)
        {
            Console.Error.WriteLine($"solve axis={axisId}: no admissible burst window placement (all candidates blocked).");
            return 2;
        }

        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
        var assembly = PolicyAssembly.Default;
        var tempDirectory = RepositoryPath.Resolve(".tmp/solver");
        Directory.CreateDirectory(tempDirectory);

        var trials = new List<Trial>(plans.Count);
        foreach (var plan in plans)
        {
            var candidatePath = Path.Combine(tempDirectory, string.Create(
                CultureInfo.InvariantCulture,
                $"{axisId}-{plan.ShiftMs}-{plan.CycleMs}.json"));
            AxisFileWriter.Write(axisPath, candidatePath, plan.Windows);

            var fit = AxisEvaluator.Evaluate(
                dataRoot, request.FitSet, request.Copies, axisPath, candidatePath, assembly,
                request.Profile, request.Threads, partyFollowsAxis: request.PartyFollowsAxis,
                offset: request.FitOffset);
            // 第一道闸：fit 集上中位为正且符号检验过关。第二道闸在下面单独跑一次 select，只对候选冠军跑，
            // 这样预算不会被"每条候选都双跑一遍"吃掉。
            var passedFit = fit.PotencyDelta.Median > 0 && fit.PotencyDelta.SignTestPValue <= 0.05;
            trials.Add(new Trial(plan, candidatePath, fit, passedFit));
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve trial {plan.Describe()} fitMedian={fit.PotencyDelta.Median / 1000d:+0.000;-0.000}% "
                + $"p={fit.PotencyDelta.SignTestPValue:0.####} pos={fit.PotencyDelta.Positive} neg={fit.PotencyDelta.Negative} "
                + $"decisionChanges={fit.DecisionChanges} gate={(passedFit ? "fit-ok" : "reject")}"));
        }

        var best = trials
            .Where(trial => trial.PassedFit)
            .OrderByDescending(trial => trial.Fit.PotencyDelta.Median)
            .ThenBy(trial => trial.Plan.Windows[0].StartMs)
            .FirstOrDefault();

        // 一条窗位都没过闸时**保留原轴的窗**、继续往下解装配：这个世界的队友增伤按固定周期给
        // （见 R3.0），挪窗只可能错位；而"什么时候开自己的爆发"仍然由我们决定。
        // 保留不是"通过"，所以账目里 champion 仍写 null，写不写文件另由装配那一段的证据决定。
        var resolvedAxisPath = best?.CandidatePath ?? axisPath;
        var chosenPlan = best?.Plan ?? new WindowPlan(0, 0, schedule.Timeline.BurstWindows);
        if (best is null)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve windows none axis={axisId} trials={trials.Count} "
                + $"(no placement passed the fit gate; keeping the axis windows)"));
        }

        AxisEval? select = null;
        var windowsWon = false;
        if (best is not null)
        {
            select = AxisEvaluator.Evaluate(
                dataRoot, request.SelectSet, request.Copies, axisPath, best.CandidatePath, assembly,
                request.Profile, request.Threads, partyFollowsAxis: request.PartyFollowsAxis,
                offset: request.SelectOffset);
            windowsWon = select.PotencyDelta.Median >= 0 && select.PotencyDelta.Negative <= select.PotencyDelta.Positive;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve select {best.Plan.Describe()} median={select.PotencyDelta.Median / 1000d:+0.000;-0.000}% "
                + $"p={select.PotencyDelta.SignTestPValue:0.####} pos={select.PotencyDelta.Positive} neg={select.PotencyDelta.Negative} "
                + $"gate={(windowsWon ? "select-ok" : "select-reject")}"));
        }

        var solvedAssembly = assembly;
        SearchOutcome? assemblyOutcome = null;
        var assemblyWon = false;
        if (request.SolveAssembly)
        {
            var space = SearchSpace.Load(request.SpacePath);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve assembly space={RepositoryPath.Display(RepositoryPath.Resolve(request.SpacePath))} "
                + $"knobs={space.Knobs.Count} axis={RepositoryPath.Display(resolvedAxisPath)}"));
            assemblyOutcome = ChampionLoop.Run(
                dataRoot,
                space,
                assembly,
                request.FitSet,
                request.SelectSet,
                request.Copies,
                request.Landscape,
                request.Profile,
                request.Threads,
                request.Budget,
                line => Console.WriteLine(line),
                null,
                resolvedAxisPath,
                request.FitOffset,
                request.SelectOffset);
            solvedAssembly = assemblyOutcome.Champion;
            assemblyWon = assemblyOutcome.Trials.Any(trial => trial.Decision == "accepted");
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve assembly done accepted={assemblyOutcome.Trials.Count(trial => trial.Decision == "accepted")} "
                + $"evaluations={assemblyOutcome.Evaluations} converged={(assemblyOutcome.Converged ? "yes" : "no")} "
                + $"hash={solvedAssembly.Hash}"));
        }

        // 最后一道读数是**合并后**的：原轴 + 出厂装配 对 解出来的轴 + 解出来的装配。
        // 它只报告，不回灌——`--verify` 那一集永远不参与选优。
        AxisEval? verify = null;
        if (request.VerifySet is { } verifySet)
        {
            verify = AxisEvaluator.Evaluate(
                dataRoot, verifySet, request.Copies, axisPath, resolvedAxisPath, assembly,
                request.Profile, request.Threads, candidateAssembly: solvedAssembly, partyFollowsAxis: request.PartyFollowsAxis);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"solve verify set={verifySet} median={verify.PotencyDelta.Median / 1000d:+0.000;-0.000}% "
                + $"p={verify.PotencyDelta.SignTestPValue:0.####} pos={verify.PotencyDelta.Positive} neg={verify.PotencyDelta.Negative} "
                + $"ratioMedian={verify.RatioDelta.Median / 1000d:+0.000;-0.000}% decisionChanges={verify.DecisionChanges}"));
        }

        string? written = null;
        var adopted = windowsWon || assemblyWon;
        if (adopted)
        {
            written = WriteResponse(request, axisId, schedule, chosenPlan, solvedAssembly);
            Console.WriteLine($"solve response out={RepositoryPath.Display(written)}");
        }

        WriteLog(request, axisId, axisPath, trials, best, select, verify, solvedAssembly);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"solve done axis={axisId} windows={(windowsWon ? "solved" : "kept")} "
            + $"assembly={(assemblyWon ? "solved" : "default")} written={(written is null ? "no" : "yes")} "
            + $"trials={trials.Count}"));
        return 0;
    }

    /// <summary>写应对轴（`bard-response-v1`）：窗位取候选冠军，其余取这次解出来的装配。</summary>
    private static string WriteResponse(
        Request request,
        string axisId,
        FightSchedule schedule,
        WindowPlan plan,
        PolicyAssembly assembly)
    {
        var outPath = request.OutPath ?? Path.Combine(DefaultOutDirectory, axisId + ".json");
        var resolved = RepositoryPath.Resolve(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(resolved)!);

        var schedulePlan = assembly.Plan;
        var parameters = assembly.Parameters;
        var builder = new StringBuilder();
        using (var stream = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", BardResponseReader.SchemaVersion);
                writer.WriteString("fightId", axisId);
                writer.WriteString("scheduleHash", BardResponseHash.Of(schedule.Timeline));
                writer.WriteNumber("lengthMs", schedule.LengthMs);

                writer.WriteStartArray("burstWindows");
                foreach (var window in plan.Windows)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("startMs", window.StartMs);
                    writer.WriteNumber("endMs", window.EndMs);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();

                writer.WriteStartArray("songAxis");
                foreach (var step in schedulePlan.SongAxis)
                {
                    writer.WriteStartObject();
                    writer.WriteString("song", SongNameOf((BardAction)step.ActionId));
                    writer.WriteNumber("cutLeadMs", step.CutLeadMs);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();

                writer.WriteStartArray("burstHead");
                foreach (var step in schedulePlan.BurstHead)
                {
                    writer.WriteStartObject();
                    writer.WriteString("action", ActionNameOf((BardAction)step.ActionId));
                    writer.WriteNumber("gcdOffset", step.GcdOffset);
                    if (step.GcdOffsetWhenHeadUnweavable is { } fallback)
                        writer.WriteNumber("gcdOffsetWhenHeadUnweavable", fallback);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();

                if (schedulePlan.ApexHold is { } apex)
                {
                    writer.WriteStartObject("apexHold");
                    writer.WriteNumber("ragingRemainingAtLeastMs", apex.RagingRemainingAtLeastMs);
                    writer.WriteNumber("ragingCooldownBelowMs", apex.RagingCooldownBelowMs);
                    if (apex.RagingRemainingAtLeastMsWhenHeadUnweavable is { } remaining)
                        writer.WriteNumber("ragingRemainingAtLeastMsWhenHeadUnweavable", remaining);
                    if (apex.RagingCooldownBelowMsWhenHeadUnweavable is { } cooldown)
                        writer.WriteNumber("ragingCooldownBelowMsWhenHeadUnweavable", cooldown);
                    writer.WriteEndObject();
                }
                else
                {
                    writer.WriteNull("apexHold");
                }

                writer.WriteStartArray("burstHeadHold");
                foreach (var hold in schedulePlan.BurstHeadHold)
                    writer.WriteNumberValue(hold.ActionId);
                writer.WriteEndArray();

                writer.WriteStartArray("dotPhaseBlacklist");
                writer.WriteEndArray();

                writer.WriteStartObject("parameters");
                writer.WriteNumber("songCutWeaveLeadMs", parameters.SongCutWeaveLeadMs);
                writer.WriteNumber("burstStepSkipGraceMs", parameters.BurstStepSkipGraceMs);
                writer.WriteEndObject();

                writer.WriteStartObject("solver");
                writer.WriteString("name", SolverName);
                writer.WriteString("generatedOn", request.GeneratedOn);
                writer.WriteNumber("budget", request.Budget);
                writer.WriteString("fitSet", request.FitSet);
                writer.WriteString("selectSet", request.SelectSet);
                writer.WriteString("verifySet", request.VerifySet ?? string.Empty);
                writer.WriteEndObject();

                writer.WriteEndObject();
            }

            builder.Append(Encoding.UTF8.GetString(stream.ToArray()));
        }

        File.WriteAllText(resolved, builder.ToString() + Environment.NewLine);
        return resolved;
    }

    private static string SongNameOf(BardAction song) => song switch
    {
        BardAction.WanderersMinuet => "wanderers-minuet",
        BardAction.MagesBallad => "mages-ballad",
        BardAction.ArmysPaeon => "armys-paeon",
        _ => throw new InvalidDataException($"song {song} has no response name."),
    };

    private static string ActionNameOf(BardAction action) => action switch
    {
        BardAction.RagingStrikes => "raging-strikes",
        BardAction.BattleVoice => "battle-voice",
        BardAction.RadiantFinale => "radiant-finale",
        BardAction.Barrage => "barrage",
        _ => throw new InvalidDataException($"action {action} has no response name."),
    };

    private static void WriteLog(
        Request request,
        string axisId,
        string axisPath,
        IReadOnlyList<Trial> trials,
        Trial? champion,
        AxisEval? select,
        AxisEval? verify,
        PolicyAssembly? assembly = null)
    {
        var path = RepositoryPath.Resolve(
            request.LogPath ?? string.Create(CultureInfo.InvariantCulture, $"{DefaultLogPrefix}-{axisId}.jsonl"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var builder = new StringBuilder();
        foreach (var trial in trials)
        {
            builder.Append(JsonSerializer.Serialize(new
            {
                kind = "trial",
                generatedOn = request.GeneratedOn,
                shiftMs = trial.Plan.ShiftMs,
                cycleMs = trial.Plan.CycleMs,
                windows = trial.Plan.Windows.Select(window => new { startMs = window.StartMs, endMs = window.EndMs }).ToArray(),
                fitMedian = Number(trial.Fit.PotencyDelta.Median),
                fitPValue = Number(trial.Fit.PotencyDelta.SignTestPValue),
                fitPositive = trial.Fit.PotencyDelta.Positive,
                fitNegative = trial.Fit.PotencyDelta.Negative,
                fitRatioMedian = Number(trial.Fit.RatioDelta.Median),
                decisionChanges = trial.Fit.DecisionChanges,
                gate = trial.PassedFit ? "fit-ok" : "reject",
            })).Append('\n');
        }

        builder.Append(JsonSerializer.Serialize(new
        {
            kind = "summary",
            generatedOn = request.GeneratedOn,
            solver = SolverName,
            axis = axisId,
            axisFile = RepositoryPath.Display(axisPath),
            fitSet = request.FitSet,
            selectSet = request.SelectSet,
            copies = request.Copies,
            threads = request.Threads,
            budget = request.Budget,
            trials = trials.Count,
            champion = champion is null ? null : new { shiftMs = champion.Plan.ShiftMs, cycleMs = champion.Plan.CycleMs },
            select = select is null ? null : Summary(select),
            verify = verify is null ? null : Summary(verify),
            assembly = assembly is null ? null : new { hash = assembly.Hash, plan = assembly.Describe() },
        })).Append('\n');

        File.WriteAllText(path, builder.ToString());
    }

    private static object Summary(AxisEval eval) => new
    {
        set = eval.Set,
        count = eval.PotencyDelta.Count,
        median = Number(eval.PotencyDelta.Median),
        p = Number(eval.PotencyDelta.SignTestPValue),
        positive = eval.PotencyDelta.Positive,
        negative = eval.PotencyDelta.Negative,
        ratioMedian = Number(eval.RatioDelta.Median),
        decisionChanges = eval.DecisionChanges,
    };

    /// <summary>NaN 不能进 JSON；写成 null，让"没跑到这一步"与"读数是 0"区分开。</summary>
    private static double? Number(double? value) =>
        value is { } number && !double.IsNaN(number) && !double.IsInfinity(number) ? number : null;

    private sealed record Trial(WindowPlan Plan, string CandidatePath, AxisEval Fit, bool PassedFit);

    private sealed record Request(
        string AxisId,
        string? AxisFile,
        string GeneratedOn,
        string FitSet,
        string SelectSet,
        string? VerifySet,
        int Copies,
        int Threads,
        int Budget,
        IReadOnlyList<long> Shifts,
        IReadOnlyList<long> Cycles,
        string? OutPath,
        string? LogPath,
        BardConstraintProfile Profile,
        string SpacePath,
        bool SolveAssembly,
        bool PartyFollowsAxis,
        int FitOffset,
        int SelectOffset)
    {
        private const string DefaultSpacePath = "acr/config/search-space.json";

        /// <summary>副本环境；默认 <c>auto</c>（与 <c>search run</c> 同口径）。</summary>
        public string Landscape { get; init; } = "auto";

        private static readonly long[] DefaultShifts = [0, 5_000, 10_000, 15_000, 20_000];
        private static readonly long[] DefaultCycles = [115_000, 120_000, 125_000];

        public static Request Parse(string[] args)
        {
            string? axis = null;
            string? axisFile = null;
            string? generatedOn = null;
            string? verify = null;
            string? outPath = null;
            string? logPath = null;
            var fit = ScenarioConstants.TrainSets[0];
            var select = ScenarioConstants.TrainSets[1];
            var selectGiven = false;
            var fitOffset = 0;
            var selectOffset = -1;
            var copies = 10;
            var threads = 8;
            var budget = 12;
            var shifts = (IReadOnlyList<long>)DefaultShifts;
            var cycles = (IReadOnlyList<long>)DefaultCycles;
            var profile = BardConstraintProfile.Default;
            var spacePath = DefaultSpacePath;
            var solveAssembly = true;
            var partyFollowsAxis = false;

            foreach (var arg in args)
            {
                if (TryValue(arg, "--axis", out var axisValue))
                    axis = axisValue;
                else if (TryValue(arg, "--axis-file", out var axisFileValue))
                    axisFile = axisFileValue;
                else if (TryValue(arg, "--generated-on", out var generatedValue))
                    generatedOn = generatedValue;
                else if (TryValue(arg, "--fit", out var fitValue))
                    fit = fitValue;
                else if (TryValue(arg, "--select", out var selectValue))
                {
                    select = selectValue;
                    selectGiven = true;
                }
                else if (TryValue(arg, "--fit-offset", out var fitOffsetValue))
                    fitOffset = ParseInt(fitOffsetValue, "--fit-offset");
                else if (TryValue(arg, "--select-offset", out var selectOffsetValue))
                    selectOffset = ParseInt(selectOffsetValue, "--select-offset");
                else if (TryValue(arg, "--verify", out var verifyValue))
                    verify = verifyValue;
                else if (TryValue(arg, "--copies", out var copiesValue))
                    copies = ParseInt(copiesValue, "--copies");
                else if (TryValue(arg, "--threads", out var threadsValue))
                    threads = ParseInt(threadsValue, "--threads");
                else if (TryValue(arg, "--budget", out var budgetValue))
                    budget = ParseInt(budgetValue, "--budget");
                else if (TryValue(arg, "--shifts", out var shiftsValue))
                    shifts = ParseLongs(shiftsValue, "--shifts");
                else if (TryValue(arg, "--cycles", out var cyclesValue))
                    cycles = ParseLongs(cyclesValue, "--cycles");
                else if (TryValue(arg, "--out", out var outValue))
                    outPath = outValue;
                else if (TryValue(arg, "--log", out var logValue))
                    logPath = logValue;
                else if (TryValue(arg, "--party", out var partyValue))
                {
                    partyFollowsAxis = partyValue switch
                    {
                        "follow" => true,
                        "default" => false,
                        _ => throw new ArgumentException($"--party expects 'default' or 'follow' (got '{partyValue}')."),
                    };
                }
                else if (TryValue(arg, "--space", out var spaceValue))
                    spacePath = spaceValue;
                else if (string.Equals(arg, "--solve-assembly", StringComparison.Ordinal))
                    solveAssembly = true;
                else if (string.Equals(arg, "--no-solve-assembly", StringComparison.Ordinal))
                    solveAssembly = false;
                else if (TryValue(arg, "--constraint-profile", out var profileValue))
                {
                    if (!BardConstraintProfile.TryParse(profileValue, out profile))
                        throw new ArgumentException($"--constraint-profile '{profileValue}' is not a known profile.");
                }
                else
                    throw new ArgumentException($"unknown option '{arg}' for 'solve response'.");
            }

            if (axis is null && axisFile is null)
                throw new ArgumentException("--axis=<schedule-id> or --axis-file=<path> is required.");
            if (string.IsNullOrWhiteSpace(generatedOn))
                throw new ArgumentException("--generated-on=<yyyy-mm-dd> is required (no wall clock in the output).");
            if (copies < 1)
                throw new ArgumentException("--copies must be at least 1.");
            if (threads < 1)
                throw new ArgumentException("--threads must be at least 1.");
            if (budget < 1)
                throw new ArgumentException("--budget must be at least 1.");
            if (shifts.Count == 0 || cycles.Count == 0)
                throw new ArgumentException("--shifts/--cycles must list at least one value.");
            if (fitOffset < 0)
                throw new ArgumentException("--fit-offset must be at least 0.");

            // 没给 --select 时按**副本切分**开第二道闸：fit 看第 0..copies-1 份，select 看接着的 copies 份。
            // 这是 R3.4 的落点——每集只带一条轴，跨集换轴等于换世界，所以第二道闸只能靠"同一份轴的另外几份副本"。
            if (!selectGiven)
            {
                select = fit;
                selectOffset = fitOffset + copies;
            }
            else if (selectOffset < 0)
            {
                selectOffset = 0;
            }

            if (selectOffset < 0)
                throw new ArgumentException("--select-offset must be at least 0.");
            if (string.Equals(select, fit, StringComparison.Ordinal)
                && fitOffset < selectOffset + copies
                && selectOffset < fitOffset + copies)
            {
                throw new ArgumentException(
                    $"--fit-offset {fitOffset} and --select-offset {selectOffset} overlap on set '{fit}'; the two gates must read different replicas.");
            }

            GuardSet(fit, "--fit");
            GuardSet(select, "--select");
            if (verify is not null)
            {
                if (string.Equals(verify, fit, StringComparison.Ordinal) || string.Equals(verify, select, StringComparison.Ordinal))
                    throw new ArgumentException($"--verify={verify} must be a set neither --fit nor --select reads.");
                if (!ScenarioConstants.SolvableSets.Contains(verify, StringComparer.Ordinal)
                    && !string.Equals(verify, ScenarioConstants.HeldOutSet, StringComparison.Ordinal))
                    throw new ArgumentException($"--verify={verify} is not a known dev set.");
            }

            return new Request(
                axis ?? Path.GetFileNameWithoutExtension(axisFile!), axisFile, generatedOn, fit, select, verify,
                copies, threads, budget, shifts, cycles, outPath, logPath, profile, spacePath, solveAssembly,
                partyFollowsAxis, fitOffset, selectOffset);
        }

        private static void GuardSet(string set, string option)
        {
            if (string.Equals(set, ScenarioConstants.HeldOutSet, StringComparison.Ordinal)
                || set.StartsWith("heldout", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"{option}={set} is a held-out set: the solver must never look at it.");
            }

            if (!ScenarioConstants.SolvableSets.Contains(set, StringComparer.Ordinal))
                throw new ArgumentException($"{option}={set} is not a training set ({string.Join(", ", ScenarioConstants.SolvableSets)}).");
        }

        private static bool TryValue(string arg, string name, out string value)
        {
            var prefix = name + "=";
            if (!arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = string.Empty;
                return false;
            }

            value = arg[prefix.Length..].Trim();
            if (value.Length == 0)
                throw new ArgumentException($"{name} expects a value.");
            return true;
        }

        private static int ParseInt(string text, string name) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new ArgumentException($"{name} expects an integer (got '{text}').");

        private static IReadOnlyList<long> ParseLongs(string text, string name)
        {
            var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var values = new long[parts.Length];
            for (var index = 0; index < parts.Length; index++)
            {
                if (!long.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[index]))
                    throw new ArgumentException($"{name} expects comma-separated integers (got '{text}').");
            }

            return values;
        }
    }
}

/// <summary>把一份副本轴的爆发窗换掉：写一对文件（schema 3 的副本轴 + 同目录 <c>responses/</c> 里的应对轴）。</summary>
/// <remarks>
/// 副本轴只管 Boss/怪物的事实，窗口是角色行为，住在应对轴里（见 <c>docs/contracts/fight-schedule.md</c>）。
/// 所以候选轴不是一个文件而是一对：轴文件与源轴逐字节同源（只把 schemaVersion 提到 3、删掉 <c>burstWindows</c>），
/// 应对轴复制源应对轴的排班字段、只换窗口与新指纹。加载方（<see cref="Scenario.LandscapeSource.FromFile"/>）
/// 本来就按"同目录 responses/&lt;文件名&gt;.json"贴回，所以这条路径不需要额外接线。
/// </remarks>
internal static class AxisFileWriter
{
    /// <summary>读 <paramref name="sourcePath"/> 与它的应对轴，写出候选轴 + 候选应对轴。</summary>
    /// <param name="sourcePath">原轴文件。</param>
    /// <param name="destinationPath">候选轴文件（应对轴写到它的 <c>responses/</c> 兄弟目录）。</param>
    /// <param name="windows">新的爆发窗。</param>
    public static void Write(string sourcePath, string destinationPath, IReadOnlyList<TimelineBurstWindow> windows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(windows);

        var text = File.ReadAllText(sourcePath);
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];
        var root = JsonNode.Parse(text) as JsonObject
            ?? throw new InvalidDataException($"axis file '{sourcePath}' is not a JSON object.");
        var schedule = root["schedule"] as JsonObject
            ?? throw new InvalidDataException($"axis file '{sourcePath}' has no 'schedule' object.");

        // 副本轴：schema 3，且不再携带爆发窗。
        root["schemaVersion"] = FightScheduleFile.CurrentSchemaVersion;
        schedule.Remove("burstWindows");

        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(destinationPath, root.ToJsonString(IndentedJson));

        // 应对轴：复制源应对轴的排班字段，只换窗口与被绑定的副本轴指纹。
        var shippedResponsePath = FightScheduleFile.ResponsePath(sourcePath);
        if (!File.Exists(shippedResponsePath))
            throw new InvalidDataException(
                $"axis file '{sourcePath}' has no response axis at '{shippedResponsePath}'; "
                + "a burst window candidate needs the shipped response to copy its schedule fields from.");
        var responseText = File.ReadAllText(shippedResponsePath);
        if (responseText.Length > 0 && responseText[0] == '\uFEFF')
            responseText = responseText[1..];
        var response = JsonNode.Parse(responseText) as JsonObject
            ?? throw new InvalidDataException($"response axis '{shippedResponsePath}' is not a JSON object.");

        var parsed = FightScheduleFile.Parse(File.ReadAllText(destinationPath), destinationPath);
        response["scheduleHash"] = BardResponseHash.Of(parsed.Schedule.Timeline);
        response["burstWindows"] = BuildWindows(windows);

        var responsePath = FightScheduleFile.ResponsePath(destinationPath);
        var responseDirectory = Path.GetDirectoryName(Path.GetFullPath(responsePath));
        if (!string.IsNullOrEmpty(responseDirectory))
            Directory.CreateDirectory(responseDirectory);
        File.WriteAllText(responsePath, response.ToJsonString(IndentedJson));
    }

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>应对轴的窗口只有区间：`mode` 属于副本轴时代，契约里没有这个字段。</summary>
    private static JsonArray BuildWindows(IReadOnlyList<TimelineBurstWindow> windows)
    {
        var array = new JsonArray();
        foreach (var window in windows)
        {
            array.Add(new JsonObject
            {
                ["startMs"] = window.StartMs,
                ["endMs"] = window.EndMs,
            });
        }

        return array;
    }
}
