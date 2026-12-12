using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Job;
using AEAssist4.Timeline.Validator.Validation;

namespace AEAssist4.Timeline.Validator.Studio;

/// <summary>
/// Timeline Studio 工作区发现与缓存服务：
/// 负责目录解析、副本轴/职业轴扫描（按 mtime + length 缓存元信息）、自动配对、档案与 ACR 能力清单装载，以及工作区快照构建。
/// </summary>
internal sealed class StudioWorkspaceDiscovery
{
    private readonly ConcurrentDictionary<string, CachedFileMeta<DiscoveredEncounterItem>> _encounterCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CachedFileMeta<DiscoveredJobItem>> _jobCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DiscoveredJobProfileInfo> _jobProfiles = [];
    private readonly List<AcrCapabilityManifest> _capabilities = [];

    /// <summary>解析后的游戏时间轴根目录（<c>Timelines/</c>）。</summary>
    public string TimelinesDir { get; }

    /// <summary>解析后的 ACR 能力清单目录。</summary>
    public string? CapabilitiesDir { get; }

    /// <summary>解析后的职业档案目录。</summary>
    public string? JobProfilesDir { get; }

    /// <summary>解析后的 ACR 包根目录。</summary>
    public string? AcrDir { get; }

    /// <summary>初始化工作区发现服务并加载预置职业档案与 ACR 能力清单。</summary>
    public StudioWorkspaceDiscovery(TimelineStudioOptions options)
    {
        TimelinesDir = ResolveTimelinesDir(options.TimelinesDir, options.CliConfigPath);
        CapabilitiesDir = ResolveCapabilitiesDir(options.CapabilitiesDir, options.CliConfigPath);
        JobProfilesDir = ResolveJobProfilesDir(options.JobProfilesDir, options.CliConfigPath);
        AcrDir = !string.IsNullOrWhiteSpace(options.AcrDir)
            ? CapabilitiesCommand.TryResolveAcrDirectory(options.AcrDir)
            : TimelineCliConfig.DetectDefaultAcrDir() ?? CapabilitiesCommand.TryResolveAcrDirectory(null);

        LoadJobProfiles();
        LoadCapabilities();
    }

    /// <summary>构建发送给前端的工作区状态快照。</summary>
    public StudioStateResponse BuildStateSnapshot(string? currentEncPath, string? currentJobPath)
    {
        var encounters = DiscoverEncounters(currentEncPath);
        var jobs = DiscoverJobs(currentJobPath);

        LoadedEncounterState? encState = null;
        if (currentEncPath is not null && File.Exists(currentEncPath))
        {
            var json = File.ReadAllText(currentEncPath);
            var (encId, encHash) = TryInspectEncounter(json, currentEncPath);
            encState = new LoadedEncounterState(currentEncPath, json, encId, encHash);
        }

        LoadedJobState? jobState = null;
        var scripts = new List<LoadedScriptState>();
        if (currentJobPath is not null && File.Exists(currentJobPath))
        {
            var json = File.ReadAllText(currentJobPath);
            var (acrId, encId, scriptPaths) = TryInspectJob(json);
            jobState = new LoadedJobState(currentJobPath, json, acrId, encId);

            var jobDir = Path.GetDirectoryName(currentJobPath)!;
            var jobDirWithSep = StudioPathGuard.EnsureTrailingSeparator(jobDir);
            foreach (var rawScript in scriptPaths)
            {
                if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawScript, out var normalized, out _))
                    continue;

                var fullScript = Path.GetFullPath(Path.Combine(jobDir, normalized));
                if (!fullScript.StartsWith(jobDirWithSep, StringComparison.OrdinalIgnoreCase))
                    continue;

                var content = File.Exists(fullScript) ? File.ReadAllText(fullScript) : string.Empty;
                scripts.Add(new LoadedScriptState(fullScript, normalized, content));
            }
        }

        return new StudioStateResponse
        {
            Ok = true,
            TimelinesDir = TimelinesDir,
            DiscoveredEncounters = encounters,
            DiscoveredJobs = jobs,
            Encounter = encState,
            Job = jobState,
            Scripts = scripts,
            JobProfiles = _jobProfiles,
            Capabilities = _capabilities,
        };
    }

    /// <summary>根据职业轴 JSON 中的 <c>acrId</c> 匹配对应职业档案路径。</summary>
    public string? TryMatchProfilePathForJobJson(string? jobJson)
    {
        if (string.IsNullOrWhiteSpace(jobJson))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(jobJson);
            if (!doc.RootElement.TryGetProperty("acrId", out var acrEl) || acrEl.ValueKind != JsonValueKind.String)
                return null;

            var acrId = acrEl.GetString();
            if (string.IsNullOrWhiteSpace(acrId))
                return null;

            var matched = _jobProfiles.FirstOrDefault(p => string.Equals(p.AcrId, acrId, StringComparison.OrdinalIgnoreCase));
            return matched?.Path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>按同 <c>encounterId</c> 尝试为指定职业轴自动配对副本时间轴。</summary>
    public string? TryAutoPairEncounter(string jobPath)
    {
        string? encounterId = null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jobPath));
            if (doc.RootElement.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String)
                encounterId = encEl.GetString();
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(encounterId))
            return null;

        var searchDirs = new List<string>();
        searchDirs.AddRange(RepoRoots("encounters"));

        var jobDir = Path.GetDirectoryName(Path.GetFullPath(jobPath));
        if (!string.IsNullOrEmpty(jobDir))
        {
            searchDirs.Add(jobDir);
            var parent1 = Path.GetDirectoryName(jobDir);
            if (!string.IsNullOrEmpty(parent1))
            {
                var siblingEnc1 = Path.Combine(parent1, "encounters");
                if (Directory.Exists(siblingEnc1))
                    searchDirs.Add(siblingEnc1);

                var parent2 = Path.GetDirectoryName(parent1);
                if (!string.IsNullOrEmpty(parent2))
                {
                    var siblingEnc2 = Path.Combine(parent2, "encounters");
                    if (Directory.Exists(siblingEnc2))
                        searchDirs.Add(siblingEnc2);
                }
            }
        }

        foreach (var dir in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in EnumerateTimelineJsonFiles(dir))
            {
                if (string.Equals(file, jobPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("schedule", out _))
                        continue;
                    if (root.TryGetProperty("kind", out var kEl) && kEl.ValueKind == JsonValueKind.String
                        && string.Equals(kEl.GetString(), "job", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var candidateId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                        ? idEl.GetString()
                        : StripCompoundExtension(file, ".encounter");

                    if (string.Equals(candidateId, encounterId, StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(file);
                }
                catch
                {
                }
            }
        }

        return null;
    }

    /// <summary>判断副本时间轴与职业时间轴是否指向同一 <c>encounterId</c>。</summary>
    public static bool EncounterMatchesJob(string encPath, string jobPath)
    {
        try
        {
            var (encId, _) = TryInspectEncounter(File.ReadAllText(encPath), encPath);
            var (_, jobEncId, _) = TryInspectJob(File.ReadAllText(jobPath));
            return !string.IsNullOrWhiteSpace(encId)
                && !string.IsNullOrWhiteSpace(jobEncId)
                && string.Equals(encId, jobEncId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private List<DiscoveredEncounterItem> DiscoverEncounters(string? currentEncPath)
    {
        var items = new List<DiscoveredEncounterItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var encRoot in RepoRoots("encounters"))
        {
            foreach (var file in EnumerateTimelineJsonFiles(encRoot))
            {
                if (seen.Add(file))
                    items.Add(ReadDiscoveredEncounterItem(file));
            }
        }

        if (!string.IsNullOrWhiteSpace(currentEncPath) && File.Exists(currentEncPath) && seen.Add(currentEncPath))
            items.Add(ReadDiscoveredEncounterItem(currentEncPath));

        items.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    private List<DiscoveredJobItem> DiscoverJobs(string? currentJobPath)
    {
        var items = new List<DiscoveredJobItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var jobsRoot in RepoRoots("jobs"))
        {
            foreach (var file in EnumerateTimelineJsonFiles(jobsRoot))
            {
                if (seen.Add(file))
                    items.Add(ReadDiscoveredJobItem(file));
            }
        }

        if (!string.IsNullOrWhiteSpace(currentJobPath) && File.Exists(currentJobPath) && seen.Add(currentJobPath))
            items.Add(ReadDiscoveredJobItem(currentJobPath));

        items.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    // 时间轴按仓库分目录：根目录与每个仓库子目录（`_baseline`、第三方）都可能是 encounters/jobs 的父目录。
    private IEnumerable<string> RepoRoots(string folderName)
    {
        var direct = Path.Combine(TimelinesDir, folderName);
        if (Directory.Exists(direct))
            yield return direct;

        if (!Directory.Exists(TimelinesDir))
            yield break;

        foreach (var sub in Directory.EnumerateDirectories(TimelinesDir))
        {
            var name = Path.GetFileName(sub);
            if (string.IsNullOrEmpty(name) || name.StartsWith('.'))
                continue;
            var repoFolder = Path.Combine(sub, folderName);
            if (Directory.Exists(repoFolder))
                yield return repoFolder;
        }
    }

    private DiscoveredEncounterItem ReadDiscoveredEncounterItem(string filePath)
    {
        var fi = new FileInfo(filePath);
        var mtime = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0L;
        var len = fi.Exists ? fi.Length : -1L;
        if (_encounterCache.TryGetValue(filePath, out var cached)
            && cached.LastWriteTicksUtc == mtime
            && cached.Length == len)
        {
            return cached.Item;
        }

        string name = Path.GetFileName(filePath);
        uint? territoryId = null;
        string? encounterId = null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                encounterId = idEl.GetString();
            if (root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(titleEl.GetString()))
                name = titleEl.GetString()!;
            else if (!string.IsNullOrWhiteSpace(encounterId))
                name = encounterId!;

            if (root.TryGetProperty("territoryId", out var tidEl) && tidEl.ValueKind == JsonValueKind.Number && tidEl.TryGetUInt32(out var tid))
                territoryId = tid;
        }
        catch
        {
        }

        territoryId ??= TryParseParentTerritoryId(filePath);
        encounterId ??= StripCompoundExtension(filePath, ".encounter");
        var item = new DiscoveredEncounterItem(name, filePath, territoryId, encounterId);
        _encounterCache[filePath] = new CachedFileMeta<DiscoveredEncounterItem>(mtime, len, item);
        return item;
    }

    private DiscoveredJobItem ReadDiscoveredJobItem(string filePath)
    {
        var fi = new FileInfo(filePath);
        var mtime = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0L;
        var len = fi.Exists ? fi.Length : -1L;
        if (_jobCache.TryGetValue(filePath, out var cached)
            && cached.LastWriteTicksUtc == mtime
            && cached.Length == len)
        {
            return cached.Item;
        }

        string name = Path.GetFileName(filePath);
        uint? territoryId = null;
        string? acrId = null;
        string? encounterId = null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = doc.RootElement;
            if (root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String)
                acrId = acrEl.GetString();
            if (root.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String)
                encounterId = encEl.GetString();
            if (root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(titleEl.GetString()))
                name = titleEl.GetString()!;
            else if (acrId is not null && encounterId is not null)
                name = $"{acrId} / {encounterId}";
        }
        catch
        {
        }

        territoryId ??= TryParseAncestorTerritoryId(filePath);
        encounterId ??= StripCompoundExtension(filePath, ".job");
        var item = new DiscoveredJobItem(name, filePath, territoryId, acrId, encounterId);
        _jobCache[filePath] = new CachedFileMeta<DiscoveredJobItem>(mtime, len, item);
        return item;
    }

    private void LoadJobProfiles()
    {
        _jobProfiles.Clear();
        if (string.IsNullOrWhiteSpace(JobProfilesDir) || !Directory.Exists(JobProfilesDir))
            return;

        foreach (var file in Directory.EnumerateFiles(JobProfilesDir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var doc = JobProfileLoader.Load(file);
                var name = Path.GetFileNameWithoutExtension(file);
                _jobProfiles.Add(new DiscoveredJobProfileInfo(
                    name,
                    Path.GetFullPath(file),
                    doc.AcrId,
                    doc.JobName,
                    doc.Role,
                    doc.BurstProfile,
                    doc.MitigationProfile));
            }
            catch
            {
            }
        }
    }

    private void LoadCapabilities()
    {
        _capabilities.Clear();
        var loadedByAcr = new Dictionary<string, AcrCapabilityManifest>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(CapabilitiesDir) && Directory.Exists(CapabilitiesDir))
        {
            foreach (var file in Directory.EnumerateFiles(CapabilitiesDir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var manifest = CapabilitiesCommand.DeserializeManifest(File.ReadAllText(file));
                    loadedByAcr[manifest.AcrId] = manifest;
                }
                catch
                {
                }
            }
        }

        if (loadedByAcr.Count == 0 && !string.IsNullOrWhiteSpace(AcrDir))
        {
            try
            {
                foreach (var pkg in CapabilitiesCommand.ExportFromAcrDirectory(AcrDir))
                    loadedByAcr[pkg.Manifest.AcrId] = pkg.Manifest;
            }
            catch
            {
            }
        }

        _capabilities.AddRange(loadedByAcr.Values.OrderBy(static m => m.AcrId, StringComparer.Ordinal));
    }

    private static IEnumerable<string> EnumerateTimelineJsonFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            var dirName = Path.GetFileName(Path.GetDirectoryName(file) ?? string.Empty);
            if (string.Equals(dirName, "responses", StringComparison.OrdinalIgnoreCase))
                continue;
            if (file.Contains(".bak.", StringComparison.OrdinalIgnoreCase))
                continue;
            yield return Path.GetFullPath(file);
        }
    }

    private static (string? EncounterId, string? EncounterHash) TryInspectEncounter(string json, string origin)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? encId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : StripCompoundExtension(origin, ".encounter");

            string? encHash = null;
            if (root.TryGetProperty("schedule", out var schedEl))
            {
                var schedule = TimelineScheduleReader.Read(schedEl, origin);
                encHash = TimelineScheduleHash.Of(schedule);
            }

            return (encId, encHash);
        }
        catch
        {
            return (null, null);
        }
    }

    private static (string? AcrId, string? EncounterId, List<string> ScriptPaths) TryInspectJob(string json)
    {
        var scripts = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var acrId = root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String
                ? acrEl.GetString()
                : null;
            var encId = root.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String
                ? encEl.GetString()
                : null;

            if (root.TryGetProperty("scripts", out var scriptsEl) && scriptsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in scriptsEl.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } p)
                        scripts.Add(p);
                }
            }

            return (acrId, encId, scripts);
        }
        catch
        {
            return (null, null, scripts);
        }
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

    private static string? ResolveCapabilitiesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            var full = Path.GetFullPath(explicitDir);
            return Directory.Exists(full) ? full : null;
        }

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.CapabilitiesDir) && Directory.Exists(cfg.CapabilitiesDir))
            return Path.GetFullPath(cfg.CapabilitiesDir);

        foreach (var candidate in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "capabilities"),
            Path.Combine(AppContext.BaseDirectory, "..", "capabilities"),
            Path.Combine(Directory.GetCurrentDirectory(), "capabilities"),
        })
        {
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    private static string? ResolveJobProfilesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            var full = Path.GetFullPath(explicitDir);
            return Directory.Exists(full) ? full : null;
        }

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.JobProfilesDir) && Directory.Exists(cfg.JobProfilesDir))
            return Path.GetFullPath(cfg.JobProfilesDir);

        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "job-profiles"),
            Path.Combine(AppContext.BaseDirectory, "..", "job-profiles"),
            Path.Combine(Directory.GetCurrentDirectory(), "job-profiles"),
            Path.Combine(Directory.GetCurrentDirectory(), "acr", "config", "job-profiles"),
        };

        var cursor = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
        {
            candidates.Add(Path.Combine(cursor, "acr", "config", "job-profiles"));
            cursor = Path.GetDirectoryName(cursor);
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    private static uint? TryParseParentTerritoryId(string filePath)
    {
        var dir = Path.GetFileName(Path.GetDirectoryName(filePath) ?? string.Empty);
        return uint.TryParse(dir, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tid) ? tid : null;
    }

    private static uint? TryParseAncestorTerritoryId(string filePath)
    {
        var acrDir = Path.GetDirectoryName(filePath);
        var territoryDir = acrDir is null ? null : Path.GetFileName(Path.GetDirectoryName(acrDir) ?? string.Empty);
        return uint.TryParse(territoryDir, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tid) ? tid : null;
    }

    private static string StripCompoundExtension(string filePath, string suffix)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^suffix.Length];
        return name;
    }

    private readonly record struct CachedFileMeta<T>(long LastWriteTicksUtc, long Length, T Item);
}
