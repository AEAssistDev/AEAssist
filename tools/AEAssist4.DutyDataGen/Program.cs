using System.Text;
using System.Text.Json;
using AEAssist4.DutyFlow;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyDataGen;

/// <summary>
/// 纯 JSON 副本数据导出与离线严格校验 CLI（取代旧版 C# 死壳生成器 TrustScriptGen）。
/// 所有外部路径均通过命令行参数传入，不包含任何硬编码本机路径。
/// </summary>
public static class Program
{
    /// <summary>CLI 主入口。</summary>
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        var command = args[0].ToLowerInvariant();
        var options = ParseOptions(args.Skip(1).ToArray());

        try
        {
            return command switch
            {
                "validate" => RunValidate(options),
                "export-metadata" => RunExportMetadata(options),
                "import-legacy-trust" => RunImportLegacyTrust(options),
                "import-fflogs" => RunImportFflogs(options),
                _ => InvalidCommand(command)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DutyDataGen] ERROR: {ex.Message}");
            return 2;
        }
    }

    private static int RunValidate(Dictionary<string, string> options)
    {
        var dataDir = options.GetValueOrDefault("data");
        if (string.IsNullOrWhiteSpace(dataDir))
        {
            Console.Error.WriteLine("[validate] Missing required option --data <path-to-data/duties>");
            return 1;
        }

        var report = DutyDataValidator.ValidateDirectory(dataDir);
        Console.WriteLine($"[validate] Directory     : {Path.GetFullPath(dataDir)}");
        Console.WriteLine($"[validate] Duties        : {report.DutyCount}");
        Console.WriteLine($"[validate] Mechanics     : {report.MechanicsFileCount} files, {report.MechanicsRuleCount} rules");
        Console.WriteLine($"[validate] Strategies    : {report.StrategyFileCount}");
        Console.WriteLine($"[validate] Waymarks      : {report.WaymarkFileCount}");
        Console.WriteLine($"[validate] Flows         : {report.FlowFileCount}");
        Console.WriteLine($"[validate] CustomScripts : {report.ScriptFileCount}");
        Console.WriteLine($"[validate] Errors        : {report.Errors.Count}");

        foreach (var err in report.Errors.Take(50))
            Console.Error.WriteLine($"  ERR: {err}");

        if (report.Errors.Count > 50)
            Console.Error.WriteLine($"  ... and {report.Errors.Count - 50} more errors.");

        return report.IsSuccess ? 0 : 1;
    }

    private static int RunExportMetadata(Dictionary<string, string> options)
    {
        var maplistPath = options.GetValueOrDefault("maplist");
        var outPath = options.GetValueOrDefault("out");
        if (string.IsNullOrWhiteSpace(maplistPath) || string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("[export-metadata] Missing required options --maplist <maplist.json> --out <duties.json>");
            return 1;
        }

        if (!File.Exists(maplistPath))
        {
            Console.Error.WriteLine($"[export-metadata] maplist.json not found: {maplistPath}");
            return 1;
        }

        var doc = new DutiesMetadataDocument();
        using var parsed = JsonDocument.Parse(File.ReadAllText(maplistPath));
        if (parsed.RootElement.ValueKind != JsonValueKind.Object)
        {
            Console.Error.WriteLine("[export-metadata] Expected JSON object at root of maplist.json.");
            return 1;
        }

        var seenTerr = new HashSet<uint>();
        var seenCfc = new HashSet<uint>();
        foreach (var prop in parsed.RootElement.EnumerateObject())
        {
            var dot = prop.Name.IndexOf('.');
            if (dot <= 0 || dot >= prop.Name.Length - 1)
                continue;
            if (!uint.TryParse(prop.Name.AsSpan(0, dot), out var terr) ||
                !uint.TryParse(prop.Name.AsSpan(dot + 1), out var cfc))
                continue;
            if (terr == 0u || cfc == 0u || terr == cfc)
                continue;
            if (!seenTerr.Add(terr) || !seenCfc.Add(cfc))
                continue;

            doc.Duties.Add(new DutyMetadataEntry
            {
                DutyKey = $"duty_{terr}",
                TerritoryId = terr,
                ContentFinderConditionId = cfc,
                Name = $"Territory {terr}",
                ContentType = DutyContentType.Unknown,
                PartySize = 8,
                IsHighEnd = false
            });
        }

        doc.Duties.Sort(static (a, b) => a.TerritoryId.CompareTo(b.TerritoryId));
        var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        File.WriteAllText(
            outPath,
            JsonSerializer.Serialize(doc, MechanicsJsonContext.Default.DutiesMetadataDocument),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Console.WriteLine($"[export-metadata] Wrote {doc.Duties.Count} verified collision-free pairs to {outPath}");
        return 0;
    }

    private static int InvalidCommand(string command)
    {
        Console.Error.WriteLine($"[DutyDataGen] Unknown command: {command}");
        PrintUsage();
        return 1;
    }

    private static int RunImportLegacyTrust(Dictionary<string, string> options)
    {
        var inputPath = options.GetValueOrDefault("input");
        var outPath = options.GetValueOrDefault("out");
        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("[import-legacy-trust] Missing required options --input <TrustConfig.json> --out <id.flow.json>");
            return 1;
        }

        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine($"[import-legacy-trust] Input file not found: {inputPath}");
            return 1;
        }

        if (!TryReadOptionalUInt(options, "territory", out var territoryId)
            || !TryReadOptionalUInt(options, "cfc", out var contentFinderConditionId)
            || !TryReadOptionalInt(options, "min-level", out var minLevel)
            || !TryReadOptionalInt(options, "party-size", out var partySize)
            || !TryReadOptionalBool(options, "allow-zero-elevation", out var allowZeroElevation)
            || !TryReadOptionalFloat(options, "max-elevation", out var maxElevation))
        {
            Console.Error.WriteLine("[import-legacy-trust] Invalid numeric/boolean option; check --territory/--cfc/--min-level/--party-size/--allow-zero-elevation/--max-elevation.");
            return 1;
        }

        LegacyTrustEobjIndex? eobjIndex = null;
        if (options.TryGetValue("eobj-index", out var eobjIndexPath))
        {
            if (!File.Exists(eobjIndexPath))
            {
                Console.Error.WriteLine($"[import-legacy-trust] EObj index not found: {eobjIndexPath}");
                return 1;
            }

            eobjIndex = JsonSerializer.Deserialize<LegacyTrustEobjIndex>(
                File.ReadAllText(eobjIndexPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (eobjIndex is null)
            {
                Console.Error.WriteLine("[import-legacy-trust] EObj index is empty or invalid.");
                return 1;
            }
        }
        else
        {
            var defaultIndexPath = Path.Combine("data", "duties", "metadata", "eobj-index.json");
            if (File.Exists(defaultIndexPath))
            {
                eobjIndex = JsonSerializer.Deserialize<LegacyTrustEobjIndex>(
                    File.ReadAllText(defaultIndexPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (eobjIndex is not null)
                    Console.WriteLine($"[import-legacy-trust] Using packaged EObj index: {Path.GetFullPath(defaultIndexPath)}");
            }
        }

        var importOptions = new LegacyTrustImportOptions
        {
            TerritoryId = territoryId,
            ContentFinderConditionId = contentFinderConditionId,
            DutyKey = options.GetValueOrDefault("duty-key"),
            DisplayName = options.GetValueOrDefault("display-name"),
            MinLevel = minLevel,
            PartySize = partySize,
            AllowZeroElevation = allowZeroElevation,
            MaxLegacyElevationYalms = maxElevation,
            EobjIndex = eobjIndex,
        };

        var result = new LegacyTrustConfigImporter().Import(File.ReadAllText(inputPath), importOptions);
        var fullOutPath = Path.GetFullPath(outPath);
        var outDir = Path.GetDirectoryName(fullOutPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);
        File.WriteAllText(
            fullOutPath,
            JsonSerializer.Serialize(result.Document, DutyFlowJsonContext.Default.DutyFlowDocument),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var report = result.Report;
        Console.WriteLine($"[import-legacy-trust] Wrote draft flow: {fullOutPath}");
        Console.WriteLine($"  TerritoryId          : {result.Document.TerritoryId}");
        Console.WriteLine($"  ContentFinderCondition: {result.Document.ContentFinderConditionId}");
        Console.WriteLine($"  DutyKey              : {result.Document.DutyKey}");
        Console.WriteLine($"  Source steps         : {report.SourceSteps}");
        Console.WriteLine($"  Emitted nodes        : {report.EmittedNodes} (PullAnchor {report.PullAnchors}, Interactable {report.Interactables}, BossArena {report.BossArenas}, Wait {report.WaitNodes})");
        Console.WriteLine($"  Discarded waypoints  : {report.DiscardedWaypointSteps}");
        Console.WriteLine($"  Suspicious elevations: {report.SuspiciousElevationSteps}");
        Console.WriteLine($"  Resolved interact    : {report.ResolvedInteractTargets}");
        Console.WriteLine($"  Ambiguous interact   : {report.AmbiguousInteractTargets}");
        Console.WriteLine($"  Approx arena bounds  : {report.ApproximatedArenaBounds}");
        Console.WriteLine($"  Discarded scripts    : {report.DiscardedInlineScripts}");
        Console.WriteLine($"  Discarded trigger lines: {report.DiscardedBossTriggerLines}");
        Console.WriteLine($"  Legacy skill entries : {report.LegacySkillListEntries}");
        Console.WriteLine($"  Validation           : {(report.Validation.IsValid ? "OK" : "ERRORS")}");

        foreach (var warning in report.Warnings)
            Console.WriteLine($"  WARN: {warning}");
        foreach (var issue in report.Validation.Issues)
            Console.WriteLine($"  {(issue.Severity == DutyFlowValidationSeverity.Error ? "ERROR" : "WARN")}: [{issue.Code}] {issue.NodeId}: {issue.Message}");

        return report.Validation.IsValid ? 0 : 2;
    }

    private static int RunImportFflogs(Dictionary<string, string> options)
    {
        var inputPath = options.GetValueOrDefault("fflogs");
        var outPath = options.GetValueOrDefault("out");
        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("[import-fflogs] Missing required options --fflogs <cached-bundle.json> --out <id.flow.json>");
            return 1;
        }
        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine($"[import-fflogs] Input file not found: {inputPath}");
            return 1;
        }

        if (!TryReadOptionalUInt(options, "territory", out var territoryId)
            || !TryReadOptionalUInt(options, "cfc", out var contentFinderConditionId)
            || !TryReadOptionalInt(options, "min-level", out var minLevel)
            || !TryReadOptionalInt(options, "party-size", out var partySize)
            || !TryReadOptionalBool(options, "allow-zero-elevation", out var allowZeroElevation)
            || !TryReadOptionalBool(options, "infer-interactables", out var inferInteractables)
            || !TryReadOptionalFloat(options, "coordinate-scale", out var coordinateScale)
            || !TryReadOptionalFloat(options, "route-step", out var routeStep)
            || !TryReadOptionalFloat(options, "max-boss-radius", out var maxBossRadius))
        {
            Console.Error.WriteLine("[import-fflogs] Invalid numeric/boolean option.");
            return 1;
        }

        DutyEntryMode? entryMode = null;
        if (options.TryGetValue("entry-mode", out var entryModeText))
        {
            entryMode = entryModeText.Trim().ToLowerInvariant() switch
            {
                "trust" => DutyEntryMode.Trust,
                "dutysupport" or "dawnstory" => DutyEntryMode.DutySupport,
                "dutyfinder" => DutyEntryMode.DutyFinder,
                _ => null,
            };
            if (entryMode is null)
            {
                Console.Error.WriteLine("[import-fflogs] --entry-mode must be trust, dutysupport or dutyfinder.");
                return 1;
            }
        }

        var importOptions = new FflogsDutyFlowImportOptions
        {
            TerritoryId = territoryId,
            ContentFinderConditionId = contentFinderConditionId,
            DutyKey = options.GetValueOrDefault("duty-key"),
            DisplayName = options.GetValueOrDefault("display-name"),
            MinLevel = minLevel,
            PartySize = partySize,
            EntryMode = entryMode,
            PlayerSelector = options.GetValueOrDefault("player"),
            CoordinateScale = coordinateScale,
            AllowZeroElevation = allowZeroElevation,
            RouteStepYalms = routeStep ?? 8f,
            MaxBossRadiusYalms = maxBossRadius ?? 40f,
            InferInteractables = inferInteractables ?? true,
        };

        LegacyTrustEobjIndex? fflogsEobjIndex = null;
        if (options.TryGetValue("eobj-index", out var fflogsEobjIndexPath))
        {
            if (!File.Exists(fflogsEobjIndexPath))
            {
                Console.Error.WriteLine($"[import-fflogs] EObj index not found: {fflogsEobjIndexPath}");
                return 1;
            }
            fflogsEobjIndex = JsonSerializer.Deserialize<LegacyTrustEobjIndex>(
                File.ReadAllText(fflogsEobjIndexPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        else
        {
            var packagedEobjIndex = Path.Combine("data", "duties", "metadata", "eobj-index.json");
            if (File.Exists(packagedEobjIndex))
            {
                fflogsEobjIndex = JsonSerializer.Deserialize<LegacyTrustEobjIndex>(
                    File.ReadAllText(packagedEobjIndex),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (fflogsEobjIndex is not null)
                    Console.WriteLine($"[import-fflogs] Using packaged EObj index: {Path.GetFullPath(packagedEobjIndex)}");
            }
        }
        importOptions.EobjIndex = fflogsEobjIndex;

        FflogsHeightIndex? heightIndex = null;
        if (options.TryGetValue("height-index", out var heightIndexPath))
        {
            if (!File.Exists(heightIndexPath))
            {
                Console.Error.WriteLine($"[import-fflogs] Height index not found: {heightIndexPath}");
                return 1;
            }

            heightIndex = JsonSerializer.Deserialize<FflogsHeightIndex>(
                File.ReadAllText(heightIndexPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        else
        {
            var packagedHeightIndex = Path.Combine("data", "duties", "metadata", "height-index.json");
            if (File.Exists(packagedHeightIndex))
            {
                heightIndex = JsonSerializer.Deserialize<FflogsHeightIndex>(
                    File.ReadAllText(packagedHeightIndex),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (heightIndex is not null)
                    Console.WriteLine($"[import-fflogs] Using packaged height index: {Path.GetFullPath(packagedHeightIndex)}");
            }
        }
        importOptions.HeightIndex = heightIndex;

        if (options.TryGetValue("height-flow", out var heightFlowPath))
        {
            if (!File.Exists(heightFlowPath))
            {
                Console.Error.WriteLine($"[import-fflogs] Height reference flow not found: {heightFlowPath}");
                return 1;
            }

            importOptions.HeightReference = JsonSerializer.Deserialize(
                File.ReadAllText(heightFlowPath),
                DutyFlowJsonContext.Default.DutyFlowDocument);
            if (importOptions.HeightReference is null)
            {
                Console.Error.WriteLine("[import-fflogs] Height reference flow is empty or invalid.");
                return 1;
            }
        }
        else
        {
            var autoHeightTerritory = territoryId;
            if (autoHeightTerritory is null)
            {
                try
                {
                    using var parsed = JsonDocument.Parse(File.ReadAllText(inputPath));
                    if (parsed.RootElement.TryGetProperty("territoryId", out var territoryElement)
                        && territoryElement.TryGetUInt32(out var bundleTerritory)
                        && bundleTerritory != 0u)
                        autoHeightTerritory = bundleTerritory;
                }
                catch (JsonException)
                {
                    // The main importer reports malformed JSON with the full error.
                }
            }

            if (autoHeightTerritory is { } autoTerritory)
            {
                var autoPath = Path.Combine("data", "duties", "flows", $"{autoTerritory}.flow.json");
                if (File.Exists(autoPath))
                {
                    importOptions.HeightReference = JsonSerializer.Deserialize(
                        File.ReadAllText(autoPath),
                        DutyFlowJsonContext.Default.DutyFlowDocument);
                    if (importOptions.HeightReference is not null)
                        Console.WriteLine($"[import-fflogs] Using height reference flow: {Path.GetFullPath(autoPath)}");
                }
            }
        }

        var result = new FflogsDutyFlowImporter().Import(File.ReadAllText(inputPath), importOptions);
        var fullOutPath = Path.GetFullPath(outPath);
        var outDir = Path.GetDirectoryName(fullOutPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);
        File.WriteAllText(
            fullOutPath,
            JsonSerializer.Serialize(result.Document, DutyFlowJsonContext.Default.DutyFlowDocument),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var report = result.Report;
        Console.WriteLine($"[import-fflogs] Wrote draft flow: {fullOutPath}");
        Console.WriteLine($"  TerritoryId          : {result.Document.TerritoryId}");
        Console.WriteLine($"  ContentFinderCondition: {result.Document.ContentFinderConditionId}");
        Console.WriteLine($"  DutyKey              : {result.Document.DutyKey}");
        Console.WriteLine($"  Player               : {report.PlayerName} (id {report.PlayerActorId})");
        Console.WriteLine($"  Events / samples     : {report.EventCount} / {report.PlayerSamples}");
        Console.WriteLine($"  Nodes                : {report.EmittedNodes} (route {report.RouteNodes}, boss {report.BossNodes}, waypoints {report.RouteWaypoints})");
        Console.WriteLine($"  Boss windows         : {report.BossWindows}");
        Console.WriteLine($"  Coordinate scale     : {report.CoordinateScale.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}");
        Console.WriteLine($"  Validation           : {(report.Validation.IsValid ? "OK" : "ERRORS")}");

        foreach (var warning in report.Warnings)
            Console.WriteLine($"  WARN: {warning}");
        foreach (var issue in report.Validation.Issues)
            Console.WriteLine($"  {(issue.Severity == DutyFlowValidationSeverity.Error ? "ERROR" : "WARN")}: [{issue.Code}] {issue.NodeId}: {issue.Message}");

        var mechanicsValid = true;
        if (options.TryGetValue("mechanics-out", out var mechanicsOutPath))
        {
            FflogsCleanseStatusIndex? cleanseStatusIndex = null;
            var statusIndexPath = options.GetValueOrDefault("status-index");
            if (string.IsNullOrWhiteSpace(statusIndexPath))
            {
                var defaultStatusIndex = Path.Combine("data", "duties", "metadata", "status-index.json");
                if (File.Exists(defaultStatusIndex))
                    statusIndexPath = defaultStatusIndex;
            }
            if (!string.IsNullOrWhiteSpace(statusIndexPath))
            {
                if (!File.Exists(statusIndexPath))
                {
                    Console.Error.WriteLine($"[import-fflogs] Status index not found: {statusIndexPath}");
                    return 1;
                }
                cleanseStatusIndex = JsonSerializer.Deserialize<FflogsCleanseStatusIndex>(
                    File.ReadAllText(statusIndexPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            var mechanics = new FflogsMechanicsDraftImporter().Import(
                File.ReadAllText(inputPath),
                new FflogsMechanicsImportOptions
                {
                    DutyKey = result.Document.DutyKey,
                    TerritoryId = result.Document.TerritoryId,
                    CleanseStatusIndex = cleanseStatusIndex,
                });
            var fullMechanicsPath = Path.GetFullPath(mechanicsOutPath);
            var mechanicsDir = Path.GetDirectoryName(fullMechanicsPath);
            if (!string.IsNullOrEmpty(mechanicsDir))
                Directory.CreateDirectory(mechanicsDir);
            File.WriteAllText(
                fullMechanicsPath,
                JsonSerializer.Serialize(mechanics.Document, MechanicsJsonContext.Default.DutyMechanicsDocument),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var mechanicsReport = mechanics.Report;
            Console.WriteLine($"[import-fflogs] Wrote mechanics draft: {fullMechanicsPath}");
            Console.WriteLine($"  Mechanics stages     : {mechanicsReport.StageCount}");
            Console.WriteLine($"  Mechanics rules      : {mechanicsReport.RuleCount}");
            Console.WriteLine($"  Cleanse rules        : {mechanicsReport.CleanseRules}");
            Console.WriteLine($"  Unclassified abilities: {mechanicsReport.UnclassifiedAbilities}");
            foreach (var warning in mechanicsReport.Warnings)
                Console.WriteLine($"  MECH-WARN: {warning}");
            mechanicsValid = mechanicsReport.RuleCount > 0;
        }

        return report.Validation.IsValid && mechanicsValid ? 0 : 2;
    }

    private static bool TryReadOptionalUInt(
        Dictionary<string, string> options,
        string key,
        out uint? value)
    {
        value = null;
        if (!options.TryGetValue(key, out var text))
            return true;
        if (!uint.TryParse(text, out var parsed))
            return false;
        value = parsed;
        return true;
    }

    private static bool TryReadOptionalInt(
        Dictionary<string, string> options,
        string key,
        out int? value)
    {
        value = null;
        if (!options.TryGetValue(key, out var text))
            return true;
        if (!int.TryParse(text, out var parsed))
            return false;
        value = parsed;
        return true;
    }

    private static bool TryReadOptionalBool(
        Dictionary<string, string> options,
        string key,
        out bool? value)
    {
        value = null;
        if (!options.TryGetValue(key, out var text))
            return true;
        if (!bool.TryParse(text, out var parsed))
            return false;
        value = parsed;
        return true;
    }

    private static bool TryReadOptionalFloat(
        Dictionary<string, string> options,
        string key,
        out float? value)
    {
        value = null;
        if (!options.TryGetValue(key, out var text))
            return true;
        if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            || !float.IsFinite(parsed))
            return false;
        value = parsed;
        return true;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("AEAssist4.DutyDataGen - Pure JSON duty data export and validation CLI");
        Console.WriteLine("Usage:");
        Console.WriteLine("  validate --data <dir>");
        Console.WriteLine("  export-metadata --maplist <maplist.json> --out <duties.json>");
        Console.WriteLine("  import-legacy-trust --input <TrustConfig.json> --out <id.flow.json> [--territory N] [--cfc N] [--duty-key KEY] [--display-name NAME] [--min-level N] [--party-size N] [--allow-zero-elevation true|false] [--max-elevation YALMS] [--eobj-index PATH]");
        Console.WriteLine("  import-fflogs --fflogs <cached-bundle.json> --out <id.flow.json> [--mechanics-out <id.mechanics.json>] [--territory N] [--cfc N] [--duty-key KEY] [--display-name NAME] [--min-level N] [--party-size N] [--entry-mode trust|dutysupport|dutyfinder] [--player NAME|ID] [--coordinate-scale F] [--route-step YALMS] [--max-boss-radius YALMS] [--height-flow PATH] [--height-index PATH] [--eobj-index PATH] [--status-index PATH] [--infer-interactables true|false]");
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
                continue;
            var key = args[i][2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                map[key] = args[++i];
            else
                map[key] = "true";
        }
        return map;
    }
}
