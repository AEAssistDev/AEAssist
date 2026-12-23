using System.Text.Json;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.Mechanics.Tests;

public sealed class FflogsMechanicsDraftTests
{
    private const string Bundle = """
    {
      "actors": [
        { "id": 1, "name": "Tank", "type": "Player", "subType": "Paladin" },
        { "id": 2, "name": "Other", "type": "Player", "subType": "Warrior" },
        { "id": 3, "name": "Healer", "type": "Player", "subType": "WhiteMage" },
        { "id": 4, "name": "Dps", "type": "Player", "subType": "Monk" },
        { "id": 5, "name": "Boss", "type": "Boss", "subType": "Boss" }
      ],
      "events": [
        { "timestamp": 1000, "type": "cast", "sourceID": 5, "targetID": 1, "abilityGameID": 100 },
        { "timestamp": 1100, "type": "damage", "sourceID": 5, "targetID": 1, "abilityGameID": 100 },
        { "timestamp": 2000, "type": "cast", "sourceID": 5, "abilityGameID": 200 },
        { "timestamp": 2100, "type": "damage", "sourceID": 5, "targetID": 1, "abilityGameID": 200 },
        { "timestamp": 2101, "type": "damage", "sourceID": 5, "targetID": 2, "abilityGameID": 200 },
        { "timestamp": 2102, "type": "damage", "sourceID": 5, "targetID": 3, "abilityGameID": 200 },
        { "timestamp": 2103, "type": "damage", "sourceID": 5, "targetID": 4, "abilityGameID": 200 },
        { "timestamp": 3000, "type": "cast", "sourceID": 5, "targetID": 4, "abilityGameID": 300 },
        { "timestamp": 3100, "type": "damage", "sourceID": 5, "targetID": 4, "abilityGameID": 300 }
      ]
    }
    """;

    [Fact]
    public void ImportGeneratesRaidwideAndTankbusterHintRules()
    {
        var result = new FflogsMechanicsDraftImporter().Import(
            Bundle,
            new FflogsMechanicsImportOptions { DutyKey = "fflogs_test", TerritoryId = 1114u });
        var rules = Assert.Single(result.Document.Stages).Rules;
        var report = result.Report;

        Assert.Equal("fflogs_test", result.Document.DutyKey);
        Assert.Equal(1114u, result.Document.TerritoryId);
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, rule => rule.Trigger.Id == 100u
            && rule.Action == MechanicActionKind.TankBusterHint
            && rule.HintCode == "tankbuster");
        Assert.Contains(rules, rule => rule.Trigger.Id == 200u
            && rule.Action == MechanicActionKind.RaidwideHint
            && rule.HintCode == "raidwide");
        Assert.DoesNotContain(rules, rule => rule.Trigger.Id == 300u);
        Assert.Equal(2, report.RuleCount);
        Assert.Equal(1, report.UnclassifiedAbilities);
        Assert.Equal(3, report.BossCastEvents);
        Assert.Contains(report.Warnings, warning => warning.Contains("RaidwideHint/TankBusterHint"));
    }

    [Fact]
    public void MechanicsDraftGeneratesCleanseHintFromDispellableDebuff()
    {
        const string bundle = """
        {
          "actors": [
            { "id": 1, "name": "Tank", "type": "Player", "subType": "Paladin" },
            { "id": 2, "name": "Boss", "type": "Boss" }
          ],
          "events": [
            { "timestamp": 1000, "type": "cast", "sourceID": 2, "abilityGameID": 100 },
            { "timestamp": 1100, "type": "applydebuff", "sourceID": 2, "targetID": 1, "abilityGameID": 9001 },
            { "timestamp": 1200, "type": "applydebuff", "sourceID": 2, "targetID": 1, "abilityGameID": 9002 }
          ]
        }
        """;
        var statusIndex = new FflogsCleanseStatusIndex
        {
            DispellableStatusIds = [9001u],
        };

        var result = new FflogsMechanicsDraftImporter().Import(
            bundle,
            new FflogsMechanicsImportOptions
            {
                DutyKey = "fflogs_cleanse_test",
                TerritoryId = 1114u,
                CleanseStatusIndex = statusIndex,
            });

        var rule = Assert.Single(result.Document.Stages[0].Rules);
        Assert.Equal(MechanicActionKind.CleanseHint, rule.Action);
        Assert.Equal(MechanicTriggerKind.StatusGained, rule.Trigger.Kind);
        Assert.Equal(9001u, rule.Trigger.Id);
        Assert.Equal("cleanse", rule.HintCode);
        Assert.Equal(1, result.Report.CleanseRules);
    }

    [Fact]
    public void MechanicsDraftMergesOverlappingBossActorWindows()
    {
        const string bundle = """
        {
          "actors": [
            { "id": 1, "name": "Tank", "type": "Player", "subType": "Paladin" },
            { "id": 2, "name": "Boss A", "type": "Boss" },
            { "id": 3, "name": "Boss B", "type": "Boss" }
          ],
          "events": [
            { "timestamp": 1000, "type": "cast", "sourceID": 2, "targetID": 1, "abilityGameID": 100 },
            { "timestamp": 1100, "type": "damage", "sourceID": 2, "targetID": 1, "abilityGameID": 100 },
            { "timestamp": 1050, "type": "cast", "sourceID": 3, "targetID": 1, "abilityGameID": 200 },
            { "timestamp": 1300, "type": "damage", "sourceID": 3, "targetID": 1, "abilityGameID": 200 }
          ]
        }
        """;

        var result = new FflogsMechanicsDraftImporter().Import(
            bundle,
            new FflogsMechanicsImportOptions { DutyKey = "fflogs_merge_test", TerritoryId = 1114u });

        Assert.Single(result.Document.Stages);
        Assert.Equal(2, result.Document.Stages[0].Rules.Count);
        Assert.Contains(result.Report.Warnings, warning => warning.Contains("Merged 1 overlapping boss actor window"));
    }

    [Fact]
    public void MechanicsDraftRoundTripsThroughJsonContext()
    {
        var result = new FflogsMechanicsDraftImporter().Import(
            Bundle,
            new FflogsMechanicsImportOptions { DutyKey = "fflogs_test", TerritoryId = 1114u });
        var json = JsonSerializer.Serialize(result.Document, MechanicsJsonContext.Default.DutyMechanicsDocument);
        var roundTripped = JsonSerializer.Deserialize(json, MechanicsJsonContext.Default.DutyMechanicsDocument);

        Assert.NotNull(roundTripped);
        Assert.Equal(result.Document.DutyKey, roundTripped!.DutyKey);
        Assert.Equal(result.Document.TerritoryId, roundTripped.TerritoryId);
        Assert.Equal(2, Assert.Single(roundTripped.Stages).Rules.Count);
    }
}
