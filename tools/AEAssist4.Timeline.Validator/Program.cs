using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator;

/// <summary>
/// 时间轴 JSON 的离线合法性校验：结构、字段取值与 schedule 语义。
/// 它不解析触发器树的运行语义，也不校验 action/mutation/command/hotkey 是否属于某个 rotation。
/// </summary>
internal static class Program
{
    private const int SupportedSchemaVersion = 2;

    private static int Main(string[] args)
    {
        var files = CollectFiles(args);
        if (files.Count == 0)
        {
            Console.Error.WriteLine("usage: AEAssist4.Timeline.Validator --file <timeline.json> [--file ...] [--dir <folder>]");
            return 2;
        }

        var failed = 0;
        foreach (var file in files)
        {
            try
            {
                ValidateFile(file);
                Console.WriteLine($"OK   {file}");
            }
            catch (Exception exception) when (exception is FormatException or InvalidDataException or IOException)
            {
                failed++;
                Console.WriteLine($"FAIL {file}: {exception.Message}");
            }
        }

        Console.WriteLine($"{files.Count - failed}/{files.Count} valid");
        return failed == 0 ? 0 : 1;
    }

    private static List<string> CollectFiles(string[] args)
    {
        var files = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is not ("--file" or "--dir") || index + 1 >= args.Length)
                continue;
            var value = args[++index];
            if (argument == "--file")
            {
                files.Add(value);
                continue;
            }

            if (!Directory.Exists(value))
                throw new InvalidDataException($"directory not found: {value}");
            files.AddRange(Directory.EnumerateFiles(value, "*.json", SearchOption.AllDirectories));
        }

        return files;
    }

    private static void ValidateFile(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"file not found: {path}");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("top-level value must be an object");

        var schemaVersion = root.TryGetProperty("schemaVersion", out var versionElement) && versionElement.TryGetInt32(out var version)
            ? version
            : throw new FormatException("schemaVersion is required and must be an integer");
        if (schemaVersion != SupportedSchemaVersion)
            throw new FormatException($"unsupported schemaVersion {schemaVersion} (expected {SupportedSchemaVersion})");

        var acrId = root.TryGetProperty("acrId", out var idElement) && idElement.ValueKind == JsonValueKind.String
            ? idElement.GetString()
            : null;

        var hasRoot = root.TryGetProperty("root", out var rootNode);
        var hasSchedule = root.TryGetProperty("schedule", out var schedule);
        if (!hasRoot && !hasSchedule)
            throw new FormatException("root or schedule is required");

        // 触发器文档要声明归属；纯 schedule（模拟器 fight schedule）没有 acrId。
        if (hasRoot && string.IsNullOrWhiteSpace(acrId))
            throw new FormatException("acrId is required when root is present");

        if (hasSchedule)
            TimelineScheduleReader.Read(schedule, path);

        if (hasRoot)
            ValidateNode(rootNode, path, 0);
    }

    private static void ValidateNode(JsonElement node, string origin, int depth)
    {
        if (depth > 64)
            throw new FormatException($"{origin}: trigger tree is nested deeper than 64 levels");
        if (node.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: node must be an object");

        var kind = node.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
            ? kindElement.GetString()
            : throw new FormatException($"{origin}: node kind is required");

        switch (kind)
        {
            case "sequence":
                ValidateChildren(node, origin, depth);
                break;
            case "parallel":
                ValidateChildren(node, origin, depth);
                if (node.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String
                    && mode.GetString() is not ("WaitAll" or "FirstWins"))
                    throw new FormatException($"{origin}: parallel mode must be WaitAll or FirstWins");
                break;
            case "loop":
                var times = node.TryGetProperty("times", out var timesElement) && timesElement.TryGetInt32(out var value)
                    ? value
                    : throw new FormatException($"{origin}: loop times is required");
                if (times is < 0 or > 1024)
                    throw new FormatException($"{origin}: loop times must be 0..1024");
                ValidateChildren(node, origin, depth);
                if (times == 0 && !HasBlockingNode(node))
                    throw new FormatException($"{origin}: an infinite loop needs at least one wait or delay");
                break;
            case "wait":
                if (!node.TryGetProperty("condition", out var condition))
                    throw new FormatException($"{origin}: wait condition is required");
                ValidateCondition(condition, origin);
                break;
            case "delay":
                var duration = node.TryGetProperty("durationMs", out var durationElement) && durationElement.TryGetInt64(out var ms)
                    ? ms
                    : throw new FormatException($"{origin}: delay durationMs is required");
                if (duration is < 0 or > 3_600_000)
                    throw new FormatException($"{origin}: delay durationMs must be 0..3600000");
                break;
            case "action":
                ValidateActions(node, origin);
                break;
            default:
                throw new FormatException($"{origin}: unknown node kind '{kind}'");
        }
    }

    private static void ValidateChildren(JsonElement node, string origin, int depth)
    {
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: node children must be an array");
        if (children.GetArrayLength() == 0)
            throw new FormatException($"{origin}: node children must not be empty");
        foreach (var child in children.EnumerateArray())
            ValidateNode(child, origin, depth + 1);
    }

    private static bool HasBlockingNode(JsonElement node)
    {
        if (node.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
            && kindElement.GetString() is "wait" or "delay")
            return true;

        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var child in children.EnumerateArray())
        {
            if (HasBlockingNode(child))
                return true;
        }

        return false;
    }

    private static void ValidateCondition(JsonElement condition, string origin)
    {
        if (condition.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: condition must be an object");
        var kind = condition.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
            ? kindElement.GetString()
            : throw new FormatException($"{origin}: condition kind is required");

        switch (kind)
        {
            case "constant":
                RequireString(condition, "value", origin, "False", "True", "Unknown");
                break;
            case "not":
                if (!condition.TryGetProperty("operand", out var operand))
                    throw new FormatException($"{origin}: not operand is required");
                ValidateCondition(operand, origin);
                break;
            case "all":
            case "any":
                if (!condition.TryGetProperty("operands", out var operands) || operands.ValueKind != JsonValueKind.Array
                    || operands.GetArrayLength() == 0)
                    throw new FormatException($"{origin}: {kind} operands must be a non-empty array");
                foreach (var entry in operands.EnumerateArray())
                    ValidateCondition(entry, origin);
                break;
            case "compare":
            case "encounter":
            case "bardGauge":
            case "action":
            case "target":
            case "event":
            case "variable":
            case "fact":
            case "sourceStatus":
                ValidateConditionFields(kind, condition, origin);
                break;
            default:
                throw new FormatException($"{origin}: unknown condition kind '{kind}'");
        }
    }

    private static void ValidateConditionFields(string kind, JsonElement condition, string origin)
    {
        switch (kind)
        {
            case "compare":
                RequireString(condition, "fact", origin);
                RequireString(condition, "op", origin, "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual");
                RequireInteger(condition, "value", origin);
                break;
            case "encounter":
            case "bardGauge":
                RequireString(condition, "fact", origin);
                RequireString(condition, "op", origin, "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual");
                RequireInteger(condition, "value", origin);
                break;
            case "action":
                RequireString(condition, "actionKey", origin);
                RequireString(condition, "fact", origin);
                RequireString(condition, "op", origin, "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual");
                RequireInteger(condition, "value", origin);
                break;
            case "target":
                RequireString(condition, "fact", origin);
                RequireString(condition, "op", origin, "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual");
                RequireInteger(condition, "value", origin);
                break;
            case "sourceStatus":
                if (!condition.TryGetProperty("statusId", out _))
                    throw new FormatException($"{origin}: sourceStatus statusId is required");
                if (!condition.TryGetProperty("targetObjectId", out _))
                    throw new FormatException($"{origin}: sourceStatus targetObjectId is required");
                break;
            case "event":
                RequireString(condition, "eventKind", origin);
                break;
            case "variable":
            case "fact":
                RequireString(condition, "name", origin);
                RequireString(condition, "op", origin, "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual");
                RequireInteger(condition, "value", origin);
                break;
        }
    }

    private static void ValidateActions(JsonElement node, string origin)
    {
        if (!node.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array
            || actions.GetArrayLength() == 0)
            throw new FormatException($"{origin}: action actions must be a non-empty array");

        foreach (var action in actions.EnumerateArray())
        {
            if (action.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: action entry must be an object");
            var kind = action.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
                ? kindElement.GetString()
                : throw new FormatException($"{origin}: action kind is required");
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
                    if (!action.TryGetProperty("value", out _))
                        throw new FormatException($"{origin}: variable action value is required");
                    break;
                default:
                    throw new FormatException($"{origin}: unknown action kind '{kind}'");
            }
        }
    }

    private static void RequireString(JsonElement element, string name, string origin, params string[] allowed)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || value.GetString() is not { Length: > 0 } text)
            throw new FormatException($"{origin}: {name} is required");
        if (allowed.Length > 0 && !allowed.Contains(text, StringComparer.Ordinal))
            throw new FormatException($"{origin}: {name} '{text}' is not one of {string.Join('/', allowed)}");
    }

    private static void RequireInteger(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out _))
            throw new FormatException($"{origin}: {name} must be an integer");
    }
}
