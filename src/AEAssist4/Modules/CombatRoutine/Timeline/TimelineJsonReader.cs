using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 把外部 timeline JSON 解析成 <see cref="TimelinePublication"/> 纯值（schema v4）。
/// 每个对象用 "kind" 字段区分子类型——认不出的 kind 直接抛，到加载层就变成整份 timeline 被拒。
/// </summary>
internal static class TimelineJsonReader
{
    /// <summary>支持的 schema 版本。</summary>
    public const int SupportedSchemaVersion = TimelineDocumentValidator.SupportedSchemaVersion;

    public static TimelinePublication Parse(string json, PackageSessionKey sessionKey)
    {
        try
        {
            return ParseCore(json, sessionKey);
        }
        catch (Exception ex) when (IsShapeError(ex))
        {
            throw new FormatException(ex.Message, ex);
        }
    }

    internal static bool IsShapeError(Exception exception) => exception
        is JsonException or FormatException or ArgumentException or InvalidOperationException
        or KeyNotFoundException or OverflowException or NotSupportedException;

    private static TimelinePublication ParseCore(string json, PackageSessionKey sessionKey)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var schemaVersion = root.GetInt32OrDefault("schemaVersion", 0);
        if (schemaVersion != SupportedSchemaVersion)
            throw new FormatException($"Unsupported schemaVersion {schemaVersion} (expected {SupportedSchemaVersion}).");

        // acrId 必填：它是"这份时间轴属于谁"的唯一依据，缺了就没法在候选里定位，宁可当场拒绝。
        if (root.GetStringOrDefault("acrId", string.Empty) is not { Length: > 0 } acrId || string.IsNullOrWhiteSpace(acrId))
            throw new FormatException("Top-level acrId is required.");
        EnsureOnlyProperties(root, TimelineDocumentValidator.HostTopLevelProperties);

        TimelineNode node;
        if (root.TryGetProperty("root", out var rootNode))
            node = ParseNode(rootNode);
        else if (root.TryGetProperty("schedule", out _))
            // 只有 schedule 的文档没有触发器树：用 0 延迟占位，解释器照常 Publish，什么也不派发。
            node = new TimelineDelayNode(0);
        else
            throw new FormatException("Top-level root or schedule is required.");

        var variables = root.TryGetProperty("variables", out var variablesElement) ? ParseVariables(variablesElement) : [];
        var schedule = root.TryGetProperty("schedule", out var scheduleElement)
            ? TimelineScheduleReader.Read(scheduleElement, "timeline")
            : null;
        var scriptPaths = root.TryGetProperty("scripts", out var scriptsElement)
            ? ParseScriptPaths(scriptsElement, "timeline")
            : null;
        return new TimelinePublication(sessionKey, node, variables, schedule, scriptPaths);
    }

    internal static TimelineNode ParseNode(JsonElement element)
    {
        var kind = element.GetProperty("kind").GetString()!;
        switch (kind)
        {
            case "sequence":
                return new TimelineSequenceNode(ParseChildren(element));
            case "parallel":
                return new TimelineParallelNode(Enum.Parse<TimelineParallelMode>(element.GetStringOrDefault("mode", "WaitAll")), ParseChildren(element));
            case "loop":
                return new TimelineLoopNode(element.GetProperty("times").GetInt32(), ParseChildren(element));
            case "wait":
                return new TimelineWaitNode(ParseCondition(element.GetProperty("condition")));
            case "scope":
                return new TimelineScopeNode(element.GetProperty("timeoutMs").GetInt64(),
                    element.TryGetProperty("holdBurst", out var hold) && hold.GetBoolean(),
                    element.TryGetProperty("phaseBound", out var bound) && bound.GetBoolean(), ParseChildren(element));
            case "confirmed":
                return new TimelineConfirmedNode(new ActionCatalogKey(element.GetProperty("actionKey").GetString()!));
            case "delay":
                return new TimelineDelayNode(element.GetProperty("durationMs").GetInt64());
            case "action":
                return new TimelineActionNode(ParseActions(element.GetProperty("actions")));
            default:
                throw new FormatException($"Unknown node kind '{kind}'.");
        }
    }

    private static TimelineNode[] ParseChildren(JsonElement element)
    {
        var children = element.GetProperty("children");
        var nodes = new TimelineNode[children.GetArrayLength()];
        var index = 0;
        foreach (var child in children.EnumerateArray())
            nodes[index++] = ParseNode(child);
        return nodes;
    }

    internal static TimelineVariableDefinition[] ParseVariables(JsonElement element)
    {
        var definitions = new TimelineVariableDefinition[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var name = item.GetProperty("name").GetString()!;
            var kind = Enum.Parse<TimelineValueKind>(item.GetProperty("kind").GetString()!);
            definitions[index++] = new TimelineVariableDefinition(name, kind, ParseValue(item.GetProperty("default"), kind));
        }
        return definitions;
    }

    internal static TimelineTriggerAction[] ParseActions(JsonElement element)
    {
        var actions = new TimelineTriggerAction[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
            actions[index++] = ParseAction(item);
        return actions;
    }

    internal static TimelineTriggerAction ParseAction(JsonElement element)
    {
        var kind = element.GetProperty("kind").GetString()!;
        switch (kind)
        {
            case "setting": return new SettingMutationAction(element.GetProperty("mutationKey").GetString()!);
            case "command": return new NamedCommandInvocationAction(element.GetProperty("name").GetString()!);
            case "hotkey": return new HotkeyInvocationAction(element.GetProperty("hotkeyKey").GetString()!);
            case "variable": return new TimelineVariableMutationAction(element.GetProperty("name").GetString()!, ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
            case "script":
            {
                var entry = element.GetProperty("entry").GetString();
                if (string.IsNullOrWhiteSpace(entry))
                    throw new FormatException("Script action entry must be a non-empty string.");
                return new ScriptInvocationAction(entry);
            }
            default: throw new FormatException($"Unknown action kind '{kind}'.");
        }
    }

    internal static TimelineCondition ParseCondition(JsonElement element)
    {
        var kind = element.GetProperty("kind").GetString()!;
        switch (kind)
        {
            case "constant": return new TimelineConstantCondition(Enum.Parse<TimelineTruth>(element.GetProperty("value").GetString()!));
            case "not": return new TimelineNotCondition(ParseCondition(element.GetProperty("operand")));
            case "all": return new TimelineAllCondition(ParseConditionList(element.GetProperty("operands")));
            case "any": return new TimelineAnyCondition(ParseConditionList(element.GetProperty("operands")));
            case "compare": return new TimelineCompareCondition(Enum.Parse<TimelineFactKind>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "encounter": return new TimelineEncounterCondition(Enum.Parse<TimelineEncounterFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "phase":
            {
                var fact = Enum.Parse<TimelinePhaseFact>(element.GetProperty("fact").GetString()!);
                var op = Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!);
                return fact == TimelinePhaseFact.PhaseId
                    ? new TimelinePhaseCondition(fact, op, 0, element.GetProperty("value").GetString()!)
                    : new TimelinePhaseCondition(fact, op, element.GetProperty("value").GetInt64());
            }
            case "entity":
            {
                var fact = Enum.Parse<TimelineEntityFact>(element.GetProperty("fact").GetString()!);
                var op = Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!);
                var value = element.GetProperty("value").GetInt64();
                uint? dataId = element.TryGetProperty("dataId", out var dataIdEl) && dataIdEl.ValueKind != JsonValueKind.Null ? dataIdEl.GetUInt32() : null;
                uint? bnpcNameId = element.TryGetProperty("bnpcNameId", out var bnpcEl) && bnpcEl.ValueKind != JsonValueKind.Null ? bnpcEl.GetUInt32() : null;
                var bossOnly = element.TryGetProperty("bossOnly", out var bossEl) && bossEl.ValueKind == JsonValueKind.True;
                return new TimelineEntityCondition(fact, op, value, dataId, bnpcNameId, bossOnly);
            }
            // 职业无关的量谱条件：`fact` 直接就是包要的字段名，不在宿主侧枚举化——加一个职业不需要改宿主。
            case "bardGauge":
            case "jobGauge": return new TimelineJobGaugeCondition(element.GetProperty("fact").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "action": return new TimelineActionCondition(new ActionCatalogKey(element.GetProperty("actionKey").GetString()!), Enum.Parse<TimelineActionFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "sourceStatus":
            case "statusByDataId":
            {
                var statusId = element.GetProperty("statusId").GetUInt32();
                var targetScope = ParseStatusTargetScope(element.TryGetProperty("targetScope", out var scopeEl) ? scopeEl.GetString() : null);
                uint? targetDataId = element.TryGetProperty("targetDataId", out var targetDataIdEl) && targetDataIdEl.ValueKind != JsonValueKind.Null ? targetDataIdEl.GetUInt32() : null;
                var targetObjectId = element.TryGetProperty("targetObjectId", out var targetObjEl) && targetObjEl.ValueKind != JsonValueKind.Null ? targetObjEl.GetUInt64() : 0UL;
                ulong? sourceObjectId = element.TryGetProperty("sourceObjectId", out var source) && source.ValueKind != JsonValueKind.Null ? source.GetUInt64() : null;
                long? minimumRemainingMs = element.TryGetProperty("minimumRemainingMs", out var minimum) && minimum.ValueKind != JsonValueKind.Null ? minimum.GetInt64() : null;
                return new TimelineSourceStatusCondition(statusId, targetObjectId, sourceObjectId, minimumRemainingMs, targetScope, targetDataId);
            }
            case "target": return new TimelineTargetCondition(Enum.Parse<TimelineTargetFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64(), element.GetUInt64OrDefault("objectId", 0));
            case "event":
            {
                var eventKind = element.GetProperty("eventKind").GetByte();
                uint? dataId = element.TryGetProperty("dataId", out var dataIdEl) && dataIdEl.ValueKind != JsonValueKind.Null ? dataIdEl.GetUInt32() : null;
                ulong? objectId = element.TryGetProperty("objectId", out var objectIdEl) && objectIdEl.ValueKind != JsonValueKind.Null ? objectIdEl.GetUInt64() : null;
                ulong? targetObjectId = element.TryGetProperty("targetObjectId", out var targetObjectIdEl) && targetObjectIdEl.ValueKind != JsonValueKind.Null ? targetObjectIdEl.GetUInt64() : null;
                bool? rejected = element.TryGetProperty("rejected", out var rejectedEl) && rejectedEl.ValueKind != JsonValueKind.Null ? rejectedEl.GetBoolean() : null;
                uint? actorDataId = element.TryGetProperty("actorDataId", out var actorDataIdEl) && actorDataIdEl.ValueKind != JsonValueKind.Null ? actorDataIdEl.GetUInt32() : null;
                return new TimelineEventCondition(eventKind, dataId, objectId, targetObjectId, rejected, actorDataId);
            }
            case "fact": return new TimelineFactCondition(element.GetProperty("name").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
            case "variable": return new TimelineVariableCondition(element.GetProperty("name").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
            case "script":
            {
                var entry = element.GetProperty("entry").GetString();
                if (string.IsNullOrWhiteSpace(entry))
                    throw new FormatException("Script condition entry must be a non-empty string.");
                return new TimelineScriptCondition(entry);
            }
            default: throw new FormatException($"Unknown condition kind '{kind}'.");
        }
    }

    private static TimelineStatusTargetScope ParseStatusTargetScope(string? scope) => scope switch
    {
        null => TimelineStatusTargetScope.ExplicitObjectId,
        "player" => TimelineStatusTargetScope.Player,
        "currentTarget" => TimelineStatusTargetScope.CurrentTarget,
        "boss" => TimelineStatusTargetScope.Boss,
        "anyParty" => TimelineStatusTargetScope.AnyParty,
        _ => throw new FormatException($"Unknown status targetScope '{scope}'."),
    };

    private static TimelineCondition[] ParseConditionList(JsonElement element)
    {
        var conditions = new TimelineCondition[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
            conditions[index++] = ParseCondition(item);
        return conditions;
    }

    internal static string[] ParseScriptPaths(JsonElement element, string origin)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: scripts must be an array.");

        var list = new List<string>(element.GetArrayLength());
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String
                || item.GetString() is not { } rawPath
                || !TimelineDocumentValidator.TryValidateRelativeScriptPath(rawPath, out var normalized, out var reason))
            {
                throw new FormatException($"{origin}: invalid scripts entry: must be a valid relative .cs path without '..' traversal.");
            }

            if (!seen.Add(normalized))
                throw new FormatException($"{origin}: duplicate scripts entry '{rawPath}'.");

            list.Add(normalized);
        }

        return list.ToArray();
    }

    internal static TimelineValue ParseValue(JsonElement element, TimelineValueKind expectedKind)
    {
        return expectedKind switch
        {
            TimelineValueKind.Bool => TimelineValue.FromBool(element.GetBoolean()),
            TimelineValueKind.Int64 => TimelineValue.FromInt64(element.GetInt64()),
            TimelineValueKind.FiniteDouble => TimelineValue.FromFiniteDouble(element.GetDouble()),
            TimelineValueKind.Utf8String => TimelineValue.FromUtf8String(element.GetString()!),
            TimelineValueKind.DurationMs => TimelineValue.FromDurationMs(element.GetInt64()),
            _ => throw new FormatException($"Value kind '{expectedKind}' is not supported in external JSON.")
        };
    }

    private static void EnsureOnlyProperties(JsonElement element, IReadOnlyList<string> allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new FormatException($"Unknown top-level field '{property.Name}'.");
        }
    }

    private static string GetStringOrDefault(this JsonElement element, string name, string defaultValue)
        => element.TryGetProperty(name, out var property) ? property.GetString()! : defaultValue;

    private static int GetInt32OrDefault(this JsonElement element, string name, int defaultValue)
        => element.TryGetProperty(name, out var property) ? property.GetInt32() : defaultValue;

    private static ulong GetUInt64OrDefault(this JsonElement element, string name, ulong defaultValue)
        => element.TryGetProperty(name, out var property) ? property.GetUInt64() : defaultValue;
}
