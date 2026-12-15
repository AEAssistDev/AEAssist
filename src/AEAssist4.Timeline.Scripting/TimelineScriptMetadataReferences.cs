using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using Microsoft.CodeAnalysis;

namespace AEAssist4.Timeline.Scripting;

/// <summary>
/// 受控时间轴 C# 脚本的元数据引用解析器：
/// 1. 仅放行显式白名单内的 BCL 程序集（从 <c>TRUSTED_PLATFORM_ASSEMBLIES</c> 按精确文件名解析）；
/// 2. 仅放行 <c>AEAssist4.CombatRoutine.Contracts</c> 与 <c>AEAssist4.Jobs</c>；
/// 3. 兼容 Loader <c>LoadFromStream</c> 导致 <see cref="Assembly.Location"/> 为空字符串的场景，回退从核心目录读取字节流构建内存引用；
/// 4. 严禁暴露宿主 Core、Dalamud、Lumina、FFXIVClientStructs、IO、网络、线程与进程程序集。
/// </summary>
public static class TimelineScriptMetadataReferences
{
    private static readonly HashSet<string> BclWhitelistFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Private.CoreLib.dll",
        "System.Runtime.dll",
        "System.Collections.dll",
        "System.Linq.dll",
        "System.Numerics.dll",
        "System.Numerics.Vectors.dll",
        "System.Memory.dll",
        "netstandard.dll",
    };

    /// <summary>解析脚本编译允许的最小元数据引用集合。</summary>
    public static IReadOnlyList<MetadataReference> Resolve(
        string? coreAssemblyDirectory = null,
        Func<Assembly, string>? assemblyLocationSelector = null)
    {
        var references = new List<MetadataReference>(10);
        ResolveTrustedPlatformWhitelist(references);

        references.Add(ResolveContractAssembly(
            typeof(ITimelineJobScript).Assembly,
            "AEAssist4.CombatRoutine.Contracts",
            coreAssemblyDirectory,
            assemblyLocationSelector));

        references.Add(ResolveContractAssembly(
            typeof(IJobDefinition).Assembly,
            "AEAssist4.Jobs",
            coreAssemblyDirectory,
            assemblyLocationSelector));

        return references;
    }

    private static void ResolveTrustedPlatformWhitelist(List<MetadataReference> references)
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(tpa))
            throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is unavailable in current AppContext.");

        var resolvedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var fileName = Path.GetFileName(path);
            if (!BclWhitelistFileNames.Contains(fileName) || resolvedNames.Contains(fileName) || !File.Exists(path))
                continue;

            references.Add(MetadataReference.CreateFromFile(path));
            resolvedNames.Add(fileName);
        }

        if (!resolvedNames.Contains("System.Private.CoreLib.dll") || !resolvedNames.Contains("System.Runtime.dll"))
            throw new InvalidOperationException("Failed to resolve required BCL whitelist metadata references from TRUSTED_PLATFORM_ASSEMBLIES.");
    }

    private static PortableExecutableReference ResolveContractAssembly(
        Assembly assembly,
        string simpleName,
        string? coreAssemblyDirectory,
        Func<Assembly, string>? assemblyLocationSelector)
    {
        var location = assemblyLocationSelector is not null
            ? assemblyLocationSelector(assembly)
            : assembly.Location;

        if (!string.IsNullOrEmpty(location) && File.Exists(location))
            return MetadataReference.CreateFromFile(location);

        // Loader 通过 LoadFromStream 加载 Core/Contracts 时 Assembly.Location 为空：从核心目录或基目录读取字节镜像。
        var fileName = simpleName + ".dll";
        if (TryFindAssemblyFile(fileName, coreAssemblyDirectory) is { } resolvedPath)
        {
            var bytes = File.ReadAllBytes(resolvedPath);
            return MetadataReference.CreateFromImage(bytes);
        }

        throw new FileNotFoundException(
            $"Unable to resolve contract assembly '{fileName}' for timeline script compilation (Assembly.Location was empty and fallback directories had no match).",
            fileName);
    }

    private static string? TryFindAssemblyFile(string fileName, string? coreAssemblyDirectory)
    {
        if (!string.IsNullOrWhiteSpace(coreAssemblyDirectory))
        {
            var direct = Path.Combine(coreAssemblyDirectory, fileName);
            if (File.Exists(direct))
                return direct;

            var inCore = Path.Combine(coreAssemblyDirectory, "Core", fileName);
            if (File.Exists(inCore))
                return inCore;

            var nested = Path.Combine(coreAssemblyDirectory, "AEAssist4", fileName);
            if (File.Exists(nested))
                return nested;
        }

        var baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            var inBase = Path.Combine(baseDir, fileName);
            if (File.Exists(inBase))
                return inBase;

            var inCoreBase = Path.Combine(baseDir, "Core", fileName);
            if (File.Exists(inCoreBase))
                return inCoreBase;

            var inNestedBase = Path.Combine(baseDir, "AEAssist4", fileName);
            if (File.Exists(inNestedBase))
                return inNestedBase;
        }

        return null;
    }
}
