using System.Text;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

public sealed class LegacyTrustConfigImporterTests
{
    [Fact]
    public void ImportMapsLegacyStepsToDutyFlowNodesAndValidates()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1114,
          "ContentFinderConditionId": 456,
          "DutyId": 456,
          "FileName": "The Griffin's Crossing",
          "EntryType": 1,
          "AllSteps": [
            {
              "TargetPos": { "X": 0, "Y": 200, "Z": 0 },
              "ArriveActionType": 0,
              "Remark": "entry"
            },
            {
              "TargetPos": { "X": 5, "Y": 200, "Z": 0 },
              "ArriveActionType": 1,
              "ArriveActionData": { "TimeInSec": 2.5 },
              "Remark": "wait"
            },
            {
              "TargetPos": { "X": 10, "Y": 200, "Z": 0 },
              "ArriveActionType": 2,
              "ArriveActionData": { "WaitTimeInSec": 3 },
              "Remark": "pack"
            },
            {
              "TargetPos": { "X": 15, "Y": 200, "Z": 0 },
              "ArriveActionType": 4,
              "ArriveActionData": {
                "UnitName": "^Gate",
                "NeedYes": true,
                "DurationInSec": 5,
                "FindNearestObject": false
              },
              "Remark": "gate"
            },
            {
              "TargetPos": { "X": 20, "Y": 200, "Z": 0 },
              "ArriveActionType": 5,
              "ArriveActionData": {
                "WaitTimeInSec": 10,
                "BossAreas": [
                  {
                    "$type": "AEAssist.Avoid.CircleShape, AEAssist",
                    "Origin": { "X": 20, "Y": 200, "Z": 0 },
                    "Radius": 18
                  }
                ]
              },
              "Remark": "boss"
            },
            {
              "TargetPos": { "X": 22, "Y": 200, "Z": 0 },
              "ArriveActionType": 6,
              "ArriveActionData": { "TimeOut": 15 }
            },
            {
              "TargetPos": { "X": 25, "Y": 200, "Z": 0 },
              "ArriveActionType": 7
            }
          ]
        }
        """;

        var result = new LegacyTrustConfigImporter().Import(legacyJson);
        var document = result.Document;
        var report = result.Report;

        Assert.Equal(1114u, document.TerritoryId);
        Assert.Equal(456u, document.ContentFinderConditionId);
        Assert.Equal("the-griffins-crossing", document.DutyKey);
        Assert.Equal("The Griffin's Crossing", document.DisplayName);
        Assert.False(document.SupportsTrust);
        Assert.True(document.SupportsDutySupport);
        Assert.True(document.SupportsDutyFinder);
        Assert.Equal(7, report.SourceSteps);

        Assert.Equal(
            [
                DutyFlowNodeKind.Wait,
                DutyFlowNodeKind.PullAnchor,
                DutyFlowNodeKind.Interactable,
                DutyFlowNodeKind.BossArena,
                DutyFlowNodeKind.Wait,
            ],
            document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(5, report.EmittedNodes);
        Assert.Equal(1, report.PullAnchors);
        Assert.Equal(1, report.BossArenas);
        Assert.Equal(1, report.Interactables);
        Assert.Equal(2, report.WaitNodes);
        Assert.Equal(1, report.DiscardedWaypointSteps);

        Assert.Equal("wait", document.Nodes[0].Label);
        Assert.Equal(2.5f, document.Nodes[0].WaitTimeoutSec);
        Assert.Equal(20f, document.Nodes[1].ClearRadiusYalms);

        var interactable = document.Nodes[2];
        Assert.Equal(0u, interactable.DataId);
        Assert.True(interactable.RequiresYesNo);
        Assert.Equal("gate", interactable.Label);
        Assert.Equal(30f, interactable.SearchRadiusYalms);
        Assert.Equal(1, report.UnresolvedInteractTargets);

        var boss = document.Nodes[3];
        Assert.Equal("boss-1", boss.BossKey);
        Assert.NotNull(boss.ArenaBounds);
        Assert.Equal(DutyArenaShape.Circle, boss.ArenaBounds!.Shape);
        Assert.Equal(18f, boss.ArenaBounds.Radius);
        Assert.Equal(200f, boss.ArenaBounds.Center.Y);

        var partyWait = document.Nodes[4];
        Assert.Equal(DutyFlowWaitCondition.PartyGathered, partyWait.WaitCondition);
        Assert.Equal(4f, partyWait.WaitThreshold);
        Assert.Equal(15f, partyWait.WaitTimeoutSec);

        Assert.True(report.Validation.IsValid);
        Assert.Contains(report.Warnings, warning => warning.Contains("DataId=0"));
        Assert.Contains(report.Warnings, warning => warning.Contains("legacy waypoint"));
    }

    [Fact]
    public void ImportHonorsOverridesAndReportsDiscardedLegacyFeatures()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1114,
          "ContentFinderConditionId": 456,
          "DutyId": 456,
          "AllSteps": [
            {
              "TargetPos": { "X": 0, "Y": 0, "Z": 0 },
              "ArriveActionType": 9,
              "ArriveActionData": { "ScriptOrigin": "return true;" }
            },
            {
              "TargetPos": { "X": 5, "Y": 0, "Z": 0 },
              "ArriveActionType": 8,
              "ArriveActionData": { "TimeOut": 12, "Distance": 20 }
            },
            {
              "TargetPos": { "X": 10, "Y": 0, "Z": 0 },
              "ArriveActionType": 10,
              "ArriveActionData": { "TimeOut": 7, "Distance": 10 }
            },
            {
              "TargetPos": { "X": 15, "Y": 0, "Z": 0 },
              "ArriveActionType": 3,
              "ArriveActionData": {}
            },
            {
              "TargetPos": { "X": 20, "Y": 0, "Z": 0 },
              "ArriveActionType": 5,
              "ArriveActionData": {
                "BossAreas": [
                  {
                    "$type": "AEAssist.Avoid.RectShape, AEAssist",
                    "First": { "X": 20, "Y": 0, "Z": 5 },
                    "Second": { "X": 30, "Y": 0, "Z": 5 },
                    "Third": { "X": 30, "Y": 0, "Z": 15 },
                    "Fourth": { "X": 20, "Y": 0, "Z": 15 }
                  }
                ]
              }
            }
          ],
          "BossTriggerLines": ["line1", "line2"],
          "NeedAddDangerAreaList": [1, 2],
          "NeedIgnoreWhenAutoAddDangerArea": [3],
          "MonsterSpellNeedAvoidList": [4, 5, 6]
        }
        """;

        var options = new LegacyTrustImportOptions
        {
            TerritoryId = 2222,
            ContentFinderConditionId = 3333,
            DutyKey = "Custom Key!",
            DisplayName = "Custom Duty",
            MinLevel = 90,
            PartySize = 8,
            AllowZeroElevation = true,
        };

        var result = new LegacyTrustConfigImporter().Import(legacyJson, options);
        var document = result.Document;
        var report = result.Report;

        Assert.Equal(2222u, document.TerritoryId);
        Assert.Equal(3333u, document.ContentFinderConditionId);
        Assert.Equal("custom-key", document.DutyKey);
        Assert.Equal("Custom Duty", document.DisplayName);
        Assert.Equal(90, document.MinLevel);
        Assert.Equal(8, document.PartySize);
        Assert.True(document.AllowZeroElevation);
        Assert.True(document.SupportsDutySupport);
        Assert.True(document.SupportsDutyFinder);
        Assert.False(document.SupportsTrust);

        Assert.Equal(4, report.EmittedNodes);
        Assert.Equal(0, report.PullAnchors);
        Assert.Equal(3, report.WaitNodes);
        Assert.Equal(1, report.BossArenas);
        Assert.Equal(1, report.DiscardedInlineScripts);
        Assert.Equal(2, report.DiscardedBossTriggerLines);
        Assert.Equal(6, report.LegacySkillListEntries);
        Assert.Equal(1, report.ApproximatedSpawnWaits);
        Assert.Equal(1, report.ApproximatedCombatWaits);
        Assert.Equal(1, report.ApproximatedCutsceneWaits);
        Assert.Contains(report.Warnings, warning => warning.Contains("BossTriggerLines"));
        Assert.Contains(report.Warnings, warning => warning.Contains("skill lists"));
        Assert.Contains(report.Warnings, warning => warning.Contains("AllowZeroElevation=True"));

        Assert.Equal(DutyFlowNodeKind.Wait, document.Nodes[0].Kind);
        Assert.Equal(DutyFlowNodeKind.Wait, document.Nodes[1].Kind);
        Assert.Equal(DutyFlowNodeKind.Wait, document.Nodes[2].Kind);
        Assert.Equal(DutyFlowNodeKind.BossArena, document.Nodes[3].Kind);

        var arena = document.Nodes[3].ArenaBounds;
        Assert.NotNull(arena);
        Assert.Equal(DutyArenaShape.ConvexPolygon, arena!.Shape);
        Assert.Equal(4, arena.Vertices.Count);
        Assert.Equal(25f, arena.Center.X);
        Assert.Equal(10f, arena.Center.Z);
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportedDocumentRoundTripsThroughCatalogParser()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1114,
          "ContentFinderConditionId": 456,
          "DutyId": 456,
          "FileName": "roundtrip",
          "AllSteps": [
            { "TargetPos": { "X": 0, "Y": 5, "Z": 0 }, "ArriveActionType": 2 },
            {
              "TargetPos": { "X": 10, "Y": 5, "Z": 0 },
              "ArriveActionType": 5,
              "ArriveActionData": {
                "BossAreas": [
                  {
                    "$type": "AEAssist.Avoid.CircleShape, AEAssist",
                    "Origin": { "X": 10, "Y": 5, "Z": 0 },
                    "Radius": 20
                  }
                ]
              }
            }
          ]
        }
        """;

        var result = new LegacyTrustConfigImporter().Import(legacyJson);
        var bytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(result.Document, DutyFlowJsonContext.Default.DutyFlowDocument));

        var parsed = DutyFlowCatalog.TryParseAndValidate(
            "migrated.flow.json",
            bytes,
            DutyFlowValidationOptions.Default,
            out var roundTripped,
            out var error);

        Assert.True(parsed, error?.Message);
        Assert.NotNull(roundTripped);
        Assert.Equal(result.Document.TerritoryId, roundTripped!.TerritoryId);
        Assert.Equal(result.Document.DutyKey, roundTripped.DutyKey);
        Assert.Equal(result.Document.Nodes.Count, roundTripped.Nodes.Count);
        Assert.Equal(DutyFlowNodeKind.BossArena, roundTripped.Nodes[1].Kind);
        Assert.Equal(20f, roundTripped.Nodes[1].ArenaBounds!.Radius);
    }

    [Fact]
    public void ImportSupportsLegacySplitActionStepsAndDiscardsWaypoints()
    {
        const string legacyJson = """
        {
          "$type": "Trust.Core.DungeonConfig, Trust",
          "TerritoryId": 1193,
          "ContentFinderConditionId": 824,
          "DutyId": 952,
          "MapBaseName": "Worqor Zormor",
          "Steps": [
            {
              "$type": "Trust.Core.StepData, Trust",
              "TargetPos": { "X": -108.0, "Y": 600.0, "Z": 150.0 },
              "HumanMove": false
            },
            {
              "$type": "Trust.Core.StepData, Trust",
              "TargetPos": { "X": -108.0, "Y": 100.0, "Z": 120.0 },
              "HumanMove": false
            },
            {
              "$type": "Trust.DungeonController.ArriveStepAction_Wait, Trust",
              "TimeInSec": 2.0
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
                  "Center": { "X": -108.0, "Y": -22.0, "Z": 119.0 },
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
              "Code": "public class Coral { }"
            }
          ]
        }
        """;

        var result = new LegacyTrustConfigImporter().Import(legacyJson);
        var document = result.Document;
        var report = result.Report;

        Assert.Equal(1193u, document.TerritoryId);
        Assert.Equal(824u, document.ContentFinderConditionId);
        Assert.Equal("worqor-zormor", document.DutyKey);
        Assert.Equal("Worqor Zormor", document.DisplayName);
        Assert.Equal(
            [DutyFlowNodeKind.Wait, DutyFlowNodeKind.BossArena],
            document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(2, report.EmittedNodes);
        Assert.Equal(1, report.WaitNodes);
        Assert.Equal(1, report.BossArenas);
        Assert.Equal(1, report.DiscardedWaypointSteps);
        Assert.Equal(1, report.SuspiciousElevationSteps);
        Assert.Equal(1, report.DiscardedInlineScripts);
        Assert.Equal(1, report.StepsWithoutFinitePosition);

        var wait = document.Nodes[0];
        Assert.Equal(-108f, wait.Position.X);
        Assert.Equal(100f, wait.Position.Y);
        Assert.Equal(120f, wait.Position.Z);
        Assert.Equal(2f, wait.WaitTimeoutSec);

        var boss = document.Nodes[1];
        Assert.Equal(-108f, boss.Position.X);
        Assert.Equal(-22f, boss.Position.Y);
        Assert.Equal(119f, boss.Position.Z);
        Assert.NotNull(boss.ArenaBounds);
        Assert.Equal(DutyArenaShape.Circle, boss.ArenaBounds!.Shape);
        Assert.Equal(19.5f, boss.ArenaBounds.Radius);
        Assert.Contains(report.Warnings, warning => warning.Contains("usable legacy boss areas"));
        Assert.Contains(report.Warnings, warning => warning.Contains("legacy waypoint"));
        Assert.Contains(report.Warnings, warning => warning.Contains("DutyId 952"));
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportMapsSafeRectDirectFieldsAsRectBounds()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1193,
          "ContentFinderConditionId": 824,
          "DutyId": 952,
          "Steps": [
            {
              "$type": "Trust.Core.StepData, Trust",
              "TargetPos": { "X": 0.0, "Y": 10.0, "Z": 0.0 }
            },
            {
              "$type": "Trust.DungeonController.ArriveStepAction_AgainstBoss, Trust",
              "BossAreas": [
                {
                  "$type": "AEAssist.Avoid.SafeRectShape, AEAssist",
                  "Center": { "X": 0.0, "Y": 10.0, "Z": 0.0 },
                  "HalfWidth": 20.0,
                  "HalfLength": 30.0,
                  "Rotation": 0.5
                }
              ]
            }
          ]
        }
        """;

        var result = new LegacyTrustConfigImporter().Import(legacyJson);
        var document = result.Document;
        var report = result.Report;

        var boss = Assert.Single(document.Nodes);
        Assert.Equal(DutyFlowNodeKind.BossArena, boss.Kind);
        Assert.Equal(1, report.DiscardedWaypointSteps);
        Assert.NotNull(boss.ArenaBounds);
        Assert.Equal(DutyArenaShape.Rect, boss.ArenaBounds!.Shape);
        Assert.Equal(20f, boss.ArenaBounds.HalfWidth);
        Assert.Equal(30f, boss.ArenaBounds.HalfDepth);
        Assert.Equal(0.5f, boss.ArenaBounds.RotationRad);
        Assert.Equal(10f, boss.ArenaBounds.Center.Y);
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportResolvesLegacyUnitNameWithEobjIndex()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1193,
          "ContentFinderConditionId": 824,
          "Steps": [
            {
              "TargetPos": { "X": 4.0, "Y": 5.0, "Z": 6.0 },
              "ArriveActionType": 4,
              "ArriveActionData": {
                "UnitName": "gate|门",
                "FindNearestObject": false,
                "NeedYes": true
              }
            }
          ]
        }
        """;
        var index = new LegacyTrustEobjIndex
        {
            Names =
            [
                new LegacyTrustEobjNameEntry { DataId = 2000329u, Name = "Gate", Plural = "Gates", Kind = "Door" },
                new LegacyTrustEobjNameEntry { DataId = 2000355u, Name = "Other Door", Kind = "Door" },
            ],
            Placements =
            [
                new LegacyTrustEobjPlacement
                {
                    TerritoryId = 1193u, DataId = 2000329u, Name = "Gate", Kind = "Door", X = 5f, Y = 5f, Z = 6f,
                },
                new LegacyTrustEobjPlacement
                {
                    TerritoryId = 1193u, DataId = 2000355u, Name = "Other Door", Kind = "Door", X = 200f, Y = 5f, Z = 6f,
                },
            ],
        };

        var result = new LegacyTrustConfigImporter().Import(
            legacyJson,
            new LegacyTrustImportOptions { EobjIndex = index });
        var node = Assert.Single(result.Document.Nodes);
        var report = result.Report;

        Assert.Equal(DutyFlowNodeKind.Interactable, node.Kind);
        Assert.Equal(2000329u, node.DataId);
        Assert.Equal(DutyInteractableKind.Door, node.InteractableKind);
        Assert.True(node.RequiresYesNo);
        Assert.Equal(1, report.ResolvedInteractTargets);
        Assert.Equal(0, report.UnresolvedInteractTargets);
        Assert.Equal(0, report.AmbiguousInteractTargets);
        Assert.Contains(report.Warnings, warning => warning.Contains("resolved to static DataId"));
    }

    [Fact]
    public void ImportReportsAmbiguousLegacyUnitNameWithoutPlacements()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1193,
          "ContentFinderConditionId": 824,
          "Steps": [
            {
              "TargetPos": { "X": 4.0, "Y": 5.0, "Z": 6.0 },
              "ArriveActionType": 4,
              "ArriveActionData": { "UnitName": "door|门", "NeedYes": false }
            }
          ]
        }
        """;
        var index = new LegacyTrustEobjIndex
        {
            Names =
            [
                new LegacyTrustEobjNameEntry { DataId = 2000329u, Name = "Door", Kind = "Door" },
                new LegacyTrustEobjNameEntry { DataId = 2000355u, Name = "Door", Kind = "Door" },
            ],
        };

        var result = new LegacyTrustConfigImporter().Import(
            legacyJson,
            new LegacyTrustImportOptions { EobjIndex = index });
        var node = Assert.Single(result.Document.Nodes);
        var report = result.Report;

        Assert.Equal(DutyFlowNodeKind.Interactable, node.Kind);
        Assert.Equal(0u, node.DataId);
        Assert.Equal(0, report.ResolvedInteractTargets);
        Assert.Equal(1, report.UnresolvedInteractTargets);
        Assert.Equal(1, report.AmbiguousInteractTargets);
        Assert.Contains(report.Warnings, warning => warning.Contains("matched multiple EObj names"));
    }

    [Fact]
    public void ImportMapsDonutSafeRadiusAndNestedSafeRectSemantics()
    {
        const string legacyJson = """
        {
          "TerritoryTypeId": 1193,
          "ContentFinderConditionId": 824,
          "AllSteps": [
            {
              "TargetPos": { "X": 5.0, "Y": 5.0, "Z": 0.0 },
              "ArriveActionType": 5,
              "ArriveActionData": {
                "BossAreas": [
                  {
                    "$type": "AEAssist.Avoid.DonutShape, AEAssist",
                    "Origin": { "X": 5.0, "Y": 5.0, "Z": 0.0 },
                    "SafeRadius": 15.0,
                    "SafeRadiusOut": 0.0
                  }
                ]
              }
            },
            {
              "TargetPos": { "X": 30.0, "Y": 5.0, "Z": 0.0 },
              "ArriveActionType": 5,
              "ArriveActionData": {
                "BossAreas": [
                  {
                    "$type": "AEAssist.Avoid.SafeRectShape, AEAssist",
                    "MaxRadius": 150.0,
                    "Origin": { "X": 1.0, "Y": 1.0, "Z": 1.0 },
                    "RectShape": {
                      "First": { "X": 25.0, "Y": 5.0, "Z": -5.0 },
                      "Second": { "X": 35.0, "Y": 5.0, "Z": -5.0 },
                      "Third": { "X": 35.0, "Y": 5.0, "Z": 5.0 },
                      "Fourth": { "X": 25.0, "Y": 5.0, "Z": 5.0 }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

        var result = new LegacyTrustConfigImporter().Import(legacyJson);
        var document = result.Document;
        var report = result.Report;

        Assert.Equal(2, report.BossArenas);
        Assert.Equal(0, report.ApproximatedArenaBounds);
        Assert.Equal(
            [DutyFlowNodeKind.BossArena, DutyFlowNodeKind.BossArena],
            document.Nodes.Select(node => node.Kind).ToArray());

        var donut = document.Nodes[0].ArenaBounds;
        Assert.NotNull(donut);
        Assert.Equal(DutyArenaShape.Circle, donut!.Shape);
        Assert.Equal(15f, donut.Radius);
        Assert.Equal(5f, donut.Center.X);

        var safeRect = document.Nodes[1].ArenaBounds;
        Assert.NotNull(safeRect);
        Assert.Equal(DutyArenaShape.ConvexPolygon, safeRect!.Shape);
        Assert.Equal(4, safeRect.Vertices.Count);
        Assert.Equal(30f, safeRect.Center.X);
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportRejectsInvalidLegacyPayloads()
    {
        var importer = new LegacyTrustConfigImporter();

        Assert.Throws<ArgumentException>(() => importer.Import(" "));
        Assert.Throws<InvalidDataException>(() => importer.Import("[]"));
        Assert.Throws<InvalidDataException>(() => importer.Import("{}"));
        Assert.Throws<InvalidDataException>(() => importer.Import("""{ "TerritoryTypeId": 1114 }"""));
        Assert.Throws<InvalidDataException>(() => importer.Import("""
        {
          "TerritoryTypeId": 1114,
          "ContentFinderConditionId": 5,
          "AllSteps": [ { "ArriveActionType": 0 } ]
        }
        """));
        Assert.Throws<InvalidDataException>(() => importer.Import("""
        {
          "TerritoryTypeId": 1114,
          "AllSteps": [
            {
              "TargetPos": { "X": 0.0, "Y": 5.0, "Z": 0.0 },
              "ArriveActionType": 2
            }
          ]
        }
        """));
        Assert.Throws<InvalidDataException>(() => importer.Import("""
        {
          "TerritoryTypeId": 1114,
          "DutyId": 456,
          "AllSteps": [
            {
              "TargetPos": { "X": 0.0, "Y": 5.0, "Z": 0.0 },
              "ArriveActionType": 2
            }
          ]
        }
        """));
    }
}
