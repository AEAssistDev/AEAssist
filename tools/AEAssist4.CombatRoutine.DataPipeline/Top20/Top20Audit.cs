using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 离线审计：只读本地 v2 缓存，把三个参考集解析成一份冻结清单。
/// 不联网、不读凭据、不写语料；任何「不认识」都记成 unknown + 原因，绝不当 0 或默认值。
/// </summary>
public static class Top20Audit
{
    /// <summary>清单 schema 名。</summary>
    public const string Schema = "brd-top20-manifest";

    /// <summary>清单 schema 版本。</summary>
    public const int Version = 1;

    /// <summary>身份命中率下限；低于它的缓存不认作同一场战斗。</summary>
    public const double MinimumIdentityHitRate = 0.99d;

    /// <summary>清单输出里 EnvironmentSpec 尚缺的维度。</summary>
    public const string EnvironmentMissing =
        "target-lifecycles,target-geometry,party-buff-windows,potion-conditions,prepull-state,player-control-state";

    /// <summary>跑一次审计。语料或序列文件缺失是用法/语料错误（调用方退出码 2），行级问题记进清单。</summary>
    public static Top20AuditResult Run(Top20AuditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Directory.Exists(request.Corpus))
            throw new InvalidDataException($"corpus not found: {request.Corpus}");

        var corpus = Path.GetFullPath(request.Corpus);
        var schedulesDirectory = request.SchedulesDirectory ?? Top20Declarations.DefaultSchedules;
        var declarations = ResolveDeclarations(request.Sets);

        var index = IndexCacheDirectories(corpus);
        var sourceFiles = new SortedDictionary<string, Top20SourceFile>(StringComparer.Ordinal);
        var rows = new List<Top20ManifestRow>();
        var exclusions = new List<Top20Exclusion>();
        var setSections = new List<Top20SetSection>();
        var identities = new Dictionary<string, SetIdentity>(StringComparer.Ordinal);
        var referencedKeys = new HashSet<(string Report, int Fight)>();

        foreach (var declaration in declarations)
        {
            var identity = ReadIdentity(declaration, schedulesDirectory, sourceFiles);
            identities.Add(declaration.Set, identity);

            var sequencesRelative = declaration.Set + "/reference-sequences.jsonl";
            var sequencesPath = Path.Combine(corpus, declaration.Set, "reference-sequences.jsonl");
            if (!File.Exists(sequencesPath))
                throw new InvalidDataException($"reference sequences not found: {sequencesPath}");

            sourceFiles[sequencesRelative] = Top20CacheScan.Describe(corpus, sequencesPath);
            var sequences = FflogsReferenceSequences.Read(sequencesPath, sequencesRelative);

            var setRows = 0;
            var setExclusions = 0;
            foreach (var sequence in sequences)
            {
                referencedKeys.Add((sequence.ReportCode, sequence.FightId));
                var (row, exclusion) = BuildRow(corpus, index, identity, sequence);
                if (row is not null)
                {
                    rows.Add(row);
                    setRows++;
                }
                else
                {
                    exclusions.Add(exclusion!);
                    setExclusions++;
                }
            }

            var independentReports = rows
                .Where(row => string.Equals(row.Identity.Set, declaration.Set, StringComparison.Ordinal))
                .Select(row => row.Identity.Report)
                .Distinct(StringComparer.Ordinal)
                .Count();

            setSections.Add(new Top20SetSection(
                Set: declaration.Set,
                Fight: declaration.Fight,
                ReferenceFile: sequencesRelative,
                SequencesSeen: sequences.Count,
                RowsIncluded: setRows,
                RowsExcluded: setExclusions,
                IndependentReports: independentReports,
                Encounter: identity.Encounter,
                Zone: identity.Zone,
                Patch: identity.Patch));
        }

        var splits = BuildSplits(rows);
        var clusters = BuildClusters(rows);
        var incomplete = index.Values
            .SelectMany(entries => entries)
            .Where(entry => entry.Missing.Count > 0 || entry.MetaError is not null)
            .Select(entry => new Top20IncompleteCache(entry.RelativePath, MissingOf(entry)))
            .OrderBy(item => item.Path, StringComparer.Ordinal)
            .ToList();
        var unused = index
            .Where(pair => !referencedKeys.Contains(pair.Key))
            .OrderBy(pair => pair.Key.Report, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.Fight)
            .Select(pair => new Top20UnusedCache(
                pair.Key.Report,
                pair.Key.Fight,
                pair.Value.Select(entry => entry.RelativePath).OrderBy(path => path, StringComparer.Ordinal).ToList()))
            .ToList();

        var sourceSection = new Top20SourceSection(
            CorpusRoot: request.Corpus,
            SourceCommit: string.IsNullOrEmpty(request.SourceCommit)
                ? new Top20DeclaredText(Top20Knownness.Unknown, null, null, "not provided (--source-commit)")
                : new Top20DeclaredText(Top20Knownness.Declared, request.SourceCommit, "cli:--source-commit", null),
            SourceWorktree: request.SourceWorktree,
            Files: sourceFiles.Values.ToList(),
            CacheDirectories: index.Sum(pair => pair.Value.Count),
            IncompleteCacheDirectories: incomplete,
            UnusedCacheKeys: unused);

        var boundary = new Top20Boundary(
            NetworkAccess: "none",
            CredentialsRead: "none",
            CorpusWrites: "none",
            ReadFileKinds: ["meta.json", "actors.json", "events.jsonl", "reference-sequences.jsonl", "schedule.json"]);

        var counts = new Top20Counts(
            SequencesSeen: setSections.Sum(section => section.SequencesSeen),
            RowsIncluded: rows.Count,
            RowsExcluded: exclusions.Count,
            ReportClusters: clusters.Reports.Count,
            PlayerClusters: clusters.Players.Count);

        var gates = BuildGates(request, rows, exclusions, setSections, identities, splits, incomplete, boundary, sourceFiles);

        var manifest = new Top20Manifest(
            Schema: Schema,
            Version: Version,
            GeneratedOn: request.GeneratedOn,
            Generator: new Top20Generator(
                Assembly: typeof(Top20Audit).Assembly.GetName().Name ?? "AEAssist4.CombatRoutine.DataPipeline",
                Command: "data audit"),
            Source: sourceSection,
            Sets: setSections,
            Rows: rows,
            Exclusions: exclusions,
            Clusters: clusters,
            Splits: splits,
            Gates: gates,
            Counts: counts,
            Boundary: boundary,
            DatasetHash: string.Empty);

        var exitCode = gates.Any(gate => gate.Required && !string.Equals(gate.Status, Top20GateStatus.Pass, StringComparison.Ordinal))
            ? 1
            : 0;
        return new Top20AuditResult(manifest, exitCode);
    }

    private static IReadOnlyList<Top20SetDeclaration> ResolveDeclarations(IReadOnlyList<string>? requested)
    {
        if (requested is null || requested.Count == 0)
            return Top20Declarations.Sets;

        var resolved = new List<Top20SetDeclaration>();
        foreach (var set in requested)
        {
            var declaration = Top20Declarations.Find(set)
                ?? throw new ArgumentException($"unknown set: {set}");
            if (!resolved.Contains(declaration))
                resolved.Add(declaration);
        }

        return resolved;
    }

    private static SetIdentity ReadIdentity(
        Top20SetDeclaration declaration,
        string schedulesDirectory,
        IDictionary<string, Top20SourceFile> sourceFiles)
    {
        var prefix = schedulesDirectory.Replace('\\', '/') + "/" + declaration.ScheduleFileName;
        var path = Path.Combine(schedulesDirectory, declaration.ScheduleFileName);
        if (!File.Exists(path))
            return new SetIdentity(declaration, prefix, null, $"schedule file missing: {path}");

        var facts = Top20ScheduleReader.Read(path, prefix);
        sourceFiles[prefix] = DescribeFile(prefix, path);

        var mismatches = new List<string>();
        if (facts.Encounter != declaration.Encounter)
            mismatches.Add($"encounter declared {declaration.Encounter?.ToString(CultureInfo.InvariantCulture) ?? "none"} but schedule says {facts.Encounter?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
        if (facts.Zone != declaration.Zone)
            mismatches.Add($"zone declared {declaration.Zone?.ToString(CultureInfo.InvariantCulture) ?? "none"} but schedule says {facts.Zone?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
        if (!string.Equals(facts.Patch, declaration.Patch, StringComparison.Ordinal))
            mismatches.Add($"patch declared {declaration.Patch ?? "none"} but schedule says {facts.Patch ?? "none"}");

        return new SetIdentity(
            declaration,
            prefix,
            facts,
            mismatches.Count == 0 ? null : string.Join("; ", mismatches));
    }

    private static (Top20ManifestRow? Row, Top20Exclusion? Exclusion) BuildRow(
        string corpus,
        IReadOnlyDictionary<(string Report, int Fight), IReadOnlyList<CacheDirectory>> index,
        SetIdentity identity,
        FflogsReferenceSequence sequence)
    {
        var parseId = $"{identity.Declaration.Set}#{sequence.Rank:D2}";
        var key = (sequence.ReportCode, sequence.FightId);
        if (!index.TryGetValue(key, out var directories) || directories.Count == 0)
            return (null, new Top20Exclusion(parseId, identity.Declaration.Set, sequence.Rank, sequence.ReportCode, sequence.FightId, "cache-absent", "no meta.json for this report/fight under the corpus root"));

        var candidates = new List<CandidateScan>();
        var invalid = new List<string>();
        foreach (var directory in directories)
        {
            if (directory.MetaError is not null)
            {
                invalid.Add($"{directory.RelativePath}: {directory.MetaError}");
                continue;
            }

            if (directory.Missing.Count > 0)
            {
                invalid.Add($"{directory.RelativePath}: incomplete ({string.Join(",", directory.Missing)})");
                continue;
            }

            try
            {
                var scan = Top20CacheScan.Scan(corpus, directory.Path, sequence);
                candidates.Add(new CandidateScan(directory, scan));
            }
            catch (InvalidDataException error)
            {
                invalid.Add(error.Message);
            }
        }

        if (candidates.Count == 0)
            return (null, new Top20Exclusion(parseId, identity.Declaration.Set, sequence.Rank, sequence.ReportCode, sequence.FightId, "cache-invalid", string.Join(" | ", invalid)));

        var ordered = candidates
            .OrderByDescending(candidate => candidate.Scan.IdentityHitRate)
            .ThenByDescending(candidate => candidate.Scan.Meta.BardActorId == sequence.BardActorId)
            .ThenBy(candidate => candidate.Directory.RelativePath, StringComparer.Ordinal)
            .ToList();
        var selected = ordered[0];

        if (selected.Scan.IdentityHitRate < MinimumIdentityHitRate)
        {
            return (null, new Top20Exclusion(
                parseId,
                identity.Declaration.Set,
                sequence.Rank,
                sequence.ReportCode,
                sequence.FightId,
                "identity-mismatch",
                FormattableString.Invariant($"best {selected.Scan.IdentityHitRate:F4} at {selected.Directory.RelativePath} is below {MinimumIdentityHitRate:F2}")));
        }

        var eventCountMatches = selected.Scan.Meta.EventCount == selected.Scan.Lines;
        if (!eventCountMatches)
        {
            return (null, new Top20Exclusion(
                parseId,
                identity.Declaration.Set,
                sequence.Rank,
                sequence.ReportCode,
                sequence.FightId,
                "event-count-mismatch",
                string.Create(CultureInfo.InvariantCulture, $"meta says {selected.Scan.Meta.EventCount}, events.jsonl has {selected.Scan.Lines}")));
        }

        if (selected.Scan.Meta.DurationMs <= 0)
            return (null, new Top20Exclusion(parseId, identity.Declaration.Set, sequence.Rank, sequence.ReportCode, sequence.FightId, "duration-missing", "meta durationMs is not positive"));

        var report = sequence.ReportCode;
        var player = string.IsNullOrEmpty(sequence.Player) ? null : sequence.Player;
        var bucket = Top20SplitPlanner.Bucket(report);
        var split = Top20SplitPlanner.SplitFor(bucket);
        var attributes = selected.Scan.Attributes;
        var attributesSource = selected.Scan.CombatantInfoTimestamp is { } timestamp
            ? $"{selected.Directory.RelativePath}/events.jsonl@combatantinfo:{timestamp.ToString(CultureInfo.InvariantCulture)}"
            : null;

        var row = new Top20ManifestRow(
            Identity: new Top20ParseIdentity(
                ParseId: parseId,
                Set: identity.Declaration.Set,
                FightName: identity.Declaration.Fight,
                Rank: sequence.Rank,
                Report: report,
                FightId: sequence.FightId,
                BardActorId: sequence.BardActorId,
                Player: player),
            Fight: new Top20FightFacts(
                StartTimeMs: selected.Scan.Meta.StartTime,
                DurationMs: selected.Scan.Meta.DurationMs,
                Kill: selected.Scan.Meta.Kill,
                Encounter: identity.Encounter,
                Zone: identity.Zone,
                Patch: identity.Patch),
            ReportGroup: "report:" + report,
            PlayerGroup: player is null ? $"bard:actor:{sequence.BardActorId.ToString(CultureInfo.InvariantCulture)}" : "bard:" + player,
            PlayerGroupKnownness: player is null ? Top20Knownness.Unknown : Top20Knownness.Declared,
            Split: split,
            SplitBucket: bucket,
            Cache: new Top20CacheEvidence(
                CachePath: selected.Directory.RelativePath,
                IdentityHitRate: selected.Scan.IdentityHitRate,
                MetaEventCount: selected.Scan.Meta.EventCount,
                ActualEventCount: selected.Scan.Lines,
                EventCountMatches: true,
                SourceFiles: selected.Scan.Files,
                Candidates: ordered
                    .Select(candidate => new Top20CacheCandidate(
                        Path: candidate.Directory.RelativePath,
                        IdentityHitRate: candidate.Scan.IdentityHitRate,
                        MetaBardActorId: candidate.Scan.Meta.BardActorId,
                        Selected: ReferenceEquals(candidate, selected)))
                    .ToList()),
            Environment: Top20EnvironmentBuilder.Build(
                selected.Scan.Environment,
                selected.Scan.Meta.StartTime,
                selected.Scan.Meta.DurationMs,
                sequence.BardActorId,
                selected.Scan.BossActorIds.Count > 0 ? selected.Scan.BossActorIds[0] : null),
            Observations: BuildObservations(selected, attributes, attributesSource),
            Digest: new Top20EventDigest(
                Lines: selected.Scan.Lines,
                Types: selected.Scan.Types,
                FirstTimestampMs: selected.Scan.FirstTimestampMs,
                LastTimestampMs: selected.Scan.LastTimestampMs,
                ActorCount: selected.Scan.ActorCount,
                BossActorIds: selected.Scan.BossActorIds,
                BardCastEvents: selected.Scan.BardCastEvents,
                BardDamageEvents: selected.Scan.BardDamageEvents,
                CombatantInfoPresent: selected.Scan.CombatantInfoPresent));

        return (row, null);
    }

    private static string EnvironmentHash(SetIdentity identity, FflogsReferenceSequence sequence, CandidateScan selected)
    {
        var attributesDigest = selected.Scan.Attributes is { } attributes
            ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join(';', attributes
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => FormattableString.Invariant($"{pair.Key}={pair.Value:G17}"))))))
            : "none";
        var canonical = string.Join(
            '|',
            identity.Declaration.Set,
            InvariantOrNone(identity.Schedule?.Encounter ?? identity.Declaration.Encounter),
            InvariantOrNone(identity.Schedule?.Zone ?? identity.Declaration.Zone),
            identity.Schedule?.Patch ?? identity.Declaration.Patch ?? "none",
            Invariant(selected.Scan.Meta.StartTime),
            Invariant(selected.Scan.Meta.DurationMs),
            Invariant(sequence.BardActorId),
            string.Join(',', selected.Scan.BossActorIds.Select(id => Invariant(id))),
            Invariant(selected.Scan.ActorCount),
            attributesDigest);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static IReadOnlyList<Top20Observation> BuildObservations(
        CandidateScan selected,
        IReadOnlyDictionary<string, double>? attributes,
        string? attributesSource)
    {
        if (attributes is null)
        {
            return
            [
                new Top20Observation("attributes", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", "game-attribute", null, null),
                new Top20Observation("substats", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", "game-attribute", null, null),
                new Top20Observation("main-stat", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", "game-attribute", null, null),
                new Top20Observation("gear", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", "item", null, null),
                new Top20Observation("weapon-damage", Top20Knownness.Unknown, null, "v2 cache does not carry weapon damage; needs an item-level source (R1.3)", "potency", null, null),
                new Top20Observation("food", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", null, null, null),
                new Top20Observation("party-buffs", Top20Knownness.Unknown, null, "no combatantinfo event for the bard actor", null, null, null),
                new Top20Observation("potion", Top20Knownness.Unknown, null, "v2 cache item-use classification lands with R1.3", null, null, null),
            ];
        }

        var substats = Subset(attributes, SubstatNames);
        var missingSubstats = SubstatNames.Where(name => !attributes.ContainsKey(name)).ToList();
        var missingStats = StatNames.Where(name => !attributes.ContainsKey(name)).ToList();

        var observations = new List<Top20Observation>
        {
            missingStats.Count == 0
                ? new Top20Observation("attributes", Top20Knownness.Known, attributesSource, null, "game-attribute", attributes, null)
                : new Top20Observation("attributes", Top20Knownness.Partial, attributesSource, $"combatantinfo carries a subset of stat fields; missing {string.Join(",", missingStats)}", "game-attribute", attributes, null),
        };

        if (substats.Count == SubstatNames.Length)
            observations.Add(new Top20Observation("substats", Top20Knownness.Known, attributesSource, null, "game-attribute", substats, null));
        else if (substats.Count == 0)
            observations.Add(new Top20Observation("substats", Top20Knownness.Unknown, null, $"combatantinfo has none of {string.Join(",", SubstatNames)}", "game-attribute", null, null));
        else
            observations.Add(new Top20Observation("substats", Top20Knownness.Partial, attributesSource, $"combatantinfo is missing {string.Join(",", missingSubstats)}", "game-attribute", substats, null));

        var mainStat = Subset(attributes, MainStatNames);
        observations.Add(mainStat.Count == 0
            ? new Top20Observation("main-stat", Top20Knownness.Unknown, null, $"combatantinfo has none of {string.Join(",", MainStatNames)}", "game-attribute", null, null)
            : new Top20Observation("main-stat", Top20Knownness.Known, attributesSource, null, "game-attribute", mainStat, null));

        observations.Add(selected.Scan.GearItemCount == 0
            ? new Top20Observation("gear", Top20Knownness.Unknown, null, "cache combatantinfo has an empty gear array", "item", null, null)
            : new Top20Observation("gear", Top20Knownness.Partial, attributesSource, "gear entries exist but slot item level / weapon damage extraction lands with R1.3", "item", null, null));
        observations.Add(new Top20Observation("weapon-damage", Top20Knownness.Unknown, null, "v2 cache does not carry weapon damage; needs an item-level source (R1.3)", "potency", null, null));
        observations.Add(selected.Scan.PrepullAuras.Count == 0
            ? new Top20Observation("food", Top20Knownness.Unknown, null, "combatantinfo has no prepull auras", null, null, null)
            : new Top20Observation("food", Top20Knownness.Partial, attributesSource, "prepull aura list recorded but not classified into food / potion / party buff (R1.3)", null, null, selected.Scan.PrepullAuras));
        observations.Add(selected.Scan.PrepullAuras.Count == 0
            ? new Top20Observation("party-buffs", Top20Knownness.Unknown, null, "combatantinfo has no prepull auras", null, null, null)
            : new Top20Observation("party-buffs", Top20Knownness.Partial, attributesSource, "prepull auras only; in-fight party buff windows belong to EnvironmentSpec (R1.3)", null, null, selected.Scan.PrepullAuras));
        observations.Add(new Top20Observation("potion", Top20Knownness.Unknown, null, "v2 cache item-use classification lands with R1.3", null, null, null));
        return observations;
    }

    private static readonly string[] StatNames =
    [
        "level", "strength", "dexterity", "vitality", "intelligence", "mind", "piety", "attack",
        "directHit", "criticalHit", "attackMagicPotency", "healMagicPotency", "determination",
        "skillSpeed", "spellSpeed", "tenacity",
    ];

    private static readonly string[] SubstatNames =
        ["determination", "directHit", "criticalHit", "skillSpeed", "spellSpeed", "tenacity"];

    private static readonly string[] MainStatNames = ["dexterity"];

    private static IReadOnlyDictionary<string, double> Subset(
        IReadOnlyDictionary<string, double> attributes,
        IReadOnlyList<string> names)
    {
        var subset = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (attributes.TryGetValue(name, out var value))
                subset[name] = value;
        }

        return subset;
    }

    private static Top20ClusterSection BuildClusters(IReadOnlyList<Top20ManifestRow> rows)
    {
        var reports = rows
            .GroupBy(row => row.Identity.Report, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new Top20ReportCluster(
                Id: "report:" + group.Key,
                Rows: group.Count(),
                Sets: group.Select(row => row.Identity.Set).Distinct(StringComparer.Ordinal).OrderBy(set => set, StringComparer.Ordinal).ToList(),
                Fights: group.Select(row => row.Identity.FightName).Distinct(StringComparer.Ordinal).OrderBy(fight => fight, StringComparer.Ordinal).ToList()))
            .ToList();

        var players = rows
            .GroupBy(row => row.PlayerGroup, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var names = group.Select(row => row.PlayerGroupKnownness).Distinct(StringComparer.Ordinal).ToList();
                var knownness = names.Count == 1 && names[0] == Top20Knownness.Declared
                    ? Top20Knownness.Declared
                    : Top20Knownness.Unknown;
                return new Top20PlayerCluster(
                    Id: group.Key,
                    Rows: group.Count(),
                    Knownness: knownness,
                    Reports: group.Select(row => row.Identity.Report).Distinct(StringComparer.Ordinal).OrderBy(report => report, StringComparer.Ordinal).ToList());
            })
            .ToList();

        return new Top20ClusterSection(
            Reports: reports,
            Players: players,
            Floor: new Top20ClusterFloor(
                Status: Top20GateStatus.Untested,
                MinimumRequired: null,
                Detail: "no pre-registered minimum effective report count; the old n>=10 KPI rule does not substitute for the certification sample design"));
    }

    private static Top20SplitSection BuildSplits(IReadOnlyList<Top20ManifestRow> rows)
    {
        var assignments = rows
            .GroupBy(row => row.Identity.Report, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var buckets = group.Select(row => row.SplitBucket).Distinct().ToList();
                var splits = group.Select(row => row.Split).Distinct(StringComparer.Ordinal).ToList();
                if (buckets.Count != 1 || splits.Count != 1)
                {
                    throw new InvalidDataException(
                        $"report {group.Key} landed in more than one split ({string.Join(",", splits)})");
                }

                return new Top20SplitAssignment(group.Key, buckets[0], splits[0]);
            })
            .ToList();

        var rowsBySplit = new List<Top20SplitCount>
        {
            new(Top20SplitPlanner.Train, rows.Count(row => row.Split == Top20SplitPlanner.Train)),
            new(Top20SplitPlanner.Validation, rows.Count(row => row.Split == Top20SplitPlanner.Validation)),
            new(Top20SplitPlanner.Calibration, rows.Count(row => row.Split == Top20SplitPlanner.Calibration)),
        };

        var coverage = rows
            .GroupBy(row => row.Identity.Set, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new Top20SplitCoverage(
                Set: group.Key,
                Train: group.Count(row => row.Split == Top20SplitPlanner.Train),
                Validation: group.Count(row => row.Split == Top20SplitPlanner.Validation),
                Calibration: group.Count(row => row.Split == Top20SplitPlanner.Calibration)))
            .ToList();

        var leakage = new List<string>();
        foreach (var assignment in assignments)
        {
            var rowSplits = rows
                .Where(row => string.Equals(row.Identity.Report, assignment.Report, StringComparison.Ordinal))
                .Select(row => row.Split)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (rowSplits.Count != 1)
                leakage.Add($"{assignment.Report}: rows in {string.Join(",", rowSplits)}");
            else if (!string.Equals(rowSplits[0], assignment.Split, StringComparison.Ordinal))
                leakage.Add($"{assignment.Report}: rows say {rowSplits[0]} but assignment says {assignment.Split}");
        }

        return new Top20SplitSection(
            Rule: Top20SplitPlanner.Rule,
            Modulus: Top20SplitPlanner.Modulus,
            SealedAvailable: false,
            Assignments: assignments,
            RowsBySplit: rowsBySplit,
            CoverageBySet: coverage,
            Leakage: leakage);
    }

    private static IReadOnlyList<Top20Gate> BuildGates(
        Top20AuditRequest request,
        IReadOnlyList<Top20ManifestRow> rows,
        IReadOnlyList<Top20Exclusion> exclusions,
        IReadOnlyList<Top20SetSection> sets,
        IReadOnlyDictionary<string, SetIdentity> identities,
        Top20SplitSection splits,
        IReadOnlyList<Top20IncompleteCache> incomplete,
        Top20Boundary boundary,
        IReadOnlyDictionary<string, Top20SourceFile> sourceFiles)
    {
        var gates = new List<Top20Gate>();

        var schemaOk = DateTime.TryParseExact(request.GeneratedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        gates.Add(new Top20Gate("manifest-schema", true, schemaOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            schemaOk ? $"{Schema} v{Version} generated-on {request.GeneratedOn}" : $"invalid schema/version/generated-on ({Schema} v{Version} {request.GeneratedOn})"));

        var mismatchCount = exclusions.Count(exclusion => exclusion.Reason == "event-count-mismatch");
        var completenessOk = incomplete.Count == 0 && mismatchCount == 0;
        gates.Add(new Top20Gate("cache-completeness", true, completenessOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            FormattableString.Invariant($"incomplete cache dirs {incomplete.Count}, event-count mismatches {mismatchCount}")));

        var identityOk = rows.Count > 0 && rows.All(row => row.Cache.IdentityHitRate >= MinimumIdentityHitRate);
        gates.Add(new Top20Gate("sequence-identity", true, identityOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            FormattableString.Invariant($"rows {rows.Count}, minimum identity hit rate {MinimumIdentityHitRate:F2}, lowest {rows.Select(row => row.Cache.IdentityHitRate).DefaultIfEmpty(0d).Min():F4}")));

        var unknownViolations = new List<string>();
        foreach (var row in rows)
        {
            foreach (var observation in row.Observations)
            {
                if (observation.Knownness == Top20Knownness.Unknown)
                {
                    if (observation.Values is not null || observation.Auras is not null)
                        unknownViolations.Add($"{row.Identity.ParseId}:{observation.Key} unknown carries values");
                    if (string.IsNullOrEmpty(observation.Reason))
                        unknownViolations.Add($"{row.Identity.ParseId}:{observation.Key} unknown without reason");
                }
                else if (string.IsNullOrEmpty(observation.Source))
                {
                    unknownViolations.Add($"{row.Identity.ParseId}:{observation.Key} {observation.Knownness} without source");
                }
            }
        }

        gates.Add(new Top20Gate("unknown-never-zero", true, unknownViolations.Count == 0 ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            unknownViolations.Count == 0 ? "every unknown carries a reason and no values" : string.Join("; ", unknownViolations.Take(8))));

        var reportGroupsOk = rows.All(row => string.Equals(row.ReportGroup, "report:" + row.Identity.Report, StringComparison.Ordinal))
            && rows.Select(row => row.ReportGroup).Distinct(StringComparer.Ordinal).Count()
            == rows.Select(row => row.Identity.Report).Distinct(StringComparer.Ordinal).Count();
        gates.Add(new Top20Gate("report-clustering", true, reportGroupsOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            $"{rows.Select(row => row.Identity.Report).Distinct(StringComparer.Ordinal).Count()} reports, {rows.Count} rows"));

        var splitOk = splits.Leakage.Count == 0 && splits.Assignments.Count
            == rows.Select(row => row.Identity.Report).Distinct(StringComparer.Ordinal).Count();
        gates.Add(new Top20Gate("split-report-disjoint", true, splitOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            splits.Leakage.Count == 0
                ? FormattableString.Invariant($"{splits.Assignments.Count} reports assigned, rows train/validation/calibration = {splits.RowsBySplit[0].Rows}/{splits.RowsBySplit[1].Rows}/{splits.RowsBySplit[2].Rows}")
                : string.Join("; ", splits.Leakage)));

        var frozenOk = sets.All(set => set.SequencesSeen == set.RowsIncluded + set.RowsExcluded);
        gates.Add(new Top20Gate("frozen-candidate-list", true, frozenOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            string.Join("; ", sets.Select(set => FormattableString.Invariant($"{set.Set}: seen {set.SequencesSeen} = {set.RowsIncluded} included + {set.RowsExcluded} excluded")))));

        var declarationProblems = identities.Values
            .Where(identity => identity.Mismatch is not null)
            .Select(identity => $"{identity.Declaration.Set}: {identity.Mismatch}")
            .ToList();
        gates.Add(new Top20Gate("declaration-source", true, declarationProblems.Count == 0 ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            declarationProblems.Count == 0
                ? string.Join("; ", identities.Values.Select(identity => $"{identity.Declaration.Set} <- {identity.SourcePrefix}"))
                : string.Join("; ", declarationProblems)));

        var provenanceOk = !string.IsNullOrEmpty(request.SourceCommit)
            && (request.SourceWorktree is "clean" or "dirty");
        gates.Add(new Top20Gate("source-provenance", true, provenanceOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            provenanceOk
                ? $"commit {request.SourceCommit} worktree {request.SourceWorktree}"
                : $"commit={(string.IsNullOrEmpty(request.SourceCommit) ? "missing" : request.SourceCommit)} worktree={request.SourceWorktree}; --source-commit and --source-worktree=clean|dirty are required"));

        var isolationOk = boundary.NetworkAccess == "none"
            && boundary.CredentialsRead == "none"
            && boundary.CorpusWrites == "none"
            && sourceFiles.Keys.All(path => !path.EndsWith(".token.json", StringComparison.Ordinal))
            && sourceFiles.Keys.All(path =>
                path.EndsWith("meta.json", StringComparison.Ordinal)
                || path.EndsWith("actors.json", StringComparison.Ordinal)
                || path.EndsWith("events.jsonl", StringComparison.Ordinal)
                || path.EndsWith("reference-sequences.jsonl", StringComparison.Ordinal)
                || path.EndsWith(".json", StringComparison.Ordinal) && path.Contains("/Schedules/", StringComparison.Ordinal));
        gates.Add(new Top20Gate("offline-isolation", true, isolationOk ? Top20GateStatus.Pass : Top20GateStatus.Fail,
            isolationOk ? "cache-only reads; no network, no credentials, no corpus writes" : "unexpected file kind or boundary flag in this run"));

        gates.Add(new Top20Gate("cluster-count-floor", false, Top20GateStatus.Untested,
            "no pre-registered minimum effective report count; the old n>=10 KPI rule does not substitute"));
        gates.Add(new Top20Gate("encounter-identity", false, Top20GateStatus.Untested,
            "raw v2 cache carries no encounter/zone id; identity is file-declared only (see declaration-source)"));

        // 这一道门不写死"永远 UNTESTED"：它逐行算实际还缺哪些维度。
        // 只有当所有行都补齐时才可能翻成 PASS——那时才配说 EnvironmentSpec 完整。
        var missingByDimension = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var dimension in row.Environment.Missing)
            {
                missingByDimension[dimension] = missingByDimension.TryGetValue(dimension, out var count) ? count + 1 : 1;
            }
        }

        if (rows.Count == 0 || missingByDimension.Count > 0)
        {
            var detail = missingByDimension.Count == 0
                ? "no rows to check"
                : string.Join(", ", missingByDimension.Select(pair => FormattableString.Invariant($"{pair.Key}={pair.Value}/{rows.Count}")));
            gates.Add(new Top20Gate("environment-completeness", false, Top20GateStatus.Untested,
                $"EnvironmentSpec is partial; missing by dimension {detail}"));
        }
        else
        {
            gates.Add(new Top20Gate("environment-completeness", false, Top20GateStatus.Pass,
                FormattableString.Invariant($"{rows.Count} rows carry a complete EnvironmentSpec")));
        }

        return gates;
    }

    private static Dictionary<(string Report, int Fight), IReadOnlyList<CacheDirectory>> IndexCacheDirectories(string corpus)
    {
        var index = new Dictionary<(string Report, int Fight), List<CacheDirectory>>();
        var metaPaths = Directory.EnumerateFiles(corpus, "meta.json", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        foreach (var metaPath in metaPaths)
        {
            var directory = Path.GetDirectoryName(metaPath)!;
            var relative = RelativePath(corpus, directory);
            FflogsCacheMeta? meta = null;
            string? metaError = null;
            try
            {
                meta = FflogsCacheReader.ReadMeta(metaPath, relative + "/meta.json");
            }
            catch (InvalidDataException error)
            {
                metaError = error.Message;
            }

            var missing = new List<string>();
            if (!File.Exists(Path.Combine(directory, "events.jsonl")))
                missing.Add("events.jsonl");
            if (!File.Exists(Path.Combine(directory, "actors.json")))
                missing.Add("actors.json");

            var entry = new CacheDirectory(directory, relative, meta, missing, metaError);
            if (meta is null)
                continue;

            Prepend(index, (meta.ReportCode, meta.FightId), entry);
        }

        return index.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<CacheDirectory>)pair.Value);
    }

    private static void Prepend(Dictionary<(string Report, int Fight), List<CacheDirectory>> index, (string Report, int Fight) key, CacheDirectory entry)
    {
        if (!index.TryGetValue(key, out var list))
        {
            list = [];
            index.Add(key, list);
        }

        list.Add(entry);
    }

    private static IReadOnlyList<string> MissingOf(CacheDirectory entry)
    {
        var missing = new List<string>(entry.Missing);
        if (entry.MetaError is not null)
            missing.Add(entry.MetaError);
        return missing;
    }

    private static string RelativePath(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private static Top20SourceFile DescribeFile(string relative, string path)
    {
        using var stream = File.OpenRead(path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return new Top20SourceFile(relative, stream.Length, hash);
    }

    private static string InvariantOrNone(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "none";

    private static string Invariant(long value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private sealed record CacheDirectory(
        string Path,
        string RelativePath,
        FflogsCacheMeta? Meta,
        IReadOnlyList<string> Missing,
        string? MetaError);

    private sealed record CandidateScan(CacheDirectory Directory, Top20CacheScanResult Scan);

    private sealed record SetIdentity(
        Top20SetDeclaration Declaration,
        string SourcePrefix,
        Top20ScheduleFacts? Schedule,
        string? Mismatch)
    {
        public Top20DeclaredInt Encounter => DeclaredInt(Declaration.Encounter, Declaration.EncounterLine, Schedule?.Encounter);
        public Top20DeclaredInt Zone => DeclaredInt(Declaration.Zone, Declaration.ZoneLine, Schedule?.Zone);
        public Top20DeclaredText Patch => DeclaredText(Declaration.Patch, Declaration.PatchLine, Schedule?.Patch);

        private Top20DeclaredInt DeclaredInt(int? declared, int line, int? actual)
        {
            if (declared is null)
                return new Top20DeclaredInt(Top20Knownness.Unknown, null, null, "schedule file declares no value");
            if (actual != declared)
                return new Top20DeclaredInt(Top20Knownness.Unknown, null, null, $"declaration/schedule mismatch; see declaration-source gate ({SourcePrefix}:{line})");
            return new Top20DeclaredInt(Top20Knownness.Declared, declared, $"{SourcePrefix}:{line}", null);
        }

        private Top20DeclaredText DeclaredText(string? declared, int? line, string? actual)
        {
            if (declared is null)
                return new Top20DeclaredText(Top20Knownness.Unknown, null, null, "schedule file declares no patch");
            if (!string.Equals(actual, declared, StringComparison.Ordinal) || line is null)
                return new Top20DeclaredText(Top20Knownness.Unknown, null, null, "declaration/schedule mismatch; see declaration-source gate");
            return new Top20DeclaredText(Top20Knownness.Declared, declared, $"{SourcePrefix}:{line}", null);
        }
    }
}

/// <summary>审计输入；`--generated-on` 必填，命令从不读挂钟。</summary>
public sealed record Top20AuditRequest(
    string Corpus,
    string GeneratedOn,
    string? SourceCommit,
    string SourceWorktree,
    string? SchedulesDirectory,
    IReadOnlyList<string>? Sets);

/// <summary>审计输出：清单 + 退出码（0 全过 / 1 必需门禁失败）。</summary>
public sealed record Top20AuditResult(Top20Manifest Manifest, int ExitCode);
