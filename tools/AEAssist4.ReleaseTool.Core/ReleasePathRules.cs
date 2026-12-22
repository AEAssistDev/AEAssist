namespace AEAssist4.ReleaseTool.Core;

// 发布包路径规则：与 Loader 的清单校验保持一致（ASCII、相对、无穿越），并额外约束 ACR 包内禁用程序集。
public static class ReleasePathRules
{
    public const int MaxPathLength = 512;

    public const int MaxAcrPackageNameLength = 64;

    private static readonly string[] ForbiddenLoaderPrefixes = ["AEAssist4.Loader"];

    private static readonly string[] ForbiddenAcrAssemblies =
    [
        "AEAssist4.CombatRoutine.Contracts.dll",
        "AEAssist4.Jobs.dll",
        "AEAssist4.dll",
        "AEAssist4.ImGuiEx.dll",
    ];

    private static readonly string[] ForbiddenAcrPrefixes =
    [
        "Dalamud",
        "Lumina",
        "FFXIVClientStructs",
        "InteropGenerator",
        "Serilog",
        "TerraFX",
    ];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly HashSet<string> AllowedLoaderImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".ico",
    };

    // 校验发布包相对路径；module 非空时同时校验前缀一致。返回 null 表示通过。
    public static string? ValidateBundlePath(string path, string? module = null)
    {
        var error = ValidateSegments(path);
        if (error is not null)
            return error;

        var expected = ExpectedPrefix(module);
        if (expected is not null && !path.StartsWith(expected, StringComparison.Ordinal))
            return $"path '{path}' must start with '{expected}' for module '{module}'";

        if (module is null)
        {
            var inferred = InferModule(path);
            if (inferred is null)
                return $"path '{path}' has no supported top-level module";
        }

        if (path.StartsWith("Loader/", StringComparison.Ordinal))
            return ValidateLoaderPath(path);

        if (path.StartsWith("Timelines/", StringComparison.Ordinal))
        {
            const string baselinePrefix = "Timelines/_baseline/";
            if (!path.StartsWith(baselinePrefix, StringComparison.Ordinal)
                || path.Length <= baselinePrefix.Length
                || path.EndsWith('/'))
            {
                return $"Timelines path '{path}' must name a file under Timelines/_baseline/.";
            }
        }

        if (path.StartsWith("Duties/", StringComparison.Ordinal))
        {
            const string dutiesPrefix = "Duties/";
            if (path.Length <= dutiesPrefix.Length || path.EndsWith('/'))
                return $"Duties path '{path}' must name a file under Duties/.";

            var dutiesExt = Path.GetExtension(path);
            if (!string.Equals(dutiesExt, ".json", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(dutiesExt, ".cs", StringComparison.OrdinalIgnoreCase))
            {
                return $"Duties path '{path}' must be a .json or .cs file.";
            }
        }

        var fileName = path[(path.LastIndexOf('/') + 1)..];
        if (IsForbiddenLoaderFile(fileName))
            return $"bundle must not contain loader assembly '{fileName}'";

        if (path.StartsWith("ACR/", StringComparison.Ordinal))
        {
            var remainder = path["ACR/".Length..];
            var slash = remainder.IndexOf('/');
            if (slash <= 0 || slash == remainder.Length - 1)
                return $"ACR path '{path}' must be ACR/<package>/<file>.";

            var package = remainder[..slash];
            if (!IsValidAcrPackageName(package))
                return $"ACR package folder '{package}' is not a valid folder name.";

            var acrFileError = ValidateAcrFileName(fileName);
            if (acrFileError is not null)
                return acrFileError;
        }

        return null;
    }

    // 校验 ACR 包内相对路径（不含 `ACR/<包名>/` 前缀），并拒绝宿主程序集。
    public static string? ValidateAcrFile(string relativePath)
    {
        var error = ValidateSegments(relativePath);
        if (error is not null)
            return error;

        var fileName = relativePath.Split('/')[^1];
        return ValidateAcrFileName(fileName);
    }

    private static string? ValidateAcrFileName(string fileName)
    {
        if (IsForbiddenLoaderFile(fileName)
            || ForbiddenAcrAssemblies.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            return $"ACR package must not contain host assembly '{fileName}'";
        }

        foreach (var prefix in ForbiddenAcrPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return $"ACR package must not contain host assembly '{fileName}'";
        }

        return null;
    }

    private static bool IsForbiddenLoaderFile(string fileName)
    {
        foreach (var prefix in ForbiddenLoaderPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsValidAcrPackageName(string value)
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

    // 校验 Loader 自举更新包相对路径（仅允许白名单根目录文件与单层 images/<file>）。
    public static string? ValidateLoaderPath(string path)
    {
        var error = ValidateSegments(path);
        if (error is not null)
            return error;

        if (!path.StartsWith("Loader/", StringComparison.Ordinal))
            return $"loader path '{path}' must start with 'Loader/'";

        var relative = path["Loader/".Length..];
        if (relative is "AEAssist4.Loader.dll" or "AEAssist4.Loader.json" or "AEAssist4.Loader.deps.json" or "AEAssist4.Loader.pdb")
            return null;

        if (relative.StartsWith("images/", StringComparison.Ordinal))
        {
            var fileName = relative["images/".Length..];
            var ext = Path.GetExtension(fileName);
            if (fileName.Length > 0
                && !fileName.Contains('/')
                && ext.Length > 0
                && fileName.Length > ext.Length
                && AllowedLoaderImageExtensions.Contains(ext))
            {
                return null;
            }
        }

        return $"loader path '{path}' is not an allowed Loader runtime file";
    }

    // 按顶层目录推断 module；未知前缀返回 null。
    public static string? InferModule(string path)
    {
        if (path.StartsWith("Core/", StringComparison.Ordinal))
            return "core";
        if (path.StartsWith("Resources/", StringComparison.Ordinal))
            return "resources";
        if (path.StartsWith("TimelineSkills/", StringComparison.Ordinal))
            return "timeline-skills";
        if (path.StartsWith("ACR/", StringComparison.Ordinal))
            return "acr";
        // 只有官方 _baseline 仓库随发布包分发；第三方仓库目录各自管理，不进清单。
        if (path.StartsWith("Timelines/_baseline/", StringComparison.Ordinal))
            return "timelines";
        if (path.StartsWith("Duties/", StringComparison.Ordinal))
            return "duties";
        if (path.StartsWith("Loader/", StringComparison.Ordinal))
            return "loader";
        return null;
    }

    public static string? ExpectedPrefix(string? module) => module switch
    {
        "core" => "Core/",
        "resources" => "Resources/",
        "timeline-skills" => "TimelineSkills/",
        "acr" => "ACR/",
        "timelines" => "Timelines/",
        "duties" => "Duties/",
        "loader" => "Loader/",
        _ => null,
    };

    private static string? ValidateSegments(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "path is empty";
        if (path.Length > MaxPathLength)
            return $"path is longer than {MaxPathLength} characters: '{path}'";
        if (path.Contains('\\'))
            return $"path must use '/' separators: '{path}'";
        if (path.StartsWith('/'))
            return $"path must be relative: '{path}'";

        foreach (var ch in path)
        {
            if (ch is < ' ' or > '~')
                return $"path must be printable ASCII: '{path}'";
        }

        if (path.Contains(':'))
            return $"path must not contain a drive or alternate stream: '{path}'";

        var segments = path.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
                return $"path must not contain empty segments: '{path}'";
            if (segment is "." or "..")
                return $"path must not contain traversal segments: '{path}'";
            if (segment.EndsWith('.'))
                return $"path segments must not end with '.': '{path}'";
            if (segment.Any(char.IsWhiteSpace))
                return $"path segments must not contain whitespace: '{path}'";
            var dot = segment.IndexOf('.');
            var deviceName = dot >= 0 ? segment[..dot] : segment;
            if (ReservedNames.Contains(deviceName))
                return $"path uses a reserved Windows name: '{path}'";
            if (segment.IndexOfAny(['"', '<', '>', '|', '?', '*']) >= 0)
                return $"path contains an invalid character: '{path}'";
        }

        return null;
    }
}
