using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.ReleaseTool.Core;

// `versions.json`：Loader 的版本目录。保留最近 N 个完整版本，`latest` 始终是最高版本；`modules` 记录独立发布的可选包频道。
public sealed class ReleaseVersionIndex
{
    public int SchemaVersion { get; init; } = 1;

    public string Latest { get; set; } = string.Empty;

    public List<ReleaseVersionEntry> Versions { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, ReleaseModuleIndexEntry>? Modules { get; set; }

    public void Normalize()
    {
        var valid = new List<ReleaseVersionEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Versions ?? [])
        {
            if (entry is null || !ReleaseSemanticVersion.TryParse(entry.Version, out var version))
                continue;
            if (!seen.Add(version.ToString()))
                continue;

            entry.Version = version.ToString();
            valid.Add(entry);
        }

        valid.Sort(static (left, right) =>
            ReleaseSemanticVersion.Parse(right.Version).CompareTo(ReleaseSemanticVersion.Parse(left.Version)));
        Versions = valid;
        Latest = valid.Count > 0 ? valid[0].Version : string.Empty;

        if (Modules is null || Modules.Count == 0)
        {
            Modules = null;
            return;
        }

        var validModules = new SortedDictionary<string, ReleaseModuleIndexEntry>(StringComparer.Ordinal);
        foreach (var pair in Modules)
        {
            if (!ReleaseModuleCatalog.IsValidModuleId(pair.Key) || pair.Value is null)
                continue;
            if (!ReleaseSemanticVersion.TryParse(pair.Value.Version, out var modVersion))
                continue;
            if (string.IsNullOrWhiteSpace(pair.Value.DisplayKey))
                continue;

            pair.Value.Version = modVersion.ToString();
            validModules[pair.Key] = pair.Value;
        }

        Modules = validModules.Count > 0
            ? new Dictionary<string, ReleaseModuleIndexEntry>(validModules, StringComparer.Ordinal)
            : null;
    }

    public bool TryGetModule(string moduleId, out ReleaseModuleIndexEntry? entry)
    {
        entry = null;
        if (Modules is null || string.IsNullOrWhiteSpace(moduleId))
            return false;

        return Modules.TryGetValue(moduleId, out entry) && entry is not null;
    }

    public ReleaseModuleIndexEntry UpsertModule(string moduleId, ReleaseModuleIndexEntry entry)
    {
        if (!ReleaseModuleCatalog.IsValidModuleId(moduleId))
            throw new InvalidDataException($"Invalid optional module id '{moduleId}'.");
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReleaseSemanticVersion.TryParse(entry.Version, out var version))
            throw new InvalidDataException($"Invalid module release version '{entry.Version}'.");
        if (string.IsNullOrWhiteSpace(entry.DisplayKey))
            throw new InvalidDataException($"Optional module '{moduleId}' is missing displayKey.");

        entry.Version = version.ToString();
        Modules ??= new Dictionary<string, ReleaseModuleIndexEntry>(StringComparer.Ordinal);
        Modules[moduleId] = entry;
        Normalize();
        return entry;
    }

    public ReleaseVersionEntry Upsert(ReleaseVersionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReleaseSemanticVersion.TryParse(entry.Version, out var version))
            throw new InvalidDataException($"Invalid release version '{entry.Version}'.");

        entry.Version = version.ToString();
        Versions.RemoveAll(existing => string.Equals(existing.Version, entry.Version, StringComparison.Ordinal));
        Versions.Add(entry);
        Normalize();
        return entry;
    }

    // 保留最高的 keep 个版本，返回被移除的旧版本（调用方负责删除对应远端目录）。
    public IReadOnlyList<ReleaseVersionEntry> Trim(int keep)
    {
        if (keep < 1)
            throw new ArgumentOutOfRangeException(nameof(keep), keep, "keep must be at least 1.");

        Normalize();
        if (Versions.Count <= keep)
            return [];

        var removed = Versions.GetRange(keep, Versions.Count - keep);
        Versions.RemoveRange(keep, Versions.Count - keep);
        Latest = Versions.Count > 0 ? Versions[0].Version : string.Empty;
        return removed;
    }

    public static ReleaseVersionIndex Read(string path)
    {
        if (!File.Exists(path))
            return new ReleaseVersionIndex();

        var index = JsonSerializer.Deserialize<ReleaseVersionIndex>(File.ReadAllText(path, Encoding.UTF8), JsonOptions)
            ?? new ReleaseVersionIndex();
        index.Normalize();
        return index;
    }

    public static ReleaseVersionIndex ReadFromJson(string json)
    {
        var index = JsonSerializer.Deserialize<ReleaseVersionIndex>(json, JsonOptions)
            ?? new ReleaseVersionIndex();
        index.Normalize();
        return index;
    }

    public string Serialize()
        => JsonSerializer.Serialize(this, JsonOptions).ReplaceLineEndings("\n") + "\n";

    public void Write(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, Serialize(), new UTF8Encoding(false));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

// 版本索引中的一项；`FileCount`/`TotalBytes` 仅用于 UI 展示。
public sealed class ReleaseVersionEntry
{
    public string Version { get; set; } = string.Empty;

    public string ReleaseId { get; set; } = string.Empty;

    public DateTimeOffset PublishedAtUtc { get; set; }

    public int FileCount { get; set; }

    public long TotalBytes { get; set; }
}

// 独立发布可选包在 `versions.json` 的频道记录。
public sealed class ReleaseModuleIndexEntry
{
    public string Version { get; set; } = string.Empty;

    public string ReleaseId { get; set; } = string.Empty;

    public string DisplayKey { get; set; } = string.Empty;

    public bool DefaultSelected { get; set; }

    public DateTimeOffset PublishedAtUtc { get; set; }

    public int FileCount { get; set; }

    public long SizeBytes { get; set; }
}
