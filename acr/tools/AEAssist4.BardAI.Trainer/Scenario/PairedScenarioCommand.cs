using System.Globalization;
using System.Text.Json;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// `eval scenario` 的**配对**口径：同一批 parse 上分别跑基线与候选，逐 parse 取 Δ_i = 候选 − 基线。
///
/// <para>
/// 为什么要配对：场景是确定性的，同一副本重跑逐位相同（测量噪声精确为 0），但**副本之间**的离散很大
/// （单副本读数对 20 副本中位的偏差 p50 0.54% / 1.70% / 1.27%，20 副本中位的 90% 半宽
/// 0.38% / 1.34% / 0.91%）。所以"两次独立运行的比值之差"里绝大部分是"换了一批副本"，不是改动本身；
/// 同 parse 相减才能把那一项方差消掉，剩下的 Δ 才是效应。`0.3%` 因此只是**效应量下限**，
/// 不是判决线——判决看 median Δ、两侧符号的一致性（k/n）与符号检验。
/// </para>
/// <para>
/// 三条硬约束：<br/>
/// ① **两侧只差被判定的那一项**：装配指纹（<see cref="PolicyAssembly.Hash"/>）相同就直接退出 2，
/// 因为"其实没换"比"没测出"更危险——它会产出一张全零的 Δ 表，看着像"无效应"。<br/>
/// ② **同一 parse、同一尺子**：两侧用同一个 parse 对象与同一个 <see cref="ScenarioLandscape"/>，
/// 参考侧威力必须逐位相等，否则说明分母被换过，整轮作废。<br/>
/// ③ **一次跑完三集**：表按集给出，另有三集合计的 `all` 行；每行都带符号检验与极值。
/// </para>
/// <para>
/// 用法：
/// <code>
/// eval scenario --paired=base.json,cand.json [--sets=…] [--copies=20] [--landscape=auto] [--window=170000]
/// eval scenario --paired=base.json        # 候选 = 当前出厂装配
/// eval scenario --baseline=report.json    # 从一份 scenario-v1 报告反推基线
/// eval scenario --snapshot-out=base.json  # 先导出当前装配，手改后再拿它配对
/// </code>
/// 退出码：参数错误 / 数据缺失 / 两侧指纹相同 → 2；否则 0。
/// </para>
/// </summary>
internal static class PairedScenarioCommand
{
    /// <summary>配对报告默认落点。</summary>
    public const string DefaultOutputPath = "artifacts/reports/scenario/paired-report.json";

    /// <summary>
    /// 准备阶段：导出快照，或把两侧装配读出来并做指纹守卫。**不碰世界与数据**，
    /// 所以守卫类错误（两侧同指纹、快照读不动）在加载任何 parse 之前就能报出来。
    /// </summary>
    /// <param name="request">命令行开关。</param>
    public static PairedPlan Prepare(PairedRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();

        var outputPath = request.OutputPath ?? DefaultOutputPath;
        if (request.SnapshotPath is { } snapshotPath)
        {
            var assembly = PolicyAssembly.Default;
            var written = PolicySnapshot.Write(assembly, snapshotPath);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"paired snapshot out={RepositoryPath.Display(written)} {assembly.Describe()}"));
            return new PairedPlan(true, assembly, assembly, outputPath, request.AllowSame);
        }

        var baseline = request.BaselinePath is { } baselinePath ? PolicySnapshot.Load(baselinePath) : PolicyAssembly.Default;
        var candidate = request.CandidatePath is { } candidatePath ? PolicySnapshot.Load(candidatePath) : PolicyAssembly.Default;
        if (string.Equals(baseline.Hash, candidate.Hash, StringComparison.Ordinal) && !request.AllowSame)
        {
            throw new InvalidDataException(
                $"--paired: both sides carry the same assembly fingerprint ({baseline.Hash}): "
                + "the one item under test was not actually swapped. "
                + "Pass --paired-allow-same only to self-check determinism.");
        }

        return new PairedPlan(false, baseline, candidate, outputPath, request.AllowSame);
    }

    /// <summary>
    /// 跑配对：逐集逐 parse 两侧各跑一次，汇总 Δ、印表、写 JSON。
    /// </summary>
    /// <param name="plan">准备阶段的产物。</param>
    /// <param name="sets">集名（顺序即报告顺序）。</param>
    /// <param name="copies">每集取前几个副本。</param>
    /// <param name="sources">集 → 尺子（与单侧读数共用同一份解析结果）。</param>
    /// <param name="profile">约束档。</param>
    /// <param name="windowMs">窗口；null = 整场。</param>
    /// <param name="stepMs">步长；null = 生产口径（<see cref="ScenarioConstants.StepMs"/>）。两臂共用同一个步长。</param>
    public static int Execute(
        PairedPlan plan,
        string[] sets,
        int copies,
        IReadOnlyDictionary<string, LandscapeSource> sources,
        BardConstraintProfile profile,
        long? windowMs,
        int? stepMs = null,
        int threads = 1)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(sources);

        var outPath = RepositoryPath.Resolve(plan.OutputPath);
        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);

            var setRows = new List<PairedSetRow>(sets.Length);
            var pooledRows = new List<PairedReplicaRow>();
            foreach (var set in sets)
            {
                var parses = ScenarioEvalCommand.LoadParses(dataRoot, set);
                if (parses.Count == 0)
                {
                    Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                    return 2;
                }

                var source = sources[set];
                var freeScale = ScenarioLandscape.Free();
                var taken = parses.Take(copies).ToList();
                // 配对的两臂仍是"同一 parse 上先后跑"：它们共用同一份 parse 对象（`Bind` 会就地回填落点），
                // 并行只发生在 parse 与 parse 之间。行按下标写回，汇总顺序与串行逐位相同。
                var rows = new List<PairedReplicaRow>(taken.Count);
                var computed = ReplicaReplay.Run(taken.Count, threads, index =>
                {
                    var parse = taken[index];
                    var scale = source.Schedule is null
                        ? freeScale
                        : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);
                    var baseline = RunOne(parse, set, scale, plan.Baseline, profile, windowMs, stepMs);
                    var candidate = RunOne(parse, set, scale, plan.Candidate, profile, windowMs, stepMs);
                    return Compare(set, parse, baseline, candidate);
                });
                rows.AddRange(computed);

                var row = Summarize(set, copies, source, rows, windowMs);
                setRows.Add(row);
                pooledRows.AddRange(rows);
                PrintSet(row);
            }

            var allSets = Aggregate("all", sets.Length * copies, pooledRows, windowMs);
            PrintAggregate(allSets);

            var report = new PairedReport(
                Schema: "paired-v1",
                Command: DescribeCommand(plan, sets, copies, sources, profile, windowMs),
                Baseline: AssemblyRow(plan.Baseline),
                Candidate: AssemblyRow(plan.Candidate),
                ConstraintProfile: profile.ToString(),
                WindowMs: windowMs,
                BootstrapSeed: ScenarioConstants.BootstrapSeed,
                BootstrapResamples: ScenarioConstants.BootstrapResamples,
                Sets: setRows,
                AllSets: allSets,
                Notes: Notes(windowMs));

            File.WriteAllText(outPath, JsonSerializer.Serialize(report, ScenarioEvalCommand.JsonOptions));

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"paired baseline={plan.Baseline.Describe()}"));
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"paired candidate={plan.Candidate.Describe()}"));
            Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    /// <summary>两侧各跑一次同一 parse，返回两条读数与候选侧被扣留的条数。</summary>
    internal static ReplicaRun RunOne(
        FflogsReferenceSequence parse,
        string set,
        ScenarioLandscape scale,
        PolicyAssembly assembly,
        BardConstraintProfile profile,
        long? windowMs,
        int? stepMs = null,
        SimulatedPartySpec? party = null)
    {
        PairedHoldPolicy? hold = null;
        Func<RoutineHost, IPolicyProvider>? factory = null;
        if (assembly.Hold.IsActive)
        {
            factory = host =>
            {
                hold = new PairedHoldPolicy(host.Policy, host.Scheduler, host.Plan.BurstHead.Count, assembly.Hold);
                return hold;
            };
        }

        var reading = ScenarioRunner.Run(
            parse,
            set,
            landscape: scale,
            constraintProfile: profile,
            windowMs: windowMs,
            plan: assembly.Plan,
            parameters: assembly.Parameters,
            policyFactory: factory,
            stepMs: stepMs,
            party: party);
        return new ReplicaRun(reading, hold?.Removed ?? 0);
    }

    /// <summary>把两侧读数配对成一行；参考侧不一致就抛（配对前提破了，不许静默出数）。</summary>
    private static PairedReplicaRow Compare(string set, FflogsReferenceSequence parse, ReplicaRun baseline, ReplicaRun candidate)
    {
        var left = baseline.Reading;
        var right = candidate.Reading;

        string? error = null;
        if (left.Error is not null || right.Error is not null)
        {
            error = $"baseline={left.Error ?? "ok"} candidate={right.Error ?? "ok"}";
        }
        else
        {
            if (left.ReferencePotency != right.ReferencePotency)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: the reference side differs between the two runs "
                    + $"({left.ReferencePotency:0.###} vs {right.ReferencePotency:0.###}); the pair is not the same fight."));
            }

            if (left.DurationMs != right.DurationMs)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: replay lengths differ ({left.DurationMs} vs {right.DurationMs} ms); "
                    + $"the pair did not run the same fight."));
            }
        }

        return new PairedReplicaRow(
            set,
            parse.Rank,
            left.Ratio,
            right.Ratio,
            right.Ratio - left.Ratio,
            left.PolicyPotency,
            right.PolicyPotency,
            right.PolicyPotency - left.PolicyPotency,
            left.WindowRatio,
            right.WindowRatio,
            Both(left.WindowRatio, right.WindowRatio),
            left.PolicyWindowPotency,
            right.PolicyWindowPotency,
            Both(left.PolicyWindowPotency, right.PolicyWindowPotency),
            left.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
            right.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
            candidate.HoldRemovals,
            error)
        {
            // C（尺子归因）：逐动作/逐窗相减，只读诊断；缺一侧整账不可读时不补 0。
            Attribution = PolicyAttribution.Compare(left.Attribution, right.Attribution),
        };
    }

    /// <summary>两侧都有的读数才相减：缺一侧就返回 null，不补 0。</summary>
    private static double? Both(double? left, double? right) =>
        left is { } a && right is { } b ? b - a : null;

    /// <summary>一集的 Δ 摘要。</summary>
    private static PairedSetRow Summarize(
        string set,
        int copies,
        LandscapeSource source,
        IReadOnlyList<PairedReplicaRow> rows,
        long? windowMs)
    {
        var valid = rows.Where(row => row.Error is null).ToList();
        return new PairedSetRow(
            set,
            copies,
            valid.Count,
            source.Name,
            source.AxisFile,
            source.Hash,
            PairedDelta.Of(valid.Select(row => row.DeltaRatio).ToList()),
            PairedDelta.Of(valid.Select(row => row.DeltaPotency).ToList()),
            windowMs is null ? null : PairedDelta.Of(Deltas(valid, row => row.DeltaWindowRatio)),
            windowMs is null ? null : PairedDelta.Of(Deltas(valid, row => row.DeltaWindowPotency)),
            valid.Count(row => !string.Equals(row.BaselineDecisionHash, row.CandidateDecisionHash, StringComparison.Ordinal)),
            MedianOf(valid.Select(row => row.BaselineRatio)),
            MedianOf(valid.Select(row => row.CandidateRatio)),
            MedianOf(valid.Select(row => row.BaselineWindowRatio)),
            MedianOf(valid.Select(row => row.CandidateWindowRatio)),
            rows);
    }

    /// <summary>三集合计（不带逐 parse 行）。</summary>
    private static PairedAggregateRow Aggregate(string set, int copies, IReadOnlyList<PairedReplicaRow> rows, long? windowMs)
    {
        var valid = rows.Where(row => row.Error is null).ToList();
        return new PairedAggregateRow(
            set,
            copies,
            valid.Count,
            PairedDelta.Of(valid.Select(row => row.DeltaRatio).ToList()),
            PairedDelta.Of(valid.Select(row => row.DeltaPotency).ToList()),
            windowMs is null ? null : PairedDelta.Of(Deltas(valid, row => row.DeltaWindowRatio)),
            windowMs is null ? null : PairedDelta.Of(Deltas(valid, row => row.DeltaWindowPotency)),
            valid.Count(row => !string.Equals(row.BaselineDecisionHash, row.CandidateDecisionHash, StringComparison.Ordinal)));
    }

    /// <summary>取非空的可空 Δ 列。</summary>
    private static List<double> Deltas(IReadOnlyList<PairedReplicaRow> rows, Func<PairedReplicaRow, double?> select)
    {
        var values = new List<double>(rows.Count);
        foreach (var row in rows)
        {
            if (select(row) is { } value)
                values.Add(value);
        }

        return values;
    }

    /// <summary>非空列的中位（空表返回 NaN，不补 0）。</summary>
    private static double MedianOf(IEnumerable<double> values) => MedianOf(values.Select(value => (double?)value));

    /// <summary>可空列的中位（空表返回 NaN，不补 0）。</summary>
    private static double MedianOf(IEnumerable<double?> values)
    {
        var sorted = values.Where(value => value is not null).Select(value => value!.Value).OrderBy(value => value).ToArray();
        if (sorted.Length == 0)
            return double.NaN;
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2d;
    }

    /// <summary>控制台：一集的尺子与两侧中位。</summary>
    private static void PrintSet(PairedSetRow row)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"paired set={row.Set} copies={row.Copies} reported={row.Reported} landscape={row.Landscape} "
            + $"axis={(row.AxisFile is null ? "-" : Path.GetFileName(row.AxisFile))} sha256={Short(row.AxisHash)} "
            + $"decisionDiffered={row.DecisionDiffered}/{row.Reported} "
            + $"baselineMedian={Number(row.BaselineRatioMedian)} candidateMedian={Number(row.CandidateRatioMedian)} "
            + $"baselineWindowMedian={Number(row.BaselineWindowRatioMedian)} "
            + $"candidateWindowMedian={Number(row.CandidateWindowRatioMedian)}"));
        PrintDelta(row.Set, "ratio", row.Ratio);
        PrintDelta(row.Set, "potency", row.Potency);
        if (row.WindowRatio is { } windowRatio)
            PrintDelta(row.Set, "window-ratio", windowRatio);
        if (row.WindowPotency is { } windowPotency)
            PrintDelta(row.Set, "window-potency", windowPotency);
        foreach (var replica in row.Replicas)
        {
            var suffix = replica.Error is null ? string.Empty : $" error={replica.Error}";
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"paired row set={replica.Set} rank={replica.Rank} "
                + $"dRatio={Number(replica.DeltaRatio)} dPotency={Number(replica.DeltaPotency)} "
                + $"dWindowRatio={Number(replica.DeltaWindowRatio)} dWindowPotency={Number(replica.DeltaWindowPotency)} "
                + $"differs={(string.Equals(replica.BaselineDecisionHash, replica.CandidateDecisionHash, StringComparison.Ordinal) ? "false" : "true")} "
                + $"holdRemoved={replica.HoldRemovals}{suffix}"));
        }
    }

    /// <summary>控制台：三集合计。</summary>
    private static void PrintAggregate(PairedAggregateRow row)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"paired set={row.Set} copies={row.Copies} reported={row.Reported} "
            + $"decisionDiffered={row.DecisionDiffered}/{row.Reported}"));
        PrintDelta(row.Set, "ratio", row.Ratio);
        PrintDelta(row.Set, "potency", row.Potency);
        if (row.WindowRatio is { } windowRatio)
            PrintDelta(row.Set, "window-ratio", windowRatio);
        if (row.WindowPotency is { } windowPotency)
            PrintDelta(row.Set, "window-potency", windowPotency);
    }

    /// <summary>控制台：一行一个指标的 Δ 摘要。</summary>
    private static void PrintDelta(string set, string metric, PairedDelta delta)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"paired delta set={set} metric={metric} n={delta.Count} "
            + $"median={Number(delta.Median)} mean={Number(delta.Mean)} "
            + $"min={Number(delta.Min)} max={Number(delta.Max)} "
            + $"pos={delta.Positive} neg={delta.Negative} zero={delta.Zero} "
            + $"signP={Number(delta.SignTestPValue)} "
            + $"median90=({Number(delta.MedianLower90)},{Number(delta.MedianUpper90)}) "
            + $"mean95=({Number(delta.MeanLower95)},{Number(delta.MeanUpper95)})"));
    }

    /// <summary>装配 → 报告行。</summary>
    private static PairedAssemblyRow AssemblyRow(PolicyAssembly assembly) => new(
        assembly.Label,
        assembly.Hash,
        assembly.ScheduleHash,
        assembly.Parameters.SongCutWeaveLeadMs,
        assembly.Parameters.BurstStepSkipGraceMs,
        assembly.Hold.IsActive
            ? [.. assembly.Hold.Actions.Select(actionId => string.Create(
                CultureInfo.InvariantCulture,
                $"{actionId}/{(assembly.Hold.Mode == HoldMode.Always ? "always" : "burst-head")}"))]
            : []);

    /// <summary>重建这次配对所需的命令行（报告要能自己说清自己是怎么跑出来的）。</summary>
    private static string DescribeCommand(
        PairedPlan plan,
        string[] sets,
        int copies,
        IReadOnlyDictionary<string, LandscapeSource> sources,
        BardConstraintProfile profile,
        long? windowMs)
    {
        // 三集用的轴文件不同时写 auto：每集按 DefaultFightMap 自己推 boss id。
        // 不能写 "mixed"——那只是给人看的展示标签，不是 --landscape 的取值，照抄会 exit 2。
        var landscape = sources.Values.Select(source => source.Name).Distinct().Count() == 1
            ? sources.Values.First().Name
            : "auto";
        var window = windowMs is { } value ? $" --window={value}" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"eval scenario --paired=<baseline>,<candidate> --sets={string.Join(',', sets)} --copies={copies} "
            + $"--landscape={landscape} --constraint-profile={profile}{window} "
            + $" # baseline={plan.Baseline.Hash} candidate={plan.Candidate.Hash}");
    }

    /// <summary>报告里的判据与注意事项（读数离开这句话读不出结论）。</summary>
    private static IReadOnlyList<string> Notes(long? windowMs)
    {
        var notes = new List<string>
        {
            "判据：同一 parse 上两侧各跑一次，Δ_i = 候选 − 基线；跨副本方差在配对后抵消，剩下的才是这一项的效应。",
            "判决看 median Δ、min/max 与符号一致性（k/n 为正）加精确双侧符号检验；零差既不算正也不算负。",
            "非配对的单次读数只作诊断：同副本重跑逐位相同（测量噪声为 0），但单副本与 20 副本中位的偏差 p50 达 0.54/1.70/1.27%，"
            + "20 副本中位的 90% 半宽 0.38/1.34/0.91%，所以任何「两次独立运行的比值之差」都不可靠。",
            "0.3% 只是效应量下限，不是判决线；两侧指纹相同会被拒绝运行——全零的 Δ 表不是「无效应」的证据。",
            "任一侧报错的 parse 不参与统计（reported < copies）；参考侧威力或重放长度不一致时整轮作废。",
            "Replicas[].Attribution 是只读归因（逐动作 / 逐客观时间片），judge=none：只让损失落在哪一格可见，不进 ObjectiveValue、不进四个 Δ 摘要与符号检验、不替代整场 Δ。",
        };
        if (windowMs is { } window)
            notes.Add($"本轮的窗口口径是 [0, {window} ms)，窗口差值另占一行；整场与窗口两组 Δ 不可互相替代。");
        return notes;
    }

    /// <summary>小数打印：NaN 打 "-"（NaN 是"没有这个读数"，不是 0）。</summary>
    private static string Number(double value) =>
        double.IsNaN(value) ? "-" : value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>可空小数打印。</summary>
    private static string Number(double? value) => value is { } number ? Number(number) : "-";

    /// <summary>哈希只打前 8 位（够人比对，不占一行）。</summary>
    private static string Short(string? hash) =>
        hash is null ? "-" : hash.Length <= 8 ? hash : hash[..8];

    /// <summary>一侧的读数 + 扣留计数。</summary>
    internal readonly record struct ReplicaRun(ScenarioReplicaReading Reading, int HoldRemovals);
}
