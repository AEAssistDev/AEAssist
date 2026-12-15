using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 确定性职业时间轴下沉器：将 `.job.json` 中的 <c>burstPlan</c>、<c>mitigationPlan</c>（把 <c>eventId</c>
/// 解析为所属 <c>phaseId</c> 与 <c>offsetMs - leadMs</c>）、<c>rules[]</c>、<c>scripts[]</c> 与 <c>root</c>
/// 确定性地编译为宿主 <see cref="TimelineNode"/> 树，并将爆发时段与 <c>jobResponse</c> 合并回 <see cref="TimelineSchedule"/>。
/// </summary>
public static class TimelineJobLowering
{
    /// <summary>
    /// 下沉一份已解析的职业时间轴 JSON 根对象（schema v4），并与可选副本轴 <paramref name="encounterSchedule"/> 合并。
    /// </summary>
    public static TimelinePublication Lower(
        JsonElement jobRoot,
        TimelineSchedule? encounterSchedule,
        PackageSessionKey sessionKey,
        string origin = "<inline>")
    {
        ArgumentNullException.ThrowIfNull(origin);

        try
        {
            return LowerCore(jobRoot, encounterSchedule, sessionKey, origin);
        }
        catch (Exception ex) when (TimelineJsonReader.IsShapeError(ex))
        {
            throw new FormatException($"{origin}: {ex.Message}", ex);
        }
    }

    private static TimelinePublication LowerCore(
        JsonElement jobRoot,
        TimelineSchedule? encounterSchedule,
        PackageSessionKey sessionKey,
        string origin)
    {
        if (jobRoot.ValueKind != JsonValueKind.Object)
            throw new FormatException("Job timeline root must be a JSON object.");

        if (!jobRoot.TryGetProperty("schemaVersion", out var versionEl)
            || !versionEl.TryGetInt32(out var version)
            || version != TimelineDocumentValidator.SupportedSchemaVersion)
        {
            throw new FormatException($"Unsupported schemaVersion (expected {TimelineDocumentValidator.SupportedSchemaVersion}).");
        }

        if (!jobRoot.TryGetProperty("acrId", out var acrIdEl)
            || acrIdEl.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(acrIdEl.GetString()))
        {
            throw new FormatException("Top-level acrId is required.");
        }

        var variables = jobRoot.TryGetProperty("variables", out var variablesEl)
            ? TimelineJsonReader.ParseVariables(variablesEl)
            : [];

        var baseSchedule = encounterSchedule;
        if (baseSchedule is null && jobRoot.TryGetProperty("schedule", out var scheduleEl))
            baseSchedule = TimelineScheduleReader.Read(scheduleEl, origin);

        var eventLookup = BuildEventLookup(baseSchedule);
        var branches = new List<TimelineNode>();

        // 1. burstPlan：合并 burstWindows 到 TimelineSchedule，并生成确定性的爆发窗控制分支。
        var mergedSchedule = baseSchedule;
        if (jobRoot.TryGetProperty("burstPlan", out var burstPlanEl))
        {
            var burstWindows = ParseBurstPlanWindows(burstPlanEl, mergedSchedule?.LengthMs, origin);
            if (mergedSchedule is not null)
                mergedSchedule = mergedSchedule.WithBurstWindows(burstWindows);
            else if (burstWindows.Length > 0)
                mergedSchedule = new TimelineSchedule(burstWindows[^1].EndMs, [], [], [], burstWindows, []);

            if (LowerBurstPlan(burstWindows) is { } burstBranch)
                branches.Add(burstBranch);
        }

        // 2. jobResponse：与基础副本轴哈希绑定，构造 TimelineResponsePayload 贴回快照。
        if (jobRoot.TryGetProperty("jobResponse", out var jobResponseEl) && jobResponseEl.ValueKind != JsonValueKind.Null)
        {
            if (mergedSchedule is null || baseSchedule is null)
                throw new FormatException("jobResponse requires a companion encounter schedule or inline schedule.");

            var payload = BuildResponsePayload(jobRoot, jobResponseEl, baseSchedule, mergedSchedule.BurstWindows, origin);
            mergedSchedule = mergedSchedule.WithResponsePayload(payload);
        }

        // 3. mitigationPlan：解析 eventId -> (phaseId, offsetMs - leadMs)，生成等待+派发分支。
        if (jobRoot.TryGetProperty("mitigationPlan", out var mitigationEl))
        {
            var mitigationBranches = LowerMitigationPlan(mitigationEl, eventLookup, baseSchedule?.PhaseGraph, origin);
            branches.AddRange(mitigationBranches);
        }

        // 4. rules[]：将反应式规则下沉为 wait/loop/delay+action 分支。
        if (jobRoot.TryGetProperty("rules", out var rulesEl))
        {
            var ruleBranches = LowerRules(rulesEl, origin);
            branches.AddRange(ruleBranches);
        }

        // 5. scripts[]：关联的受控 C# 脚本相对路径列表（由编译宿装载，不进触发器树）。
        string[]? scriptPaths = null;
        if (jobRoot.TryGetProperty("scripts", out var scriptsEl))
            scriptPaths = TimelineJsonReader.ParseScriptPaths(scriptsEl, origin);

        // 6. root：显式节点树。
        if (jobRoot.TryGetProperty("root", out var rootNodeEl))
            branches.Add(TimelineJsonReader.ParseNode(rootNodeEl));

        TimelineNode root = branches.Count switch
        {
            0 => new TimelineDelayNode(0),
            1 => branches[0],
            _ => new TimelineParallelNode(TimelineParallelMode.WaitAll, branches.ToArray()),
        };

        return new TimelinePublication(sessionKey, root, variables, mergedSchedule, scriptPaths);
    }

    private static Dictionary<string, (TimelineEncounterEvent Event, string? PhaseId)> BuildEventLookup(TimelineSchedule? schedule)
    {
        var map = new Dictionary<string, (TimelineEncounterEvent, string?)>(StringComparer.Ordinal);
        if (schedule is null)
            return map;

        for (var index = 0; index < schedule.Events.Count; index++)
        {
            var ev = schedule.Events[index];
            map[ev.Id] = (ev, ev.PhaseId);
        }

        if (schedule.PhaseGraph is { } graph)
        {
            for (var p = 0; p < graph.Phases.Count; p++)
            {
                var phase = graph.Phases[p];
                for (var e = 0; e < phase.Events.Count; e++)
                {
                    var ev = phase.Events[e];
                    map[ev.Id] = (ev, ev.PhaseId ?? phase.Id);
                }
            }
        }

        return map;
    }

    private static TimelineBurstWindow[] ParseBurstPlanWindows(JsonElement element, long? lengthMs, string origin)
    {
        JsonElement windowsEl;
        if (element.ValueKind == JsonValueKind.Array)
        {
            windowsEl = element;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (!element.TryGetProperty("windows", out windowsEl) || windowsEl.ValueKind != JsonValueKind.Array)
                throw new FormatException($"{origin}: burstPlan.windows must be an array.");
        }
        else
        {
            throw new FormatException($"{origin}: burstPlan must be an array or object.");
        }

        var windows = new List<TimelineBurstWindow>(windowsEl.GetArrayLength());
        foreach (var entry in windowsEl.EnumerateArray())
        {
            var startMs = entry.GetProperty("startMs").GetInt64();
            var endMs = entry.GetProperty("endMs").GetInt64();
            if (startMs < 0 || endMs <= startMs)
                throw new FormatException($"{origin}: invalid burstPlan window [{startMs},{endMs}).");
            if (lengthMs is { } maxLen && endMs > maxLen)
                throw new FormatException($"{origin}: burstPlan window [{startMs},{endMs}) exceeds lengthMs={maxLen}.");

            var mode = TimelineBurstMode.Allowed;
            if (entry.TryGetProperty("mode", out var modeEl))
            {
                mode = modeEl.GetString() switch
                {
                    "allowed" or "Allowed" => TimelineBurstMode.Allowed,
                    "forbidden" or "Forbidden" => TimelineBurstMode.Forbidden,
                    var m => throw new FormatException($"{origin}: unknown burstPlan mode '{m}'."),
                };
            }

            windows.Add(new TimelineBurstWindow(startMs, endMs, mode));
        }

        // 确定性排序：相同输入始终得到同一顺序与树结构。
        windows.Sort(static (left, right) =>
        {
            var cmp = left.StartMs.CompareTo(right.StartMs);
            if (cmp != 0) return cmp;
            cmp = left.EndMs.CompareTo(right.EndMs);
            return cmp != 0 ? cmp : left.Mode.CompareTo(right.Mode);
        });

        for (var index = 1; index < windows.Count; index++)
        {
            if (windows[index].StartMs < windows[index - 1].EndMs)
            {
                throw new FormatException(
                    $"{origin}: overlapping burstPlan windows [{windows[index - 1].StartMs},{windows[index - 1].EndMs}) and [{windows[index].StartMs},{windows[index].EndMs}).");
            }
        }

        return windows.ToArray();
    }

    private static TimelineSequenceNode? LowerBurstPlan(TimelineBurstWindow[] windows)
    {
        if (windows.Length == 0)
            return null;

        var steps = new List<TimelineNode>(windows.Length * 4);
        for (var index = 0; index < windows.Length; index++)
        {
            var window = windows[index];
            if (window.Mode == TimelineBurstMode.Forbidden)
            {
                steps.Add(new TimelineWaitNode(
                    new TimelineEncounterCondition(TimelineEncounterFact.CombatElapsedMs, TimelineCompareOperator.GreaterOrEqual, window.StartMs)));
                steps.Add(new TimelineActionNode([new SettingMutationAction(FrameworkBurst.Disable)]));
                steps.Add(new TimelineWaitNode(
                    new TimelineEncounterCondition(TimelineEncounterFact.CombatElapsedMs, TimelineCompareOperator.GreaterOrEqual, window.EndMs)));
                steps.Add(new TimelineActionNode([new SettingMutationAction(FrameworkBurst.Enable)]));
            }
            else
            {
                steps.Add(new TimelineWaitNode(
                    new TimelineEncounterCondition(TimelineEncounterFact.CombatElapsedMs, TimelineCompareOperator.GreaterOrEqual, window.StartMs)));
                steps.Add(new TimelineActionNode([new SettingMutationAction(FrameworkBurst.Enable)]));
            }
        }

        return new TimelineSequenceNode(steps.ToArray());
    }

    private static List<TimelineNode> LowerMitigationPlan(
        JsonElement mitigationEl,
        Dictionary<string, (TimelineEncounterEvent Event, string? PhaseId)> eventLookup,
        TimelinePhaseGraph? graph,
        string origin)
    {
        if (mitigationEl.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: mitigationPlan must be an array.");

        var lowered = new List<LoweredMitigationEntry>(mitigationEl.GetArrayLength());
        var declarationIndex = 0;
        foreach (var entry in mitigationEl.EnumerateArray())
        {
            var eventId = entry.GetProperty("eventId").GetString()!;
            if (!eventLookup.TryGetValue(eventId, out var resolved))
                throw new FormatException($"{origin}: mitigationPlan references unknown eventId '{eventId}'.");

            var leadMs = entry.TryGetProperty("leadMs", out var leadEl) && leadEl.ValueKind != JsonValueKind.Null
                ? leadEl.GetInt64()
                : 0L;
            if (leadMs < 0)
                throw new FormatException($"{origin}: mitigationPlan entry for '{eventId}' has negative leadMs {leadMs}.");

            var baseOffsetMs = entry.TryGetProperty("offsetMs", out var offsetEl) && offsetEl.ValueKind != JsonValueKind.Null
                ? offsetEl.GetInt64()
                : resolved.Event.OffsetMs;
            var triggerOffsetMs = Math.Max(0L, baseOffsetMs - leadMs);

            var phaseId = entry.TryGetProperty("phaseId", out var phaseEl) && phaseEl.ValueKind != JsonValueKind.Null
                ? phaseEl.GetString()
                : resolved.PhaseId;

            var actions = ParseMitigationActions(entry, origin);
            lowered.Add(new LoweredMitigationEntry(phaseId, triggerOffsetMs, eventId, declarationIndex++, actions));
        }

        lowered.Sort(static (left, right) =>
        {
            var cmp = string.CompareOrdinal(left.PhaseId ?? string.Empty, right.PhaseId ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = left.TriggerOffsetMs.CompareTo(right.TriggerOffsetMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.EventId, right.EventId);
            return cmp != 0 ? cmp : left.DeclarationIndex.CompareTo(right.DeclarationIndex);
        });

        var recoverable = graph?.Phases.SelectMany(p => p.Transitions).Where(t => t.EntryOffsetMs > 0)
            .Select(t => t.TargetPhaseId).ToHashSet(StringComparer.Ordinal);
        var nodes = new List<TimelineNode>(lowered.Count);
        for (var index = 0; index < lowered.Count; index++)
        {
            var item = lowered[index];
            TimelineCondition condition;
            if (item.PhaseId is null)
                condition = new TimelineEncounterCondition(TimelineEncounterFact.CombatElapsedMs, TimelineCompareOperator.GreaterOrEqual, item.TriggerOffsetMs);
            else
            {
                var phase = new TimelinePhaseCondition(TimelinePhaseFact.PhaseId, TimelineCompareOperator.Equal, PhaseId: item.PhaseId);
                var due = new TimelinePhaseCondition(TimelinePhaseFact.PhaseElapsedMs, TimelineCompareOperator.GreaterOrEqual, item.TriggerOffsetMs);
                // 备用锚点会跳过一段阶段时钟；不得把已结算的前序机制补发到同一帧。
                var (ev, ownerPhase) = eventLookup[item.EventId];
                // 瞬发/零提前量仍需容纳一次帧采样，不要求恰好命中某个毫秒。
                var deadline = Math.Max(ev.ImpactAtMs, item.TriggerOffsetMs + Math.Min(250L, long.MaxValue - item.TriggerOffsetMs));
                condition = recoverable?.Contains(item.PhaseId) == true && ownerPhase == item.PhaseId
                    ? new TimelineAllCondition([phase, due, new TimelinePhaseCondition(TimelinePhaseFact.PhaseElapsedMs,
                        TimelineCompareOperator.LessOrEqual, deadline)])
                    : new TimelineAllCondition([phase, due]);
            }

            nodes.Add(new TimelineSequenceNode(
            [
                new TimelineWaitNode(condition),
                new TimelineActionNode(item.Actions),
            ]));
        }

        return nodes;
    }

    private static TimelineTriggerAction[] ParseMitigationActions(JsonElement entry, string origin)
    {
        if (entry.TryGetProperty("actions", out var actionsEl))
            return TimelineJsonReader.ParseActions(actionsEl);
        if (entry.TryGetProperty("action", out var actionEl))
            return [TimelineJsonReader.ParseAction(actionEl)];
        if (entry.TryGetProperty("command", out var cmdEl))
            return [new NamedCommandInvocationAction(cmdEl.GetString()!)];
        if (entry.TryGetProperty("setting", out var setEl))
            return [new SettingMutationAction(setEl.GetString()!)];
        if (entry.TryGetProperty("hotkey", out var hkEl))
            return [new HotkeyInvocationAction(hkEl.GetString()!)];

        throw new FormatException($"{origin}: mitigationPlan entry has no action/command/setting/hotkey.");
    }

    private static List<TimelineNode> LowerRules(JsonElement rulesEl, string origin)
    {
        if (rulesEl.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: rules must be an array.");

        var nodes = new List<TimelineNode>(rulesEl.GetArrayLength());
        foreach (var entry in rulesEl.EnumerateArray())
        {
            var conditionEl = entry.TryGetProperty("when", out var whenEl)
                ? whenEl
                : entry.GetProperty("condition");
            var condition = TimelineJsonReader.ParseCondition(conditionEl);

            TimelineTriggerAction[] actions;
            if (entry.TryGetProperty("then", out var thenEl))
                actions = TimelineJsonReader.ParseActions(thenEl);
            else if (entry.TryGetProperty("actions", out var actionsEl))
                actions = TimelineJsonReader.ParseActions(actionsEl);
            else
                throw new FormatException($"{origin}: rule entry requires 'then' or 'actions'.");

            var repeat = entry.TryGetProperty("repeat", out var repeatEl) ? repeatEl.GetString() : "once";
            switch (repeat)
            {
                case "once" or null:
                    nodes.Add(new TimelineSequenceNode([new TimelineWaitNode(condition), new TimelineActionNode(actions)]));
                    break;
                case "everyFrame":
                    nodes.Add(new TimelineLoopNode(0, [new TimelineWaitNode(condition), new TimelineActionNode(actions)]));
                    break;
                case "cooldown":
                    var cooldownMs = entry.TryGetProperty("cooldownMs", out var cdEl) ? cdEl.GetInt64() : 0L;
                    nodes.Add(new TimelineLoopNode(0, [new TimelineWaitNode(condition), new TimelineActionNode(actions), new TimelineDelayNode(cooldownMs)]));
                    break;
                default:
                    throw new FormatException($"{origin}: unknown rule repeat mode '{repeat}'.");
            }
        }

        return nodes;
    }

    private static TimelineResponsePayload BuildResponsePayload(
        JsonElement jobRoot,
        JsonElement jobResponseEl,
        TimelineSchedule baseSchedule,
        IReadOnlyList<TimelineBurstWindow> burstWindows,
        string origin)
    {
        if (jobResponseEl.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: jobResponse must be an object.");

        var scheduleHash = TimelineScheduleHash.Of(baseSchedule);
        var fightId = jobResponseEl.TryGetProperty("fightId", out var fightIdEl) && fightIdEl.ValueKind == JsonValueKind.String
            ? fightIdEl.GetString()!
            : jobRoot.TryGetProperty("encounterId", out var encIdEl) && encIdEl.ValueKind == JsonValueKind.String
                ? encIdEl.GetString()!
                : jobRoot.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()!
                    : "job-response";

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", TimelineResponseWindows.SchemaVersion);
            writer.WriteString("fightId", fightId);
            writer.WriteString("scheduleHash", scheduleHash);
            writer.WriteNumber("lengthMs", baseSchedule.LengthMs);

            if (!jobResponseEl.TryGetProperty("burstWindows", out _))
            {
                writer.WriteStartArray("burstWindows");
                for (var index = 0; index < burstWindows.Count; index++)
                {
                    var w = burstWindows[index];
                    if (w.Mode != TimelineBurstMode.Allowed)
                        continue;
                    writer.WriteStartObject();
                    writer.WriteNumber("startMs", w.StartMs);
                    writer.WriteNumber("endMs", w.EndMs);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            foreach (var prop in jobResponseEl.EnumerateObject())
            {
                if (prop.Name is "schemaVersion" or "fightId" or "scheduleHash" or "lengthMs")
                    continue;
                prop.WriteTo(writer);
            }

            writer.WriteEndObject();
            writer.Flush();
        }

        var rawJson = Encoding.UTF8.GetString(stream.ToArray());
        return new TimelineResponsePayload(rawJson, scheduleHash, origin);
    }

    private readonly record struct LoweredMitigationEntry(
        string? PhaseId,
        long TriggerOffsetMs,
        string EventId,
        int DeclarationIndex,
        TimelineTriggerAction[] Actions);
}
