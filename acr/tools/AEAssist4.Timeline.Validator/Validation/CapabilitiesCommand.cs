using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.Jobs;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>导出的 ACR 包元数据与能力清单。</summary>
public sealed record ExportedAcrPackage(
    string FolderName,
    string FolderPath,
    string EntryAssemblyPath,
    RotationIdentity Identity,
    RotationInfo Info,
    JobId PrimaryJob,
    AcrCapabilityManifest Manifest)
{
    /// <summary>编译期时间轴 API 文档模型（含命令参数规格、事实说明与示例）。</summary>
    public AcrTimelineApiDocument? ApiDocument { get; init; }
}

/// <summary>
/// <c>export-capabilities</c> 子命令实现与能力清单解析器：
/// 通过宿主 <see cref="PackageAssemblyLoadContext"/> 加载 ACR 包，查询内置职业表，
/// 调用 <see cref="AcrCapabilityExporter.FromRotation"/> 导出标准化能力清单 JSON。
/// </summary>
public static class CapabilitiesCommand
{
    private static readonly ConcurrentDictionary<string, CachedAcrDirectoryExport> ExportCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>解析 ACR 目录（未显式指定时按默认路径探测 Output/Release/ACR 或 Output/Debug/ACR）。</summary>
    public static string? TryResolveAcrDirectory(string? explicitAcrDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitAcrDir))
        {
            var full = Path.GetFullPath(explicitAcrDir);
            return Directory.Exists(full) ? full : null;
        }

        // 从 bin/x64/<配置> 运行时，优先匹配同配置的构建产物，避免选中残留的单职业副本。
        var workingDirectory = Directory.GetCurrentDirectory();
        var starts = new[] { workingDirectory, AppContext.BaseDirectory };
        foreach (var start in starts)
        {
            var app = new DirectoryInfo(start);
            if (app.Parent?.Parent is not { } bin
                || !bin.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                || !app.Parent.Name.Equals("x64", StringComparison.OrdinalIgnoreCase)
                || !(app.Name.Equals("Debug", StringComparison.OrdinalIgnoreCase)
                    || app.Name.Equals("Release", StringComparison.OrdinalIgnoreCase)))
                continue;
            for (var root = bin.Parent; root is not null; root = root.Parent)
            {
                var output = Path.Combine(root.FullName, "Output", app.Name, "ACR");
                if (Directory.Exists(output) && HasAnyAcrFolder(output))
                    return output;
            }
        }

        var candidates = new List<string>
        {
            Path.Combine(workingDirectory, "ACR"),
            Path.Combine(AppContext.BaseDirectory, "ACR"),
            Path.Combine(AppContext.BaseDirectory, "..", "ACR"),
        };

        foreach (var start in starts)
        {
            var cursor = start;
            for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
            {
                candidates.Add(Path.Combine(cursor, "Output", "Release", "ACR"));
                candidates.Add(Path.Combine(cursor, "Output", "Debug", "ACR"));
                cursor = Path.GetDirectoryName(cursor);
            }
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate) && HasAnyAcrFolder(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>从 ACR 目录加载所有（或指定）ACR 包并导出能力清单。</summary>
    public static IReadOnlyList<ExportedAcrPackage> ExportFromAcrDirectory(
        string acrDir,
        string? acrFilter = null,
        Action<string>? warn = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(acrDir);
        var fullAcrDir = Path.GetFullPath(acrDir);
        if (!Directory.Exists(fullAcrDir))
            throw new DirectoryNotFoundException($"ACR directory not found: {fullAcrDir}");

        var folders = DiscoverAcrFolders(fullAcrDir);
        if (!string.IsNullOrWhiteSpace(acrFilter))
        {
            var exactFolders = folders
                .Where(f => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(f)), acrFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exactFolders.Count > 0)
                return FilterPackages(LoadAllPackagesFromFolders(exactFolders, warn), acrFilter);
        }

        if (warn is null)
        {
            var fingerprint = ComputeAcrDirectoryFingerprint(folders);
            if (ExportCache.TryGetValue(fullAcrDir, out var cached)
                && string.Equals(cached.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                return FilterPackages(cached.Packages, acrFilter);
            }

            var allPackages = LoadAllPackagesFromFolders(folders, warn: null);
            ExportCache[fullAcrDir] = new CachedAcrDirectoryExport(fingerprint, allPackages);
            return FilterPackages(allPackages, acrFilter);
        }

        return FilterPackages(LoadAllPackagesFromFolders(folders, warn), acrFilter);
    }

    private static List<ExportedAcrPackage> LoadAllPackagesFromFolders(List<string> folders, Action<string>? warn)
    {
        var exported = new List<ExportedAcrPackage>();

        foreach (var folder in folders)
        {
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            var entryDll = Path.Combine(folder, folderName + ".dll");
            if (!File.Exists(entryDll))
                continue;

            var sessionKey = PackageSessionKey.Create(folderName);
            var alc = new PackageAssemblyLoadContext(entryDll, sessionKey);
            try
            {
                var asm = alc.LoadFromAssemblyPath(entryDll);
                var pkgAttr = asm.GetCustomAttribute<CombatRoutinePackageAttribute>();
                var contractVersion = pkgAttr?.ContractVersion ?? CombatRoutineContractVersion.Current;
                var packageTypes = asm.GetTypes()
                    .Where(static t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
                    .ToArray();

                foreach (var packageType in packageTypes)
                {
                    var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
                    foreach (var info in package.GetRotations())
                    {
                        var rotation = package.CreateRotation(info.RotationId);
                        var primaryJob = info.SupportedJobs.Count > 0 ? info.SupportedJobs[0] : default;
                        IJobDefinition? jobDefinition = null;
                        foreach (var job in info.SupportedJobs)
                        {
                            jobDefinition = JobCatalog.For(job);
                            if (jobDefinition is not null)
                                break;
                        }

                        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, jobDefinition);
                        var apiDocument = AcrCapabilityExporter.ApiDocumentFromRotation(package.PackageId, info, rotation, jobDefinition, contractVersion);
                        var identity = new RotationIdentity(package.PackageId, info.RotationId);
                        exported.Add(new ExportedAcrPackage(
                            folderName,
                            folder,
                            entryDll,
                            identity,
                            info,
                            primaryJob,
                            manifest)
                        {
                            ApiDocument = apiDocument,
                        });
                    }
                }
            }
            finally
            {
                alc.Unload();
            }
        }

        return exported;
    }

    private static IReadOnlyList<ExportedAcrPackage> FilterPackages(IReadOnlyList<ExportedAcrPackage> packages, string? acrFilter)
    {
        if (string.IsNullOrWhiteSpace(acrFilter))
            return packages;

        return packages
            .Where(p => string.Equals(p.Info.RotationId.Value, acrFilter, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(p.FolderName, acrFilter, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private static string ComputeAcrDirectoryFingerprint(List<string> folders)
    {
        var sb = new StringBuilder();
        foreach (var folder in folders)
        {
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            var entryDll = Path.Combine(folder, folderName + ".dll");
            var fi = new FileInfo(entryDll);
            sb.Append(folderName)
              .Append('|')
              .Append(fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0L)
              .Append('|')
              .Append(fi.Exists ? fi.Length : -1L)
              .Append(';');
        }

        return sb.ToString();
    }

    private sealed record CachedAcrDirectoryExport(string Fingerprint, IReadOnlyList<ExportedAcrPackage> Packages);

    /// <summary>序列化能力清单为 JSON。</summary>
    public static string SerializeManifest(AcrCapabilityManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, JsonOptions);
    }

    /// <summary>从 JSON 反序列化能力清单。</summary>
    public static AcrCapabilityManifest DeserializeManifest(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var manifest = JsonSerializer.Deserialize<AcrCapabilityManifest>(json, JsonOptions)
            ?? throw new FormatException("Invalid capability manifest JSON.");
        if (string.IsNullOrWhiteSpace(manifest.AcrId))
            throw new FormatException("Capability manifest is missing acrId.");
        return manifest;
    }

    /// <summary>按优先级解析指定 <paramref name="acrId"/> 的能力清单。</summary>
    public static AcrCapabilityManifest? ResolveManifestForAcr(
        string acrId,
        string? capabilitiesPath,
        string? acrDir,
        Action<string>? warn = null)
    {
        if (!string.IsNullOrWhiteSpace(capabilitiesPath))
        {
            var resolved = TryLoadFromCapabilitiesPath(capabilitiesPath, acrId);
            if (resolved is not null)
                return resolved;
        }

        var acrResolvedDir = TryResolveAcrDirectory(acrDir);
        if (acrResolvedDir is not null)
        {
            var exported = ExportFromAcrDirectory(acrResolvedDir, acrId, warn);
            if (exported.Count > 0)
                return exported[0].Manifest;
        }

        // 回退检查打包随附的 capabilities/ 目录。
        foreach (var capDir in new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "capabilities"),
            Path.Combine(AppContext.BaseDirectory, "capabilities"),
            Path.Combine(AppContext.BaseDirectory, "..", "capabilities"),
        })
        {
            if (Directory.Exists(capDir))
            {
                var found = TryLoadFromCapabilitiesPath(capDir, acrId);
                if (found is not null)
                    return found;
            }
        }

        return null;
    }

    private static AcrCapabilityManifest? TryLoadFromCapabilitiesPath(string path, string acrId)
    {
        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath))
        {
            var manifest = DeserializeManifest(File.ReadAllText(fullPath));
            return string.Equals(manifest.AcrId, acrId, StringComparison.Ordinal) ? manifest : null;
        }

        if (!Directory.Exists(fullPath))
            return null;

        var directFile = Path.Combine(fullPath, $"acr-capabilities.{acrId}.json");
        if (File.Exists(directFile))
            return DeserializeManifest(File.ReadAllText(directFile));

        foreach (var file in Directory.EnumerateFiles(fullPath, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var manifest = DeserializeManifest(File.ReadAllText(file));
                if (string.Equals(manifest.AcrId, acrId, StringComparison.Ordinal))
                    return manifest;
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                // 跳过非能力清单 JSON 文件。
            }
        }

        return null;
    }

    private static bool HasAnyAcrFolder(string dir)
    {
        var selfName = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
        if (File.Exists(Path.Combine(dir, selfName + ".dll")))
            return true;

        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (File.Exists(Path.Combine(sub, name + ".dll")))
                return true;
        }

        return false;
    }

    private static List<string> DiscoverAcrFolders(string acrDir)
    {
        var result = new List<string>();
        var selfName = Path.GetFileName(Path.TrimEndingDirectorySeparator(acrDir));
        if (File.Exists(Path.Combine(acrDir, selfName + ".dll")))
        {
            result.Add(acrDir);
            return result;
        }

        foreach (var sub in Directory.EnumerateDirectories(acrDir).OrderBy(static d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(sub);
            if (File.Exists(Path.Combine(sub, name + ".dll")))
                result.Add(sub);
        }

        return result;
    }
}
