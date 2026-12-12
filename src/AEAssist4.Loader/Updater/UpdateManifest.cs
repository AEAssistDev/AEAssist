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
