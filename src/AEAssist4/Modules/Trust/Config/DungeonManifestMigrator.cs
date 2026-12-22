using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AEAssist4.Trust;

/// <summary>单步副本清单版本迁移器契约（强制严格 <c>N → N+1</c> 单步演进）。</summary>
public interface IDungeonManifestMigrationStep
{
    /// <summary>源版本号 N。</summary>
    int FromVersion { get; }

    /// <summary>目标版本号 N+1。</summary>
    int ToVersion { get; }

    /// <summary>执行从 <see cref="FromVersion"/> 到 <see cref="ToVersion"/> 的结构转换。</summary>
    JsonObject Migrate(JsonObject root);
}

/// <summary>副本清单迁移结果。</summary>
public readonly record struct ManifestMigrationResult(
    DungeonManifest Manifest,
    int OriginalVersion,
    int FinalVersion,
    IReadOnlyList<string> AppliedSteps);

/// <summary>v1 → v2 单步迁移器：将旧版 Version/WhitelistSpells/BlacklistSpells 字段规范化到 Schema v2 并补全默认过滤器。</summary>
public sealed class DungeonManifestV1ToV2MigrationStep : IDungeonManifestMigrationStep
{
    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public int ToVersion => 2;

    /// <inheritdoc />
    public JsonObject Migrate(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        // 1. 统一版本字段为 schemaVersion = 2。
        root.Remove("version");
        root.Remove("Version");
        root["schemaVersion"] = 2;

        // 2. 迁移旧别名 whitelistSpells / blacklistSpells。
        RenamePropertyIfPresent(root, "whitelistSpells", "hazardWhitelistActionIds");
        RenamePropertyIfPresent(root, "WhitelistSpells", "hazardWhitelistActionIds");
        RenamePropertyIfPresent(root, "blacklistSpells", "hazardBlacklistActionIds");
        RenamePropertyIfPresent(root, "BlacklistSpells", "hazardBlacklistActionIds");

        // 3. v1 中可能缺少入口能力标记，默认兼容剧情辅助器与任务搜索器。
        if (!ContainsPropertyIgnoreCase(root, "supportsDutySupport"))
            root["supportsDutySupport"] = true;
        if (!ContainsPropertyIgnoreCase(root, "supportsDutyFinder"))
            root["supportsDutyFinder"] = true;

        // 4. v1 的 mechanicOverrides 若缺少 roleFilter / modeFilter，显式补齐默认值 "Any"。
        if (TryGetPropertyIgnoreCase(root, "mechanicOverrides", out var overridesNode) && overridesNode is JsonArray overrides)
        {
            for (var i = 0; i < overrides.Count; i++)
            {
                if (overrides[i] is not JsonObject rule)
                    continue;
                if (!ContainsPropertyIgnoreCase(rule, "roleFilter"))
                    rule["roleFilter"] = nameof(ManifestRoleFilter.Any);
                if (!ContainsPropertyIgnoreCase(rule, "modeFilter"))
                    rule["modeFilter"] = nameof(ManifestModeFilter.Any);
            }
        }

        return root;
    }

    private static void RenamePropertyIfPresent(JsonObject obj, string oldName, string newName)
    {
        if (!obj.TryGetPropertyValue(oldName, out var value))
            return;

        obj.Remove(oldName);
        if (!ContainsPropertyIgnoreCase(obj, newName) && value is not null)
            obj[newName] = value.DeepClone();
    }

    private static bool ContainsPropertyIgnoreCase(JsonObject obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out _);

    private static bool TryGetPropertyIgnoreCase(JsonObject obj, string name, out JsonNode? value)
    {
        foreach (var kv in obj)
        {
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}

/// <summary>
/// 副本拓扑清单严格 <c>N → N+1</c> 单步版本迁移框架（借鉴 UntarnishedHeart 迁移设计）：
/// 按版本号递增顺序逐阶迁移 JSON，校验无跳步/无环路，并拒绝内联 C# 脚本或不支持的未来版本。
/// </summary>
public sealed class DungeonManifestMigrator
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly Dictionary<int, IDungeonManifestMigrationStep> _stepsBySourceVersion;

    /// <summary>使用默认内置迁移链构造迁移器。</summary>
    public DungeonManifestMigrator()
        : this([new DungeonManifestV1ToV2MigrationStep()])
    {
    }

    /// <summary>使用显式单步迁移链构造迁移器（强制校验每步严格满足 <c>ToVersion == FromVersion + 1</c>）。</summary>
    public DungeonManifestMigrator(IEnumerable<IDungeonManifestMigrationStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        _stepsBySourceVersion = new Dictionary<int, IDungeonManifestMigrationStep>();

        foreach (var step in steps)
        {
            if (step is null)
                throw new ArgumentException("Migration step cannot be null.", nameof(steps));
            if (step.FromVersion < 1)
                throw new ArgumentException($"Invalid source version {step.FromVersion}.", nameof(steps));
            if (step.ToVersion != step.FromVersion + 1)
                throw new InvalidOperationException($"Migration step must advance strictly by +1 (got {step.FromVersion} -> {step.ToVersion}).");
            if (!_stepsBySourceVersion.TryAdd(step.FromVersion, step))
                throw new InvalidOperationException($"Duplicate migration step for version {step.FromVersion}.");
        }
    }

    /// <summary>将副本清单序列化为规范化 JSON 字符串。</summary>
    public static string Serialize(DungeonManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.Normalize();
        if (manifest.HasDisallowedInlineScript())
            throw new InvalidOperationException("Inline C# script code is strictly prohibited in DungeonManifest JSON.");

        return JsonSerializer.Serialize(manifest, SerializerOptions);
    }

    /// <summary>
    /// 解析并按 <c>N → N+1</c> 单步链迁移副本清单 JSON 至 <see cref="DungeonManifest.CurrentSchemaVersion"/>。
    /// </summary>
    public ManifestMigrationResult MigrateJson(string json, int targetVersion = DungeonManifest.CurrentSchemaVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Manifest JSON cannot be empty.", nameof(json));

        if (targetVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(targetVersion));

        var parsed = JsonNode.Parse(
            json,
            nodeOptions: new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        if (parsed is not JsonObject root)
            throw new InvalidDataException("Manifest root JSON node must be an object.");

        // 严禁 JSON 内联 C# 源码字段。
        RejectDisallowedInlineCodeProperties(root);

        var originalVersion = ReadVersion(root);
        if (originalVersion < 1)
            throw new InvalidDataException($"Unsupported manifest schema version: {originalVersion}.");
        if (originalVersion > targetVersion)
            throw new InvalidDataException($"Manifest schema version {originalVersion} is newer than supported version {targetVersion}.");

        var currentVersion = originalVersion;
        var appliedSteps = new List<string>();

        while (currentVersion < targetVersion)
        {
            if (!_stepsBySourceVersion.TryGetValue(currentVersion, out var step))
                throw new InvalidOperationException($"Missing single-step migrator from v{currentVersion} to v{currentVersion + 1}.");

            root = step.Migrate(root) ?? throw new InvalidOperationException($"Migrator v{step.FromVersion}->v{step.ToVersion} returned null.");
            appliedSteps.Add($"v{step.FromVersion}->v{step.ToVersion}");
            currentVersion = step.ToVersion;
            root["schemaVersion"] = currentVersion;
        }

        var manifest = root.Deserialize<DungeonManifest>(SerializerOptions)
            ?? throw new InvalidDataException("Failed to deserialize migrated DungeonManifest.");

        manifest.SchemaVersion = currentVersion;
        manifest.Normalize();

        if (manifest.HasDisallowedInlineScript())
            throw new InvalidDataException("DungeonManifest.ScriptPath must reference a relative .cs file and cannot contain inline C# code.");

        return new ManifestMigrationResult(manifest, originalVersion, currentVersion, appliedSteps);
    }

    private static int ReadVersion(JsonObject root)
    {
        foreach (var kv in root)
        {
            if (string.Equals(kv.Key, "schemaVersion", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kv.Key, "version", StringComparison.OrdinalIgnoreCase))
            {
                if (kv.Value is JsonValue val && val.TryGetValue<int>(out var v))
                    return v;
            }
        }

        // 缺省版本字段的旧清单视作 v1。
        return 1;
    }

    private static void RejectDisallowedInlineCodeProperties(JsonObject root)
    {
        foreach (var kv in root)
        {
            if (string.Equals(kv.Key, "inlineScript", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kv.Key, "inlineCode", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kv.Key, "csharpSource", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Disallowed inline script property '{kv.Key}' found in DungeonManifest.");
            }
        }
    }
}
