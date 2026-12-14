using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>职业时间轴生成选项。</summary>
public sealed record JobGenerationOptions
{
    /// <summary>副本 ID（缺省时由副本文件名或文档 id 推断）。</summary>
    public string? EncounterId { get; init; }

    /// <summary>生成文档标题。</summary>
    public string? Title { get; init; }

    /// <summary>可选快速击杀时长（毫秒，用于验证延迟爆发是否损失总爆发次数）。</summary>
    public long? FastKillDurationMs { get; init; }

    /// <summary>可选中位击杀时长（毫秒）。</summary>
    public long? MedianKillDurationMs { get; init; }

    /// <summary>可选已声明的时间轴变量列表（保留副本轴或既有职业轴中的变量 <c>kind</c> 与默认值）。</summary>
    public IReadOnlyList<TimelineVariableEntry>? DeclaredVariables { get; init; }

    /// <summary>可选 FFLogs 观测到的实际爆发施放时间点（毫秒）。</summary>
    public IReadOnlyList<long>? ObservedBurstCastMs { get; init; }
}

/// <summary>
/// 职业时间轴生成器（爆发调度 + 减伤调度 + 阶段图变量下沉）：
/// 依据 <see cref="JobProfileDocument"/> 与 schema v4 <see cref="TimelineSchedule"/> 生成
/// 完全符合 <c>TimelineDocumentValidator</c> 与 <c>TimelineJobLowering</c> 的 <c>.job.json</c>。
/// </summary>
public static class JobTimelineGenerator
{
    /// <summary>从副本轴 JSON 文本与职业档案生成完整 <see cref="JobTimelineDocument"/>。</summary>
    public static JobTimelineDocument GenerateFromEncounterJson(
        string encounterJson,
        JobProfileDocument profile,
        JobGenerationOptions? options = null,
        string origin = "<encounter>")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encounterJson);
        ArgumentNullException.ThrowIfNull(profile);

        using var doc = JsonDocument.Parse(encounterJson);
        var root = doc.RootElement;
        TimelineDocumentValidator.Validate(root, origin, requireAcrId: false);

        var schedule = TimelineScheduleReader.Read(root.GetProperty("schedule"), origin);
        var encId = options?.EncounterId
            ?? (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null)
            ?? "encounter";
        var encTitle = root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
            ? titleEl.GetString()
            : encId;

        long? fastDur = options?.FastKillDurationMs;
        long? medianDur = options?.MedianKillDurationMs;
        if ((fastDur is null || medianDur is null) && root.TryGetProperty("evidence", out var evEl) && evEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in evEl.EnumerateArray())
            {
                if (item.TryGetProperty("metrics", out var mEl) && mEl.ValueKind == JsonValueKind.Object)
                {
                    if (fastDur is null && mEl.TryGetProperty("minDurationMs", out var minD) && minD.TryGetDouble(out var minV))
                        fastDur = (long)minV;
                    if (medianDur is null && mEl.TryGetProperty("medianDurationMs", out var medD) && medD.TryGetDouble(out var medV))
                        medianDur = (long)medV;
                }
            }
        }

        List<TimelineVariableEntry>? declaredVars = null;
        if (root.TryGetProperty("variables", out var varsEl) && varsEl.ValueKind == JsonValueKind.Array)
        {
            declaredVars = [];
            foreach (var v in varsEl.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Object
                    || !v.TryGetProperty("name", out var nEl) || nEl.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(nEl.GetString()))
                {
                    continue;
                }

                var vKind = v.TryGetProperty("kind", out var kEl) && kEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(kEl.GetString())
                    ? kEl.GetString()!
                    : "Bool";
                var vDefault = v.TryGetProperty("default", out var dEl)
                    ? dEl.Clone()
                    : DefaultJsonElementForKind(vKind);
                declaredVars.Add(new TimelineVariableEntry
                {
                    Name = nEl.GetString()!,
                    Kind = vKind,
                    Default = vDefault,
                });
            }
        }

        var mergedOptions = (options ?? new JobGenerationOptions()) with
        {
            EncounterId = encId,
            Title = options?.Title ?? $"{profile.JobName} {encTitle}",
            FastKillDurationMs = fastDur,
            MedianKillDurationMs = medianDur,
            DeclaredVariables = options?.DeclaredVariables ?? declaredVars,
        };

        return Generate(schedule, profile, mergedOptions);
    }

    /// <summary>从纯值 <see cref="TimelineSchedule"/> 与职业档案生成 <see cref="JobTimelineDocument"/>。</summary>
    public static JobTimelineDocument Generate(
        TimelineSchedule schedule,
        JobProfileDocument profile,
        JobGenerationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new JobGenerationOptions();

        var encounterId = string.IsNullOrWhiteSpace(options.EncounterId) ? "encounter" : options.EncounterId!;
        var encounterHash = TimelineScheduleHash.Of(schedule);
        var docId = $"{profile.JobName.ToLowerInvariant()}-{encounterId}";
        var title = !string.IsNullOrWhiteSpace(options.Title) ? options.Title! : $"{profile.JobName} {encounterId}";

        var evidence = new List<EncounterEvidenceEntry>();
        var unresolved = new List<EncounterUnresolvedEntry>();

        // 1. 提取阶段图里的变量触发器（如乱序池 done_pool_a），保留变量类型并自动声明变量与赋值规则。
        var (variables, poolRules) = ExtractPoolVariablesAndRules(schedule.PhaseGraph, options.DeclaredVariables);

        // 2. 爆发窗调度（沿典型路径推算停手窗，决定按时/延迟 hold+resume）。
        var burstWindows = ScheduleBursts(schedule, profile, options, evidence);

        // 3. 减伤调度（遍历全部阶段及随机分支，含互斥组与最短路径 CD 可达性校验）。
        var mitigations = ScheduleMitigations(schedule, profile, evidence, unresolved);

        return new JobTimelineDocument
        {
            SchemaVersion = TimelineDocumentValidator.SupportedSchemaVersion,
            Kind = "job",
            AcrId = profile.AcrId,
            Id = docId,
            Title = title,
            EncounterId = encounterId,
            EncounterHash = encounterHash,
            Variables = variables.Count > 0 ? variables : null,
            BurstPlan = new BurstPlanDocument { Windows = burstWindows },
            MitigationPlan = mitigations,
            Rules = poolRules.Count > 0 ? poolRules : null,
            Evidence = evidence,
            Unresolved = unresolved,
        };
    }

    private static (List<TimelineVariableEntry> Variables, List<JobRuleEntry> Rules) ExtractPoolVariablesAndRules(
        TimelinePhaseGraph? graph,
        IReadOnlyList<TimelineVariableEntry>? declaredVariables = null)
    {
        var declaredByName = new Dictionary<string, TimelineVariableEntry>(StringComparer.Ordinal);
        if (declaredVariables is not null)
        {
            foreach (var entry in declaredVariables)
            {
                if (!string.IsNullOrWhiteSpace(entry.Name))
                    declaredByName[entry.Name] = entry;
            }
        }

        if (graph is null && declaredByName.Count == 0)
            return ([], []);

        var observedValuesByVar = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        foreach (var declaredName in declaredByName.Keys)
            observedValuesByVar[declaredName] = [];

        if (graph is not null)
        {
            foreach (var phase in graph.Phases)
            {
                foreach (var tr in phase.Transitions)
                    CollectVariables(tr.Trigger, observedValuesByVar);
                foreach (var sync in phase.SyncPoints)
                    CollectVariables(sync.Trigger, observedValuesByVar);
            }
        }

        if (observedValuesByVar.Count == 0)
            return ([], []);

        var variables = new List<TimelineVariableEntry>(observedValuesByVar.Count);
        var rules = new List<JobRuleEntry>(observedValuesByVar.Count);
        var phaseIds = graph is not null
            ? graph.Phases.Select(static p => p.Id).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in observedValuesByVar.Keys.OrderBy(static n => n, StringComparer.Ordinal))
        {
            // 约定：变量名 `done_<phaseId>` 在进入 `<phaseId>` 时置为 true。
            string? targetPhaseId = null;
            if (name.StartsWith("done_", StringComparison.Ordinal))
            {
                var candidate = name["done_".Length..];
                if (phaseIds.Contains(candidate))
                    targetPhaseId = candidate;
            }

            TimelineVariableEntry varEntry;
            if (declaredByName.TryGetValue(name, out var declared))
            {
                varEntry = new TimelineVariableEntry
                {
                    Name = name,
                    Kind = string.IsNullOrWhiteSpace(declared.Kind) ? "Bool" : declared.Kind,
                    Default = declared.Default.ValueKind == JsonValueKind.Undefined
                        ? DefaultJsonElementForKind(declared.Kind)
                        : declared.Default.Clone(),
                };
            }
            else
            {
                var inferredKind = targetPhaseId is not null
                    ? "Bool"
                    : InferVariableKind(observedValuesByVar[name]);
                varEntry = new TimelineVariableEntry
                {
                    Name = name,
                    Kind = inferredKind,
                    Default = DefaultJsonElementForKind(inferredKind),
                };
            }

            variables.Add(varEntry);

            if (targetPhaseId is not null && string.Equals(varEntry.Kind, "Bool", StringComparison.OrdinalIgnoreCase))
            {
                var whenElement = JsonSerializer.SerializeToElement(new
                {
                    kind = "phase",
                    fact = "PhaseId",
                    op = "Equal",
                    value = targetPhaseId,
                });
                var thenElement = JsonSerializer.SerializeToElement(new[]
                {
                    new
                    {
                        kind = "variable",
                        name,
                        valueKind = "Bool",
                        value = true,
                    },
                });

                rules.Add(new JobRuleEntry
                {
                    Id = $"set-{name}",
                    When = whenElement,
                    Then = thenElement,
                    Repeat = "once",
                    Origin = "auto",
                    Locked = false,
                });
            }
        }

        return (variables, rules);
    }

    private static void CollectVariables(TimelinePhaseTrigger trigger, Dictionary<string, List<string?>> observed)
    {
        if (trigger.Kind == TimelinePhaseTriggerKind.Variable && !string.IsNullOrWhiteSpace(trigger.VariableName))
        {
            if (!observed.TryGetValue(trigger.VariableName, out var values))
            {
                values = [];
                observed[trigger.VariableName] = values;
            }
            values.Add(trigger.VariableValue);
        }

        foreach (var child in trigger.Children)
            CollectVariables(child, observed);
    }

    private static string InferVariableKind(List<string?> values)
    {
        var nonEmpty = values.Where(static v => !string.IsNullOrEmpty(v)).Select(static v => v!).ToList();
        if (nonEmpty.Count == 0 || nonEmpty.All(static v => bool.TryParse(v, out _)))
            return "Bool";
        if (nonEmpty.All(static v => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
            return "Int64";
        if (nonEmpty.All(static v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)))
            return "FiniteDouble";
        return "Utf8String";
    }

    private static JsonElement DefaultJsonElementForKind(string? kind) =>
        (kind ?? "Bool") switch
        {
            "Int64" or "Int" or "DurationMs" => JsonSerializer.SerializeToElement(0L),
            "FiniteDouble" or "Double" or "Float" => JsonSerializer.SerializeToElement(0.0),
            "Utf8String" or "String" => JsonSerializer.SerializeToElement(string.Empty),
            _ => JsonSerializer.SerializeToElement(false),
        };

    private static List<BurstPlanWindowEntry> ScheduleBursts(
        TimelineSchedule schedule,
        JobProfileDocument profile,
        JobGenerationOptions options,
        List<EncounterEvidenceEntry> evidence)
    {
        var bp = profile.BurstProfile;
        var lengthMs = schedule.LengthMs;
        if (lengthMs <= bp.OpenerOffsetMs)
            return [];

        var (slices, downtime) = ProjectTypicalPath(schedule);
        var fastKillMs = Math.Min(lengthMs, options.FastKillDurationMs ?? lengthMs);
        var medianKillMs = Math.Min(lengthMs, options.MedianKillDurationMs ?? lengthMs);

        var windows = new List<BurstPlanWindowEntry>();
        var cursor = bp.OpenerOffsetMs;
        var lastEndMs = 0L;

        while (cursor < lengthMs)
        {
            var windowEnd = Math.Min(cursor + bp.WindowDurationMs, lengthMs);
            var overlappingDown = FindFirstOverlappingDowntime(downtime, cursor, windowEnd, bp.MinUptimeBeforeDowntimeMs);

            if (overlappingDown is { } down)
            {
                var insideDowntime = cursor >= down.StartMs && cursor < down.EndMs;
                var uptimeBefore = down.StartMs - cursor;

                if (insideDowntime || uptimeBefore < bp.MinUptimeBeforeDowntimeMs)
                {
                    var resumeT = down.EndMs;
                    var countOnTimeFast = CountFutureBursts(cursor, bp.CycleMs, fastKillMs);
                    var countDelayedFast = CountFutureBursts(resumeT, bp.CycleMs, fastKillMs);
                    var countOnTimeMedian = CountFutureBursts(cursor, bp.CycleMs, medianKillMs);
                    var countDelayedMedian = CountFutureBursts(resumeT, bp.CycleMs, medianKillMs);

                    var canDelay = insideDowntime
                        || (countDelayedFast >= countOnTimeFast && countDelayedMedian >= countOnTimeMedian);

                    if (canDelay && resumeT < lengthMs)
                    {
                        var holdStart = Math.Max(lastEndMs, Math.Min(cursor, down.StartMs));
                        if (resumeT > holdStart)
                        {
                            var (holdPhase, holdOffset) = MapToPhase(slices, holdStart);
                            windows.Add(new BurstPlanWindowEntry
                            {
                                StartMs = holdStart,
                                EndMs = resumeT,
                                Mode = "forbidden",
                                PhaseId = holdPhase,
                                OffsetMs = holdOffset,
                                Action = "hold-resume",
                                Reason = insideDowntime ? "downtime-overlap" : "insufficient-uptime-before-downtime",
                                Origin = "auto",
                                Locked = false,
                            });
                            lastEndMs = resumeT;
                        }

                        cursor = resumeT;
                        continue;
                    }
                }
            }

            // 当前时刻可打爆发：计算截止时间（确保不与后续停手窗重叠）。
            var effectiveStart = Math.Max(lastEndMs, cursor);
            if (effectiveStart >= lengthMs)
                break;

            var effectiveEnd = Math.Min(effectiveStart + bp.WindowDurationMs, lengthMs);
            foreach (var d in downtime)
            {
                if (d.StartMs > effectiveStart && d.StartMs < effectiveEnd)
                {
                    effectiveEnd = d.StartMs;
                    break;
                }
            }

            if (effectiveEnd - effectiveStart >= 3_000L)
            {
                var (burstPhase, burstOffset) = MapToPhase(slices, effectiveStart);
                windows.Add(new BurstPlanWindowEntry
                {
                    StartMs = effectiveStart,
                    EndMs = effectiveEnd,
                    Mode = "allowed",
                    PhaseId = burstPhase,
                    OffsetMs = burstOffset,
                    Action = "burst",
                    Origin = "auto",
                    Locked = false,
                });
                lastEndMs = effectiveEnd;
            }

            cursor = effectiveStart + bp.CycleMs;
        }

        // 小爆发：60s 职业在两次主爆发之间还有一个较短的开窗，只补位、不与主爆发/停手窗重叠。
        ScheduleMinorBursts(bp, windows, slices, downtime, lengthMs);

        // 记录药水对齐与可选 FFLogs 实操样本对比说明。
        var allowedCount = windows.Count(static w => w.Mode == "allowed");
        var minorCount = windows.Count(static w => w.Action == "mini-burst");
        var holdCount = windows.Count(static w => w.Mode == "forbidden");
        var potionMinutes = bp.PotionPreferredMinutes.Count > 0
            ? string.Join(",", bp.PotionPreferredMinutes)
            : "none";

        var claim = $"Scheduled {allowedCount} burst windows ({minorCount} minor) and {holdCount} downtime holds "
                    + $"(cycle={bp.CycleMs}ms, minorCycle={bp.MinorCycleMs}ms, potionPreferredMin=[{potionMinutes}]).";
        if (options.ObservedBurstCastMs is { Count: > 0 } observed)
        {
            var matched = windows
                .Where(static w => w.Mode == "allowed")
                .Count(w => observed.Any(o => Math.Abs(o - w.StartMs) <= 5_000));
            claim += $" Matched {matched}/{observed.Count} observed FFLogs burst samples within 5000ms.";
        }

        evidence.Add(new EncounterEvidenceEntry("burst-schedule", claim));
        return windows;
    }

    /// <summary>
    /// 排小爆发窗：按 <see cref="BurstProfileSpec.MinorCycleMs"/> 在两次主爆发之间补一段较短的开窗，
    /// 与主爆发窗、停手窗或不可选中时段重叠时直接跳过（运行时要求 burstPlan 窗口互不重叠）。
    /// </summary>
    private static void ScheduleMinorBursts(
        BurstProfileSpec bp,
        List<BurstPlanWindowEntry> windows,
        List<PhaseSlice> slices,
        List<TimelineInterval> downtime,
        long lengthMs)
    {
        if (bp.MinorCycleMs <= 0 || bp.MinorWindowDurationMs <= 0)
            return;

        var duration = Math.Min(bp.MinorWindowDurationMs, Math.Max(1_000L, bp.MinorCycleMs / 2));
        for (var start = bp.OpenerOffsetMs + bp.MinorCycleMs; start + 3_000L <= lengthMs; start += bp.MinorCycleMs)
        {
            var end = Math.Min(start + duration, lengthMs);
            if (windows.Any(w => start < w.EndMs && end > w.StartMs))
                continue;
            if (downtime.Any(d => start < d.EndMs && end > d.StartMs))
                continue;

            var (phase, offset) = MapToPhase(slices, start);
            windows.Add(new BurstPlanWindowEntry
            {
                StartMs = start,
                EndMs = end,
                Mode = "allowed",
                PhaseId = phase,
                OffsetMs = offset,
                Action = "mini-burst",
                Reason = "minor-cycle",
                Origin = "auto",
                Locked = false,
            });
        }

        windows.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
    }

    private static List<MitigationPlanEntry> ScheduleMitigations(
        TimelineSchedule schedule,
        JobProfileDocument profile,
        List<EncounterEvidenceEntry> evidence,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var navigator = PhaseGraphNavigator.Build(schedule);
        var allEvents = CollectAllEvents(schedule);

        if (allEvents.Count == 0 || profile.MitigationProfile.Count == 0)
            return [];

        var scheduled = new List<ScheduledUse>();

        // 1. 优先处理击退（anti-kb）。
        foreach (var ev in allEvents.Where(static e => e.Event.Kind == TimelineEncounterEventKind.Knockback))
        {
            TryScheduleSingleForEvent(
                ev,
                profile.MitigationProfile.Where(static s => s.EffectiveAgainst.Contains("Knockback", StringComparer.OrdinalIgnoreCase)),
                navigator,
                allEvents,
                scheduled,
                unresolved,
                requiredIfHigh: ev.Event.Severity >= TimelineEventSeverity.Medium);
        }

        // 2. 处理坦克死刑（TankBuster）。
        foreach (var ev in allEvents
            .Where(static e => e.Event.Kind == TimelineEncounterEventKind.TankBuster)
            .OrderByDescending(static e => e.Event.Severity)
            .ThenBy(static e => e.PhaseOrder)
            .ThenBy(static e => e.Event.OffsetMs))
        {
            var tankSkills = profile.MitigationProfile
                .Where(static s => s.EffectiveAgainst.Contains("TankBuster", StringComparer.OrdinalIgnoreCase))
                .ToList();

            if (tankSkills.Count == 0)
                continue;

            var assigned = TryScheduleSingleForEvent(
                ev,
                tankSkills,
                navigator,
                allEvents,
                scheduled,
                unresolved,
                requiredIfHigh: ev.Event.Severity >= TimelineEventSeverity.High && !profile.Role.Equals("Ranged", StringComparison.OrdinalIgnoreCase));

            // 致死死刑且当前为坦克时尽量再叠第二层短减/无敌。
            if (assigned && ev.Event.Severity == TimelineEventSeverity.Lethal
                && profile.Role.Equals("Tank", StringComparison.OrdinalIgnoreCase))
            {
                TryScheduleSingleForEvent(
                    ev,
                    tankSkills,
                    navigator,
                    allEvents,
                    scheduled,
                    unresolved,
                    requiredIfHigh: false);
            }
        }

        // 3. 处理全屏团伤 / 多段 / 流血 / 分摊 / 分散（按威胁度降序优先分配核心团队减伤）。
        var partyEvents = allEvents
            .Where(static e => e.Event.Kind is TimelineEncounterEventKind.Raidwide
                or TimelineEncounterEventKind.MultiHit
                or TimelineEncounterEventKind.Bleed
                or TimelineEncounterEventKind.Stack
                or TimelineEncounterEventKind.Spread)
            .Where(static e => e.Event.Severity >= TimelineEventSeverity.Medium)
            .OrderByDescending(static e => e.Event.Severity)
            .ThenBy(static e => e.PhaseOrder)
            .ThenBy(static e => e.Event.OffsetMs)
            .ToList();

        foreach (var ev in partyEvents)
        {
            // 若同阶段已有尚未失效的团队减伤覆盖该事件，且不是致死伤害，则不重复交减伤。
            if (ev.Event.Severity != TimelineEventSeverity.Lethal && IsAlreadyCoveredByPartyMit(ev, scheduled))
                continue;

            var kindName = ev.Event.Kind.ToString();
            var candidates = profile.MitigationProfile
                .Where(s => s.Scope.Equals("party", StringComparison.OrdinalIgnoreCase)
                    && s.EffectiveAgainst.Contains(kindName, StringComparer.OrdinalIgnoreCase));

            TryScheduleSingleForEvent(
                ev,
                candidates,
                navigator,
                allEvents,
                scheduled,
                unresolved,
                requiredIfHigh: ev.Event.Severity >= TimelineEventSeverity.High);
        }

        scheduled.Sort(static (left, right) =>
        {
            var cmp = string.CompareOrdinal(left.PhaseId ?? string.Empty, right.PhaseId ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = left.TriggerOffsetMs.CompareTo(right.TriggerOffsetMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.Event.Id, right.Event.Id);
            return cmp != 0 ? cmp : string.CompareOrdinal(left.Skill.Command, right.Skill.Command);
        });

        var entries = new List<MitigationPlanEntry>(scheduled.Count);
        for (var i = 0; i < scheduled.Count; i++)
        {
            var item = scheduled[i];
            entries.Add(new MitigationPlanEntry
            {
                Id = $"mit-{i + 1}-{item.Event.Id}",
                EventId = item.Event.Id,
                PhaseId = item.PhaseId,
                OffsetMs = item.Event.OffsetMs,
                LeadMs = item.LeadMs,
                Command = item.Skill.Command,
                ActionKey = item.Skill.ActionKey,
                Scope = item.Skill.Scope,
                ExclusivityGroup = item.Skill.ExclusivityGroup,
                Origin = "auto",
                Locked = false,
            });
        }

        evidence.Add(new EncounterEvidenceEntry(
            "mitigation-schedule",
            $"Scheduled {entries.Count} mitigation entries across {navigator.PhaseCount} phase(s) with shortest-path CD & exclusivity verification."));

        return entries;
    }

    private static bool TryScheduleSingleForEvent(
        EventInPhase target,
        IEnumerable<MitigationSkillSpec> candidateSkills,
        PhaseGraphNavigator navigator,
        List<EventInPhase> allEvents,
        List<ScheduledUse> scheduled,
        List<EncounterUnresolvedEntry> unresolved,
        bool requiredIfHigh)
    {
        MitigationSkillSpec? bestSkill = null;
        var bestScore = int.MinValue;
        long bestLead = 0;
        long bestTrigger = 0;

        foreach (var skill in candidateSkills)
        {
            var lead = Math.Min(skill.LeadMs, target.Event.OffsetMs);
            var triggerOffset = Math.Max(0L, target.Event.OffsetMs - lead);

            // 检查同一事件上是否已经排过同一个技能。
            if (scheduled.Any(u => u.Event.Id == target.Event.Id && u.Skill.Command == skill.Command))
                continue;

            // 1. 校验互斥组冲突（如战士摆脱与个人减伤）。
            if (HasExclusivityConflict(skill, target.PhaseId, triggerOffset, scheduled, navigator))
                continue;

            // 2. 校验阶段图全路径最短时间 CD 可达性（含乱序池双向）。
            if (!IsCooldownReachable(skill, target.PhaseId, triggerOffset, scheduled, navigator))
                continue;

            // 3. 计算覆盖分值：优先级 + 同阶段额外覆盖的高/中威胁事件数（偏好一段减伤罩住多段/连续伤害）。
            var extraCovered = 0;
            if (skill.Scope.Equals("party", StringComparison.OrdinalIgnoreCase))
            {
                var coverEnd = triggerOffset + skill.DurationMs;
                foreach (var other in allEvents)
                {
                    if (!string.Equals(other.PhaseId, target.PhaseId, StringComparison.Ordinal))
                        continue;
                    if (other.Event.Id == target.Event.Id)
                        continue;
                    if (other.Event.OffsetMs >= triggerOffset && other.Event.OffsetMs <= coverEnd
                        && other.Event.Kind is TimelineEncounterEventKind.Raidwide or TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed)
                    {
                        extraCovered++;
                    }
                }
            }

            var score = skill.Priority * 10 + extraCovered * 15;
            if (score > bestScore)
            {
                bestScore = score;
                bestSkill = skill;
                bestLead = lead;
                bestTrigger = triggerOffset;
            }
        }

        if (bestSkill is null)
        {
            if (requiredIfHigh)
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"uncovered-{target.Event.Id}",
                    "uncovered-high-severity",
                    $"No available mitigation for {target.Event.Severity} {target.Event.Kind} '{target.Event.Name ?? target.Event.Id}' ({target.PhaseId ?? "global"}@{target.Event.OffsetMs}ms).",
                    "Left uncovered; consider co-healer/co-tank mitigation or manual lock."));
            }
            return false;
        }

        scheduled.Add(new ScheduledUse(target.Event, target.PhaseId, bestTrigger, bestLead, bestSkill));
        return true;
    }

    private static bool IsAlreadyCoveredByPartyMit(EventInPhase target, List<ScheduledUse> scheduled)
    {
        foreach (var use in scheduled)
        {
            if (!string.Equals(use.PhaseId, target.PhaseId, StringComparison.Ordinal))
                continue;
            if (!use.Skill.Scope.Equals("party", StringComparison.OrdinalIgnoreCase))
                continue;
            if (use.TriggerOffsetMs <= target.Event.OffsetMs
                && use.TriggerOffsetMs + use.Skill.DurationMs >= target.Event.OffsetMs + 500)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasExclusivityConflict(
        MitigationSkillSpec candidate,
        string? phaseId,
        long triggerOffset,
        List<ScheduledUse> scheduled,
        PhaseGraphNavigator navigator)
    {
        if (string.IsNullOrWhiteSpace(candidate.ExclusivityGroup))
            return false;

        var candStart = triggerOffset;
        var candEnd = triggerOffset + candidate.DurationMs;

        foreach (var existing in scheduled)
        {
            if (!string.Equals(existing.Skill.ExclusivityGroup, candidate.ExclusivityGroup, StringComparison.Ordinal))
                continue;
            if (string.Equals(existing.Skill.Command, candidate.Command, StringComparison.Ordinal))
                continue;

            if (string.Equals(existing.PhaseId, phaseId, StringComparison.Ordinal))
            {
                var exStart = existing.TriggerOffsetMs;
                var exEnd = existing.TriggerOffsetMs + existing.Skill.DurationMs;
                if (Math.Min(candEnd, exEnd) > Math.Max(candStart, exStart))
                    return true;
            }
            else if (navigator.TryMinElapsedMs(existing.PhaseId, existing.TriggerOffsetMs, phaseId, candStart, out var gap)
                     && gap < existing.Skill.DurationMs)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCooldownReachable(
        MitigationSkillSpec candidate,
        string? phaseId,
        long triggerOffset,
        List<ScheduledUse> scheduled,
        PhaseGraphNavigator navigator)
    {
        foreach (var existing in scheduled)
        {
            if (!string.Equals(existing.Skill.Command, candidate.Command, StringComparison.Ordinal))
                continue;

            // 双向检查：若既有使用在前可达当前使用，间距必须 >= CooldownMs；
            // 若当前使用在另一条路径上也可先于既有使用（例如乱序池 A<->B），反向间距也必须 >= CooldownMs！
            if (navigator.TryMinElapsedMs(existing.PhaseId, existing.TriggerOffsetMs, phaseId, triggerOffset, out var forwardGap)
                && forwardGap < candidate.CooldownMs)
            {
                return false;
            }

            if (navigator.TryMinElapsedMs(phaseId, triggerOffset, existing.PhaseId, existing.TriggerOffsetMs, out var reverseGap)
                && reverseGap < candidate.CooldownMs)
            {
                return false;
            }
        }

        return true;
    }

    private static List<EventInPhase> CollectAllEvents(TimelineSchedule schedule)
    {
        var list = new List<EventInPhase>();
        for (var i = 0; i < schedule.Events.Count; i++)
            list.Add(new EventInPhase(schedule.Events[i], schedule.Events[i].PhaseId, 0));

        if (schedule.PhaseGraph is { } graph)
        {
            for (var p = 0; p < graph.Phases.Count; p++)
            {
                var phase = graph.Phases[p];
                for (var e = 0; e < phase.Events.Count; e++)
                    list.Add(new EventInPhase(phase.Events[e], phase.Id, p + 1));
            }
        }

        return list;
    }

    private static (List<PhaseSlice> Slices, List<TimelineInterval> Downtime) ProjectTypicalPath(TimelineSchedule schedule)
    {
        var downtime = schedule.Segments
            .Where(static s => (s.Window & (TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable)) != 0)
            .Select(static s => new TimelineInterval(s.StartMs, s.EndMs))
            .ToList();

        var slices = new List<PhaseSlice>();
        if (schedule.PhaseGraph is not { } graph)
        {
            slices.Add(new PhaseSlice("global", 0L, schedule.LengthMs));
            return (slices, MergeIntervals(downtime));
        }

        var byId = graph.Phases.ToDictionary(static p => p.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var cursorId = graph.InitialPhaseId;
        var currentStart = 0L;

        while (cursorId is not null && currentStart < schedule.LengthMs && byId.TryGetValue(cursorId, out var phase) && visited.Add(cursorId))
        {
            var dur = EstimateTypicalPhaseDuration(phase, schedule.LengthMs - currentStart);
            var end = Math.Min(schedule.LengthMs, currentStart + dur);
            slices.Add(new PhaseSlice(phase.Id, currentStart, end));

            foreach (var w in phase.Windows)
            {
                if (w.TargetId is null && w.OffsetMs < end - currentStart
                    && (w.Window & (TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable)) != 0)
                    downtime.Add(new TimelineInterval(currentStart + w.OffsetMs, Math.Min(end, currentStart + w.OffsetMs + w.DurationMs)));
            }

            currentStart = end;
            var next = phase.Transitions
                .OrderByDescending(static t => t.Priority)
                .Select(static t => t.TargetPhaseId)
                .FirstOrDefault(id => !visited.Contains(id));
            cursorId = next;
        }

        if (slices.Count == 0)
            slices.Add(new PhaseSlice(graph.InitialPhaseId, 0L, schedule.LengthMs));

        return (slices, MergeIntervals(downtime));
    }

    internal static List<TimelineInterval> TypicalDowntime(TimelineSchedule schedule) => ProjectTypicalPath(schedule).Downtime;

    private static long EstimateTypicalPhaseDuration(TimelinePhase phase, long remainingMs)
    {
        var maxEvent = phase.Events.Count > 0 ? phase.Events.Max(static e => e.OffsetMs + Math.Max(1_000L, e.CastMs)) : 0L;
        var maxWindow = phase.Windows.Count > 0 ? phase.Windows.Max(static w => w.OffsetMs + w.DurationMs) : 0L;
        var timeTrans = phase.Transitions
            .Where(static t => t.Trigger.Kind == TimelinePhaseTriggerKind.Time)
            .Select(static t => t.Trigger.AtMs)
            .DefaultIfEmpty(0L)
            .Max();

        var est = Math.Max(maxEvent, Math.Max(maxWindow, timeTrans));
        return phase.Transitions.Count == 0 ? Math.Max(est, remainingMs) : Math.Max(est, 1_000L);
    }

    private static (string PhaseId, long OffsetMs) MapToPhase(List<PhaseSlice> slices, long absMs)
    {
        for (var i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            if (absMs >= s.StartMs && absMs <= s.EndMs)
                return (s.PhaseId, Math.Max(0L, absMs - s.StartMs));
        }
        var last = slices[^1];
        return (last.PhaseId, Math.Max(0L, absMs - last.StartMs));
    }

    private static TimelineInterval? FindFirstOverlappingDowntime(
        List<TimelineInterval> downtime,
        long startMs,
        long endMs,
        long minUptimeBeforeDowntimeMs)
    {
        for (var i = 0; i < downtime.Count; i++)
        {
            var d = downtime[i];
            if (d.EndMs <= startMs)
                continue;
            if (d.StartMs < endMs || d.StartMs - startMs < minUptimeBeforeDowntimeMs)
            {
                if (d.StartMs < endMs)
                    return d;
            }
        }
        return null;
    }

    private static long CountFutureBursts(long firstStartMs, long cycleMs, long killMs)
    {
        if (firstStartMs >= killMs)
            return 0;
        return 1L + (killMs - firstStartMs) / Math.Max(1L, cycleMs);
    }

    private static List<TimelineInterval> MergeIntervals(List<TimelineInterval> intervals)
    {
        if (intervals.Count <= 1)
            return intervals;
        intervals.Sort(static (a, b) => a.StartMs.CompareTo(b.StartMs));
        var merged = new List<TimelineInterval>(intervals.Count) { intervals[0] };
        for (var i = 1; i < intervals.Count; i++)
        {
            var prev = merged[^1];
            var cur = intervals[i];
            if (cur.StartMs <= prev.EndMs)
                merged[^1] = new TimelineInterval(prev.StartMs, Math.Max(prev.EndMs, cur.EndMs));
            else
                merged.Add(cur);
        }
        return merged;
    }

    private sealed record EventInPhase(TimelineEncounterEvent Event, string? PhaseId, int PhaseOrder);
    private sealed record PhaseSlice(string PhaseId, long StartMs, long EndMs);
    private sealed record ScheduledUse(
        TimelineEncounterEvent Event,
        string? PhaseId,
        long TriggerOffsetMs,
        long LeadMs,
        MitigationSkillSpec Skill);

    /// <summary>阶段图最短路径可达性计算器（用于验证最坏情况下的技能 CD 冷却是否足够）。</summary>
    internal sealed class PhaseGraphNavigator
    {
        private readonly Dictionary<string, int> _indexById;
        private readonly long[] _minPhaseDurations;
        private readonly long[,] _minInterPhaseMs;

        private PhaseGraphNavigator(
            Dictionary<string, int> indexById,
            long[] minPhaseDurations,
            long[,] minInterPhaseMs)
        {
            _indexById = indexById;
            _minPhaseDurations = minPhaseDurations;
            _minInterPhaseMs = minInterPhaseMs;
        }

        public int PhaseCount => Math.Max(1, _indexById.Count);

        public static PhaseGraphNavigator Build(TimelineSchedule schedule)
        {
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            if (schedule.PhaseGraph is not { } graph)
                return new PhaseGraphNavigator(indexById, [], new long[0, 0]);

            var n = graph.Phases.Count;
            var durations = new long[n];
            var dist = new long[n, n];

            for (var i = 0; i < n; i++)
            {
                indexById[graph.Phases[i].Id] = i;
                durations[i] = ComputeMinDuration(graph.Phases[i]);
                for (var j = 0; j < n; j++)
                    dist[i, j] = long.MaxValue;
            }

            // 边 (u -> v) 的中间阶段耗时（不含 u 的自身阶段内剩余时间和 v 的目标偏移）。
            for (var u = 0; u < n; u++)
            {
                foreach (var tr in graph.Phases[u].Transitions)
                {
                    if (indexById.TryGetValue(tr.TargetPhaseId, out var v))
                        dist[u, v] = 0L;
                }
            }

            // Floyd-Warshall 求任意阶段对之间经过中间阶段的最小耗时。
            for (var k = 0; k < n; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    if (dist[i, k] == long.MaxValue)
                        continue;
                    for (var j = 0; j < n; j++)
                    {
                        if (dist[k, j] == long.MaxValue)
                            continue;
                        var cand = dist[i, k] + durations[k] + dist[k, j];
                        if (cand < dist[i, j])
                            dist[i, j] = cand;
                    }
                }
            }

            return new PhaseGraphNavigator(indexById, durations, dist);
        }

        public bool TryMinElapsedMs(
            string? fromPhaseId,
            long fromOffsetMs,
            string? toPhaseId,
            long toOffsetMs,
            out long minElapsedMs)
        {
            if (fromPhaseId is null || toPhaseId is null || _indexById.Count == 0)
            {
                if (toOffsetMs >= fromOffsetMs)
                {
                    minElapsedMs = toOffsetMs - fromOffsetMs;
                    return true;
                }
                minElapsedMs = 0;
                return false;
            }

            if (!_indexById.TryGetValue(fromPhaseId, out var u) || !_indexById.TryGetValue(toPhaseId, out var v))
            {
                minElapsedMs = 0;
                return false;
            }

            if (u == v)
            {
                if (toOffsetMs >= fromOffsetMs)
                {
                    minElapsedMs = toOffsetMs - fromOffsetMs;
                    return true;
                }

                // 若该阶段可通过环路重入，也计入环路最短时间。
                if (_minInterPhaseMs[u, u] != long.MaxValue)
                {
                    var tail = Math.Max(0L, _minPhaseDurations[u] - fromOffsetMs);
                    minElapsedMs = tail + _minInterPhaseMs[u, u] + toOffsetMs;
                    return true;
                }

                minElapsedMs = 0;
                return false;
            }

            var mid = _minInterPhaseMs[u, v];
            if (mid == long.MaxValue)
            {
                minElapsedMs = 0;
                return false;
            }

            var remainInFrom = Math.Max(0L, _minPhaseDurations[u] - fromOffsetMs);
            minElapsedMs = remainInFrom + mid + toOffsetMs;
            return true;
        }

        private static long ComputeMinDuration(TimelinePhase phase)
        {
            // 可跳过尾巴不能为下一阶段提供保证可用的冷却时间。
            var maxEvent = phase.Events.Where(static e => !e.Skippable).Select(static e => e.OffsetMs).DefaultIfEmpty().Max();
            var maxWin = phase.Windows.Count > 0 ? phase.Windows.Max(static w => w.OffsetMs + w.DurationMs) : 0L;
            var firstTime = phase.Transitions
                .Where(static t => t.Trigger.Kind == TimelinePhaseTriggerKind.Time)
                .Select(static t => t.Trigger.AtMs)
                .DefaultIfEmpty(long.MaxValue)
                .Min();
            // 固定时间边是最迟离场上限，不给更早的读条/退场路径额外加时。
            if (firstTime != long.MaxValue && phase.Transitions.All(static t => t.Trigger.Kind == TimelinePhaseTriggerKind.Time))
                return firstTime;
            return Math.Min(firstTime, Math.Max(maxEvent, maxWin));
        }
    }
}
