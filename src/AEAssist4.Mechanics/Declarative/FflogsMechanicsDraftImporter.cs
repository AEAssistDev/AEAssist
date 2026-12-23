using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Mechanics;

/// <summary>FFLogs 机制草稿生成选项。</summary>
public sealed class FflogsMechanicsImportOptions
{
    /// <summary>目标副本统一键。</summary>
    public string DutyKey { get; set; } = string.Empty;

    /// <summary>目标 TerritoryType。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>可选可驱散状态索引；提供时从 applydebuff 事件生成 CleanseHint。</summary>
    public FflogsCleanseStatusIndex? CleanseStatusIndex { get; set; }
}

/// <summary>FFLogs 机制草稿生成报告。</summary>
public sealed class FflogsMechanicsImportReport
{
    /// <summary>识别到的玩家 Actor 数。</summary>
    public int PlayerCount { get; internal set; }

    /// <summary>识别到的 Boss Actor 数。</summary>
    public int BossCount { get; internal set; }

    /// <summary>生成的阶段数。</summary>
    public int StageCount { get; internal set; }

    /// <summary>观察到的首领施法事件数。</summary>
    public int BossCastEvents { get; internal set; }

    /// <summary>生成的提示规则数。</summary>
    public int RuleCount { get; internal set; }

    /// <summary>观察到但无法分类的首领技能数。</summary>
    public int UnclassifiedAbilities { get; internal set; }

    /// <summary>根据可驱散状态生成的 CleanseHint 规则数。</summary>
    public int CleanseRules { get; internal set; }

    /// <summary>生成过程中的 ASCII 告警摘要。</summary>
    public List<string> Warnings { get; } = [];
}

/// <summary>FFLogs 机制草稿生成结果。</summary>
public readonly record struct FflogsMechanicsImportResult(
    DutyMechanicsDocument Document,
    FflogsMechanicsImportReport Report);

/// <summary>
/// 从 FFLogs 缓存战斗样本生成机制 JSON 草稿：
/// 根据首领 Cast/伤害目标生成 RaidwideHint / TankBusterHint，结合客户端可驱散状态索引从 applydebuff 生成 CleanseHint；
/// 不推断 AOE 几何、分摊/分散/踩塔/击退等需要人工策略的信息。
/// </summary>
public sealed class FflogsMechanicsDraftImporter
{
    /// <summary>解析 FFLogs 缓存 JSON 并生成机制提示规则草稿。</summary>
    public FflogsMechanicsImportResult Import(string bundleJson, FflogsMechanicsImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(bundleJson))
            throw new ArgumentException("FFLogs bundle JSON cannot be empty.", nameof(bundleJson));
        if (string.IsNullOrWhiteSpace(options.DutyKey))
            throw new ArgumentException("DutyKey must not be empty.", nameof(options));
        if (options.TerritoryId == 0u)
            throw new ArgumentException("TerritoryId must be greater than zero.", nameof(options));

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(
                bundleJson,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"FFLogs bundle is not valid JSON: {ex.Message}", ex);
        }

        if (parsed is not JsonObject root)
            throw new InvalidDataException("FFLogs bundle root node must be a JSON object.");

        var report = new FflogsMechanicsImportReport();
        var players = new Dictionary<long, bool>();
        var bosses = new Dictionary<long, ActorInfo>();
        if (TryGetProperty(root, "actors", out var actorsNode) && actorsNode is JsonArray actors)
        {
            for (var i = 0; i < actors.Count; i++)
            {
                if (actors[i] is not JsonObject actor)
                    continue;
                var id = ReadFirstLong(actor, "id") ?? 0L;
                if (id == 0L)
                    continue;
                var type = ReadFirstString(actor, "type") ?? string.Empty;
                var subType = ReadFirstString(actor, "subType") ?? string.Empty;
                if (string.Equals(type, "Player", StringComparison.OrdinalIgnoreCase))
                {
                    players[id] = IsTankJob(subType);
                    continue;
                }

                if (string.Equals(type, "Boss", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(subType, "Boss", StringComparison.OrdinalIgnoreCase))
                {
                    bosses[id] = new ActorInfo(id, ReadFirstString(actor, "name") ?? $"Boss_{id}");
                }
            }
        }

        report.PlayerCount = players.Count;
        report.BossCount = bosses.Count;
        if (players.Count == 0)
            throw new InvalidDataException("FFLogs bundle contains no Player actors.");
        if (bosses.Count == 0)
            throw new InvalidDataException("FFLogs bundle contains no Boss actors.");

        var bossRanges = new Dictionary<long, (long Start, long End, int EventCount)>();
        var statsByBoss = new Dictionary<long, Dictionary<uint, AbilityStats>>();
        var cleansableStatuses = options.CleanseStatusIndex?.DispellableStatusIds is { Count: > 0 } statusIds
            ? new HashSet<uint>(statusIds)
            : null;
        var debuffsByBoss = new Dictionary<long, HashSet<uint>>();
        if (TryGetProperty(root, "events", out var eventsNode) && eventsNode is JsonArray events)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i] is not JsonObject ev)
                    continue;
                var sourceId = ReadFirstLong(ev, "sourceID", "sourceId");
                if (sourceId is not { } source || !bosses.ContainsKey(source))
                    continue;

                var time = ReadFirstLong(ev, "timestamp") ?? 0L;
                UpdateRange(bossRanges, source, time);
                var type = (ReadFirstString(ev, "type") ?? string.Empty).Trim().ToLowerInvariant();
                var targetId = ReadFirstLong(ev, "targetID", "targetId");
                var abilityId = ReadAbilityId(ev);
                if (cleansableStatuses is not null
                    && (type is "applydebuff" or "applydebuffstack" or "refreshdebuff"))
                {
                    var statusId = NormalizeStatusId(abilityId);
                    if (abilityId != 0u
                        && cleansableStatuses.Contains(statusId)
                        && targetId is { } debuffTarget
                        && players.ContainsKey(debuffTarget))
                    {
                        if (!debuffsByBoss.TryGetValue(source, out var statusSet))
                        {
                            statusSet = [];
                            debuffsByBoss[source] = statusSet;
                        }
                        statusSet.Add(statusId);
                    }
                }
                var isCast = type is "cast" or "begincast";
                var isDamage = type is "damage" or "calculateddamage";
                if (!isCast && !isDamage)
                    continue;

                if (abilityId == 0u)
                    continue;
                if (isCast)
                    report.BossCastEvents++;

                var stats = GetStats(statsByBoss, source, abilityId);
                if (isCast)
                    stats.CastSeen = true;
                if (targetId is { } target && players.TryGetValue(target, out var isTank))
                {
                    stats.PlayerTargets.Add(target);
                    if (isTank)
                        stats.TankTargets.Add(target);
                }
            }
        }

        var bossGroups = new List<(long Start, long End, List<long> BossIds, long PrimaryBossId, int PrimaryEventCount)>();
        foreach (var pair in bossRanges.OrderBy(static p => p.Value.Start))
        {
            if (bossGroups.Count > 0 && pair.Value.Start <= bossGroups[^1].End)
            {
                var group = bossGroups[^1];
                group.End = Math.Max(group.End, pair.Value.End);
                group.BossIds.Add(pair.Key);
                if (pair.Value.EventCount > group.PrimaryEventCount)
                {
                    group.PrimaryBossId = pair.Key;
                    group.PrimaryEventCount = pair.Value.EventCount;
                }
                bossGroups[^1] = group;
            }
            else
            {
                bossGroups.Add((pair.Value.Start, pair.Value.End, [pair.Key], pair.Key, pair.Value.EventCount));
            }
        }
        if (bossGroups.Count < bossRanges.Count)
        {
            report.Warnings.Add(
                $"Merged {bossRanges.Count - bossGroups.Count} overlapping boss actor window(s) into shared mechanics stages.");
        }

        var stages = new List<MechanicStageDef>();
        var bossOrdinal = 0;
        foreach (var group in bossGroups)
        {
            bossOrdinal++;
            var boss = bosses[group.PrimaryBossId];
            var stageId = $"fflogs_{bossOrdinal}_{Sanitize(boss.Name, "boss")}";
            var rules = new List<MechanicRuleDef>();
            var seenRuleIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var bossId in group.BossIds)
            {
                if (!statsByBoss.TryGetValue(bossId, out var abilities))
                    continue;
                foreach (var ability in abilities.OrderBy(static p => p.Key))
                {
                    var stats = ability.Value;
                    if (!stats.CastSeen)
                        continue;
                    MechanicActionKind action;
                    string hintCode;
                    if (stats.PlayerTargets.Count >= 3)
                    {
                        action = MechanicActionKind.RaidwideHint;
                        hintCode = "raidwide";
                    }
                    else if (stats.PlayerTargets.Count is > 0 and <= 2
                        && stats.PlayerTargets.All(stats.TankTargets.Contains))
                    {
                        action = MechanicActionKind.TankBusterHint;
                        hintCode = "tankbuster";
                    }
                    else
                    {
                        report.UnclassifiedAbilities++;
                        continue;
                    }

                    var ruleId = $"fflogs_{bossOrdinal}_{ability.Key}_{hintCode}";
                    if (!seenRuleIds.Add(ruleId))
                        continue;
                    rules.Add(new MechanicRuleDef
                    {
                        RuleId = ruleId,
                        Trigger = new MechanicTriggerDef
                        {
                            Kind = MechanicTriggerKind.CastStarted,
                            Id = ability.Key,
                            SubId = 0u,
                            AfterSec = 0f,
                            SelfOnly = false,
                        },
                        Action = action,
                        Shape = MechanicShapeKind.Circle,
                        OriginSource = MechanicOriginSource.SourceActor,
                        Param1 = 0f,
                        Param2 = 0f,
                        Param3 = 0f,
                        DurationSec = 4f,
                        IsRadial = true,
                        ImmuneCanNegate = true,
                        DangerWeight = 1f,
                        Severity = 3,
                        Priority = 80,
                        HintCode = hintCode,
                        TargetPartyMask = 0xFFUL,
                        StageIndex = 0,
                    });
                }
            }

            if (cleansableStatuses is not null)
            {
                var seenCleanse = new HashSet<uint>();
                foreach (var bossId in group.BossIds)
                {
                    if (!debuffsByBoss.TryGetValue(bossId, out var statusSet))
                        continue;
                    foreach (var statusId in statusSet.OrderBy(static id => id))
                    {
                        if (!seenCleanse.Add(statusId))
                            continue;
                        var ruleId = $"fflogs_{bossOrdinal}_{statusId}_cleanse";
                        if (!seenRuleIds.Add(ruleId))
                            continue;
                        rules.Add(new MechanicRuleDef
                        {
                            RuleId = ruleId,
                            Trigger = new MechanicTriggerDef
                            {
                                Kind = MechanicTriggerKind.StatusGained,
                                Id = statusId,
                                SubId = 0u,
                                AfterSec = 0f,
                                SelfOnly = false,
                            },
                            Action = MechanicActionKind.CleanseHint,
                            Shape = MechanicShapeKind.Circle,
                            OriginSource = MechanicOriginSource.SourceActor,
                            Param1 = 0f,
                            Param2 = 0f,
                            Param3 = 0f,
                            DurationSec = 4f,
                            IsRadial = true,
                            ImmuneCanNegate = true,
                            DangerWeight = 1f,
                            Severity = 3,
                            Priority = 80,
                            HintCode = "cleanse",
                            TargetPartyMask = 0xFFUL,
                            StageIndex = 0,
                        });
                        report.CleanseRules++;
                    }
                }
            }

            if (rules.Count == 0)
                report.Warnings.Add($"Boss '{boss.Name}' produced no classified hint rules; its stage is empty.");
            report.RuleCount += rules.Count;
            stages.Add(new MechanicStageDef
            {
                StageId = stageId,
                Rules = rules,
            });
        }

        report.StageCount = stages.Count;
        if (report.RuleCount == 0)
        {
            report.Warnings.Add(
                "No RaidwideHint/TankBusterHint rules could be classified; the mechanics draft contains empty stages only.");
        }
        report.Warnings.Add(
            "Only RaidwideHint/TankBusterHint/CleanseHint rules are inferred from FFLogs cast/damage/applydebuff evidence; AOE geometry and other mechanic actions require manual work.");
        if (report.CleanseRules > 0)
        {
            report.Warnings.Add(
                $"{report.CleanseRules} CleanseHint rule(s) were generated from dispellable status applications; verify status IDs and cleanse timing.");
        }
        if (report.UnclassifiedAbilities > 0)
        {
            report.Warnings.Add(
                $"{report.UnclassifiedAbilities} boss ability cast(s) had no reliable raidwide/tankbuster target evidence and were skipped.");
        }

        var document = new DutyMechanicsDocument
        {
            DutyKey = options.DutyKey.Trim(),
            TerritoryId = options.TerritoryId,
            Stages = stages,
        };
        return new FflogsMechanicsImportResult(document, report);
    }

    private static bool IsTankJob(string? subType)
    {
        if (string.IsNullOrWhiteSpace(subType))
            return false;
        if (!Enum.TryParse<JobId>(subType.Trim(), ignoreCase: true, out var job))
            return false;
        return job is JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker;
    }

    private static uint NormalizeStatusId(uint abilityId) =>
        abilityId >= 1_000_000u ? abilityId - 1_000_000u : abilityId;

    private static AbilityStats GetStats(
        Dictionary<long, Dictionary<uint, AbilityStats>> map,
        long bossId,
        uint abilityId)
    {
        if (!map.TryGetValue(bossId, out var abilities))
        {
            abilities = new Dictionary<uint, AbilityStats>();
            map[bossId] = abilities;
        }

        if (!abilities.TryGetValue(abilityId, out var stats))
        {
            stats = new AbilityStats();
            abilities[abilityId] = stats;
        }

        return stats;
    }

    private static void UpdateRange(
        Dictionary<long, (long Start, long End, int EventCount)> ranges,
        long bossId,
        long time)
    {
        if (ranges.TryGetValue(bossId, out var range))
        {
            if (time < range.Start)
                range.Start = time;
            if (time > range.End)
                range.End = time;
            range.EventCount++;
            ranges[bossId] = range;
        }
        else
        {
            ranges[bossId] = (time, time, 1);
        }
    }

    private static uint ReadAbilityId(JsonObject ev)
    {
        var direct = ReadFirstUInt(ev, "abilityGameID", "abilityGameId");
        if (direct is > 0u)
            return direct.Value;
        if (TryGetProperty(ev, "ability", out var abilityNode) && abilityNode is JsonObject ability)
            return ReadFirstUInt(ability, "guid") ?? 0u;
        return 0u;
    }

    private static bool TryGetProperty(JsonObject obj, string name, out JsonNode? node)
    {
        if (obj.TryGetPropertyValue(name, out node))
            return true;
        foreach (var pair in obj)
        {
            if (!string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                continue;
            node = pair.Value;
            return true;
        }

        node = null;
        return false;
    }

    private static string? ReadFirstString(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (value.TryGetValue<string>(out var text))
                return text;
        }

        return null;
    }

    private static uint? ReadFirstUInt(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (!TryReadDouble(value, out var number) || !double.IsFinite(number) || number < 0 || number > uint.MaxValue)
                continue;
            return (uint)number;
        }

        return null;
    }

    private static long? ReadFirstLong(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (!TryReadDouble(value, out var number) || !double.IsFinite(number)
                || number < long.MinValue || number > long.MaxValue)
                continue;
            return (long)number;
        }

        return null;
    }

    private static bool TryReadDouble(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number))
            return true;
        if (value.TryGetValue<float>(out var single))
        {
            number = single;
            return true;
        }
        if (value.TryGetValue<int>(out var i32))
        {
            number = i32;
            return true;
        }
        if (value.TryGetValue<long>(out var i64))
        {
            number = i64;
            return true;
        }
        if (value.TryGetValue<uint>(out var u32))
        {
            number = u32;
            return true;
        }
        if (value.TryGetValue<string>(out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return true;

        number = 0;
        return false;
    }

    private static string Sanitize(string? candidate, string fallback)
    {
        var builder = new StringBuilder(48);
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            foreach (var ch in candidate.Trim())
            {
                if (builder.Length >= 48)
                    break;
                if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
                    builder.Append(char.ToLowerInvariant(ch));
                else if (ch == ' ' && builder.Length > 0 && builder[^1] != '-')
                    builder.Append('-');
            }
        }

        if (builder.Length == 0)
            builder.Append(fallback);
        return builder.ToString();
    }

    private sealed class AbilityStats
    {
        public bool CastSeen { get; set; }

        public HashSet<long> PlayerTargets { get; } = [];

        public HashSet<long> TankTargets { get; } = [];
    }

    private sealed record ActorInfo(long Id, string Name);
}
