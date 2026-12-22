using System.Text;
using System.Text.Json;
using AEAssist4.TrustScriptGen.Audit;
using AEAssist4.TrustScriptGen.Extract;
using AEAssist4.TrustScriptGen.Generate;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen;

/// <summary>
/// Trust v3/v4 离线 Roslyn 转译工厂、纯源码导出器与 14 分区剧本包自动验收 CLI。
/// 支持子命令：<c>extract</c>、<c>compile-all</c>、<c>audit</c>、<c>export-sources</c>。
/// </summary>
public static class Program
{
    private const string DefaultBossModRoot = @"G:\Work\BossmodReborn\BossMod\Modules";
    private const string DefaultTrustConfigRoot = @"D:\Tencent Files\Download\TrustConfig";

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
        var repoRoot = ResolveRepoRoot(options.GetValueOrDefault("repo"));
        var irDir = options.GetValueOrDefault("ir") ?? options.GetValueOrDefault("out") ?? Path.Combine(repoRoot, "artifacts", "trust-gen-ir");
        var packsDir = options.GetValueOrDefault("packs") ?? options.GetValueOrDefault("out-packs") ?? Path.Combine(repoRoot, "trust-packs");
        var catalogPath = Path.Combine(irDir, "catalog.json");

        try
        {
            return command switch
            {
                "extract" => RunExtract(options, irDir, catalogPath),
                "compile-all" => RunCompileAll(options, catalogPath, packsDir, repoRoot),
                "audit" => RunAudit(options, catalogPath, packsDir, repoRoot),
                "export-sources" => RunExportSources(options, packsDir, repoRoot),
                _ => InvalidCommand(command)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[TrustScriptGen] ERROR: {ex.Message}");
            return 2;
        }
    }

    private static int RunExtract(Dictionary<string, string> options, string irDir, string catalogPath)
    {
        var bossModRoot = options.GetValueOrDefault("bossmod") ?? DefaultBossModRoot;
        var trustConfigRoot = options.GetValueOrDefault("trustconfig") ?? DefaultTrustConfigRoot;

        Console.WriteLine($"[extract] BossModRoot    : {bossModRoot}");
        Console.WriteLine($"[extract] TrustConfigRoot: {trustConfigRoot}");
        Console.WriteLine($"[extract] Output IR dir  : {irDir}");

        var metadata = new DutyMetadataCatalog(bossModRoot);
        var catalog = new ExtractionCatalogIr
        {
            SchemaVersion = 1,
            GeneratedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            BossModRoot = bossModRoot,
            TrustConfigRoot = trustConfigRoot
        };

        var bossModExtractor = new BossModExtractor(bossModRoot, metadata);
        bossModExtractor.ExtractInto(catalog);

        var legacyExtractor = new LegacyTrustConfigExtractor(trustConfigRoot);
        legacyExtractor.ExtractInto(catalog);

        Directory.CreateDirectory(irDir);
        File.WriteAllText(
            catalogPath,
            JsonSerializer.Serialize(catalog, IrJson.Options),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        // 按 14 包额外落盘分片 IR，便于逐包审阅与 AI 精修
        var byPack = catalog.Modules.GroupBy(m => m.PackName);
        foreach (var grp in byPack)
        {
            var packIrPath = Path.Combine(irDir, $"{grp.Key}.ir.json");
            File.WriteAllText(
                packIrPath,
                JsonSerializer.Serialize(grp.ToList(), IrJson.Options),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        var nonZeroArenas = catalog.Modules.Count(m => m.Arena.CenterX != 0f || m.Arena.CenterZ != 0f);
        Console.WriteLine($"[extract] Scanned {catalog.ScannedCsFiles} .cs files across {catalog.ScannedModuleDirectories} module directories.");
        Console.WriteLine($"[extract] Extracted {catalog.Modules.Count} Boss modules, {catalog.ZoneModules.Count} ZoneModules, {catalog.Dungeons.Count} 4-man dungeons, {catalog.LegacyDungeons.Count} sanitized legacy territories.");
        Console.WriteLine($"[extract] Non-(0,0) ArenaCenter: {nonZeroArenas}/{catalog.Modules.Count} ({(catalog.Modules.Count > 0 ? 100.0 * nonZeroArenas / catalog.Modules.Count : 0):F1}%).");
        Console.WriteLine($"[extract] Standard mapped components: {catalog.Modules.Sum(m => m.StandardMappedComponentCount)}, custom refinement components: {catalog.Modules.Sum(m => m.CustomComponentCount)}, cross-phase modules: {catalog.Modules.Count(m => m.HasCrossPhaseState)}.");
        if (catalog.ParseWarnings.Count > 0)
            Console.WriteLine($"[extract] Non-fatal parse warnings: {catalog.ParseWarnings.Count}");
        return 0;
    }

    private static int RunCompileAll(Dictionary<string, string> options, string catalogPath, string packsDir, string repoRoot)
    {
        if (!File.Exists(catalogPath))
        {
            Console.Error.WriteLine($"[compile-all] IR catalog not found at '{catalogPath}'. Run 'extract' first.");
            return 1;
        }

        var catalog = JsonSerializer.Deserialize<ExtractionCatalogIr>(File.ReadAllText(catalogPath), IrJson.Options)
            ?? throw new InvalidDataException("Failed to deserialize catalog.json.");

        var skipPacks = ParseSkipPacks(options.GetValueOrDefault("skip-pack"));
        if (skipPacks.Count > 0)
            Console.WriteLine($"[compile-all] Skipping packs (preserved untouched): {string.Join(", ", skipPacks)}");

        var compiler = new PackCompiler();
        var summary = compiler.CompileAll(catalog, packsDir, repoRoot, skipPacks);

        // 回写生成类名与相对路径至 catalog.json 供 audit Gate 2 精确比对
        File.WriteAllText(
            catalogPath,
            JsonSerializer.Serialize(catalog, IrJson.Options),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Console.WriteLine($"[compile-all] Generated {summary.PackCount} packs in '{packsDir}' (skipped={skipPacks.Count}).");
        Console.WriteLine($"[compile-all] Boss EncounterModules : {summary.EncounterCount}");
        Console.WriteLine($"[compile-all] 4-man DungeonFlows    : {summary.DungeonFlowCount}");
        Console.WriteLine($"[compile-all] Standard components   : {summary.StandardComponentInstances}");
        Console.WriteLine($"[compile-all] Custom skeletons      : {summary.CustomComponentInstances}");
        Console.WriteLine($"[compile-all] Cross-phase modules   : {summary.CrossPhaseModuleCount}");
        return 0;
    }

    private static int RunAudit(Dictionary<string, string> options, string catalogPath, string packsDir, string repoRoot)
    {
        if (!File.Exists(catalogPath))
        {
            Console.Error.WriteLine($"[audit] IR catalog not found at '{catalogPath}'. Run 'extract' and 'compile-all' first.");
            return 1;
        }

        var catalog = JsonSerializer.Deserialize<ExtractionCatalogIr>(File.ReadAllText(catalogPath), IrJson.Options)
            ?? throw new InvalidDataException("Failed to deserialize catalog.json.");

        var matrixOut = options.GetValueOrDefault("matrix-out")
            ?? Path.Combine(repoRoot, "docs", "trust-coverage-matrix.md");

        var auditor = new TrustPackAuditor();
        var report = auditor.RunAllGates(catalog, packsDir, repoRoot, matrixOut);

        Console.WriteLine($"[audit] Scanned .cs files        : {report.ScannedFiles}");
        Console.WriteLine($"[audit] Gate 1 (Safety/Compliance): {(report.Gate1Violations.Count == 0 ? "PASS" : $"FAIL ({report.Gate1Violations.Count})")}");
        Console.WriteLine($"[audit] Gate 2 (IR Fidelity)      : {(report.Gate2Violations.Count == 0 ? "PASS" : $"FAIL ({report.Gate2Violations.Count})")} (Modules={report.VerifiedEncounterModules}, StdActionIds={report.VerifiedStandardActionIds}, Flows={report.VerifiedDungeonFlows})");
        Console.WriteLine($"[audit] Gate 3 (Cross-Phase)      : {(report.Gate3Violations.Count == 0 ? "PASS" : $"FAIL ({report.Gate3Violations.Count})")} (CrossPhaseModules={report.VerifiedCrossPhaseModules})");
        Console.WriteLine($"[audit] Gate 5 (Coverage Matrix)  : {matrixOut}");

        foreach (var v in report.Gate1Violations.Take(20))
            Console.Error.WriteLine($"  {v}");
        foreach (var v in report.Gate2Violations.Take(20))
            Console.Error.WriteLine($"  {v}");
        foreach (var v in report.Gate3Violations.Take(20))
            Console.Error.WriteLine($"  {v}");

        return report.Passed ? 0 : 1;
    }

    private static int RunExportSources(Dictionary<string, string> options, string packsDir, string repoRoot)
    {
        List<string>? explicitOutDirs = null;
        if (options.TryGetValue("out", out var outOpt) && !string.IsNullOrWhiteSpace(outOpt))
        {
            explicitOutDirs = outOpt
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFullPath)
                .ToList();
        }

        var exporter = new SourceExporter();
        var summary = exporter.ExportSources(packsDir, repoRoot, explicitOutDirs);

        Console.WriteLine($"[export-sources] Scanned .cs files  : {summary.ScannedSourceFiles}");
        Console.WriteLine($"[export-sources] Indexed duties     : {summary.DutyCount}");
        Console.WriteLine($"[export-sources] 4-man DungeonFlows : {summary.FlowCount}");
        Console.WriteLine($"[export-sources] Boss Encounters    : {summary.EncounterCount}");
        Console.WriteLine($"[export-sources] Exported .cs files : {summary.ExportedSourceFiles}");
        Console.WriteLine($"[export-sources] Source index       : {Path.Combine(packsDir, "trust-index.json")}");
        foreach (var dir in summary.OutputDirectories)
            Console.WriteLine($"[export-sources] Exported to        : {dir}");
        return 0;
    }

    private static int InvalidCommand(string command)
    {
        Console.Error.WriteLine($"Unknown command '{command}'.");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: AEAssist4.TrustScriptGen <extract|compile-all|audit|export-sources> [options]");
        Console.WriteLine("  extract        [--bossmod <dir>] [--trustconfig <dir>] [--out <ir-dir>]");
        Console.WriteLine("  compile-all    [--ir <ir-dir>] [--out-packs <trust-packs-dir>] [--skip-pack <PackName[,PackName...]>]");
        Console.WriteLine("  audit          [--ir <ir-dir>] [--packs <trust-packs-dir>] [--matrix-out <md-path>]");
        Console.WriteLine("  export-sources [--packs <trust-packs-dir>] [--out <dir[,dir...]>]");
    }

    private static HashSet<string> ParseSkipPacks(string? raw)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw))
            return set;
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(part);
        return set;
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
            {
                var key = args[i][2..];
                var val = args[i + 1];
                if (dict.TryGetValue(key, out var existing))
                    dict[key] = $"{existing},{val}";
                else
                    dict[key] = val;
                i++;
            }
        }
        return dict;
    }

    private static string ResolveRepoRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
            return Path.GetFullPath(explicitRoot);

        var cur = Directory.GetCurrentDirectory();
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(Path.Combine(cur, "AEAssist4.sln")) && File.Exists(Path.Combine(cur, "Directory.Build.props")))
                return cur;
            cur = Path.GetDirectoryName(cur);
        }
        return Directory.GetCurrentDirectory();
    }
}
