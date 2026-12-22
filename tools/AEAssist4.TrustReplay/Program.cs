using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.TrustReplay;

/// <summary>
/// <c>AEAssist4.TrustReplay</c> 命令行入口：
/// 支持 <c>replay</c>（FFLogs 闭环回放）、<c>replay-log</c>（<c>combat-log-v1</c> JSONL 回放）与
/// <c>compare</c>（多攻略 / 多视角 A/B 对比）。
/// </summary>
public static class Program
{
    /// <summary>CLI 主入口点。</summary>
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        try
        {
            var command = args[0].Trim().ToLowerInvariant();
            var opts = ParseArgs(args.AsSpan(1));
            return command switch
            {
                "replay" => RunReplay(opts, fromCombatLog: false),
                "replay-log" => RunReplay(opts, fromCombatLog: true),
                "compare" => RunCompare(opts),
                _ => FailUsage($"Unknown command: {args[0]}"),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int RunReplay(Dictionary<string, string> args, bool fromCombatLog)
    {
        var inputKey = fromCombatLog ? "combat-log" : "fflogs";
        if (!args.TryGetValue(inputKey, out var inputPath) || string.IsNullOrWhiteSpace(inputPath))
            return FailUsage($"Missing required argument --{inputKey}");

        var moduleKey = args.GetValueOrDefault("module");
        var pos = ReplayInputLoader.ParsePartyPosition(args.GetValueOrDefault("pos"));
        if (pos == PartyPosition.None)
            pos = PartyPosition.D1;

        var timeline = fromCombatLog
            ? ReplayInputLoader.LoadFromCombatLogFile(inputPath)
            : ReplayInputLoader.LoadFromFflogsFiles(inputPath, args.GetValueOrDefault("augment"));

        var packsDir = ResolvePacksDirectory(args.GetValueOrDefault("packs"));
        var replayOptions = new TrustReplayOptions
        {
            PerspectivePosition = pos,
            ModuleKey = moduleKey,
            PacksDirectory = packsDir,
            StrategyPresetId = args.GetValueOrDefault("strategy"),
            CaptureFrameTrace = args.ContainsKey("out-trace") || args.ContainsKey("out-report"),
        };

        var runner = new FflogsTrustReplayRunner();
        var report = runner.Run(timeline, replayOptions);

        if (args.TryGetValue("out-report", out var outReport) && !string.IsNullOrWhiteSpace(outReport))
            ReplayTraceExporter.WriteReportFile(outReport, report);

        if (args.TryGetValue("out-log", out var outLog) && !string.IsNullOrWhiteSpace(outLog))
            CombatLogV1Exporter.WriteToFile(outLog, timeline, report);

        if (args.TryGetValue("out-trace", out var outTrace) && !string.IsNullOrWhiteSpace(outTrace))
            ReplayTraceExporter.WriteTraceFile(outTrace, report);

        Console.WriteLine(
            $"REPLAY fight={report.FightKey} module={report.ModuleKey} pos={report.PerspectivePosition} " +
            $"strat={report.StrategyPresetId} avoidableHits={report.Metrics.AvoidableHits} " +
            $"unavoidableHits={report.Metrics.UnavoidableHits} meleeOutSec={report.Metrics.MeleeOutOfRangeSec:F2} " +
            $"moveDist={report.Metrics.TotalMoveDistanceYalms:F2}y avgScriptUs={report.Metrics.AvgScriptFrameUs:F1} " +
            $"steadyAllocB={report.Metrics.SteadyStateAllocBytes}");

        return report.IsModuleTripped ? 1 : 0;
    }

    private static int RunCompare(Dictionary<string, string> args)
    {
        if (!args.TryGetValue("fflogs", out var fflogsPath) || string.IsNullOrWhiteSpace(fflogsPath))
            return FailUsage("Missing required argument --fflogs");

        var stratA = args.GetValueOrDefault("strat-a") ?? "game8";
        var stratB = args.GetValueOrDefault("strat-b") ?? "moogle";
        var posA = ReplayInputLoader.ParsePartyPosition(args.GetValueOrDefault("pos"));
        if (posA == PartyPosition.None)
            posA = PartyPosition.D1;
        var posB = ReplayInputLoader.ParsePartyPosition(args.GetValueOrDefault("pos-b"));
        if (posB == PartyPosition.None)
            posB = posA;

        var timeline = ReplayInputLoader.LoadFromFflogsFiles(fflogsPath, args.GetValueOrDefault("augment"));
        var packsDir = ResolvePacksDirectory(args.GetValueOrDefault("packs"));
        var moduleKey = args.GetValueOrDefault("module");

        var optA = new TrustReplayOptions
        {
            PerspectivePosition = posA,
            ModuleKey = moduleKey,
            PacksDirectory = packsDir,
            StrategyPresetId = stratA,
            CaptureFrameTrace = false,
        };
        var optB = new TrustReplayOptions
        {
            PerspectivePosition = posB,
            ModuleKey = moduleKey,
            PacksDirectory = packsDir,
            StrategyPresetId = stratB,
            CaptureFrameTrace = false,
        };

        var comparator = new StrategyAbComparator();
        var diff = comparator.Compare(timeline, optA, optB, $"{stratA}:{posA}", $"{stratB}:{posB}");

        if (args.TryGetValue("out", out var outPath) && !string.IsNullOrWhiteSpace(outPath))
            ReplayTraceExporter.WriteComparisonFile(outPath, diff);

        Console.WriteLine(
            $"COMPARE fight={diff.FightKey} A={diff.LabelA} B={diff.LabelB} winner={diff.Winner}({diff.WinnerReasonCode}) " +
            $"hitsDelta={diff.AvoidableHitsDelta} meleeOutDelta={diff.MeleeOutOfRangeSecDelta:F2}s " +
            $"moveDelta={diff.TotalMoveDistanceDeltaYalms:F2}y marginDelta={diff.MinSafetyMarginYalmsDelta:F2}y");

        return 0;
    }

    private static string? ResolvePacksDirectory(string? explicitDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return explicitDir;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var debugCandidate = Path.Combine(dir.FullName, "Output", "Debug", "TrustPacks");
            if (Directory.Exists(debugCandidate) && File.Exists(Path.Combine(debugCandidate, "pack-index.json")))
                return debugCandidate;

            var releaseCandidate = Path.Combine(dir.FullName, "Output", "Release", "TrustPacks");
            if (Directory.Exists(releaseCandidate) && File.Exists(Path.Combine(releaseCandidate, "pack-index.json")))
                return releaseCandidate;

            dir = dir.Parent;
        }

        return null;
    }

    private static Dictionary<string, string> ParseArgs(ReadOnlySpan<string> args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
                continue;

            var key = token[2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                map[key] = args[++i];
            }
            else
            {
                map[key] = "true";
            }
        }

        return map;
    }

    private static int FailUsage(string message)
    {
        Console.Error.WriteLine(message);
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  replay --fflogs <bundle.json> [--augment <aug.json>] [--packs <dir>] --module <key> --pos <MT..D4> [--strategy <presetId>] [--out-report <json>] [--out-log <jsonl>] [--out-trace <json>]");
        Console.WriteLine("  replay-log --combat-log <fight.jsonl> [--packs <dir>] --module <key> --pos <MT..D4> [--strategy <presetId>] [--out-report <json>] [--out-log <jsonl>] [--out-trace <json>]");
        Console.WriteLine("  compare --fflogs <bundle.json> [--augment <aug.json>] [--packs <dir>] --module <key> --pos <MT..D4> [--pos-b <MT..D4>] --strat-a <idA> --strat-b <idB> --out <diff.json>");
    }
}
