using System;
using System.Collections.Generic;
using System.IO;

namespace AEAssist4.Loader.Updater;

// 清单路径安全规则：只接受发布包根相对、ASCII、无穿越的路径；
// 落盘前还要再对照 module 前缀，避免清单把文件写到运行时根之外。
internal static class UpdatePathRules
{
    public const int MaxPathLength = 512;

    public const int MaxAcrPackageNameLength = 64;

    private static readonly string[] ManagedRoots = ["Core", "Resources", "TimelineSkills", "ACR", "Timelines", "Duties"];

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Loader 自身永不作为内容更新，任何模块下都拒绝。
    private static readonly string[] ForbiddenLoaderPrefixes = ["AEAssist4.Loader"];

    // 只有 ACR 包不得携带宿主契约/核心程序集；Core/Resources/TimelineSkills 里的宿主程序集
    // 本身就是更新内容（Core/AEAssist4.dll 是入口），不能一并拒绝。
    private static readonly HashSet<string> ForbiddenAcrFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "AEAssist4.dll",
        "AEAssist4.CombatRoutine.Contracts.dll",
        "AEAssist4.Jobs.dll",
        "AEAssist4.ImGuiEx.dll",
    };

    private static readonly string[] ForbiddenFilePrefixes =
    [
        "Dalamud",
        "Lumina",
        "FFXIVClientStructs",
        "InteropGenerator",
        "Serilog",
        "TerraFX",
    ];

    // Duties/ 数据包只允许纯 JSON 与非编译 .cs 脚本，拒绝二进制/可执行文件。
    private static readonly HashSet<string> AllowedDutiesExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json",
        ".cs",
    };

    private static readonly HashSet<string> AllowedLoaderImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".ico",
    };

    public static bool TryNormalize(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "path is empty";
            return false;
        }

        if (raw.Length > MaxPathLength)
        {
            error = $"path is longer than {MaxPathLength} characters";
            return false;
        }

        if (raw.Contains('\\', StringComparison.Ordinal))
        {
            error = "path must use '/' separators";
            return false;
        }

        if (raw[0] == '/')
        {
            error = "path must be relative";
            return false;
        }

        var segments = raw.Split('/');
        foreach (var segment in segments)
        {
            if (!TryValidateSegment(segment, out var segmentError))
            {
                error = segmentError;
                return false;
            }
        }

        var root = segments[0];
        if (Array.IndexOf(ManagedRoots, root) < 0)
        {
            error = $"path must start with one of: {string.Join(", ", ManagedRoots)}";
            return false;
        }

        normalized = raw;
        return true;
    }

    // 校验 Loader 自举更新包路径：只接受 `Loader/` 下的白名单根目录文件与单层 `Loader/images/<file>`。
    public static bool TryNormalizeLoaderPath(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "loader path is empty";
            return false;
        }

        if (raw.Length > MaxPathLength)
        {
            error = $"loader path is longer than {MaxPathLength} characters";
            return false;
        }

        if (raw.Contains('\\', StringComparison.Ordinal))
        {
            error = "loader path must use '/' separators";
            return false;
        }

        if (raw[0] == '/')
        {
            error = "loader path must be relative";
            return false;
        }

        var segments = raw.Split('/');
        foreach (var segment in segments)
        {
            if (!TryValidateSegment(segment, out var segmentError))
            {
                error = segmentError;
                return false;
            }
        }

        if (!string.Equals(segments[0], "Loader", StringComparison.Ordinal))
        {
            error = "loader path must start with 'Loader/'";
            return false;
        }

        var allowed = segments.Length == 2
            && segments[1] is "AEAssist4.Loader.dll" or "AEAssist4.Loader.json" or "AEAssist4.Loader.deps.json" or "AEAssist4.Loader.pdb";
        var allowedImage = segments.Length == 3
            && string.Equals(segments[1], "images", StringComparison.Ordinal)
            && IsAllowedLoaderImageFileName(segments[2]);

        if (!allowed && !allowedImage)
        {
            error = $"loader path '{raw}' is not an allowed Loader runtime file";
            return false;
        }

        normalized = raw;
        return true;
    }

    public static string? GetModuleForPath(string normalizedPath)
    {
        if (normalizedPath.StartsWith("Core/", StringComparison.Ordinal))
            return "core";

        if (normalizedPath.StartsWith("Resources/", StringComparison.Ordinal))
            return "resources";

        if (normalizedPath.StartsWith("TimelineSkills/", StringComparison.Ordinal))
            return "timeline-skills";

        if (normalizedPath.StartsWith("ACR/", StringComparison.Ordinal))
            return "acr";

        if (normalizedPath.StartsWith("Timelines/", StringComparison.Ordinal))
            return "timelines";

        if (normalizedPath.StartsWith("Duties/", StringComparison.Ordinal))
            return "duties";

        return null;
    }

    // 统一汇总当前已知的可选内容包 ID（合并目标清单声明、独立模块频道、本地已记录包版本及已启用列表，排除核心作用域）。
    public static HashSet<string> CollectOptionalModuleIds(
        UpdateManifest? manifest,
        UpdateState? state,
        IEnumerable<string>? extraOptionalModuleIds = null)
    {
        var optionalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void TryAdd(HashSet<string> set, string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return;

            if (string.Equals(id, "core", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "resources", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "acr", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "loader", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            set.Add(id);
        }

        if (manifest?.OptionalModules is { Count: > 0 } manifestModules)
        {
            foreach (var entry in manifestModules)
                TryAdd(optionalIds, entry?.Id);
        }

        if (extraOptionalModuleIds is not null)
        {
            foreach (var id in extraOptionalModuleIds)
                TryAdd(optionalIds, id);
        }

        if (state?.ModuleVersions is { Count: > 0 } moduleVersions)
        {
            foreach (var key in moduleVersions.Keys)
                TryAdd(optionalIds, key);
        }

        if (state?.EnabledOptionalModules is { Count: > 0 } enabledModules)
        {
            foreach (var id in enabledModules)
                TryAdd(optionalIds, id);
        }

        return optionalIds;
    }

    private static bool IsAllowedLoaderImageFileName(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return ext.Length > 0
            && fileName.Length > ext.Length
            && AllowedLoaderImageExtensions.Contains(ext);
    }

    // 官方发布包只允许写 `Timelines/_baseline/`（第三方仓库目录不归 Loader 管理）。
    public static bool TryValidateTimelinesPath(string normalizedPath, out string? error)
    {
        error = null;

        if (!normalizedPath.StartsWith("Timelines/", StringComparison.Ordinal))
            return true;

        const string baselinePrefix = "Timelines/_baseline/";
        if (!normalizedPath.StartsWith(baselinePrefix, StringComparison.Ordinal))
        {
            error = $"Timelines path '{normalizedPath}' must be under '{baselinePrefix.TrimEnd('/')}/'.";
            return false;
        }

        var remainder = normalizedPath[baselinePrefix.Length..];
        if (remainder.Length == 0 || remainder.EndsWith('/'))
        {
            error = $"Timelines path '{normalizedPath}' must name a file under Timelines/_baseline/.";
            return false;
        }

        return true;
    }

    public static bool TryValidateAcrPath(string normalizedPath, out string? error)
    {
        error = null;

        if (!normalizedPath.StartsWith("ACR/", StringComparison.Ordinal))
            return true;

        var remainder = normalizedPath["ACR/".Length..];
        var slash = remainder.IndexOf('/');
        if (slash <= 0 || slash == remainder.Length - 1)
        {
            error = $"ACR path '{normalizedPath}' must be ACR/<package>/<file>.";
            return false;
        }

        var package = remainder[..slash];
        if (!IsValidAcrPackageName(package))
        {
            error = $"ACR package folder '{package}' is not a valid folder name.";
            return false;
        }

        return true;
    }

    public static bool IsValidAcrPackageName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxAcrPackageNameLength)
            return false;

        if (value is "." or "..")
            return false;

        foreach (var c in value)
        {
            var allowed = c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-';
            if (!allowed)
                return false;
        }

        return true;
    }

    // Duties 数据包只允许写 `Duties/<file>`，且限定纯 JSON 与非编译 .cs 脚本（禁止二进制/可执行载荷）。
    public static bool TryValidateDutiesPath(string normalizedPath, out string? error)
    {
        error = null;

        if (!normalizedPath.StartsWith("Duties/", StringComparison.Ordinal))
            return true;

        var remainder = normalizedPath["Duties/".Length..];
        if (remainder.Length == 0 || remainder.EndsWith('/'))
        {
            error = $"Duties path '{normalizedPath}' must name a file under Duties/.";
            return false;
        }

        var ext = Path.GetExtension(remainder);
        if (!AllowedDutiesExtensions.Contains(ext))
        {
            error = $"Duties path '{normalizedPath}' must be a .json or .cs file.";
            return false;
        }

        return true;
    }

    public static bool IsForbiddenFile(string normalizedPath)
    {
        var fileName = normalizedPath[(normalizedPath.LastIndexOf('/') + 1)..];

        foreach (var prefix in ForbiddenLoaderPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (normalizedPath.StartsWith("Duties/", StringComparison.Ordinal))
            return !TryValidateDutiesPath(normalizedPath, out _);

        if (!normalizedPath.StartsWith("ACR/", StringComparison.Ordinal))
            return false;

        if (ForbiddenAcrFileNames.Contains(fileName))
            return true;

        foreach (var prefix in ForbiddenFilePrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsAscii(string value)
    {
        foreach (var c in value)
        {
            if (c > 0x7F)
                return false;
        }

        return true;
    }

    public static bool IsReservedDeviceName(string segment)
    {
        var dot = segment.IndexOf('.');
        var deviceName = dot >= 0 ? segment[..dot] : segment;
        return ReservedDeviceNames.Contains(deviceName);
    }

    private static bool TryValidateSegment(string segment, out string? error)
    {
        error = null;

        if (segment.Length == 0)
        {
            error = "path contains an empty segment";
            return false;
        }

        if (segment is "." or "..")
        {
            error = "path contains a relative segment";
            return false;
        }

        if (segment[^1] is '.' or ' ')
        {
            error = $"segment '{segment}' must not end with a dot or space";
            return false;
        }

        foreach (var c in segment)
        {
            if (c < 0x20 || c > 0x7E)
            {
                error = "path must contain printable ASCII only";
                return false;
            }

            if (c is '<' or '>' or ':' or '"' or '|' or '?' or '*')
            {
                error = $"segment '{segment}' contains a reserved character '{c}'";
                return false;
            }
        }

        if (IsReservedDeviceName(segment))
        {
            error = $"segment '{segment}' is a reserved Windows device name";
            return false;
        }

        return true;
    }
}
