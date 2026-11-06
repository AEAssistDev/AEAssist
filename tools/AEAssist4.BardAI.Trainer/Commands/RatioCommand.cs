using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval ratio`（训练方案 P0.4）：量交付门里的 <c>R = Σ_i mean_seed(P_AI,i) / Σ_i P_ref,i</c>。
///
/// <para>
/// 与 `fflogs-benchmark` 的区别：那条命令的 AI 臂只在**中位时长**上跑一次（读数 0.892 / 0.884 / 1.083，
/// 没有区间）；这里 AI 在**每一份 parse 自己的时长与时间轴**上跑 S 个种子，两侧同一个世界、同一个定价
/// （重放世界账本的 <c>TotalPotency</c>，国服 v1 没有 damage 事件），然后给出单侧 95% 下界。
/// </para>
/// <para>
/// 区间：重采样单位是整份 parse（每份 parse 一个 report，天然聚类），**AI 的种子噪声在 parse 内嵌套重采样**
/// （先抽 parse，再在被抽中的 parse 内抽种子），避免把 AI 均值当成无误差的常数。下界取 5% 分位。
/// 门 0.98（交付计划 §W5）：下界 ≥ 0.98 才算"模型内接近"；这里只报读数，不发主张。
/// </para>
/// <para>
/// 输出：控制台表 + `--json`；若 `artifacts/reports/data/top20-audit.json`（冻结清单）存在，另写一份
/// `data score` 可直接消费的 `--results` JSONL（两侧逐行，带环境哈希）到 `--out`（缺省不写）。
/// 参考侧每份 parse 只重放一次（确定性），AI 侧的种子扰动与 `eval e2e` 同源（<see cref="TrainingPerturbation"/>）。
/// </para>
/// </summary>
internal static class RatioCommand
{
    private const int DefaultSeeds = 4;
    private const int DefaultFirstSeed = 10_000;
    private const int Repetitions = 4_000;
    private const double Gate = 0.98d;
    private const string DefaultManifest = "artifacts/reports/data/top20-audit.json";

    private sealed record ParseReading(
        string ParseId,
        string Set,
        string Fight,
        string Report,
        long DurationMs,
        double Reference,
        double[] Ai,
        double[] AiGcds,
        int ReferenceGcds,
        int ReferenceSubmitted,
        int ReferenceDropped,
        int ReferenceSkipped,
        int ReferencePending,
        int ReferenceTotalActions,
        double ReferenceCompensated)
    {
        public double AiMean => Ai.Average();

        /// <summary>重放账是否闭合：<c>total = submitted + dropped + skipped + pending</c>。</summary>
        public bool ReplayLedgerClosed =>
            ReferenceSubmitted + ReferenceDropped + ReferenceSkipped + ReferencePending == ReferenceTotalActions;
    }

    internal static int Run(CliOptions options)
    {
        var seedCount = options.SeedFrom is { } from && options.SeedTo is { } to ? to - from : DefaultSeeds;
        var firstSeed = options.SeedFrom ?? DefaultFirstSeed;
        if (seedCount < 1)
            throw new ArgumentException("--seeds must name at least one seed.");
        for (var seed = firstSeed; seed < firstSeed + seedCount; seed++)
        {
            if (!EpisodeSplits.IsTuningAllowed(EpisodeSplits.Of(seed)))
                throw new ArgumentException($"seed {seed} is not a tuning seed; eval ratio must not spend sealed/stress seeds.");
        }

        var corpus = options.InputPath ?? Path.Combine("artifacts", "fflogs");
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

        var jobs = new List<(string Set, string Fight, FflogsReferenceSequence Parse, string ParseId)>();
        foreach (var set in options.Sets)
        {
            var fight = FightOf(set);
            var path = Path.Combine(corpus, set, FflogsSequenceImporter.SequencesFileName);
            var parses = FflogsSequenceImporter.ReadSequences(path);
            var shown = options.Limit > 0 ? parses.Take(options.Limit) : parses;
            foreach (var parse in shown)
                jobs.Add((set, fight, parse, $"{set}#{parse.Rank:00}"));
        }

        Console.WriteLine(
            $"ratio sets={string.Join(",", options.Sets)} parses={jobs.Count} aiSeeds={firstSeed}:{firstSeed + seedCount} "
            + $"weights={(options.WeightsPath ?? "(prior)")}");

        var readings = new ParseReading[jobs.Count];
        Parallel.For(
            0,
            jobs.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.Threads, 1, Environment.ProcessorCount) },
            index =>
            {
                var (set, fight, parse, parseId) = jobs[index];
                var schedule = FightSchedules.Resolve(fight);
                var script = ProcScriptDeriver.DeriveWithDiagnostics(parse.Actions).Script;
                var reference = FflogsReplay.Run(parse, schedule, script);
                var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
                var ai = new double[seedCount];
                var gcds = new double[seedCount];
                for (var offset = 0; offset < seedCount; offset++)
                {
                    var seed = firstSeed + offset;
                    var scenario = EpisodeScenario.Free with { Name = parseId, DurationMs = durationMs };
                    var episode = options.Episode with
                    {
                        DurationMs = durationMs,
                        Schedule = schedule,
                        PerturbSeed = seed,
                    };
                    var perturbation = TrainingPerturbation.For(seed, scenario, schedule);
                    var policy = BardPolicy.Create(episode.ToPolicyOptions(weights));
                    var result = new BardEpisodeRunner(
                            policy, episode.OpenerPlanKey, episode.PullReady, gcdDurationMs: perturbation.GcdDurationMs)
                        .Run(episode, scenario);
                    ai[offset] = result.TotalPotency;
                    gcds[offset] = result.GcdSubmissions;
                }

                readings[index] = new ParseReading(
                    parseId, set, fight, parse.ReportId, parse.DurationMs, reference.TotalPotency, ai, gcds,
                    reference.GcdCount,
                    reference.Submitted, reference.Dropped, reference.Skipped, reference.Pending,
                    reference.TotalActions, reference.CompensatedPotency);
            });

        return Report(options, readings, firstSeed, seedCount, weights);
    }

    // 集名 → 副本：101/102 是 m1s/m2s，其余（reference、heldout-104）是林德布鲁姆。
    private static string FightOf(string set) =>
        set.EndsWith("101", StringComparison.Ordinal) ? "m1s"
        : set.EndsWith("102", StringComparison.Ordinal) ? "m2s"
        : "lindwurm";

    private static int Report(CliOptions options, ParseReading[] readings, int firstSeed, int seedCount, float[] weights)
    {
        var inv = CultureInfo.InvariantCulture;
        var perFight = new List<object>();
        foreach (var group in readings.GroupBy(r => r.Fight).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var rows = group.ToArray();
            var (point, lower, upper) = Ratio(rows, "fight|" + group.Key);
            // **补偿后的同一批 parse、同一套嵌套 bootstrap。** 补偿只换参考侧的分子，
            // 重采样结构与原始 R 完全一致，所以两条读数是可比的；分别重算而不复用分位数，
            // 是因为补偿后的分母分布与原来不是同一条。
            var (compensatedPoint, compensatedLower, compensatedUpper) = RatioCompensated(rows, "fight|" + group.Key);
            // 逐 parse 的 GCD 总数对比：AI 比参考少打了多少 GCD 是最直接的"空转"读数。
            var gcdRef = rows.Average(r => (double)r.ReferenceGcds);
            var gcdAi = rows.Average(r => r.AiGcds.Average());
            // 重放账必须闭合。不闭合时提交率的分母读不出来，任何基于它的比值都不该被引用。
            var closed = rows.All(r => r.ReplayLedgerClosed);
            foreach (var row in rows)
            {
                if (row.ReplayLedgerClosed)
                    continue;

                Console.Error.WriteLine(
                    $"ratio: {row.ParseId} replay ledger is NOT closed (submitted {row.ReferenceSubmitted}"
                    + $" + dropped {row.ReferenceDropped} + skipped {row.ReferenceSkipped} + pending {row.ReferencePending}"
                    + $" != total {row.ReferenceTotalActions}) -- its ratio is not readable against a lossy reference.");
            }

            Console.WriteLine(
                $"{group.Key,-9} n={rows.Length} R={point.ToString("0.0000", inv)} lower95={lower.ToString("0.0000", inv)} "
                + $"upper95={upper.ToString("0.0000", inv)} gate{(lower >= Gate ? ">=" : "<")}{Gate.ToString("0.00", inv)} "
                + $"P_ai={rows.Average(r => r.AiMean):0} P_ref={rows.Average(r => r.Reference):0} gcd ai/ref={gcdAi:0.0}/{gcdRef:0.0}");
            // **补偿后的 R 与原始 R 并排。** 参考重放丢了动作（6 秒丢弃阈值），而丢多丢少与
            // "AI 赢多少"高度相关（实测 r = −0.97/−0.97/−0.82）；不并排，m2s 的 1.074
            // 会被读成"策略打赢了参考"，而它其实是"参考被重放损耗压低了"。
            Console.WriteLine(
                $"          R(drop-compensated)={compensatedPoint.ToString("0.0000", inv)} "
                + $"lower95={compensatedLower.ToString("0.0000", inv)} upper95={compensatedUpper.ToString("0.0000", inv)} "
                + $"delta={(compensatedPoint - point).ToString("+0.0000;-0.0000", inv)} ledger={(closed ? "closed" : "OPEN")}");
            perFight.Add(new
            {
                fight = group.Key,
                n = rows.Length,
                point,
                lower95 = lower,
                upper95 = upper,
                compensatedPoint,
                compensatedLower95 = compensatedLower,
                compensatedUpper95 = compensatedUpper,
                ledgerClosed = closed,
                gcdAi,
                gcdRef,
            });
        }

        var (allPoint, allLower, allUpper) = Ratio(readings, "all");
        var (allCompensated, allCompensatedLower, allCompensatedUpper) = RatioCompensated(readings, "all");
        Console.WriteLine(
            $"pooled    n={readings.Length} R={allPoint.ToString("0.0000", inv)} lower95={allLower.ToString("0.0000", inv)} "
            + $"upper95={allUpper.ToString("0.0000", inv)} -> {(allLower >= Gate ? "meets" : "below")} the {Gate.ToString("0.00", inv)} gate "
            + "(in-model reading only; no claim without a model-error certificate)");
        Console.WriteLine(
            $"          R(drop-compensated)={allCompensated.ToString("0.0000", inv)} "
            + $"lower95={allCompensatedLower.ToString("0.0000", inv)} upper95={allCompensatedUpper.ToString("0.0000", inv)} "
            + $"delta={(allCompensated - allPoint).ToString("+0.0000;-0.0000", inv)} "
            + $"ledger={(readings.All(r => r.ReplayLedgerClosed) ? "closed" : "OPEN")}");

        var worst = readings.OrderBy(r => r.AiMean / r.Reference).Take(5).ToArray();
        Console.WriteLine("lowest five parses (ai/ref):");
        foreach (var r in worst)
            Console.WriteLine($"  {r.ParseId,-18} {(r.AiMean / r.Reference).ToString("0.000", inv)} ai={r.AiMean:0} ref={r.Reference:0} dur={r.DurationMs / 1000.0:0}s");

        if (options.JsonPath is { } jsonPath)
        {
            var report = new
            {
                tag = options.Tag ?? string.Empty,
                weights = options.WeightsPath ?? "(prior)",
                seeds = new { from = firstSeed, count = seedCount },
                gate = Gate,
                pooled = new
                {
                    point = allPoint,
                    lower95 = allLower,
                    upper95 = allUpper,
                    n = readings.Length,
                    compensatedPoint = allCompensated,
                    compensatedLower95 = allCompensatedLower,
                    compensatedUpper95 = allCompensatedUpper,
                },
                fights = perFight,
                parses = readings.Select(r => new
                {
                    r.ParseId,
                    r.Fight,
                    r.Report,
                    r.DurationMs,
                    reference = r.Reference,
                    referenceCompensated = r.ReferenceCompensated,
                    ai = r.Ai,
                    ratio = r.AiMean / r.Reference,
                    compensatedRatio = r.AiMean / r.ReferenceCompensated,
                    replay = new
                    {
                        submitted = r.ReferenceSubmitted,
                        dropped = r.ReferenceDropped,
                        skipped = r.ReferenceSkipped,
                        pending = r.ReferencePending,
                        totalActions = r.ReferenceTotalActions,
                        ledgerClosed = r.ReplayLedgerClosed,
                    },
                }),
            };
            Write(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"ratio: out={jsonPath}");
        }

        if (options.OutputPath is { } resultsPath)
            WriteScoreRows(resultsPath, readings, firstSeed, weights);

        return 0;
    }

    // 为 `data score` 写两侧逐行结果；环境哈希取自冻结清单，缺清单（例如封存集）就不写，也不编一个。
    private static void WriteScoreRows(string path, ParseReading[] readings, int firstSeed, float[] weights)
    {
        if (!File.Exists(DefaultManifest))
        {
            Console.WriteLine($"ratio: {DefaultManifest} not found; --out results skipped (no environment hash to pair on)");
            return;
        }

        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var document = JsonDocument.Parse(File.ReadAllText(DefaultManifest)))
        {
            foreach (var row in document.RootElement.GetProperty("rows").EnumerateArray())
            {
                hashes[row.GetProperty("identity").GetProperty("parseId").GetString()!] =
                    row.GetProperty("environment").GetProperty("hash").GetString()!;
            }
        }

        var modelHash = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join(",", weights.Select(w => w.ToString("R", CultureInfo.InvariantCulture))))))[..16]
            .ToLowerInvariant();
        var builder = new StringBuilder();
        var skipped = 0;
        foreach (var r in readings)
        {
            if (!hashes.TryGetValue(r.ParseId, out var environment))
            {
                skipped++;
                continue;
            }

            builder.AppendLine(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["parseId"] = r.ParseId,
                ["side"] = "reference",
                ["environmentHash"] = environment,
                ["modelHash"] = "replay",
                ["dPersonal"] = r.Reference,
            }));
            for (var offset = 0; offset < r.Ai.Length; offset++)
            {
                builder.AppendLine(JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["parseId"] = r.ParseId,
                    ["side"] = "ai",
                    ["seed"] = firstSeed + offset,
                    ["environmentHash"] = environment,
                    ["modelHash"] = modelHash,
                    ["dPersonal"] = r.Ai[offset],
                }));
            }
        }

        Write(path, builder.ToString());
        Console.WriteLine($"ratio: score rows -> {path} (parses without a manifest entry: {skipped})");
    }

    private static void Write(string path, string text)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, text);
    }

    // 点估计 + 嵌套 bootstrap：先抽 parse（聚类单位），再在被抽中的 parse 内抽种子。
    private static (double Point, double Lower, double Upper) Ratio(ParseReading[] rows, string stream)
    {
        var point = rows.Sum(r => r.AiMean) / rows.Sum(r => r.Reference);
        var random = new BardDeterministicRandom(Seed(stream));
        var samples = new double[Repetitions];
        for (var repetition = 0; repetition < Repetitions; repetition++)
        {
            var numerator = 0d;
            var denominator = 0d;
            for (var pick = 0; pick < rows.Length; pick++)
            {
                var row = rows[(int)(random.NextUInt64() % (ulong)rows.Length)];
                var sum = 0d;
                for (var s = 0; s < row.Ai.Length; s++)
                    sum += row.Ai[(int)(random.NextUInt64() % (ulong)row.Ai.Length)];
                numerator += sum / row.Ai.Length;
                denominator += row.Reference;
            }

            samples[repetition] = numerator / denominator;
        }

        Array.Sort(samples);
        // 单侧 95% 下界 = 5% 分位（nearest-rank），双侧上界 = 97.5% 分位。
        var lower = samples[Math.Max(0, (int)Math.Ceiling(0.05d * Repetitions) - 1)];
        var upper = samples[Math.Min(Repetitions - 1, (int)Math.Ceiling(0.975d * Repetitions) - 1)];
        return (point, lower, upper);
    }

    /// <summary>
    /// 与 <see cref="Ratio"/> 同一条嵌套 bootstrap，只把参考侧换成**丢弃补偿**后的读数。
    ///
    /// <para>
    /// 补偿是**一阶中性化**：<c>dropped + pending</c> 按本份 parse 的"每发已提交平均威力"补回去
    /// （见 <see cref="FflogsReplay.Result.CompensatedPotency"/>）。它不是精确重定价——
    /// 被丢掉的那一发如果是爆发窗里的爆发药或高价值 GCD，补回来的数会偏低。
    /// 但它是**可复算、方向明确**的一阶量，足以回答"m2s 的 1.074 是不是重放损耗造成的"。
    /// </para>
    /// <para>
    /// 用与原始 R 不同的随机流（<c>stream + "|compensated"</c>）：两条读数的样本结构相同但取值不同，
    /// 共用一条流会让读者以为它们是同一次重采样的两列，从而错以为可以直接相减取区间。
    /// </para>
    /// </summary>
    private static (double Point, double Lower, double Upper) RatioCompensated(ParseReading[] rows, string stream)
    {
        var point = rows.Sum(r => r.AiMean) / rows.Sum(r => r.ReferenceCompensated);
        var random = new BardDeterministicRandom(Seed(stream + "|compensated"));
        var samples = new double[Repetitions];
        for (var repetition = 0; repetition < Repetitions; repetition++)
        {
            var numerator = 0d;
            var denominator = 0d;
            for (var pick = 0; pick < rows.Length; pick++)
            {
                var row = rows[(int)(random.NextUInt64() % (ulong)rows.Length)];
                var sum = 0d;
                for (var s = 0; s < row.Ai.Length; s++)
                    sum += row.Ai[(int)(random.NextUInt64() % (ulong)row.Ai.Length)];
                numerator += sum / row.Ai.Length;
                denominator += row.ReferenceCompensated;
            }

            samples[repetition] = numerator / denominator;
        }

        Array.Sort(samples);
        var lower = samples[Math.Max(0, (int)Math.Ceiling(0.05d * Repetitions) - 1)];
        var upper = samples[Math.Min(Repetitions - 1, (int)Math.Ceiling(0.975d * Repetitions) - 1)];
        return (point, lower, upper);
    }

    private static ulong Seed(string stream)
    {
        var hash = 14_695_981_039_346_656_037UL;
        foreach (var character in "ratio|" + stream)
        {
            hash ^= character;
            hash *= 1_099_511_628_211UL;
        }

        return hash;
    }
}

