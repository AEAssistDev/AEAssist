using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>L1 校验解析出的上下文，供后续 L2/L3/L4/L5 复用（含共享脚本编译与计划提取结果）。</summary>
public sealed record ParsedValidationContext(
    TimelineSchedule? Schedule,
    JsonElement? EncounterRoot,
    JsonElement? JobRoot,
    string? EncounterId,
    string? AcrId)
{
    /// <summary>职业清单中声明的相对脚本路径集合。</summary>
    public IReadOnlyList<string> ScriptPaths { get; init; } = [];

    /// <summary>可选内存脚本覆盖项（供 Studio 未保存草稿校验与部署前暂存使用）。</summary>
    public IReadOnlyList<(string RelativePath, string Content)>? ScriptOverrides { get; init; }

    /// <summary>已完成路径与存在性校验的脚本源码集合。</summary>
    public IReadOnlyList<TimelineScriptSource> ResolvedScriptSources { get; init; } = [];

    /// <summary>共享编译后的脚本实例（可由 Runner 统一释放）。</summary>
    public CompiledTimelineScript? CompiledScript { get; init; }

    /// <summary>确定性提取出的阶段感知职业时间轴计划。</summary>
    public TimelineCompiledJobPlan? JobPlan { get; init; }

    /// <summary>脚本编译、安全与形状分析诊断列表。</summary>
    public IReadOnlyList<TimelineScriptDiagnostic> ScriptCompileDiagnostics { get; init; } = [];

    /// <summary>计划提取与机制绑定诊断列表。</summary>
    public IReadOnlyList<TimelinePlanDiagnostic> PlanExtractionDiagnostics { get; init; } = [];

    /// <summary>是否已尝试编译脚本文本。</summary>
    public bool ScriptCompileAttempted { get; init; }

    /// <summary>脚本编译是否成功。</summary>
    public bool ScriptCompileSucceeded { get; init; }

    /// <summary>供 L4 复用的共享脚本磁盘缓存目录（避免重复 Roslyn 编译）。</summary>
    public string? SharedScriptCacheDir { get; init; }
}

/// <summary>
/// L1 校验器（结构与指纹）：委托宿主 <see cref="TimelineDocumentValidator"/>、
/// <see cref="TimelineScheduleReader"/> 与 <see cref="TimelineScheduleHash"/>，校验 schema v4、
/// 顶层字段白名单、职业轴与副本轴之间的 <c>encounterHash</c> 指纹匹配，以及 <c>scripts[]</c> 路径与存在性。
/// </summary>
public static class TimelineL1Validator
{
    /// <summary>执行 L1 结构、指纹与脚本清单校验。</summary>
    public static (List<ValidationFinding> Findings, ParsedValidationContext Context) Validate(
        string? encounterJson,
        string? encounterOrigin,
        string? jobJson,
        string? jobOrigin,
        IReadOnlyList<(string RelativePath, string Content)>? scriptOverrides = null)
    {
        var findings = new List<ValidationFinding>();
        JsonElement? encRoot = null;
        JsonElement? jobRoot = null;
        TimelineSchedule? schedule = null;
        string? encounterId = null;
        string? acrId = null;
        var scriptPaths = new List<string>();
        var resolvedSources = new List<TimelineScriptSource>();

        if (encounterJson is not null)
        {
            var origin = encounterOrigin ?? "<encounter>";
            try
            {
                using var doc = JsonDocument.Parse(encounterJson);
                encRoot = doc.RootElement.Clone();
                TimelineDocumentValidator.Validate(encRoot.Value, origin, requireAcrId: false);
                if (encRoot.Value.TryGetProperty("schedule", out var scheduleEl))
                    schedule = TimelineScheduleReader.Read(scheduleEl, origin);

                if (encRoot.Value.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    encounterId = idEl.GetString();
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-ENCOUNTER-SCHEMA",
                    ex.Message,
                    origin));
            }
        }

        if (jobJson is not null)
        {
            var origin = jobOrigin ?? "<job>";
            try
            {
                using var doc = JsonDocument.Parse(jobJson);
                jobRoot = doc.RootElement.Clone();

                var root = jobRoot.Value;
                var docKind = root.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String
                    ? kindEl.GetString()
                    : null;
                var isEncounterOnly = encounterJson is null && (docKind == "encounter"
                    || (docKind is null && !root.TryGetProperty("acrId", out _) && !root.TryGetProperty("scripts", out _) && root.TryGetProperty("schedule", out _)));

                TimelineDocumentValidator.Validate(
                    root,
                    origin,
                    requireAcrId: !isEncounterOnly,
                    encounterHasPhaseGraph: schedule is null ? null : schedule.PhaseGraph is not null);

                if (root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String)
                    acrId = acrEl.GetString();

                if (schedule is null && root.TryGetProperty("schedule", out var inlineScheduleEl))
                {
                    var allowBurst = inlineScheduleEl.TryGetProperty("burstWindows", out _);
                    schedule = TimelineScheduleReader.Read(inlineScheduleEl, origin, allowBurstWindows: allowBurst);
                }

                if (encounterId is null && root.TryGetProperty("encounterId", out var jobEncEl) && jobEncEl.ValueKind == JsonValueKind.String)
                    encounterId = jobEncEl.GetString();

                if (encRoot is not null && schedule is not null)
                {
                    if (root.TryGetProperty("encounterId", out var refEncEl) && refEncEl.ValueKind == JsonValueKind.String
                        && encounterId is not null
                        && !string.Equals(refEncEl.GetString(), encounterId, StringComparison.Ordinal))
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L1,
                            ValidationSeverity.Error,
                            "L1-ENCOUNTER-ID-MISMATCH",
                            $"Job encounterId '{refEncEl.GetString()}' does not match encounter id '{encounterId}'.",
                            origin));
                    }

                    var actualHash = TimelineScheduleHash.Of(schedule);
                    var declaredHash = root.TryGetProperty("encounterHash", out var hashEl) && hashEl.ValueKind == JsonValueKind.String
                        ? hashEl.GetString()
                        : null;
                    if (!string.Equals(declaredHash, actualHash, StringComparison.Ordinal))
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L1,
                            ValidationSeverity.Error,
                            "L1-ENCOUNTER-HASH-MISMATCH",
                            $"Encounter hash mismatch: expected '{actualHash}', actual '{declaredHash ?? "<missing>"}'.",
                            origin));
                    }
                }

                if (!isEncounterOnly && root.TryGetProperty("scripts", out var scriptsEl) && scriptsEl.ValueKind == JsonValueKind.Array)
                {
                    ResolveScriptSources(scriptsEl, jobOrigin, origin, scriptOverrides, scriptPaths, resolvedSources, findings);
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-JOB-SCHEMA",
                    ex.Message,
                    origin));
            }
        }

        var context = new ParsedValidationContext(schedule, encRoot, jobRoot, encounterId, acrId)
        {
            ScriptPaths = scriptPaths,
            ScriptOverrides = scriptOverrides,
            ResolvedScriptSources = resolvedSources,
        };

        return (findings, context);
    }

    private static void ResolveScriptSources(
        JsonElement scriptsEl,
        string? jobOrigin,
        string origin,
        IReadOnlyList<(string RelativePath, string Content)>? scriptOverrides,
        List<string> scriptPaths,
        List<TimelineScriptSource> resolvedSources,
        List<ValidationFinding> findings)
    {
        var overrideMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (scriptOverrides is not null)
        {
            foreach (var (rel, content) in scriptOverrides)
            {
                if (TimelineDocumentValidator.TryValidateRelativeScriptPath(rel, out var cleanRel, out _))
                    overrideMap[cleanRel] = content ?? string.Empty;
            }
        }

        string? fullJobDir = null;
        string? jobDirWithSep = null;
        if (!string.IsNullOrWhiteSpace(jobOrigin) && File.Exists(jobOrigin))
        {
            fullJobDir = Path.GetDirectoryName(Path.GetFullPath(jobOrigin));
            if (!string.IsNullOrEmpty(fullJobDir))
            {
                jobDirWithSep = fullJobDir.EndsWith(Path.DirectorySeparatorChar)
                    ? fullJobDir
                    : fullJobDir + Path.DirectorySeparatorChar;
            }
        }

        foreach (var entry in scriptsEl.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || entry.GetString() is not { } rawPath)
                continue;

            if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawPath, out var normalized, out var reason))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-INVALID-SCRIPT-PATH",
                    $"Invalid script path '{rawPath}': {reason}.",
                    origin));
                continue;
            }

            scriptPaths.Add(normalized);

            if (overrideMap.TryGetValue(normalized, out var overrideContent))
            {
                var displayFullPath = fullJobDir is not null
                    ? Path.GetFullPath(Path.Combine(fullJobDir, normalized))
                    : normalized;
                resolvedSources.Add(new TimelineScriptSource(normalized, displayFullPath, overrideContent));
                continue;
            }

            if (fullJobDir is null || jobDirWithSep is null)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-SCRIPT-NOT-FOUND",
                    $"Referenced script '{normalized}' could not be resolved without an on-disk .job.json or ScriptOverrides.",
                    origin));
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(fullJobDir, normalized));
            if (!fullPath.StartsWith(jobDirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-INVALID-SCRIPT-PATH",
                    $"Script path '{rawPath}' escapes timeline directory.",
                    origin));
                continue;
            }

            if (!File.Exists(fullPath))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-SCRIPT-NOT-FOUND",
                    $"Referenced script file '{normalized}' does not exist.",
                    fullPath));
                continue;
            }

            resolvedSources.Add(new TimelineScriptSource(normalized, fullPath, File.ReadAllText(fullPath)));
        }
    }
}
