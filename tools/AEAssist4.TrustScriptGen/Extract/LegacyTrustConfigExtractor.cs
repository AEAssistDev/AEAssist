using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// 旧版 TrustConfig JSON 离线语义抽取器（71 份旧配置 / 38 Territory）：
/// 仅抽取 Boss 房边界、黑白名单技能、拉怪聚怪意图与机关交互意图；
/// 严格 100% 剔除全部 SetPos、|Y| &gt;= 200 高空/地底坐标、内联 C# 脚本与旧版 BossTriggerLines。
/// </summary>
public sealed class LegacyTrustConfigExtractor
{
    /// <summary>高空/地底异常坐标剔除阈值（雅尔姆）。</summary>
    public const float DisallowedAltitudeThreshold = 200f;

    private static readonly Regex FileLevelPrefixRegex = new(@"^(\d{2,3})", RegexOptions.Compiled);

    private readonly string _trustConfigRoot;

    /// <summary>构造旧版 TrustConfig 抽取器。</summary>
    public LegacyTrustConfigExtractor(string trustConfigRoot)
    {
        _trustConfigRoot = trustConfigRoot;
    }

    /// <summary>扫描目录并抽取净化后的旧版副本语义 IR。</summary>
    public void ExtractInto(ExtractionCatalogIr catalog)
    {
        if (!Directory.Exists(_trustConfigRoot))
        {
            catalog.ParseWarnings.Add($"TrustConfig directory not found: {_trustConfigRoot}");
            return;
        }

        var files = Directory.GetFiles(_trustConfigRoot, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var byTerritory = new Dictionary<uint, LegacyDungeonIr>();

        foreach (var file in files)
        {
            try
            {
                var raw = File.ReadAllText(file);
                var node = JsonNode.Parse(raw, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

                if (node is not JsonObject root)
                    continue;

                var terrId = ReadUInt(root, "TerritoryTypeId") ?? ReadUInt(root, "TerritoryId") ?? 0u;
                if (terrId == 0u)
                    continue;

                if (!byTerritory.TryGetValue(terrId, out var ir))
                {
                    ir = new LegacyDungeonIr
                    {
                        TerritoryId = terrId,
                        LegacyDutyId = ReadUInt(root, "DutyId") ?? 0u
                    };
                    byTerritory[terrId] = ir;
                }

                ir.SourceFileCount++;
                if (ir.LegacyDutyId == 0u)
                    ir.LegacyDutyId = ReadUInt(root, "DutyId") ?? 0u;

                var fileName = Path.GetFileNameWithoutExtension(file);
                var lvlMatch = FileLevelPrefixRegex.Match(fileName);
                if (lvlMatch.Success && int.TryParse(lvlMatch.Groups[1].Value, out var lvl) && lvl is >= 15 and <= 100)
                {
                    if (ir.LevelHint == 0)
                        ir.LevelHint = (byte)lvl;
                }
                if (fileName.Contains("一波", StringComparison.Ordinal))
                    ir.PrefersWallToWall = true;

                // 1. 抽取黑白名单与需规避技能
                ExtractSpellIds(root["NeedAddDangerAreaList"], ir.WhitelistActionIds);
                ExtractSpellIds(root["NeedIgnoreWhenAutoAddDangerArea"], ir.BlacklistActionIds);
                ExtractSpellIds(root["MonsterSpellNeedAvoidList"], ir.AvoidSpellActionIds);

                // 2. 强制计数并丢弃 BossTriggerLines
                if (root["BossTriggerLines"] is JsonArray triggerArr && triggerArr.Count > 0)
                    ir.DiscardedSetPosCount += triggerArr.Count;

                // 3. 遍历 AllSteps：丢弃内联 C# 与 |Y|>=200，抽取合法拉怪/交互/Boss 区域语义
                if (root["AllSteps"] is JsonArray steps)
                {
                    foreach (var stepNode in steps)
                    {
                        if (stepNode is not JsonObject stepObj)
                            continue;

                        var actionData = stepObj["ArriveActionData"] as JsonObject;
                        var actionTypeName = actionData?["$type"]?.GetValue<string>() ?? string.Empty;

                        // 强制剔除内联 C# 脚本（ScriptOrigin）
                        if (actionTypeName.Contains("Script", StringComparison.OrdinalIgnoreCase) ||
                            actionData?.ContainsKey("ScriptOrigin") == true)
                        {
                            ir.DiscardedInlineScriptCount++;
                            continue;
                        }

                        // 检查坐标是否合法（严禁 |Y| >= 200）
                        var hasPos = TryReadVec3(stepObj["TargetPos"], out var pos);
                        if (hasPos && MathF.Abs(pos.Y) >= DisallowedAltitudeThreshold)
                        {
                            ir.DiscardedHighAltitudeCount++;
                            continue;
                        }

                        // 检查文本是否含 SetPos（强制剔除）
                        var stepText = stepObj.ToJsonString();
                        if (stepText.Contains("SetPos", StringComparison.OrdinalIgnoreCase))
                        {
                            ir.DiscardedSetPosCount++;
                            continue;
                        }

                        if (actionTypeName.Contains("AgainstBoss", StringComparison.OrdinalIgnoreCase))
                        {
                            var bossIdx = (int)(ReadUInt(actionData, "BossIndex") ?? (uint)ir.BossAreas.Count);
                            if (actionData?["BossAreas"] is JsonArray bossAreas && bossAreas.Count > 0)
                            {
                                foreach (var ba in bossAreas)
                                {
                                    if (ba is not JsonObject baObj)
                                        continue;
                                    if (TryReadVec3(baObj["Center"] ?? baObj["Position"] ?? baObj["Pos"], out var center))
                                    {
                                        if (MathF.Abs(center.Y) >= DisallowedAltitudeThreshold)
                                        {
                                            ir.DiscardedHighAltitudeCount++;
                                            continue;
                                        }
                                        var r = ReadFloat(baObj, "Radius") ?? 18f;
                                        AddBossAreaIfDistinct(ir.BossAreas, bossIdx, center, Math.Clamp(r, 8f, 40f));
                                    }
                                }
                            }
                            else if (hasPos)
                            {
                                AddBossAreaIfDistinct(ir.BossAreas, bossIdx, pos, 18f);
                            }
                        }
                        else if (actionTypeName.Contains("InteractWithUnit", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasPos)
                            {
                                var needYes = actionData?["NeedYes"]?.GetValue<bool>() ?? false;
                                AddInteractIfDistinct(ir.InteractIntents, pos, needYes);
                            }
                        }
                        else if (actionTypeName.Contains("BattleWithMonster", StringComparison.OrdinalIgnoreCase) ||
                                 actionTypeName.Contains("WaitForNpc", StringComparison.OrdinalIgnoreCase))
                        {
                            // 将有效清怪节点抽象为干净的拉怪聚怪语义点（而非 SetPos 逐点瞬移）
                            if (hasPos)
                                AddPullIfDistinct(ir.PullPositions, pos);
                        }
                        else
                        {
                            // 其余纯等待/切图类步进记为丢弃的旧步进，不直接照搬
                            ir.DiscardedSetPosCount++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                catalog.ParseWarnings.Add($"Parse TrustConfig '{Path.GetFileName(file)}' failed: {ex.Message}");
            }
        }

        // 限制每个副本保留精炼的代表性拉怪点与交互点（最多 10 波 / 6 交互），保证流程图清晰
        foreach (var ir in byTerritory.Values)
        {
            if (ir.PullPositions.Count > 10)
                ir.PullPositions = SampleEvenly(ir.PullPositions, 10);
            if (ir.InteractIntents.Count > 6)
                ir.InteractIntents = ir.InteractIntents.Take(6).ToList();
            ir.WhitelistActionIds.Sort();
            ir.BlacklistActionIds.Sort();
            ir.AvoidSpellActionIds.Sort();
        }

        catalog.LegacyDungeons.AddRange(byTerritory.Values.OrderBy(x => x.TerritoryId));

        // 反向标记 103 四人本目录的 HasLegacyConfig
        var legacyTerrSet = new HashSet<uint>(byTerritory.Keys);
        foreach (var d in catalog.Dungeons)
        {
            if (d.TerritoryId != 0u && legacyTerrSet.Contains(d.TerritoryId))
                d.HasLegacyConfig = true;
        }
    }

    private static void ExtractSpellIds(JsonNode? arrNode, List<uint> target)
    {
        if (arrNode is not JsonArray arr)
            return;

        foreach (var item in arr)
        {
            if (item is JsonValue v && v.TryGetValue<uint>(out var directId) && directId != 0u)
            {
                if (!target.Contains(directId))
                    target.Add(directId);
            }
            else if (item is JsonObject obj)
            {
                var id = ReadUInt(obj, "SpellId") ?? ReadUInt(obj, "ActionId") ?? 0u;
                if (id != 0u && !target.Contains(id))
                    target.Add(id);
            }
        }
    }

    private static bool TryReadVec3(JsonNode? node, out Vec3Ir vec)
    {
        vec = new Vec3Ir();
        if (node is not JsonObject obj)
            return false;

        var x = ReadFloat(obj, "X");
        var y = ReadFloat(obj, "Y");
        var z = ReadFloat(obj, "Z");
        if (x is null || y is null || z is null)
            return false;
        if (!float.IsFinite(x.Value) || !float.IsFinite(y.Value) || !float.IsFinite(z.Value))
            return false;

        vec = new Vec3Ir { X = x.Value, Y = y.Value, Z = z.Value };
        return true;
    }

    private static uint? ReadUInt(JsonObject? obj, string prop)
    {
        if (obj is null || !obj.TryGetPropertyValue(prop, out var node) || node is null)
            return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<uint>(out var u)) return u;
            if (v.TryGetValue<int>(out var i) && i >= 0) return (uint)i;
            if (v.TryGetValue<long>(out var l) && l >= 0) return (uint)l;
        }
        return null;
    }

    private static float? ReadFloat(JsonObject? obj, string prop)
    {
        if (obj is null || !obj.TryGetPropertyValue(prop, out var node) || node is null)
            return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<float>(out var f)) return f;
            if (v.TryGetValue<double>(out var d)) return (float)d;
            if (v.TryGetValue<int>(out var i)) return i;
        }
        return null;
    }

    private static void AddPullIfDistinct(List<Vec3Ir> list, Vec3Ir pos)
    {
        foreach (var existing in list)
        {
            var dx = existing.X - pos.X;
            var dz = existing.Z - pos.Z;
            if ((dx * dx) + (dz * dz) < 225f) // 15y 内去重聚合为同一波次聚怪点
                return;
        }
        list.Add(pos);
    }

    private static void AddInteractIfDistinct(List<LegacyInteractIntentIr> list, Vec3Ir pos, bool requiresYesNo)
    {
        foreach (var existing in list)
        {
            var dx = existing.Position.X - pos.X;
            var dz = existing.Position.Z - pos.Z;
            if ((dx * dx) + (dz * dz) < 36f) // 6y 内去重
                return;
        }
        list.Add(new LegacyInteractIntentIr { Position = pos, RequiresYesNo = requiresYesNo });
    }

    private static void AddBossAreaIfDistinct(List<LegacyBossAreaIr> list, int bossIndex, Vec3Ir center, float radius)
    {
        foreach (var existing in list)
        {
            var dx = existing.Center.X - center.X;
            var dz = existing.Center.Z - center.Z;
            if ((dx * dx) + (dz * dz) < 100f)
                return;
        }
        list.Add(new LegacyBossAreaIr { BossIndex = bossIndex, Center = center, Radius = radius });
    }

    private static List<T> SampleEvenly<T>(List<T> source, int targetCount)
    {
        var result = new List<T>(targetCount);
        for (var i = 0; i < targetCount; i++)
        {
            var idx = (int)Math.Round(i * (source.Count - 1) / (double)(targetCount - 1));
            result.Add(source[idx]);
        }
        return result;
    }
}
