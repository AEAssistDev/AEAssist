using System.Diagnostics.CodeAnalysis;
using System.Text;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustStudio;

/// <summary>
/// Trust Studio 工作区发现与源码/覆写目录解析器：
/// 自动优先定位 <c>TrustScripts/trust-index.json</c>，缺失时优雅回退至仓库内的 <c>trust-packs/trust-index.json</c>，
/// 并统一解析 <c>Config/Trust/Overrides/&lt;DutyKey&gt;/&lt;FileName&gt;.cs</c> 覆写层与基线源码层。
/// </summary>
[SuppressMessage(
    "AEAssist4",
    "AEAS0011",
    Justification = "Offline local studio workspace caches parsed index and refreshes under lock across local HTTP requests.")]
public sealed class TrustStudioWorkspace
{
    private const string IndexFileName = "trust-index.json";

    private readonly object _indexLock = new();
    private TrustSourceIndex _index = new();

    /// <summary>构造并初始化 Trust Studio 工作区。</summary>
    public TrustStudioWorkspace(TrustStudioOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        RepoRoot = DiscoverRepoRoot();
        ScriptsDirectory = ResolveScriptsDirectory(options.ScriptsDirectory, RepoRoot);
        OverridesDirectory = ResolveOverridesDirectory(options.OverridesDirectory, RepoRoot);
        CacheDirectory = ResolveCacheDirectory(options.CacheDirectory, ScriptsDirectory);
        CombatLogsDirectory = ResolveCombatLogsDirectory(options.CombatLogsDirectory, RepoRoot);
        CoreAssemblyDirectory = string.IsNullOrWhiteSpace(options.CoreAssemblyDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(options.CoreAssemblyDirectory);

        ReloadIndex();
    }

    /// <summary>探测到的仓库根目录（或当前工作目录回退）。</summary>
    public string RepoRoot { get; }

    /// <summary>生效的源码索引根目录（含 <c>trust-index.json</c>）。</summary>
    public string ScriptsDirectory { get; }

    /// <summary>生效的用户覆写根目录（默认 <c>Config/Trust/Overrides</c>）。</summary>
    public string OverridesDirectory { get; }

    /// <summary>单副本按需 Roslyn 磁盘缓存目录。</summary>
    public string CacheDirectory { get; }

    /// <summary>本地战斗日志默认可读目录。</summary>
    public string CombatLogsDirectory { get; }

    /// <summary>宿主 Core 程序集所在目录。</summary>
    public string CoreAssemblyDirectory { get; }

    /// <summary>当前已加载的 Trust v4 源码索引快照。</summary>
    public TrustSourceIndex Index
    {
        get
        {
            lock (_indexLock)
                return _index;
        }
    }

    /// <summary>重新从磁盘读取 <c>trust-index.json</c>。</summary>
    public TrustSourceIndex ReloadIndex()
    {
        var indexPath = Path.Combine(ScriptsDirectory, IndexFileName);
        TrustSourceIndex parsed;
        if (File.Exists(indexPath))
        {
            var json = File.ReadAllText(indexPath, Encoding.UTF8);
            parsed = TrustSourceIndex.FromJson(json) ?? new TrustSourceIndex();
        }
        else
        {
            parsed = new TrustSourceIndex();
        }

        lock (_indexLock)
        {
            _index = parsed;
            return _index;
        }
    }

    /// <summary>按 <paramref name="dutyKey"/> 或 <paramref name="territoryId"/> 查找副本条目。</summary>
    public bool TryFindDuty(string? dutyKey, uint territoryId, out TrustSourceDutyEntry duty)
    {
        var duties = Index.Duties;
        if (!string.IsNullOrWhiteSpace(dutyKey))
        {
            var target = dutyKey.Trim();
            for (var i = 0; i < duties.Length; i++)
            {
                if (string.Equals(duties[i].DutyKey, target, StringComparison.OrdinalIgnoreCase))
                {
                    duty = duties[i];
                    return true;
                }
            }
        }

        if (territoryId != 0u)
        {
            TrustSourceDutyEntry? fallback = null;
            for (var i = 0; i < duties.Length; i++)
            {
                if (duties[i].TerritoryId != territoryId)
                    continue;
                if (!string.IsNullOrEmpty(duties[i].FlowTypeName))
                {
                    duty = duties[i];
                    return true;
                }
                fallback ??= duties[i];
            }

            if (fallback is not null)
            {
                duty = fallback;
                return true;
            }
        }

        duty = null!;
        return false;
    }

    /// <summary>按 <paramref name="moduleKey"/> 或 <paramref name="territoryId"/> 查找 Boss 机制条目及其所属副本。</summary>
    public bool TryFindEncounter(
        string? moduleKey,
        uint territoryId,
        out TrustSourceDutyEntry duty,
        out TrustSourceEncounterEntry encounter)
    {
        var duties = Index.Duties;
        if (!string.IsNullOrWhiteSpace(moduleKey))
        {
            var target = moduleKey.Trim();
            for (var i = 0; i < duties.Length; i++)
            {
                var d = duties[i];
                for (var j = 0; j < d.EncounterEntries.Length; j++)
                {
                    if (string.Equals(d.EncounterEntries[j].ModuleKey, target, StringComparison.OrdinalIgnoreCase))
                    {
                        duty = d;
                        encounter = d.EncounterEntries[j];
                        return true;
                    }
                }
            }
        }

        if (territoryId != 0u)
        {
            for (var i = 0; i < duties.Length; i++)
            {
                var d = duties[i];
                if (d.TerritoryId == territoryId && d.EncounterEntries.Length > 0)
                {
                    duty = d;
                    encounter = d.EncounterEntries[0];
                    return true;
                }
            }
        }

        duty = null!;
        encounter = null!;
        return false;
    }

    /// <summary>检查指定副本的某个源文件当前是否存在用户覆写。</summary>
    public bool HasOverride(string dutyKey, string fileName, out string overridePath)
    {
        overridePath = Path.Combine(OverridesDirectory, dutyKey, fileName);
        return !string.IsNullOrWhiteSpace(dutyKey)
            && !string.IsNullOrWhiteSpace(fileName)
            && File.Exists(overridePath);
    }

    /// <summary>检查指定副本目录下是否存在任意用户覆写 <c>.cs</c> 文件。</summary>
    public bool HasAnyOverrideForDuty(string dutyKey)
    {
        if (string.IsNullOrWhiteSpace(dutyKey))
            return false;

        var dir = Path.Combine(OverridesDirectory, dutyKey);
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly).Any();
    }

    /// <summary>读取某个基线相对路径对应的源码文本。</summary>
    public string ReadBaselineSource(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return string.Empty;

        var full = Path.Combine(ScriptsDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? File.ReadAllText(full, Encoding.UTF8) : string.Empty;
    }

    /// <summary>
    /// 收集编译指定副本所需的全部 <see cref="TrustScriptSource"/>（自动叠加 <c>Overrides/&lt;DutyKey&gt;/*.cs</c>），
    /// 并允许传入内存中的草稿覆写映射（按文件名覆盖）以支持实时 <c>compile-check</c>。
    /// </summary>
    public List<ResolvedSourceItem> CollectDutySources(
        TrustSourceDutyEntry duty,
        IReadOnlyDictionary<string, string>? inMemoryOverridesByFileName = null)
    {
        ArgumentNullException.ThrowIfNull(duty);

        var relPaths = new List<string>(duty.EncounterEntries.Length + 2);
        var seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(duty.FlowSourcePath))
        {
            var normFlow = duty.FlowSourcePath.Replace('\\', '/');
            if (seenRel.Add(normFlow))
                relPaths.Add(normFlow);
        }

        for (var i = 0; i < duty.EncounterEntries.Length; i++)
        {
            var paths = duty.EncounterEntries[i].SourcePaths;
            for (var j = 0; j < paths.Length; j++)
            {
                if (string.IsNullOrWhiteSpace(paths[j]))
                    continue;
                var norm = paths[j].Replace('\\', '/');
                if (seenRel.Add(norm))
                    relPaths.Add(norm);
            }
        }

        var diskOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dutyOverrideDir = Path.Combine(OverridesDirectory, duty.DutyKey);
        if (Directory.Exists(dutyOverrideDir))
        {
            var files = Directory.GetFiles(dutyOverrideDir, "*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Length; i++)
                diskOverrides[Path.GetFileName(files[i])] = files[i];
        }

        var result = new List<ResolvedSourceItem>(relPaths.Count + diskOverrides.Count + (inMemoryOverridesByFileName?.Count ?? 0));
        var consumedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < relPaths.Count; i++)
        {
            var rel = relPaths[i];
            var fileName = Path.GetFileName(rel);
            consumedNames.Add(fileName);

            var baselineFull = Path.Combine(ScriptsDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            var hasDiskOverride = diskOverrides.TryGetValue(fileName, out var diskOverridePath);

            if (inMemoryOverridesByFileName is not null && inMemoryOverridesByFileName.TryGetValue(fileName, out var draftText))
            {
                var virtualPath = hasDiskOverride ? diskOverridePath! : baselineFull;
                result.Add(new ResolvedSourceItem(
                    fileName,
                    rel,
                    virtualPath,
                    draftText,
                    hasDiskOverride,
                    hasDiskOverride ? diskOverridePath : null,
                    baselineFull));
                continue;
            }

            if (hasDiskOverride && File.Exists(diskOverridePath))
            {
                result.Add(new ResolvedSourceItem(
                    fileName,
                    $"overrides/{duty.DutyKey}/{fileName}",
                    diskOverridePath!,
                    File.ReadAllText(diskOverridePath!, Encoding.UTF8),
                    true,
                    diskOverridePath,
                    baselineFull));
                continue;
            }

            if (File.Exists(baselineFull))
            {
                result.Add(new ResolvedSourceItem(
                    fileName,
                    rel,
                    baselineFull,
                    File.ReadAllText(baselineFull, Encoding.UTF8),
                    false,
                    null,
                    baselineFull));
            }
        }

        foreach (var kv in diskOverrides)
        {
            if (consumedNames.Contains(kv.Key))
                continue;

            consumedNames.Add(kv.Key);
            var text = inMemoryOverridesByFileName is not null && inMemoryOverridesByFileName.TryGetValue(kv.Key, out var draft)
                ? draft
                : File.ReadAllText(kv.Value, Encoding.UTF8);

            result.Add(new ResolvedSourceItem(
                kv.Key,
                $"overrides/{duty.DutyKey}/{kv.Key}",
                kv.Value,
                text,
                true,
                kv.Value,
                null));
        }

        if (inMemoryOverridesByFileName is not null)
        {
            foreach (var kv in inMemoryOverridesByFileName)
            {
                if (consumedNames.Contains(kv.Key))
                    continue;

                var virtualFull = Path.Combine(dutyOverrideDir, kv.Key);
                result.Add(new ResolvedSourceItem(
                    kv.Key,
                    $"overrides/{duty.DutyKey}/{kv.Key}",
                    virtualFull,
                    kv.Value,
                    false,
                    null,
                    null));
            }
        }

        return result;
    }

    private static string DiscoverRepoRoot()
    {
        var probes = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        for (var p = 0; p < probes.Length; p++)
        {
            var dir = new DirectoryInfo(probes[p]);
            for (var depth = 0; depth < 10 && dir is not null; depth++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln"))
                    || File.Exists(Path.Combine(dir.FullName, "trust-packs", IndexFileName))
                    || File.Exists(Path.Combine(dir.FullName, "TrustScripts", IndexFileName)))
                {
                    return dir.FullName;
                }
            }
        }

        return Directory.GetCurrentDirectory();
    }

    private static string ResolveScriptsDirectory(string? explicitDir, string repoRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "TrustScripts"),
            Path.Combine(AppContext.BaseDirectory, "TrustScripts"),
            Path.Combine(repoRoot, "TrustScripts"),
            Path.Combine(repoRoot, "Output", "Release", "AEAssist4", "Core", "TrustScripts"),
            Path.Combine(repoRoot, "Output", "Debug", "AEAssist4", "Core", "TrustScripts"),
            Path.Combine(repoRoot, "trust-packs"),
            Path.Combine(Directory.GetCurrentDirectory(), "trust-packs"),
        };

        for (var i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(Path.Combine(candidates[i], IndexFileName)))
                return Path.GetFullPath(candidates[i]);
        }

        return Path.GetFullPath(Path.Combine(repoRoot, "trust-packs"));
    }

    private static string ResolveOverridesDirectory(string? explicitDir, string repoRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        return Path.GetFullPath(Path.Combine(repoRoot, "Config", "Trust", "Overrides"));
    }

    private static string ResolveCacheDirectory(string? explicitDir, string scriptsDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        return Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ae4-trust-studio-cache"));
    }

    private static string ResolveCombatLogsDirectory(string? explicitDir, string repoRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        var candidates = new[]
        {
            Path.Combine(repoRoot, "Output", "Debug", "Log", "combats"),
            Path.Combine(repoRoot, "Output", "Release", "Log", "combats"),
            Path.Combine(repoRoot, "Log", "combats"),
            Path.Combine(repoRoot, "Log"),
        };

        for (var i = 0; i < candidates.Length; i++)
        {
            if (Directory.Exists(candidates[i]))
                return Path.GetFullPath(candidates[i]);
        }

        return Path.GetFullPath(Path.Combine(repoRoot, "Log"));
    }

    /// <summary>单个已解析的副本源码条目（合并基线与用户覆写信息）。</summary>
    public sealed record ResolvedSourceItem(
        string FileName,
        string RelativePath,
        string FullPath,
        string SourceText,
        bool HasOverride,
        string? OverridePath,
        string? BaselinePath)
    {
        /// <summary>转换为供 <see cref="TrustScriptCompiler"/> 编译的源码载荷。</summary>
        public TrustScriptSource ToCompilerSource() => new(RelativePath, FullPath, SourceText);
    }
}
