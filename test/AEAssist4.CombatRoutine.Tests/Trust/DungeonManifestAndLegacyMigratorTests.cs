using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 副本清单严格 N→N+1 单步版本迁移、单文件职能/模式过滤、内置目录覆盖与旧版 TrustConfig 离线迁移器测试。
/// </summary>
public sealed class DungeonManifestAndLegacyMigratorTests
{
    [Fact]
    public void ManifestMigratorPerformsStrictSingleStepMigrationAndRejectsInlineCode()
    {
        const string v1Json = """
        {
          "version": 1,
          "territoryId": 1036,
          "contentFinderConditionId": 4,
          "dutyKey": "sastasha",
          "whitelistSpells": [764, 767],
          "blacklistSpells": [762],
          "scriptPath": "sastasha_coral.cs",
          "mechanicOverrides": [
            { "id": "r1", "actionId": 767, "kind": "forceHazard", "radiusOrLengthYalms": 7 }
          ]
        }
        """;

        var migrator = new DungeonManifestMigrator();
        var result = migrator.MigrateJson(v1Json);

        Assert.Equal(1, result.OriginalVersion);
        Assert.Equal(DungeonManifest.CurrentSchemaVersion, result.FinalVersion);
        Assert.Equal(["v1->v2"], result.AppliedSteps);
        Assert.Equal(1036u, result.Manifest.TerritoryId);
        Assert.Equal([764u, 767u], result.Manifest.HazardWhitelistActionIds);
        Assert.Equal([762u], result.Manifest.HazardBlacklistActionIds);
        Assert.True(result.Manifest.SupportsDutySupport);
        var rule = Assert.Single(result.Manifest.MechanicOverrides);
        Assert.Equal(ManifestRoleFilter.Any, rule.RoleFilter);
        Assert.Equal(ManifestModeFilter.Any, rule.ModeFilter);

        // 严禁跳步迁移器（N -> N+2 直接抛出异常）。
        Assert.Throws<InvalidOperationException>(() =>
            new DungeonManifestMigrator([new BadSkipStep()]));

        // 严禁 JSON 内联 C# 代码。
        const string inlineScriptJson = """
        {
          "schemaVersion": 2,
          "territoryId": 1036,
          "scriptPath": "public class Evil { void Run() {} }"
        }
        """;
        Assert.Throws<InvalidDataException>(() => migrator.MigrateJson(inlineScriptJson));

        const string inlinePropJson = """
        {
          "schemaVersion": 2,
          "territoryId": 1036,
          "inlineScript": "return true;"
        }
        """;
        Assert.Throws<InvalidDataException>(() => migrator.MigrateJson(inlinePropJson));

        // 拒绝高于当前版本的未来 Schema。
        const string futureJson = """{ "schemaVersion": 99, "territoryId": 1036 }""";
        Assert.Throws<InvalidDataException>(() => migrator.MigrateJson(futureJson));
    }

    [Fact]
    public void SingleTerritoryManifestFiltersOverridesByRoleAndMode()
    {
        var catalog = new BuiltInDungeonCatalog();
        Assert.True(catalog.TryGetByTerritory(BuiltInDungeonCatalog.SastashaTerritoryId, out var sastasha));
        Assert.True(catalog.TryGetByTerritory(BuiltInDungeonCatalog.WorqorZormorTerritoryId, out var worqor));
        Assert.Equal(BuiltInDungeonCatalog.SastashaDutyKey, sastasha.DutyKey);
        Assert.Equal(BuiltInDungeonCatalog.WorqorZormorDutyKey, worqor.DutyKey);
        Assert.True(worqor.Checkpoints.Count >= 4);

        var nonTankRule = worqor.MechanicOverrides.First(r => r.RoleFilter == ManifestRoleFilter.NonTank);
        Assert.False(nonTankRule.Matches(JobRole.Tank, PartyPlayMode.NpcTrustMode, DutyEntryMode.Trust));
        Assert.True(nonTankRule.Matches(JobRole.Healer, PartyPlayMode.NpcTrustMode, DutyEntryMode.Trust));
        Assert.True(nonTankRule.Matches(JobRole.MeleeDps, PartyPlayMode.HumanPartyMode, DutyEntryMode.DutyFinder));

        var npcOnlyRule = worqor.MechanicOverrides.First(r => r.ModeFilter == ManifestModeFilter.NpcTrust);
        Assert.True(npcOnlyRule.Matches(JobRole.Tank, PartyPlayMode.NpcTrustMode, DutyEntryMode.Trust));
        Assert.False(npcOnlyRule.Matches(JobRole.Tank, PartyPlayMode.HumanPartyMode, DutyEntryMode.DutyFinder));

        var humanOnlyRule = worqor.MechanicOverrides.First(r => r.ModeFilter == ManifestModeFilter.HumanParty);
        Assert.True(humanOnlyRule.Matches(JobRole.MagicDps, PartyPlayMode.HumanPartyMode, DutyEntryMode.DutyFinder));
        Assert.False(humanOnlyRule.Matches(JobRole.MagicDps, PartyPlayMode.NpcTrustMode, DutyEntryMode.Trust));
    }

    [Fact]
    public void LegacyTrustConfigMigratorExtractsBossAreasAndListsWhileDiscardingSetPosAndHighAltitudeWaypoints()
    {
        const string legacyJson = """
        {
          "$type": "Trust.Core.DungeonConfig, Trust",
          "TerritoryId": 1193,
          "DutyId": 952,
          "MapBaseName": "Worqor Zormor",
          "NeedAddDangerAreaList": [36275, 36280],
          "NeedIgnoreWhenAutoAddDangerArea": [36269],
          "MonsterSpellNeedAvoidList": [36282],
          "BossTriggerLines": ["line-a", "line-b"],
          "Steps": [
            {
              "$type": "Trust.Core.StepData, Trust",
              "TargetPos": { "X": -108.0, "Y": 600.0, "Z": 150.0 },
              "HumanMove": false
            },
            {
              "$type": "Trust.Core.StepData, Trust",
              "TargetPos": { "X": -100.0, "Y": -474.0, "Z": 120.0 },
              "HumanMove": true
            },
            {
              "$type": "Trust.DungeonController.ArriveStepAction_AgainstBoss, Trust",
              "BossAreas": [
                {
                  "$type": "AEAssist.Avoid.DonutShape, AEAssist",
                  "Center": { "X": -108.0, "Y": -22.0, "Z": 119.0 },
                  "InnerRadius": 19.5
                },
                {
                  "$type": "AEAssist.Avoid.SafeRectShape, AEAssist",
                  "Center": { "X": -54.0, "Y": 72.0, "Z": -195.0 },
                  "HalfWidth": 20.0,
                  "HalfLength": 20.0
                },
                {
                  "$type": "AEAssist.Avoid.DonutShape, AEAssist",
                  "Center": { "X": 0.0, "Y": 600.0, "Z": 0.0 },
                  "InnerRadius": 15.0
                }
              ]
            },
            {
              "$type": "Trust.Script.StepActionScript, Trust",
              "Code": "public class Coral : IStepActionScript { }"
            },
            {
              "$type": "Trust.SpellReaction.SpellResolver_Back, Trust",
              "SpellId": 36299,
              "Role": "NonTank"
            }
          ]
        }
        """;

        var migrator = new LegacyTrustConfigMigrator();
        var result = migrator.Migrate(legacyJson);

        Assert.Equal(1193u, result.Manifest.TerritoryId);
        Assert.Equal(952u, result.Manifest.ContentFinderConditionId);
        Assert.Equal([36275u, 36280u], result.Manifest.HazardWhitelistActionIds);
        Assert.Equal([36269u], result.Manifest.HazardBlacklistActionIds);
        Assert.Equal([36282u], result.Manifest.AvoidSpellActionIds);

        // 仅保留 2 个合法地面 Boss 场地，第 3 个 Y=600 BossArea 被丢弃。
        Assert.Equal(2, result.Manifest.Checkpoints.Count);
        Assert.All(result.Manifest.Checkpoints, cp =>
        {
            Assert.Equal(DungeonCheckpointKind.BossArena, cp.Kind);
            Assert.True(MathF.Abs(cp.Position.Y) < 200f);
            Assert.NotNull(cp.ArenaBounds);
        });
        Assert.Equal(ManifestArenaShape.Circle, result.Manifest.Checkpoints[0].ArenaBounds!.Shape);
        Assert.Equal(19.5f, result.Manifest.Checkpoints[0].ArenaBounds!.Param1);
        Assert.Equal(ManifestArenaShape.Rect, result.Manifest.Checkpoints[1].ArenaBounds!.Shape);

        // 显式丢弃旧 SetPos 路点、高空/地底坐标、内联脚本与 BossTriggerLines。
        Assert.Equal(2, result.Report.DiscardedWaypointStepCount);
        Assert.Equal(3, result.Report.DiscardedHighAltitudeCoordCount);
        Assert.Equal(1, result.Report.DiscardedInlineScriptCount);
        Assert.Equal(2, result.Report.DiscardedTriggerLineCount);
        Assert.True(result.Report.ExtractedMechanicRuleCount >= 2);
        Assert.Contains(result.Manifest.MechanicOverrides, r => r.ActionId == 36299u && r.Kind == MechanicOverrideKind.FaceAway && r.RoleFilter == ManifestRoleFilter.NonTank);
        Assert.Null(result.Manifest.ScriptPath);
    }

    [Fact]
    public void UserDirectoryOverrideReplacesBuiltInManifestAndTrustSettingsNormalizesSafely()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ae4-trust-cat-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var customJson = """
            {
              "schemaVersion": 2,
              "territoryId": 1036,
              "contentFinderConditionId": 4,
              "dutyKey": "sastasha-custom",
              "minLevel": 15,
              "maxLevel": 18,
              "hazardWhitelistActionIds": [9999]
            }
            """;
            File.WriteAllText(Path.Combine(tempDir, "1036.json"), customJson);

            var catalog = new BuiltInDungeonCatalog(tempDir);
            Assert.True(catalog.TryGetByTerritory(1036u, out var overridden));
            Assert.Equal("sastasha-custom", overridden.DutyKey);
            Assert.Equal([9999u], overridden.HazardWhitelistActionIds);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }

        var settings = new TrustSettings
        {
            ActiveRunPlanId = "missing-id",
            RunPlans = [],
            Radar = new RadarUiSettings { ZoomScale = 99f },
            Coop = new CoopSettings { SafetyMarginYalms = -5f, ArrivalDeadbandYalms = 0.01f }
        }.Normalize();

        var plan = settings.GetActiveRunPlan();
        Assert.Equal(DutyRunPlan.DefaultPlanId, settings.ActiveRunPlanId);
        Assert.Equal(3.0f, settings.Radar.ZoomScale);
        Assert.Equal(0.10f, settings.Coop.SafetyMarginYalms);
        Assert.Equal(MovementArbiter.MinArrivalDeadbandYalms, settings.Coop.ArrivalDeadbandYalms);
        Assert.NotEmpty(plan.LevelBandRules);
    }

    private sealed class BadSkipStep : IDungeonManifestMigrationStep
    {
        public int FromVersion => 1;
        public int ToVersion => 3;
        public JsonObject Migrate(JsonObject root) => root;
    }
}
