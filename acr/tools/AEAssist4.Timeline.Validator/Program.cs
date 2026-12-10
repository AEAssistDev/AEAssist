using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;
using AEAssist4.Timeline.Validator.Generation.Job;
using AEAssist4.Timeline.Validator.Validation;

namespace AEAssist4.Timeline.Validator;

/// <summary>
/// 时间轴与副本轴 JSON 的离线合法性校验与生成器 CLI：
/// 保留既有 <c>--file</c> / <c>--dir</c> 校验模式（退出码 0/1/2），并支持
/// <c>generate-encounter</c>、<c>generate-job</c>、<c>inspect</c>、
/// <c>export-capabilities</c> 与五级校验 <c>validate</c> 子命令。
/// </summary>
internal static class Program
{
    private const string Usage = """
        usage:
          AEAssist4.Timeline.Validator --file <timeline.json> [--file ...] [--dir <folder>]
          AEAssist4.Timeline.Validator export-capabilities [--acr-dir <dir>] (--out-dir <dir> | --out <file>) [--acr <id|folder>]
          AEAssist4.Timeline.Validator validate [--level=L1|L2|L3|L4|L5|all] [--encounter <path>] [--job <path>] [--file <path>] [--capabilities <path>] [--acr-dir <dir>] [--profile <name|path>] [--json <report.json>]
          AEAssist4.Timeline.Validator generate-encounter [--encounter <id>] [--reports <code:fight,...>] [--cache-dir <dir>] --out <out.encounter.json> [--id <id>] [--title <title>] [--territory-id <uint>] [--lumina-json <path>] [--lumina-dir <dir>] [--credentials <path>] [--realm global|cn]
          AEAssist4.Timeline.Validator generate-job --encounter-file <in.encounter.json> --profile <name|path> --out <out.job.json> [--existing <old.job.json>] [--job-casts <casts.json>]
          AEAssist4.Timeline.Validator inspect --encounter-file <in.encounter.json> [--job-file <in.job.json>] [--profile <name|path>] [--out <report.md>]
        """;

    private static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal))
        {
            return args[0] switch
            {
                "export-capabilities" => RunExportCapabilities(args[1..]),
                "validate" => RunValidateSubcommand(args[1..]),
                "generate-encounter" => await RunGenerateEncounterAsync(args[1..]),
                "generate-job" => RunGenerateJob(args[1..]),
                "inspect" => RunInspect(args[1..]),
                _ => InvalidSubcommand(args[0]),
            };
        }

        return RunValidateMode(args);
    }

    private static int InvalidSubcommand(string subcommand)
    {
        Console.Error.WriteLine($"error: unknown subcommand '{subcommand}'.");
        Console.Error.WriteLine(Usage);
        return 2;
    }

    private static int RunValidateMode(string[] args)
    {
        List<string> files;
        try
        {
            if (!TryCollectFiles(args, out files, out var argumentError))
            {
                Console.Error.WriteLine(argumentError);
                Console.Error.WriteLine(Usage);
                return 2;
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 2;
        }

        var failed = 0;
        foreach (var file in files)
        {
            try
            {
                ValidateFile(file);
                Console.WriteLine($"OK   {file}");
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failed++;
                Console.WriteLine($"FAIL {file}: {exception.Message}");
            }
        }

        Console.WriteLine($"{files.Count - failed}/{files.Count} valid");
        return failed == 0 ? 0 : 1;
    }

    private static async Task<int> RunGenerateEncounterAsync(string[] args)
    {
        if (!TryParseOptions(args, out var opts, out var err))
        {
            Console.Error.WriteLine(err);
            return 2;
        }

        if (!opts.TryGetValue("out", out var outPath) || string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("error: generate-encounter requires --out <path>.");
            return 2;
        }

        try
        {
            int? encounterId = opts.TryGetValue("encounter", out var encStr) && int.TryParse(encStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedEnc)
                ? parsedEnc
                : null;
            var reports = opts.TryGetValue("reports", out var repStr) && !string.IsNullOrWhiteSpace(repStr)
                ? FflogsEncounterSampler.ParseReportRefs(repStr)
                : [];
            opts.TryGetValue("cache-dir", out var cacheDir);
            opts.TryGetValue("credentials", out var credPath);
            var realm = opts.TryGetValue("realm", out var rStr) && rStr.Equals("cn", StringComparison.OrdinalIgnoreCase)
                ? FflogsSiteRealm.Cn
                : FflogsSiteRealm.Global;
            var samplesPerBucket = opts.TryGetValue("samples-per-bucket", out var spbStr) && int.TryParse(spbStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var spb)
                ? spb
                : 3;

            var lumina = LuminaLookupAdapter.Empty;
            if (opts.TryGetValue("lumina-json", out var lumJson) && !string.IsNullOrWhiteSpace(lumJson))
                lumina = LuminaLookupAdapter.LoadFromJsonFile(lumJson);
            else if (opts.TryGetValue("lumina-dir", out var lumDir) && !string.IsNullOrWhiteSpace(lumDir))
                lumina = LuminaLookupAdapter.LoadFromDirectory(lumDir);

            var sampler = new FflogsEncounterSampler();
            var fights = await sampler.SampleAsync(new FflogsEncounterSampleRequest
            {
                EncounterId = encounterId,
                ExplicitReports = reports,
                CacheDir = cacheDir,
                SamplesPerBucket = samplesPerBucket,
                Realm = realm,
                CredentialsPath = credPath,
            });

            var id = opts.TryGetValue("id", out var explicitId) && !string.IsNullOrWhiteSpace(explicitId)
                ? explicitId
                : Path.GetFileNameWithoutExtension(outPath).Replace(".encounter", string.Empty, StringComparison.OrdinalIgnoreCase);

            uint? territoryId = opts.TryGetValue("territory-id", out var tidStr) && uint.TryParse(tidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tid)
                ? tid
                : null;

            var result = MultiLogPhaseAnalyzer.Analyze(fights, lumina, new EncounterAnalysisOptions
            {
                EncounterId = id,
                Title = opts.TryGetValue("title", out var t) ? t : null,
                TerritoryId = territoryId,
                FflogsEncounterId = encounterId,
                Patch = opts.TryGetValue("patch", out var p) ? p : null,
            });

            var json = MultiLogPhaseAnalyzer.SerializeEncounterJson(result);
            TimelineDocumentValidator.Validate(json, outPath, requireAcrId: false);

            var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);
            await File.WriteAllTextAsync(outPath, json);

            Console.WriteLine($"OK   generated {outPath} (phases={result.Schedule.PhaseGraph?.Phases.Count ?? 0}, lengthMs={result.Schedule.LengthMs}, unresolved={result.Unresolved.Count})");
            return 0;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or IOException or HttpRequestException or JsonException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int RunGenerateJob(string[] args)
    {
        if (!TryParseOptions(args, out var opts, out var err))
        {
            Console.Error.WriteLine(err);
            return 2;
        }

        if (!opts.TryGetValue("encounter-file", out var encFile) || string.IsNullOrWhiteSpace(encFile)
            || !opts.TryGetValue("profile", out var profileName) || string.IsNullOrWhiteSpace(profileName)
            || !opts.TryGetValue("out", out var outPath) || string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("error: generate-job requires --encounter-file, --profile, and --out.");
            return 2;
        }

        try
        {
            var encounterJson = File.ReadAllText(encFile);
            var profile = JobProfileLoader.Load(profileName);

            IReadOnlyList<long>? observedBursts = null;
            if (opts.TryGetValue("job-casts", out var castsPath) && !string.IsNullOrWhiteSpace(castsPath))
            {
                using var castsDoc = JsonDocument.Parse(File.ReadAllText(castsPath));
                if (castsDoc.RootElement.ValueKind == JsonValueKind.Array)
                    observedBursts = castsDoc.RootElement.EnumerateArray().Select(static e => e.GetInt64()).ToArray();
            }

            var generated = JobTimelineGenerator.GenerateFromEncounterJson(
                encounterJson,
                profile,
                new JobGenerationOptions { ObservedBurstCastMs = observedBursts },
                encFile);

            JobTimelineDocument finalDoc = generated;
            if (opts.TryGetValue("existing", out var existingPath) && !string.IsNullOrWhiteSpace(existingPath))
            {
                using var encDoc = JsonDocument.Parse(encounterJson);
                var encSchedule = TimelineScheduleReader.Read(encDoc.RootElement.GetProperty("schedule"), encFile);
                var existingJson = File.ReadAllText(existingPath);
                var mergeResult = TimelinePatchMerger.Merge(existingJson, generated, encSchedule);
                finalDoc = mergeResult.MergedDocument;

                foreach (var w in mergeResult.Warnings)
                    Console.Error.WriteLine($"WARN {w}");
            }

            var json = JobTimelineSerializer.Serialize(finalDoc);
            TimelineDocumentValidator.Validate(json, outPath, requireAcrId: true);

            var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);
            File.WriteAllText(outPath, json);

            Console.WriteLine($"OK   generated {outPath} (acrId={finalDoc.AcrId}, bursts={finalDoc.BurstPlan.Windows.Count}, mitigations={finalDoc.MitigationPlan.Count})");
            return 0;
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException or IOException or JsonException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int RunInspect(string[] args)
    {
        if (!TryParseOptions(args, out var opts, out var err))
        {
            Console.Error.WriteLine(err);
            return 2;
        }

        if (!opts.TryGetValue("encounter-file", out var encFile) || string.IsNullOrWhiteSpace(encFile))
        {
            Console.Error.WriteLine("error: inspect requires --encounter-file.");
            return 2;
        }

        try
        {
            var encJson = File.ReadAllText(encFile);
            using var encDoc = JsonDocument.Parse(encJson);
            TimelineDocumentValidator.Validate(encDoc.RootElement, encFile, requireAcrId: false);
            var schedule = TimelineScheduleReader.Read(encDoc.RootElement.GetProperty("schedule"), encFile);
            var encId = encDoc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : Path.GetFileNameWithoutExtension(encFile);

            JobTimelineDocument? job = null;
            if (opts.TryGetValue("job-file", out var jobFile) && !string.IsNullOrWhiteSpace(jobFile))
            {
                var jobJson = File.ReadAllText(jobFile);
                TimelineDocumentValidator.Validate(jobJson, jobFile, requireAcrId: true);
                job = JobTimelineSerializer.Deserialize(jobJson);
            }

            JobProfileDocument? profile = null;
            if (opts.TryGetValue("profile", out var profileName) && !string.IsNullOrWhiteSpace(profileName))
                profile = JobProfileLoader.Load(profileName);

            var markdown = TimelineInspector.Inspect(schedule, job, profile, encId);
            if (opts.TryGetValue("out", out var outPath) && !string.IsNullOrWhiteSpace(outPath))
            {
                var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
                if (!string.IsNullOrEmpty(outDir))
                    Directory.CreateDirectory(outDir);
                File.WriteAllText(outPath, markdown);
            }

            Console.Write(markdown);
            return 0;
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException or IOException or JsonException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int RunExportCapabilities(string[] args)
    {
        if (!TryParseOptions(args, out var opts, out var err))
        {
            Console.Error.WriteLine(err);
            return 2;
        }

        opts.TryGetValue("acr-dir", out var explicitAcrDir);
        opts.TryGetValue("out-dir", out var outDir);
        opts.TryGetValue("out", out var outFile);
        opts.TryGetValue("acr", out var acrFilter);

        if (string.IsNullOrWhiteSpace(outDir) && string.IsNullOrWhiteSpace(outFile))
        {
            Console.Error.WriteLine("error: export-capabilities requires --out-dir <dir> or --out <file>.");
            return 2;
        }

        var acrDir = CapabilitiesCommand.TryResolveAcrDirectory(explicitAcrDir);
        if (acrDir is null)
        {
            Console.Error.WriteLine($"error: ACR directory not found ({explicitAcrDir ?? "Output/Release/ACR or Output/Debug/ACR"}).");
            return 2;
        }

        try
        {
            var exported = CapabilitiesCommand.ExportFromAcrDirectory(
                acrDir,
                acrFilter,
                static msg => Console.Error.WriteLine($"WARN {msg}"));

            if (exported.Count == 0)
            {
                Console.Error.WriteLine($"error: no ACR rotations exported from '{acrDir}'.");
                return 1;
            }

            if (!string.IsNullOrWhiteSpace(outFile))
            {
                if (exported.Count > 1)
                {
                    Console.Error.WriteLine($"error: --out <file> matched {exported.Count} rotations; specify --acr <acrId|folder> or use --out-dir.");
                    return 2;
                }

                var dir = Path.GetDirectoryName(Path.GetFullPath(outFile));
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                var json = CapabilitiesCommand.SerializeManifest(exported[0].Manifest);
                File.WriteAllText(outFile, json);
                Console.WriteLine($"OK   exported {exported[0].Manifest.AcrId} -> {outFile}");
                return 0;
            }

            Directory.CreateDirectory(outDir!);
            foreach (var item in exported)
            {
                var fileName = $"acr-capabilities.{item.Manifest.AcrId}.json";
                var path = Path.Combine(outDir!, fileName);
                File.WriteAllText(path, CapabilitiesCommand.SerializeManifest(item.Manifest));
                Console.WriteLine(
                    $"OK   {item.Manifest.AcrId} -> {path} " +
                    $"(actions={item.Manifest.ActionKeys.Count}, commands={item.Manifest.CommandNames.Count}, " +
                    $"mutations={item.Manifest.MutationKeys.Count}, gauge={item.Manifest.JobGaugeFields.Count})");
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int RunValidateSubcommand(string[] args)
    {
        if (!TryParseOptions(args, out var opts, out var err))
        {
            Console.Error.WriteLine(err);
            return 2;
        }

        var level = opts.TryGetValue("level", out var lvl) && !string.IsNullOrWhiteSpace(lvl) ? lvl : "all";
        if (!TimelineValidatorRunner.TryParseLevels(level, out _, out var levelErr))
        {
            Console.Error.WriteLine(levelErr);
            return 2;
        }

        opts.TryGetValue("encounter", out var encPath);
        if (string.IsNullOrWhiteSpace(encPath))
            opts.TryGetValue("encounter-file", out encPath);

        opts.TryGetValue("job", out var jobPath);
        if (string.IsNullOrWhiteSpace(jobPath))
            opts.TryGetValue("job-file", out jobPath);

        if (string.IsNullOrWhiteSpace(encPath) && string.IsNullOrWhiteSpace(jobPath) && opts.TryGetValue("file", out var singleFile))
        {
            if (singleFile.EndsWith(".encounter.json", StringComparison.OrdinalIgnoreCase))
                encPath = singleFile;
            else
                jobPath = singleFile;
        }

        if (string.IsNullOrWhiteSpace(encPath) && string.IsNullOrWhiteSpace(jobPath))
        {
            Console.Error.WriteLine("error: validate requires --encounter <path>, --job <path>, or --file <path>.");
            return 2;
        }

        if (!string.IsNullOrWhiteSpace(encPath) && !File.Exists(encPath))
        {
            Console.Error.WriteLine($"error: encounter file not found: {encPath}");
            return 2;
        }

        if (!string.IsNullOrWhiteSpace(jobPath) && !File.Exists(jobPath))
        {
            Console.Error.WriteLine($"error: job file not found: {jobPath}");
            return 2;
        }

        opts.TryGetValue("capabilities", out var capPath);
        opts.TryGetValue("acr-dir", out var acrDir);
        opts.TryGetValue("profile", out var profile);
        opts.TryGetValue("json", out var jsonPath);

        try
        {
            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encPath,
                JobPath = jobPath,
                Level = level,
                CapabilitiesPath = capPath,
                AcrDirectory = acrDir,
                ProfileNameOrPath = profile,
                JsonReportPath = jsonPath,
            });

            foreach (var f in report.Findings)
            {
                var prefix = f.Severity switch
                {
                    ValidationSeverity.Error => "ERR ",
                    ValidationSeverity.Warning => "WARN",
                    _ => "INFO",
                };
                Console.WriteLine($"{prefix} [{f.Level}/{f.Code}] {f.Message}{(f.Location is null ? string.Empty : $" ({f.Location})")}");
            }

            Console.WriteLine(report.Summary);
            return report.Passed ? 0 : 1;
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or DirectoryNotFoundException or IOException or FormatException or JsonException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return ex is ArgumentException or FileNotFoundException or DirectoryNotFoundException ? 2 : 1;
        }
    }

    private static bool TryParseOptions(string[] args, out Dictionary<string, string> options, out string error)
    {
        options = new Dictionary<string, string>(StringComparer.Ordinal);
        error = string.Empty;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"error: unexpected argument '{arg}'.";
                return false;
            }

            var eq = arg.IndexOf('=');
            if (eq > 2)
            {
                var key = arg[2..eq];
                var val = arg[(eq + 1)..];
                options[key] = val;
            }
            else
            {
                var key = arg[2..];
                if (i + 1 >= args.Length)
                {
                    error = $"error: missing value for option '--{key}'.";
                    return false;
                }
                options[key] = args[++i];
            }
        }

        return true;
    }

    private static bool TryCollectFiles(string[] args, out List<string> files, out string error)
    {
        files = [];
        error = string.Empty;

        if (args.Length == 0)
        {
            error = "error: no input files or directories specified.";
            return false;
        }

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            string option;
            string value;

            if (argument is "--file" or "--dir")
            {
                if (index + 1 >= args.Length)
                {
                    error = $"error: missing value for option '{argument}'.";
                    return false;
                }

                option = argument;
                value = args[++index];
            }
            else if (argument.StartsWith("--file=", StringComparison.Ordinal))
            {
                option = "--file";
                value = argument["--file=".Length..];
            }
            else if (argument.StartsWith("--dir=", StringComparison.Ordinal))
            {
                option = "--dir";
                value = argument["--dir=".Length..];
            }
            else
            {
                error = $"error: unknown option '{argument}'.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                error = $"error: empty value for option '{option}'.";
                return false;
            }

            if (option == "--file")
            {
                files.Add(value);
                continue;
            }

            if (!Directory.Exists(value))
                throw new InvalidDataException($"directory not found: {value}");

            var discovered = new List<string>();
            CollectDirectoryJsonFiles(value, discovered);
            discovered.Sort(StringComparer.Ordinal);
            files.AddRange(discovered);
        }

        if (files.Count == 0)
        {
            error = "error: no timeline JSON files matched the given inputs.";
            return false;
        }

        return true;
    }

    // 递归枚举目录下的 *.json，同时跳过同目录的 `responses/` 子目录：
    // `responses/<fight-id>.json` 是应对轴信封（schema v1），不是副本轴/时间轴文档（schema v4）。
    private static void CollectDirectoryJsonFiles(string directory, List<string> target)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
            target.Add(file);

        foreach (var subDirectory in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDirectory);
            if (string.Equals(name, "responses", StringComparison.OrdinalIgnoreCase))
                continue;
            CollectDirectoryJsonFiles(subDirectory, target);
        }
    }

    private static void ValidateFile(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"file not found: {path}");

        var json = File.ReadAllText(path);
        TimelineDocumentValidator.Validate(json, path, requireAcrId: false);
    }
}
