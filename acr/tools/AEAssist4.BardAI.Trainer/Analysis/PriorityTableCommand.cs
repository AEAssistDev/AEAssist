using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `search table`：用模拟器（配对重放的期望伤害）当裁判，学一张「状态桶 → 动作优先级」表，
/// 再跑三轴 20 副本与 G1–G4 出结论。
///
/// <para>
/// 用法：
/// <code>
/// search table [--dev=reference-101:1,reference:1,reference-102:1] [--budget=300] [--max-rounds=3]
///              [--hot=12] [--sets=reference,reference-101,reference-102] [--copies=20]
///              [--landscape=auto|free|&lt;boss-id&gt;] [--constraint-profile=all] [--candidate-profile=&lt;档&gt;]
///              [--threads=8] [--window=&lt;ms&gt;] [--step-ms=0]
///              [--table=artifacts/analysis/priority-table.json] [--resume]
///              [--out=artifacts/analysis/priority-table.md] [--run=&lt;label&gt;]
///              [--hard-set=artifacts/self-play/default/hard-set.json]
/// </code>
/// `--table` 是这张表唯一的读写位置：给了 `--resume` 就先读它当起点（坐标上升可跨进程累积），
/// 不存在的表就是空表起步（= 贪心）。默认落在 `artifacts/`，只有显式指到 `acr/config/` 才写配置树。
/// `--constraint-profile` 是**基线侧**（生产贪心）的档，`--candidate-profile` 才是表策略的档；
/// 后者缺省等于前者，给 `hard+order` 就关掉启发式裁剪——候选侧因此看到纯合法集，而不是被裁过的候选域。
/// 退出码：0 跑完（不管表学没学到东西）；2 参数错误 / 数据缺失 / 回放失败。
/// </para>
/// <para>
/// 它不改生产策略、不改 `ObjectiveValue`、不改三轴默认行为：表只写进 `--table` 指定的路径与报告，
/// 接入生产要另开一个 change（包侧没有文件读取权）。
/// </para>
/// </summary>
internal static class PriorityTableCommand
{
    /// <summary>入口（args[0] = `search`，args[1] = `table`）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        PriorityTableOptions options;
        try
        {
            options = PriorityTableOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            return Execute(options);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException
                                              or ProfileNotCalibratedException
                                              or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int Execute(PriorityTableOptions options)
    {
        TrainingWorld.Configure(allowResearch: false);

        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
        var evaluator = new PriorityTableEvaluator(
            dataRoot,
            PolicyAssembly.Default,
            options.Profile,
            options.CandidateProfile,
            options.WindowOrNull,
            options.StepOrNull);

        var dev = evaluator.LoadDev(options.DevCopies, options.Landscape);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table search run={options.Run} dev={string.Join(",", options.DevCopies)} "
            + $"devCopies={options.DevCopies.Count} budget={options.Budget} "
            + $"maxRounds={options.MaxRounds} hot={options.Hot} landscape={options.Landscape} "
            + $"profile={options.Profile} candidateProfile={options.CandidateProfile} "
            + $"resume={options.Resume.ToString().ToLowerInvariant()}"));

        var start = LoadStart(options);
        if (start is not null)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table resume path={options.TablePath} buckets={start.BucketCount} entries={start.EntryCount}"));

            // 表里记着自己是在哪个候选侧档下学出来的；`--resume` 时若本次没给同一个档，
            // 读回的入口会在另一次候选域里被继续改写，事后无法从表本身看出串过档。
            if (!string.Equals(start.CandidateProfile, options.CandidateProfile.ToString(), StringComparison.Ordinal))
            {
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"table warning: resuming a table learned under candidateProfile='{start.CandidateProfile}' "
                    + $"with '{options.CandidateProfile}'; its entries were scored in a different candidate domain."));
            }
        }

        var watch = Stopwatch.StartNew();
        var judgeLine = options.JudgeDamage
            ? "table judge=damage (world PolicyDamageDealt with party windows)"
            : "table judge=expected (deterministic PolicyExpectedDamage)";
        Console.WriteLine(judgeLine);
        var search = new PriorityTableSearch(
            evaluator,
            dev,
            options.Budget,
            options.MaxRounds,
            options.Hot,
            options.HotPerTier,
            options.PromoteDepth,
            options.HoldMoves,
            options.JudgeDamage,
            line => Console.WriteLine(line)).Run(start);

        // 表里记的是「这张表在哪个候选侧档位下学出来的」：起点若是旧表（或空表）会带着缺省档，
        // 所以在这里按本次参数覆盖一次——报告与 JSON 才能自证这一次跑的是宽域还是生产档。
        search.Table.CandidateProfile = options.CandidateProfile.ToString();

        for (var index = 0; index < search.Baseline.Count; index++)
        {
            var baseline = search.Baseline[index];
            var final = search.Final[index];
            double baseValue = options.JudgeDamage ? baseline.Reading.PolicyDamageDealt : baseline.Reading.PolicyExpectedDamage;
            double finalValue = options.JudgeDamage ? final.Reading.PolicyDamageDealt : final.Reading.PolicyExpectedDamage;
            var percent = baseValue > 0 ? (finalValue - baseValue) / baseValue : double.NaN;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table dev copy={baseline.Copy} baseline={baseValue:0.#} "
                + $"final={finalValue:0.#} delta={Percent(percent)}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table learned accepted={search.Accepted.Count} rejected={search.Rejected.Count} "
            + $"buckets={search.Table.BucketCount} entries={search.Table.EntryCount} "
            + $"used={search.Evaluations}/{search.Budget} truncated={search.Truncated.ToString().ToLowerInvariant()} "
            + $"nonzero={search.NonZeroSteps} decisionChanging={search.DecisionChangingSteps}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table policy gcd accepted={search.LearningStats.Gcd.Accepted} noBucket={search.LearningStats.Gcd.NoBucket} "
            + $"noCandidate={search.LearningStats.Gcd.NoCandidate} held={search.LearningStats.Gcd.Held} "
            + $"ogcd accepted={search.LearningStats.Ogcd.Accepted} "
            + $"noBucket={search.LearningStats.Ogcd.NoBucket} noCandidate={search.LearningStats.Ogcd.NoCandidate} "
            + $"held={search.LearningStats.Ogcd.Held}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table apex gcdDecisions={search.GcdDecisions} offered={search.ApexOffered} "
            + $"rate={Percent(search.ApexOfferRate)}"));

        // 窗距离档的命中分布：决策次数回答"新维度有没有被走到"，表行数回答"有没有真的长出新的桶"。
        var distanceBuckets = search.DistanceTierBuckets;
        for (var tier = 0; tier < PriorityBucket.BurstDistanceTierCount; tier++)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table distance tier={tier} label={PriorityBucket.BurstDistanceTierLabel(tier)} "
                + $"buckets={distanceBuckets[tier]} decisions={search.DistanceTierOccurrences[tier]}"));
        }

        var sets = new List<PriorityTableSetReading>(options.SetNames().Count);
        foreach (var set in options.SetNames())
        {
            var readings = evaluator.EvaluateSet(set, options.Copies, options.Landscape, search.Table, options.Threads);
            var match = SelfPlayJudge.Decide("priority-table", "greedy", readings.Eval);
            var damageGate = JudgeDamage(readings);
            sets.Add(new PriorityTableSetReading(set, options.Copies, readings, match, damageGate));
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table set={set} n={readings.Eval.Copies} dRatio={Percent(readings.Eval.RatioDelta.Median)} "
                + $"dPotency={readings.Eval.PotencyDelta.Median:0.#} dDamage={readings.Eval.DamageDelta.Median:0.#} "
                + $"dExpected={readings.ExpectedDelta.Median:0.#} decisions={readings.Eval.DecisionChanges} "
                + $"g1={Gate(match.Potency)} g2={damageGate.Status} g3={Gate(match.Principles)}"));
        }

        var hardSet = EvaluateHardSet(options, evaluator, search.Table);
        if (hardSet is null)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table g4=skipped path={options.HardSetPath}"));
        }
        else
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table g4={Gate(hardSet.Verdict)} points={hardSet.Observations.Count} path={hardSet.Path}"));
        }

        watch.Stop();

        var gatesPass = sets.Count > 0 && sets.All(set =>
            set.Match.Potency.Passed && !set.DamageGate.Failed && set.Match.Principles.Passed);
        var hardPass = hardSet is null || hardSet.Verdict.Passed;
        var significant = SignificantAxes(sets);
        var hasTable = search.Table.BucketCount > 0;
        var proposable = hasTable && gatesPass && hardPass && significant.Count == 0;
        var notes = Notes(sets, hardSet, options, search, gatesPass, significant, proposable);

        var tablePath = search.Table.Write(RepositoryPath.Resolve(options.TablePath));
        var tableHash = Hash(search.Table.ToJson());
        var report = new PriorityTableReport(
            options,
            options.TablePath,
            tableHash,
            search,
            search.LearningStats,
            sets,
            hardSet,
            watch.Elapsed,
            proposable,
            notes);

        var reportPath = PriorityTableMarkdown.Write(report, RepositoryPath.Resolve(options.OutputPath));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table verdict={(proposable ? "proposable" : "negative")} elapsed={watch.Elapsed.TotalSeconds:0}s"));
        foreach (var note in notes)
            Console.WriteLine($"table note {note}");
        Console.WriteLine($"table out={RepositoryPath.Display(tablePath)} hash={tableHash}");
        Console.WriteLine($"table markdown={RepositoryPath.Display(reportPath)}");
        return 0;
    }

    // --resume：读已有表当起点。文件不存在就返回 null（= 空表起步），不报错。
    private static PriorityTable? LoadStart(PriorityTableOptions options)
    {
        if (!options.Resume)
            return null;

        var path = RepositoryPath.Resolve(options.TablePath);
        return File.Exists(path) ? PriorityTable.Load(path) : null;
    }

    private static PriorityTableHardSetReading? EvaluateHardSet(
        PriorityTableOptions options,
        PriorityTableEvaluator evaluator,
        PriorityTable table)
    {
        var path = RepositoryPath.Resolve(options.HardSetPath);
        if (!File.Exists(path))
            return null;

        var hardSet = HardSetStore.Load(options.HardSetPath);
        var observations = new List<HardSetObservation>(hardSet.Entries.Count);
        foreach (var group in hardSet.Entries
                     .GroupBy(entry => entry.Set, StringComparer.Ordinal)
                     .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var ranks = group.Select(entry => entry.Rank).Distinct().OrderBy(rank => rank).ToList();
            var readings = evaluator.EvaluateRanks(group.Key, ranks, options.Landscape, table, options.Threads);
            foreach (var entry in group)
            {
                var row = readings.Eval.Replicas.FirstOrDefault(replica => replica.Rank == entry.Rank)
                    ?? throw new InvalidDataException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"hard set rank {entry.Rank} of '{entry.Set}' was not replayed."));
                observations.Add(new HardSetObservation(entry, row.DeltaPotency));
            }
        }

        return new PriorityTableHardSetReading(
            RepositoryPath.Display(path),
            observations,
            SelfPlayJudge.JudgeHardSet(observations));
    }

    // G2 在 S3 报告里的口径：决策逐位相同时记 skip（同一串决策的实际伤害当然相同，判它零信息）；
    // 决策真的有分歧时才要求 "median ΔDamage > 0 且不与 Δ期望伤害反号"。
    private static PriorityDamageGate JudgeDamage(PrioritySetEval readings)
    {
        var eval = readings.Eval;
        if (eval.DecisionChanges == 0)
        {
            return new PriorityDamageGate(
                "skip",
                "decisions identical on every replica; actual damage is bit-identical by construction.");
        }

        var damage = eval.DamageDelta.Median;
        var expected = readings.ExpectedDelta.Median;
        if (damage <= 0d)
        {
            return new PriorityDamageGate(
                "fail",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{eval.DecisionChanges}/{eval.Copies} replicas changed decisions but median Δdamage is {Absolute(damage)}."));
        }

        if (expected < 0d)
        {
            return new PriorityDamageGate(
                "fail",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"median Δdamage is {Absolute(damage)} but Δexpected is {Absolute(expected)}."));
        }

        return new PriorityDamageGate(
            "pass",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{eval.DecisionChanges}/{eval.Copies} replicas changed decisions, median Δdamage {Absolute(damage)}, "
                + $"Δexpected {Absolute(expected)}."));
    }

    // 结论依据：逐条写成可复核的短句，报告与终端共用。
    private static List<string> Notes(
        IReadOnlyList<PriorityTableSetReading> sets,
        PriorityTableHardSetReading? hardSet,
        PriorityTableOptions options,
        PriorityTableSearchOutcome search,
        bool gatesPass,
        IReadOnlyList<string> significant,
        bool proposable)
    {
        var notes = new List<string>();

        notes.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"criterion v2: accept when every dev copy is non-negative and the pooled mean gain exceeds +0.10 % "
            + $"(this run: {options.Run}, {search.Steps.Count} proposals, {search.Accepted.Count} accepted)."));

        var failedGates = new List<string>();
        var skippedGates = new List<string>();
        foreach (var set in sets)
        {
            if (!set.Match.Potency.Passed)
                failedGates.Add($"{set.Set}/G1");
            if (set.DamageGate.Failed)
                failedGates.Add($"{set.Set}/G2");
            else if (!string.Equals(set.DamageGate.Status, "pass", StringComparison.Ordinal))
                skippedGates.Add($"{set.Set}/G2");
            if (!set.Match.Principles.Passed)
                failedGates.Add($"{set.Set}/G3");
        }

        notes.Add(failedGates.Count == 0
            ? "G1/G2/G3 pass on every axis."
            : $"G1/G2/G3 failed: {string.Join(", ", failedGates)}.");
        if (skippedGates.Count > 0)
        {
            notes.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"G2 skipped on {string.Join(", ", skippedGates)}: the table changed no decision on those axes, so Δdamage carries no information (Δexpected is the meaningful reading there)."));
        }

        notes.Add(hardSet is null
            ? $"G4 skipped: no hard set at {options.HardSetPath}."
            : $"G4 {(hardSet.Verdict.Passed ? "pass" : "fail")} on {hardSet.Observations.Count} hard points.");

        notes.Add(significant.Count == 0
            ? "No axis is significantly negative (p<=0.05 with more negatives than positives)."
            : $"Significantly negative: {string.Join(", ", significant)}.");

        notes.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"Search: {search.Accepted.Count}/{search.Steps.Count} proposals accepted "
            + $"({search.NonZeroSteps} with a non-zero Δ, {search.DecisionChangingSteps} changed the submission sequence), "
            + $"{search.Table.BucketCount} buckets / {search.Table.EntryCount} entries, "
            + $"{search.Evaluations}/{search.Budget} replays, truncated={search.Truncated.ToString().ToLowerInvariant()}."));

        if (search.Table.BucketCount == 0)
        {
            notes.Add(search.Table.CandidateProfile == options.Profile.ToString()
                ? "The learned table is empty, so the candidate arm is the greedy policy exactly; nothing is proposed."
                : $"The learned table is empty: the candidate arm is the host greedy policy replayed under '{search.Table.CandidateProfile}', "
                  + "so a non-zero Δ measures the wider candidate domain against the production baseline, with no table entry yet.");
        }
        else if (!gatesPass || significant.Count > 0 || !(hardSet?.Verdict.Passed ?? true))
            notes.Add("A learned table exists but at least one gate or axis blocks the proposal.");

        return notes;
    }

    // 三轴里"显著为负"的轴：p<=0.05、负向多于正向、中位为负。
    private static List<string> SignificantAxes(IReadOnlyList<PriorityTableSetReading> sets)
    {
        var significant = new List<string>();
        foreach (var set in sets)
        {
            var eval = set.Readings;
            AddSignificant(significant, $"{set.Set}/ratio", eval.Eval.RatioDelta);
            AddSignificant(significant, $"{set.Set}/potency", eval.Eval.PotencyDelta);
            AddSignificant(significant, $"{set.Set}/damage", eval.Eval.DamageDelta);
            AddSignificant(significant, $"{set.Set}/expected", eval.ExpectedDelta);
        }

        return significant;
    }

    private static void AddSignificant(List<string> target, string axis, PairedDelta delta)
    {
        if (delta.SignTestPValue <= SelfPlayJudge.Alpha && delta.Negative > delta.Positive && delta.Median < 0)
            target.Add(axis);
    }

    private static string Gate(GateVerdict verdict) => verdict.Passed ? "pass" : "fail";

    private static string Percent(double value) =>
        double.IsNaN(value) ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{value:+0.0000%;-0.0000%;0.0000%}");

    // 绝对量（威力/伤害/期望的点数差）：比率差 × 基线会得到几千点，套百分比会印成 +4250 %.
    private static string Absolute(double value) =>
        double.IsNaN(value) ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{value:+0.#;-0.#;0.#}");

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
