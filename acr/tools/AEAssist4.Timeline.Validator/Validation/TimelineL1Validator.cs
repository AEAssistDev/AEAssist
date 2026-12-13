using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>L1 校验解析出的上下文，供后续 L2/L3/L5 复用。</summary>
public sealed record ParsedValidationContext(
    TimelineSchedule? Schedule,
    JsonElement? EncounterRoot,
    JsonElement? JobRoot,
    string? EncounterId,
    string? AcrId);

/// <summary>
/// L1 校验器（结构与指纹）：委托宿主 <see cref="TimelineDocumentValidator"/>、
/// <see cref="TimelineScheduleReader"/> 与 <see cref="TimelineScheduleHash"/>，校验 schema v4、
/// 顶层字段白名单、区段序与边界、以及职业轴与副本轴之间的 <c>encounterHash</c> 指纹匹配。
/// </summary>
public static class TimelineL1Validator
{
    /// <summary>执行 L1 结构与指纹校验。</summary>
    public static (List<ValidationFinding> Findings, ParsedValidationContext Context) Validate(
        string? encounterJson,
        string? encounterOrigin,
        string? jobJson,
        string? jobOrigin)
    {
        var findings = new List<ValidationFinding>();
        JsonElement? encRoot = null;
        JsonElement? jobRoot = null;
        TimelineSchedule? schedule = null;
        string? encounterId = null;
        string? acrId = null;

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
                    || (docKind is null && !root.TryGetProperty("acrId", out _) && root.TryGetProperty("schedule", out _)));

                // 配套副本轴已解析时用它的 phaseGraph 判定 phaseBound；未知时交给共享校验器按内联 schedule 推断。
                TimelineDocumentValidator.Validate(
                    root,
                    origin,
                    requireAcrId: !isEncounterOnly,
                    encounterHasPhaseGraph: schedule is null ? null : schedule.PhaseGraph is not null);

                if (root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String)
                    acrId = acrEl.GetString();

                if (schedule is null && root.TryGetProperty("schedule", out var inlineScheduleEl))
                {
                    // 统一单文件可能带 schedule；若同时内联 burstWindows，则由 TimelineScheduleReader(allowBurstWindows: true) 兼容读入。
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

                if (root.TryGetProperty("burstPlan", out var burstPlanEl))
                    ValidateBurstPlanIntervals(burstPlanEl, schedule?.LengthMs, origin, findings);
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

        return (findings, new ParsedValidationContext(schedule, encRoot, jobRoot, encounterId, acrId));
    }

    private static void ValidateBurstPlanIntervals(
        JsonElement burstPlanEl,
        long? lengthMs,
        string origin,
        List<ValidationFinding> findings)
    {
        var windowsEl = burstPlanEl.ValueKind == JsonValueKind.Object && burstPlanEl.TryGetProperty("windows", out var w)
            ? w
            : burstPlanEl;
        if (windowsEl.ValueKind != JsonValueKind.Array)
            return;

        var parsed = new List<(long StartMs, long EndMs)>();
        foreach (var entry in windowsEl.EnumerateArray())
        {
            var startMs = entry.GetProperty("startMs").GetInt64();
            var endMs = entry.GetProperty("endMs").GetInt64();
            if (startMs < 0 || endMs <= startMs)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-BURST-INTERVAL",
                    $"Invalid burstPlan window [{startMs},{endMs}).",
                    origin));
                continue;
            }

            if (lengthMs is { } maxLen && endMs > maxLen)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-BURST-BOUNDS",
                    $"BurstPlan window [{startMs},{endMs}) exceeds encounter lengthMs={maxLen}.",
                    origin));
            }

            parsed.Add((startMs, endMs));
        }

        parsed.Sort(static (a, b) => a.StartMs != b.StartMs ? a.StartMs.CompareTo(b.StartMs) : a.EndMs.CompareTo(b.EndMs));
        for (var i = 1; i < parsed.Count; i++)
        {
            if (parsed[i].StartMs < parsed[i - 1].EndMs)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L1,
                    ValidationSeverity.Error,
                    "L1-BURST-OVERLAP",
                    $"Overlapping burstPlan windows [{parsed[i - 1].StartMs},{parsed[i - 1].EndMs}) and [{parsed[i].StartMs},{parsed[i].EndMs}).",
                    origin));
            }
        }
    }
}
