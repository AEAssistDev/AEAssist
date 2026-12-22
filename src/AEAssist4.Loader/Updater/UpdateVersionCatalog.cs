using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AEAssist4.Loader.Updater;

// `versions.json`：Loader 可选的版本目录。每个版本在 OSS 上都有独立的完整文件树。
internal sealed class UpdateVersionCatalog
{
    public const int CurrentSchemaVersion = 1;

    public const long MaxIndexBytes = 256L * 1024;

    public const int MaxVersions = 20;

    public string Latest { get; private init; } = string.Empty;

    public IReadOnlyList<UpdateVersionInfo> Versions { get; private init; } = [];

    public IReadOnlyList<UpdateCatalogModuleInfo> Modules { get; private init; } = [];

    public bool TryGet(string version, out UpdateVersionInfo? info)
    {
        info = Versions.FirstOrDefault(item => string.Equals(item.Version, version, StringComparison.Ordinal));
        return info is not null;
    }

    public bool TryGetModule(string moduleId, out UpdateCatalogModuleInfo? info)
    {
        info = Modules.FirstOrDefault(item => string.Equals(item.Id, moduleId, StringComparison.OrdinalIgnoreCase));
        return info is not null;
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8Json, out UpdateVersionCatalog? catalog, out string? error)
    {
        catalog = null;
        error = null;

        if (utf8Json.IsEmpty)
        {
            error = "Version index payload is empty.";
            return false;
        }

        if (utf8Json.Length > MaxIndexBytes)
        {
            error = $"Version index exceeds {MaxIndexBytes} bytes.";
            return false;
        }

        UpdateVersionIndexDto? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<UpdateVersionIndexDto>(utf8Json, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = $"Invalid versions.json: {ex.Message}";
            return false;
        }

        if (parsed is null || parsed.SchemaVersion != CurrentSchemaVersion)
        {
            error = $"Unsupported versions.json schemaVersion {parsed?.SchemaVersion} (expected {CurrentSchemaVersion}).";
            return false;
        }

        if (parsed.Versions is null || parsed.Versions.Count == 0)
        {
            error = "versions.json contains no versions.";
            return false;
        }

        if (parsed.Versions.Count > MaxVersions)
        {
            error = $"versions.json contains too many versions ({parsed.Versions.Count} > {MaxVersions}).";
            return false;
        }

        var byVersion = new Dictionary<string, UpdateVersionInfo>(StringComparer.Ordinal);
        foreach (var entry in parsed.Versions)
        {
            if (entry is null || !UpdateVersionNumber.TryParse(entry.Version, out _))
            {
                error = $"versions.json contains an invalid version '{entry?.Version}'.";
                return false;
            }

            if (!byVersion.TryAdd(entry.Version!, new UpdateVersionInfo
                {
                    Version = entry.Version!,
                    ReleaseId = entry.ReleaseId,
                    FileCount = entry.FileCount,
                    TotalBytes = entry.TotalBytes,
                    PublishedAtUtc = entry.PublishedAtUtc,
                }))
            {
                error = $"versions.json contains a duplicate version '{entry.Version}'.";
                return false;
            }
        }

        var ordered = byVersion.Values
            .OrderByDescending(item => UpdateVersionNumber.Parse(item.Version))
            .ToList();

        if (string.IsNullOrWhiteSpace(parsed.Latest)
            || !ordered.Any(item => string.Equals(item.Version, parsed.Latest, StringComparison.Ordinal)))
        {
            error = $"versions.json latest '{parsed.Latest}' is not present in versions.";
            return false;
        }

        if (!TryParseModules(parsed.Modules, out var modules, out error))
            return false;

        catalog = new UpdateVersionCatalog { Latest = parsed.Latest!, Versions = ordered, Modules = modules };
        return true;
    }

    private static bool TryParseModules(
        Dictionary<string, UpdateCatalogModuleEntryDto>? rawModules,
        out IReadOnlyList<UpdateCatalogModuleInfo> modules,
        out string? error)
    {
        modules = [];
        error = null;
        if (rawModules is null || rawModules.Count == 0)
            return true;

        if (rawModules.Count > 64)
        {
            error = $"versions.json contains too many optional modules ({rawModules.Count} > 64).";
            return false;
        }

        var collected = new List<UpdateCatalogModuleInfo>(rawModules.Count);
        foreach (var pair in rawModules)
        {
            var id = pair.Key;
            var entry = pair.Value;
            if (!UpdateManifestParser.IsModuleId(id)
                || string.Equals(id, "core", StringComparison.Ordinal)
                || string.Equals(id, "resources", StringComparison.Ordinal)
                || string.Equals(id, "acr", StringComparison.Ordinal)
                || string.Equals(id, "loader", StringComparison.Ordinal))
            {
                error = $"versions.json contains an invalid optional module id '{id}'.";
                return false;
            }

            if (entry is null || !UpdateVersionNumber.TryParse(entry.Version, out _))
            {
                error = $"versions.json module '{id}' has an invalid version '{entry?.Version}'.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(entry.DisplayKey))
            {
                error = $"versions.json module '{id}' is missing 'displayKey'.";
                return false;
            }

            if (entry.FileCount < 0 || entry.FileCount > UpdateManifestParser.MaxFileCount)
            {
                error = $"versions.json module '{id}' has an invalid fileCount ({entry.FileCount}).";
                return false;
            }

            if (entry.SizeBytes < 0 || entry.SizeBytes > UpdateManifestParser.MaxTotalBytes)
            {
                error = $"versions.json module '{id}' has an invalid sizeBytes ({entry.SizeBytes}).";
                return false;
            }

            if (entry.ReleaseId is not null && !UpdateManifestParser.TryValidateReleaseId(entry.ReleaseId, out error))
                return false;

            collected.Add(new UpdateCatalogModuleInfo
            {
                Id = id,
                Version = entry.Version!,
                ReleaseId = entry.ReleaseId,
                DisplayKey = entry.DisplayKey!,
                DefaultSelected = entry.DefaultSelected,
                PublishedAtUtc = entry.PublishedAtUtc,
                FileCount = entry.FileCount,
                SizeBytes = entry.SizeBytes,
            });
        }

        collected.Sort(static (left, right) =>
        {
            var rank = GetModuleSortRank(left.Id).CompareTo(GetModuleSortRank(right.Id));
            return rank != 0 ? rank : string.CompareOrdinal(left.Id, right.Id);
        });

        modules = collected;
        return true;
    }

    private static int GetModuleSortRank(string moduleId) => moduleId switch
    {
        "timelines" => 0,
        "duties" => 1,
        "timeline-skills" => 2,
        _ => 3,
    };

    public static bool TryParse(Stream stream, out UpdateVersionCatalog? catalog, out string? error)
    {
        try
        {
            var bytes = ReadAllBytesBounded(stream, MaxIndexBytes);
            return TryParse(bytes, out catalog, out error);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            catalog = null;
            error = ex.Message;
            return false;
        }
    }

    private static byte[] ReadAllBytesBounded(Stream stream, long maxBytes)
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

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = false,
        MaxDepth = 32,
    };

    private sealed class UpdateVersionIndexDto
    {
        public int SchemaVersion { get; init; }

        public string? Latest { get; init; }

        public List<UpdateVersionEntryDto>? Versions { get; init; }

        public Dictionary<string, UpdateCatalogModuleEntryDto>? Modules { get; init; }
    }

    private sealed class UpdateVersionEntryDto
    {
        public string? Version { get; init; }

        public string? ReleaseId { get; init; }

        public DateTimeOffset? PublishedAtUtc { get; init; }

        public int FileCount { get; init; }

        public long TotalBytes { get; init; }
    }

    private sealed class UpdateCatalogModuleEntryDto
    {
        public string? Version { get; init; }

        public string? ReleaseId { get; init; }

        public string? DisplayKey { get; init; }

        public bool DefaultSelected { get; init; }

        public DateTimeOffset? PublishedAtUtc { get; init; }

        public int FileCount { get; init; }

        public long SizeBytes { get; init; }
    }
}

// 版本索引中的一项（不可变，供 UI 快照使用）。
internal sealed record UpdateVersionInfo
{
    public required string Version { get; init; }

    public string? ReleaseId { get; init; }

    public DateTimeOffset? PublishedAtUtc { get; init; }

    public int FileCount { get; init; }

    public long TotalBytes { get; init; }
}

// `versions.json` 中独立发布可选内容包的索引项。
internal sealed record UpdateCatalogModuleInfo
{
    public required string Id { get; init; }

    public required string Version { get; init; }

    public string? ReleaseId { get; init; }

    public required string DisplayKey { get; init; }

    public bool DefaultSelected { get; init; }

    public DateTimeOffset? PublishedAtUtc { get; init; }

    public int FileCount { get; init; }

    public long SizeBytes { get; init; }
}

// 严格 `major.minor.patch`，与发布工具的版本规则一致；用于排序和 URL 安全校验。
internal readonly record struct UpdateVersionNumber(int Major, int Minor, int Patch)
    : IComparable<UpdateVersionNumber>
{
    public static bool TryParse(string? value, out UpdateVersionNumber number)
    {
        number = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Split('.');
        if (parts.Length != 3)
            return false;

        if (!TryParsePart(parts[0], out var major)
            || !TryParsePart(parts[1], out var minor)
            || !TryParsePart(parts[2], out var patch))
        {
            return false;
        }

        number = new UpdateVersionNumber(major, minor, patch);
        return true;
    }

    public static UpdateVersionNumber Parse(string value)
        => TryParse(value, out var number)
            ? number
            : throw new FormatException($"Invalid release version '{value}'.");

    private static bool TryParsePart(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || text.Length > 9)
            return false;
        if (text.Length > 1 && text[0] == '0')
            return false;

        foreach (var c in text)
        {
            if (c is < '0' or > '9')
                return false;
            value = value * 10 + (c - '0');
        }

        return true;
    }

    public int CompareTo(UpdateVersionNumber other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
            return major;

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }
}
