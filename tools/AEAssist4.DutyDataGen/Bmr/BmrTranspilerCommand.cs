using System.Text;
using System.Text.Json;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyDataGen.Bmr;

/// <summary>
/// CLI subcommand <c>import-bmr</c>: parses BossModReborn C# modules using Roslyn,
/// joins strictly on <c>GroupType == CFC</c> against <c>data/duties/metadata/duties.json</c>,
/// emits clean <c>IEncounterScript</c> files, updates <c>manifest.json</c>, and writes a wave-grouped report.
/// </summary>
internal static class BmrTranspilerCommand
{
    private static readonly HashSet<string> DefaultPreservedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ucob", "uwu", "tea", "dsw2", "top", "fru"
    };

    internal static void PrintUsage()
    {
        Console.WriteLine("  import-bmr --bmr-dir <path-to-BossmodReborn> --data <data/duties> [--report <report.md>] [--preserve <k1,k2>] [--update-manifest]");
    }

    internal static int Run(string[] args)
    {
        var opts = Program.ParseStrictOptions(args, ["bmr-dir", "data", "report", "preserve"], ["update-manifest"]);
        var bmrDir = opts.GetValueOrDefault("bmr-dir");
        var dataDir = opts.GetValueOrDefault("data");
        var reportPath = opts.GetValueOrDefault("report");
        var updateManifest = opts.ContainsKey("update-manifest");

        if (string.IsNullOrWhiteSpace(bmrDir) || string.IsNullOrWhiteSpace(dataDir))
        {
            Console.Error.WriteLine("[import-bmr] Missing required options --bmr-dir and --data.");
            PrintUsage();
            return 1;
        }

        var modulesRoot = Directory.Exists(Path.Combine(bmrDir, "BossMod", "Modules"))
            ? Path.Combine(bmrDir, "BossMod", "Modules")
            : bmrDir;

        var fullDataDir = Path.GetFullPath(dataDir);
        var dutiesPath = Path.Combine(fullDataDir, "metadata", "duties.json");
        var manifestPath = Path.Combine(fullDataDir, "manifest.json");
        var scriptsRoot = Path.Combine(fullDataDir, "scripts");
        var flowsRoot = Path.Combine(fullDataDir, "flows");

        var preserved = new HashSet<string>(DefaultPreservedKeys, StringComparer.OrdinalIgnoreCase);
        if (opts.TryGetValue("preserve", out var preserveRaw))
        {
            foreach (var part in preserveRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                preserved.Add(part);
        }

        var dutiesDoc = JsonSerializer.Deserialize(File.ReadAllText(dutiesPath), MechanicsJsonContext.Default.DutiesMetadataDocument)
                        ?? throw new InvalidDataException($"Failed to parse {dutiesPath}");
        var manifestDoc = JsonSerializer.Deserialize(File.ReadAllText(manifestPath), MechanicsJsonContext.Default.DutyManifest)
                          ?? throw new InvalidDataException($"Failed to parse {manifestPath}");

        var flowTerrIds = new HashSet<uint>();
        if (Directory.Exists(flowsRoot))
        {
            foreach (var f in Directory.GetFiles(flowsRoot, "*.flow.json", SearchOption.TopDirectoryOnly))
            {
                var stem = Path.GetFileName(f)[..^".flow.json".Length];
                if (uint.TryParse(stem, out var tid))
                    flowTerrIds.Add(tid);
            }
        }

        Console.WriteLine($"[import-bmr] Parsing BMR CFC modules from {modulesRoot} ...");
        var parser = new BmrAstParser();
        var allModules = parser.ParseAllCfcModules(modulesRoot);
        var byCfc = new Dictionary<uint, List<BmrParsedModule>>();
        foreach (var m in allModules)
        {
            if (!byCfc.TryGetValue(m.GroupId, out var list))
            {
                list = [];
                byCfc[m.GroupId] = list;
            }
            list.Add(m);
        }

        Console.WriteLine($"[import-bmr] Parsed {allModules.Count} CFC boss modules across {byCfc.Count} unique CFC IDs.");

        var outcomes = new List<BmrDutyOutcome>();
        var generatedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var generatedCount = 0;
        var preservedCount = 0;
        var unmatchedCount = 0;

        foreach (var duty in dutiesDoc.Duties)
        {
            var hasFlow = flowTerrIds.Contains(duty.TerritoryId);
            var isDawn = !duty.IsHighEnd && duty.ContentType is DutyContentType.Dungeon or DutyContentType.Trial && duty.PartySize is 4 or 8
                         && (hasFlow || !IsLegacyNonDawn(duty.DutyKey));

            if (preserved.Contains(duty.DutyKey))
            {
                var dir = Path.Combine(scriptsRoot, duty.DutyKey);
                var existingFiles = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories) : [];
                if (existingFiles.Length > 0)
                    generatedKeys.Add(duty.DutyKey);

                preservedCount++;
                outcomes.Add(new BmrDutyOutcome
                {
                    DutyKey = duty.DutyKey,
                    TerritoryId = duty.TerritoryId,
                    ContentFinderConditionId = duty.ContentFinderConditionId,
                    ContentType = duty.ContentType.ToString(),
                    IsHighEnd = duty.IsHighEnd,
                    HasFlow = hasFlow,
                    IsDawnContent = isDawn,
                    Preserved = true,
                    BossCount = byCfc.TryGetValue(duty.ContentFinderConditionId, out var pm) ? pm.Count : 0,
                    ScriptPath = $"scripts/{duty.DutyKey}/"
                });
                continue;
            }

            if (!byCfc.TryGetValue(duty.ContentFinderConditionId, out var bosses) || bosses.Count == 0)
            {
                unmatchedCount++;
                continue;
            }

            var (fileName, code, emCount, todos) = BmrScriptEmitter.EmitDutyScript(
                duty.DutyKey,
                duty.TerritoryId,
                duty.ContentFinderConditionId,
                bosses);

            var outDir = Path.Combine(scriptsRoot, duty.DutyKey);
            Directory.CreateDirectory(outDir);
            var outFile = Path.Combine(outDir, fileName);
            Program.WriteTextAtomic(outFile, code);
            generatedKeys.Add(duty.DutyKey);
            generatedCount++;

            var outcome = new BmrDutyOutcome
            {
                DutyKey = duty.DutyKey,
                TerritoryId = duty.TerritoryId,
                ContentFinderConditionId = duty.ContentFinderConditionId,
                ContentType = duty.ContentType.ToString(),
                IsHighEnd = duty.IsHighEnd,
                HasFlow = hasFlow,
                IsDawnContent = isDawn,
                Preserved = false,
                BossCount = bosses.Count,
                EmissionCount = emCount,
                TodoCount = todos.Count,
                ScriptPath = $"scripts/{duty.DutyKey}/{fileName}"
            };
            outcome.TodoReasons.AddRange(todos);
            foreach (var b in bosses)
                outcome.BossNames.Add(b.ClassName);
            outcomes.Add(outcome);
        }

        if (updateManifest)
        {
            foreach (var entry in manifestDoc.Entries)
                entry.HasCustomScript = generatedKeys.Contains(entry.DutyKey);

            var manJson = JsonSerializer.Serialize(manifestDoc, MechanicsJsonContext.Default.DutyManifest);
            Program.WriteTextAtomic(manifestPath, manJson);
            Console.WriteLine($"[import-bmr] Updated manifest.json: {generatedKeys.Count} entries with hasCustomScript=true.");
        }

        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            WriteMarkdownReport(reportPath, outcomes, allModules.Count, unmatchedCount);
            Console.WriteLine($"[import-bmr] Wrote report to {reportPath}");
        }

        Console.WriteLine($"[import-bmr] Done: generated={generatedCount}, preserved={preservedCount}, unmatched={unmatchedCount}, totalScriptedDuties={generatedKeys.Count}.");
        return 0;
    }

    private static bool IsLegacyNonDawn(string dutyKey) =>
        dutyKey is "d18copperbell_mines_hard" or "t02bismarck" or "d16great_gubal_library_hard"
            or "d08temple_of_the_fist" or "d12swallows_compass" or "d14saint_mociannes_arboretum_hard"
            or "d08akadaemia_anyder";

    private static void WriteMarkdownReport(string reportPath, List<BmrDutyOutcome> outcomes, int totalBmrModules, int unmatched)
    {
        var generated = outcomes.Where(o => !o.Preserved).ToList();
        var preserved = outcomes.Where(o => o.Preserved).ToList();
        var withTodos = generated.Where(o => o.TodoCount > 0).ToList();
        var clean = generated.Where(o => o.TodoCount == 0).ToList();

        var waveA = withTodos.Where(o => o.HasFlow).OrderBy(o => o.TerritoryId).ToList();
        var waveB = withTodos.Where(o => !o.HasFlow && !o.IsHighEnd && o.IsDawnContent).OrderBy(o => o.TerritoryId).ToList();
        var waveC = withTodos.Where(o => !o.HasFlow && !o.IsHighEnd && !o.IsDawnContent).OrderBy(o => o.TerritoryId).ToList();
        var waveD = withTodos.Where(o => o.IsHighEnd).OrderBy(o => o.TerritoryId).ToList();

        var sb = new StringBuilder(16384);
        sb.AppendLine("# BMR-to-C# Transpilation Report");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine("| Metric | Count |");
        sb.AppendLine("|---|---:|");
        sb.AppendLine($"| Total BMR CFC Boss Modules Parsed | {totalBmrModules} |");
        sb.AppendLine($"| Duties Generated (new scripts) | {generated.Count} |");
        sb.AppendLine($"| Boss Modules Included in Generated Scripts | {generated.Sum(o => o.BossCount)} |");
        sb.AppendLine($"| Duties Preserved (Ultimates / hand-perfected) | {preserved.Count} |");
        sb.AppendLine($"| Duties Unmatched (no BMR CFC module) | {unmatched} |");
        sb.AppendLine($"| Generated Duties with ZERO `TODO(BMR-CUSTOM)` | {clean.Count} |");
        sb.AppendLine($"| Generated Duties with `TODO(BMR-CUSTOM)` | {withTodos.Count} |");
        sb.AppendLine($"| Total Component/Hint Emissions Generated | {generated.Sum(o => o.EmissionCount)} |");
        sb.AppendLine($"| Total `TODO(BMR-CUSTOM)` Entries | {withTodos.Sum(o => o.TodoCount)} |");
        sb.AppendLine();
        sb.AppendLine("### Wave Breakdown (`TODO(BMR-CUSTOM)` Inventory)");
        sb.AppendLine();
        sb.AppendLine("| Wave | Scope | Duties with TODOs |");
        sb.AppendLine("|---|---|---:|");
        sb.AppendLine($"| **Wave A** | Existing 49 `data/duties/flows/*.flow.json` | {waveA.Count} |");
        sb.AppendLine($"| **Wave B** | Remaining DawnContent (no flow yet) | {waveB.Count} |");
        sb.AppendLine($"| **Wave C** | Other normal content | {waveC.Count} |");
        sb.AppendLine($"| **Wave D** | High-end (Extreme/Unreal/Savage/Ultimate/Chaotic/Quantum) | {waveD.Count} |");
        sb.AppendLine();

        AppendWave(sb, "Wave A — Existing 49 Flows", waveA);
        AppendWave(sb, "Wave B — Remaining DawnContent", waveB);
        AppendWave(sb, "Wave C — Other Normal Content", waveC);
        AppendWave(sb, "Wave D — High-End Content", waveD);

        sb.AppendLine("## Preserved Hand-Authored Scripts");
        sb.AppendLine();
        foreach (var p in preserved.OrderBy(o => o.TerritoryId))
            sb.AppendLine($"- `{p.DutyKey}` (Terr={p.TerritoryId}, CFC={p.ContentFinderConditionId}, Type={p.ContentType})");

        Program.WriteTextAtomic(reportPath, sb.ToString());
    }

    private static void AppendWave(StringBuilder sb, string title, List<BmrDutyOutcome> items)
    {
        sb.AppendLine($"## {title} ({items.Count})");
        sb.AppendLine();
        if (items.Count == 0)
        {
            sb.AppendLine("_None._");
            sb.AppendLine();
            return;
        }

        sb.AppendLine("| Terr | CFC | DutyKey | Type | Bosses | Emissions | TODOs | Key Reasons |");
        sb.AppendLine("|---:|---:|---|---|---:|---:|---:|---|");
        foreach (var item in items)
        {
            var sample = string.Join("; ", item.TodoReasons.Take(3).Select(r => r.Replace("|", "/")));
            if (item.TodoReasons.Count > 3)
                sample += $"; (+{item.TodoReasons.Count - 3} more)";
            sb.AppendLine($"| {item.TerritoryId} | {item.ContentFinderConditionId} | `{item.DutyKey}` | {item.ContentType} | {item.BossCount} | {item.EmissionCount} | {item.TodoCount} | {sample} |");
        }
        sb.AppendLine();
    }
}
