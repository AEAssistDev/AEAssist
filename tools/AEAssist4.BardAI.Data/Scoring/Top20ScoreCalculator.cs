using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.BardAI.Data.Top20;

namespace AEAssist4.BardAI.Data.Scoring;

/// <summary>
/// R0.3 的计分与统计实现（`brd-top20-score-v1`）：等权 ratio of means、按 report 聚类的配对 bootstrap、
/// 单侧 95 % 下界取 5 % 分位、多战斗 Holm 校正、KPI 按方向取界、容差在同一份重采样样本上重算。
/// <para>
/// 判据里的每一个算术选择都在 <c>docs/contracts/brd-top20-score-v1.md</c> 写死；
/// 改这里必须同步改契约与反例测试。缺声明 / 缺证书一律 `UNTESTED`，不补 0、不猜默认阈值。
/// </para>
/// </summary>
public static class Top20ScoreCalculator
{
    /// <summary>报告 schema。</summary>
    public const string Schema = "brd-top20-score-v1";

    /// <summary>报告版本。</summary>
    public const int Version = 1;

    /// <summary>唯一接受的清单 schema。</summary>
    public const string ManifestSchema = "brd-top20-manifest";

    /// <summary>唯一接受的清单版本。</summary>
    public const int ManifestVersion = 1;

    /// <summary>算报告；输入不合法直接抛（调用方转成退出码 2）。</summary>
    public static Top20ScoreReport Run(Top20ScoreRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = request.Settings ?? new Top20ScoreSettings();
        ValidateSettings(settings);

        var manifest = Top20ScoreManifest.Read(request.ManifestPath);
        var resultRows = Top20ScoreInput.Read(request.ResultsPath);
        var exclusions = new List<Top20ScoreExclusion>();

        var references = new Dictionary<string, Top20ScoreInputRow>(StringComparer.Ordinal);
        var aiByParse = new Dictionary<string, List<Top20ScoreInputRow>>(StringComparer.Ordinal);
        var modelHashes = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var row in resultRows)
        {
            if (row.Side == Top20ScoreSides.Reference)
            {
                if (!references.TryAdd(row.ParseId, row))
                    throw new InvalidDataException($"results contain more than one reference row for parse '{row.ParseId}'.");
                continue;
            }

            modelHashes.Add(row.ModelHash);
            if (!aiByParse.TryGetValue(row.ParseId, out var list))
                aiByParse[row.ParseId] = list = [];
            if (list.Any(existing => existing.Seed == row.Seed))
                throw new InvalidDataException($"results contain two ai rows for parse '{row.ParseId}' seed {row.Seed}.");
            list.Add(row);
        }

        var manifestByParse = new Dictionary<string, Top20ScoreManifestRow>(StringComparer.Ordinal);
        foreach (var row in manifest.Rows)
        {
            if (!manifestByParse.TryAdd(row.ParseId, row))
                throw new InvalidDataException($"manifest contains duplicate parse '{row.ParseId}'.");
        }

        foreach (var parseId in aiByParse.Keys.Concat(references.Keys).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal))
        {
            if (!manifestByParse.ContainsKey(parseId))
                exclusions.Add(new Top20ScoreExclusion(parseId, "not-in-manifest",
                    "the results name a parse the frozen manifest does not list"));
        }

        var environmentMismatches = new List<string>();
        var pairs = new List<Pair>();
        foreach (var row in manifestByParse.Values.OrderBy(item => item.ParseId, StringComparer.Ordinal))
        {
            if (!references.TryGetValue(row.ParseId, out var reference))
            {
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "no-reference-side",
                    "the observed-trajectory (A) row is missing; nothing is filled in its place"));
                continue;
            }

            if (!aiByParse.TryGetValue(row.ParseId, out var aiRows) || aiRows.Count == 0)
            {
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "no-ai-side",
                    "no multi-seed AI rows; the pair cannot be formed"));
                continue;
            }

            if (!string.Equals(reference.EnvironmentHash, row.EnvironmentHash, StringComparison.Ordinal))
            {
                environmentMismatches.Add(row.ParseId);
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "environment-mismatch",
                    $"reference environment {Short(reference.EnvironmentHash)} != manifest {Short(row.EnvironmentHash)}"));
                continue;
            }

            var mismatchedSeed = aiRows.FirstOrDefault(ai => !string.Equals(ai.EnvironmentHash, row.EnvironmentHash, StringComparison.Ordinal));
            if (mismatchedSeed is not null)
            {
                environmentMismatches.Add(row.ParseId);
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "environment-mismatch",
                    $"ai seed {mismatchedSeed.Seed} environment {Short(mismatchedSeed.EnvironmentHash)} != manifest {Short(row.EnvironmentHash)}"));
                continue;
            }

            if (request.PartyWeight != 0d && reference.PartyDelta is null)
            {
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "party-term-missing",
                    "reference row carries no dPartyDelta while --party-weight is non-zero; the weighted pair is not comparable"));
                continue;
            }

            var referenceDelta = reference.PartyDelta ?? 0d;
            var referenceValue = reference.Personal + (request.PartyWeight * referenceDelta);
            if (!(referenceValue > 0d))
            {
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "reference-nonpositive",
                    FormattableString.Invariant($"reference value {referenceValue:R} is not positive; the ratio would be unbounded")));
                continue;
            }

            var seeds = aiRows.OrderBy(ai => ai.Seed).ToList();
            // AI 侧同一条判据：任一个 seed 缺 `dPartyDelta` 就不能加权——半个 seed 是 0、半个是实测，平均出来的数没有含义。
            var seedMissingDelta = request.PartyWeight != 0d
                ? seeds.FirstOrDefault(ai => ai.PartyDelta is null)
                : null;
            if (seedMissingDelta is not null)
            {
                exclusions.Add(new Top20ScoreExclusion(row.ParseId, "party-term-missing",
                    $"ai seed {seedMissingDelta.Seed} carries no dPartyDelta while --party-weight is non-zero; the weighted pair is not comparable"));
                continue;
            }

            var aiValues = new double[seeds.Count];
            for (var index = 0; index < seeds.Count; index++)
                aiValues[index] = seeds[index].Personal + (request.PartyWeight * seeds[index].PartyDelta.GetValueOrDefault());

            pairs.Add(new Pair(row, referenceValue, reference.Metrics, aiValues, seeds));
        }

        var clusters = BuildClusters(pairs);
        var damage = Ratio(pairs, clusters, settings, "damage");
        var durationNormalized = DurationNormalizedRatio(pairs);

        var fights = new List<Top20ScoreFight>();
        var fightNames = pairs.Select(pair => pair.Row.Fight).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
        if (settings.PrimarySuperiorityFight is not null && !fightNames.Contains(settings.PrimarySuperiorityFight, StringComparer.Ordinal))
            throw new ArgumentException(
                $"--primary-fight '{settings.PrimarySuperiorityFight}' is not present in the scored pairs ({string.Join(',', fightNames)}).");

        var rawPValues = new List<(string Fight, double PValue, Top20ScoreRatio Ratio)>();
        foreach (var fight in fightNames)
        {
            var fightPairs = pairs.Where(pair => string.Equals(pair.Row.Fight, fight, StringComparison.Ordinal)).ToList();
            rawPValues.Add((fight, SuperiorityPValue(fightPairs, clusters, settings, fight), Ratio(fightPairs, clusters, settings, "fight|" + fight)));
        }

        var adjusted = Adjust(rawPValues, settings.PrimarySuperiorityFight);
        foreach (var item in rawPValues)
        {
            var adjustedP = adjusted[item.Fight];
            fights.Add(new Top20ScoreFight(
                item.Fight,
                item.Ratio,
                item.PValue,
                adjustedP,
                adjustedP < (1d - settings.Level) && item.Ratio.LowerOneSided > settings.ExceedThreshold));
        }

        var kpis = ComputeKpis(pairs, clusters, settings, request.KpiDeclarations, exclusions);
        var precision = ComputePrecision(pairs, clusters, settings, fightNames);

        var damageGatePassed = double.IsFinite(damage.Point) && damage.LowerOneSided >= settings.DamageGate;
        var modelError = request.ModelErrorCertificate;
        var certifiedLower = modelError is null
            ? double.NaN
            : damage.LowerOneSided * (1d - modelError.AiRelativeError) / (1d + modelError.ReferenceRelativeError);
        var certifiedPass = modelError is not null && double.IsFinite(certifiedLower) && certifiedLower >= settings.DamageGate;
        var superiority = fights.FirstOrDefault(fight => fight.SuperioritySignificant);

        var claims = new Top20ScoreClaims(
            damageGatePassed ? (modelError is null ? "in-model-only" : certifiedPass ? "near" : "below-gate-after-error") : "below-gate",
            superiority is null ? "not-established" : "exceed",
            FormattableString.Invariant(
                $"R={damage.Point:R} oneSided95Lower={damage.LowerOneSided:R} twoSided95=[{damage.LowerTwoSided:R},{damage.UpperTwoSided:R}] gate={settings.DamageGate:R} certifiedLower={(modelError is null ? "n/a" : certifiedLower.ToString("R"))} durationNormalizedRatio={durationNormalized:R} multiplicity={(settings.PrimarySuperiorityFight is null ? "holm" : "primary:" + settings.PrimarySuperiorityFight)}"),
            manifest.SealedAvailable);

        var gates = BuildGates(
            manifest, resultRows.Count, pairs, clusters, environmentMismatches, modelHashes, damage,
            damageGatePassed, certifiedPass, modelError, kpis, request.KpiDeclarations, fights, settings);

        var parses = pairs
            .OrderBy(pair => pair.Row.ParseId, StringComparer.Ordinal)
            .Select(pair => new Top20ScoreParseRow(
                pair.Row.ParseId,
                pair.Row.ReportGroup,
                pair.Row.Set,
                pair.Row.Fight,
                pair.Row.Split,
                pair.Ai.Length,
                pair.Reference,
                pair.AiAverage,
                pair.AiAverage / pair.Reference,
                pair.Row.DurationMs <= 0 ? double.NaN : (pair.AiAverage / pair.Row.DurationMs) / (pair.Reference / pair.Row.DurationMs)))
            .ToList();

        var report = new Top20ScoreReport(
            Schema,
            Version,
            request.GeneratedOn,
            new Top20ScoreSettingsLink(
                settings.Repetitions,
                settings.Level,
                settings.DamageGate,
                settings.ExceedThreshold,
                settings.BootstrapSeed,
                settings.PrimarySuperiorityFight,
                request.PartyWeight,
                ThresholdsFrozen: false),
            new Top20ScoreInputs(
                manifest.Schema,
                manifest.DatasetHash,
                Normalize(request.ResultsPath),
                resultRows.Count,
                pairs.Count,
                clusters.Count,
                manifest.Rows.Count(row => string.Equals(row.Split, "sealed", StringComparison.Ordinal)),
                manifest.Rows.Count(row => !string.Equals(row.Split, "sealed", StringComparison.Ordinal))),
            damage,
            durationNormalized,
            fights,
            kpis,
            parses,
            precision,
            claims,
            gates,
            exclusions,
            new Top20ScoreBoundary("none", "none", "report", "none", ReadFiles(request)),
            string.Empty);

        return report with { SettingsHash = ComputeSettingsHash(report) };
    }

    /// <summary>设置回执的 hash（camelCase、缩进、UTF-8 无 BOM、SHA256 小写 hex）。</summary>
    public static string ComputeSettingsHash(Top20ScoreReport report)
    {
        var digestInput = new
        {
            schema = report.Schema,
            version = report.Version,
            settings = report.Settings,
            inputs = new
            {
                manifestSchema = report.Inputs.ManifestSchema,
                manifestDatasetHash = report.Inputs.ManifestDatasetHash,
                resultRows = report.Inputs.ResultRows,
                parsesJoined = report.Inputs.ParsesJoined,
            },
            damage = report.Damage,
            durationNormalized = report.DurationNormalized,
            fights = report.Fights,
            kpis = report.Kpis,
            claims = report.Claims,
            gates = report.Gates,
            exclusions = report.Exclusions,
        };
        var json = JsonSerializer.Serialize(digestInput, Top20ScoreJson.Options);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private static void ValidateSettings(Top20ScoreSettings settings)
    {
        if (settings.Repetitions < 100)
            throw new ArgumentOutOfRangeException(nameof(settings), settings.Repetitions, "Repetitions must be at least 100.");
        if (settings.Level is <= 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(settings), settings.Level, "Level must be in (0, 1).");
        if (!(settings.DamageGate > 0) || !double.IsFinite(settings.DamageGate))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.DamageGate, "DamageGate must be positive and finite.");
        if (!double.IsFinite(settings.ExceedThreshold))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.ExceedThreshold, "ExceedThreshold must be finite.");
    }

    private static IReadOnlyList<string> ReadFiles(Top20ScoreRequest request)
    {
        var files = new List<string> { Normalize(request.ManifestPath), Normalize(request.ResultsPath) };
        if (request.ModelErrorCertificatePath is not null)
            files.Add(Normalize(request.ModelErrorCertificatePath));
        if (request.KpiDeclarationsPath is not null)
            files.Add(Normalize(request.KpiDeclarationsPath));
        return files;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static string Short(string hash) => hash.Length <= 8 ? hash : hash[..8];

    // 一对样本：人类观测侧的值 + AI 同环境多 seed 的值。参考侧 KPI 快照一并带上，
    // KPI 的"两侧配对"与主分用同一份 parse 集合，不另建一份样本。
    private sealed record Pair(
        Top20ScoreManifestRow Row,
        double Reference,
        IReadOnlyDictionary<string, double> ReferenceMetrics,
        double[] Ai,
        IReadOnlyList<Top20ScoreInputRow> Seeds)
    {
        public double AiAverage
        {
            get
            {
                var sum = 0d;
                foreach (var value in Ai)
                    sum += value;
                return sum / Ai.Length;
            }
        }
    }

    private static List<(string Id, List<Pair> Pairs)> BuildClusters(List<Pair> pairs) =>
        pairs.GroupBy(pair => pair.Row.ReportGroup, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (group.Key, group.OrderBy(pair => pair.Row.ParseId, StringComparer.Ordinal).ToList()))
            .ToList();

    // 等权 ratio of means：R = Σ w·A / Σ w·H，w = 1/N（等权），重采样单位是**整份 report**。
    private static Top20ScoreRatio Ratio(
        IReadOnlyList<Pair> pairs,
        List<(string Id, List<Pair> Pairs)> clusters,
        Top20ScoreSettings settings,
        string streamKey)
    {
        if (pairs.Count == 0)
            return new Top20ScoreRatio(double.NaN, double.NaN, double.NaN, double.NaN, 0, 0);

        var point = PointRatio(pairs);
        // 重采样的簇**只由传进来的这批 pair 现分**：旧实现从全集的簇里抽，簇里还带着别的战斗 / 被截断前的 seed，
        // 子集区间（逐战斗、精度阶梯）因此读到了不属于自己的样本。
        var usedClusters = ClustersOf(pairs);
        var means = new double[settings.Repetitions];
        // 每个统计量一条独立流：报告里的 R 与"某场战斗的 R"不会因为多算了一场而各自漂移。
        var random = new ScoreRandom((ulong)settings.BootstrapSeed ^ ScoreRandom.SeedFor("ratio|" + streamKey));
        for (var repetition = 0; repetition < settings.Repetitions; repetition++)
            means[repetition] = ResampledRatio(usedClusters, random);

        Array.Sort(means);
        return new Top20ScoreRatio(
            point,
            Quantile(means, Top20ScoreQuantiles.OneSidedLowerPercent),
            Quantile(means, Top20ScoreQuantiles.TwoSidedUpperPercent),
            Quantile(means, Top20ScoreQuantiles.TwoSidedLowerPercent),
            usedClusters.Count,
            pairs.Count);
    }

    // 把一批 pair 按 report 现分簇：重采样单位是整份 report（它名下的 pair 一起进出）。
    private static List<List<Pair>> ClustersOf(IReadOnlyList<Pair> pairs) =>
        pairs.GroupBy(pair => pair.Row.ReportGroup, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.OrderBy(pair => pair.Row.ParseId, StringComparer.Ordinal).ToList())
            .ToList();

    // 一次嵌套 bootstrap：先抽 report 簇，再在每个被抽中的 pair 内重抽 seed。
    // AI 的 seed 噪声因此进入区间，而不是把 seed 均值当成零误差的常数（交付计划 §W5 的要求）。
    private static double ResampledRatio(List<List<Pair>> clusters, ScoreRandom random)
    {
        var numerator = 0d;
        var denominator = 0d;
        for (var pick = 0; pick < clusters.Count; pick++)
        {
            foreach (var pair in clusters[random.NextIndex(clusters.Count)])
            {
                var sum = 0d;
                for (var draw = 0; draw < pair.Ai.Length; draw++)
                    sum += pair.Ai[random.NextIndex(pair.Ai.Length)];
                numerator += sum / pair.Ai.Length;
                denominator += pair.Reference;
            }
        }

        return denominator == 0d ? double.NaN : numerator / denominator;
    }

    private static double PointRatio(IReadOnlyList<Pair> pairs)
    {
        var numerator = 0d;
        var denominator = 0d;
        foreach (var pair in pairs)
        {
            numerator += pair.AiAverage;
            denominator += pair.Reference;
        }

        return denominator == 0d ? double.NaN : numerator / denominator;
    }

    // 时长归一化的敏感度读数：把每份 parse 先除以自己的时长再算 ratio of means。
    // 只作敏感性，不改主判据（主判据永远是总伤害比）。
    private static double DurationNormalizedRatio(IReadOnlyList<Pair> pairs)
    {
        var numerator = 0d;
        var denominator = 0d;
        foreach (var pair in pairs)
        {
            if (pair.Row.DurationMs <= 0)
                return double.NaN;
            numerator += pair.AiAverage / pair.Row.DurationMs;
            denominator += pair.Reference / pair.Row.DurationMs;
        }

        return denominator == 0d ? double.NaN : numerator / denominator;
    }

    // 单侧优效 p 值：`(1 + #{R* <= 阈值}) / (B + 1)`。恰好全等时给 1.0 而不是 0——
    // "样本一模一样"不是优效证据。
    private static double SuperiorityPValue(
        IReadOnlyList<Pair> pairs,
        List<(string Id, List<Pair> Pairs)> clusters,
        Top20ScoreSettings settings,
        string fight)
    {
        if (pairs.Count == 0)
            return 1d;

        var usedClusters = ClustersOf(pairs);
        var random = new ScoreRandom((ulong)settings.BootstrapSeed ^ ScoreRandom.SeedFor("superiority|" + fight));
        var atOrBelow = 0;
        for (var repetition = 0; repetition < settings.Repetitions; repetition++)
        {
            if (ResampledRatio(usedClusters, random) <= settings.ExceedThreshold)
                atOrBelow++;
        }

        return (atOrBelow + 1d) / (settings.Repetitions + 1d);
    }

    // Holm（默认）或预注册的单一主优效战斗：主战斗不做多重校正，其余战斗一律不参与优效主张。
    private static Dictionary<string, double> Adjust(
        IReadOnlyList<(string Fight, double PValue, Top20ScoreRatio Ratio)> rawPValues,
        string? primaryFight)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (rawPValues.Count == 0)
            return result;

        if (primaryFight is not null)
        {
            result[primaryFight] = rawPValues.First(item => string.Equals(item.Fight, primaryFight, StringComparison.Ordinal)).PValue;
            foreach (var item in rawPValues)
                result.TryAdd(item.Fight, 1d);
            return result;
        }

        var ordered = rawPValues.OrderBy(item => item.PValue).ThenBy(item => item.Fight, StringComparer.Ordinal).ToList();
        var running = 0d;
        for (var index = 0; index < ordered.Count; index++)
        {
            var scaled = Math.Min(1d, (ordered.Count - index) * ordered[index].PValue);
            running = Math.Max(running, scaled);
            result[ordered[index].Fight] = running;
        }

        return result;
    }

    private static IReadOnlyList<Top20ScoreKpi> ComputeKpis(
        IReadOnlyList<Pair> pairs,
        List<(string Id, List<Pair> Pairs)> clusters,
        Top20ScoreSettings settings,
        Top20ScoreKpiDeclarations? declarations,
        List<Top20ScoreExclusion> exclusions)
    {
        var results = new List<Top20ScoreKpi>();
        if (declarations is null)
            return results;

        foreach (var declaration in declarations.Kpis)
        {
            var usable = new List<(Pair Pair, double Ai, double Reference)>();
            var missingReference = 0;
            var missingAi = 0;
            foreach (var pair in pairs)
            {
                if (!pair.ReferenceMetrics.TryGetValue(declaration.Id, out var referenceValue))
                {
                    missingReference++;
                    continue;
                }

                if (pair.Seeds.Any(seed => !seed.Metrics.ContainsKey(declaration.Id)))
                {
                    missingAi++;
                    continue;
                }

                var ai = 0d;
                foreach (var seed in pair.Seeds)
                    ai += seed.Metrics[declaration.Id];
                usable.Add((pair, ai / pair.Seeds.Count, referenceValue));
            }

            if (usable.Count == 0)
            {
                results.Add(new Top20ScoreKpi(declaration.Id, declaration.Direction, declaration.ToleranceKind,
                    declaration.Tolerance, double.NaN, double.NaN, double.NaN, false));
                exclusions.Add(new Top20ScoreExclusion("-", "kpi-no-samples",
                    $"kpi '{declaration.Id}': no parse carries both sides (reference missing {missingReference}, ai missing {missingAi})"));
                continue;
            }

            var clusterIds = usable.Select(item => item.Pair.Row.ReportGroup).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            var usedClusters = clusters.Where(cluster => clusterIds.Contains(cluster.Id)).ToList();
            // 每个 KPI 样本按 parse 建索引：重采样抽到 report 后，把它名下这些 parse 的配对值放回来。
            var byParse = usable.ToDictionary(item => item.Pair.Row.ParseId, StringComparer.Ordinal);
            var random = new ScoreRandom((ulong)settings.BootstrapSeed ^ ScoreRandom.SeedFor("kpi|" + declaration.Id));
            var differences = new double[settings.Repetitions];
            var buffer = new List<(double Ai, double Reference)>();
            for (var repetition = 0; repetition < settings.Repetitions; repetition++)
            {
                buffer.Clear();
                for (var pick = 0; pick < usedClusters.Count; pick++)
                {
                    foreach (var pair in usedClusters[random.NextIndex(usedClusters.Count)].Pairs)
                    {
                        if (byParse.TryGetValue(pair.Row.ParseId, out var item))
                            buffer.Add((item.Ai, item.Reference));
                    }
                }

                differences[repetition] = GatedDifference(buffer, declaration);
            }

            Array.Sort(differences);
            var aiSum = 0d;
            var referenceSum = 0d;
            foreach (var item in usable)
            {
                aiSum += item.Ai;
                referenceSum += item.Reference;
            }

            var referenceMean = referenceSum / usable.Count;
            var point = (aiSum / usable.Count) - referenceMean;
            var bound = declaration.Direction == Top20ScoreDirections.AtLeast
                ? Quantile(differences, Top20ScoreQuantiles.OneSidedLowerPercent)
                : Quantile(differences, Top20ScoreQuantiles.TwoSidedUpperPercent);
            var tolerance = declaration.ToleranceKind == Top20ScoreToleranceKinds.ReferenceRelative
                ? declaration.Tolerance * Math.Abs(referenceMean)
                : declaration.Tolerance;
            // bound 已经含容差：判定只和 0 比。
            var pass = declaration.Direction == Top20ScoreDirections.AtLeast ? bound >= 0d : bound <= 0d;

            results.Add(new Top20ScoreKpi(declaration.Id, declaration.Direction, declaration.ToleranceKind,
                declaration.Tolerance, point, bound, referenceMean, pass));
        }

        return results;
    }

    // 容差依赖参考均值时，必须在**同一份**重采样样本上重算：这里每轮都用自己的参考均值，
    // 不把点估计的参考均值当成零误差常数。返回的是"差值扣掉容差"后的样本，
    // 这样分位数直接给出含容差的下界（atLeast 取 5 % 分位，atMost 取 97.5 % 分位）。
    private static double GatedDifference(
        IReadOnlyList<(double Ai, double Reference)> buffer,
        Top20ScoreKpiDeclaration declaration)
    {
        if (buffer.Count == 0)
            return double.NegativeInfinity;

        var aiSum = 0d;
        var referenceSum = 0d;
        foreach (var item in buffer)
        {
            aiSum += item.Ai;
            referenceSum += item.Reference;
        }

        var referenceMean = referenceSum / buffer.Count;
        var difference = (aiSum - referenceSum) / buffer.Count;
        var tolerance = declaration.ToleranceKind == Top20ScoreToleranceKinds.ReferenceRelative
            ? declaration.Tolerance * Math.Abs(referenceMean)
            : declaration.Tolerance;
        return declaration.Direction == Top20ScoreDirections.AtLeast ? difference + tolerance : difference - tolerance;
    }

    // 精度阶梯：同一批 report、逐级加 seed，看半宽有没有真的缩小。
    // 报告里 `parses` 与 `clusters` 一起给出——加 seed 缩不小"报告太少"撑起来的区间。
    private static IReadOnlyList<Top20ScorePrecisionRow> ComputePrecision(
        IReadOnlyList<Pair> pairs,
        List<(string Id, List<Pair> Pairs)> clusters,
        Top20ScoreSettings settings,
        IReadOnlyList<string> fightNames)
    {
        var rows = new List<Top20ScorePrecisionRow>();
        foreach (var fight in fightNames)
        {
            var fightPairs = pairs.Where(pair => string.Equals(pair.Row.Fight, fight, StringComparison.Ordinal)).ToList();
            if (fightPairs.Count == 0)
                continue;

            var ladder = new SortedSet<int>();
            for (var seedCount = 1; seedCount <= fightPairs.Max(pair => pair.Ai.Length); seedCount *= 2)
                ladder.Add(seedCount);
            ladder.Add(fightPairs.Min(pair => pair.Ai.Length));

            foreach (var seedCount in ladder.Where(count => count <= fightPairs.Min(pair => pair.Ai.Length)))
            {
                var truncated = fightPairs
                    .Select(pair => pair with { Ai = pair.Ai.Take(seedCount).ToArray() })
                    .ToList();
                var ratio = Ratio(truncated, clusters, settings, "precision|" + fight + "|" + seedCount);
                rows.Add(new Top20ScorePrecisionRow(fight, seedCount, ratio.Point, ratio.LowerOneSided, ratio.PrecisionHalfWidth));
            }
        }

        return rows;
    }

    private static IReadOnlyList<Top20ScoreGate> BuildGates(
        Top20ScoreManifest manifest,
        int resultRows,
        IReadOnlyList<Pair> pairs,
        List<(string Id, List<Pair> Pairs)> clusters,
        List<string> environmentMismatches,
        SortedSet<string> modelHashes,
        Top20ScoreRatio damage,
        bool damageGatePassed,
        bool certifiedPass,
        Top20ModelErrorCertificate? modelError,
        IReadOnlyList<Top20ScoreKpi> kpis,
        Top20ScoreKpiDeclarations? declarations,
        IReadOnlyList<Top20ScoreFight> fights,
        Top20ScoreSettings settings)
    {
        return
        [
            new Top20ScoreGate("manifest-schema", true,
                manifest.Schema == ManifestSchema && manifest.Version == ManifestVersion ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                $"schema={manifest.Schema} version={manifest.Version} dataset={Short(manifest.DatasetHash)}"),

            new Top20ScoreGate("paired-identity", true,
                environmentMismatches.Count == 0 && modelHashes.Count <= 1 ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                FormattableString.Invariant(
                    $"rows={resultRows} pairs={pairs.Count} environmentMismatches={environmentMismatches.Count} modelHashes={modelHashes.Count}")),

            new Top20ScoreGate("report-clustering", true,
                clusters.Count > 0 && clusters.All(cluster => cluster.Pairs.Count > 0) ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                FormattableString.Invariant(
                    $"clusters={clusters.Count} pairs={pairs.Count}; resampling draws whole report clusters and keeps seeds inside a parse")),

            new Top20ScoreGate("one-sided-quantile", true,
                Top20ScoreQuantiles.OneSidedLowerPercent != Top20ScoreQuantiles.TwoSidedLowerPercent ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                FormattableString.Invariant(
                    $"oneSidedBound={Top20ScoreQuantiles.OneSidedLowerPercent}% quantile; twoSidedInterval=[{Top20ScoreQuantiles.TwoSidedLowerPercent}%,{Top20ScoreQuantiles.TwoSidedUpperPercent}%]")),

            new Top20ScoreGate("unrounded-threshold", true,
                Top20GateStatus.Pass,
                FormattableString.Invariant(
                    $"gate={settings.DamageGate:R} compared with lower={damage.LowerOneSided:R} on unrounded values; display rounding never produces >= gate")),

            new Top20ScoreGate("damage-lower-bound", true,
                damageGatePassed ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                FormattableString.Invariant($"R={damage.Point:R} lower95={damage.LowerOneSided:R} gate={settings.DamageGate:R}")),

            new Top20ScoreGate("multiplicity", true,
                settings.PrimarySuperiorityFight is null || fights.Any(fight => string.Equals(fight.Fight, settings.PrimarySuperiorityFight, StringComparison.Ordinal))
                    ? Top20GateStatus.Pass
                    : Top20GateStatus.Fail,
                $"{fights.Count} fight(s); {(settings.PrimarySuperiorityFight is null ? "Holm over all fights" : "pre-registered primary fight " + settings.PrimarySuperiorityFight)}"),

            new Top20ScoreGate("kpi-declarations", true,
                declarations is null ? Top20GateStatus.Untested : Top20GateStatus.Pass,
                declarations is null
                    ? "no --kpis file: KPI directions and tolerances are not declared, so no KPI is judged"
                    : FormattableString.Invariant($"declared={declarations.Kpis.Count} judged={kpis.Count} pass={kpis.Count(kpi => kpi.Pass)}")),

            modelError is null
                ? new Top20ScoreGate("model-error-certificate", false, Top20GateStatus.Untested,
                    "no --model-error certificate: only in-model results are published, no damage certification")
                : new Top20ScoreGate("model-error-certificate", true,
                    certifiedPass ? Top20GateStatus.Pass : Top20GateStatus.Fail,
                    FormattableString.Invariant(
                        $"domain={modelError.Domain} aiError={modelError.AiRelativeError:R} referenceError={modelError.ReferenceRelativeError:R} certifiedLower={(damage.LowerOneSided * (1d - modelError.AiRelativeError) / (1d + modelError.ReferenceRelativeError)):R} gate={settings.DamageGate:R}")),

            new Top20ScoreGate("sealed-domain", false,
                manifest.SealedAvailable ? Top20GateStatus.Pass : Top20GateStatus.NotApplicable,
                manifest.SealedAvailable
                    ? "manifest declares sealed parses"
                    : "manifest declares sealedAvailable=false: claims cover the dev domain only and never a sealed certification"),

            new Top20ScoreGate("thresholds-frozen", false, Top20GateStatus.Untested,
                "0.98 / 1.00 / tolerances are still the review's to-be-frozen targets; no versioned threshold document exists yet"),
        ];
    }

    private static double Quantile(double[] sorted, double percent)
    {
        if (sorted.Length == 0)
            return double.NaN;
        var rank = (int)Math.Ceiling(percent / 100d * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
