using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>职业爆发循环档案。</summary>
public sealed record BurstProfileSpec
{
    [JsonPropertyName("cycleMs")]
    public long CycleMs { get; init; } = 120_000;

    /// <summary>
    /// 小爆发周期（毫秒）：主循环每 <see cref="CycleMs"/> 一次，这个循环在中点再补一个小爆发窗（60s 职业填 60_000）。
    /// 0 表示没有小爆发，只按主循环排窗。
    /// </summary>
    [JsonPropertyName("minorCycleMs")]
    public long MinorCycleMs { get; init; }

    /// <summary>小爆发窗时长（毫秒），默认 8 秒，实际取值不超过半个小爆发周期。</summary>
    [JsonPropertyName("minorWindowDurationMs")]
    public long MinorWindowDurationMs { get; init; } = 8_000;

    [JsonPropertyName("windowDurationMs")]
    public long WindowDurationMs { get; init; } = 20_000;

    [JsonPropertyName("openerOffsetMs")]
    public long OpenerOffsetMs { get; init; } = 5_000;

    [JsonPropertyName("minUptimeBeforeDowntimeMs")]
    public long MinUptimeBeforeDowntimeMs { get; init; } = 10_000;

    [JsonPropertyName("potionCooldownMs")]
    public long PotionCooldownMs { get; init; } = 270_000;

    [JsonPropertyName("potionPreferredMinutes")]
    public IReadOnlyList<int> PotionPreferredMinutes { get; init; } = [0, 6];
}

/// <summary>职业减伤/防击退技能规格。</summary>
public sealed record MitigationSkillSpec
{
    [JsonPropertyName("command")]
    public string Command { get; init; } = string.Empty;

    [JsonPropertyName("actionKey")]
    public string ActionKey { get; init; } = string.Empty;

    [JsonPropertyName("cooldownMs")]
    public long CooldownMs { get; init; }

    [JsonPropertyName("charges")]
    public int Charges { get; init; } = 1;

    [JsonPropertyName("durationMs")]
    public long DurationMs { get; init; }

    [JsonPropertyName("leadMs")]
    public long LeadMs { get; init; } = 3_000;

    [JsonPropertyName("scope")]
    public string Scope { get; init; } = "party";

    [JsonPropertyName("effectiveAgainst")]
    public IReadOnlyList<string> EffectiveAgainst { get; init; } = [];

    [JsonPropertyName("effectiveDamageTypes")]
    public IReadOnlyList<string> EffectiveDamageTypes { get; init; } = [];

    [JsonPropertyName("priority")]
    public int Priority { get; init; } = 5;

    [JsonPropertyName("exclusivityGroup")]
    public string? ExclusivityGroup { get; init; }
}

/// <summary>职业时间轴配置档案（对应 <c>acr/config/job-profiles/*.json</c>）。</summary>
public sealed record JobProfileDocument
{
    [JsonPropertyName("acrId")]
    public string AcrId { get; init; } = string.Empty;

    [JsonPropertyName("jobName")]
    public string JobName { get; init; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; init; } = "Dps";

    [JsonPropertyName("burstProfile")]
    public BurstProfileSpec BurstProfile { get; init; } = new();

    [JsonPropertyName("mitigationProfile")]
    public IReadOnlyList<MitigationSkillSpec> MitigationProfile { get; init; } = [];
}

/// <summary>职业配置档案加载器。</summary>
public static class JobProfileLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>从文件路径或短名（<c>bard</c> / <c>machinist</c> / <c>warrior</c> / <c>whitemage</c>）加载职业档案。</summary>
    public static JobProfileDocument Load(string profileNameOrPath, string? extraSearchDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileNameOrPath);

        var path = ResolvePath(profileNameOrPath, extraSearchDir);
        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<JobProfileDocument>(json, JsonOptions)
            ?? throw new FormatException($"Invalid job profile JSON: {path}");

        if (string.IsNullOrWhiteSpace(doc.AcrId))
            throw new FormatException($"Job profile '{path}' is missing acrId.");

        return doc;
    }

    /// <summary>解析档案文件路径。</summary>
    public static string ResolvePath(string profileNameOrPath, string? extraSearchDir = null)
    {
        if (File.Exists(profileNameOrPath))
            return Path.GetFullPath(profileNameOrPath);

        var fileName = profileNameOrPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? profileNameOrPath
            : profileNameOrPath + ".json";

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(extraSearchDir))
            candidates.Add(Path.Combine(extraSearchDir, fileName));

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "job-profiles", fileName));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "..", "job-profiles", fileName));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "job-profiles", fileName));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "acr", "config", "job-profiles", fileName));

        // 向上查找仓库根下的 acr/config/job-profiles/。
        var cursor = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
        {
            candidates.Add(Path.Combine(cursor, "acr", "config", "job-profiles", fileName));
            cursor = Path.GetDirectoryName(cursor);
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        throw new FileNotFoundException($"Job profile '{profileNameOrPath}' not found.");
    }
}
