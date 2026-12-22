using System.Text.Json;
using System.Text.Json.Nodes;

namespace AEAssist4.Trust;

/// <summary>旧版 TrustConfig 离线迁移摘要报告。</summary>
public sealed class LegacyMigrationReport
{
    /// <summary>抽取得到的副本地图 TerritoryId。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>成功抽取的 Boss 场地边界数量。</summary>
    public int ExtractedBossArenaCount { get; set; }

    /// <summary>成功抽取的强制危险技能白名单数量。</summary>
    public int ExtractedWhitelistCount { get; set; }

    /// <summary>成功抽取的忽略危险技能黑名单数量。</summary>
    public int ExtractedBlacklistCount { get; set; }

    /// <summary>成功抽取的怪物规避技能数量。</summary>
    public int ExtractedAvoidSpellCount { get; set; }

    /// <summary>成功抽取的机制语义规则数量。</summary>
    public int ExtractedMechanicRuleCount { get; set; }

    /// <summary>显式丢弃的旧版 SetPos 步进路点数量。</summary>
    public int DiscardedWaypointStepCount { get; set; }

    /// <summary>显式丢弃的违规高空/地底瞬移坐标数量（<c>|Y| &gt;= 200</c>）。</summary>
    public int DiscardedHighAltitudeCoordCount { get; set; }

    /// <summary>显式丢弃的内联 C# 脚本数量。</summary>
    public int DiscardedInlineScriptCount { get; set; }

    /// <summary>显式丢弃的旧版 BossTriggerLines 数量。</summary>
    public int DiscardedTriggerLineCount { get; set; }

    /// <summary>迁移过程产生的 ASCII 告警摘要列表。</summary>
    public List<string> Warnings { get; } = [];
}

/// <summary>旧版 TrustConfig 离线迁移完整输出（新版清单 + 迁移摘要报告）。</summary>
public readonly record struct LegacyMigrationResult(
    DungeonManifest Manifest,
    LegacyMigrationReport Report);

/// <summary>
/// 旧版 <c>TrustConfig</c> JSON 离线语义迁移器：
/// 解析包含 Newtonsoft <c>$type</c>、<c>BossAreas</c>、<c>NeedAddDangerAreaList</c>、
/// <c>NeedIgnoreWhenAutoAddDangerArea</c>、<c>MonsterSpellNeedAvoidList</c> 与 <c>BossTriggerLines</c> 的旧配置，
/// 仅抽取 Boss 场地边界、技能黑白名单与机制语义规则生成新版 <see cref="DungeonManifest"/>，
/// 显式丢弃全部旧 <c>SetPos</c> 步进路点、内联 C# 脚本与 <c>|Y| &gt;= 200</c> 违规高空/地底坐标并输出迁移摘要报告。
/// </summary>
public sealed class LegacyTrustConfigMigrator
{
    /// <summary>判定违规高空/地底瞬移坐标的高度阈值（<c>|Y| &gt;= 200</c>）。</summary>
    public const float DisallowedAltitudeThresholdYalms = 200f;

    /// <summary>离线解析旧版 TrustConfig JSON 并生成新版 <see cref="DungeonManifest"/> 与迁移报告。</summary>
    public LegacyMigrationResult Migrate(
        string legacyJson,
        uint fallbackTerritoryId = 0,
        string fallbackDutyKey = "migrated-duty")
    {
        if (string.IsNullOrWhiteSpace(legacyJson))
            throw new ArgumentException("Legacy TrustConfig JSON cannot be empty.", nameof(legacyJson));

        var parsed = JsonNode.Parse(
            legacyJson,
            nodeOptions: new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        if (parsed is not JsonObject root)
            throw new InvalidDataException("Legacy TrustConfig root node must be a JSON object.");

        var report = new LegacyMigrationReport();
        var manifest = new DungeonManifest
        {
            SchemaVersion = DungeonManifest.CurrentSchemaVersion,
            TerritoryId = ReadFirstUInt(root, "TerritoryId", "MapId", "ZoneId") ?? fallbackTerritoryId,
            ContentFinderConditionId = ReadFirstUInt(root, "ContentFinderConditionId", "DutyId", "MissionId") ?? 0u,
            DutyKey = SanitizeAsciiDutyKey(ReadFirstString(root, "DutyKey", "MapBaseName"), fallbackDutyKey, fallbackTerritoryId)
        };

        report.TerritoryId = manifest.TerritoryId;

        // 1. 抽取顶层技能黑白名单与规避技能列表。
        ExtractUIntListRecursive(root, "NeedAddDangerAreaList", manifest.HazardWhitelistActionIds);
        ExtractUIntListRecursive(root, "NeedIgnoreWhenAutoAddDangerArea", manifest.HazardBlacklistActionIds);
        ExtractUIntListRecursive(root, "MonsterSpellNeedAvoidList", manifest.AvoidSpellActionIds);

        // 2. 显式丢弃 BossTriggerLines（旧版与宿主时间轴冲突，须改用独立时间轴）。
        CountAndDiscardTriggerLines(root, report);

        // 3. 遍历整棵 JSON 树：抽取 BossAreas、机制语义，同时清点并丢弃全部 SetPos 路点、|Y|>=200 坐标与内联脚本。
        TraverseNode(root, manifest, report, bossIndex: 0);

        // 4. 将 AvoidSpellActionIds 转为显式 ForceHazard 语义规则（若尚未存在）。
        var existingRuleActions = new HashSet<uint>();
        for (var i = 0; i < manifest.MechanicOverrides.Count; i++)
        {
            if (manifest.MechanicOverrides[i].ActionId != 0)
                existingRuleActions.Add(manifest.MechanicOverrides[i].ActionId);
        }

        for (var i = 0; i < manifest.AvoidSpellActionIds.Count; i++)
        {
            var spellId = manifest.AvoidSpellActionIds[i];
            if (spellId != 0 && existingRuleActions.Add(spellId))
            {
                manifest.MechanicOverrides.Add(new MechanicOverrideRule
                {
                    Id = $"legacy-avoid-{spellId}",
                    ActionId = spellId,
                    Kind = MechanicOverrideKind.ForceHazard,
                    RoleFilter = ManifestRoleFilter.Any,
                    ModeFilter = ManifestModeFilter.Any,
                    Note = "migrated-from-MonsterSpellNeedAvoidList"
                });
                report.ExtractedMechanicRuleCount++;
            }
        }

        manifest.Normalize();
        report.ExtractedWhitelistCount = manifest.HazardWhitelistActionIds.Count;
        report.ExtractedBlacklistCount = manifest.HazardBlacklistActionIds.Count;
        report.ExtractedAvoidSpellCount = manifest.AvoidSpellActionIds.Count;
        report.ExtractedBossArenaCount = manifest.Checkpoints.Count;

        return new LegacyMigrationResult(manifest, report);
    }

    private static int TraverseNode(JsonNode? node, DungeonManifest manifest, LegacyMigrationReport report, int bossIndex)
    {
        if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
                bossIndex = TraverseNode(arr[i], manifest, report, bossIndex);
            return bossIndex;
        }

        if (node is not JsonObject obj)
            return bossIndex;

        var typeTag = ReadFirstString(obj, "$type") ?? string.Empty;

        // 识别并丢弃内联 C# 脚本（IStepActionScript / IResolverScript / Script / Code）。
        if (IsInlineScriptObject(obj, typeTag))
        {
            report.DiscardedInlineScriptCount++;
            report.Warnings.Add($"Discarded inline legacy script node ({(string.IsNullOrEmpty(typeTag) ? "unknown" : typeTag)}). Migrate to standalone .cs via ScriptPath.");
        }

        // 识别并丢弃旧版 SetPos 步进路点（含 Steps / TargetPos / MovePoints / HumanMove）。
        // 违规高空/地底坐标由叶坐标节点（或 BossArea）统一精确计数一次，避免父子节点重复统计。
        if (IsLegacyWaypointStepObject(obj, typeTag))
        {
            report.DiscardedWaypointStepCount++;
            if (TryReadDirectVector3(obj, out _, out var directStepY, out _) && MathF.Abs(directStepY) >= DisallowedAltitudeThresholdYalms)
            {
                report.DiscardedHighAltitudeCoordCount++;
                report.Warnings.Add($"Discarded high-altitude teleport waypoint (|Y|={MathF.Abs(directStepY):F1} >= 200).");
            }
        }
        else if (TryReadDirectVector3(obj, out _, out var directY, out _) && MathF.Abs(directY) >= DisallowedAltitudeThresholdYalms)
        {
            report.DiscardedHighAltitudeCoordCount++;
            report.Warnings.Add($"Discarded disallowed coordinate (|Y|={MathF.Abs(directY):F1} >= 200).");
        }

        // 抽取 BossAreas。
        if (TryGetPropertyIgnoreCase(obj, "BossAreas", out var bossAreasNode) && bossAreasNode is JsonArray bossAreas)
        {
            for (var i = 0; i < bossAreas.Count; i++)
            {
                if (bossAreas[i] is JsonObject areaObj && TryExtractBossArea(areaObj, bossIndex, report, out var checkpoint))
                {
                    manifest.Checkpoints.Add(checkpoint);
                    bossIndex++;
                }
            }
        }

        // 抽取旧版 SpellResolver 语义（如背对、远离 T、分散、分摊）。
        if (TryExtractLegacyMechanicRule(obj, typeTag, out var rule))
        {
            manifest.MechanicOverrides.Add(rule);
            report.ExtractedMechanicRuleCount++;
        }

        foreach (var kv in obj)
        {
            if (string.Equals(kv.Key, "BossAreas", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kv.Key, "BossTriggerLines", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bossIndex = TraverseNode(kv.Value, manifest, report, bossIndex);
        }

        return bossIndex;
    }

    private static bool TryExtractBossArea(
        JsonObject areaObj,
        int bossIndex,
        LegacyMigrationReport report,
        out DungeonCheckpoint checkpoint)
    {
        checkpoint = null!;

        var typeTag = ReadFirstString(areaObj, "$type") ?? string.Empty;
        var hasCenter = TryExtractCoordinate(areaObj, out var cx, out var cy, out var cz);
        if (!hasCenter)
            return false;

        if (MathF.Abs(cy) >= DisallowedAltitudeThresholdYalms)
        {
            report.DiscardedHighAltitudeCoordCount++;
            report.Warnings.Add($"Discarded BossArea with invalid altitude Y={cy:F1}.");
            return false;
        }

        ArenaBoundsDto bounds;
        if (typeTag.Contains("Rect", StringComparison.OrdinalIgnoreCase)
            || ContainsPropertyIgnoreCase(areaObj, "HalfWidth")
            || ContainsPropertyIgnoreCase(areaObj, "Width"))
        {
            var halfW = ReadFirstFloat(areaObj, "HalfWidth", "XHalf", "RadiusX")
                ?? (ReadFirstFloat(areaObj, "Width") is { } w ? w * 0.5f : 15f);
            var halfL = ReadFirstFloat(areaObj, "HalfLength", "HalfHeight", "ZHalf", "RadiusZ")
                ?? (ReadFirstFloat(areaObj, "Length", "Height") is { } l ? l * 0.5f : halfW);
            var rot = ReadFirstFloat(areaObj, "Rotation", "Angle") ?? 0f;

            bounds = new ArenaBoundsDto
            {
                Shape = ManifestArenaShape.Rect,
                Center = new Vec2Dto { X = cx, Z = cz },
                Param1 = MathF.Max(1f, halfW),
                Param2 = MathF.Max(1f, halfL),
                RotationRadians = rot,
                PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
            };
        }
        else
        {
            // DonutShape 在旧版中表示“圆外即危险，内圈半径安全”，因此安全圆半径优先取 InnerRadius / SafeRadius / Radius。
            var radius = ReadFirstFloat(areaObj, "InnerRadius", "SafeRadius", "Radius", "MaxRadius") ?? 18f;
            bounds = new ArenaBoundsDto
            {
                Shape = ManifestArenaShape.Circle,
                Center = new Vec2Dto { X = cx, Z = cz },
                Param1 = MathF.Max(1f, radius),
                PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
            };
        }

        checkpoint = new DungeonCheckpoint
        {
            Id = $"boss-arena-{bossIndex + 1}",
            Kind = DungeonCheckpointKind.BossArena,
            Position = new Vec3Dto { X = cx, Y = cy, Z = cz },
            ArrivalRadiusYalms = 2.0f,
            WaitForCombatClear = true,
            ArenaBounds = bounds
        };
        return true;
    }

    private static bool TryExtractLegacyMechanicRule(JsonObject obj, string typeTag, out MechanicOverrideRule rule)
    {
        rule = null!;
        if (string.IsNullOrEmpty(typeTag) || !typeTag.Contains("SpellResolver", StringComparison.OrdinalIgnoreCase))
            return false;

        var actionId = ReadFirstUInt(obj, "SpellId", "ActionId", "CastSpellId") ?? 0u;
        MechanicOverrideKind kind;
        if (typeTag.Contains("Back", StringComparison.OrdinalIgnoreCase))
            kind = MechanicOverrideKind.FaceAway;
        else if (typeTag.Contains("Follow", StringComparison.OrdinalIgnoreCase))
            kind = MechanicOverrideKind.FollowNpc;
        else if (typeTag.Contains("Spread", StringComparison.OrdinalIgnoreCase) || typeTag.Contains("FarFrom", StringComparison.OrdinalIgnoreCase))
            kind = MechanicOverrideKind.Spread;
        else if (typeTag.Contains("Stack", StringComparison.OrdinalIgnoreCase) || typeTag.Contains("Share", StringComparison.OrdinalIgnoreCase))
            kind = MechanicOverrideKind.StackOnAlly;
        else if (typeTag.Contains("Knockback", StringComparison.OrdinalIgnoreCase))
            kind = MechanicOverrideKind.Knockback;
        else
            return false;

        var roleFilter = ManifestRoleFilter.Any;
        var roleStr = ReadFirstString(obj, "Role", "RoleFilter");
        if (!string.IsNullOrEmpty(roleStr))
        {
            if (roleStr.Contains("NonTank", StringComparison.OrdinalIgnoreCase))
                roleFilter = ManifestRoleFilter.NonTank;
            else if (roleStr.Contains("Tank", StringComparison.OrdinalIgnoreCase))
                roleFilter = ManifestRoleFilter.Tank;
            else if (roleStr.Contains("Healer", StringComparison.OrdinalIgnoreCase))
                roleFilter = ManifestRoleFilter.Healer;
        }

        rule = new MechanicOverrideRule
        {
            Id = $"legacy-resolver-{kind.ToString().ToLowerInvariant()}-{actionId}",
            ActionId = actionId,
            Kind = kind,
            RoleFilter = roleFilter,
            ModeFilter = kind == MechanicOverrideKind.FollowNpc ? ManifestModeFilter.NpcTrust : ManifestModeFilter.Any,
            RadiusOrLengthYalms = ReadFirstFloat(obj, "Radius", "Distance", "Range") ?? 6f,
            Note = "migrated-from-legacy-SpellResolver"
        };
        return true;
    }

    private static void CountAndDiscardTriggerLines(JsonObject root, LegacyMigrationReport report)
    {
        if (!TryGetPropertyIgnoreCase(root, "BossTriggerLines", out var node) || node is null)
            return;

        var count = node switch
        {
            JsonArray arr => arr.Count,
            JsonObject obj => obj.Count,
            _ => 1
        };

        if (count > 0)
        {
            report.DiscardedTriggerLineCount += count;
            report.Warnings.Add($"Discarded {count} legacy BossTriggerLines entries; bind standalone v4 timelines instead.");
        }
    }

    private static bool IsInlineScriptObject(JsonObject obj, string typeTag)
    {
        if (typeTag.Contains("Script", StringComparison.OrdinalIgnoreCase))
            return true;

        if (TryGetPropertyIgnoreCase(obj, "Script", out var s) && s is JsonValue sv && sv.TryGetValue<string>(out var code) && !string.IsNullOrWhiteSpace(code))
            return true;

        if (TryGetPropertyIgnoreCase(obj, "Code", out var c) && c is JsonValue cv && cv.TryGetValue<string>(out var raw) && !string.IsNullOrWhiteSpace(raw))
            return true;

        return false;
    }

    private static bool IsLegacyWaypointStepObject(JsonObject obj, string typeTag)
    {
        if (typeTag.Contains("StepData", StringComparison.OrdinalIgnoreCase)
            || typeTag.Contains("SetPos", StringComparison.OrdinalIgnoreCase)
            || typeTag.Contains("MoveStep", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ContainsPropertyIgnoreCase(obj, "TargetPos")
            || ContainsPropertyIgnoreCase(obj, "HumanMove")
            || ContainsPropertyIgnoreCase(obj, "SetPos")
            || ContainsPropertyIgnoreCase(obj, "MovePoints");
    }

    private static void ExtractUIntListRecursive(JsonNode? node, string propertyName, List<uint> destination)
    {
        if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
                ExtractUIntListRecursive(arr[i], propertyName, destination);
            return;
        }

        if (node is not JsonObject obj)
            return;

        foreach (var kv in obj)
        {
            if (string.Equals(kv.Key, propertyName, StringComparison.OrdinalIgnoreCase) && kv.Value is JsonArray list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i] is JsonValue val && TryReadUInt(val, out var id) && id != 0)
                        destination.Add(id);
                }
            }
            else
            {
                ExtractUIntListRecursive(kv.Value, propertyName, destination);
            }
        }
    }

    private static bool TryExtractCoordinate(JsonObject obj, out float x, out float y, out float z)
    {
        if (TryReadDirectVector3(obj, out x, out y, out z))
            return true;

        string[] nestedNames = ["Center", "Position", "TargetPos", "Pos", "Origin"];
        for (var i = 0; i < nestedNames.Length; i++)
        {
            if (TryGetPropertyIgnoreCase(obj, nestedNames[i], out var sub) && sub is JsonObject subObj
                && TryReadDirectVector3(subObj, out x, out y, out z))
            {
                return true;
            }
        }

        x = y = z = 0f;
        return false;
    }

    private static bool TryReadDirectVector3(JsonObject obj, out float x, out float y, out float z)
    {
        var fx = ReadFirstFloat(obj, "X");
        var fy = ReadFirstFloat(obj, "Y");
        var fz = ReadFirstFloat(obj, "Z");
        if (fx.HasValue && fz.HasValue)
        {
            x = fx.Value;
            y = fy ?? 0f;
            z = fz.Value;
            return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
        }

        x = y = z = 0f;
        return false;
    }

    private static uint? ReadFirstUInt(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (TryGetPropertyIgnoreCase(obj, names[i], out var node) && node is JsonValue val && TryReadUInt(val, out var parsed))
                return parsed;
        }

        return null;
    }

    private static bool TryReadUInt(JsonValue val, out uint result)
    {
        if (val.TryGetValue<uint>(out result))
            return true;
        if (val.TryGetValue<int>(out var i) && i >= 0)
        {
            result = (uint)i;
            return true;
        }

        if (val.TryGetValue<long>(out var l) && l >= 0 && l <= uint.MaxValue)
        {
            result = (uint)l;
            return true;
        }

        if (val.TryGetValue<string>(out var s) && uint.TryParse(s, out result))
            return true;

        result = 0;
        return false;
    }

    private static float? ReadFirstFloat(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (TryGetPropertyIgnoreCase(obj, names[i], out var node) && node is JsonValue val)
            {
                if (val.TryGetValue<float>(out var f))
                    return f;
                if (val.TryGetValue<double>(out var d))
                    return (float)d;
                if (val.TryGetValue<int>(out var iv))
                    return iv;
            }
        }

        return null;
    }

    private static string? ReadFirstString(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (TryGetPropertyIgnoreCase(obj, names[i], out var node) && node is JsonValue val && val.TryGetValue<string>(out var s))
                return s;
        }

        return null;
    }

    private static bool ContainsPropertyIgnoreCase(JsonObject obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out _);

    private static bool TryGetPropertyIgnoreCase(JsonObject obj, string name, out JsonNode? value)
    {
        foreach (var kv in obj)
        {
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string SanitizeAsciiDutyKey(string? candidate, string fallbackKey, uint territoryId)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return string.IsNullOrWhiteSpace(fallbackKey) ? $"territory-{territoryId}" : fallbackKey.Trim();

        Span<char> buffer = stackalloc char[Math.Min(candidate.Length, 64)];
        var len = 0;
        for (var i = 0; i < candidate.Length && len < buffer.Length; i++)
        {
            var c = candidate[i];
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c is '-' or '_')
                buffer[len++] = char.ToLowerInvariant(c);
            else if (c == ' ' && len > 0 && buffer[len - 1] != '-')
                buffer[len++] = '-';
        }

        return len > 0 ? new string(buffer[..len]) : (string.IsNullOrWhiteSpace(fallbackKey) ? $"territory-{territoryId}" : fallbackKey.Trim());
    }
}
