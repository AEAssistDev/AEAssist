using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>离线展开作者树中的机制窗口；运行时只消费普通 v4 节点，不推测旧版脚本的语义。</summary>
public static class StrategyComposer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Audit(TimelineSchedule schedule) => JsonSerializer.Serialize(MechanicBinding.Audit(schedule), Options);

    public static string Compose(string encounterId, TimelineSchedule schedule, string strategy)
    {
        var job = JsonNode.Parse(strategy)?.AsObject() ?? throw new FormatException("Empty strategy.");
        if (job["encounterId"]?.GetValue<string>() != encounterId || job["kind"]?.GetValue<string>() != "job")
            throw new FormatException($"Expected a job strategy for '{encounterId}'.");
        if (job.ContainsKey("schedule") || job.ContainsKey("encounterHash") || job.ContainsKey("evidence"))
            throw new FormatException("Schedule, encounterHash and evidence are generated, not author inputs.");
        var bindings = new JsonArray();
        var tree = job["root"]?.AsObject() ?? throw new FormatException("Strategy requires a root node.");
        Expand(tree, schedule, bindings);
        job["encounterHash"] = TimelineScheduleHash.Of(schedule);
        job["evidence"] = new JsonObject { ["bindings"] = bindings };
        var json = job.ToJsonString(Options);
        // 展开后的策略与它绑定的副本轴一起校验：phaseBound 只有在副本轴真有阶段图时才可满足。
        TimelineDocumentValidator.Validate(
            json,
            "strategy",
            requireAcrId: true,
            encounterHasPhaseGraph: schedule.PhaseGraph is not null);
        using var result = JsonDocument.Parse(json);
        var owner = PackageSessionKey.Create(result.RootElement.GetProperty("acrId").GetString()!);
        var publication = TimelineJobLowering.Lower(result.RootElement, schedule, owner);
        if (new TimelineInterpreter().Publish(publication, owner) is var rejection && rejection != TimelineRejectionReason.None)
            throw new FormatException($"Invalid strategy: {rejection}.");
        return json;
    }

    private static void Expand(JsonObject node, TimelineSchedule schedule, JsonArray bindings)
    {
        if (node["kind"]?.GetValue<string>() != "mechanicWindow")
        {
            if (node["children"] is JsonArray children)
                foreach (var child in children)
                    Expand(child?.AsObject() ?? throw new FormatException("Null strategy node."), schedule, bindings);
            return;
        }

        foreach (var (name, _) in node)
            if (name is not ("kind" or "phaseId" or "actionId" or "occurrence" or "anchor" or "offsetMs" or "widthMs" or "when"))
                throw new FormatException($"Unknown mechanicWindow property '{name}'.");
        var phase = node["phaseId"]?.GetValue<string>() ?? throw new FormatException("Missing phaseId.");
        var action = node["actionId"]?.GetValue<uint>() ?? throw new FormatException("Missing actionId.");
        var occurrence = node["occurrence"]?.GetValue<int>();
        var ev = MechanicBinding.Resolve(schedule, phase, action, occurrence);
        var basis = node["anchor"]?.GetValue<string>() switch
        {
            "impact" => ev.ImpactAtMs,
            "start" => ev.OffsetMs,
            _ => throw new FormatException("mechanicWindow anchor must be start or impact."),
        };
        var shift = node["offsetMs"]?.GetValue<int>() ?? 0;
        var width = node["widthMs"]?.GetValue<int>() ?? 0;
        if (width <= 0 || width > TimelineDocumentValidator.MaxDelayMs || basis < -(long)shift
            || basis > long.MaxValue - Math.Max(shift, 0) - width)
            throw new FormatException($"Invalid phase-local window for '{ev.Id}'.");
        var from = basis + shift;
        var until = from + width;
        bindings.Add(new JsonObject
        {
            ["reference"] = node.DeepClone(), ["eventId"] = ev.Id, ["skippable"] = ev.Skippable,
            ["fromMs"] = from, ["untilMs"] = until,
        });
        // 有界电平而非永久 >=：补锚或暂停后已错过的机制不能补发。
        var guard = node["when"]?.DeepClone();
        node.Clear();
        node["kind"] = "wait";
        node["condition"] = JsonSerializer.SerializeToNode(new
        {
            kind = "all",
            operands = new object[]
            {
                new { kind = "phase", fact = "PhaseId", op = "Equal", value = phase },
                new { kind = "phase", fact = "PhaseElapsedMs", op = "GreaterOrEqual", value = from },
                new { kind = "phase", fact = "PhaseElapsedMs", op = "Less", value = until },
            },
        });
        if (guard is not null)
            node["condition"]!["operands"]!.AsArray().Add(guard);
    }
}
