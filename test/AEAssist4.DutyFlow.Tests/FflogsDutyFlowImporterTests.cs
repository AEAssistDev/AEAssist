using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

public sealed class FflogsDutyFlowImporterTests
{
    private const string CombatBundle = """
    {
      "territoryId": 1114,
      "encounterName": "Test Dungeon",
      "actors": [
        { "id": 1, "gameID": 0, "name": "Tester One", "type": "Player", "subType": "1" },
        { "id": 2, "gameID": 1234, "name": "Boss One", "type": "Boss", "subType": "Boss" }
      ],
      "events": [
        { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
        { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 8, "y": 0 },
        { "timestamp": 1500, "type": "damage", "sourceID": 1, "targetID": 2, "x": 16, "y": 0 },
        { "timestamp": 2000, "type": "damage", "sourceID": 2, "targetID": 1, "targetResources": { "x": 20, "y": 0 } },
        { "timestamp": 3000, "type": "damage", "sourceID": 1, "targetID": 2, "x": 24, "y": 0 },
        { "timestamp": 4000, "type": "damage", "sourceID": 2, "targetID": 1, "targetResources": { "x": 28, "y": 0 } },
        { "timestamp": 5000, "type": "damage", "sourceID": 1, "x": 36, "y": 0 },
        { "timestamp": 6000, "type": "damage", "sourceID": 1, "x": 44, "y": 0 }
      ]
    }
    """;

    [Fact]
    public void ImportBuildsRouteAndBossArenaFromFflogsBundle()
    {
        var result = new FflogsDutyFlowImporter().Import(
            CombatBundle,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                DutyKey = "fflogs_test",
                MinLevel = 50,
                PartySize = 4,
                EntryMode = DutyEntryMode.DutySupport,
            });
        var document = result.Document;
        var report = result.Report;

        Assert.Equal(1114u, document.TerritoryId);
        Assert.Equal(456u, document.ContentFinderConditionId);
        Assert.Equal("fflogs_test", document.DutyKey);
        Assert.Equal("Test Dungeon", document.DisplayName);
        Assert.Equal(50, document.MinLevel);
        Assert.False(document.SupportsTrust);
        Assert.True(document.SupportsDutySupport);
        Assert.True(document.SupportsDutyFinder);
        Assert.True(document.AllowZeroElevation);

        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.BossArena, DutyFlowNodeKind.PullAnchor],
            document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(3, report.EmittedNodes);
        Assert.Equal(2, report.RouteNodes);
        Assert.Equal(1, report.BossNodes);
        Assert.Equal(1, report.BossWindows);
        Assert.Equal(2, report.RouteWaypoints);
        Assert.Equal(1L, report.PlayerActorId);
        Assert.Equal("Tester One", report.PlayerName);
        Assert.Equal(8, report.EventCount);
        Assert.Equal(8, report.PlayerSamples);

        var firstRoute = document.Nodes[0];
        Assert.Equal(8f, firstRoute.Position.X);
        Assert.Equal(0f, firstRoute.Position.Y);
        Assert.Single(firstRoute.Waypoints);
        Assert.Equal(0f, firstRoute.Waypoints[0].X);

        var boss = document.Nodes[1];
        Assert.Equal(16f, boss.Position.X);
        Assert.Equal(1234u, boss.PrimaryBossDataId);
        Assert.Equal("fflogs_1_boss-one", boss.BossKey);
        Assert.NotNull(boss.ArenaBounds);
        Assert.Equal(DutyArenaShape.Circle, boss.ArenaBounds!.Shape);
        Assert.Equal(22f, boss.ArenaBounds.Center.X);
        Assert.Equal(9f, boss.ArenaBounds.Radius);

        var secondRoute = document.Nodes[2];
        Assert.Equal(44f, secondRoute.Position.X);
        Assert.Single(secondRoute.Waypoints);
        Assert.Equal(36f, secondRoute.Waypoints[0].X);

        Assert.True(report.Validation.IsValid);
        Assert.Contains(report.Warnings, warning => warning.Contains("no 3D height"));
        Assert.Contains(report.Warnings, warning => warning.Contains("EventObject"));
    }

    [Fact]
    public void ImportRequiresPlayerSelectorWhenMultiplePlayersAreActive()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [
            { "id": 1, "name": "Alpha", "type": "Player" },
            { "id": 2, "name": "Beta", "type": "Player" }
          ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 100, "type": "damage", "sourceID": 2, "x": 30, "y": 0 },
            { "timestamp": 200, "type": "damage", "sourceID": 2, "x": 40, "y": 0 }
          ]
        }
        """;
        var importer = new FflogsDutyFlowImporter();

        Assert.Throws<InvalidDataException>(() => importer.Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u }));

        var result = importer.Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                PlayerSelector = "Beta",
                RouteStepYalms = 5f,
            });
        Assert.Equal(2L, result.Report.PlayerActorId);
        Assert.Equal(2, result.Report.PlayerSamples);
        Assert.Equal(40f, result.Document.Nodes[0].Position.X);
        Assert.Single(result.Document.Nodes[0].Waypoints);
        Assert.Equal(30f, result.Document.Nodes[0].Waypoints[0].X);
    }

    [Fact]
    public void ImportDetectsHundredthCoordinateScale()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [
            { "id": 1, "name": "Tester", "type": "Player" }
          ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 1000, "y": 2000 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 1100, "y": 2000 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u, RouteStepYalms = 0.5f });
        var report = result.Report;

        Assert.Equal(0.01f, report.CoordinateScale);
        Assert.Equal(1, report.RouteNodes);
        var node = Assert.Single(result.Document.Nodes);
        Assert.Equal(11f, node.Position.X);
        Assert.Equal(20f, node.Position.Z);
        Assert.Single(node.Waypoints);
        Assert.Equal(10f, node.Waypoints[0].X);
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportKeepsRouteSegmentEndWhenSamplesAreCloserThanStep()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 2, "y": 0 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u, RouteStepYalms = 100f });
        var node = Assert.Single(result.Document.Nodes);

        Assert.Equal(2f, node.Position.X);
        Assert.Single(node.Waypoints);
        Assert.Equal(0f, node.Waypoints[0].X);
    }

    [Fact]
    public void ImportMergesOverlappingBossActorWindows()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [
            { "id": 1, "name": "Tester", "type": "Player" },
            { "id": 2, "name": "Boss A", "type": "Boss" },
            { "id": 3, "name": "Boss B", "type": "Boss" }
          ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "cast", "sourceID": 2, "targetID": 1, "abilityGameID": 100 },
            { "timestamp": 1200, "type": "cast", "sourceID": 3, "targetID": 1, "abilityGameID": 200 },
            { "timestamp": 1400, "type": "damage", "sourceID": 2, "targetID": 1, "abilityGameID": 101 },
            { "timestamp": 1300, "type": "damage", "sourceID": 3, "targetID": 1, "abilityGameID": 201 },
            { "timestamp": 1350, "type": "damage", "sourceID": 3, "targetID": 1, "abilityGameID": 202 },
            { "timestamp": 2000, "type": "damage", "sourceID": 1, "x": 10, "y": 0 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u });

        Assert.Equal(1, result.Report.BossWindows);
        Assert.Equal(1, result.Report.BossNodes);
        Assert.Equal("Boss B", result.Document.Nodes[1].Label);
        Assert.Contains(result.Report.Warnings, warning => warning.Contains("Merged 1 overlapping boss actor window"));
        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.BossArena, DutyFlowNodeKind.PullAnchor],
            result.Document.Nodes.Select(node => node.Kind).ToArray());
    }

    [Fact]
    public void ImportInsertsTransitionAtLargeRouteJump()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [
            { "id": 1, "name": "Tester", "type": "Player" },
            { "id": 2, "name": "Boss", "type": "Boss" }
          ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "cast", "sourceID": 2, "targetID": 1, "abilityGameID": 100 },
            { "timestamp": 1100, "type": "damage", "sourceID": 2, "targetID": 1, "abilityGameID": 100 },
            { "timestamp": 2000, "type": "damage", "sourceID": 1, "x": 300, "y": 0 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u });

        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.BossArena, DutyFlowNodeKind.Transition, DutyFlowNodeKind.PullAnchor],
            result.Document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(1, result.Report.InferredTransitions);
        var transition = result.Document.Nodes[2];
        Assert.True(transition.ExpectedDestination.HasValue);
        Assert.Equal(300f, transition.ExpectedDestination.Value.X);
        Assert.True(result.Report.Validation.IsValid);
    }

    [Fact]
    public void ImportRebuildsHeightFromReferenceFlow()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 2, "y": 0 }
          ]
        }
        """;
        var reference = new DutyFlowDocument
        {
            TerritoryId = 1114u,
            DutyKey = "height_reference",
            Nodes =
            [
                new DutyFlowNode
                {
                    Id = "reference",
                    Kind = DutyFlowNodeKind.PullAnchor,
                    Position = new DutyFlowVector3(0f, 12f, 0f),
                    Waypoints = [new DutyFlowVector3(2f, 14f, 0f)],
                },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                HeightReference = reference,
            });
        var node = Assert.Single(result.Document.Nodes);
        var report = result.Report;

        Assert.True(report.HeightReferenceUsed);
        Assert.Equal(2, report.HeightResolvedSamples);
        Assert.Equal(0, report.HeightUnresolvedSamples);
        Assert.Equal(14f, node.Position.Y);
        Assert.Single(node.Waypoints);
        Assert.Equal(12f, node.Waypoints[0].Y);
        Assert.False(result.Document.AllowZeroElevation);
        Assert.True(report.Validation.IsValid);
    }

    [Fact]
    public void ImportHandlesBossWindowWithoutPostBossSamples()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [
            { "id": 1, "name": "Tester", "type": "Player" },
            { "id": 2, "name": "Boss", "type": "Boss" }
          ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "cast", "sourceID": 2, "abilityGameID": 100 },
            { "timestamp": 1100, "type": "damage", "sourceID": 2, "targetID": 1, "abilityGameID": 100 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u });

        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.BossArena],
            result.Document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(1, result.Report.RouteNodes);
        Assert.Equal(1, result.Report.BossNodes);
        Assert.True(result.Report.Validation.IsValid);
    }

    [Fact]
    public void ImportFillsUnresolvedHeightFromAdjacentResolvedSample()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 50, "y": 0 }
          ]
        }
        """;
        var heightIndex = new FflogsHeightIndex
        {
            Points =
            [
                new FflogsHeightPoint { TerritoryId = 1114u, X = 50f, Y = 30f, Z = 0f },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                HeightIndex = heightIndex,
            });
        var node = Assert.Single(result.Document.Nodes);

        Assert.Equal(1, result.Report.HeightResolvedSamples);
        Assert.Equal(1, result.Report.HeightFilledSamples);
        Assert.Equal(30f, node.Position.Y);
        Assert.Single(node.Waypoints);
        Assert.Equal(30f, node.Waypoints[0].Y);
    }

    [Fact]
    public void ImportSplitsRouteNodeAtInternalJump()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 10, "y": 0 },
            { "timestamp": 2000, "type": "damage", "sourceID": 1, "x": 300, "y": 0 }
          ]
        }
        """;

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u });

        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.Transition, DutyFlowNodeKind.PullAnchor],
            result.Document.Nodes.Select(node => node.Kind).ToArray());
        Assert.Equal(2, result.Report.RouteNodes);
        Assert.Equal(1, result.Report.RouteWaypoints);
        Assert.Equal(1, result.Report.InferredTransitions);
        Assert.Equal(300f, result.Document.Nodes[1].ExpectedDestination!.Value.X);
        Assert.True(result.Report.Validation.IsValid);
    }

    [Fact]
    public void ImportRebuildsHeightFromHeightIndex()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 2, "y": 0 }
          ]
        }
        """;
        var heightIndex = new FflogsHeightIndex
        {
            Points =
            [
                new FflogsHeightPoint { TerritoryId = 1114u, X = 0f, Y = 20f, Z = 0f },
                new FflogsHeightPoint { TerritoryId = 1114u, X = 2f, Y = 22f, Z = 0f },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                HeightIndex = heightIndex,
            });
        var node = Assert.Single(result.Document.Nodes);

        Assert.Equal(2, result.Report.HeightResolvedSamples);
        Assert.Equal(22f, node.Position.Y);
        Assert.Single(node.Waypoints);
        Assert.Equal(20f, node.Waypoints[0].Y);
        Assert.False(result.Document.AllowZeroElevation);
    }

    [Fact]
    public void ImportIncludesNamedGenericEobjPlacementsOnly()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 20, "y": 0 }
          ]
        }
        """;
        var eobjIndex = new LegacyTrustEobjIndex
        {
            Placements =
            [
                new LegacyTrustEobjPlacement
                {
                    TerritoryId = 1114u,
                    DataId = 901u,
                    Name = "Terminal",
                    Kind = "Generic",
                    X = 20f,
                    Z = 0f,
                },
                new LegacyTrustEobjPlacement
                {
                    TerritoryId = 1114u,
                    DataId = 902u,
                    Name = string.Empty,
                    Kind = "Generic",
                    X = 0f,
                    Z = 0f,
                },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                EobjIndex = eobjIndex,
            });

        Assert.Equal(1, result.Report.InferredInteractables);
        var interactable = Assert.Single(result.Document.Nodes, node => node.Kind == DutyFlowNodeKind.Interactable);
        Assert.Equal(901u, interactable.DataId);
        Assert.Equal(DutyInteractableKind.Generic, interactable.InteractableKind);
    }

    [Fact]
    public void ImportPrefersPreviousFloorHeightWhenMultipleReferencePointsMatch()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 20, "y": 0 }
          ]
        }
        """;
        var heightIndex = new FflogsHeightIndex
        {
            Points =
            [
                new FflogsHeightPoint { TerritoryId = 1114u, X = 20f, Y = 100f, Z = 0f },
                new FflogsHeightPoint { TerritoryId = 1114u, X = 20f, Y = 10f, Z = 0f },
                new FflogsHeightPoint { TerritoryId = 1114u, X = 0f, Y = 10f, Z = 0f },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                HeightIndex = heightIndex,
            });
        var node = Assert.Single(result.Document.Nodes);

        Assert.Equal(10f, node.Position.Y);
        Assert.Single(node.Waypoints);
        Assert.Equal(10f, node.Waypoints[0].Y);
    }

    [Fact]
    public void ImportInfersInteractablesFromEobjPlacementsNearPlayerRoute()
    {
        const string json = """
        {
          "territoryId": 1114,
          "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
          "events": [
            { "timestamp": 0, "type": "damage", "sourceID": 1, "x": 0, "y": 0 },
            { "timestamp": 1000, "type": "damage", "sourceID": 1, "x": 20, "y": 0 }
          ]
        }
        """;
        var eobjIndex = new LegacyTrustEobjIndex
        {
            Placements =
            [
                new LegacyTrustEobjPlacement
                {
                    TerritoryId = 1114u,
                    DataId = 2000329u,
                    Name = "Door",
                    Kind = "Door",
                    X = 20f,
                    Y = 0f,
                    Z = 0f,
                },
            ],
        };

        var result = new FflogsDutyFlowImporter().Import(
            json,
            new FflogsDutyFlowImportOptions
            {
                ContentFinderConditionId = 456u,
                RouteStepYalms = 100f,
                EobjIndex = eobjIndex,
            });

        Assert.Equal(
            [DutyFlowNodeKind.PullAnchor, DutyFlowNodeKind.Interactable],
            result.Document.Nodes.Select(node => node.Kind).ToArray());
        var interactable = result.Document.Nodes[1];
        Assert.Equal(2000329u, interactable.DataId);
        Assert.Equal(DutyInteractableKind.Door, interactable.InteractableKind);
        Assert.Equal(20f, interactable.Position.X);
        Assert.Equal(1, result.Report.InferredInteractables);
        Assert.Contains(result.Report.Warnings, warning => warning.Contains("inferred from EObj placement proximity"));
        Assert.True(result.Report.Validation.IsValid);
    }

    [Fact]
    public void ImportRejectsMissingConditionIdAndMissingPlayerPositions()
    {
        var importer = new FflogsDutyFlowImporter();

        Assert.Throws<InvalidDataException>(() => importer.Import(CombatBundle));
        Assert.Throws<InvalidDataException>(() => importer.Import(
            """
            {
              "territoryId": 1114,
              "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
              "events": [ { "timestamp": 0, "type": "damage", "sourceID": 1 } ]
            }
            """,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u }));
        Assert.Throws<InvalidDataException>(() => importer.Import(
            """
            {
              "territoryId": 1114,
              "actors": [ { "id": 1, "name": "Tester", "type": "Player" } ],
              "events": []
            }
            """,
            new FflogsDutyFlowImportOptions { ContentFinderConditionId = 456u }));
    }
}
