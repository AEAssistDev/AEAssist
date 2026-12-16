using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace AEAssist4.Loader.Updater;

// 自动更新清单（`manifest.json`）：发布工具生成，Loader 只读。
// 保持 schemaVersion 1 并做加法扩展（module / releaseVersion），未知字段忽略。
internal sealed class UpdateManifest
{
    public int SchemaVersion { get; init; }

    public int? ContractVersion { get; init; }

    public string? MinLoaderVersion { get; init; }

    public string? ReleaseVersion { get; init; }

    public string? ReleaseId { get; init; }

    public List<UpdateFileEntry> Files { get; init; } = [];

    public List<string> RuntimeIgnoredPaths { get; init; } = [];

    // 可选的按需内容包（官方时间轴数据、时间轴创作 CLI 等）：Loader 只安装用户勾选的包。
    // 旧清单没有该字段时视为全部必需，保持加法兼容。
    public List<UpdateOptionalModuleEntry>? OptionalModules { get; init; } = [];

    // Loader 自举更新包（独立于 `files[]`，保持旧版 Loader 兼容；加法扩展）。
    public UpdateLoaderPackage? Loader { get; init; }
}

// Loader 自举更新包声明。
internal sealed class UpdateLoaderPackage
{
    public string Version { get; init; } = string.Empty;

    public List<UpdateFileEntry> Files { get; init; } = [];
}

// 一个可选内容包：`Id` 与文件条目的 `module` 字段一一对应；体积/文件数由发布工具预先统计供 UI 展示。
internal sealed class UpdateOptionalModuleEntry
{
    public required string Id { get; init; }

    public required string DisplayKey { get; init; }

    public bool DefaultSelected { get; init; }

    public long SizeBytes { get; init; }

    public int FileCount { get; init; }
}

internal sealed class UpdateFileEntry
{
    public required string Path { get; init; }

    // 旧版 OSS 清单没有 `module` 字段；缺省时按路径推断，保持加法兼容。
    public string? Module { get; init; }

    public long Size { get; init; }

    public required string Sha256 { get; init; }
}

internal static class UpdateManifestParser
{
    public const int CurrentSchemaVersion = 1;

    public const long MaxManifestBytes = 8L * 1024 * 1024;

    public const int MaxFileCount = 20_000;

    public const long MaxFileBytes = 512L * 1024 * 1024;

    public const long MaxTotalBytes = 4L * 1024 * 1024 * 1024;

    public const long MaxLoaderTotalBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = false,
        MaxDepth = 64,
    };

    public static bool TryParse(ReadOnlySpan<byte> utf8Json, out UpdateManifest? manifest, out string? error)
    {
        manifest = null;
        error = null;

        if (utf8Json.IsEmpty)
        {
            error = "Manifest payload is empty.";
            return false;
        }

        if (utf8Json.Length > MaxManifestBytes)
        {
            error = $"Manifest exceeds {MaxManifestBytes} bytes.";
            return false;
        }

        UpdateManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<UpdateManifest>(utf8Json, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = $"Invalid manifest JSON: {ex.Message}";
            return false;
        }

        if (parsed is null)
        {
            error = "Manifest payload is null.";
            return false;
        }

        if (!TryValidate(parsed, out error))
            return false;

        manifest = parsed;
        return true;
    }

    public static bool TryValidate(UpdateManifest manifest, out string? error)
    {
        error = null;

        if (manifest.SchemaVersion != CurrentSchemaVersion)
        {
            error = $"Unsupported manifest schemaVersion {manifest.SchemaVersion} (expected {CurrentSchemaVersion}).";
            return false;
        }

        if (manifest.ReleaseId is not null && !TryValidateReleaseId(manifest.ReleaseId, out error))
            return false;

        if (manifest.Files is null)
        {
            error = "Manifest is missing the 'files' array.";
            return false;
        }

        if (manifest.Files.Count == 0)
        {
            error = "Manifest contains no files.";
            return false;
        }

        if (manifest.Files.Count > MaxFileCount)
        {
            error = $"Manifest contains too many files ({manifest.Files.Count} > {MaxFileCount}).";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;

        foreach (var file in manifest.Files)
        {
            if (file is null)
            {
                error = "Manifest contains a null file entry.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(file.Path))
            {
                error = "Manifest file entry is missing 'path'.";
                return false;
            }

            if (!UpdatePathRules.TryNormalize(file.Path, out var normalized, out var pathError))
            {
                error = $"Invalid manifest path '{file.Path}': {pathError}";
                return false;
            }

            if (normalized != file.Path)
            {
                error = $"Manifest path must already be normalized: '{file.Path}'.";
                return false;
            }

            if (!seen.Add(normalized))
            {
                error = $"Duplicate manifest path '{normalized}'.";
                return false;
            }

            var inferred = UpdatePathRules.GetModuleForPath(normalized);
            if (inferred is null)
            {
                error = $"Manifest path '{normalized}' is outside the managed roots.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(file.Module)
                && !string.Equals(file.Module, inferred, StringComparison.Ordinal))
            {
                error = $"Manifest path '{normalized}' declares module '{file.Module}' but belongs to '{inferred}'.";
                return false;
            }

            if (!UpdatePathRules.TryValidateAcrPath(normalized, out var acrError))
            {
                error = acrError;
                return false;
            }

            if (!UpdatePathRules.TryValidateTimelinesPath(normalized, out var timelinesError))
            {
                error = timelinesError;
                return false;
            }

            if (UpdatePathRules.IsForbiddenFile(normalized))
            {
                error = $"Manifest path '{normalized}' targets a host or loader assembly that must not be updated.";
                return false;
            }

            if (file.Size < 0 || file.Size > MaxFileBytes)
            {
                error = $"Manifest entry '{normalized}' has an invalid size ({file.Size}).";
                return false;
            }

            if (!IsSha256(file.Sha256))
            {
                error = $"Manifest entry '{normalized}' has an invalid sha256.";
                return false;
            }

            totalBytes += file.Size;
            if (totalBytes > MaxTotalBytes)
            {
                error = $"Manifest total size exceeds {MaxTotalBytes} bytes.";
                return false;
            }
        }

        if (!TryValidateOptionalModules(manifest, out error))
            return false;

        return TryValidateLoaderPackage(manifest, out error);
    }

    // 校验独立可选包（`modules/<id>/<version>/manifest.json`）：严禁携带 Loader 包或跨模块文件。
    public static bool TryValidateIndependentModule(
        UpdateManifest manifest,
        string moduleId,
        string expectedVersion,
        out string? error)
    {
        error = null;
        if (!string.Equals(manifest.ReleaseVersion, expectedVersion, StringComparison.Ordinal))
        {
            error = $"Module manifest declares '{manifest.ReleaseVersion}', expected '{expectedVersion}'.";
            return false;
        }

        if (manifest.Loader is not null)
        {
            error = $"Module '{moduleId}' manifest must not include a loader package.";
            return false;
        }

        if (manifest.Files.Count == 0)
        {
            error = $"Module '{moduleId}' manifest contains no files.";
            return false;
        }

        foreach (var file in manifest.Files)
        {
            var resolved = file.Module ?? UpdatePathRules.GetModuleForPath(file.Path);
            if (!string.Equals(resolved, moduleId, StringComparison.Ordinal))
            {
                error = $"Module '{moduleId}' manifest contains out-of-scope file '{file.Path}' (module '{resolved}').";
                return false;
            }
        }

        return true;
    }

    private static bool TryValidateLoaderPackage(UpdateManifest manifest, out string? error)
    {
        error = null;
        var loader = manifest.Loader;
        if (loader is null)
            return true;

        if (!UpdateVersionNumber.TryParse(loader.Version, out _))
        {
            error = $"Manifest loader version '{loader.Version}' is invalid.";
            return false;
        }

        if (loader.Files is null || loader.Files.Count == 0)
        {
            error = "Manifest loader package contains no files.";
            return false;
        }

        if (loader.Files.Count > 64)
        {
            error = $"Manifest loader package contains too many files ({loader.Files.Count} > 64).";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        var hasEntryDll = false;

        foreach (var file in loader.Files)
        {
            if (file is null || string.IsNullOrWhiteSpace(file.Path))
            {
                error = "Manifest loader entry is invalid or missing 'path'.";
                return false;
            }

            if (!UpdatePathRules.TryNormalizeLoaderPath(file.Path, out var normalized, out var pathError))
            {
                error = $"Invalid loader path '{file.Path}': {pathError}";
                return false;
            }

            if (normalized != file.Path)
            {
                error = $"Loader path must already be normalized: '{file.Path}'.";
                return false;
            }

            if (!seen.Add(normalized))
            {
                error = $"Duplicate loader path '{normalized}'.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(file.Module)
                && !string.Equals(file.Module, "loader", StringComparison.Ordinal))
            {
                error = $"Loader path '{normalized}' declares unexpected module '{file.Module}'.";
                return false;
            }

            if (file.Size < 0 || file.Size > MaxLoaderTotalBytes)
            {
                error = $"Loader entry '{normalized}' has an invalid size ({file.Size}).";
                return false;
            }

            if (!IsSha256(file.Sha256))
            {
                error = $"Loader entry '{normalized}' has an invalid sha256.";
                return false;
            }

            totalBytes += file.Size;
            if (totalBytes > MaxLoaderTotalBytes)
            {
                error = $"Loader package total size exceeds {MaxLoaderTotalBytes} bytes.";
                return false;
            }

            if (string.Equals(normalized, "Loader/AEAssist4.Loader.dll", StringComparison.OrdinalIgnoreCase))
                hasEntryDll = true;
        }

        if (!hasEntryDll)
        {
            error = "Manifest loader package must include 'Loader/AEAssist4.Loader.dll'.";
            return false;
        }

        return true;
    }

    // 可选包声明只做形状校验：Id 必须与 `files[].module` 对应，`core`/`resources` 永远必需。
    private static bool TryValidateOptionalModules(UpdateManifest manifest, out string? error)
    {
        error = null;
        var modules = manifest.OptionalModules;
        if (modules is null || modules.Count == 0)
            return true;

        if (modules.Count > 64)
        {
            error = $"Manifest declares too many optional modules ({modules.Count} > 64).";
            return false;
        }

        var fileModules = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            var module = UpdatePathRules.GetModuleForPath(file.Path);
            if (module is not null)
                fileModules.Add(module);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            if (module is null)
            {
                error = "Manifest contains a null optionalModules entry.";
                return false;
            }

            if (!IsModuleId(module.Id))
            {
                error = $"Invalid optional module id '{module.Id}'.";
                return false;
            }

            if (!seen.Add(module.Id))
            {
                error = $"Duplicate optional module '{module.Id}'.";
                return false;
            }

            if (string.Equals(module.Id, "core", StringComparison.Ordinal)
                || string.Equals(module.Id, "resources", StringComparison.Ordinal))
            {
                error = $"Optional module '{module.Id}' must stay required.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(module.DisplayKey))
            {
                error = $"Optional module '{module.Id}' is missing 'displayKey'.";
                return false;
            }

            if (module.SizeBytes < 0 || module.SizeBytes > MaxTotalBytes)
            {
                error = $"Optional module '{module.Id}' has an invalid size ({module.SizeBytes}).";
                return false;
            }

            if (module.FileCount < 0 || module.FileCount > MaxFileCount)
            {
                error = $"Optional module '{module.Id}' has an invalid file count ({module.FileCount}).";
                return false;
            }

            if (module.FileCount > 0 && !fileModules.Contains(module.Id))
            {
                error = $"Optional module '{module.Id}' is not represented in 'files'.";
                return false;
            }
        }

        return true;
    }

    // 模块 id 用小写字母/数字/连字符，和清单里 `module` 字段的取值保持一致。
    internal static bool IsModuleId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32)
            return false;

        foreach (var c in value)
        {
            var allowed = c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-';
            if (!allowed)
                return false;
        }

        return true;
    }

    public static bool TryValidateReleaseId(string? releaseId, out string? error)
    {
        error = null;

        if (string.IsNullOrEmpty(releaseId) || releaseId.Length > 64)
        {
            error = "Manifest releaseId must be 1 to 64 characters.";
            return false;
        }

        if (releaseId is "." or ".." || releaseId[^1] == '.')
        {
            error = $"Manifest releaseId '{releaseId}' is not a valid directory name.";
            return false;
        }

        foreach (var c in releaseId)
        {
            var allowed = c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '.' or '_' or '-';
            if (!allowed)
            {
                error = $"Manifest releaseId '{releaseId}' contains an invalid character '{c}'.";
                return false;
            }
        }

        if (UpdatePathRules.IsReservedDeviceName(releaseId))
        {
            error = $"Manifest releaseId '{releaseId}' is a reserved Windows device name.";
            return false;
        }

        return true;
    }

    public static string? ValidateReleaseVersion(string? releaseVersion)
    {
        if (string.IsNullOrWhiteSpace(releaseVersion))
            return null;

        if (releaseVersion.Length > 64)
            return "releaseVersion is longer than 64 characters.";

        foreach (var c in releaseVersion)
        {
            var allowed = c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '.' or '_' or '-';
            if (!allowed)
                return $"releaseVersion contains an unsupported character '{c}'.";
        }

        return null;
    }

    public static string? ValidateMinLoaderVersion(string? minLoaderVersion)
    {
        if (string.IsNullOrWhiteSpace(minLoaderVersion))
            return null;

        return Version.TryParse(minLoaderVersion, out _)
            ? null
            : $"minLoaderVersion '{minLoaderVersion}' is not a valid version.";
    }

    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64)
            return false;

        foreach (var c in value)
        {
            var isHex = c is >= '0' and <= '9' or >= 'a' and <= 'f';
            if (!isHex)
                return false;
        }

        return true;
    }

    // 供发布工具/诊断复用：从字节流读取并截断到上限。
    public static byte[] ReadAllBytesBounded(Stream stream, long maxBytes)
    {
        using var buffer = new MemoryStream();
        var rented = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = stream.Read(rented, 0, rented.Length)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    throw new InvalidDataException($"Stream exceeds the {maxBytes} byte limit.");
                buffer.Write(rented, 0, read);
            }

            return buffer.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // 异步有界读取：响应取消与超时令牌，避免网络流挂死时阻塞后台线程。
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "AEAssist4",
        "AEAS0010",
        Justification = "Called by HttpContentClient on the boot-time background update task to support cancellation.")]
    public static async System.Threading.Tasks.Task<byte[]> ReadAllBytesBoundedAsync(
        Stream stream,
        long maxBytes,
        System.Threading.CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var rented = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(rented.AsMemory(0, rented.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    throw new InvalidDataException($"Stream exceeds the {maxBytes} byte limit.");
                buffer.Write(rented, 0, read);
            }

            return buffer.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {units[unit]}");
    }
}
