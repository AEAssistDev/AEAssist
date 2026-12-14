using System.Buffers;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 外部时间轴、副本轴与职业应对轴 JSON（schema v4）的共享结构校验器。
/// 仅依赖纯 BCL <see cref="System.Text.Json"/>，零宿主 Core 依赖，供宿主与离线校验工具共享唯一真相：
/// 版本号、顶层字段白名单、<c>acrId</c> 约束、变量/条件/动作值类型（含 <c>phase</c> / <c>entity</c> /
/// <c>statusByDataId</c> / <c>jobGauge</c>）、职业下沉计划、<c>schedule</c> 段语义，
/// 以及策略树中 <c>scope</c> / <c>confirmed</c> 的可满足形状（确认必须在作用域内紧跟目标 action；
/// <c>phaseBound</c> 必须关联带 <c>phaseGraph</c> 的副本轴）。
/// </summary>
public static class TimelineDocumentValidator
{
    private static readonly SearchValues<char> InvalidPathChars = SearchValues.Create(Path.GetInvalidPathChars());

    /// <summary>唯一支持的统一时间轴文档 schema 版本。</summary>
    public const int SupportedSchemaVersion = 4;

    /// <summary>触发器树允许的最大嵌套深度。</summary>
    public const int MaxNestingDepth = 64;

    /// <summary>单个循环节点允许的最大重复次数（0 表示无限循环）。</summary>
    public const int MaxLoopTimes = 1024;

    /// <summary>单个延迟节点允许的最大毫秒数（1 小时）。</summary>
    public const long MaxDelayMs = 3_600_000;

    /// <summary>宿主外部职业/统一时间轴允许的顶层字段白名单。</summary>
    public static readonly IReadOnlyList<string> HostTopLevelProperties =
    [
        "schemaVersion",
        "kind",
        "acrId",
        "id",
        "title",
        "encounterId",
        "encounterHash",
        "burstPlan",
        "mitigationPlan",
        "jobResponse",
        "rules",
        "root",
        "variables",
        "scripts",
        "schedule",
        "evidence",
        "unresolved",
    ];

    /// <summary>纯副本轴（encounter）文档允许的顶层字段白名单。</summary>
    private static readonly IReadOnlyList<string> EncounterDocumentTopLevelProperties =
    [
        "schemaVersion",
        "kind",
        "id",
        "title",
        "territoryId",
        "contentId",
        "encounter",
        "zone",
        "patch",
        "layout",
        "schedule",
        "evidence",
        "unresolved",
    ];

    private static readonly string[] DocumentKinds = ["encounter", "job"];
    private static readonly string[] ParallelModes = ["WaitAll", "FirstWins"];
    private static readonly string[] TruthValues = ["False", "True", "Unknown"];
    private static readonly string[] CompareOperators =
        ["Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual"];
    private static readonly string[] EqualityOperators = ["Equal", "NotEqual"];
    private static readonly string[] ValueKinds =
        ["Bool", "Int64", "FiniteDouble", "Utf8String", "DurationMs"];
    private static readonly string[] BaseFacts =
        ["SampledAtMs", "TerritoryId", "RuntimeSessionId", "PlayerCurrentHp", "PlayerMaxHp"];
    private static readonly string[] EncounterFacts =
        ["InCombat", "CombatElapsedMs", "CountdownRemainingMs", "TerritoryId", "ContentId", "IsPvp", "IsHighEndDuty", "IsLevelSynced"];
    private static readonly string[] ActionFacts =
        ["Available", "Unlocked", "Usable", "CooldownRemainingMs", "Charges", "ResolvedId"];
    private static readonly string[] TargetFacts =
        ["CurrentTargetExists", "EntityExists", "HostileCount", "PartyCount"];
    private static readonly string[] PhaseFacts =
        ["PhaseId", "PhaseElapsedMs"];
    private static readonly string[] EntityFacts =
        ["Exists", "HpPercent", "HpPermille", "IsTargetable", "IsCasting", "CastActionId", "CastRemainingMs", "Count", "AnyTargetable"];
    private static readonly string[] StatusTargetScopes =
        ["player", "currentTarget", "boss", "anyParty"];
    private static readonly string[] BurstModes =
        ["allowed", "forbidden", "Allowed", "Forbidden"];
    private static readonly string[] RuleRepeatModes =
        ["once", "everyFrame", "cooldown"];

    /// <summary>
    /// 校验一段外部时间轴或副本轴 JSON 文本；语法或结构非法统一抛 <see cref="FormatException"/>。
    /// </summary>
    /// <param name="json">JSON 原文。</param>
    /// <param name="origin">诊断信息中的来源标识（文件路径或 `&lt;inline&gt;`）。</param>
    /// <param name="requireAcrId">
    /// 是否强制要求顶层 <c>acrId</c> 且使用宿主职业/统一时间轴顶层字段白名单（宿主单文件加载传 true；
    /// 离线校验工具同时兼容纯副本轴，传 false）。
    /// </param>
    /// <param name="encounterHasPhaseGraph">
    /// 配套副本轴是否提供 <c>phaseGraph</c>；未显式提供时才由文档内联 <c>schedule</c> 推断。
    /// <see langword="null"/> 表示调用方无法判定（独立职业轴尚未解析配套副本轴），此时不因 <c>phaseBound</c> 拒绝。
    /// </param>
    public static void Validate(
        string json,
        string origin = "<inline>",
        bool requireAcrId = false,
        bool? encounterHasPhaseGraph = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(origin);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"{origin}: invalid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            Validate(document.RootElement, origin, requireAcrId, encounterHasPhaseGraph);
        }
    }

    /// <summary>
    /// 校验已解析的根 <see cref="JsonElement"/>；任何不合法之处均抛 <see cref="FormatException"/>。
    /// </summary>
    /// <param name="root">已解析的根元素。</param>
    /// <param name="origin">诊断信息中的来源标识（文件路径或 <c>&lt;inline&gt;</c>）。</param>
    /// <param name="requireAcrId">
    /// 是否强制要求顶层 <c>acrId</c> 且使用宿主职业/统一时间轴顶层字段白名单。
    /// </param>
    /// <param name="encounterHasPhaseGraph">
    /// 配套副本轴是否提供 <c>phaseGraph</c>；未显式提供时才由文档内联 <c>schedule</c> 推断。
    /// <see langword="null"/> 表示调用方无法判定，此时不因 <c>phaseBound</c> 拒绝。
    /// </param>
    public static void Validate(
        JsonElement root,
        string origin = "<inline>",
        bool requireAcrId = false,
        bool? encounterHasPhaseGraph = null)
    {
        ArgumentNullException.ThrowIfNull(origin);

        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: top-level value must be a JSON object.");

        if (!root.TryGetProperty("schemaVersion", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out var schemaVersion))
        {
            throw new FormatException($"{origin}: schemaVersion is required and must be an integer.");
        }

        if (schemaVersion != SupportedSchemaVersion)
        {
            throw new FormatException(
                $"{origin}: unsupported schemaVersion {schemaVersion} (expected {SupportedSchemaVersion}).");
        }

        string? docKind = null;
        if (root.TryGetProperty("kind", out var kindElement))
        {
            if (kindElement.ValueKind != JsonValueKind.String
                || kindElement.GetString() is not { Length: > 0 } parsedKind
                || !Contains(DocumentKinds, parsedKind))
            {
                throw new FormatException($"{origin}: kind must be 'encounter' or 'job'.");
            }
            docKind = parsedKind;
        }

        var hasAcrId = root.TryGetProperty("acrId", out _);
        var hasRoot = root.TryGetProperty("root", out var rootNode);
        var hasSchedule = root.TryGetProperty("schedule", out var scheduleElement);
        var hasBurstPlan = root.TryGetProperty("burstPlan", out var burstPlanElement);
        var hasMitigationPlan = root.TryGetProperty("mitigationPlan", out var mitigationPlanElement);
        var hasJobResponse = root.TryGetProperty("jobResponse", out var jobResponseElement);
        var hasRules = root.TryGetProperty("rules", out var rulesElement);
        var hasScripts = root.TryGetProperty("scripts", out var scriptsElement);

        // 只有调度段自带 phaseGraph 才能证明阶段绑定可用；其余情形交给调用方声明，未知时不额外拒绝。
        var phaseGraphAvailable = encounterHasPhaseGraph;
        if (phaseGraphAvailable is null && hasSchedule)
            phaseGraphAvailable = HasPhaseGraph(scheduleElement);

        var isJobDocument = docKind == "job"
            || (docKind is null && (hasAcrId || hasRoot || hasBurstPlan || hasMitigationPlan || hasJobResponse || hasRules || hasScripts));
        var isEncounterDocument = docKind == "encounter" || (!isJobDocument && hasSchedule);

        if (!isJobDocument && !isEncounterDocument)
            throw new FormatException($"{origin}: top-level root, schedule, or job timeline payload is required.");

        if (isEncounterDocument)
        {
            if (requireAcrId)
            {
                EnsureOnlyProperties(root, origin, HostTopLevelProperties);
                ValidateAcrId(root, origin, required: true);
            }
            else
            {
                EnsureOnlyProperties(root, origin, EncounterDocumentTopLevelProperties);
            }

            if (!hasSchedule)
                throw new FormatException($"{origin}: encounter document requires top-level schedule.");
            TimelineScheduleReader.Read(scheduleElement, origin);
            return;
        }

        EnsureOnlyProperties(root, origin, HostTopLevelProperties);
        ValidateAcrId(root, origin, required: true);

        if (!hasRoot && !hasSchedule && !hasBurstPlan && !hasMitigationPlan && !hasJobResponse && !hasRules && !hasScripts)
            throw new FormatException($"{origin}: job timeline requires root, schedule, or lowering plan sections.");

        if (root.TryGetProperty("variables", out var variablesElement))
            ValidateVariables(variablesElement, origin);

        if (hasSchedule)
            TimelineScheduleReader.Read(scheduleElement, origin);

        if (hasBurstPlan)
            ValidateBurstPlan(burstPlanElement, origin);

        if (hasMitigationPlan)
            ValidateMitigationPlan(mitigationPlanElement, origin);

        if (hasJobResponse && jobResponseElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            throw new FormatException($"{origin}: jobResponse must be an object.");

        if (hasRules)
            ValidateRules(rulesElement, origin);

        if (hasScripts)
            ValidateScripts(scriptsElement, origin);

        if (hasRoot)
            ValidateNode(rootNode, origin, 0, new NodeValidationState(
                InsideScope: false,
                OrderedParent: true,
                PreviousSibling: null,
                EncounterHasPhaseGraph: phaseGraphAvailable));
    }

    private static void ValidateAcrId(JsonElement root, string origin, bool required)
    {
        if (!root.TryGetProperty("acrId", out var acrIdElement))
        {
            if (required)
                throw new FormatException($"{origin}: top-level acrId is required.");
            return;
        }

        if (acrIdElement.ValueKind != JsonValueKind.String
            || acrIdElement.GetString() is not { Length: > 0 } acrId
            || string.IsNullOrWhiteSpace(acrId))
        {
            throw new FormatException($"{origin}: top-level acrId must be a non-empty string.");
        }
    }

    private static void ValidateVariables(JsonElement element, string origin)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: variables must be an array.");

        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: variable entry must be an object.");

            RequireString(item, "name", origin);
            var valueKind = RequireString(item, "kind", origin, ValueKinds);
            if (!item.TryGetProperty("default", out var defaultValue))
                throw new FormatException($"{origin}: variable default is required.");
            ValidateTypedValue(defaultValue, valueKind, "default", origin);
        }
    }

    private static void ValidateBurstPlan(JsonElement element, string origin)
    {
        JsonElement windows;
        if (element.ValueKind == JsonValueKind.Array)
        {
            windows = element;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (!element.TryGetProperty("windows", out windows) || windows.ValueKind != JsonValueKind.Array)
                throw new FormatException($"{origin}: burstPlan.windows must be an array.");
        }
        else
        {
            throw new FormatException($"{origin}: burstPlan must be an array or object.");
        }

        foreach (var entry in windows.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: burstPlan window entry must be an object.");
            RequireInt64(entry, "startMs", origin);
            RequireInt64(entry, "endMs", origin);
            if (entry.TryGetProperty("mode", out _))
                RequireString(entry, "mode", origin, BurstModes);
        }
    }

    private static void ValidateMitigationPlan(JsonElement element, string origin)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: mitigationPlan must be an array.");

        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: mitigationPlan entry must be an object.");

            RequireString(entry, "eventId", origin);
            OptionalInt64(entry, "leadMs", origin);
            OptionalInt64(entry, "offsetMs", origin);

            var hasCommand = entry.TryGetProperty("command", out _);
            var hasSetting = entry.TryGetProperty("setting", out _);
            var hasHotkey = entry.TryGetProperty("hotkey", out _);
            var hasAction = entry.TryGetProperty("action", out var actionElement);
            var hasActions = entry.TryGetProperty("actions", out var actionsElement);

            if (!hasCommand && !hasSetting && !hasHotkey && !hasAction && !hasActions)
                throw new FormatException($"{origin}: mitigationPlan entry requires command, setting, hotkey, action, or actions.");

            if (hasCommand)
                RequireString(entry, "command", origin);
            if (hasSetting)
                RequireString(entry, "setting", origin);
            if (hasHotkey)
                RequireString(entry, "hotkey", origin);
            if (hasAction)
                ValidateActionEntry(actionElement, origin);
            if (hasActions)
                ValidateActions(entry, origin);
        }
    }

    private static void ValidateRules(JsonElement element, string origin)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: rules must be an array.");

        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: rule entry must be an object.");

            var condition = entry.TryGetProperty("when", out var whenEl)
                ? whenEl
                : entry.TryGetProperty("condition", out var condEl)
                    ? condEl
                    : throw new FormatException($"{origin}: rule entry requires 'when' or 'condition'.");
            ValidateCondition(condition, origin, 0);

            if (entry.TryGetProperty("then", out var thenEl))
            {
                if (thenEl.ValueKind != JsonValueKind.Array || thenEl.GetArrayLength() == 0)
                    throw new FormatException($"{origin}: rule 'then' must be a non-empty array.");
                foreach (var act in thenEl.EnumerateArray())
                    ValidateActionEntry(act, origin);
            }
            else
            {
                ValidateActions(entry, origin);
            }

            if (entry.TryGetProperty("repeat", out _))
                RequireString(entry, "repeat", origin, RuleRepeatModes);
            OptionalInt64(entry, "cooldownMs", origin);
        }
    }

    private static void ValidateScripts(JsonElement element, string origin)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: scripts must be an array.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String
                || entry.GetString() is not { } rawPath
                || !TryValidateRelativeScriptPath(rawPath, out var normalized, out var reason))
            {
                var detail = entry.ValueKind == JsonValueKind.String ? entry.GetString() : entry.ValueKind.ToString();
                throw new FormatException($"{origin}: invalid scripts entry '{detail}': must be a valid relative .cs path without '..' traversal.");
            }

            if (!seen.Add(normalized))
                throw new FormatException($"{origin}: duplicate scripts entry '{rawPath}'.");
        }
    }

    /// <summary>
    /// 校验时间轴文档 <c>scripts[]</c> 中的脚本路径：必须是相对路径、以 <c>.cs</c> 结尾且不含 <c>..</c> 越界段。
    /// </summary>
    public static bool TryValidateRelativeScriptPath(string rawPath, out string normalizedPath, out string reason)
    {
        normalizedPath = string.Empty;
        reason = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            reason = "script path cannot be empty";
            return false;
        }

        var trimmed = rawPath.Trim();
        if (trimmed.Contains('\0') || trimmed.AsSpan().ContainsAny(InvalidPathChars))
        {
            reason = "script path contains invalid characters";
            return false;
        }

        if (Path.IsPathRooted(trimmed)
            || trimmed.StartsWith('/')
            || trimmed.StartsWith('\\')
            || trimmed.Contains(':'))
        {
            reason = "script path must be a relative path";
            return false;
        }

        var rawSegments = trimmed.Split(['/', '\\']);
        var cleanSegments = new List<string>(rawSegments.Length);
        for (var i = 0; i < rawSegments.Length; i++)
        {
            var seg = rawSegments[i];
            if (seg.Length == 0 || seg == ".")
            {
                if (i == rawSegments.Length - 1)
                {
                    reason = "script path must point to a .cs file";
                    return false;
                }
                continue;
            }

            if (seg == "..")
            {
                reason = "script path must not contain '..' traversal";
                return false;
            }

            cleanSegments.Add(seg);
        }

        if (cleanSegments.Count == 0)
        {
            reason = "script path cannot be empty";
            return false;
        }

        var joined = string.Join('/', cleanSegments);
        if (!joined.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            reason = "script path must end with .cs";
            return false;
        }

        normalizedPath = joined;
        return true;
    }

    private static void ValidateNode(JsonElement node, string origin, int depth, NodeValidationState state)
    {
        if (depth > MaxNestingDepth)
            throw new FormatException($"{origin}: trigger tree is nested deeper than {MaxNestingDepth} levels.");
        if (node.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: node must be an object.");

        var kind = RequireString(node, "kind", origin);
        switch (kind)
        {
            case "sequence":
                ValidateChildren(node, origin, depth, state, ordered: true);
                break;

            case "parallel":
                ValidateChildren(node, origin, depth, state, ordered: false);
                if (node.TryGetProperty("mode", out var modeElement))
                {
                    if (modeElement.ValueKind != JsonValueKind.String
                        || modeElement.GetString() is not { } mode
                        || !Contains(ParallelModes, mode))
                    {
                        throw new FormatException($"{origin}: parallel mode must be WaitAll or FirstWins.");
                    }
                }
                break;

            case "loop":
                if (!node.TryGetProperty("times", out var timesElement)
                    || timesElement.ValueKind != JsonValueKind.Number
                    || !timesElement.TryGetInt32(out var times))
                {
                    throw new FormatException($"{origin}: loop times is required and must be an integer.");
                }

                if (times is < 0 or > MaxLoopTimes)
                    throw new FormatException($"{origin}: loop times must be 0..{MaxLoopTimes}.");
                ValidateChildren(node, origin, depth, state, ordered: true);
                if (times == 0 && !HasBlockingNode(node))
                    throw new FormatException($"{origin}: an infinite loop needs at least one wait or delay.");
                break;

            case "scope":
                EnsureOnlyProperties(node, origin, ["kind", "timeoutMs", "holdBurst", "phaseBound", "children"]);
                RequireInt64(node, "timeoutMs", origin);
                if (node.GetProperty("timeoutMs").GetInt64() is <= 0 or > MaxDelayMs)
                    throw new FormatException($"{origin}: scope timeoutMs must be 1..{MaxDelayMs}.");
                OptionalBoolean(node, "holdBurst", origin);
                OptionalBoolean(node, "phaseBound", origin);
                if (node.TryGetProperty("phaseBound", out var phaseBoundElement)
                    && phaseBoundElement.ValueKind == JsonValueKind.True
                    && state.EncounterHasPhaseGraph is false)
                {
                    throw new FormatException(
                        $"{origin}: scope phaseBound requires a companion encounter timeline with a phaseGraph.");
                }
                ValidateChildren(node, origin, depth, state with { InsideScope = true }, ordered: true);
                break;

            case "confirmed":
                EnsureOnlyProperties(node, origin, ["kind", "actionKey"]);
                RequireNonBlankString(node, "actionKey", origin);
                if (!state.InsideScope)
                    throw new FormatException($"{origin}: confirmed node must be inside a scope node.");
                if (!state.OrderedParent)
                    throw new FormatException(
                        $"{origin}: confirmed node must follow its target action in an ordered branch, not in a parallel node.");
                if (state.PreviousSibling is not { } previousSibling || !IsCommandActionNode(previousSibling))
                {
                    throw new FormatException(
                        $"{origin}: confirmed node must immediately follow the action node that dispatches its command.");
                }
                break;

            case "wait":
                if (!node.TryGetProperty("condition", out var condition))
                    throw new FormatException($"{origin}: wait condition is required.");
                ValidateCondition(condition, origin, depth + 1);
                break;

            case "delay":
                if (!node.TryGetProperty("durationMs", out var durationElement)
                    || durationElement.ValueKind != JsonValueKind.Number
                    || !durationElement.TryGetInt64(out var durationMs))
                {
                    throw new FormatException($"{origin}: delay durationMs is required and must be an integer.");
                }

                if (durationMs is < 0 or > MaxDelayMs)
                    throw new FormatException($"{origin}: delay durationMs must be 0..{MaxDelayMs}.");
                break;

            case "action":
                ValidateActions(node, origin);
                break;

            default:
                throw new FormatException($"{origin}: unknown node kind '{kind}'.");
        }
    }

    private static void ValidateChildren(
        JsonElement node,
        string origin,
        int depth,
        NodeValidationState state,
        bool ordered)
    {
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: node children must be an array.");
        if (children.GetArrayLength() == 0)
            throw new FormatException($"{origin}: node children must not be empty.");
        JsonElement? previousSibling = null;
        foreach (var child in children.EnumerateArray())
        {
            ValidateNode(child, origin, depth + 1, state with
            {
                OrderedParent = ordered,
                PreviousSibling = previousSibling,
            });
            previousSibling = child;
        }
    }

    // `confirmed` 的因果关系只能来自同一作用域内紧邻的命令动作，其他位置无法证明确认属于哪次尝试。
    private static bool IsCommandActionNode(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("kind", out var kindElement)
            || kindElement.ValueKind != JsonValueKind.String
            || kindElement.GetString() != "action"
            || !node.TryGetProperty("actions", out var actions)
            || actions.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var action in actions.EnumerateArray())
        {
            if (action.ValueKind == JsonValueKind.Object
                && action.TryGetProperty("kind", out var actionKindElement)
                && actionKindElement.ValueKind == JsonValueKind.String
                && actionKindElement.GetString() == "command")
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasPhaseGraph(JsonElement schedule) =>
        schedule.ValueKind == JsonValueKind.Object
        && schedule.TryGetProperty("phaseGraph", out var phaseGraph)
        && phaseGraph.ValueKind == JsonValueKind.Object;

    private static bool HasBlockingNode(JsonElement node)
    {
        if (node.TryGetProperty("kind", out var kindElement)
            && kindElement.ValueKind == JsonValueKind.String
            && kindElement.GetString() is "wait" or "delay" or "confirmed")
        {
            return true;
        }

        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var child in children.EnumerateArray())
        {
            if (HasBlockingNode(child))
                return true;
        }

        return false;
    }

    private static void ValidateCondition(JsonElement condition, string origin, int depth)
    {
        if (depth > MaxNestingDepth)
            throw new FormatException($"{origin}: condition is nested deeper than {MaxNestingDepth} levels.");
        if (condition.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: condition must be an object.");

        var kind = RequireString(condition, "kind", origin);
        switch (kind)
        {
            case "constant":
                RequireString(condition, "value", origin, TruthValues);
                break;

            case "not":
                if (!condition.TryGetProperty("operand", out var operand))
                    throw new FormatException($"{origin}: not operand is required.");
                ValidateCondition(operand, origin, depth + 1);
                break;

            case "all":
            case "any":
                if (!condition.TryGetProperty("operands", out var operands)
                    || operands.ValueKind != JsonValueKind.Array
                    || operands.GetArrayLength() == 0)
                {
                    throw new FormatException($"{origin}: {kind} operands must be a non-empty array.");
                }

                foreach (var entry in operands.EnumerateArray())
                    ValidateCondition(entry, origin, depth + 1);
                break;

            case "compare":
                RequireString(condition, "fact", origin, BaseFacts);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                break;

            case "encounter":
                RequireString(condition, "fact", origin, EncounterFacts);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                break;

            case "phase":
            {
                var fact = RequireString(condition, "fact", origin, PhaseFacts);
                if (fact == "PhaseId")
                {
                    RequireString(condition, "op", origin, EqualityOperators);
                    RequireString(condition, "value", origin);
                }
                else
                {
                    RequireString(condition, "op", origin, CompareOperators);
                    RequireInt64(condition, "value", origin);
                }
                break;
            }

            case "entity":
            {
                RequireString(condition, "fact", origin, EntityFacts);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                OptionalUInt32(condition, "dataId", origin);
                OptionalUInt32(condition, "bnpcNameId", origin);
                OptionalBoolean(condition, "bossOnly", origin);

                var hasDataId = condition.TryGetProperty("dataId", out var dataIdEl) && dataIdEl.TryGetUInt32(out var dId) && dId > 0;
                var hasBnpc = condition.TryGetProperty("bnpcNameId", out var bnpcEl) && bnpcEl.TryGetUInt32(out var bId) && bId > 0;
                var hasBoss = condition.TryGetProperty("bossOnly", out var bossEl) && bossEl.ValueKind == JsonValueKind.True;
                if (!hasDataId && !hasBnpc && !hasBoss)
                    throw new FormatException($"{origin}: entity condition requires dataId, bnpcNameId, or bossOnly=true.");
                break;
            }

            // 职业无关的量谱条件：`fact` 为职业定义解释的不透明字段名；历史 `bardGauge` 与 `jobGauge` 同口径。
            case "bardGauge":
            case "jobGauge":
                RequireString(condition, "fact", origin);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                break;

            case "action":
                RequireString(condition, "actionKey", origin);
                RequireString(condition, "fact", origin, ActionFacts);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                break;

            case "sourceStatus":
            case "statusByDataId":
            {
                RequireUInt32(condition, "statusId", origin);
                var hasScope = condition.TryGetProperty("targetScope", out _);
                var hasDataId = condition.TryGetProperty("targetDataId", out _);
                if (hasScope)
                    RequireString(condition, "targetScope", origin, StatusTargetScopes);
                if (hasDataId)
                    RequireUInt32(condition, "targetDataId", origin);

                if (hasScope || hasDataId)
                    OptionalUInt64(condition, "targetObjectId", origin);
                else
                    RequireUInt64(condition, "targetObjectId", origin);

                OptionalUInt64(condition, "sourceObjectId", origin);
                OptionalNonNegativeInt64(condition, "minimumRemainingMs", origin);
                break;
            }

            case "target":
                RequireString(condition, "fact", origin, TargetFacts);
                RequireString(condition, "op", origin, CompareOperators);
                RequireInt64(condition, "value", origin);
                OptionalUInt64(condition, "objectId", origin);
                break;

            case "event":
                // 与宿主 TimelineJsonReader 唯一口径一致：eventKind 是 CombatEventKind 的原始 byte 值。
                RequireByte(condition, "eventKind", origin);
                OptionalUInt32(condition, "dataId", origin);
                OptionalUInt32(condition, "actorDataId", origin);
                OptionalUInt64(condition, "objectId", origin);
                OptionalUInt64(condition, "targetObjectId", origin);
                OptionalBoolean(condition, "rejected", origin);
                break;

            case "variable":
            case "fact":
                RequireString(condition, "name", origin);
                RequireString(condition, "op", origin, CompareOperators);
                ValidateOptionalValueKindAndValue(condition, origin);
                break;

            case "script":
                RequireNonBlankString(condition, "entry", origin);
                break;

            default:
                throw new FormatException($"{origin}: unknown condition kind '{kind}'.");
        }
    }

    private static void ValidateActions(JsonElement node, string origin)
    {
        if (!node.TryGetProperty("actions", out var actions)
            || actions.ValueKind != JsonValueKind.Array
            || actions.GetArrayLength() == 0)
        {
            throw new FormatException($"{origin}: action actions must be a non-empty array.");
        }

        foreach (var action in actions.EnumerateArray())
            ValidateActionEntry(action, origin);
    }

    private static void ValidateActionEntry(JsonElement action, string origin)
    {
        if (action.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: action entry must be an object.");

        var kind = RequireString(action, "kind", origin);
        switch (kind)
        {
            case "setting":
                RequireString(action, "mutationKey", origin);
                break;
            case "command":
                RequireString(action, "name", origin);
                break;
            case "hotkey":
                RequireString(action, "hotkeyKey", origin);
                break;
            case "variable":
                RequireString(action, "name", origin);
                ValidateOptionalValueKindAndValue(action, origin);
                break;
            case "script":
                RequireNonBlankString(action, "entry", origin);
                break;
            default:
                throw new FormatException($"{origin}: unknown action kind '{kind}'.");
        }
    }

    private static void ValidateOptionalValueKindAndValue(JsonElement element, string origin)
    {
        var valueKind = "Bool";
        if (element.TryGetProperty("valueKind", out var kindElement))
        {
            if (kindElement.ValueKind != JsonValueKind.String
                || kindElement.GetString() is not { Length: > 0 } parsedKind
                || !Contains(ValueKinds, parsedKind))
            {
                throw new FormatException($"{origin}: valueKind must be one of {string.Join('/', ValueKinds)}.");
            }

            valueKind = parsedKind;
        }

        if (!element.TryGetProperty("value", out var valueElement))
            throw new FormatException($"{origin}: value is required.");
        ValidateTypedValue(valueElement, valueKind, "value", origin);
    }

    private static void ValidateTypedValue(JsonElement element, string valueKind, string fieldName, string origin)
    {
        switch (valueKind)
        {
            case "Bool":
                if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new FormatException($"{origin}: {fieldName} must be a boolean for valueKind Bool.");
                break;

            case "Int64":
                if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out _))
                    throw new FormatException($"{origin}: {fieldName} must be an int64 for valueKind Int64.");
                break;

            case "FiniteDouble":
                if (element.ValueKind != JsonValueKind.Number
                    || !element.TryGetDouble(out var number)
                    || !double.IsFinite(number))
                {
                    throw new FormatException($"{origin}: {fieldName} must be a finite number for valueKind FiniteDouble.");
                }
                break;

            case "Utf8String":
                if (element.ValueKind != JsonValueKind.String)
                    throw new FormatException($"{origin}: {fieldName} must be a string for valueKind Utf8String.");
                break;

            case "DurationMs":
                if (element.ValueKind != JsonValueKind.Number
                    || !element.TryGetInt64(out var durationMs)
                    || durationMs < 0)
                {
                    throw new FormatException($"{origin}: {fieldName} must be a non-negative integer for valueKind DurationMs.");
                }
                break;

            default:
                throw new FormatException($"{origin}: unsupported valueKind '{valueKind}'.");
        }
    }

    private static void EnsureOnlyProperties(JsonElement element, string origin, IReadOnlyList<string> allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            var known = false;
            for (var index = 0; index < allowed.Count; index++)
            {
                if (string.Equals(allowed[index], property.Name, StringComparison.Ordinal))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
                throw new FormatException($"{origin}: unknown top-level field '{property.Name}'.");
        }
    }

    private static string RequireString(JsonElement element, string name, string origin, params string[] allowed)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String
            || value.GetString() is not { Length: > 0 } text)
        {
            throw new FormatException($"{origin}: {name} is required.");
        }

        if (allowed.Length > 0 && !Contains(allowed, text))
            throw new FormatException($"{origin}: {name} '{text}' is not one of {string.Join('/', allowed)}.");

        return text;
    }

    private static string RequireNonBlankString(JsonElement element, string name, string origin)
    {
        var text = RequireString(element, name, origin);
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException($"{origin}: {name} must not be blank.");
        return text;
    }

    private static void RequireByte(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetByte(out _))
        {
            throw new FormatException($"{origin}: {name} must be a byte (0..255).");
        }
    }

    private static void RequireUInt32(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetUInt32(out _))
        {
            throw new FormatException($"{origin}: {name} must be an unsigned 32-bit integer.");
        }
    }

    private static void RequireUInt64(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetUInt64(out _))
        {
            throw new FormatException($"{origin}: {name} must be an unsigned 64-bit integer.");
        }
    }

    private static void RequireInt64(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out _))
        {
            throw new FormatException($"{origin}: {name} must be an integer.");
        }
    }

    private static void OptionalUInt32(JsonElement element, string name, string origin)
    {
        if (element.TryGetProperty(name, out var value)
            && (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt32(out _)))
        {
            throw new FormatException($"{origin}: {name} must be an unsigned 32-bit integer.");
        }
    }

    private static void OptionalUInt64(JsonElement element, string name, string origin)
    {
        if (element.TryGetProperty(name, out var value)
            && (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt64(out _)))
        {
            throw new FormatException($"{origin}: {name} must be an unsigned 64-bit integer.");
        }
    }

    private static void OptionalInt64(JsonElement element, string name, string origin)
    {
        if (element.TryGetProperty(name, out var value)
            && (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out _)))
        {
            throw new FormatException($"{origin}: {name} must be an integer.");
        }
    }

    private static void OptionalNonNegativeInt64(JsonElement element, string name, string origin)
    {
        if (element.TryGetProperty(name, out var value)
            && (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result) || result < 0))
        {
            throw new FormatException($"{origin}: {name} must be a non-negative integer.");
        }
    }

    private static void OptionalBoolean(JsonElement element, string name, string origin)
    {
        if (element.TryGetProperty(name, out var value)
            && value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new FormatException($"{origin}: {name} must be a boolean.");
        }
    }

    /// <summary>节点树校验时沿父子链传递的形状上下文：是否在作用域内、父节点是否按序执行、前一个兄弟节点与阶段图可用性。</summary>
    private readonly record struct NodeValidationState(
        bool InsideScope,
        bool OrderedParent,
        JsonElement? PreviousSibling,
        bool? EncounterHasPhaseGraph);

    private static bool Contains(string[] values, string target)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (string.Equals(values[index], target, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
