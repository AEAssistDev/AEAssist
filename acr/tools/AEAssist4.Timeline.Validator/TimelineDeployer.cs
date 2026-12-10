using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator;

/// <summary>时间轴一键部署选项。</summary>
public sealed record TimelineDeployOptions
{
    /// <summary>可选副本轴文件路径（<c>.encounter.json</c>）。</summary>
    public string? EncounterPath { get; init; }

    /// <summary>可选职业轴文件路径（<c>.job.json</c>）。</summary>
    public string? JobPath { get; init; }

    /// <summary>目标插件 <c>Timelines/</c> 根目录（缺省时读取用户配置或自动探测）。</summary>
    public string? TimelinesDir { get; init; }

    /// <summary>可选的脚本源根目录（缺省为 <see cref="JobPath"/> 所在目录）。</summary>
    public string? ScriptsBaseDir { get; init; }

    /// <summary>覆盖既有文件前是否创建 <c>.bak.&lt;timestamp&gt;</c> 备份（默认 true）。</summary>
    public bool Backup { get; init; } = true;

    /// <summary>可选用户配置文件路径（缺省读取默认路径，便于测试隔离）。</summary>
    public string? CliConfigPath { get; init; }
}

/// <summary>时间轴一键部署结果。</summary>
public sealed record TimelineDeployResult
{
    /// <summary>本次写入或覆盖的目标文件列表（含副本轴、职业轴与关联脚本）。</summary>
    public IReadOnlyList<string> DeployedFiles { get; init; } = [];

    /// <summary>覆盖前生成的备份文件列表。</summary>
    public IReadOnlyList<string> BackupFiles { get; init; } = [];

    /// <summary>副本轴部署目标路径（未部署副本轴时为 null）。</summary>
    public string? EncounterTargetPath { get; init; }

    /// <summary>职业轴部署目标路径（未部署职业轴时为 null）。</summary>
    public string? JobTargetPath { get; init; }

    /// <summary>部署的关联 <c>.cs</c> 脚本目标路径列表。</summary>
    public IReadOnlyList<string> ScriptTargetPaths { get; init; } = [];
}

/// <summary>
/// 时间轴部署器：先用 <see cref="TimelineDocumentValidator"/> 校验源文档，再按宿主
/// <see cref="AEAssist4.CombatRoutine.Timeline"/> 目录规范写入 <c>Timelines/encounters/</c>、
/// <c>Timelines/jobs/</c> 与关联 <c>scripts[]</c>，并在覆盖前自动备份。
/// </summary>
public static class TimelineDeployer
{
    /// <summary>执行校验并部署时间轴文件到 AEAssist4 <c>Timelines/</c> 目录。</summary>
    public static TimelineDeployResult Deploy(TimelineDeployOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var hasEncounter = !string.IsNullOrWhiteSpace(options.EncounterPath);
        var hasJob = !string.IsNullOrWhiteSpace(options.JobPath);
        if (!hasEncounter && !hasJob)
            throw new ArgumentException("At least one of EncounterPath or JobPath must be provided.", nameof(options));

        var timelinesDir = ResolveTimelinesDir(options.TimelinesDir, options.CliConfigPath);
        var deployedFiles = new List<string>();
        var backupFiles = new List<string>();
        var scriptTargets = new List<string>();
        string? encounterTargetPath = null;
        string? jobTargetPath = null;

        string territoryFolder = "default";
        string? encounterIdFromEncounter = null;

        if (hasEncounter)
        {
            var encSourcePath = Path.GetFullPath(options.EncounterPath!);
            if (!File.Exists(encSourcePath))
                throw new FileNotFoundException($"Encounter file not found: {encSourcePath}", encSourcePath);

            var encJson = File.ReadAllText(encSourcePath);
            TimelineDocumentValidator.Validate(encJson, encSourcePath, requireAcrId: false);

            using var encDoc = JsonDocument.Parse(encJson);
            var root = encDoc.RootElement;

            if (TryReadTerritoryId(root, out var tid))
                territoryFolder = tid.ToString(CultureInfo.InvariantCulture);

            encounterIdFromEncounter = ReadEncounterId(root, encSourcePath, ".encounter");
            var encDestDir = Path.Combine(timelinesDir, "encounters", territoryFolder);
            encounterTargetPath = Path.GetFullPath(Path.Combine(encDestDir, $"{encounterIdFromEncounter}.encounter.json"));

            Directory.CreateDirectory(encDestDir);
            if (BackupIfExists(encounterTargetPath, options.Backup) is { } encBackup)
                backupFiles.Add(encBackup);
            File.WriteAllText(encounterTargetPath, encJson);
            deployedFiles.Add(encounterTargetPath);
        }

        if (hasJob)
        {
            var jobSourcePath = Path.GetFullPath(options.JobPath!);
            if (!File.Exists(jobSourcePath))
                throw new FileNotFoundException($"Job file not found: {jobSourcePath}", jobSourcePath);

            var jobJson = File.ReadAllText(jobSourcePath);
            TimelineDocumentValidator.Validate(jobJson, jobSourcePath, requireAcrId: true);

            using var jobDoc = JsonDocument.Parse(jobJson);
            var root = jobDoc.RootElement;

            if (!hasEncounter && TryReadTerritoryId(root, out var jobTid))
                territoryFolder = jobTid.ToString(CultureInfo.InvariantCulture);

            var acrId = SanitizePathSegment(
                TryGetNonEmptyString(root, "acrId")
                ?? throw new FormatException($"{jobSourcePath}: missing required top-level 'acrId'."),
                "acrId");

            var encounterId = SanitizePathSegment(
                TryGetNonEmptyString(root, "encounterId")
                ?? encounterIdFromEncounter
                ?? TryGetNonEmptyString(root, "id")
                ?? StripCompoundExtension(jobSourcePath, ".job"),
                "encounterId");

            var jobDestDir = Path.GetFullPath(Path.Combine(timelinesDir, "jobs", territoryFolder, acrId));
            var jobDestDirWithSep = EnsureTrailingSeparator(jobDestDir);
            jobTargetPath = Path.GetFullPath(Path.Combine(jobDestDir, $"{encounterId}.job.json"));

            var sourceScriptsBase = !string.IsNullOrWhiteSpace(options.ScriptsBaseDir)
                ? Path.GetFullPath(options.ScriptsBaseDir)
                : Path.GetDirectoryName(jobSourcePath)!;
            var sourceScriptsBaseWithSep = EnsureTrailingSeparator(sourceScriptsBase);

            // 先校验所有脚本路径和源存在性，避免部分写入后失败。
            var scriptCopies = CollectScriptCopies(root, jobSourcePath, sourceScriptsBase, sourceScriptsBaseWithSep, jobDestDir, jobDestDirWithSep);

            Directory.CreateDirectory(jobDestDir);
            if (BackupIfExists(jobTargetPath, options.Backup) is { } jobBackup)
                backupFiles.Add(jobBackup);
            File.WriteAllText(jobTargetPath, jobJson);
            deployedFiles.Add(jobTargetPath);

            foreach (var (srcScript, destScript) in scriptCopies)
            {
                var destParent = Path.GetDirectoryName(destScript);
                if (!string.IsNullOrEmpty(destParent))
                    Directory.CreateDirectory(destParent);

                if (BackupIfExists(destScript, options.Backup) is { } scriptBackup)
                    backupFiles.Add(scriptBackup);

                File.Copy(srcScript, destScript, overwrite: true);
                scriptTargets.Add(destScript);
                deployedFiles.Add(destScript);
            }
        }

        return new TimelineDeployResult
        {
            DeployedFiles = deployedFiles,
            BackupFiles = backupFiles,
            EncounterTargetPath = encounterTargetPath,
            JobTargetPath = jobTargetPath,
            ScriptTargetPaths = scriptTargets,
        };
    }

    private static string ResolveTimelinesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.TimelinesDir))
            return Path.GetFullPath(cfg.TimelinesDir);

        return Path.GetFullPath(TimelineCliConfig.DetectDefaultTimelinesDir());
    }

    private static List<(string SourcePath, string DestPath)> CollectScriptCopies(
        JsonElement jobRoot,
        string jobSourcePath,
        string sourceBaseDir,
        string sourceBaseWithSep,
        string destJobDir,
        string destJobDirWithSep)
    {
        var copies = new List<(string, string)>();
        if (!jobRoot.TryGetProperty("scripts", out var scriptsEl) || scriptsEl.ValueKind != JsonValueKind.Array)
            return copies;

        foreach (var entry in scriptsEl.EnumerateArray())
        {
            string? rawPath = entry.ValueKind switch
            {
                JsonValueKind.String => entry.GetString(),
                JsonValueKind.Object when entry.TryGetProperty("path", out var pathEl) && pathEl.ValueKind == JsonValueKind.String => pathEl.GetString(),
                _ => throw new FormatException($"{jobSourcePath}: invalid scripts entry; expected relative .cs path string."),
            };

            if (string.IsNullOrWhiteSpace(rawPath))
                throw new FormatException($"{jobSourcePath}: script path cannot be empty.");

            if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawPath, out var normalized, out var reason))
                throw new FormatException($"{jobSourcePath}: invalid script path '{rawPath}': {reason}");

            var srcFull = Path.GetFullPath(Path.Combine(sourceBaseDir, normalized));
            if (!srcFull.StartsWith(sourceBaseWithSep, StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"{jobSourcePath}: script path '{rawPath}' escapes source directory.");

            if (!File.Exists(srcFull))
                throw new FileNotFoundException($"Referenced timeline script not found: {srcFull}", srcFull);

            var destFull = Path.GetFullPath(Path.Combine(destJobDir, normalized));
            if (!destFull.StartsWith(destJobDirWithSep, StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"{jobSourcePath}: script path '{rawPath}' escapes target job directory.");

            copies.Add((srcFull, destFull));
        }

        return copies;
    }

    private static bool TryReadTerritoryId(JsonElement root, out uint territoryId)
    {
        territoryId = 0;
        if (!root.TryGetProperty("territoryId", out var tidEl)
            || tidEl.ValueKind != JsonValueKind.Number
            || !tidEl.TryGetUInt32(out var parsed)
            || parsed == 0)
        {
            return false;
        }

        territoryId = parsed;
        return true;
    }

    private static string ReadEncounterId(JsonElement root, string sourcePath, string suffixToStrip)
    {
        var raw = TryGetNonEmptyString(root, "encounterId")
            ?? TryGetNonEmptyString(root, "id")
            ?? StripCompoundExtension(sourcePath, suffixToStrip);

        return SanitizePathSegment(raw, "encounterId");
    }

    private static string? TryGetNonEmptyString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
            return null;

        var s = el.GetString();
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static string StripCompoundExtension(string filePath, string compoundSuffix)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (name.EndsWith(compoundSuffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^compoundSuffix.Length];
        return name;
    }

    private static string SanitizePathSegment(string raw, string fieldName)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0
            || trimmed is "." or ".."
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.IndexOfAny(['/', '\\', ':', '\0']) >= 0
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new FormatException($"Invalid {fieldName} '{raw}': contains forbidden path characters.");
        }

        return trimmed;
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static string? BackupIfExists(string destPath, bool backup)
    {
        if (!backup || !File.Exists(destPath))
            return null;

        var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var candidate = $"{destPath}.bak.{timestamp}";
        var suffix = 1;
        while (File.Exists(candidate))
        {
            candidate = $"{destPath}.bak.{timestamp}.{suffix}";
            suffix++;
        }

        File.Copy(destPath, candidate, overwrite: false);
        return candidate;
    }
}
