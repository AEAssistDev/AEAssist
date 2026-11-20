using System.Text.Json;
using System.Text.RegularExpressions;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training.Profiles;

/// <summary>
/// 机制 profile 的机读摘要：这份研究口径对应哪张技能表、依据是什么、还有哪些机制没确认。
/// <para>
/// 它不是运行时真相：技能表仍是 <see cref="BardActionTable.BardDefaults"/>，profile 只引用它并记录
/// 证据与未确认项。`deployable=false` 的 profile 不能用于生产/训练，除非调用方显式选择研究模式
/// （<see cref="RequireDeployable"/> 的 `allowResearch`）。
/// </para>
/// <para>
/// JSON 里的 `tableHash` 必须与 <see cref="MechanicsProfileHash.Compute"/> 对当前技能表算出的值一致，
/// 否则 profile 描述的是另一张表——这种情况即使研究模式也不放行，因为未确认项已经对不上代码了。
/// 格式见 `docs/contracts/mechanics.md`。
/// </para>
/// </summary>
public sealed class MechanicsProfileManifest
{
    /// <summary>本代码认识的 schema 版本；不匹配直接拒绝，不做兼容猜测。</summary>
    public const int CurrentSchemaVersion = 3;

    private static readonly HashSet<string> EvidenceKinds = new(StringComparer.Ordinal)
    {
        "probe",
        "code",
        "external",
        "owner",
        "log",
    };

    /// <summary>`log` 证据的样本数写法：`n=20`（至少 10 条）。</summary>
    private static readonly Regex LogSampleCount = new(@"\bn=(\d+)\b", RegexOptions.CultureInvariant);

    private MechanicsProfileManifest(
        string id,
        int schemaVersion,
        string tableHash,
        string factsHash,
        int factActions,
        int factStatuses,
        bool deployable,
        IReadOnlyList<MechanicsEvidence> evidence,
        IReadOnlyList<MechanicsUnresolved> unresolved)
    {
        Id = id;
        SchemaVersion = schemaVersion;
        TableHash = tableHash;
        FactsHash = factsHash;
        FactActions = factActions;
        FactStatuses = factStatuses;
        Deployable = deployable;
        Evidence = evidence;
        Unresolved = unresolved;
    }

    /// <summary>profile 的稳定 id（例如 `brd-research-7x-l100`）。</summary>
    public string Id { get; }

    /// <summary>JSON schema 版本；必须等于 <see cref="CurrentSchemaVersion"/>。</summary>
    public int SchemaVersion { get; }

    /// <summary>技能表的规范哈希（小写十六进制）。</summary>
    public string TableHash { get; }

    /// <summary>facts 段引用的 `BardJobPack.FactsHash`。</summary>
    public string FactsHash { get; }

    /// <summary>facts 段声明的动作数（仅供报告/诊断）。</summary>
    public int FactActions { get; }

    /// <summary>facts 段声明的状态数（仅供报告/诊断）。</summary>
    public int FactStatuses { get; }

    /// <summary>是否可以按生产口径部署。研究 profile 一律 false。</summary>
    public bool Deployable { get; }

    /// <summary>依据清单；至少一条，且每条都有类别。</summary>
    public IReadOnlyList<MechanicsEvidence> Evidence { get; }

    /// <summary>未确认机制清单；非空即不可部署。</summary>
    public IReadOnlyList<MechanicsUnresolved> Unresolved { get; }

    /// <summary>从磁盘读一份 profile。格式错误、缺证据、哈希格式不对都抛
    /// <see cref="ProfileNotCalibratedException"/>，不返回半份清单；读不到（路径错/无权限）也归成这一类，
    /// 让训练器用同一个出口（退出码 2）报出来。</summary>
    /// <param name="path">profile 文件路径。</param>
    /// <param name="expectedFactsHash">
    /// 调用方要求这份 profile 对应的职业事实哈希；为 <c>null</c> 时不校验。
    /// 本类不知道调用方跑的是哪个职业，所以期望值只能由调用方注入。
    /// </param>
    public static MechanicsProfileManifest Load(string path, string? expectedFactsHash = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ProfileNotCalibratedException(
                $"Mechanics profile '{path}' could not be read: {exception.Message}", exception);
        }

        return Parse(json, path, expectedFactsHash);
    }

    /// <summary>从 JSON 文本读一份 profile；`origin` 只出现在错误信息里（测试用内存文本）。</summary>
    /// <param name="json">profile 的 JSON 文本。</param>
    /// <param name="origin">错误信息里代表这份文本的来源。</param>
    /// <param name="expectedFactsHash">调用方要求的职业事实哈希；为 <c>null</c> 时不校验。</param>
    public static MechanicsProfileManifest Parse(string json, string origin = "<inline>", string? expectedFactsHash = null)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new ProfileNotCalibratedException($"Mechanics profile {origin} is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} must be a JSON object.");

            var id = RequiredString(root, "id", origin);
            if (root.TryGetProperty("title", out var title) && title.ValueKind != JsonValueKind.String)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} field 'title' must be a string when present.");
            var schemaVersion = RequiredInt(root, "schemaVersion", origin);
            if (schemaVersion != CurrentSchemaVersion)
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} uses schemaVersion {schemaVersion}; this build reads {CurrentSchemaVersion}.");
            }

            var tableHash = RequiredString(root, "tableHash", origin).ToLowerInvariant();
            if (tableHash.Length != 64 || !tableHash.All(Uri.IsHexDigit))
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} has a malformed tableHash (expected 64 hex characters).");

            var facts = RequiredProperty(root, "facts", origin);
            if (facts.ValueKind != JsonValueKind.Object)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} field 'facts' must be an object.");
            var factsHash = RequiredString(facts, "factsHash", origin).ToLowerInvariant();
            if (expectedFactsHash is not null && !string.Equals(factsHash, expectedFactsHash, StringComparison.Ordinal))
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} factsHash {factsHash} does not match the expected facts hash {expectedFactsHash.ToLowerInvariant()}.");
            }

            var factActions = RequiredInt(facts, "actions", origin);
            var factStatuses = RequiredInt(facts, "statuses", origin);

            var deployable = RequiredBool(root, "deployable", origin);
            var evidence = ParseEvidence(root, origin);
            var unresolved = ParseUnresolved(root, origin);

            if (evidence.Count == 0)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} lists no evidence; a profile without evidence proves nothing.");
            var hasProbe = evidence.Any(item => item.Kind == "probe");
            var hasOwner = evidence.Any(item => item.Kind == "owner");
            var hasLog = evidence.Any(item => item.Kind == "log");
            if (deployable && !(hasProbe || (hasOwner && hasLog)))
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} is deployable but has no probe evidence and no owner+log pair; external research is a hypothesis, not a calibration.");
            }

            if (deployable && unresolved.Count > 0)
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} is deployable but still lists unresolved mechanics ({string.Join(", ", unresolved.Select(item => item.Id))}).");
            }

            if (!deployable && unresolved.Count == 0)
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} is not deployable but names no unresolved mechanic; say why it cannot be deployed.");
            }

            return new MechanicsProfileManifest(
                id, schemaVersion, tableHash, factsHash, factActions, factStatuses, deployable, evidence, unresolved);
        }
    }

    /// <summary>
    /// 确认这份 profile 能用于当前技能表。`allowResearch=true` 只放行"未确认"这一条，
    /// 不放行哈希不匹配——哈希对不上说明连研究口径描述的都不是这张表了。
    /// </summary>
    /// <param name="actualTableHash">对当前技能表算出的 <see cref="MechanicsProfileHash"/>。</param>
    /// <param name="allowResearch">显式选择研究模式（训练器的 `--allow-research`）。</param>
    public void RequireDeployable(string actualTableHash, bool allowResearch = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actualTableHash);

        if (!string.Equals(TableHash, actualTableHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProfileNotCalibratedException(
                $"Mechanics profile '{Id}' declares table hash {TableHash} but the action table hashes to {actualTableHash}; re-author the profile before using it.");
        }

        if (Deployable)
            return;

        if (allowResearch)
            return;

        throw new ProfileNotCalibratedException(
            $"Mechanics profile '{Id}' is research-only (deployable=false); unresolved: {string.Join(", ", Unresolved.Select(item => item.Id))}. Pass --allow-research to run the trainer against it.");
    }

    private static IReadOnlyList<MechanicsEvidence> ParseEvidence(JsonElement root, string origin)
    {
        var entries = RequiredArray(root, "evidence", origin);
        var evidence = new List<MechanicsEvidence>(entries.GetArrayLength());
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} has a non-object evidence entry.");

            var kind = RequiredString(entry, "kind", origin);
            if (!EvidenceKinds.Contains(kind))
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} has evidence kind '{kind}' (expected probe|code|external|owner|log).");

            var reference = RequiredString(entry, "reference", origin);
            var claim = RequiredString(entry, "claim", origin);
            if (kind == "owner" && !claim.StartsWith("owner:", StringComparison.Ordinal))
            {
                throw new ProfileNotCalibratedException(
                    $"Mechanics profile {origin} has an owner evidence whose claim does not start with 'owner:'.");
            }

            if (kind == "log")
            {
                var match = LogSampleCount.Match(reference);
                var samples = match.Success && int.TryParse(match.Groups[1].Value, out var parsed) ? parsed : 0;
                if (!match.Success || samples < 10)
                {
                    throw new ProfileNotCalibratedException(
                        $"Mechanics profile {origin} has a log evidence whose reference does not contain n=<count> with count >= 10.");
                }
            }

            evidence.Add(new MechanicsEvidence(kind, reference, claim));
        }

        return evidence;
    }

    private static IReadOnlyList<MechanicsUnresolved> ParseUnresolved(JsonElement root, string origin)
    {
        var entries = RequiredArray(root, "unresolved", origin);
        var unresolved = new List<MechanicsUnresolved>(entries.GetArrayLength());
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} has a non-object unresolved entry.");

            var id = RequiredString(entry, "id", origin);
            if (!ids.Add(id))
                throw new ProfileNotCalibratedException($"Mechanics profile {origin} lists unresolved mechanic '{id}' twice.");

            unresolved.Add(new MechanicsUnresolved(
                id,
                RequiredString(entry, "question", origin),
                RequiredString(entry, "currentDefault", origin),
                RequiredString(entry, "probe", origin)));
        }

        return unresolved;
    }

    private static JsonElement RequiredArray(JsonElement root, string name, string origin)
    {
        var value = RequiredProperty(root, name, origin);
        if (value.ValueKind != JsonValueKind.Array)
            throw new ProfileNotCalibratedException($"Mechanics profile {origin} field '{name}' must be an array.");

        return value;
    }

    private static string RequiredString(JsonElement root, string name, string origin)
    {
        var value = RequiredProperty(root, name, origin);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new ProfileNotCalibratedException($"Mechanics profile {origin} field '{name}' must be a non-empty string.");

        return value.GetString()!;
    }

    private static int RequiredInt(JsonElement root, string name, string origin)
    {
        var value = RequiredProperty(root, name, origin);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
            throw new ProfileNotCalibratedException($"Mechanics profile {origin} field '{name}' must be an integer.");

        return result;
    }

    private static bool RequiredBool(JsonElement root, string name, string origin)
    {
        var value = RequiredProperty(root, name, origin);
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ProfileNotCalibratedException($"Mechanics profile {origin} field '{name}' must be a boolean."),
        };
    }

    private static JsonElement RequiredProperty(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var value))
            throw new ProfileNotCalibratedException($"Mechanics profile {origin} has no '{name}'.");

        return value;
    }
}
