using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>
/// L2 校验器（阶段图与脚本计划提取/宿主发布）：
/// 检查 <see cref="TimelinePhaseGraph"/> 从初始阶段的可达性、不可逃逸环路（Tarjan SCC）、
/// 同阶段重复/冲突转移边、同触发器重叠同步点窗口、仅靠封包触发无回退告警，
/// 以及受控 C# 脚本编译/形状/计划提取诊断（<c>TLSC*</c>/<c>TLPL*</c>/<c>SEC*</c>/<c>CS*</c>）与
/// <see cref="TimelineInterpreter.Publish"/> 容量及阶段绑定通过性。
/// </summary>
public static class TimelineL2Validator
{
    /// <summary>执行 L2 阶段图与脚本计划提取校验。</summary>
    public static (List<ValidationFinding> Findings, TimelinePublication? Publication) Validate(
        ParsedValidationContext context,
        string? jobOrigin)
    {
        var findings = new List<ValidationFinding>();
        TimelinePublication? publication = null;

        if (context.Schedule?.PhaseGraph is { } graph)
        {
            ValidatePhaseGraphReachability(graph, findings);
            ValidateInescapableCycles(graph, findings);
            ValidateDuplicateTransitions(graph, findings);
            ValidateOverlappingSyncPoints(graph, findings);
            ValidatePacketOnlyTriggerFallbacks(graph, findings);
        }

        if (context.JobRoot is not null && !string.IsNullOrWhiteSpace(context.AcrId))
        {
            var origin = jobOrigin ?? "<job>";
            var sessionKey = PackageSessionKey.Create(context.AcrId);

            CompiledTimelineScript? standaloneCompiled = null;
            string? standaloneCacheDir = null;
            var effectiveContext = context;

            try
            {
                if (!context.ScriptCompileAttempted && context.ResolvedScriptSources.Count > 0)
                {
                    standaloneCacheDir = Path.Combine(Path.GetTempPath(), "ae-l2-cache-" + Guid.NewGuid().ToString("N"));
                    effectiveContext = TimelineValidatorRunner.CompileAndExtractContext(context, standaloneCacheDir, compiledOverride: null);
                    standaloneCompiled = effectiveContext.CompiledScript;
                }

                EmitScriptDiagnostics(effectiveContext.ScriptCompileDiagnostics, findings);
                EmitPlanDiagnostics(effectiveContext.PlanExtractionDiagnostics, findings);

                if (effectiveContext.JobPlan is { } jobPlan)
                {
                    publication = new TimelinePublication(
                        sessionKey,
                        effectiveContext.Schedule,
                        effectiveContext.ScriptPaths.ToArray(),
                        jobPlan,
                        effectiveContext.CompiledScript);

                    var canPublishToInterpreter = effectiveContext.Schedule is not null
                        || jobPlan.Watches.All(static w => w.Kind != TimelineWatchKind.Mechanic);

                    if (canPublishToInterpreter)
                    {
                        var interpreter = new TimelineInterpreter();
                        var rejection = interpreter.Publish(publication, sessionKey);
                        if (rejection != TimelineRejectionReason.None)
                        {
                            findings.Add(new ValidationFinding(
                                ValidationLevel.L2,
                                ValidationSeverity.Error,
                                "L2-INTERPRETER-REJECT",
                                $"TimelineInterpreter.Publish rejected job plan with reason '{rejection}' (limits: watches<={TimelineLimits.WatchCapacity}, actions<={TimelineLimits.ActionCapacity}, state<={TimelineLimits.StateCapacity}).",
                                origin));
                        }
                    }
                }
            }
            finally
            {
                standaloneCompiled?.Dispose();
                if (standaloneCacheDir is not null && Directory.Exists(standaloneCacheDir))
                {
                    try { Directory.Delete(standaloneCacheDir, recursive: true); }
                    catch { }
                }
            }
        }

        return (findings, publication);
    }

    private static void EmitScriptDiagnostics(
        IReadOnlyList<TimelineScriptDiagnostic> diagnostics,
        List<ValidationFinding> findings)
    {
        foreach (var d in diagnostics)
        {
            var severity = d.Severity switch
            {
                TimelineScriptDiagnosticSeverity.Error => ValidationSeverity.Error,
                TimelineScriptDiagnosticSeverity.Warning => ValidationSeverity.Warning,
                _ => ValidationSeverity.Info,
            };
            var location = string.IsNullOrWhiteSpace(d.FilePath)
                ? null
                : $"{d.FilePath}:{Math.Max(1, d.Line)}";

            findings.Add(new ValidationFinding(
                ValidationLevel.L2,
                severity,
                d.Code,
                d.Message,
                location));
        }
    }

    private static void EmitPlanDiagnostics(
        IReadOnlyList<TimelinePlanDiagnostic> diagnostics,
        List<ValidationFinding> findings)
    {
        foreach (var d in diagnostics)
        {
            var severity = d.Severity switch
            {
                TimelinePlanDiagnosticSeverity.Error => ValidationSeverity.Error,
                TimelinePlanDiagnosticSeverity.Warning => ValidationSeverity.Warning,
                _ => ValidationSeverity.Info,
            };
            var location = string.IsNullOrWhiteSpace(d.FilePath)
                ? null
                : $"{d.FilePath}:{Math.Max(1, d.StartLine)}";

            findings.Add(new ValidationFinding(
                ValidationLevel.L2,
                severity,
                d.Code,
                d.Message,
                location));
        }
    }

    private static void ValidatePhaseGraphReachability(TimelinePhaseGraph graph, List<ValidationFinding> findings)
    {
        var byId = new Dictionary<string, TimelinePhase>(graph.Phases.Count, StringComparer.Ordinal);
        foreach (var phase in graph.Phases)
            byId[phase.Id] = phase;

        var visited = new HashSet<string>(StringComparer.Ordinal) { graph.InitialPhaseId };
        var queue = new Queue<string>();
        queue.Enqueue(graph.InitialPhaseId);

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            if (!byId.TryGetValue(currentId, out var phase))
                continue;

            foreach (var tr in phase.Transitions)
            {
                if (visited.Add(tr.TargetPhaseId))
                    queue.Enqueue(tr.TargetPhaseId);
            }
        }

        foreach (var phase in graph.Phases)
        {
            if (!visited.Contains(phase.Id))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L2,
                    ValidationSeverity.Error,
                    "L2-UNREACHABLE-PHASE",
                    $"Phase '{phase.Id}' is unreachable from initialPhaseId '{graph.InitialPhaseId}'.",
                    phase.Id));
            }
        }
    }

    private static void ValidateInescapableCycles(TimelinePhaseGraph graph, List<ValidationFinding> findings)
    {
        var n = graph.Phases.Count;
        var indexById = new Dictionary<string, int>(n, StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
            indexById[graph.Phases[i].Id] = i;

        var adj = new List<int>[n];
        for (var i = 0; i < n; i++)
        {
            adj[i] = [];
            foreach (var tr in graph.Phases[i].Transitions)
            {
                if (indexById.TryGetValue(tr.TargetPhaseId, out var targetIdx))
                    adj[i].Add(targetIdx);
            }
        }

        var disc = new int[n];
        var low = new int[n];
        var onStack = new bool[n];
        var compId = new int[n];
        Array.Fill(disc, -1);
        Array.Fill(compId, -1);
        var stack = new Stack<int>();
        var sccs = new List<List<int>>();
        var timer = 0;

        void Dfs(int u)
        {
            disc[u] = low[u] = timer++;
            stack.Push(u);
            onStack[u] = true;

            foreach (var v in adj[u])
            {
                if (disc[v] == -1)
                {
                    Dfs(v);
                    low[u] = Math.Min(low[u], low[v]);
                }
                else if (onStack[v])
                {
                    low[u] = Math.Min(low[u], disc[v]);
                }
            }

            if (low[u] == disc[u])
            {
                var id = sccs.Count;
                var members = new List<int>();
                while (true)
                {
                    var w = stack.Pop();
                    onStack[w] = false;
                    compId[w] = id;
                    members.Add(w);
                    if (w == u)
                        break;
                }
                sccs.Add(members);
            }
        }

        for (var i = 0; i < n; i++)
        {
            if (disc[i] == -1)
                Dfs(i);
        }

        for (var c = 0; c < sccs.Count; c++)
        {
            var members = sccs[c];
            var hasSelfLoop = members.Count == 1 && adj[members[0]].Contains(members[0]);
            var hasCycle = members.Count > 1 || hasSelfLoop;
            if (!hasCycle)
                continue;

            var hasExit = false;
            foreach (var u in members)
            {
                foreach (var v in adj[u])
                {
                    if (compId[v] != c)
                    {
                        hasExit = true;
                        break;
                    }
                }
                if (hasExit)
                    break;
            }

            if (!hasExit)
            {
                var phaseNames = string.Join(" -> ", members.Select(idx => graph.Phases[idx].Id).OrderBy(static x => x, StringComparer.Ordinal));
                findings.Add(new ValidationFinding(
                    ValidationLevel.L2,
                    ValidationSeverity.Error,
                    "L2-INESCAPABLE-CYCLE",
                    $"Inescapable cycle detected across phases [{phaseNames}] with no exit transition to a terminal or subsequent phase.",
                    phaseNames));
            }
        }
    }

    private static void ValidateDuplicateTransitions(TimelinePhaseGraph graph, List<ValidationFinding> findings)
    {
        foreach (var phase in graph.Phases)
        {
            var seen = new Dictionary<string, TimelinePhaseTransition>(StringComparer.Ordinal);
            foreach (var tr in phase.Transitions)
            {
                var key = BuildTriggerIdentityKey(tr.Trigger);
                if (seen.TryGetValue(key, out var prev))
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L2,
                        ValidationSeverity.Error,
                        "L2-DUPLICATE-TRANSITION",
                        $"Phase '{phase.Id}' has duplicate or conflicting transitions with identical trigger '{key}' (targets: '{prev.TargetPhaseId}' and '{tr.TargetPhaseId}').",
                        phase.Id));
                }
                else
                {
                    seen[key] = tr;
                }
            }
        }
    }

    private static void ValidateOverlappingSyncPoints(TimelinePhaseGraph graph, List<ValidationFinding> findings)
    {
        foreach (var phase in graph.Phases)
        {
            var byTrigger = new Dictionary<string, List<TimelinePhaseSyncPoint>>(StringComparer.Ordinal);
            foreach (var sync in phase.SyncPoints)
            {
                var key = BuildTriggerIdentityKey(sync.Trigger);
                if (!byTrigger.TryGetValue(key, out var list))
                {
                    list = [];
                    byTrigger[key] = list;
                }
                list.Add(sync);
            }

            foreach (var (triggerDesc, list) in byTrigger)
            {
                if (list.Count <= 1)
                    continue;

                list.Sort(static (a, b) => (a.ExpectedOffsetMs - a.WindowBeforeMs).CompareTo(b.ExpectedOffsetMs - b.WindowBeforeMs));
                for (var i = 1; i < list.Count; i++)
                {
                    var prev = list[i - 1];
                    var curr = list[i];
                    var prevStart = prev.ExpectedOffsetMs - prev.WindowBeforeMs;
                    var prevEnd = prev.ExpectedOffsetMs + prev.WindowAfterMs;
                    var currStart = curr.ExpectedOffsetMs - curr.WindowBeforeMs;
                    var currEnd = curr.ExpectedOffsetMs + curr.WindowAfterMs;

                    if (Math.Max(prevStart, currStart) <= Math.Min(prevEnd, currEnd))
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L2,
                            ValidationSeverity.Error,
                            "L2-OVERLAPPING-SYNCPOINT",
                            $"Phase '{phase.Id}' has overlapping syncPoint windows [{prevStart}..{prevEnd}] and [{currStart}..{currEnd}] for trigger '{triggerDesc}'.",
                            phase.Id));
                    }
                }
            }
        }
    }

    private static void ValidatePacketOnlyTriggerFallbacks(TimelinePhaseGraph graph, List<ValidationFinding> findings)
    {
        foreach (var phase in graph.Phases)
        {
            foreach (var tr in phase.Transitions)
            {
                if (!ContainsPacketOnlyTrigger(tr.Trigger))
                    continue;

                var hasInlineAnyFallback = HasCastOrEffectFallbackInAny(tr.Trigger);
                var hasSiblingFallback = phase.Transitions.Any(other =>
                    !ReferenceEquals(other, tr)
                    && string.Equals(other.TargetPhaseId, tr.TargetPhaseId, StringComparison.Ordinal)
                    && ContainsCastOrEffect(other.Trigger));

                if (!hasInlineAnyFallback && !hasSiblingFallback)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L2,
                        ValidationSeverity.Warning,
                        "L2-PACKET-ONLY-TRIGGER-NO-FALLBACK",
                        $"Phase '{phase.Id}' transition to '{tr.TargetPhaseId}' uses packet-only trigger '{tr.Trigger.Describe()}' without an 'any(..., ability-cast|action-effect)' or cast fallback.",
                        phase.Id));
                }
            }
        }
    }

    private static bool ContainsPacketOnlyTrigger(TimelinePhaseTrigger trigger)
    {
        if (trigger.Kind is TimelinePhaseTriggerKind.Headmarker
            or TimelinePhaseTriggerKind.Tether
            or TimelinePhaseTriggerKind.MapEffect
            or TimelinePhaseTriggerKind.DirectorUpdate
            or TimelinePhaseTriggerKind.ActionTimeline)
        {
            return true;
        }

        foreach (var child in trigger.Children)
        {
            if (ContainsPacketOnlyTrigger(child))
                return true;
        }

        return false;
    }

    private static bool HasCastOrEffectFallbackInAny(TimelinePhaseTrigger trigger)
    {
        if (trigger.Kind == TimelinePhaseTriggerKind.Any)
        {
            foreach (var child in trigger.Children)
            {
                if (ContainsCastOrEffect(child))
                    return true;
            }
        }

        foreach (var child in trigger.Children)
        {
            if (HasCastOrEffectFallbackInAny(child))
                return true;
        }

        return false;
    }

    private static bool ContainsCastOrEffect(TimelinePhaseTrigger trigger)
    {
        if (trigger.Kind is TimelinePhaseTriggerKind.AbilityCast or TimelinePhaseTriggerKind.ActionEffect)
            return true;

        foreach (var child in trigger.Children)
        {
            if (ContainsCastOrEffect(child))
                return true;
        }

        return false;
    }

    private static string BuildTriggerIdentityKey(TimelinePhaseTrigger trigger)
    {
        var entityTag = (trigger.EntityDataId, trigger.BnpcNameId) switch
        {
            (null, null) => string.Empty,
            (var ed, var bn) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $" [ed={ed ?? 0},bn={bn ?? 0}]"),
        };

        return trigger.Kind switch
        {
            TimelinePhaseTriggerKind.Time => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"time {trigger.AtMs}ms"),
            TimelinePhaseTriggerKind.HpBelow => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"hp<{trigger.HpPercent:0.##}%{entityTag}"),
            TimelinePhaseTriggerKind.AbilityCast => trigger.CastStage == TimelineCastStage.Finish
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"cast-finish {trigger.ActionId}x{trigger.Occurrence}{entityTag}")
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"cast {trigger.ActionId}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.ActionEffect => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"effect {trigger.ActionId}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.ActorSpawn => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"spawn {trigger.NameId}/{trigger.EntityDataId ?? 0}{entityTag}"),
            TimelinePhaseTriggerKind.ActorDespawn => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"despawn {trigger.NameId}/{trigger.EntityDataId ?? 0}{(trigger.AllCleared ? ":all" : string.Empty)}{entityTag}"),
            TimelinePhaseTriggerKind.TargetableChanged => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"targetable={trigger.Targetable}{entityTag}"),
            TimelinePhaseTriggerKind.VoiceLine => (trigger.Text, trigger.YellId) switch
            {
                (not null, not null) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"line \"{trigger.Text}\" (yell {trigger.YellId.Value})"),
                (null, not null) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"yell {trigger.YellId.Value}"),
                _ => $"line \"{trigger.Text}\"",
            },
            TimelinePhaseTriggerKind.StatusChanged => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"status {trigger.StatusId} {(trigger.StatusGained ? "+" : "-")}{(trigger.MinStacks is { } stacks ? $">={stacks}" : string.Empty)}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.Headmarker => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"headmarker {trigger.IconId}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.Tether => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"tether {trigger.TetherId}={(trigger.Active ? "on" : "off")}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.MapEffect => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"map-effect {trigger.MapIndex}:{trigger.MapState:X8}x{trigger.Occurrence}"),
            TimelinePhaseTriggerKind.DirectorUpdate => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"director {trigger.DirectorUpdateId:X8}{(trigger.DirectorParam1 is { } p1 ? $":{p1:X8}" : string.Empty)}x{trigger.Occurrence}"),
            TimelinePhaseTriggerKind.ActionTimeline => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"action-timeline {trigger.ActionTimelineId}x{trigger.Occurrence}{entityTag}"),
            TimelinePhaseTriggerKind.Variable => $"var {trigger.VariableName}={trigger.VariableValue}",
            TimelinePhaseTriggerKind.Any => $"any({string.Join(",", trigger.Children.Select(BuildTriggerIdentityKey))})",
            TimelinePhaseTriggerKind.All => $"all({string.Join(",", trigger.Children.Select(BuildTriggerIdentityKey))})",
            _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"unknown({(byte)trigger.Kind}){entityTag}"),
        };
    }
}
