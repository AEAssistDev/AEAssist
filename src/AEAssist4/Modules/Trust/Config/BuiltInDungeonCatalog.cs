using AEAssist4.Framework.Log;

namespace AEAssist4.Trust;

/// <summary>
/// 内置副本拓扑清单目录与用户目录覆盖加载器（1 Territory = 1 JSON）：
/// 默认内置 2 份可直接运行的示范 4 人副本清单（15 级溶洞 <c>Territory=1036</c> 与 93 级登顶山岭 <c>Territory=1193</c>），
/// 并支持从用户配置目录自动加载/覆盖 <c>*.json</c> 清单（统一经 <see cref="DungeonManifestMigrator"/> 严格单步迁移）。
/// </summary>
public sealed class BuiltInDungeonCatalog
{
    /// <summary>15 级天然要害沙斯塔夏溶洞 TerritoryId。</summary>
    public const uint SastashaTerritoryId = 1036;

    /// <summary>15 级天然要害沙斯塔夏溶洞 ContentFinderConditionId。</summary>
    public const uint SastashaConditionId = 4;

    /// <summary>15 级天然要害沙斯塔夏溶洞 ASCII 副本标识键。</summary>
    public const string SastashaDutyKey = "sastasha";

    /// <summary>93 级山岳秘境登顶山岭（Worqor Zormor）TerritoryId。</summary>
    public const uint WorqorZormorTerritoryId = 1193;

    /// <summary>93 级山岳秘境登顶山岭 ContentFinderConditionId。</summary>
    public const uint WorqorZormorConditionId = 952;

    /// <summary>93 级山岳秘境登顶山岭 ASCII 副本标识键。</summary>
    public const string WorqorZormorDutyKey = "worqor-zormor";

    private readonly Dictionary<uint, DungeonManifest> _byTerritory = new();
    private readonly DungeonManifestMigrator _migrator;
    private readonly string? _userManifestDirectory;

    /// <summary>构造内置副本目录并可选从用户目录加载覆盖清单。</summary>
    public BuiltInDungeonCatalog(
        string? userManifestDirectory = null,
        DungeonManifestMigrator? migrator = null)
    {
        _userManifestDirectory = string.IsNullOrWhiteSpace(userManifestDirectory) ? null : userManifestDirectory.Trim();
        _migrator = migrator ?? new DungeonManifestMigrator();
        LoadBuiltIns();
        if (_userManifestDirectory is not null)
            ReloadUserOverrides();
    }

    /// <summary>当前目录中已注册的副本清单总数。</summary>
    public int Count => _byTerritory.Count;

    /// <summary>按地图 TerritoryId 查询副本清单。</summary>
    public bool TryGetByTerritory(uint territoryId, out DungeonManifest manifest) =>
        _byTerritory.TryGetValue(territoryId, out manifest!);

    /// <summary>按 ASCII 副本标识键查询副本清单。</summary>
    public bool TryGetByDutyKey(string dutyKey, out DungeonManifest manifest)
    {
        if (!string.IsNullOrWhiteSpace(dutyKey))
        {
            foreach (var item in _byTerritory.Values)
            {
                if (string.Equals(item.DutyKey, dutyKey, StringComparison.OrdinalIgnoreCase))
                {
                    manifest = item;
                    return true;
                }
            }
        }

        manifest = null!;
        return false;
    }

    /// <summary>列出全部可用副本清单（按最低等级与 TerritoryId 排序）。</summary>
    public IReadOnlyList<DungeonManifest> GetAllManifests()
    {
        var list = new List<DungeonManifest>(_byTerritory.Values);
        list.Sort(static (a, b) =>
        {
            var cmp = a.MinLevel.CompareTo(b.MinLevel);
            return cmp != 0 ? cmp : a.TerritoryId.CompareTo(b.TerritoryId);
        });
        return list;
    }

    /// <summary>在内存中注册或覆盖一份副本清单（按 TerritoryId 覆盖）。</summary>
    public bool RegisterOverride(DungeonManifest manifest)
    {
        if (manifest is null || manifest.TerritoryId == 0 || manifest.HasDisallowedInlineScript())
            return false;

        manifest.Normalize();
        _byTerritory[manifest.TerritoryId] = manifest;
        return true;
    }

    /// <summary>重新加载内置清单并扫描用户目录中的 <c>*.json</c> 覆盖文件，返回成功覆盖/加载的用户清单数。</summary>
    public int ReloadUserOverrides()
    {
        _byTerritory.Clear();
        LoadBuiltIns();

        if (string.IsNullOrWhiteSpace(_userManifestDirectory) || !Directory.Exists(_userManifestDirectory))
            return 0;

        var loaded = 0;
        var files = Directory.GetFiles(_userManifestDirectory, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < files.Length; i++)
        {
            try
            {
                var json = File.ReadAllText(files[i]);
                var migrated = _migrator.MigrateJson(json);
                if (migrated.Manifest.TerritoryId != 0)
                {
                    _byTerritory[migrated.Manifest.TerritoryId] = migrated.Manifest;
                    loaded++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
            {
                CoreLogger.Warning($"[TrustCatalog] Failed to load manifest override '{files[i]}': {ex.Message}");
            }
        }

        return loaded;
    }

    /// <summary>构造 15 级天然要害沙斯塔夏溶洞（Territory=1036）内置示范清单。</summary>
    public static DungeonManifest CreateSastashaManifest()
    {
        var manifest = new DungeonManifest
        {
            SchemaVersion = DungeonManifest.CurrentSchemaVersion,
            TerritoryId = SastashaTerritoryId,
            ContentFinderConditionId = SastashaConditionId,
            DutyKey = SastashaDutyKey,
            MinLevel = 15,
            MaxLevel = 18,
            SupportsTrust = false,
            SupportsDutySupport = true,
            SupportsDutyFinder = true,
            ScriptPath = "sastasha_coral.cs",
            Checkpoints =
            [
                new DungeonCheckpoint
                {
                    Id = "sastasha-entrance-pull",
                    Kind = DungeonCheckpointKind.PullAnchor,
                    Position = new Vec3Dto { X = 110f, Y = 5f, Z = 235f },
                    ArrivalRadiusYalms = 2.0f,
                    WaitForParty = true,
                    WaitForCombatClear = true
                },
                new DungeonCheckpoint
                {
                    Id = "sastasha-coral-switch",
                    Kind = DungeonCheckpointKind.Interactable,
                    Position = new Vec3Dto { X = 165f, Y = 4f, Z = 172f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 2000212u,
                    TargetName = "coral-switch",
                    RequiresYesNoConfirm = true,
                    WaitForCombatClear = true,
                    ScriptHookId = "coral-switch-color"
                },
                new DungeonCheckpoint
                {
                    Id = "sastasha-boss-1-chopper",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = 168f, Y = 4f, Z = 115f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 1204u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Circle,
                        Center = new Vec2Dto { X = 168f, Z = 115f },
                        Param1 = 16f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                },
                new DungeonCheckpoint
                {
                    Id = "sastasha-boss-2-madison",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = 42f, Y = -4f, Z = 85f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 1382u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Rect,
                        Center = new Vec2Dto { X = 42f, Z = 85f },
                        Param1 = 14f,
                        Param2 = 16f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                },
                new DungeonCheckpoint
                {
                    Id = "sastasha-boss-3-denn",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = -225f, Y = -18f, Z = -280f },
                    ArrivalRadiusYalms = 2.5f,
                    TargetDataId = 1206u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Circle,
                        Center = new Vec2Dto { X = -225f, Z = -280f },
                        Param1 = 20f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                }
            ],
            HazardWhitelistActionIds = [764u, 767u],
            HazardBlacklistActionIds = [762u],
            MechanicOverrides =
            [
                new MechanicOverrideRule
                {
                    Id = "sastasha-charged-whisker",
                    ActionId = 767u,
                    Kind = MechanicOverrideKind.ForceHazard,
                    RoleFilter = ManifestRoleFilter.Any,
                    ModeFilter = ManifestModeFilter.Any,
                    OverrideHazardKind = HazardKind.Circle,
                    RadiusOrLengthYalms = 7f,
                    DurationSec = 3.0f,
                    Note = "Chopper point-blank lightning circle"
                }
            ]
        };

        return manifest.Normalize();
    }

    /// <summary>构造 93 级登顶山岭（Worqor Zormor，Territory=1193）内置示范清单。</summary>
    public static DungeonManifest CreateWorqorZormorManifest()
    {
        var manifest = new DungeonManifest
        {
            SchemaVersion = DungeonManifest.CurrentSchemaVersion,
            TerritoryId = WorqorZormorTerritoryId,
            ContentFinderConditionId = WorqorZormorConditionId,
            DutyKey = WorqorZormorDutyKey,
            MinLevel = 93,
            MaxLevel = 94,
            SupportsTrust = true,
            SupportsDutySupport = true,
            SupportsDutyFinder = true,
            Checkpoints =
            [
                new DungeonCheckpoint
                {
                    Id = "wz-corridor-pull-1",
                    Kind = DungeonCheckpointKind.PullAnchor,
                    Position = new Vec3Dto { X = -108f, Y = -22f, Z = 180f },
                    ArrivalRadiusYalms = 2.0f,
                    WaitForParty = true,
                    WaitForCombatClear = true
                },
                new DungeonCheckpoint
                {
                    Id = "wz-boss-1-ryoqor-terteh",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = -108f, Y = -22f, Z = 119f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 12699u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Rect,
                        Center = new Vec2Dto { X = -108f, Z = 119f },
                        Param1 = 20f,
                        Param2 = 20f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                },
                new DungeonCheckpoint
                {
                    Id = "wz-shortcut-1",
                    Kind = DungeonCheckpointKind.Shortcut,
                    Position = new Vec3Dto { X = -108f, Y = -22f, Z = 90f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 2000700u,
                    TargetName = "shortcut-portal",
                    RequiresYesNoConfirm = true,
                    WaitForCombatClear = true
                },
                new DungeonCheckpoint
                {
                    Id = "wz-boss-2-kahderyor",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = -53f, Y = 58f, Z = -57f },
                    ArrivalRadiusYalms = 2.0f,
                    TargetDataId = 12703u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Circle,
                        Center = new Vec2Dto { X = -53f, Z = -57f },
                        Param1 = 20f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                },
                new DungeonCheckpoint
                {
                    Id = "wz-boss-3-gurfurlur",
                    Kind = DungeonCheckpointKind.BossArena,
                    Position = new Vec3Dto { X = -54f, Y = 72f, Z = -195f },
                    ArrivalRadiusYalms = 2.5f,
                    TargetDataId = 12705u,
                    WaitForCombatClear = true,
                    ArenaBounds = new ArenaBoundsDto
                    {
                        Shape = ManifestArenaShape.Rect,
                        Center = new Vec2Dto { X = -54f, Z = -195f },
                        Param1 = 20f,
                        Param2 = 20f,
                        PlayerEdgeInsetYalms = ArenaBounds.DefaultPlayerEdgeInsetYalms
                    }
                }
            ],
            HazardWhitelistActionIds = [36275u, 36280u, 36282u],
            HazardBlacklistActionIds = [36269u],
            AvoidSpellActionIds = [36275u, 36280u],
            MechanicOverrides =
            [
                new MechanicOverrideRule
                {
                    Id = "wz-b1-frost-follow-npc",
                    ActionId = 36275u,
                    Kind = MechanicOverrideKind.FollowNpc,
                    RoleFilter = ManifestRoleFilter.Any,
                    ModeFilter = ManifestModeFilter.NpcTrust,
                    DurationSec = 5.0f,
                    Note = "NPC trust mode uses soft oracle anchor during overlapping frost crystals"
                },
                new MechanicOverrideRule
                {
                    Id = "wz-b2-crystalline-crush-tank",
                    ActionId = 36280u,
                    Kind = MechanicOverrideKind.ForceHazard,
                    RoleFilter = ManifestRoleFilter.NonTank,
                    ModeFilter = ManifestModeFilter.Any,
                    OverrideHazardKind = HazardKind.Circle,
                    Certainty = HazardCertainty.AllyOwnedDynamic,
                    RadiusOrLengthYalms = 6f,
                    DurationSec = 4.5f,
                    Note = "Non-tanks keep clear of tankbuster splash"
                },
                new MechanicOverrideRule
                {
                    Id = "wz-b3-sledgehammer-stack",
                    ActionId = 36301u,
                    Kind = MechanicOverrideKind.StackOnAlly,
                    RoleFilter = ManifestRoleFilter.Any,
                    ModeFilter = ManifestModeFilter.HumanParty,
                    RadiusOrLengthYalms = 6f,
                    DurationSec = 5.0f,
                    Note = "Party stack marker on final boss"
                }
            ]
        };

        return manifest.Normalize();
    }

    private void LoadBuiltIns()
    {
        var sastasha = CreateSastashaManifest();
        _byTerritory[sastasha.TerritoryId] = sastasha;

        var worqor = CreateWorqorZormorManifest();
        _byTerritory[worqor.TerritoryId] = worqor;
    }
}
