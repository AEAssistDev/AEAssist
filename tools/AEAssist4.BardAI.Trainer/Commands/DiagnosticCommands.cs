using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 只读诊断三件：`intent-match`（意图一致率）、`dot-timing`（E1 DoT 时点）、`window-order`
/// （E2 窗内顺序）。三者都只产出报告、不进 fitness，也不改策略/权重/世界。入口是
/// `RunIntentMatch` / `RunDotTiming` / `RunWindowOrder`，由 `Program.Main` 分发。
/// </summary>
internal static class DiagnosticCommands
{
    // P 线的第一条新判据：**意图**一致率（不是威力比）。两侧都跑在同一个 boss 轴上：
    // 解析臂 = **记录里的施法**（记录时刻 + 记录 id，不经过重放）；我们臂 = **逐 parse 各跑一次**的
    // 策略 episode（时长取那条 parse 自己的）。分类、时刻配对、配对子集统计、混淆矩阵全在
    // `IntentMatch` / `BardIntentClass` 里，这里只负责装配与落盘。
    internal static int RunIntentMatch(CliOptions options)
    {
        var axis = (options.AxisName ?? "lindwurm").Trim().ToLowerInvariant();
        if (axis.Length == 0)
            throw new ArgumentException("--axis must name a schedule (built-in preset or a Schedules/*.json id).");

        // 没有参考数据 = 跳过，不是失败（与 `FflogsReplayTests` 同一套 `File.Exists` 守卫）：
        // artifacts/ 不进版本控制，干净检出上这条命令必须能跑完并说清为什么没数。
        var inputPath = IntentMatchInput(options.InputPath);
        if (!File.Exists(inputPath))
        {
            Console.WriteLine(
                $"skipped: '{inputPath}' is absent (artifacts/ is gitignored; run the FFLogs v2 import first).");
            return 0;
        }

        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(axis);
        var parses = FflogsSequenceImporter.ReadSequences(inputPath);
        if (parses.Count == 0)
        {
            Console.WriteLine($"skipped: '{inputPath}' contains no parses to compare.");
            return 0;
        }

        var weights = options.WeightsPath is { } weightsPath
            ? GenomeLoader.LoadWeights(weightsPath)
            : BardTuning.Prior.ToWeights();
        // 行装配（含"同长复用同一次运行"的缓存）在 `IntentMatch.BuildRows` 一处：
        // 每条 parse 各跑一次、时长取那条 parse 自己的；同长的 parse 复用同一条确定性轨迹。
        // 解析臂从**记录本身**建（记录时刻 + 记录 id），不是 `replay.Trace`——那是提交成功
        // 的发、用的是世界结算时刻；重放丢掉约 16 % 的 GCD，还会把之后的对位整体错开。
        var rows = IntentMatch.BuildRows(
            parses,
            durationMs => RunIntentMatchPolicy(
                weights, schedule, checked((int)durationMs),
                options.Episode.BeamDepth, options.Episode.BeamWidth,
                options.Episode.WindowPlan, options.Episode.SongPlan,
                options.Episode.ForceWindowMs));

        var report = IntentMatch.Aggregate(
            axis,
            options.WeightsPath ?? "(embedded prior)",
            IntentMatch.PairingToleranceMs,
            rows);
        Console.WriteLine(IntentMatch.Describe(report));
        var outputPath = options.OutputPath
                         ?? Path.Combine("artifacts", "reports", "intent-match", axis + ".json");
        IntentMatch.WriteJson(report, outputPath);
        Console.WriteLine($"-> {outputPath}");
        return 0;
    }

    // `--in` 既收目录也收 jsonl 文件；与 `fflogs-benchmark` 同一套解析，但**不抛**缺文件——
    // 这条命令的约定是"没有数据就说明原因并退出 0"。
    private static string IntentMatchInput(string? input)
    {
        var candidate = input ?? FflogsSequenceImporter.DefaultOutDir;
        return Directory.Exists(candidate)
            ? Path.Combine(candidate, FflogsSequenceImporter.SequencesFileName)
            : candidate;
    }

    // 我们臂：同一份轴、同一份权重、生产起手（与 `fflogs-benchmark` 的 policy 臂同一条跑道）。
    private static IReadOnlyList<EpisodeTrace> RunIntentMatchPolicy(
        float[] weights, FightSchedule schedule, int durationMs,
        int beamDepth, int beamWidth, BardWindowPlan windowPlan,
        BardSongPlan songPlan, long forceWindowMs)
    {
        var opener = BardAiRotationEntry.OpenerPlanKey("3g100");
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var episode = new EpisodeOptions(
            DurationMs: durationMs, Schedule: schedule, OpenerPlanKey: opener,
            BeamDepth: beamDepth, BeamWidth: beamWidth,
            WindowPlan: windowPlan,
            SongPlan: songPlan,
            ForceWindowMs: forceWindowMs);
        return new BardEpisodeRunner(
                BardPolicy.Create(episode.ToPolicyOptions(weights)), opener, pullReady: true)
            .Run(episode, scenario)
            .Trace;
    }

    // E1（§5）：先报"我们把 DoT 相对猛者窗放在哪里"（E1.0，两侧各用自己的窗），再对每条 parse 的
    // 前 N 个窗分别跑三个预注册臂（move-force / move-natural / clip）的反事实（E1.1）。
    // 只加读数，不改策略/权重/世界，也不在看完结果后挑臂。
    internal static int RunDotTiming(CliOptions options)
    {
        // 这条命令的基线必须是显式权重：不给就退回 `CreatePrior()`，读数看起来一样但对象换了。
        if (options.WeightsPath is null)
            throw new ArgumentException("dot-timing requires --weights=path (the embedded prior is not a baseline here).");

        var axis = (options.AxisName ?? "lindwurm").Trim().ToLowerInvariant();
        if (axis.Length == 0)
            throw new ArgumentException("--axis must name a schedule (built-in preset or a Schedules/*.json id).");

        // 与 `intent-match` 同一个输入解析（目录或 jsonl 本体）；没有参考数据 = 跳过，不是失败。
        var inputPath = IntentMatchInput(options.InputPath);
        if (!File.Exists(inputPath))
        {
            Console.WriteLine(
                $"skipped: '{inputPath}' is absent (artifacts/ is gitignored; run the FFLogs v2 import first).");
            return 0;
        }

        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(axis);
        var parses = FflogsSequenceImporter.ReadSequences(inputPath);
        if (parses.Count == 0)
        {
            Console.WriteLine($"skipped: '{inputPath}' contains no parses.");
            return 0;
        }

        var weights = GenomeLoader.LoadWeights(options.WeightsPath);
        // `--out` 是**目录**（与其它命令的文件路径不同）：产物固定叫 `<out>/e1-<axis>.json`。
        var outputDirectory = options.OutputPath ?? Path.Combine("artifacts", "reports", "dot-timing");
        DotTimingExperiment.Run(
            axis, options.WeightsPath, parses, weights, schedule, options.DotTimingWindows,
            options.DotTimingArms, outputDirectory);
        return 0;
    }

    // E2（§6）：窗内顺序束搜索。基线、窗起点、`N` 与 E1 同一口径（`opener=none`、每条 parse 自己的
    // 时长、我们自己 trace 里 id 101 的 oGCD）；只在窗内按序号强制前 j 槽，其余交回策略。
    // `--beam` / `--candidates` / `--parses` 都由命令行给定，不按结果调（§10）。
    internal static int RunWindowOrder(CliOptions options)
    {
        // 与 E1 同一条理由：这条命令的对照必须是显式权重，不能悄悄换成包里那份先验。
        if (options.WeightsPath is null)
            throw new ArgumentException("window-order requires --weights=path (the embedded prior is not a baseline here).");

        var axis = (options.AxisName ?? "lindwurm").Trim().ToLowerInvariant();
        if (axis.Length == 0)
            throw new ArgumentException("--axis must name a schedule (built-in preset or a Schedules/*.json id).");

        var inputPath = IntentMatchInput(options.InputPath);
        if (!File.Exists(inputPath))
        {
            Console.WriteLine(
                $"skipped: '{inputPath}' is absent (artifacts/ is gitignored; run the FFLogs v2 import first).");
            return 0;
        }

        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(axis);
        var parses = FflogsSequenceImporter.ReadSequences(inputPath);
        if (parses.Count == 0)
        {
            Console.WriteLine($"skipped: '{inputPath}' contains no parses.");
            return 0;
        }

        // 首轮只跑前 `--parses` 条（§7：3 解析 × 窗 1–2 = 6 窗）；顺序就是数据集顺序（rank 升序）。
        var selected = parses.Take(options.ParseLimit).ToArray();
        var weights = GenomeLoader.LoadWeights(options.WeightsPath);
        // `--out` 是目录：产物固定叫 `<out>/e2-<axis>.json`，同名不覆盖（已存在时 Run 抛，CLI 退 2）。
        var outputDirectory = options.OutputPath ?? Path.Combine("artifacts", "reports", "window-order");
        WindowOrderExperiment.Run(
            axis, options.WeightsPath, selected, weights, schedule, options.DotTimingWindows,
            options.BeamWidth, options.CandidateCount, outputDirectory);
        return 0;
    }
}
