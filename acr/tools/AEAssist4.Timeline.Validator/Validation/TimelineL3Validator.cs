using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Job;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>
/// L3 校验器（ACR 能力绑定与静态 CD 推演）：
/// 1. 对照 <see cref="AcrCapabilityManifest"/> 校验全部 <c>mutationKey</c>、<c>command</c>、<c>hotkeyKey</c>、
///    <c>actionKey</c>、<c>fact</c> 与 <c>jobGauge</c> 字段；
/// 2. 在 <see cref="TimelinePhaseGraph"/> 全路径最短时间下校验所有减伤与爆发药的 CD 可达性（含乱序池双向与互斥组）；
/// 3. 检查机制种类（<c>effectiveAgainst</c>）与伤害属性（<c>damageType</c>）错配；
/// 4. 告警与不可选中/免疫停手窗严重重叠的爆发窗口。
/// </summary>
public static class TimelineL3Validator
{
    private const long DefaultPotionCooldownMs = 270_000;

    private static readonly Dictionary<string, (long CooldownMs, long DurationMs, string Scope, string[] EffectiveAgainst, string[] EffectiveDamageTypes, string? ExclusivityGroup, string? RecastGroup, int Charges)> BuiltInMitigations =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["mit.party.troubadour"] = (90_000, 15_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], "ranged-party-mit", null, 1),
            ["mit.party.natures_minne"] = (120_000, 15_000, "party", ["Bleed", "MultiHit", "Raidwide"], [], null, null, 1),
            ["mit.party.tactician"] = (90_000, 15_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], "ranged-party-mit", null, 1),
            ["mit.party.dismantle"] = (120_000, 10_000, "party", ["Raidwide", "MultiHit", "Bleed", "TankBuster", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.reprisal"] = (60_000, 15_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.shake_it_off"] = (90_000, 30_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], "war-shake-personal", null, 1),
            ["mit.self.bloodwhetting"] = (25_000, 8_000, "self", ["TankBuster"], [], "war-shake-personal", "war-intuition", 1),
            ["mit.ally.nascent_flash"] = (25_000, 8_000, "ally", ["TankBuster"], [], null, "war-intuition", 1),
            ["mit.self.rampart"] = (90_000, 20_000, "self", ["TankBuster"], [], null, null, 1),
            ["mit.self.vengeance"] = (120_000, 15_000, "self", ["TankBuster"], [], "war-shake-personal", null, 1),
            ["mit.self.thrill"] = (90_000, 10_000, "self", ["TankBuster"], [], "war-shake-personal", null, 1),
            ["mit.self.holmgang"] = (240_000, 10_000, "self", ["TankBuster"], [], null, null, 1),
            ["mit.party.divine_veil"] = (90_000, 30_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.passage_of_arms"] = (120_000, 18_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack"], [], null, null, 1),
            ["mit.self.sheltron"] = (5_000, 8_000, "self", ["TankBuster"], [], null, null, 1),
            ["mit.self.sentinel"] = (120_000, 15_000, "self", ["TankBuster"], [], "pld-major-self", null, 1),
            ["mit.self.hallowed_ground"] = (420_000, 10_000, "self", ["TankBuster"], [], "pld-major-self", null, 1),
            ["mit.ally.intervention"] = (10_000, 8_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.cover"] = (120_000, 12_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.party.temperance"] = (120_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.liturgy"] = (180_000, 20_000, "party", ["MultiHit", "Bleed", "Raidwide"], [], null, null, 1),
            ["mit.party.plenary"] = (60_000, 10_000, "party", ["Raidwide", "MultiHit", "Stack", "Spread"], [], null, null, 1),
            ["mit.ally.aquaveil"] = (60_000, 8_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.benison"] = (30_000, 15_000, "ally", ["TankBuster"], [], null, null, 2),
            ["mit.party.collective_unconscious"] = (60_000, 10_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.neutral_sect"] = (120_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.macrocosmos"] = (180_000, 15_000, "party", ["MultiHit", "Bleed", "Raidwide"], [], null, null, 1),
            ["mit.party.earthly_star"] = (60_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.ally.exaltation"] = (60_000, 8_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.celestial_intersection"] = (30_000, 30_000, "ally", ["TankBuster"], [], null, null, 2),
            ["mit.party.sacred_soil"] = (30_000, 15_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.fey_illumination"] = (120_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.seraph"] = (120_000, 30_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.seraphism"] = (180_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.expedient"] = (120_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.ally.excogitation"] = (45_000, 45_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.protraction"] = (60_000, 10_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.party.kerachole"] = (30_000, 15_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.holos"] = (120_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.party.panhaima"] = (120_000, 15_000, "party", ["MultiHit", "Bleed", "Raidwide", "Spread"], [], null, null, 1),
            ["mit.party.philosophia"] = (180_000, 20_000, "party", ["Raidwide", "MultiHit", "Bleed", "Stack", "Spread"], [], null, null, 1),
            ["mit.ally.taurochole"] = (45_000, 15_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.haima"] = (120_000, 15_000, "ally", ["TankBuster"], [], null, null, 1),
            ["mit.ally.krasis"] = (60_000, 10_000, "ally", ["TankBuster"], [], null, null, 1),
            ["util.anti_kb"] = (120_000, 6_000, "self", ["Knockback"], [], null, null, 1),
            ["mit.party.feint"] = (90_000, 15_000, "party", ["Raidwide", "MultiHit", "TankBuster", "Stack", "Spread"], ["Physical"], null, null, 1),
            ["mit.party.addle"] = (90_000, 15_000, "party", ["Raidwide", "MultiHit", "TankBuster", "Stack", "Spread"], ["Magical"], null, null, 1),
            ["mit.self.manaward"] = (120_000, 20_000, "self", ["TankBuster", "Raidwide", "Stack", "Spread", "MultiHit"], [], null, null, 1),
            ["mit.self.tengentsu"] = (15_000, 4_000, "self", ["TankBuster", "Raidwide", "Stack", "Spread", "MultiHit"], [], null, null, 1),
            ["mit.self.dark_mind"] = (60_000, 10_000, "self", ["TankBuster", "Raidwide"], ["Magical"], null, null, 1),
            ["mit.self.camouflage"] = (90_000, 20_000, "self", ["TankBuster"], ["Physical"], null, null, 1),
            ["mit.self.bulwark"] = (90_000, 10_000, "self", ["TankBuster"], ["Physical"], null, null, 1),
        };

    /// <summary>执行 L3 能力绑定与静态 CD 推演校验。</summary>
    public static List<ValidationFinding> Validate(
        ParsedValidationContext context,
        TimelinePublication? publication,
        AcrCapabilityManifest? manifest,
        JobProfileDocument? explicitProfile,
        string? jobOrigin)
    {
        var findings = new List<ValidationFinding>();
        if (context.JobRoot is not { } jobRoot || string.IsNullOrWhiteSpace(context.AcrId))
            return findings;

        var origin = jobOrigin ?? "<job>";
        var acrId = context.AcrId!;

        if (manifest is null)
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L3,
                ValidationSeverity.Error,
                "L3-MISSING-CAPABILITY-MANIFEST",
                $"No AcrCapabilityManifest could be resolved for acrId '{acrId}'. Supply --capabilities or --acr-dir.",
                origin));
            return findings;
        }

        if (!string.Equals(manifest.AcrId, acrId, StringComparison.Ordinal))
        {
            findings.Add(new ValidationFinding(
                ValidationLevel.L3,
                ValidationSeverity.Error,
                "L3-CAPABILITY-ACRID-MISMATCH",
                $"Capability manifest acrId '{manifest.AcrId}' does not match timeline acrId '{acrId}'.",
                origin));
        }

        // 若未传入 lower 结果，则现场下沉一次用于静态节点遍历。
        if (publication is null)
        {
            try
            {
                publication = TimelineJobLowering.Lower(jobRoot, context.Schedule, PackageSessionKey.Create(acrId), origin);
            }
            catch (FormatException ex)
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L3,
                    ValidationSeverity.Error,
                    "L3-LOWERING-FAILED",
                    ex.Message,
                    origin));
                return findings;
            }
        }

        // 1. 能力清单引用校验。
        ValidateCapabilityBindings(publication.Root, jobRoot, manifest, origin, findings);

        // 2. 减伤与爆发药 CD 可达性、互斥组、机制种类与伤害属性匹配校验。
        var profile = explicitProfile ?? TryLoadDefaultProfile(acrId);
        var schedule = publication.Schedule ?? context.Schedule;
        if (schedule is not null)
        {
            ValidateMitigationPlan(jobRoot, publication.Root, schedule, profile, origin, findings);
            ValidatePotionCooldowns(jobRoot, publication.Root, schedule, profile, origin, findings);
            ValidateBurstDowntimeOverlap(jobRoot, schedule, origin, findings);
        }

        return findings;
    }

    private static void ValidateCapabilityBindings(
        TimelineNode rootNode,
        JsonElement jobRoot,
        AcrCapabilityManifest manifest,
        string origin,
        List<ValidationFinding> findings)
    {
        var mutationKeys = new HashSet<string>(manifest.MutationKeys, StringComparer.Ordinal);
        var commandNames = new HashSet<string>(manifest.CommandNames, StringComparer.Ordinal);
        var hotkeyKeys = new HashSet<string>(manifest.HotkeyKeys, StringComparer.Ordinal);
        var actionKeys = new HashSet<string>(manifest.ActionKeys, StringComparer.Ordinal);
        var factNames = new HashSet<string>(manifest.FactNames, StringComparer.Ordinal);
        var gaugeFields = new HashSet<string>(manifest.JobGaugeFields, StringComparer.Ordinal);

        WalkNode(rootNode, origin, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, gaugeFields, findings);

        if (jobRoot.TryGetProperty("mitigationPlan", out var mitEl) && mitEl.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var entry in mitEl.EnumerateArray())
            {
                if (entry.TryGetProperty("actionKey", out var akEl) && akEl.ValueKind == JsonValueKind.String)
                {
                    var actionKey = akEl.GetString()!;
                    if (!actionKeys.Contains(actionKey))
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L3,
                            ValidationSeverity.Error,
                            "L3-UNKNOWN-ACTION",
                            $"mitigationPlan[{idx}] references undeclared actionKey '{actionKey}' for '{manifest.AcrId}'.",
                            $"{origin}#mitigationPlan[{idx}]"));
                    }
                }
                idx++;
            }
        }
    }

    private static void WalkNode(
        TimelineNode node,
        string origin,
        HashSet<string> mutationKeys,
        HashSet<string> commandNames,
        HashSet<string> hotkeyKeys,
        HashSet<string> actionKeys,
        HashSet<string> factNames,
        HashSet<string> gaugeFields,
        List<ValidationFinding> findings)
    {
        switch (node)
        {
            case TimelineActionNode actionNode:
                foreach (var act in actionNode.Actions)
                {
                    switch (act)
                    {
                        case SettingMutationAction mut when !mutationKeys.Contains(mut.MutationKey):
                            findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-MUTATION",
                                $"Timeline references undeclared mutationKey '{mut.MutationKey}'.", origin));
                            break;
                        case NamedCommandInvocationAction cmd when !commandNames.Contains(cmd.Name):
                            findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-COMMAND",
                                $"Timeline references undeclared command '{cmd.Name}'.", origin));
                            break;
                        case HotkeyInvocationAction hk when !hotkeyKeys.Contains(hk.HotkeyKey):
                            findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-HOTKEY",
                                $"Timeline references undeclared hotkeyKey '{hk.HotkeyKey}'.", origin));
                            break;
                    }
                }
                break;

            case TimelineWaitNode waitNode:
                WalkCondition(waitNode.Condition, origin, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineConfirmedNode confirmed when !actionKeys.Contains(confirmed.ActionKey.Value):
                findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-ACTION",
                    $"Timeline confirmation references undeclared actionKey '{confirmed.ActionKey.Value}'.", origin));
                break;

            case TimelineScopeNode scope:
                foreach (var child in scope.Children)
                    WalkNode(child, origin, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineSequenceNode seq:
                foreach (var c in seq.Children)
                    WalkNode(c, origin, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineParallelNode par:
                foreach (var c in par.Children)
                    WalkNode(c, origin, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineLoopNode loop:
                foreach (var c in loop.Children)
                    WalkNode(c, origin, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, gaugeFields, findings);
                break;
        }
    }

    private static void WalkCondition(
        TimelineCondition condition,
        string origin,
        HashSet<string> actionKeys,
        HashSet<string> factNames,
        HashSet<string> gaugeFields,
        List<ValidationFinding> findings)
    {
        switch (condition)
        {
            case TimelineActionCondition act when !actionKeys.Contains(act.ActionKey.Value):
                findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-ACTION",
                    $"Timeline condition references undeclared actionKey '{act.ActionKey.Value}'.", origin));
                break;

            case TimelineFactCondition fact when !factNames.Contains(fact.Name):
                findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-FACT",
                    $"Timeline condition references undeclared fact '{fact.Name}'.", origin));
                break;

            case TimelineJobGaugeCondition gauge when !gaugeFields.Contains(gauge.Field):
                findings.Add(new ValidationFinding(ValidationLevel.L3, ValidationSeverity.Error, "L3-UNKNOWN-GAUGE-FIELD",
                    $"Timeline condition references undeclared jobGauge field '{gauge.Field}'.", origin));
                break;

            case TimelineNotCondition not:
                WalkCondition(not.Operand, origin, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineAllCondition all:
                foreach (var op in all.Operands)
                    WalkCondition(op, origin, actionKeys, factNames, gaugeFields, findings);
                break;

            case TimelineAnyCondition any:
                foreach (var op in any.Operands)
                    WalkCondition(op, origin, actionKeys, factNames, gaugeFields, findings);
                break;
        }
    }

    private static void ValidateMitigationPlan(
        JsonElement jobRoot,
        TimelineNode rootNode,
        TimelineSchedule schedule,
        JobProfileDocument? profile,
        string origin,
        List<ValidationFinding> findings)
    {
        var eventLookup = BuildEventLookup(schedule);
        var navigator = JobTimelineGenerator.PhaseGraphNavigator.Build(schedule);
        var entries = new List<ResolvedMitigationUse>();
        var loweredPlanMultiset = new Dictionary<(string PhaseKey, long OffsetMs, string Command), int>(
            EqualityComparer<(string PhaseKey, long OffsetMs, string Command)>.Create(
                static (a, b) => a.OffsetMs == b.OffsetMs
                    && string.Equals(a.PhaseKey, b.PhaseKey, StringComparison.Ordinal)
                    && string.Equals(a.Command, b.Command, StringComparison.OrdinalIgnoreCase),
                static x => HashCode.Combine(x.PhaseKey, x.OffsetMs, StringComparer.OrdinalIgnoreCase.GetHashCode(x.Command))));

        if (jobRoot.TryGetProperty("mitigationPlan", out var mitEl) && mitEl.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var item in mitEl.EnumerateArray())
            {
                var eventId = item.GetProperty("eventId").GetString()!;
                if (!eventLookup.TryGetValue(eventId, out var resolved))
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L3,
                        ValidationSeverity.Error,
                        "L3-UNKNOWN-EVENT",
                        $"mitigationPlan[{idx}] references unknown eventId '{eventId}'.",
                        $"{origin}#mitigationPlan[{idx}]"));
                    idx++;
                    continue;
                }

                var leadMs = item.TryGetProperty("leadMs", out var leadEl) && leadEl.ValueKind != JsonValueKind.Null
                    ? leadEl.GetInt64()
                    : 0L;
                var offsetMs = item.TryGetProperty("offsetMs", out var offEl) && offEl.ValueKind != JsonValueKind.Null
                    ? offEl.GetInt64()
                    : resolved.Event.OffsetMs;
                var triggerOffsetMs = Math.Max(0L, offsetMs - leadMs);
                var phaseId = item.TryGetProperty("phaseId", out var phaseEl) && phaseEl.ValueKind != JsonValueKind.Null
                    ? phaseEl.GetString()
                    : resolved.PhaseId;

                var command = item.TryGetProperty("command", out var cmdEl) && cmdEl.ValueKind == JsonValueKind.String
                    ? cmdEl.GetString()!
                    : item.TryGetProperty("setting", out var setEl) && setEl.ValueKind == JsonValueKind.String
                        ? setEl.GetString()!
                        : item.TryGetProperty("hotkey", out var hkEl) && hkEl.ValueKind == JsonValueKind.String
                            ? hkEl.GetString()!
                            : string.Empty;

                var meta = ResolveMitigationMetadata(command, profile);
                var entryOrigin = $"{origin}#mitigationPlan[{idx}]";
                ValidateMitigationAgainstEvent(command, meta, resolved.Event, eventId, entryOrigin, findings);

                entries.Add(new ResolvedMitigationUse(entries.Count, eventId, phaseId, triggerOffsetMs, command, meta, entryOrigin));
                var multisetKey = (phaseId ?? string.Empty, triggerOffsetMs, command);
                loweredPlanMultiset[multisetKey] = loweredPlanMultiset.GetValueOrDefault(multisetKey) + 1;
                idx++;
            }
        }

        CollectRootMitigationUses(rootNode, eventLookup, profile, origin, loweredPlanMultiset, entries, findings);
        if (entries.Count == 0)
            return;

        // 1. 互斥组重叠检查。
        for (var i = 0; i < entries.Count; i++)
        {
            var a = entries[i];
            if (a.Meta is null || a.Meta.ExclusivityGroup is null || a.Meta.DurationMs <= 0)
                continue;

            for (var j = 0; j < entries.Count; j++)
            {
                if (i == j)
                    continue;
                var b = entries[j];
                if (b.Meta is null
                    || !string.Equals(a.Meta.ExclusivityGroup, b.Meta.ExclusivityGroup, StringComparison.Ordinal)
                    || string.Equals(a.Command, b.Command, StringComparison.Ordinal))
                {
                    continue;
                }

                if (navigator.TryMinElapsedMs(a.PhaseId, a.TriggerOffsetMs, b.PhaseId, b.TriggerOffsetMs, out var gapMs)
                    && gapMs < a.Meta.DurationMs)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L3,
                        ValidationSeverity.Warning,
                        "L3-EXCLUSIVITY-OVERLAP",
                        $"Exclusivity group '{a.Meta.ExclusivityGroup}' overlap between '{a.Command}' ({a.EventId}) and '{b.Command}' ({b.EventId}) with gap {gapMs}ms < duration {a.Meta.DurationMs}ms.",
                        b.SourceOrigin));
                }
            }
        }

        // 2. 最坏路径 CD 可达性检查（支持多充能层数 charges、乱序池双向与共享复唱组）。
        var groups = new Dictionary<string, List<ResolvedMitigationUse>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.Meta is null || entry.Meta.CooldownMs <= 0)
                continue;

            var groupKey = entry.Meta.RecastGroup is { Length: > 0 } rg ? $"rg:{rg}" : $"cmd:{entry.Command}";
            if (!groups.TryGetValue(groupKey, out var list))
            {
                list = [];
                groups[groupKey] = list;
            }
            list.Add(entry);
        }

        foreach (var group in groups.Values)
        {
            if (group.Count <= 1)
                continue;

            var charges = Math.Max(1, group[0].Meta!.Charges);
            var cooldownMs = group[0].Meta!.CooldownMs;
            if (charges == 1)
            {
                for (var i = 0; i < group.Count; i++)
                {
                    var a = group[i];
                    for (var j = 0; j < group.Count; j++)
                    {
                        if (i == j)
                            continue;
                        var b = group[j];
                        if (navigator.TryMinElapsedMs(a.PhaseId, a.TriggerOffsetMs, b.PhaseId, b.TriggerOffsetMs, out var gapMs)
                            && gapMs < cooldownMs)
                        {
                            findings.Add(new ValidationFinding(
                                ValidationLevel.L3,
                                ValidationSeverity.Error,
                                "L3-CD-CONFLICT",
                                $"Cooldown conflict for '{b.Command}': min elapsed from '{a.PhaseId ?? "global"}@{a.TriggerOffsetMs}ms' ({a.EventId}) to '{b.PhaseId ?? "global"}@{b.TriggerOffsetMs}ms' ({b.EventId}) is {gapMs}ms < cooldown {cooldownMs}ms.",
                                b.SourceOrigin));
                        }
                    }
                }
            }
            else if (group.Count > charges)
            {
                ValidateMultiChargeGroup(group, charges, cooldownMs, navigator, findings);
            }
        }
    }

    private static void ValidateMultiChargeGroup(
        List<ResolvedMitigationUse> group,
        int charges,
        long cooldownMs,
        JobTimelineGenerator.PhaseGraphNavigator navigator,
        List<ValidationFinding> findings)
    {
        const int MaxVisitsPerStart = 10_000;
        var count = group.Count;
        var reportedTargets = new HashSet<int>();
        var visited = new bool[count];
        var bestElapsed = new long[count * count];

        for (var i = 0; i < count; i++)
        {
            Array.Fill(bestElapsed, long.MaxValue);
            var visits = 0;
            visited[i] = true;
            Dfs(i, i, 0, 0L, ref visits);
            visited[i] = false;
            if (reportedTargets.Count == count)
                break;
        }

        void Dfs(int startIdx, int currentIdx, int steps, long accumulatedMs, ref int visits)
        {
            if (++visits > MaxVisitsPerStart)
                return;

            if (steps >= charges)
            {
                var requiredMs = (steps - charges + 1) * cooldownMs;
                var start = group[startIdx];
                var end = group[currentIdx];
                var effectiveGap = accumulatedMs;
                if (navigator.TryMinElapsedMs(start.PhaseId, start.TriggerOffsetMs, end.PhaseId, end.TriggerOffsetMs, out var directGap))
                    effectiveGap = Math.Max(effectiveGap, directGap);

                if (effectiveGap < requiredMs)
                {
                    if (reportedTargets.Add(end.Index))
                    {
                        findings.Add(new ValidationFinding(
                            ValidationLevel.L3,
                            ValidationSeverity.Error,
                            "L3-CD-CONFLICT",
                            $"Cooldown conflict for {charges}-charge '{end.Command}': {steps + 1} uses between '{start.PhaseId ?? "global"}@{start.TriggerOffsetMs}ms' ({start.EventId}) and '{end.PhaseId ?? "global"}@{end.TriggerOffsetMs}ms' ({end.EventId}) span {effectiveGap}ms < required {requiredMs}ms.",
                            end.SourceOrigin));
                    }
                    return;
                }
            }

            var nextSteps = steps + 1;
            if (nextSteps >= count)
                return;

            var cur = group[currentIdx];
            for (var nextIdx = 0; nextIdx < count; nextIdx++)
            {
                if (visited[nextIdx])
                    continue;
                var next = group[nextIdx];
                if (!navigator.TryMinElapsedMs(cur.PhaseId, cur.TriggerOffsetMs, next.PhaseId, next.TriggerOffsetMs, out var stepGap))
                    continue;
                if (stepGap == 0 && next.Index <= cur.Index)
                    continue;

                var nextElapsed = accumulatedMs + stepGap;
                var stateIdx = (nextIdx * count) + nextSteps;
                if (nextElapsed >= bestElapsed[stateIdx])
                    continue;
                bestElapsed[stateIdx] = nextElapsed;

                visited[nextIdx] = true;
                Dfs(startIdx, nextIdx, nextSteps, nextElapsed, ref visits);
                visited[nextIdx] = false;
            }
        }
    }

    private static void ValidateMitigationAgainstEvent(
        string command,
        MitigationSkillMeta? meta,
        TimelineEncounterEvent encounterEvent,
        string eventId,
        string entryOrigin,
        List<ValidationFinding> findings)
    {
        if (meta is null)
            return;

        if (meta.EffectiveDamageTypes.Count > 0 && encounterEvent.DamageType != TimelineDamageType.Unknown)
        {
            var dmgName = encounterEvent.DamageType.ToString();
            if (!meta.EffectiveDamageTypes.Contains(dmgName, StringComparer.OrdinalIgnoreCase))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L3,
                    ValidationSeverity.Error,
                    "L3-DAMAGE-TYPE-MISMATCH",
                    $"Mitigation '{command}' (effectiveDamageTypes=[{string.Join(",", meta.EffectiveDamageTypes)}]) does not mitigate {encounterEvent.DamageType} event '{eventId}'.",
                    entryOrigin));
            }
        }

        if (meta.EffectiveAgainst.Count > 0)
        {
            var kindName = encounterEvent.Kind.ToString();
            if (!meta.EffectiveAgainst.Contains(kindName, StringComparer.OrdinalIgnoreCase))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L3,
                    ValidationSeverity.Error,
                    "L3-EFFECTIVE-AGAINST-MISMATCH",
                    $"Mitigation '{command}' (effectiveAgainst=[{string.Join(",", meta.EffectiveAgainst)}]) is mismatched for {encounterEvent.Kind}/{encounterEvent.DamageType} event '{eventId}'.",
                    entryOrigin));
            }
        }
    }

    private static void CollectRootMitigationUses(
        TimelineNode rootNode,
        Dictionary<string, (TimelineEncounterEvent Event, string? PhaseId)> eventLookup,
        JobProfileDocument? profile,
        string origin,
        Dictionary<(string PhaseKey, long OffsetMs, string Command), int> loweredPlanMultiset,
        List<ResolvedMitigationUse> entries,
        List<ValidationFinding> findings)
    {
        void Walk(TimelineNode node, string? currentPhaseId, long? currentStartMs, long? currentEndMs)
        {
            switch (node)
            {
                case TimelineScopeNode scope:
                    WalkOrdered(scope.Children, currentPhaseId, currentStartMs, currentEndMs);
                    break;

                case TimelineSequenceNode seq:
                    WalkOrdered(seq.Children, currentPhaseId, currentStartMs, currentEndMs);
                    break;

                case TimelineLoopNode loop:
                    WalkOrdered(loop.Children, currentPhaseId, currentStartMs, currentEndMs);
                    break;

                case TimelineParallelNode par:
                    foreach (var child in par.Children)
                        Walk(child, currentPhaseId, currentStartMs, currentEndMs);
                    break;

                case TimelineActionNode act:
                    RecordActionMitigations(act, currentPhaseId, currentStartMs, currentEndMs);
                    break;
            }
        }

        void WalkOrdered(IReadOnlyList<TimelineNode> children, string? inheritedPhaseId, long? inheritedStartMs, long? inheritedEndMs)
        {
            var phase = inheritedPhaseId;
            var start = inheritedStartMs;
            var end = inheritedEndMs;
            foreach (var child in children)
            {
                if (child is TimelineWaitNode wait)
                {
                    var extracted = TryExtractPhaseAndWindow(wait.Condition);
                    if (extracted.PhaseId is not null)
                    {
                        if (!string.Equals(phase, extracted.PhaseId, StringComparison.Ordinal))
                        {
                            start = 0;
                            end = 0;
                        }
                        phase = extracted.PhaseId;
                    }
                    if (extracted.StartMs is not null)
                    {
                        start = extracted.StartMs;
                        end = extracted.EndMs;
                    }
                }
                else if (child is TimelineActionNode act)
                {
                    RecordActionMitigations(act, phase, start, end);
                }
                else
                {
                    Walk(child, phase, start, end);
                }
            }
        }

        void RecordActionMitigations(TimelineActionNode act, string? phaseId, long? startMs, long? endMs)
        {
            if (startMs is not { } triggerOffsetMs)
                return;

            foreach (var trigger in act.Actions)
            {
                if (trigger is not NamedCommandInvocationAction cmd)
                    continue;

                var meta = ResolveMitigationMetadata(cmd.Name, profile);
                if (meta is null && !cmd.Name.StartsWith("mit.", StringComparison.OrdinalIgnoreCase))
                    continue;

                var multisetKey = (phaseId ?? string.Empty, triggerOffsetMs, cmd.Name);
                if (loweredPlanMultiset.TryGetValue(multisetKey, out var remaining) && remaining > 0)
                {
                    loweredPlanMultiset[multisetKey] = remaining - 1;
                    continue;
                }

                var matchedEvent = TryMatchRootWindowEvent(eventLookup, phaseId, triggerOffsetMs, endMs);
                var eventLabel = matchedEvent?.Id ?? $"root@{triggerOffsetMs}ms";
                var entryOrigin = $"{origin}#root";
                if (matchedEvent is not null)
                    ValidateMitigationAgainstEvent(cmd.Name, meta, matchedEvent, matchedEvent.Id, entryOrigin, findings);

                entries.Add(new ResolvedMitigationUse(entries.Count, eventLabel, phaseId, triggerOffsetMs, cmd.Name, meta, entryOrigin));
            }
        }

        Walk(rootNode, null, null, null);
    }

    private static TimelineEncounterEvent? TryMatchRootWindowEvent(
        Dictionary<string, (TimelineEncounterEvent Event, string? PhaseId)> eventLookup,
        string? phaseId,
        long startMs,
        long? endMs)
    {
        if (endMs is not { } winEnd || winEnd <= startMs)
            return null;

        TimelineEncounterEvent? fallback = null;
        foreach (var (ev, evPhaseId) in eventLookup.Values)
        {
            if (!string.Equals(evPhaseId, phaseId, StringComparison.Ordinal))
                continue;

            if (ev.OffsetMs >= startMs && ev.OffsetMs < winEnd)
                return ev;

            if (fallback is null && ev.ImpactAtMs >= startMs && ev.OffsetMs <= winEnd)
                fallback = ev;
        }

        return fallback;
    }

    private static (string? PhaseId, long? StartMs, long? EndMs) TryExtractPhaseAndWindow(TimelineCondition condition)
    {
        switch (condition)
        {
            case TimelinePhaseCondition phase when phase.Fact == TimelinePhaseFact.PhaseId && phase.Operator == TimelineCompareOperator.Equal:
                return (phase.PhaseId, null, null);
            case TimelinePhaseCondition phase when phase.Fact == TimelinePhaseFact.PhaseElapsedMs && phase.Operator is TimelineCompareOperator.GreaterOrEqual or TimelineCompareOperator.Greater:
                return (null, phase.Value, null);
            case TimelinePhaseCondition phase when phase.Fact == TimelinePhaseFact.PhaseElapsedMs && phase.Operator is TimelineCompareOperator.Less or TimelineCompareOperator.LessOrEqual:
                return (null, null, phase.Value);
            case TimelineEncounterCondition enc when enc.Fact == TimelineEncounterFact.CombatElapsedMs && enc.Operator is TimelineCompareOperator.GreaterOrEqual or TimelineCompareOperator.Greater:
                return (null, enc.Value, null);
            case TimelineEncounterCondition enc when enc.Fact == TimelineEncounterFact.CombatElapsedMs && enc.Operator is TimelineCompareOperator.Less or TimelineCompareOperator.LessOrEqual:
                return (null, null, enc.Value);
            case TimelineAllCondition all:
                string? p = null;
                long? s = null;
                long? e = null;
                foreach (var op in all.Operands)
                {
                    var sub = TryExtractPhaseAndWindow(op);
                    p ??= sub.PhaseId;
                    if (sub.StartMs is { } subS)
                        s = s is null ? subS : Math.Max(s.Value, subS);
                    if (sub.EndMs is { } subE)
                        e = e is null ? subE : Math.Min(e.Value, subE);
                }
                return (p, s, e);
            default:
                return (null, null, null);
        }
    }

    private static void ValidatePotionCooldowns(
        JsonElement jobRoot,
        TimelineNode rootNode,
        TimelineSchedule schedule,
        JobProfileDocument? profile,
        string origin,
        List<ValidationFinding> findings)
    {
        var potionCdMs = profile?.BurstProfile.PotionCooldownMs ?? DefaultPotionCooldownMs;
        var potionUses = new List<(string? PhaseId, long OffsetMs, string Source)>();

        if (jobRoot.TryGetProperty("burstPlan", out var burstEl))
        {
            var windowsEl = burstEl.ValueKind == JsonValueKind.Object && burstEl.TryGetProperty("windows", out var w)
                ? w
                : burstEl;
            if (windowsEl.ValueKind == JsonValueKind.Array)
            {
                var idx = 0;
                foreach (var win in windowsEl.EnumerateArray())
                {
                    if (win.TryGetProperty("action", out var actEl)
                        && actEl.ValueKind == JsonValueKind.String
                        && string.Equals(actEl.GetString(), "potion", StringComparison.OrdinalIgnoreCase))
                    {
                        var phaseId = win.TryGetProperty("phaseId", out var pEl) && pEl.ValueKind == JsonValueKind.String ? pEl.GetString() : null;
                        var offsetMs = win.TryGetProperty("offsetMs", out var oEl) && oEl.ValueKind == JsonValueKind.Number
                            ? oEl.GetInt64()
                            : win.GetProperty("startMs").GetInt64();
                        potionUses.Add((phaseId, offsetMs, $"burstPlan[{idx}]"));
                    }
                    idx++;
                }
            }
        }

        CollectPotionNodeUses(rootNode, currentPhaseId: null, currentOffsetMs: null, potionUses);
        if (potionUses.Count <= 1)
            return;

        var navigator = JobTimelineGenerator.PhaseGraphNavigator.Build(schedule);
        for (var i = 0; i < potionUses.Count; i++)
        {
            for (var j = 0; j < potionUses.Count; j++)
            {
                if (i == j)
                    continue;
                var a = potionUses[i];
                var b = potionUses[j];
                if (navigator.TryMinElapsedMs(a.PhaseId, a.OffsetMs, b.PhaseId, b.OffsetMs, out var gapMs)
                    && gapMs < potionCdMs)
                {
                    findings.Add(new ValidationFinding(
                        ValidationLevel.L3,
                        ValidationSeverity.Error,
                        "L3-POTION-CD-CONFLICT",
                        $"Potion cooldown conflict between {a.Source} and {b.Source}: min elapsed {gapMs}ms < {potionCdMs}ms.",
                        origin));
                }
            }
        }
    }

    private static void CollectPotionNodeUses(
        TimelineNode node,
        string? currentPhaseId,
        long? currentOffsetMs,
        List<(string? PhaseId, long OffsetMs, string Source)> uses)
    {
        switch (node)
        {
            case TimelineScopeNode scope:
                CollectPotionNodeUses(new TimelineSequenceNode(scope.Children), currentPhaseId, currentOffsetMs, uses);
                break;

            case TimelineSequenceNode seq:
                var phase = currentPhaseId;
                var offset = currentOffsetMs;
                foreach (var child in seq.Children)
                {
                    if (child is TimelineWaitNode wait)
                    {
                        var extracted = TryExtractPhaseAndOffset(wait.Condition);
                        if (extracted.PhaseId is not null) phase = extracted.PhaseId;
                        if (extracted.OffsetMs is not null) offset = extracted.OffsetMs;
                    }
                    else if (child is TimelineActionNode act)
                    {
                        foreach (var item in act.Actions)
                        {
                            var isPotion = item switch
                            {
                                NamedCommandInvocationAction cmd => cmd.Name.Contains("potion", StringComparison.OrdinalIgnoreCase),
                                HotkeyInvocationAction hk => hk.HotkeyKey.Contains("potion", StringComparison.OrdinalIgnoreCase),
                                SettingMutationAction mut => mut.MutationKey.Contains("potion", StringComparison.OrdinalIgnoreCase),
                                _ => false,
                            };
                            if (isPotion && offset is { } off)
                                uses.Add((phase, off, "node"));
                        }
                    }
                    else
                    {
                        CollectPotionNodeUses(child, phase, offset, uses);
                    }
                }
                break;

            case TimelineParallelNode par:
                foreach (var child in par.Children)
                    CollectPotionNodeUses(child, currentPhaseId, currentOffsetMs, uses);
                break;

            case TimelineLoopNode loop:
                foreach (var child in loop.Children)
                    CollectPotionNodeUses(child, currentPhaseId, currentOffsetMs, uses);
                break;
        }
    }

    private static (string? PhaseId, long? OffsetMs) TryExtractPhaseAndOffset(TimelineCondition condition)
    {
        switch (condition)
        {
            case TimelinePhaseCondition phase when phase.Fact == TimelinePhaseFact.PhaseId && phase.Operator == TimelineCompareOperator.Equal:
                return (phase.PhaseId, null);
            case TimelinePhaseCondition phase when phase.Fact == TimelinePhaseFact.PhaseElapsedMs && phase.Operator is TimelineCompareOperator.GreaterOrEqual or TimelineCompareOperator.Greater:
                return (null, phase.Value);
            case TimelineEncounterCondition enc when enc.Fact == TimelineEncounterFact.CombatElapsedMs && enc.Operator is TimelineCompareOperator.GreaterOrEqual or TimelineCompareOperator.Greater:
                return (null, enc.Value);
            case TimelineAllCondition all:
                string? p = null;
                long? o = null;
                foreach (var op in all.Operands)
                {
                    var sub = TryExtractPhaseAndOffset(op);
                    p ??= sub.PhaseId;
                    o ??= sub.OffsetMs;
                }
                return (p, o);
            default:
                return (null, null);
        }
    }

    private static void ValidateBurstDowntimeOverlap(
        JsonElement jobRoot,
        TimelineSchedule schedule,
        string origin,
        List<ValidationFinding> findings)
    {
        if (!jobRoot.TryGetProperty("burstPlan", out var burstPlanEl))
            return;

        var windowsEl = burstPlanEl.ValueKind == JsonValueKind.Object && burstPlanEl.TryGetProperty("windows", out var w)
            ? w
            : burstPlanEl;
        if (windowsEl.ValueKind != JsonValueKind.Array)
            return;

        // 与爆发规划共用同一条典型路径。按最少边数搜索会把漏读条的恢复边当成常规路径，跳过退场窗口。
        var downtime = JobTimelineGenerator.TypicalDowntime(schedule);
        if (downtime.Count == 0)
            return;

        var idx = 0;
        foreach (var entry in windowsEl.EnumerateArray())
        {
            var mode = entry.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind == JsonValueKind.String
                ? modeEl.GetString()
                : "allowed";
            if (!string.Equals(mode, "allowed", StringComparison.OrdinalIgnoreCase))
            {
                idx++;
                continue;
            }

            var startMs = entry.GetProperty("startMs").GetInt64();
            var endMs = entry.GetProperty("endMs").GetInt64();
            var duration = endMs - startMs;
            var overlapMs = 0L;
            foreach (var d in downtime)
            {
                var oStart = Math.Max(startMs, d.StartMs);
                var oEnd = Math.Min(endMs, d.EndMs);
                if (oEnd > oStart)
                    overlapMs += oEnd - oStart;
            }

            if (overlapMs >= 3_000L || (duration > 0 && overlapMs * 2 >= duration))
            {
                findings.Add(new ValidationFinding(
                    ValidationLevel.L3,
                    ValidationSeverity.Warning,
                    "L3-BURST-DOWNTIME-OVERLAP",
                    $"Allowed burst window [{startMs},{endMs}) overlaps {overlapMs}ms with untargetable/invulnerable downtime.",
                    $"{origin}#burstPlan[{idx}]"));
            }

            idx++;
        }
    }

    private static MitigationSkillMeta? ResolveMitigationMetadata(string command, JobProfileDocument? profile)
    {
        if (profile is not null)
        {
            var match = profile.MitigationProfile.FirstOrDefault(m => string.Equals(m.Command, command, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                var hasBuiltIn = BuiltInMitigations.TryGetValue(command, out var b);
                string? recastGroup = hasBuiltIn ? b.RecastGroup : null;
                var charges = match.Charges > 1 ? match.Charges : (hasBuiltIn ? Math.Max(1, b.Charges) : 1);
                return new MitigationSkillMeta(
                    match.CooldownMs,
                    match.DurationMs,
                    match.Scope,
                    match.EffectiveAgainst,
                    match.EffectiveDamageTypes,
                    match.ExclusivityGroup,
                    recastGroup,
                    charges);
            }
        }

        if (BuiltInMitigations.TryGetValue(command, out var builtIn))
        {
            return new MitigationSkillMeta(
                builtIn.CooldownMs,
                builtIn.DurationMs,
                builtIn.Scope,
                builtIn.EffectiveAgainst,
                builtIn.EffectiveDamageTypes,
                builtIn.ExclusivityGroup,
                builtIn.RecastGroup,
                Math.Max(1, builtIn.Charges));
        }

        return null;
    }

    private static JobProfileDocument? TryLoadDefaultProfile(string acrId)
    {
        var shortName = acrId switch
        {
            "ai.bard" => "bard",
            "ai.mch" => "machinist",
            "ai.war" => "warrior",
            "ai.pld" => "paladin",
            "ai.whm" => "whitemage",
            "ai.sch" => "scholar",
            "ai.ast" => "astrologian",
            "ai.sge" => "sage",
            "ai.blm" => "blackmage",
            "ai.sam" => "samurai",
            _ => null,
        };

        if (shortName is null)
            return null;

        try
        {
            return JobProfileLoader.Load(shortName);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static Dictionary<string, (TimelineEncounterEvent Event, string? PhaseId)> BuildEventLookup(TimelineSchedule schedule)
    {
        var map = new Dictionary<string, (TimelineEncounterEvent, string?)>(StringComparer.Ordinal);
        foreach (var ev in schedule.Events)
            map[ev.Id] = (ev, ev.PhaseId);

        if (schedule.PhaseGraph is { } graph)
        {
            foreach (var phase in graph.Phases)
            {
                foreach (var ev in phase.Events)
                    map[ev.Id] = (ev, ev.PhaseId ?? phase.Id);
            }
        }

        return map;
    }

    private sealed record MitigationSkillMeta(
        long CooldownMs,
        long DurationMs,
        string Scope,
        IReadOnlyList<string> EffectiveAgainst,
        IReadOnlyList<string> EffectiveDamageTypes,
        string? ExclusivityGroup,
        string? RecastGroup,
        int Charges);

    private sealed record ResolvedMitigationUse(
        int Index,
        string EventId,
        string? PhaseId,
        long TriggerOffsetMs,
        string Command,
        MitigationSkillMeta? Meta,
        string SourceOrigin);
}
