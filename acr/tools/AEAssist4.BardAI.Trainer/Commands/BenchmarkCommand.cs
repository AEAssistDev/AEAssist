using System.Globalization;
using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-benchmark` 这一域：把国服 FFLogs 的 top-20 参考序列放进同一个模拟世界重放，报
/// simPriced / recordedBase 两种定价口径、逐 parse 的提交计数与 policy 臂的比值。入口是
/// `BenchmarkCommand.FflogsBenchmark`；`RunBenchmarkPolicy` 是它那条「同轴、中位时长」的 AI 臂。
/// </summary>
internal static class BenchmarkCommand
{
    /// <summary>
    /// 与 <see cref="FflogsReplay.RunAligned"/> 选中的那一次运行对应的接受前缀（用于报告里那份派生脚本的说明）。
    /// 对位失败时返回 null（退回未对齐口径，与 RunAligned 的回退一致）。
    /// </summary>
    private static int[]? AcceptedPrefixOf(FflogsReplay.Result row, FflogsReferenceSequence parse)
    {
        var recordedGcdIds = parse.Actions.Where(static action => action.Kind == "gcd").Select(static action => action.Id).ToArray();
        var accepted = row.Trace.Where(static entry => entry.IsGcd).Select(static entry => entry.ActionId).ToArray();
        try
        {
            return AcceptedGcdPrefix.Build(recordedGcdIds, accepted).Prefix;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // objective v2 的北极星读数：把 top-20 参考序列放进同一个模拟世界重放，报原始
    // `TotalPotency`（参考序列是 cast-only 行，不含 damage 事件，伤害读不出来）。同一份轴、同一套管线，
    // 只有"谁做决策"换成了记录序列；再在中位时长上跑一次当前策略，给 AI 的绝对值与比值。
    internal static int FflogsBenchmark(CliOptions options)
    {
        var axis = (options.AxisName ?? "lindwurm").Trim().ToLowerInvariant();
        if (axis.Length == 0)
            throw new ArgumentException("--axis must name a schedule (built-in preset or a Schedules/*.json id).");
        var inputPath = ResolveBenchmarkInput(options.InputPath);
        // boss 轴是数据文件：先注册再 Resolve（与 `CliOptions.Parse` 同一条链）。
        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(axis);
        var parses = FflogsSequenceImporter.ReadSequences(inputPath);
        if (parses.Count == 0)
            throw new ArgumentException($"'{inputPath}' contains no parses to replay.");

        // 显式运气：只作用于重放臂（"这些记录能复现多少"），AI 臂仍用它自己的内置节拍；
        // 报告里分开写，免得把"脚本让重放变好看"误读成"策略变强"。
        // 三种取值：derived（默认，逐 parse 从记录推）/ off（世界内置节拍）/ 显式 JSON 路径。
        var procScriptMode = ProcScriptLoader.ResolveBenchmarkProcScriptMode(options.ProcScriptPath, out var procScriptPath);
        var explicitScript = procScriptMode == BenchmarkProcScriptMode.File
            ? ProcScriptFile.Load(procScriptPath!)
            : null;
        Console.WriteLine($"fflogs-benchmark axis={axis} parses={parses.Count} input={inputPath}");
        Console.WriteLine($"  schedule={schedule.Describe()}");
        switch (procScriptMode)
        {
            case BenchmarkProcScriptMode.Derived:
                // 说大声：诗心这一侧不是从数据读出来的，是按最大值假设的。参考序列是 cast-only 行
                // 只有 casts，没有 applybuff/damage 事件，所以"这一跳到底给没给诗心"不可知；重放因此
                // 把 Pitch Perfect 按最高档计价。报告里这一行是逐字的（`assumption=repertoire:full`）。
                Console.WriteLine(
                    $"  proc-script=derived (default) per parse; assumption={ProcScriptDeriver.RepertoireAssumption}: "
                    + "every DoT tick is scripted to grant 1 Repertoire (maximal). Reference rows carry no buff/damage "
                    + "events, so the true per-tick outcome is unknowable; the replay therefore prices "
                    + "Pitch Perfect at its top tier.");
                break;
            case BenchmarkProcScriptMode.Off:
                Console.WriteLine("  proc-script=off (built-in cadence; P1/pre-script behaviour)");
                break;
            case BenchmarkProcScriptMode.File:
                Console.WriteLine($"  proc-script={Path.GetFileName(procScriptPath!)} grants={explicitScript?.ScriptedGrantCount ?? 0}");
                break;
            case BenchmarkProcScriptMode.Directory:
                Console.WriteLine($"  proc-script-dir={procScriptPath} (per-parse <report>-f<fight>.json; mutually exclusive with derived)");
                break;
        }

        Console.WriteLine(
            "  rank  player                   durMs  gcd ogcd    gcdSub  ogcdSub   sub  del drop skip  simPriced  recordedBase   damage    adpsDmg  fidelity");
        // 两种定价口径并排打。simPriced 是重放世界结算出来的总威力（`aiRatio` 只读这一列）；
        // recordedBase 是记录里的施法序列按技能表基础值逐发相加（参考列，不进任何门/比值）。
        Console.WriteLine(
            "  pricing: simPriced = replay world ledger (Pitch Perfect tiers included); recordedBase = "
            + RecordedCastsBasePotency.BasisDescription);
        var rows = new List<FflogsReplay.Result>(parses.Count);
        var recordedBasePotencies = new List<double>(parses.Count);
        var derivations = new List<ProcScriptDeriver.Derivation?>(parses.Count);
        var derivedGrants = 0;
        var derivedSongs = 0;
        var directoryGrants = 0;
        foreach (var parse in parses)
        {
            // derived 是逐 parse 的：每一条记录有自己的 proc 相位，共用一份脚本等于换了一套运气。
            ProcScriptDeriver.Derivation? derivation = null;
            var script = explicitScript;
            string? directoryScriptName = null;
            if (procScriptMode == BenchmarkProcScriptMode.Directory)
            {
                script = ProcScriptLoader.LoadForParse(procScriptPath!, parse);
                directoryScriptName = ProcScriptFile.FileNameFor(parse.ReportId, parse.FightId);
                directoryGrants += script.ScriptedGrantCount;
            }
            FflogsReplay.Result row;
            if (procScriptMode == BenchmarkProcScriptMode.Derived)
            {
                // 同口径对齐：接受前缀来自世界实际接受的 GCD（最多 3 轮，不降才采用）。
                row = FflogsReplay.RunAligned(parse, schedule, prefix => ProcScriptDeriver.DeriveWithDiagnostics(parse.Actions, prefix));
                derivation = ProcScriptDeriver.DeriveWithDiagnostics(parse.Actions, AcceptedPrefixOf(row, parse));
                script = derivation.Script;
                derivedGrants += derivation.Script.ScriptedGrantCount;
                derivedSongs += derivation.Songs;
            }
            else
            {
                row = FflogsReplay.Run(parse, schedule, script);
            }
            // 记录口径与重放无关：它数的是"记录里打了什么 × 基础表值"，只用来和 simPriced 并排看差在哪。
            var recordedBase = RecordedCastsBasePotency.Total(parse);
            rows.Add(row);
            recordedBasePotencies.Add(recordedBase);
            derivations.Add(derivation);
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,4}  {1,-20} {2,7} {3,4} {4,4} {5,4}/{6,-4} {7,4}/{8,-4} "
                + "{9,5} {10,4} {11,4} {12,4} {13,10:0} {14,12:0} {15,9:0} {16,9:0} {17,8:0.000}",
                row.Rank, row.Player, row.DurationMs, row.GcdCount, row.OgcdCount,
                row.GcdSubmitted, row.GcdTotal, row.OgcdSubmitted, row.OgcdTotal,
                row.Submitted, row.Delayed, row.Dropped, row.Skipped,
                row.TotalPotency, recordedBase, row.TotalDamageDealt, row.ADpsDamage, row.FidelityRatio));
            if (derivation is not null)
            {
                // 逐 parse 逐字带这一行：`script=derived grants=NN songs=N assumption=repertoire:full`。
                Console.WriteLine($"        {derivation.Describe()}");
                if (derivation.DegenerateRefulgent)
                    Console.WriteLine("        degenerate: a recorded Refulgent/Shadowbite is the first GCD (granted at ordinal 1).");
            }
            if (directoryScriptName is not null)
                Console.WriteLine($"        proc-script={directoryScriptName} grants={script!.ScriptedGrantCount}");
        }
        if (procScriptMode == BenchmarkProcScriptMode.Derived)
            Console.WriteLine(
                $"summary: script=derived grants={derivedGrants} songs={derivedSongs} "
                + $"assumption={ProcScriptDeriver.RepertoireAssumption}");
        if (procScriptMode == BenchmarkProcScriptMode.Directory)
            Console.WriteLine(
                $"summary: script-dir={procScriptPath} grants={directoryGrants} "
                + "(one <report>-f<fight>.json per parse)");
        // 读数口径：derived 的鹰眼证据只能来自施法推断（参考序列不含 applybuff 事件），推断误差不可由对齐修正，
        // 所以 derived 读数是下界式的估计，不是保真读数。把这句写进报告，不让读者把它当成全保真。
        if (procScriptMode == BenchmarkProcScriptMode.Derived)
            Console.WriteLine(
                "reading: hawk's-eye evidence is cast-only inference (reference rows carry no applybuff events); "
                + "the replay's proc gate carries an unquantified error band, so read ai ratio as an estimate, not a fidelity reading.");

        var potencies = new List<double>(rows.Count);
        foreach (var row in rows)
            potencies.Add(row.TotalPotency);
        var meanPotency = Stats.Mean(potencies);
        var medianPotency = Stats.Median(potencies);
        var submitted = rows.Sum(static row => row.Submitted);
        var delayed = rows.Sum(static row => row.Delayed);
        var dropped = rows.Sum(static row => row.Dropped);
        var skipped = rows.Sum(static row => row.Skipped);
        // 未轮到的那一档必须进账：没有它，`total − submitted − dropped − skipped` 在实测里
        // 每场剩 38–46 发无处可去，而提交率的分母就成了一个读不出来的数。
        var pending = rows.Sum(static row => row.Pending);
        var totalActions = rows.Sum(static row => row.TotalActions);
        var reconciled = submitted + dropped + skipped + pending == totalActions;
        var submissionRate = totalActions == 0 ? 0d : (double)submitted / totalActions;
        // 两个通道分开报：oGCD 有队头阻塞（记录常落在 GCD 后半段，调度器没给插槽），
        // 与 GCD 通道的可重放性不是同一件事；门的口径只对 GCD。
        var gcdSubmitted = rows.Sum(static row => row.GcdSubmitted);
        var gcdTotal = rows.Sum(static row => row.GcdTotal);
        var ogcdSubmitted = rows.Sum(static row => row.OgcdSubmitted);
        var ogcdTotal = rows.Sum(static row => row.OgcdTotal);
        var gcdSubmissionRate = gcdTotal == 0 ? 0d : (double)gcdSubmitted / gcdTotal;
        var ogcdSubmissionRate = ogcdTotal == 0 ? 0d : (double)ogcdSubmitted / ogcdTotal;
        var replayedDamage = rows.Sum(static row => row.TotalDamageDealt);
        var adpsDamage = rows.Sum(static row => row.ADpsDamage);
        var fidelityRatio = adpsDamage <= 0 ? 0d : replayedDamage / adpsDamage;
        var meanRecordedBase = Stats.Mean(recordedBasePotencies);
        // 丢弃补偿后的参考均值：`dropped + pending` 按"本场平均每发提交威力"补回去。
        // 报它是因为 m2s 的 `R = 1.074` 在补偿后落到 `1.0045`——不报这一列，
        // "AI 打赢了参考"这个读法会被重放损耗偷偷制造出来。
        var compensatedPotencies = new List<double>(rows.Count);
        foreach (var row in rows)
            compensatedPotencies.Add(row.CompensatedPotency);
        var meanCompensatedPotency = Stats.Mean(compensatedPotencies);
        Console.WriteLine(
            $"mean sim-priced potency={meanPotency:0} median={medianPotency:0} submission={submissionRate:P1} "
            + $"({submitted}/{totalActions}; delayed={delayed} dropped={dropped} skipped={skipped} pending={pending})");
        // 重放账必须闭合。 不闭合时提交率是一个分母读不出来的数，任何基于它的比值都不该被引用。
        Console.WriteLine(
            reconciled
                ? $"replay ledger: closed (submitted {submitted} + dropped {dropped} + skipped {skipped} + pending {pending} = {totalActions})"
                : $"replay ledger: NOT closed (submitted {submitted} + dropped {dropped} + skipped {skipped} + pending {pending}"
                  + $" = {submitted + dropped + skipped + pending}, total {totalActions}) -- the submission rate is not readable");
        Console.WriteLine(
            $"drop-compensated potency: mean={meanCompensatedPotency:0} (+{meanCompensatedPotency - meanPotency:0} vs sim-priced;"
            + " dropped and pending refilled at the per-parse mean potency per submitted action)");
        // 两种口径分开写：`aiRatio` 只用 sim-priced。recordedBase 是参考列，任何门/比值都不许读它
        // （完美音调的档位在解析里不可辨，那一列对带档位/多段的动作只按基础值计——拿它做比值等于换了一把尺子）。
        Console.WriteLine(
            $"pricing: sim-priced mean={meanPotency:0} (aiRatio basis) | "
            + $"recorded-base mean={meanRecordedBase:0} ({RecordedCastsBasePotency.BasisDescription})");
        Console.WriteLine(
            $"submission by channel: gcd={gcdSubmissionRate:P1} ({gcdSubmitted}/{gcdTotal}) "
            + $"ogcd={ogcdSubmissionRate:P1} ({ogcdSubmitted}/{ogcdTotal})");
        Console.WriteLine(
            $"fidelity: replayed damage={replayedDamage:0} vs aDPS*duration={adpsDamage:0} ratio={fidelityRatio:0.000} "
            + "(no auto-attack, no external party buffs; GCD base 2500ms vs the parses' ~2470ms)");

        // AI 臂：同一份轴、中位时长、固定起手对照臂（3g100；生产不声明 plan）。
        var policyDurationMs = checked((int)Math.Min(int.MaxValue, FflogsReplay.MedianDurationMs(parses)));
        var policy = RunBenchmarkPolicy(
            schedule, policyDurationMs, options.Episode.SongPlan);
        // 两个比值分开算、分开打：基差比（两把尺子）与 `aiRatio`（同一把尺子上的策略读数）。
        // 装配只在 `PricingReadout.Assemble` 一处：`aiRatio` 的分子/分母就是 policy / sim-priced。
        var pricing = PricingReadout.Assemble(meanPotency, meanRecordedBase, policy.TotalPotency);
        var ratios = pricing.Ratios;
        Console.WriteLine(
            $"policy: duration={policyDurationMs}ms potency={policy.TotalPotency:0} damage={policy.DamageDealt:0} "
            + $"expected={policy.ExpectedDamage:0} gcd={policy.GcdSubmissions} ogcd={policy.OgcdSubmissions} dot={policy.DotUptime:P1}");
        Console.WriteLine(pricing.BasisLine);
        Console.WriteLine(pricing.AiLine);
        if (policy.TotalPotency < meanPotency)
            Console.WriteLine($"  gap: policy -{meanPotency - policy.TotalPotency:0} potency vs the top-20 mean");

        var report = new Dictionary<string, object?>
        {
            ["command"] = "fflogs-benchmark",
            ["axis"] = axis,
            ["input"] = inputPath,
            ["schedule"] = schedule.Describe(),
            ["parses"] = rows.Count,
            ["procScript"] = new Dictionary<string, object?>
            {
                ["mode"] = procScriptMode switch
                {
                    BenchmarkProcScriptMode.Derived => "derived",
                    BenchmarkProcScriptMode.Off => "off",
                    BenchmarkProcScriptMode.Directory => "directory",
                    _ => "file",
                },
                // 诗心口径逐字进报告：`repertoire:full` = 每跳都给的最大值假设（不是读出来的事实）。
                ["assumption"] = procScriptMode == BenchmarkProcScriptMode.Derived
                    ? ProcScriptDeriver.RepertoireAssumption
                    : null,
                ["assumptionLine"] = procScriptMode == BenchmarkProcScriptMode.Derived
                    ? $"script=derived grants={derivedGrants} songs={derivedSongs} "
                      + $"assumption={ProcScriptDeriver.RepertoireAssumption}"
                    : null,
                ["file"] = procScriptMode == BenchmarkProcScriptMode.File ? Path.GetFileName(procScriptPath!) : null,
                ["path"] = procScriptMode == BenchmarkProcScriptMode.File ? procScriptPath : null,
                ["directory"] = procScriptMode == BenchmarkProcScriptMode.Directory ? procScriptPath : null,
                ["scriptedGrants"] = procScriptMode switch
                {
                    BenchmarkProcScriptMode.File => explicitScript?.ScriptedGrantCount ?? 0,
                    BenchmarkProcScriptMode.Directory => directoryGrants,
                    _ => derivedGrants,
                },
                ["songs"] = procScriptMode == BenchmarkProcScriptMode.Derived ? derivedSongs : null,
                // 只作用于重放臂；AI 臂（`policy`）仍是世界的内置节拍。
                ["appliesTo"] = "replay",
            },
            ["pricing"] = new Dictionary<string, object?>
            {
                // 先写清两个口径的分工：`aiRatio` 与任何门只读 sim-priced，recordedBase 是参考列。
                ["simPriced"] = new Dictionary<string, object?>
                {
                    ["mean"] = Stats.Round(meanPotency, 2),
                    ["basis"] = "replay world ledger (Pitch Perfect tiers included)",
                    ["usedBy"] = "aiRatio and every gate",
                },
                ["recordedCastsBase"] = new Dictionary<string, object?>
                {
                    ["mean"] = Stats.Round(meanRecordedBase, 2),
                    ["basis"] = RecordedCastsBasePotency.BasisDescription,
                    ["usedBy"] = "none (reference only); basisRatio reads it, aiRatio does not",
                },
                // 两个比值各一个键：基差比是两把尺子的差，aiRatio 是同一把尺子上的策略读数。
                ["basisRatio"] = Stats.Round(ratios.BasisRatio, 4),
                ["aiRatio"] = Stats.Round(ratios.AiRatio, 4),
            },
            ["top20"] = new Dictionary<string, object?>
            {
                ["meanPotency"] = Stats.Round(meanPotency, 2),
                ["medianPotency"] = Stats.Round(medianPotency, 2),
                // 丢弃补偿后的参考均值（一阶补偿；见 `FflogsReplay.Result.CompensatedPotency`）。
                ["dropCompensatedMeanPotency"] = Stats.Round(meanCompensatedPotency, 2),
                ["meanRecordedCastsBasePotency"] = Stats.Round(meanRecordedBase, 2),
                ["minPotency"] = Stats.Round(Stats.Min(potencies), 2),
                ["maxPotency"] = Stats.Round(Stats.Max(potencies), 2),
                ["submitted"] = submitted,
                ["delayed"] = delayed,
                ["dropped"] = dropped,
                ["skipped"] = skipped,
                ["pending"] = pending,
                ["ledgerClosed"] = reconciled,
                ["totalActions"] = totalActions,
                ["submissionRate"] = Stats.Round(submissionRate, 4),
                ["gcdSubmitted"] = gcdSubmitted,
                ["gcdTotal"] = gcdTotal,
                ["gcdSubmissionRate"] = Stats.Round(gcdSubmissionRate, 4),
                ["ogcdSubmitted"] = ogcdSubmitted,
                ["ogcdTotal"] = ogcdTotal,
                ["ogcdSubmissionRate"] = Stats.Round(ogcdSubmissionRate, 4),
                ["replayedDamage"] = Stats.Round(replayedDamage, 2),
                ["adpsDamage"] = Stats.Round(adpsDamage, 2),
                ["fidelityRatio"] = Stats.Round(fidelityRatio, 4),
            },
            ["rows"] = rows.Select((row, index) => BenchmarkRow(row, derivations[index], recordedBasePotencies[index])).ToArray(),
            ["policy"] = new Dictionary<string, object?>
            {
                ["model"] = "(none)",
                ["durationMs"] = policyDurationMs,
                ["totalPotency"] = Stats.Round(policy.TotalPotency, 2),
                ["totalDamageDealt"] = Stats.Round(policy.DamageDealt, 2),
                ["expectedDamage"] = Stats.Round(policy.ExpectedDamage, 2),
                ["gcdCount"] = policy.GcdSubmissions,
                ["ogcdCount"] = policy.OgcdSubmissions,
                ["dotUptime"] = Stats.Round(policy.DotUptime, 4),
            },
            ["aiRatio"] = Stats.Round(ratios.AiRatio, 4),
            ["basisRatio"] = Stats.Round(ratios.BasisRatio, 4),
        };

        var outputPath = options.OutputPath ?? Path.Combine("artifacts", "fflogs", "benchmark", axis + ".json");
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var serializer = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        File.WriteAllText(outputPath, JsonSerializer.Serialize(report, serializer));
        Console.WriteLine($"-> {outputPath}");
        return 0;
    }

    // `--in` 既接受参考循环的目录，也接受 `reference-sequences.jsonl` 本身（报告里记实际读到的路径）。
    private static string ResolveBenchmarkInput(string? input)
    {
        var candidate = input ?? FflogsSequenceImporter.DefaultOutDir;
        if (Directory.Exists(candidate))
            return Path.Combine(candidate, FflogsSequenceImporter.SequencesFileName);
        if (File.Exists(candidate))
            return candidate;
        throw new ArgumentException(
            $"fflogs-benchmark needs --in=<dir containing {FflogsSequenceImporter.SequencesFileName}> (run the FFLogs v2 import first); "
            + $"'{candidate}' does not exist.");
    }

    // AI 臂：与训练/评测同一条跑道（pull-ready），起手固定为**离线对照臂** `3g100`
    // （生产与 eval/trace 默认 `--opener=none`，生产根本不声明 plan）。
    // 实验臂（`--plans` / `--gcd-arbitration`）与束搜索参数都没有对应语义。
    private static EpisodeResult RunBenchmarkPolicy(
        FightSchedule schedule, int durationMs, BardSongPlan songPlan)
    {
        var opener = BardAiRotationEntry.OpenerPlanKey("3g100");
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var episode = new EpisodeOptions(
            DurationMs: durationMs, Schedule: schedule, OpenerPlanKey: opener,
            SongPlan: songPlan);
        return new BardEpisodeRunner(
                BardPolicy.Create(episode.ToPolicyOptions()), opener, pullReady: true)
            .Run(episode, scenario);
    }

    private static Dictionary<string, object?> BenchmarkRow(
        FflogsReplay.Result row,
        ProcScriptDeriver.Derivation? derivation,
        double recordedBasePotency) => new()
    {
        ["rank"] = row.Rank,
        ["player"] = row.Player,
        ["server"] = row.Server,
        ["durationMs"] = row.DurationMs,
        ["totalPotency"] = Stats.Round(row.TotalPotency, 2),
        // 参考口径（记录里的施法 × 基础技能表）；`aiRatio` 不读它，见 `pricing` 那一段。
        ["recordedCastsBasePotency"] = Stats.Round(recordedBasePotency, 2),
        ["totalDamageDealt"] = Stats.Round(row.TotalDamageDealt, 2),
        ["gcdCount"] = row.GcdCount,
        ["ogcdCount"] = row.OgcdCount,
        ["dotUptime"] = Stats.Round(row.DotUptime, 4),
        ["submitted"] = row.Submitted,
        ["delayed"] = row.Delayed,
        ["dropped"] = row.Dropped,
        ["skipped"] = row.Skipped,
        ["pending"] = row.Pending,
        ["ledgerClosed"] = row.Reconciles,
        ["totalActions"] = row.TotalActions,
        ["submissionRate"] = Stats.Round(row.SubmissionRate, 4),
        ["gcdSubmitted"] = row.GcdSubmitted,
        ["gcdTotal"] = row.GcdTotal,
        ["gcdSubmissionRate"] = Stats.Round(row.GcdSubmissionRate, 4),
        ["ogcdSubmitted"] = row.OgcdSubmitted,
        ["ogcdTotal"] = row.OgcdTotal,
        ["ogcdSubmissionRate"] = Stats.Round(row.OgcdSubmissionRate, 4),
        ["adps"] = Stats.Round(row.ADps, 2),
        ["rdps"] = Stats.Round(row.RDps, 2),
        ["adpsDamage"] = Stats.Round(row.ADpsDamage, 2),
        ["fidelityRatio"] = Stats.Round(row.FidelityRatio, 4),
        // derived 是逐 parse 的：这一条记录自己的发放数/歌数/退化标记（非 derived 时为 null）。
        ["procScript"] = derivation is null
            ? null
            : new Dictionary<string, object?>
            {
                ["grants"] = derivation.Script.ScriptedGrantCount,
                ["hawksEyeGrants"] = derivation.HawksEyeGrants,
                ["repertoireGrants"] = derivation.RepertoireGrants,
                ["songs"] = derivation.Songs,
                ["refulgents"] = derivation.Refulgents,
                ["degenerateRefulgent"] = derivation.DegenerateRefulgent,
                ["assumption"] = derivation.Assumption,
            },
    };
}

