using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>
/// L4 校验器（受控 C# 脚本加载期安全与性能门禁）：
/// 1. 校验 <c>.job.json</c> 的 <c>scripts[]</c> 相对路径边界与存在性；
/// 2. 编译关联的 <c>.cs</c> 脚本并执行 <see cref="TimelineScriptSecurityAnalyzer"/> 安全扫描；
/// 3. 在隔离可回收 <see cref="TimelineScriptLoadContext"/> 中实例化并喂入合成战斗帧
///    （<c>OnFightStart</c> / <c>OnPhaseEnter</c> / <c>OnFrame</c> / <c>OnFightEnd</c> 及全部 <c>script</c> 条件/动作），
///    断言零异常、单帧平均耗时 &lt; 0.2ms，并在 <c>Dispose()</c> 后通过 <see cref="WeakReference"/> 验证 ALC 可被完整回收。
/// </summary>
public static class TimelineL4Validator
{
    /// <summary>L4 允许的单帧平均耗时上限（毫秒）。</summary>
    public const double MaxAverageFrameMs = 0.2;

    private const int WarmupFrames = 5;
    private const int MeasuredFrames = 200;

    /// <summary>执行 L4 受控 C# 脚本安全、性能与卸载校验。</summary>
    public static (List<ValidationFinding> Findings, Dictionary<string, double> Metrics) Validate(
        ParsedValidationContext context,
        TimelinePublication? publication,
        AcrCapabilityManifest? manifest,
        string? jobOrigin)
    {
        var findings = new List<ValidationFinding>();
        var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
        var origin = jobOrigin ?? "<l4>";

        if (context.JobRoot is not { } jobRoot || string.IsNullOrWhiteSpace(context.AcrId))
            return (findings, metrics);

        if (publication is null)
        {
            try
            {
                publication = TimelineJobLowering.Lower(jobRoot, context.Schedule, PackageSessionKey.Create(context.AcrId), origin);
            }
            catch (FormatException ex)
            {
                findings.Add(new ValidationFinding(ValidationLevel.L4, ValidationSeverity.Error, "L4-LOWERING-FAILED", ex.Message, origin));
                return (findings, metrics);
            }
        }

        var conditionEntries = new List<string>();
        var actionEntries = new List<string>();
        CollectScriptEntries(publication.Root, conditionEntries, actionEntries);

        var scriptPaths = publication.ScriptPaths ?? [];
        if (scriptPaths.Length == 0)
        {
            if (conditionEntries.Count > 0 || actionEntries.Count > 0)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-MISSING-SCRIPT-FILES",
                    "Timeline references 'script' condition/action entries but declares no 'scripts' C# files.",
                    origin));
            }
            return (findings, metrics);
        }

        if (string.IsNullOrWhiteSpace(jobOrigin) || !File.Exists(jobOrigin))
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L4,
                ValidationSeverity.Error,
                "L4-JOB-PATH-REQUIRED",
                "Cannot resolve relative 'scripts[]' paths without an on-disk .job.json path.",
                origin));
            return (findings, metrics);
        }

        var fullJobDir = Path.GetDirectoryName(Path.GetFullPath(jobOrigin))!;
        var jobDirWithSep = fullJobDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullJobDir
            : fullJobDir + Path.DirectorySeparatorChar;

        var sources = new List<TimelineScriptSource>(scriptPaths.Length);
        foreach (var rawPath in scriptPaths)
        {
            if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawPath, out var normalized, out var reason))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-INVALID-SCRIPT-PATH",
                    $"Invalid script path '{rawPath}': {reason}.",
                    origin));
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(fullJobDir, normalized));
            if (!fullPath.StartsWith(jobDirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-INVALID-SCRIPT-PATH",
                    $"Script path '{rawPath}' escapes timeline directory.",
                    origin));
                continue;
            }

            if (!File.Exists(fullPath))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-SCRIPT-NOT-FOUND",
                    $"Referenced script file '{normalized}' does not exist.",
                    fullPath));
                continue;
            }

            sources.Add(new TimelineScriptSource(normalized, fullPath, File.ReadAllText(fullPath)));
        }

        if (findings.Any(static f => f.Severity == ValidationSeverity.Error) || sources.Count == 0)
            return (findings, metrics);

        var tempCacheDir = Path.Combine(Path.GetTempPath(), "ae-l4-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var compileResult = TimelineScriptCompiler.CompileOrLoadFromCache(sources, tempCacheDir, bypassCache: true);
            foreach (var d in compileResult.Diagnostics)
            {
                if (d.Severity == TimelineScriptDiagnosticSeverity.Warning)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L4,
                        ValidationSeverity.Warning,
                        "L4-SCRIPT-WARNING",
                        d.ToString(),
                        d.FilePath));
                }
                else if (d.Severity == TimelineScriptDiagnosticSeverity.Error)
                {
                    var code = d.Code.StartsWith("SEC", StringComparison.Ordinal)
                        ? "L4-SCRIPT-SECURITY"
                        : "L4-SCRIPT-COMPILE";
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L4,
                        ValidationSeverity.Error,
                        code,
                        d.ToString(),
                        d.FilePath));
                }
            }

            if (!compileResult.Success || compileResult.Compiled is null)
                return (findings, metrics);

            if (compileResult.Compiled.Metadata.ScriptClassNames.Count == 0)
            {
                compileResult.Compiled.Dispose();
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-SCRIPT-MISSING-CLASS",
                    "Compiled script assembly contains no public sealed ITimelineScript class.",
                    origin));
                return (findings, metrics);
            }

            var alcWeakRef = RunSyntheticPlaybackAndDispose(
                compileResult.Compiled,
                publication,
                context.Schedule,
                manifest,
                conditionEntries,
                actionEntries,
                origin,
                findings,
                metrics);

            for (var attempt = 0; attempt < 12 && alcWeakRef.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            metrics["l4AlcUnloaded"] = alcWeakRef.IsAlive ? 0.0 : 1.0;
            if (alcWeakRef.IsAlive)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-ALC-UNLOAD-FAILED",
                    "TimelineScriptLoadContext remained alive after Dispose and GC.",
                    origin));
            }
        }
        finally
        {
            if (Directory.Exists(tempCacheDir))
            {
                try { Directory.Delete(tempCacheDir, recursive: true); }
                catch { /* 忽略临时缓存清理锁 */ }
            }
        }

        return (findings, metrics);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunSyntheticPlaybackAndDispose(
        CompiledTimelineScript compiled,
        TimelinePublication publication,
        TimelineSchedule? schedule,
        AcrCapabilityManifest? manifest,
        List<string> conditionEntries,
        List<string> actionEntries,
        string origin,
        List<ValidationFinding> findings,
        Dictionary<string, double> metrics)
    {
        var alcWeakRef = compiled.CreateLoadContextWeakReference();
        var declaredVariables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in publication.Variables)
            declaredVariables.Add(v.Name);

        var mutationKeys = manifest is not null
            ? new HashSet<string>(manifest.MutationKeys, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var commandNames = manifest is not null
            ? new HashSet<string>(manifest.CommandNames, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var hotkeyKeys = manifest is not null
            ? new HashSet<string>(manifest.HotkeyKeys, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var hostWarnings = new List<string>();
        using var host = new TimelineScriptHost(
            compiled,
            schedule,
            declaredVariables,
            mutationKeys,
            commandNames,
            hotkeyKeys,
            logInfo: static _ => { },
            logWarning: msg => hostWarnings.Add(msg));

        metrics["l4ScriptCount"] = compiled.Scripts.Count;

        var party = new PartyMemberSnapshot[]
        {
            new(1, 1, JobId.Bard, 100, 95_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps, IsTargetable = true },
            new(2, 2, JobId.Warrior, 100, 72_000, 100_000, 10_000, 10_000, false) { Role = JobRole.Tank, IsTargetable = true },
            new(3, 3, JobId.WhiteMage, 100, 88_000, 100_000, 10_000, 10_000, false) { Role = JobRole.Healer, IsTargetable = true },
        };
        var entities = new EntitySnapshot[]
        {
            new(10, 9001, CombatEntityCategory.Hostile, new Vector3(0, 0, 2.5f), 1f, 0f, false, false, null, null, true, true, false, true, 8_500_000, 10_000_000, null, null, 1, true) { IsBoss = true },
        };
        var statuses = new StatusSnapshot[]
        {
            new(1001, 2, 10, 8_000, 0),
        };
        var phaseId = schedule?.PhaseGraph?.InitialPhaseId ?? "p1";
        var variableValues = new Dictionary<string, TimelineValue>(StringComparer.Ordinal);
        foreach (var v in publication.Variables)
            variableValues[v.Name] = v.DefaultValue;

        // 预热 JIT，防止冷启动编译影响单帧平均耗时门禁。
        ExecuteSyntheticBurst(host, WarmupFrames, phaseId, party, entities, statuses, variableValues, conditionEntries, actionEntries);
        host.ClearBufferedOutputs();
        hostWarnings.Clear();

        var startTicks = Stopwatch.GetTimestamp();
        ExecuteSyntheticBurst(host, MeasuredFrames, phaseId, party, entities, statuses, variableValues, conditionEntries, actionEntries);
        var elapsedTicks = Stopwatch.GetTimestamp() - startTicks;
        var avgFrameMs = (elapsedTicks * 1000.0 / Stopwatch.Frequency) / MeasuredFrames;
        metrics["l4AvgFrameMs"] = avgFrameMs;

        if (host.IsTripped)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L4,
                ValidationSeverity.Error,
                "L4-RUNTIME-EXCEPTION",
                $"Script circuit breaker tripped during synthetic playback: {host.TripReason}.",
                origin));
        }

        foreach (var warn in hostWarnings)
        {
            if (warn.Contains(" threw ", StringComparison.Ordinal))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-RUNTIME-EXCEPTION",
                    warn,
                    origin));
            }
            else if (manifest is not null && warn.Contains("Dropped undeclared ", StringComparison.Ordinal))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L4,
                    ValidationSeverity.Error,
                    "L4-UNDECLARED-CAPABILITY",
                    warn,
                    origin));
            }
        }

        if (avgFrameMs >= MaxAverageFrameMs)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L4,
                ValidationSeverity.Error,
                "L4-FRAME-TIME-EXCEEDED",
                $"Average script frame time {avgFrameMs:F4}ms exceeds L4 gate (< {MaxAverageFrameMs:F2}ms).",
                origin));
        }

        return alcWeakRef;
    }

    private static void ExecuteSyntheticBurst(
        TimelineScriptHost host,
        int frameCount,
        string phaseId,
        PartyMemberSnapshot[] party,
        EntitySnapshot[] entities,
        StatusSnapshot[] statuses,
        Dictionary<string, TimelineValue> variables,
        List<string> conditionEntries,
        List<string> actionEntries)
    {
        var baseFrame = default(CombatFrame) with
        {
            Player = new PlayerSnapshot(1, JobId.Bard, 100, Vector3.Zero, 0f, 95_000, 100_000, 10_000, 10_000, CurrentTargetObjectId: 10),
            CurrentTarget = new CurrentTargetSnapshot(10),
            Party = party,
            Entities = entities,
            Statuses = statuses,
        };

        for (var i = 0; i < frameCount; i++)
        {
            var elapsedMs = i * 100L;
            var phaseState = new TimelinePhaseState(phaseId, elapsedMs, 0);
            var frame = baseFrame with
            {
                Header = new CombatFrameHeader(10_000 + elapsedMs, 1, 1),
                Encounter = new EncounterSnapshot(true, elapsedMs, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
            };

            host.BeginFrame(in frame, phaseState, variables, null);
            if (i == 0)
            {
                host.OnFightStart();
                host.OnPhaseEnter(phaseId);
            }

            host.OnFrame(in frame);

            for (var c = 0; c < conditionEntries.Count; c++)
                _ = host.EvaluateCondition(conditionEntries[c], in frame);

            for (var a = 0; a < actionEntries.Count; a++)
                host.ExecuteAction(actionEntries[a], in frame);

            host.EndFrame();
            host.ClearBufferedOutputs();
        }

        host.OnFightEnd();
    }

    private static void CollectScriptEntries(TimelineNode node, List<string> conditionEntries, List<string> actionEntries)
    {
        switch (node)
        {
            case TimelineWaitNode wait:
                CollectConditionEntries(wait.Condition, conditionEntries);
                break;

            case TimelineActionNode action:
                foreach (var act in action.Actions)
                {
                    if (act is ScriptInvocationAction scriptAct && !actionEntries.Contains(scriptAct.Entry, StringComparer.Ordinal))
                        actionEntries.Add(scriptAct.Entry);
                }
                break;

            case TimelineScopeNode scope:
                foreach (var child in scope.Children)
                    CollectScriptEntries(child, conditionEntries, actionEntries);
                break;

            case TimelineSequenceNode seq:
                foreach (var child in seq.Children)
                    CollectScriptEntries(child, conditionEntries, actionEntries);
                break;

            case TimelineParallelNode par:
                foreach (var child in par.Children)
                    CollectScriptEntries(child, conditionEntries, actionEntries);
                break;

            case TimelineLoopNode loop:
                foreach (var child in loop.Children)
                    CollectScriptEntries(child, conditionEntries, actionEntries);
                break;
        }
    }

    private static void CollectConditionEntries(TimelineCondition condition, List<string> entries)
    {
        switch (condition)
        {
            case TimelineScriptCondition script when !entries.Contains(script.Entry, StringComparer.Ordinal):
                entries.Add(script.Entry);
                break;
            case TimelineNotCondition not:
                CollectConditionEntries(not.Operand, entries);
                break;
            case TimelineAllCondition all:
                foreach (var op in all.Operands)
                    CollectConditionEntries(op, entries);
                break;
            case TimelineAnyCondition any:
                foreach (var op in any.Operands)
                    CollectConditionEntries(op, entries);
                break;
        }
    }
}
