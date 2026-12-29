using System.Numerics;
using AEAssist4.CombatReplay;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Phase 2 Dossier 前置改造行为回归测试：
/// 覆盖 <see cref="EcsEncounterModule"/> 连线归属注册、<see cref="TileGridMapEffectComponent"/> 重置动作归属注册，
/// 以及 <see cref="ReplayInputLoader"/> 解析 FFLogs <c>headmarker.markerID</c> 与 <c>tether.tetherID</c> 语义。
/// </summary>
public sealed class MechanicsDossierPrereqTests
{
    private sealed class MinimalTetherEcsModule : EcsEncounterModule
    {
        public MinimalTetherEcsModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f))
        {
        }

        public override string DutyKey => "test_ecs_tether";
        public override uint TerritoryId => 0u;

        protected override void BuildBlueprint(DutyEcsBuilder builder)
        {
            builder.Action(12345u, semanticTag: 100);
            builder.Icon(218u, semanticTag: 101);
        }
    }

    [Fact]
    public void EcsEncounterModule_Emit_RegistersOwnedTetherIdsWithDedupAndClear()
    {
        var module = new MinimalTetherEcsModule();
        var world = new EncounterWorldView
        {
            NowSec = 10f,
            Player = new EncounterActor { EntityId = 1UL, PositionYalms = new Vector3(100f, 0f, 100f) },
            Actors = [],
            Party = [],
            Arena = module.CurrentBounds,
            RunState = module.RunState
        };

        module.MechWorld.RegisterOwnedActionId(12345u);
        module.MechWorld.RegisterOwnedIconId(218u);
        module.MechWorld.RegisterOwnedTetherId(267u);
        module.MechWorld.RegisterOwnedTetherId(267u);
        module.MechWorld.RegisterOwnedTetherId(0u);
        module.MechWorld.RegisterOwnedTetherId(164u);

        Assert.Equal([267u, 164u], module.MechWorld.OwnedTetherIds.ToArray());

        var sink = new EncounterMechanicSink();
        sink.BeginFrame(10f);
        module.Emit(in world, sink);

        Assert.Contains(12345u, sink.EngineOwnedActionIds.ToArray());
        Assert.Contains(218u, sink.EngineOwnedHeadmarkerIds.ToArray());
        Assert.Equal([267u, 164u], sink.EngineOwnedTetherIds.ToArray());

        module.MechWorld.ClearOwnedIds();
        Assert.Empty(module.MechWorld.OwnedTetherIds.ToArray());
    }

    [Fact]
    public void TileGridMapEffectComponent_RegisterOwnedIds_IncludesResetAllOnCastFinishedActionId()
    {
        var module = new MinimalTetherEcsModule();
        var config = TileGridMapEffectConfig.CreateRegularGrid(
            baseBounds: ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f),
            originCenterXZ: new Vector2(100f, 100f),
            cols: 4,
            rows: 4,
            cellWidth: 10f,
            cellHeight: 10f,
            startMapEffectIndex: 0,
            brokenStates: [0x00200010u],
            resetAllOnCastFinishedActionId: 39100u,
            hazardActionId: 39099u);
        var comp = new TileGridMapEffectComponent(module, in config);
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(0f);

        comp.RegisterOwnedIds(sink);

        var owned = sink.EngineOwnedActionIds.ToArray();
        Assert.Contains(39099u, owned);
        Assert.Contains(39100u, owned);
    }

    [Fact]
    public void TileGridMapEffectComponent_RegisterOwnedIds_OnlyResetIdStillRegistered()
    {
        var module = new MinimalTetherEcsModule();
        var config = TileGridMapEffectConfig.CreateRegularGrid(
            baseBounds: ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f),
            originCenterXZ: new Vector2(100f, 100f),
            cols: 2,
            rows: 2,
            cellWidth: 10f,
            cellHeight: 10f,
            startMapEffectIndex: 0,
            brokenStates: [0x00200010u],
            resetAllOnCastFinishedActionId: 39101u,
            hazardActionId: 0u);
        var comp = new TileGridMapEffectComponent(module, in config);
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(0f);

        comp.RegisterOwnedIds(sink);

        Assert.Equal([39101u], sink.EngineOwnedActionIds.ToArray());
    }

    [Fact]
    public void BuildFromFflogs_ParsesHeadmarkerMarkerIdWithPlayerInSourceId()
    {
        const string json = """
        {
          "cacheSchemaVersion": 2,
          "reportCode": "TESTRPT",
          "fightId": 1,
          "encounterId": 100,
          "startTime": 10000,
          "endTime": 180000,
          "kill": true,
          "actors": [
            { "id": 4, "gameID": 0, "name": "Alice", "type": "Player", "subType": "Paladin" },
            { "id": 10, "gameID": 12345, "name": "Boss", "type": "NPC", "subType": "Boss" }
          ],
          "events": [
            { "timestamp": 75844, "type": "headmarker", "sourceID": 4, "targetID": -1, "abilityGameID": 0, "markerID": 218 },
            { "timestamp": 76000, "type": "headmarker", "sourceID": 4, "targetID": -1, "abilityGameID": 0 }
          ]
        }
        """;

        var timeline = ReplayInputLoader.LoadFromFflogsJson(json);

        var headmarkers = timeline.Events.Where(e => e.Kind == ReplayTimelineEventKind.Headmarker).ToArray();
        Assert.Single(headmarkers);
        var hm = headmarkers[0];
        Assert.Equal(65844L, hm.AtMs);
        Assert.Equal(4L, hm.SourceActorId);
        Assert.Equal(4L, hm.TargetActorId);
        Assert.Equal(218u, hm.ActionId);
        Assert.Equal(218u, hm.AuxValue);
    }

    [Fact]
    public void BuildFromFflogs_ParsesTetherIdAndFallsBackToExtraAbilityId()
    {
        const string json = """
        {
          "cacheSchemaVersion": 2,
          "reportCode": "TESTRPT",
          "fightId": 1,
          "encounterId": 100,
          "startTime": 10000,
          "endTime": 200000,
          "kill": true,
          "actors": [
            { "id": 7, "gameID": 0, "name": "Bob", "type": "Player", "subType": "Warrior" },
            { "id": 10, "gameID": 12345, "name": "Boss", "type": "NPC", "subType": "Boss" }
          ],
          "events": [
            { "timestamp": 132401, "type": "tether", "sourceID": 10, "targetID": 7, "abilityGameID": 0, "tetherID": 267 },
            { "timestamp": 135000, "type": "tether", "sourceID": 10, "targetID": 7, "abilityGameID": 30001, "extraAbilityGameID": 164 }
          ]
        }
        """;

        var timeline = ReplayInputLoader.LoadFromFflogsJson(json);

        var tethers = timeline.Events.Where(e => e.Kind == ReplayTimelineEventKind.Tether).ToArray();
        Assert.Equal(2, tethers.Length);

        Assert.Equal(122401L, tethers[0].AtMs);
        Assert.Equal(10L, tethers[0].SourceActorId);
        Assert.Equal(7L, tethers[0].TargetActorId);
        Assert.Equal(0u, tethers[0].ActionId);
        Assert.Equal(267u, tethers[0].AuxValue);

        Assert.Equal(125000L, tethers[1].AtMs);
        Assert.Equal(30001u, tethers[1].ActionId);
        Assert.Equal(164u, tethers[1].AuxValue);
    }
}
