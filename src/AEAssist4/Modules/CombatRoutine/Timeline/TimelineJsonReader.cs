using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 把外部 timeline JSON 解析成 <see cref="TimelinePublication"/> 纯值。
/// 每个对象用 "kind" 字段区分子类型——**认不出的 kind 直接抛**，到加载层就变成整份 timeline 被拒。
/// 格式参考见 <c>docs/combat-routine-timeline-format.md</c>。
/// </summary>
internal static class TimelineJsonReader
{
    /// <summary>
    /// 支持的 schema 版本。v2 起顶层是统一文档：`root`（触发器树）与 `schedule`（环境数据）
    /// 至少一个；旧 schema 3 与 schema 1 直接拒——不做兼容层，两套模型并存才是最大的理解成本。
    /// </summary>
    public const int SupportedSchemaVersion = 3;

    public static TimelinePublication Parse(string json, PackageSessionKey sessionKey)
    {
        try
        {
            return ParseCore(json, sessionKey);
        }
        // JSON 语法合法、但字段写错（枚举拼错 / 字段缺失 / 类型不对）时，System.Text.Json 抛的是
        // ArgumentException、KeyNotFoundException、InvalidOperationException 这一族，不是 FormatException。
        // 在这一层统一翻译成 FormatException：调用方只需要认识"这份文件读不了"这一种结局。
        // 不在这里兜底的话，一个拼错的枚举值会从 RunFrame 一路炸到框架线程——而 spec 要求"文件写坏，
        // 记录警告、退回无 timeline、职业循环照常运行"。
        catch (Exception ex) when (IsShapeError(ex))
        {
            throw new FormatException(ex.Message, ex);
        }
    }

    // 只翻译"这份 JSON 写坏了"这一类异常。真出 bug（空引用、下标越界）照旧往上抛，
    // 不能被当成格式错误静默掩盖。候选扫描（`EncounterTimelineLoader.TryReadIdentity`）自己读
    // 顶层字段，也要用同一份名单，免得两处的口径漂开。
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
        EnsureOnlyProperties(root, "schemaVersion", "acrId", "id", "title", "root", "schedule", "variables", "evidence", "unresolved");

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
        return new TimelinePublication(sessionKey, node, variables, schedule);
    }

    private static TimelineNode ParseNode(JsonElement element)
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

    private static TimelineVariableDefinition[] ParseVariables(JsonElement element)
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

    private static TimelineTriggerAction[] ParseActions(JsonElement element)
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
            // "plan" 没有对应 action 了：外部数据不得命名 plan，只能写偏好（setting）让 ACR 自己决定。
            // 旧文件里的 plan action 走 default 分支被拒，诊断里会看到 "Unknown action kind 'plan'"。
            case "command": return new NamedCommandInvocationAction(element.GetProperty("name").GetString()!);
            case "hotkey": return new HotkeyInvocationAction(element.GetProperty("hotkeyKey").GetString()!);
            case "variable": return new TimelineVariableMutationAction(element.GetProperty("name").GetString()!, ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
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
            case "bardGauge": return new TimelineBardGaugeCondition(Enum.Parse<TimelineBardGaugeFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            // 职业无关的量谱条件：`fact` 直接就是包要的字段名，不在宿主侧枚举化——加一个职业不需要改宿主。
            case "jobGauge": return new TimelineJobGaugeCondition(element.GetProperty("fact").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "action": return new TimelineActionCondition(new ActionCatalogKey(element.GetProperty("actionKey").GetString()!), Enum.Parse<TimelineActionFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64());
            case "sourceStatus": return new TimelineSourceStatusCondition(element.GetProperty("statusId").GetUInt32(), element.GetProperty("targetObjectId").GetUInt64(), element.TryGetProperty("sourceObjectId", out var source) ? source.GetUInt64() : null, element.TryGetProperty("minimumRemainingMs", out var minimum) ? minimum.GetInt64() : null);
            case "target": return new TimelineTargetCondition(Enum.Parse<TimelineTargetFact>(element.GetProperty("fact").GetString()!), Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), element.GetProperty("value").GetInt64(), element.GetUInt64OrDefault("objectId", 0));
            case "event": return new TimelineEventCondition(element.GetProperty("eventKind").GetByte(), element.TryGetProperty("dataId", out var dataId) ? dataId.GetUInt32() : null, element.TryGetProperty("objectId", out var objectId) ? objectId.GetUInt64() : null, element.TryGetProperty("targetObjectId", out var targetObjectId) ? targetObjectId.GetUInt64() : null, element.TryGetProperty("rejected", out var rejected) ? rejected.GetBoolean() : null);
            case "fact": return new TimelineFactCondition(element.GetProperty("name").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
            case "variable": return new TimelineVariableCondition(element.GetProperty("name").GetString()!, Enum.Parse<TimelineCompareOperator>(element.GetProperty("op").GetString()!), ParseValue(element.GetProperty("value"), Enum.Parse<TimelineValueKind>(element.GetStringOrDefault("valueKind", "Bool"))));
            default: throw new FormatException($"Unknown condition kind '{kind}'.");
        }
    }

    private static TimelineCondition[] ParseConditionList(JsonElement element)
    {
        var conditions = new TimelineCondition[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
            conditions[index++] = ParseCondition(item);
        return conditions;
    }

    private static TimelineValue ParseValue(JsonElement element, TimelineValueKind expectedKind)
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

    private static void EnsureOnlyProperties(JsonElement element, params string[] allowed)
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
