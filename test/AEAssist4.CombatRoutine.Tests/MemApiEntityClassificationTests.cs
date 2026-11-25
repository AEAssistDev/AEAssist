using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证真机帧适配器的敌对分类与读条目标。</summary>
public sealed class MemApiEntityClassificationTests
{
    [Fact]
    public void BossWithFriendlyBattleNpcsCountsAsOneAndTrainingDummiesRemainAttackable()
    {
        const uint dummyId = 5;
        IGameObject[] objects =
        [
            BattleNpc(1, 19063, new(0, 0, 7), StatusFlags.Hostile),
            BattleNpc(2, 1008, new(1, 0, 6), StatusFlags.InCombat),
            BattleNpc(3, 10490, new(-1, 0, 6), StatusFlags.InCombat),
            BattleNpc(4, 19035, new(1, 0, 7), StatusFlags.InCombat),
            BattleNpc(dummyId, 1000, new(0, 0, 20), StatusFlags.None),
        ];
        var source = Source(objects, dummyId);
        var entities = new EntitySnapshot[objects.Length];
        Assert.True(source.TryCopyEntities(entities, out var count));
        var frame = default(CombatFrame) with { Entities = entities.AsMemory(0, count) };
        Assert.Equal(1, FrameQuery.CountHostileHits(frame, new AoeCone(Vector3.Zero, 0, 12, MathF.PI / 4)));
        Assert.True(FrameQuery.HasAttackableTarget(frame with { CurrentTarget = new(dummyId) }));
        Assert.False(entities[0].InCombat);
        Assert.True(entities[1].InCombat);
        Assert.True(entities[2].InCombat);
        Assert.True(entities[3].InCombat);
        Assert.False(entities[4].InCombat);
    }

    [Theory]
    [InlineData(0x100000007ul, 7ul)]
    [InlineData(0x100000009ul, null)]
    [InlineData(0xE0000000ul, null)]
    public void EnemyCastUsesGameObjectIdToResolveTheTargetEntity(ulong castTarget, ulong? expected)
    {
        var target = BattleNpc(7, 1, Vector3.Zero, StatusFlags.None, gameObjectId: 0x100000007ul);
        var selected = BattleNpc(8, 1, Vector3.Zero, StatusFlags.None);
        var boss = BattleNpc(1, 1, Vector3.Zero, StatusFlags.Hostile, castTarget: castTarget, selected: selected);
        var entities = new EntitySnapshot[3];

        Assert.True(Source([boss, target, selected]).TryCopyEntities(entities, out var count));
        Assert.Equal(3, count);
        Assert.Equal(8ul, entities[0].CurrentTargetObjectId);
        Assert.Equal(expected, entities[0].CastTargetObjectId);
    }

    private static MemApiCombatFrameSnapshotSource Source(IGameObject[] objects, uint? dummyId = null)
    {
        var table = DispatchProxyStub.Create<IObjectTable>((method, args) => method.Name switch
        {
            "GetEnumerator" => ((IEnumerable<IGameObject>)objects).GetEnumerator(),
            "SearchById" => objects.FirstOrDefault(obj => obj.GameObjectId == (ulong)args![0]!),
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var party = DispatchProxyStub.Create<IPartyList>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var combat = DispatchProxyStub.Create<IMemApiCombat>((method, args) => method.Name == "IsDummy"
            ? args?[0] is IBattleChara actor && actor.EntityId == dummyId : DispatchProxyStub.Default(method.ReturnType));
        var target = DispatchProxyStub.Create<IMemApiTarget>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        return new MemApiCombatFrameSnapshotSource(
            clientState: null!, playerState: null!, objectTable: table, partyList: party, targetManager: null!, condition: null!,
            jobGauges: null!, countdown: null!, duty: null!, actions: null!, combat: combat, target: target, potions: null!, clock: null!);
    }

    private static IBattleNpc BattleNpc(uint id, uint dataId, Vector3 position, StatusFlags flags,
        ulong? gameObjectId = null, ulong? castTarget = null, IGameObject? selected = null) =>
        DispatchProxyStub.Create<IBattleNpc>((method, _) => method.Name switch
        {
            "get_EntityId" => id,
            "get_GameObjectId" => gameObjectId ?? id,
            "get_BaseId" => dataId,
            "get_ObjectKind" => ObjectKind.BattleNpc,
            "get_Position" => position,
            "get_HitboxRadius" => 0.5f,
            "get_IsTargetable" => true,
            "get_CurrentHp" or "get_MaxHp" => 100u,
            "get_StatusFlags" => flags,
            "get_IsCasting" => castTarget.HasValue,
            "get_CastTargetObjectId" => castTarget ?? 0ul,
            "get_TargetObject" => selected,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
}
