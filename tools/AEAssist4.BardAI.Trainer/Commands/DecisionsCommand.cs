using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval decisions`：D1 决策点数据集（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` 的 D1）。
///
/// 对每个参考集（`reference` / `reference-101` / `reference-102` = `lindwurm` / `m1s` / `m2s`）的每条 parse：
/// 用 B6 的强制时刻重放把日志施法放进世界，在每个**可决策的 GCD 决策帧**上录下策略看到的状态、它自己的
/// 候选面、它会交的那一发，以及人类那一发；不可决策的日志 GCD 施法逐类记例外。产物
/// <c>&lt;out&gt;/&lt;fight&gt;.jsonl</c> + <c>&lt;out&gt;/summary.json</c>（schema `brd-decisions-v1`）。
///
/// 三条纪律：
///   * 不读墙钟：`--generated-on=YYYY-MM-DD` 必填，同输入两跑逐字节相同；
///   * 不改策略/世界/门槛：唯一的接缝是 `FidelityRotationHost`（B6）与 `CopyGcdCandidates`（E2/D0）；
///   * 划分必须自洽：每一发可执行日志 GCD 施法恰好是一个决策点或一个例外，且决策点数 == 世界接受的
///     GCD 发数；任一不成立退出码 1（数据完整性问题，不是读数）。
/// </summary>
internal static class DecisionsCommand
{
    /// <summary>`--out` 的默认目录（写 `<fight>.jsonl` + `summary.json`）。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/decisions";

    /// <summary>参考数据的默认根（与 `eval kpi-reference` / `fidelity` 同一个）。</summary>
    internal const string DefaultDataRoot = "artifacts/fflogs";

    /// <summary>`--verify` 抽样复核的帧数（计划 D1 的门：抽 10 帧重导出必须一致）。</summary>
    internal const int VerifyFrames = 10;

    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.Equals(options.RotationName, "handwritten", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "eval decisions replays the reference log and queries the production policy; "
                + "--rotation=handwritten has no policy to query.");
        }

        if (options.FailBelow is not null)
            throw new ArgumentException("--fail-below is not supported by eval decisions.");

        var generatedOn = CeilingCommand.RequireGeneratedOn(options.GeneratedOn);
        var dataRoot = RepositoryPath.Resolve(options.InputPath, DefaultDataRoot);
        var outputDirectory = RepositoryPath.Resolve(options.OutputPath, DefaultOutputDirectory);
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        Directory.CreateDirectory(outputDirectory);

        var sets = options.Sets.Count > 0 ? options.Sets : FidelityCommand.AllSets;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"eval decisions: sets={string.Join(",", sets)} limit={(options.Limit > 0 ? options.Limit : 0)} "
            + $"stepMs={options.Episode.StepMs} workers={options.CeilingWorkers} "
            + $"weights={options.WeightsPath ?? "(prior)"} verify={options.VerifyDecisions} "
            + $"regret={(options.RegretLimit > 0 ? options.RegretLimit : 0)} generated-on={generatedOn}"));

        var fights = new List<FightDecisionReading>(sets.Count);
        var fightSchedules = new List<(FightDecisionReading Fight, FightSchedule Schedule)>(sets.Count);
        var regrets = new List<RegretReport>(sets.Count);
        var integrityOk = true;
        var verifyOk = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var set in sets)
        {
            if (!BardThresholdsCalculator.DefaultFightMap.TryGetValue(set, out var fight))
            {
                throw new ArgumentException(
                    $"unknown reference set '{set}' (known: {string.Join('|', FidelityCommand.AllSets)}).");
            }

            var sequencesPath = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
            if (!File.Exists(sequencesPath))
            {
                throw new InvalidDataException(
                    $"reference sequences not found for set '{set}': {RepositoryPath.Display(sequencesPath)}");
            }

            var parses = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(sequencesPath));
            parses.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
            if (options.Limit > 0 && parses.Count > options.Limit)
                parses.RemoveRange(options.Limit, parses.Count - options.Limit);
            if (parses.Count == 0)
                throw new InvalidDataException($"set '{set}' has no parses to replay.");

            var schedule = FightSchedules.Resolve(fight);
            Console.WriteLine($"  {fight}: {parses.Count} parse(s), axis = {schedule.Describe()}");
            var run = DecisionDatasetRunner.RunFight(
                set, fight, parses, schedule, weights, options.Episode.StepMs, options.CeilingWorkers);
            var reading = run.Reading;

            if (options.VerifyDecisions)
            {
                var second = DecisionDatasetRunner.RunFight(
                    set, fight, parses, schedule, weights, options.Episode.StepMs, options.CeilingWorkers);
                var identical = string.Equals(run.Jsonl, second.Jsonl, StringComparison.Ordinal);
                var sample = SampleFrameIdentical(run.Jsonl, second.Jsonl, VerifyFrames);
                reading = reading with
                {
                    RerunIdentical = identical,
                    SampleIdentical = sample,
                    VerifySample = Math.Min(VerifyFrames, reading.Decisions),
                };
                Console.WriteLine($"  verify: rerun byte-identical={identical} "
                                  + $"sample({Math.Min(VerifyFrames, reading.Decisions)} frames)={sample}");
                verifyOk &= identical && sample;
            }

            var jsonlPath = Path.Combine(outputDirectory, fight + ".jsonl");
            File.WriteAllText(jsonlPath, run.Jsonl);
            var hash = Hash(run.Jsonl);
            fights.Add(reading);
            fightSchedules.Add((reading, schedule));
            integrityOk &= reading.PartitionOk && reading.WorldAgrees
                && reading.Parses.All(static parse => parse.WorldGcdSubmissions == parse.WorldAcceptedGcds);
            PrintFight(reading, hash);
            Console.WriteLine($"  -> {RepositoryPath.Display(jsonlPath)} sha256={hash[..16]}");

            if (options.RegretLimit > 0)
            {
                Console.WriteLine($"  regret: evaluating up to {options.RegretLimit} mismatch(es) per parse ...");
                var regret = DecisionRegret.Run(
                    reading, schedule, weights, options.RegretLimit, options.Episode.StepMs, options.CeilingWorkers);
                regrets.Add(regret);
                PrintRegret(regret);
            }
        }

        clock.Stop();
        var summary = DecisionJson.BuildSummary(
            generatedOn,
            options.CommandLine,
            options.Episode.StepMs,
            options.Episode.EvaluationsPerStep,
            CeilingHarness.MaxCandidatesPerDecision,
            PolicyDescription(options),
            fights,
            DecisionStrata.Build(fightSchedules),
            regrets);
        summary["integrityOk"] = integrityOk;
        summary["verifyOk"] = options.VerifyDecisions ? verifyOk : null;
        var summaryPath = Path.Combine(outputDirectory, "summary.json");
        File.WriteAllText(
            summaryPath,
            summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine();
        PrintSummary(fights, integrityOk, options.VerifyDecisions, verifyOk);
        Console.WriteLine($"-> {RepositoryPath.Display(summaryPath)}");
        Console.WriteLine($"wall clock: {clock.ElapsedMilliseconds / 1000.0:0.0}s");
        return integrityOk && verifyOk ? 0 : 1;
    }

    private static string PolicyDescription(CliOptions options) => string.Create(
        CultureInfo.InvariantCulture,
        $"production BardPolicy (weights={options.WeightsPath ?? "(prior)"}, beam "
        + $"{options.Episode.BeamDepth}/{options.Episode.BeamWidth}, window-plan={options.Episode.WindowPlan}, "
        + $"song-plan={options.Episode.SongPlan}), no opener plan, observing the replay's frames");

    // 10 帧抽样：按决策点总量等距取（首尾都取），两个 JSONL 文本里同序号的行必须逐字节相同。
    private static bool SampleFrameIdentical(string first, string second, int sample)
    {
        var left = first.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var right = second.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (left.Length != right.Length || left.Length == 0)
            return left.Length == right.Length;
        foreach (var index in SampleIndices(left.Length, sample))
        {
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    /// <summary>等距抽样：`k` 个下标覆盖 `[0, n-1]`（n &lt;= k 时全取）。</summary>
    internal static int[] SampleIndices(int count, int sample)
    {
        if (count <= 0 || sample <= 0)
            return [];
        if (count <= sample)
        {
            var all = new int[count];
            for (var index = 0; index < count; index++)
                all[index] = index;
            return all;
        }

        var indices = new int[sample];
        for (var index = 0; index < sample; index++)
            indices[index] = (int)((long)index * (count - 1) / (sample - 1));
        return indices;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static void PrintFight(FightDecisionReading fight, string hash)
    {
        var counts = fight.ExceptionCounts();
        var exceptions = string.Join(
            " ",
            Enum.GetValues<DecisionExceptionKind>()
                .Where(static kind => kind != DecisionExceptionKind.Decidable)
                .Select(kind => $"{DecisionJson.ExceptionName(kind)}={counts[kind]}"));
        var lag = fight.Parses.Count == 0
            ? (P50: 0L, P90: 0L, Max: 0L)
            : (P50: Median(fight.Parses.Select(static parse => parse.LagP50Ms)),
                P90: fight.Parses.Max(static parse => parse.LagP90Ms),
                Max: fight.Parses.Max(static parse => parse.LagMaxMs));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {fight.Fight}: parses={fight.Parses.Count} logGcd={fight.LogGcdCasts} "
            + $"executable={fight.ExecutableGcdCasts} decisions={fight.Decisions} "
            + $"applied={fight.AppliedDecisions} worldAccepted={fight.WorldAcceptedGcds} "
            + $"agreement={fight.Agreement:0.####} "
            + $"partition={(fight.PartitionOk ? "ok" : "BROKEN")} world={(fight.WorldAgrees ? "ok" : "BROKEN")} "
            + $"lag p50/p90/max={lag.P50}/{lag.P90}/{lag.Max}ms sha256={hash[..12]}"));
        Console.WriteLine($"    exceptions {exceptions}");
    }

    private static long Median(IEnumerable<long> values)
    {
        var sorted = values.ToArray();
        if (sorted.Length == 0)
            return 0;
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    private static void PrintRegret(RegretReport report)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"    regret: candidates={report.Candidates} selected={report.Selected} "
            + $"evaluated={report.Evaluated} notEvaluable={report.NotEvaluableCount} "
            + $"excluded(notApplied={report.NotAppliedMismatches}, notInCands={report.NotInCandidatesMismatches}, "
            + $"late={report.TooLateMismatches})"));
        if (report.Decisions.Count == 0)
        {
            Console.WriteLine("    regret: no evaluable decision (see notEvaluableReasons in summary.json)");
            return;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"    regret: sum={report.SumRegret:0.###} mean={report.SumRegret / report.Decisions.Count:0.###}"));
        var byAction = report.Buckets("ours", byClass: false);
        var top = byAction.Take(5);
        foreach (var bucket in top)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"      ours {bucket.Key,-18} n={bucket.N,4} sum={bucket.SumRegret,10:0.###} "
                + $"mean={bucket.Mean,8:0.###} positive={bucket.Positive}"));
        }
    }

    private static void PrintSummary(
        IReadOnlyList<FightDecisionReading> fights,
        bool integrityOk,
        bool verify,
        bool verifyOk)
    {
        Console.WriteLine("fight       parses decisions  applied  agreement  exceptions");
        foreach (var fight in fights)
        {
            var counts = fight.ExceptionCounts();
            var exceptions = counts
                .Where(static pair => pair.Key != DecisionExceptionKind.Decidable && pair.Value > 0)
                .Select(static pair => $"{DecisionJson.ExceptionName(pair.Key)}={pair.Value}");
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{fight.Fight,-11} {fight.Parses.Count,6} {fight.Decisions,9} {fight.AppliedDecisions,8}  "
                + $"{fight.Agreement,9:0.0000}  {string.Join(" ", exceptions)}"));
        }

        var decisions = fights.Sum(static fight => fight.Decisions);
        var applied = fights.Sum(static fight => fight.AppliedDecisions);
        var matches = fights.Sum(static fight => fight.Matches);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"total       {fights.Sum(static fight => fight.Parses.Count),6} {decisions,9} {applied,8}  {Agreement(matches, applied),9:0.0000}  integrity={(integrityOk ? "PASS" : "FAIL")} {VerifyText(verify, verifyOk)}"));
    }

    private static double Agreement(int matches, int decisions) => decisions == 0 ? 0d : (double)matches / decisions;

    private static string VerifyText(bool verify, bool verifyOk) =>
        verify ? $"verify={(verifyOk ? "PASS" : "FAIL")}" : "verify=off";
}
