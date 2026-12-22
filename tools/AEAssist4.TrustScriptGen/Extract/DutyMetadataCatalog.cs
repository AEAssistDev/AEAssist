using System.Text.Json;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// 副本元数据映射表：整合 BossModReborn maplist.json（TerritoryId.CfcGroupId）、
/// 旧版 TrustConfig 38 地图与 103 四人本 / 8 绝本的精确 TerritoryId 与等级同步信息。
/// </summary>
public sealed class DutyMetadataCatalog
{
    /// <summary>四人本/副本静态元数据记录。</summary>
    public readonly record struct DutyInfo(
        uint TerritoryId,
        uint CfcGroupId,
        byte MinLevel,
        byte MaxLevel,
        bool SupportsTrust,
        bool SupportsDutySupport);

    private readonly Dictionary<uint, uint> _cfcToTerritory = new();
    private readonly Dictionary<uint, uint> _territoryToCfc = new();
    private readonly Dictionary<string, DutyInfo> _dungeonByFolder = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>构造并初始化静态映射表，可选加载 BossModReborn maplist.json 扩充覆盖率。</summary>
    public DutyMetadataCatalog(string? bossModRepoRoot = null)
    {
        SeedCuratedMappings();
        if (!string.IsNullOrWhiteSpace(bossModRepoRoot))
            LoadMapListIfPresent(bossModRepoRoot);
    }

    /// <summary>尝试由 CFC GroupID 解析精确 TerritoryId。</summary>
    public bool TryGetTerritoryByCfc(uint cfcGroupId, out uint territoryId) =>
        _cfcToTerritory.TryGetValue(cfcGroupId, out territoryId);

    /// <summary>尝试由 TerritoryId 反查 CFC GroupID。</summary>
    public bool TryGetCfcByTerritory(uint territoryId, out uint cfcGroupId) =>
        _territoryToCfc.TryGetValue(territoryId, out cfcGroupId);

    /// <summary>尝试按 4 人本目录键查询等级、亲信支持与精确 TerritoryId。</summary>
    public bool TryGetDungeonInfo(string folderKey, out DutyInfo info) =>
        _dungeonByFolder.TryGetValue(folderKey, out info);

    /// <summary>解析模块的最终 TerritoryId（优先精确 TerritoryId，未知时回退为 GroupID）。</summary>
    public uint ResolveTerritoryId(uint cfcGroupId, string? dungeonFolderKey = null)
    {
        if (!string.IsNullOrWhiteSpace(dungeonFolderKey) &&
            _dungeonByFolder.TryGetValue(dungeonFolderKey, out var info) &&
            info.TerritoryId != 0u)
        {
            return info.TerritoryId;
        }

        if (cfcGroupId != 0u && _cfcToTerritory.TryGetValue(cfcGroupId, out var terr) && terr != 0u)
            return terr;

        return cfcGroupId;
    }

    private void RegisterPair(uint cfcGroupId, uint territoryId)
    {
        if (cfcGroupId == 0u || territoryId == 0u)
            return;

        _cfcToTerritory.TryAdd(cfcGroupId, territoryId);
        _territoryToCfc.TryAdd(territoryId, cfcGroupId);
    }

    private void RegisterDungeon(
        string folderKey,
        uint territoryId,
        uint cfcGroupId,
        byte minLevel,
        byte maxLevel,
        bool supportsTrust,
        bool supportsDutySupport)
    {
        _dungeonByFolder[folderKey] = new DutyInfo(
            territoryId,
            cfcGroupId,
            minLevel,
            maxLevel,
            supportsTrust,
            supportsDutySupport);

        RegisterPair(cfcGroupId, territoryId);
    }

    private void LoadMapListIfPresent(string bossModRepoRoot)
    {
        // bossModRepoRoot 可能是 ...\BossMod\Modules 或 ...\BossMod
        var candidates = new[]
        {
            Path.Combine(bossModRepoRoot, "Pathfinding", "ObstacleMaps", "maplist.json"),
            Path.Combine(bossModRepoRoot, "..", "Pathfinding", "ObstacleMaps", "maplist.json")
        };

        foreach (var path in candidates)
        {
            var full = Path.GetFullPath(path);
            if (!File.Exists(full))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(full));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    continue;

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var dot = prop.Name.IndexOf('.');
                    if (dot <= 0 || dot >= prop.Name.Length - 1)
                        continue;

                    if (uint.TryParse(prop.Name.AsSpan(0, dot), out var territoryId) &&
                        uint.TryParse(prop.Name.AsSpan(dot + 1), out var cfcId))
                    {
                        RegisterPair(cfcId, territoryId);
                    }
                }
            }
            catch (Exception)
            {
                // maplist.json 解析失败不影响静态表兜底
            }

            break;
        }
    }

    private void SeedCuratedMappings()
    {
        // 8 大绝境战精确 TerritoryId <-> CFC GroupID
        RegisterPair(280u, 733u);   // UCOB 巴哈姆特绝境战
        RegisterPair(539u, 777u);   // UWU 究极神兵绝境战
        RegisterPair(694u, 887u);   // TEA 亚历山大绝境战
        RegisterPair(788u, 968u);   // DSW 龙诗绝境战
        RegisterPair(908u, 1122u);  // TOP 欧米茄绝境验证战
        RegisterPair(1006u, 1238u); // FRU 光暗未来绝境战

        // ARR 31 四人本
        RegisterDungeon("RealmReborn/Dungeon/D01Sastasha", 1036u, 4u, 15, 18, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D02TamTaraDeepcroft", 1037u, 2u, 16, 19, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D03Copperbell", 1038u, 3u, 17, 20, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D04Halatali", 1245u, 7u, 20, 23, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D05Totorak", 1039u, 1u, 24, 27, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D06Haukke", 1040u, 6u, 28, 31, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D07Brayflox", 1041u, 8u, 32, 34, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D08Qarn", 163u, 9u, 35, 37, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D09CuttersCry", 170u, 12u, 38, 40, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D10StoneVigil", 1042u, 11u, 41, 43, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D11DzemaelDarkhold", 171u, 13u, 44, 46, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D12AurumVale", 172u, 5u, 47, 49, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D13CastrumMeridianum", 1043u, 15u, 50, 50, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D14Praetorium", 1044u, 16u, 50, 50, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D15WanderersPalace", 159u, 10u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D16Amdapor", 167u, 14u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D17PharosSirius", 160u, 17u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D18CopperbellMinesHard", 349u, 18u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D19HaukkeManorHard", 350u, 19u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D20LostCityOfAmdapor", 363u, 22u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D21HalataliHard", 360u, 21u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D22BrayfloxsLongstopHard", 362u, 20u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D23HullbreakerIsle", 361u, 23u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D24TamTaraDeepcroftHard", 373u, 24u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D25StoneVigilHard", 365u, 25u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D26Snowcloak", 1062u, 27u, 50, 50, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D27SastashaHard", 387u, 28u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D28SunkenTempleOfQarnHard", 367u, 26u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D29KeeperOfTheLake", 1063u, 32u, 50, 50, false, true);
        RegisterDungeon("RealmReborn/Dungeon/D30WanderersPalaceHard", 188u, 30u, 50, 50, false, false);
        RegisterDungeon("RealmReborn/Dungeon/D31AmdaporKeepHard", 189u, 29u, 50, 50, false, false);

        // HW 18 四人本
        RegisterDungeon("Heavensward/Dungeon/D01DuskVigil", 434u, 36u, 51, 52, false, false);
        RegisterDungeon("Heavensward/Dungeon/D02SohmAl", 1064u, 37u, 53, 54, false, true);
        RegisterDungeon("Heavensward/Dungeon/D03Aery", 1065u, 39u, 55, 56, false, true);
        RegisterDungeon("Heavensward/Dungeon/D04TheVault", 1066u, 34u, 57, 58, false, true);
        RegisterDungeon("Heavensward/Dungeon/D05GreatGubalLibrary", 1109u, 31u, 59, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D06AetherochemicalResearchFacility", 1110u, 38u, 60, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D07Neverreap", 420u, 33u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D08FractalContinuum", 430u, 35u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D09SaintMociannesArboretum", 511u, 41u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D10PharosSiriusHard", 510u, 40u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D11Antitower", 1111u, 141u, 60, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D12LostCityOfAmdaporHard", 519u, 140u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D13SohrKhai", 1112u, 171u, 60, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D14HullbreakerIsleHard", 557u, 172u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D15Xelphatol", 1113u, 182u, 60, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D16GreatGubalLibraryHard", 578u, 196u, 60, 60, false, false);
        RegisterDungeon("Heavensward/Dungeon/D17BaelsarsWall", 1114u, 219u, 60, 60, false, true);
        RegisterDungeon("Heavensward/Dungeon/D18SohmAlHard", 615u, 221u, 60, 60, false, false);

        // SB 15 四人本
        RegisterDungeon("Stormblood/Dungeon/D01SirensongSea", 1142u, 238u, 61, 62, false, true);
        RegisterDungeon("Stormblood/Dungeon/D02ShisuiOfTheVioletTides", 616u, 235u, 63, 64, false, false);
        RegisterDungeon("Stormblood/Dungeon/D03BardamsMettle", 1143u, 240u, 65, 66, false, true);
        RegisterDungeon("Stormblood/Dungeon/D04DomaCastle", 1144u, 241u, 67, 68, false, true);
        RegisterDungeon("Stormblood/Dungeon/D05CastrumAbania", 1145u, 242u, 69, 70, false, true);
        RegisterDungeon("Stormblood/Dungeon/D06AlaMhigo", 1146u, 247u, 70, 70, false, true);
        RegisterDungeon("Stormblood/Dungeon/D07KuganeCastle", 662u, 262u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D08TempleOfTheFist", 663u, 236u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D09DrownedCityOfSkalla", 1172u, 279u, 70, 70, false, true);
        RegisterDungeon("Stormblood/Dungeon/D10HellsLid", 742u, 284u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D11FractalContinuumHard", 743u, 285u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D12SwallowsCompass", 768u, 536u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D13Burn", 1173u, 585u, 70, 70, false, true);
        RegisterDungeon("Stormblood/Dungeon/D14SaintMociannesArboretumHard", 788u, 584u, 70, 70, false, false);
        RegisterDungeon("Stormblood/Dungeon/D15GhimlytDark", 1174u, 611u, 70, 70, false, true);

        // ShB 13 四人本
        RegisterDungeon("Shadowbringers/Dungeon/D01Holminster", 837u, 676u, 71, 72, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D02DohnMheg", 821u, 649u, 73, 74, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D03QitanaRavel", 823u, 651u, 75, 76, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D04MalikahsWell", 836u, 656u, 77, 78, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D05MtGulg", 822u, 659u, 79, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D06Amaurot", 838u, 652u, 80, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D07Twinning", 840u, 655u, 80, 80, false, false);
        RegisterDungeon("Shadowbringers/Dungeon/D08AkadaemiaAnyder", 841u, 661u, 80, 80, false, false);
        RegisterDungeon("Shadowbringers/Dungeon/D09GrandCosmos", 884u, 692u, 80, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D10AnamnesisAnyder", 898u, 714u, 80, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D11HeroesGauntlet", 916u, 737u, 80, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D12MatoyasRelict", 933u, 746u, 80, 80, true, true);
        RegisterDungeon("Shadowbringers/Dungeon/D13Paglthan", 938u, 777u, 80, 80, true, true);

        // EW 13 四人本
        RegisterDungeon("Endwalker/Dungeon/D01TowerOfZot", 952u, 783u, 81, 82, true, true);
        RegisterDungeon("Endwalker/Dungeon/D02TowerOfBabil", 969u, 785u, 83, 84, true, true);
        RegisterDungeon("Endwalker/Dungeon/D03Vanaspati", 970u, 789u, 85, 86, true, true);
        RegisterDungeon("Endwalker/Dungeon/D04KtisisHyperboreia", 974u, 787u, 87, 88, true, true);
        RegisterDungeon("Endwalker/Dungeon/D05Aitiascope", 978u, 786u, 89, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D06DeadEnds", 973u, 792u, 90, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D07Smileton", 976u, 794u, 90, 90, false, false);
        RegisterDungeon("Endwalker/Dungeon/D08Stigma", 986u, 784u, 90, 90, false, false);
        RegisterDungeon("Endwalker/Dungeon/D09AlzadaalsLegacy", 1050u, 844u, 90, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D10FellCourtOfTroia", 1070u, 869u, 90, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D11LapisManalis", 1097u, 896u, 90, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D12Aetherfont", 1126u, 822u, 90, 90, true, true);
        RegisterDungeon("Endwalker/Dungeon/D13LunarSubterrane", 1164u, 823u, 90, 90, true, true);

        // DT 13 四人本
        RegisterDungeon("Dawntrail/Dungeon/D01Ihuykatumu", 1167u, 826u, 91, 92, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D02WorqorZormor", 1193u, 824u, 93, 94, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D03SkydeepCenote", 1194u, 829u, 95, 96, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D04Vanguard", 1198u, 831u, 97, 98, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D05Origenics", 1208u, 825u, 99, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D06Alexandria", 1199u, 827u, 100, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D07TenderValley", 1203u, 834u, 100, 100, false, false);
        RegisterDungeon("Dawntrail/Dungeon/D08StrayboroughDeadwalk", 1204u, 981u, 100, 100, false, false);
        RegisterDungeon("Dawntrail/Dungeon/D09YuweyawataFieldStation", 1242u, 1008u, 100, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D10Underkeep", 1266u, 1027u, 100, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D11MesoTerminal", 1292u, 1028u, 100, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D12Mistwake", 1314u, 1064u, 100, 100, true, true);
        RegisterDungeon("Dawntrail/Dungeon/D13TheClyteum", 1330u, 1011u, 100, 100, true, true);

        // 其余旧版 TrustConfig 特殊讨伐/主线区域映射
        RegisterPair(212u, 1048u); // The Porta Decumana (神兵)
    }
}
