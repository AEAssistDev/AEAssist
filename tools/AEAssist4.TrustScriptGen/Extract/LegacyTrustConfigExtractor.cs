using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// 旧版 TrustConfig JSON 离线语义抽取器（71 份旧配置 / 38 Territory）：
/// 仅抽取 Boss 房边界、黑白名单技能与单条最佳干净路径的分段拉怪聚怪意图；
/// 严格 100% 剔除全部 SetPos、|Y| &gt;= 200 高空/地底坐标、内联 C# 脚本、DataId==0 空交互与旧版 BossTriggerLines。
/// </summary>
public sealed class LegacyTrustConfigExtractor
{
    /// <summary>高空/地底异常坐标剔除阈值（雅尔姆）。</summary>
    public const float DisallowedAltitudeThreshold = 200f;

    /// <summary>相邻拉怪聚怪点最小水平间距（小于 8y 视为冗余路点直接合并过滤）。</summary>
    public const float MinPullSpacingYalms = 8f;

    private static readonly Regex FileLevelPrefixRegex = new(@"^(\d{2,3})", RegexOptions.Compiled);

    private readonly string _trustConfigRoot;

    /// <summary>构造旧版 TrustConfig 抽取器。</summary>
    public LegacyTrustConfigExtractor(string trustConfigRoot)
    {
        _trustConfigRoot = trustConfigRoot;
    }

    private sealed class CandidateRoute
    {
        public string FileName = string.Empty;
        public int Score;
        public List<List<Vec3Ir>> PullSegments = [];
        public List<LegacyBossAreaIr> BossAreas = [];
        public List<LegacyInteractIntentIr> Interacts = [];
        public Vec3Ir? EntrancePos;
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
        var bestRouteByTerritory = new Dictionary<uint, CandidateRoute>();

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

                // 1. 合并黑白名单与需规避技能（多配置并集更全）
                ExtractSpellIds(root["NeedAddDangerAreaList"], ir.WhitelistActionIds);
                ExtractSpellIds(root["NeedIgnoreWhenAutoAddDangerArea"], ir.BlacklistActionIds);
                ExtractSpellIds(root["MonsterSpellNeedAvoidList"], ir.AvoidSpellActionIds);

                // 2. 强制计数并丢弃 BossTriggerLines
                var fileDiscardedSetPos = 0;
                var fileDiscardedHighY = 0;
                var fileDiscardedScripts = 0;
                if (root["BossTriggerLines"] is JsonArray triggerArr && triggerArr.Count > 0)
                    fileDiscardedSetPos += triggerArr.Count;

                // 3. 单独解析本文件的有序分段路径（不与其他文件拼接导致坐标跳跃！）
                var candidate = new CandidateRoute { FileName = fileName };
                var currentSeg = new List<Vec3Ir>();
                candidate.PullSegments.Add(currentSeg);
                var cleanBattleCount = 0;
                var cleanBossCount = 0;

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
                            fileDiscardedScripts++;
                            continue;
                        }

                        // 检查坐标是否合法（严禁 |Y| >= 200）
                        var hasPos = TryReadVec3(stepObj["TargetPos"], out var pos);
                        if (hasPos && MathF.Abs(pos.Y) >= DisallowedAltitudeThreshold)
                        {
                            fileDiscardedHighY++;
                            continue;
                        }

                        // 检查文本是否含 SetPos（强制剔除）
                        var stepText = stepObj.ToJsonString();
                        if (stepText.Contains("SetPos", StringComparison.OrdinalIgnoreCase))
                        {
                            fileDiscardedSetPos++;
                            continue;
                        }

                        if (hasPos && candidate.EntrancePos is null)
                            candidate.EntrancePos = pos;

                        if (actionTypeName.Contains("AgainstBoss", StringComparison.OrdinalIgnoreCase))
                        {
                            cleanBossCount++;
                            var bossIdx = (int)(ReadUInt(actionData, "BossIndex") ?? (uint)candidate.BossAreas.Count);
                            if (actionData?["BossAreas"] is JsonArray bossAreas && bossAreas.Count > 0)
                            {
                                foreach (var ba in bossAreas)
                                {
                                    if (ba is not JsonObject baObj)
                                        continue;
                                    var areaShape = baObj["AreaShape"] as JsonObject;
                                    if (TryReadVec3(baObj["Center"] ?? baObj["Position"] ?? baObj["Pos"] ?? areaShape?["Origin"], out var center))
                                    {
                                        if (MathF.Abs(center.Y) >= DisallowedAltitudeThreshold)
                                        {
                                            fileDiscardedHighY++;
                                            continue;
                                        }
                                        var r = ReadFloat(baObj, "Radius") ?? ReadFloat(areaShape, "Radius") ?? 18f;
                                        AddBossAreaIfDistinct(candidate.BossAreas, bossIdx, center, Math.Clamp(r, 8f, 40f));
                                    }
                                }
                            }
                            else if (hasPos)
                            {
                                AddBossAreaIfDistinct(candidate.BossAreas, bossIdx, pos, 18f);
                            }

                            // 结束当前 Boss 前波次段，开启下一 Boss 前波次段
                            currentSeg = [];
                            candidate.PullSegments.Add(currentSeg);
                        }
                        else if (actionTypeName.Contains("InteractWithUnit", StringComparison.OrdinalIgnoreCase))
                        {
                            // 仅保留拥有明确静态 DataId 的交互点；旧配置仅含中文 UnitName（DataId==0）一律过滤
                            var dataId = ReadUInt(actionData, "DataId") ?? ReadUInt(actionData, "UnitDataId") ?? 0u;
                            if (hasPos && dataId != 0u)
                            {
                                var needYes = actionData?["NeedYes"]?.GetValue<bool>() ?? false;
                                AddInteractIfDistinct(candidate.Interacts, dataId, pos, needYes);
                            }
                        }
                        else if (actionTypeName.Contains("BattleWithMonster", StringComparison.OrdinalIgnoreCase) ||
                                 actionTypeName.Contains("WaitForNpc", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasPos)
                            {
                                if (actionTypeName.Contains("BattleWithMonster", StringComparison.OrdinalIgnoreCase))
                                    cleanBattleCount++;

                                // 剔除团灭回入口兜底步骤（进入后续 Boss 段后坐标突然跳回入口 15y 内）
                                if (candidate.PullSegments.Count > 1 &&
                                    candidate.EntrancePos is not null &&
                                    DistSqXZ(pos, candidate.EntrancePos) < 225f)
                                {
                                    continue;
                                }

                                AddPullIfSpaced(currentSeg, pos, MinPullSpacingYalms);
                            }
                        }
                        else
                        {
                            fileDiscardedSetPos++;
                        }
                    }
                }

                ir.DiscardedSetPosCount += fileDiscardedSetPos;
                ir.DiscardedHighAltitudeCount += fileDiscardedHighY;
                ir.DiscardedInlineScriptCount += fileDiscardedScripts;

                // 计算本文件作为该副本主路线来源的洁净度评分
                var totalPulls = candidate.PullSegments.Sum(s => s.Count);
                var score = (cleanBossCount * 20) + (Math.Min(cleanBattleCount, 12) * 5) + Math.Min(totalPulls, 12) * 2
                            - (fileDiscardedSetPos * 2) - fileDiscardedHighY - (fileDiscardedScripts * 10);
                if (fileName.Contains("正攻", StringComparison.Ordinal)) score += 45;
                if (fileName.Contains("TDH", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Contains("TND", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Contains("THD", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Contains("亲信", StringComparison.Ordinal))
                    score += 20;
                if (totalPulls == 0 && cleanBossCount == 0)
                    score -= 100;
                candidate.Score = score;

                if (!bestRouteByTerritory.TryGetValue(terrId, out var prevBest) || candidate.Score > prevBest.Score)
                    bestRouteByTerritory[terrId] = candidate;
            }
            catch (Exception ex)
            {
                catalog.ParseWarnings.Add($"Parse TrustConfig '{Path.GetFileName(file)}' failed: {ex.Message}");
            }
        }

        // 将单条最佳干净路径写入 IR，并过滤落在 Boss 场地内部或 <8y 冗余点
        foreach (var (terrId, ir) in byTerritory)
        {
            if (bestRouteByTerritory.TryGetValue(terrId, out var best))
            {
                ir.BossAreas = best.BossAreas;
                ir.InteractIntents = best.Interacts.Where(i => i.DataId != 0u).Take(6).ToList();

                var cleanedSegments = new List<List<Vec3Ir>>(best.PullSegments.Count);
                var flatPulls = new List<Vec3Ir>();
                foreach (var seg in best.PullSegments)
                {
                    var cleanedSeg = new List<Vec3Ir>();
                    foreach (var p in seg)
                    {
                        if (IsInsideAnyBossArea(p, ir.BossAreas))
                            continue;
                        if (cleanedSeg.Count > 0 && DistSqXZ(cleanedSeg[^1], p) < MinPullSpacingYalms * MinPullSpacingYalms)
                            continue;
                        cleanedSeg.Add(p);
                    }
                    if (cleanedSeg.Count > 3)
                        cleanedSeg = SampleEvenly(cleanedSeg, 3);
                    cleanedSegments.Add(cleanedSeg);
                    flatPulls.AddRange(cleanedSeg);
                }

                ir.PullSegments = cleanedSegments;
                ir.PullPositions = flatPulls;
            }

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

    private static bool IsInsideAnyBossArea(Vec3Ir p, List<LegacyBossAreaIr> areas)
    {
        foreach (var ba in areas)
        {
            var r = ba.Radius + 2f;
            if (DistSqXZ(p, ba.Center) <= r * r)
                return true;
        }
        return false;
    }

    private static float DistSqXZ(Vec3Ir a, Vec3Ir b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return (dx * dx) + (dz * dz);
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

    private static void AddPullIfSpaced(List<Vec3Ir> list, Vec3Ir pos, float minDist)
    {
        var minDistSq = minDist * minDist;
        foreach (var existing in list)
        {
            if (DistSqXZ(existing, pos) < minDistSq)
                return;
        }
        list.Add(pos);
    }

    private static void AddInteractIfDistinct(List<LegacyInteractIntentIr> list, uint dataId, Vec3Ir pos, bool requiresYesNo)
    {
        if (dataId == 0u)
            return;
        foreach (var existing in list)
        {
            if (existing.DataId == dataId && DistSqXZ(existing.Position, pos) < 36f)
                return;
        }
        list.Add(new LegacyInteractIntentIr { DataId = dataId, Position = pos, RequiresYesNo = requiresYesNo });
    }

    private static void AddBossAreaIfDistinct(List<LegacyBossAreaIr> list, int bossIndex, Vec3Ir center, float radius)
    {
        foreach (var existing in list)
        {
            if (DistSqXZ(existing.Center, center) < 100f)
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
