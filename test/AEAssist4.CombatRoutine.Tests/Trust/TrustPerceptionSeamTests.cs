using System.Numerics;
using System.Runtime.InteropServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Xunit;
using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using NativeGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using VisibilityFlags = FFXIVClientStructs.FFXIV.Client.Game.Object.VisibilityFlags;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>验证 Trust v3 底层感知接缝（实体扩展字段、Status.ExtraParam、EventVfx/LegacyMapEffect 与仿真世界传递）。</summary>
public sealed unsafe class TrustPerceptionSeamTests
{
    [Fact]
    public void ContractVersionAndLegacyConstructorsRemainBackwardCompatible()
    {
        Assert.Equal(2, CombatRoutineContractVersion.Current);

        var entity = new EntitySnapshot(
            ObjectId: 100,
            DataId: 200,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: Vector3.Zero,
            HitboxRadiusYalms: 1.5f,
            FacingRadians: 0f,
            IsMoving: null,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 1000,
            MaxHp: 1000,
            CurrentMp: 0,
            MaxMp: 0,
            CurrentTargetObjectId: null);

        Assert.Null(entity.ObjectKind);
        Assert.Null(entity.OwnerObjectId);
        Assert.Null(entity.EventState);
        Assert.Null(entity.ModelState);
        Assert.Null(entity.AnimState1);
        Assert.Null(entity.AnimState2);
        Assert.Null(entity.RenderFlags);
        Assert.Null(entity.CastTotalMs);

        var status = new StatusSnapshot(100, 3001, 1, 12_000, 1);
        Assert.Null(status.ExtraParam);

        Assert.Equal((byte)0, (byte)EntityObjectKind.Unknown);
        Assert.Equal((byte)7, (byte)EntityObjectKind.EventObj);
        Assert.Equal((byte)14, (byte)EntityObjectKind.CardStand);
        Assert.Equal((byte)15, (byte)EntityObjectKind.Ornament);
        Assert.True(CombatEventKind.EventVfx > CombatEventKind.NpcYell);
        Assert.True(CombatEventKind.LegacyMapEffect > CombatEventKind.EventVfx);
    }

    [Fact]
    public void SnapshotSourcePopulatesObjectKindOwnerCastTotalAndTrustNativeFieldsSafely()
    {
        var clock = new FakeClock { ElapsedMs = 1000 };
        var castVtable = new NativeCharacter.CharacterVirtualTable { GetCastInfo = &PresentCastInfo };
        var bossNative = new CharacterWithCast
        {
            Character = new NativeCharacter
            {
                VirtualTable = &castVtable,
                EventState = 3,
                RenderFlags = (VisibilityFlags)0x0000_0042UL,
            },
            Cast = new CastInfo
            {
                IsCasting = true,
                ActionId = 9901,
                TargetId = new() { Id = 1UL },
                CurrentCastTime = 1.0f,
                TotalCastTime = 3.5f
            }
        };
        bossNative.Character.Timeline.ModelState = 7;
        bossNative.Character.Timeline.AnimationState[0] = 11;
        bossNative.Character.Timeline.AnimationState[1] = 22;

        var neurolinkNative = new NativeGameObject
        {
            EventState = 5,
            RenderFlags = (VisibilityFlags)0x0000_0010UL
        };

        var player = Player(1);
        var boss = BattleNpc(20, 8112, ownerId: 10, address: (nint)(&bossNative));
        var neurolink = EventObject(30, 2008819, ObjectKind.EventObj, ownerId: 0xE0000000u, address: (nint)(&neurolinkNative));
        var cardStand = EventObject(31, 2009999, ObjectKind.CardStand, ownerId: 0u, address: (nint)0x1000);

        var source = CreateSnapshotSource(clock, [player, boss, neurolink, cardStand], localPlayer: player, attackableId: 20);
        var buffer = new EntitySnapshot[8];

        // 默认未开启 Trust 活跃采样时：基础字段（ObjectKind/OwnerObjectId/CastTotalMs）填充，原生扩展态为 null。
        Assert.True(source.TryCopyEntities(buffer, out var count));
        Assert.Equal(4, count);
        Assert.Equal(EntityObjectKind.Player, buffer[0].ObjectKind);
        Assert.Equal(EntityObjectKind.BattleNpc, buffer[1].ObjectKind);
        Assert.Equal(10UL, buffer[1].OwnerObjectId);
        Assert.Equal(3500L, buffer[1].CastTotalMs);
        Assert.Null(buffer[1].EventState);
        Assert.Null(buffer[1].RenderFlags);
        Assert.Null(buffer[1].ModelState);
        Assert.Null(buffer[1].AnimState1);
        Assert.Null(buffer[1].AnimState2);
        Assert.Equal(EntityObjectKind.EventObj, buffer[2].ObjectKind);
        Assert.Null(buffer[2].OwnerObjectId);
        Assert.Equal(EntityObjectKind.CardStand, buffer[3].ObjectKind);
        Assert.Null(buffer[3].OwnerObjectId);

        // 开启 Trust 活跃采样后：安全读取原生字段；EventObj 不越界读 Character.Timeline；无效地址安全退回 null。
        source.SetTrustActiveSampling(true);
        Assert.True(source.TryCopyEntities(buffer, out count));
        Assert.Equal(4, count);

        Assert.Equal((byte)3, buffer[1].EventState);
        Assert.Equal(0x42, buffer[1].RenderFlags);
        Assert.Equal((byte)7, buffer[1].ModelState);
        Assert.Equal((byte)11, buffer[1].AnimState1);
        Assert.Equal((byte)22, buffer[1].AnimState2);

        Assert.Equal((byte)5, buffer[2].EventState);
        Assert.Equal(0x10, buffer[2].RenderFlags);
        Assert.Null(buffer[2].ModelState);
        Assert.Null(buffer[2].AnimState1);
        Assert.Null(buffer[2].AnimState2);

        Assert.Null(buffer[3].EventState);
        Assert.Null(buffer[3].RenderFlags);
    }

    [Fact]
    public void SnapshotSourcePreserves16BitStatusExtraParamAnd256EntityCapacityWithoutTruncatingEventObj()
    {
        var clock = new FakeClock { ElapsedMs = 2000 };
        var statusVtable = new NativeCharacter.CharacterVirtualTable { GetStatusManager = &PresentStatusManager };
        var playerNative = new CharacterWithStatuses { Character = new() { VirtualTable = &statusVtable } };
        playerNative.Statuses.Status[0] = new Status
        {
            StatusId = 1257,
            Param = 0x0204,
            RemainingTime = 9.5f,
            SourceObject = new() { Id = 0x100000020UL }
        };

        var player = Player(1, address: (nint)(&playerNative));
        var objects = new IGameObject[200];
        objects[0] = player;
        for (var i = 1; i < 199; i++)
            objects[i] = BattleNpc((uint)(100 + i), 5000u, ownerId: 0, address: 0);
        objects[199] = EventObject(9001, 2008819, ObjectKind.EventObj, ownerId: 101, address: 0);

        var source = CreateSnapshotSource(clock, objects, localPlayer: player);
        source.SetTrustActiveSampling(true);

        var publisher = new CombatFramePublisher(new HeadlessFrameSource(source), new TargetMemory());
        EntitySnapshot? foundNeurolink = null;
        StatusSnapshot? foundStatus = null;
        var entityCount = 0;

        Assert.True(publisher.TryPublish((in CombatFrame frame) =>
        {
            entityCount = frame.Entities.Length;
            foreach (ref readonly var entity in frame.Entities.Span)
            {
                if (entity.ObjectId == 9001)
                    foundNeurolink = entity;
            }
            if (frame.Statuses.Length > 0)
                foundStatus = frame.Statuses.Span[0];
        }));

        Assert.Equal(200, entityCount);
        Assert.NotNull(foundNeurolink);
        Assert.Equal(EntityObjectKind.EventObj, foundNeurolink.Value.ObjectKind);
        Assert.Equal(101UL, foundNeurolink.Value.OwnerObjectId);

        Assert.NotNull(foundStatus);
        Assert.Equal((ushort)0x0204, foundStatus.Value.ExtraParam);
        Assert.Equal(byte.MaxValue, foundStatus.Value.Stacks);
    }

    [Fact]
    public void EventCaptureDecodesAndPublishesEventVfxAndLegacyMapEffectIntoCombatFrame()
    {
        var clock = new FakeClock { ElapsedMs = 500 };
        var capture = CreateCapture(clock);
        var player = Player(1);
        var source = CreateSnapshotSource(clock, [player], localPlayer: player, capture: capture);

        // 无效参数被解码器拒绝。
        Assert.False(MemApiCombatEventCapture.TryDecodeEventVfx(1, 0, null, out _, out _, out _));
        Assert.False(MemApiCombatEventCapture.TryDecodeLegacyMapEffect(0, 0, ReadOnlySpan<byte>.Empty, out _, out _));

        capture.EnqueueEventVfx(targetObjectId: 1, vfxId: 0x00A1u, observedAtMs: 510, sourceObjectId: 20, auxiliaryValue: 7);
        capture.EnqueueLegacyMapEffect(sequence: 0x12, param: 0x34, data: [0x01, 0x02, 0x03, 0x04], observedAtMs: 520, actorObjectId: 0x80037551u);

        var publisher = new CombatFramePublisher(new HeadlessFrameSource(source), new TargetMemory());
        CombatEvent[] capturedEvents = [];
        Assert.True(publisher.TryPublish((in CombatFrame frame) => capturedEvents = frame.Events.Events.ToArray()));

        Assert.Equal(2, capturedEvents.Length);
        Assert.Equal(CombatEventKind.EventVfx, capturedEvents[0].Kind);
        Assert.Equal(20UL, capturedEvents[0].ActorObjectId);
        Assert.Equal(0x00A1u, capturedEvents[0].ActionId);
        Assert.Equal(1UL, capturedEvents[0].TargetObjectId);
        Assert.Equal(7u, capturedEvents[0].AuxiliaryValue);

        Assert.Equal(CombatEventKind.LegacyMapEffect, capturedEvents[1].Kind);
        Assert.Equal(0x80037551UL, capturedEvents[1].ActorObjectId);
        Assert.Equal(0x3412u, capturedEvents[1].ActionId);
        Assert.Equal(0x04030201u, capturedEvents[1].AuxiliaryValue);
    }

    [Fact]
    public void SimulatedCombatWorldPropagatesAllPerceptionFieldsStatusExtraParamAndEncounterEvents()
    {
        var world = new SimulatedCombatWorld();
        var boss = new EntitySnapshot(
            ObjectId: 7,
            DataId: 8112,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: new Vector3(0f, 0f, 10f),
            HitboxRadiusYalms: 4f,
            FacingRadians: MathF.PI,
            IsMoving: null,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 100_000,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            CurrentTargetObjectId: 1)
        {
            OwnerObjectId = 99,
            EventState = 2,
            ModelState = 6,
            AnimState1 = 14,
            AnimState2 = 3,
            RenderFlags = 0x08
        };

        world.SetEntities([new SimEntity(boss, "Twintania") { ObjectKind = SimObjectKind.BattleNpc }]);
        world.AddEventObject(
            objectId: 5001,
            dataId: 2008819,
            positionYalms: new Vector3(5f, 0f, 5f),
            name: "Neurolink",
            ownerObjectId: 7,
            eventState: 1,
            renderFlags: 0x04);
        world.StartNpcCast(7, actionId: 9908, castMs: 4000, targetObjectId: 1);
        world.ApplyNpcStatus(targetObjectId: 1, statusId: 1257, sourceObjectId: 7, durationMs: 10_000, stacks: 1, extraParam: 0x01F5);
        world.EmitEventVfx(targetObjectId: 1, vfxId: 0x0045u, actorObjectId: 7, auxiliaryValue: 2);
        world.EmitLegacyMapEffect(sequence: 0x05, param: 0x09, data: [0xAA, 0xBB], actorObjectId: 0x80037551u);
        world.EmitNpcYell(sourceObjectId: 7, yellId: 6492);
        world.EmitMapEffect(index: 4, s1: 0x0002, s2: 0x0001);
        world.EmitHeadmarker(targetObjectId: 1, headmarkerId: 0x0076u, actorObjectId: 7);
        world.EmitTether(sourceObjectId: 7, targetObjectId: 1, tetherId: 0x0039u);
        world.EmitNpcActionEffect(actorObjectId: 7, actionId: 9909, targetObjectId: 1, effectPositionYalms: new Vector3(1f, 0f, 2f), targetsLocalPlayer: true);

        var publisher = new CombatFramePublisher(world, new TargetMemory());
        EntitySnapshot[] entities = [];
        StatusSnapshot[] statuses = [];
        CombatEvent[] events = [];
        EventLoss loss = default;

        Assert.True(publisher.TryPublish((in CombatFrame frame) =>
        {
            entities = frame.Entities.ToArray();
            statuses = frame.Statuses.ToArray();
            events = frame.Events.Events.ToArray();
            loss = frame.Events.Loss;
        }));

        Assert.Equal(EventLossKind.Complete, loss.Kind);
        Assert.Equal(2, entities.Length);

        var sampledBoss = Assert.Single(entities, e => e.ObjectId == 7);
        Assert.Equal(EntityObjectKind.BattleNpc, sampledBoss.ObjectKind);
        Assert.Equal(99UL, sampledBoss.OwnerObjectId);
        Assert.Equal((byte)2, sampledBoss.EventState);
        Assert.Equal((byte)6, sampledBoss.ModelState);
        Assert.Equal((byte)14, sampledBoss.AnimState1);
        Assert.Equal((byte)3, sampledBoss.AnimState2);
        Assert.Equal(0x08, sampledBoss.RenderFlags);
        Assert.Equal(4000L, sampledBoss.CastTotalMs);

        var neurolink = Assert.Single(entities, e => e.ObjectId == 5001);
        Assert.Equal(EntityObjectKind.EventObj, neurolink.ObjectKind);
        Assert.Equal(7UL, neurolink.OwnerObjectId);
        Assert.Equal((byte)1, neurolink.EventState);
        Assert.Equal(0x04, neurolink.RenderFlags);

        Assert.True(world.TryReadLiveEntity(5001, out var liveNeurolink));
        Assert.Equal(EntityObjectKind.EventObj, liveNeurolink.ObjectKind);

        var sampledStatus = Assert.Single(statuses);
        Assert.Equal((ushort)0x01F5, sampledStatus.ExtraParam);

        // 刷新同一状态时更新 ExtraParam。
        world.ApplyNpcStatus(targetObjectId: 1, statusId: 1257, sourceObjectId: 7, durationMs: 8_000, stacks: 1, extraParam: 0x02A0);
        Assert.True(publisher.TryPublish((in CombatFrame frame) => statuses = frame.Statuses.ToArray()));
        Assert.Equal((ushort)0x02A0, Assert.Single(statuses).ExtraParam);

        Assert.Contains(events, e => e is { Kind: CombatEventKind.EventVfx, ActorObjectId: 7, ActionId: 0x0045u, TargetObjectId: 1, AuxiliaryValue: 2 });
        Assert.Contains(events, e => e is { Kind: CombatEventKind.LegacyMapEffect, ActorObjectId: 0x80037551UL, ActionId: 0x0905u, AuxiliaryValue: 0x0000BBAAu });
        Assert.Contains(events, e => e is { Kind: CombatEventKind.NpcYell, ActorObjectId: 7, ActionId: 6492u });
        Assert.Contains(events, e => e is { Kind: CombatEventKind.MapEffect, ActionId: 0x00010002u, AuxiliaryValue: 4 });
        Assert.Contains(events, e => e is { Kind: CombatEventKind.Headmarker, ActorObjectId: 7, ActionId: 0x0076u, TargetObjectId: 1 });
        Assert.Contains(events, e => e is { Kind: CombatEventKind.Tether, ActorObjectId: 7, ActionId: 0x0039u, TargetObjectId: 1 });
        Assert.Contains(events, e => e is
        {
            Kind: CombatEventKind.ActionEffect,
            ActorObjectId: 7,
            ActionId: 9909u,
            TargetObjectId: 1,
            TargetsLocalPlayer: true
        } && e.EffectPositionYalms == new Vector3(1f, 0f, 2f));
    }

    private static MemApiCombatEventCapture CreateCapture(FakeClock clock, IPlayerCharacter? localPlayer = null)
    {
        var interop = DispatchProxyStub.Create<IGameInteropProvider>((_, _) => throw new NotSupportedException());
        var objects = DispatchProxyStub.Create<IObjectTable>((method, _) =>
            method.Name == "get_LocalPlayer" ? localPlayer : DispatchProxyStub.Default(method.ReturnType));
        return new MemApiCombatEventCapture(interop, objects, clock);
    }

    private static MemApiCombatFrameSnapshotSource CreateSnapshotSource(
        FakeClock clock,
        IGameObject[] objects,
        IPlayerCharacter? localPlayer = null,
        uint? attackableId = null,
        IMemApiCombatEventCapture? capture = null)
    {
        var clientState = DispatchProxyStub.Create<IClientState>((method, _) => method.Name switch
        {
            "get_IsLoggedIn" => true,
            "get_TerritoryType" => 733u,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var table = DispatchProxyStub.Create<IObjectTable>((method, args) => method.Name switch
        {
            "GetEnumerator" => ((IEnumerable<IGameObject>)objects).GetEnumerator(),
            "get_LocalPlayer" => localPlayer,
            "SearchByEntityId" => objects.FirstOrDefault(obj => obj.EntityId == (uint)args![0]!),
            "SearchById" => objects.FirstOrDefault(obj => obj.GameObjectId == (ulong)args![0]!),
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var party = DispatchProxyStub.Create<IPartyList>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var targetManager = DispatchProxyStub.Create<ITargetManager>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var condition = DispatchProxyStub.Create<ICondition>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var combat = DispatchProxyStub.Create<IMemApiCombat>((_, _) => false);
        var target = DispatchProxyStub.Create<IMemApiTarget>((method, args) => method.Name == nameof(IMemApiTarget.CanAttackBattleNpc)
            ? args?[0] is IGameObject actor && actor.EntityId == attackableId : DispatchProxyStub.Default(method.ReturnType));
        var data = DispatchProxyStub.Create<IMemApiData>((_, _) => (bool?)null);
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name == nameof(IMemApiAction.ReadActionSequence)
            ? new ActionSequenceRead(true, false, 1, 0) : DispatchProxyStub.Default(method.ReturnType));
        var duty = DispatchProxyStub.Create<IMemApiDuty>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var countdown = DispatchProxyStub.Create<IMemApiCountdown>((method, _) => DispatchProxyStub.Default(method.ReturnType));

        return new MemApiCombatFrameSnapshotSource(
            clientState: clientState,
            playerState: DispatchProxyStub.Create<IPlayerState>((method, _) => DispatchProxyStub.Default(method.ReturnType)),
            objectTable: table,
            partyList: party,
            targetManager: targetManager,
            condition: condition,
            jobGauges: null!,
            countdown: countdown,
            duty: duty,
            actions: actions,
            combat: combat,
            target: target,
            potions: null!,
            clock: clock,
            data: data,
            eventCapture: capture);
    }

    private static IPlayerCharacter Player(uint id, nint address = 0) =>
        DispatchProxyStub.Create<IPlayerCharacter>((method, _) => method.Name switch
        {
            "get_Address" => address,
            "get_EntityId" => id,
            "get_GameObjectId" => (ulong)id,
            "get_ObjectKind" => ObjectKind.Pc,
            "get_CurrentHp" => 10_000u,
            "get_MaxHp" => 10_000u,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });

    private static IBattleNpc BattleNpc(uint id, uint dataId, uint ownerId, nint address) =>
        DispatchProxyStub.Create<IBattleNpc>((method, _) => method.Name switch
        {
            "get_Address" => address,
            "get_EntityId" => id,
            "get_GameObjectId" => (ulong)id,
            "get_BaseId" => dataId,
            "get_OwnerId" => ownerId,
            "get_ObjectKind" => ObjectKind.BattleNpc,
            "get_IsTargetable" => true,
            "get_CurrentHp" => 10_000u,
            "get_MaxHp" => 10_000u,
            "get_StatusFlags" => StatusFlags.Hostile | StatusFlags.InCombat,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });

    private static IGameObject EventObject(uint id, uint dataId, ObjectKind kind, uint ownerId, nint address) =>
        DispatchProxyStub.Create<IGameObject>((method, _) => method.Name switch
        {
            "get_Address" => address,
            "get_EntityId" => id,
            "get_GameObjectId" => (ulong)id,
            "get_BaseId" => dataId,
            "get_OwnerId" => ownerId,
            "get_ObjectKind" => kind,
            "get_IsTargetable" => false,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });

    [UnmanagedCallersOnly]
    private static unsafe CastInfo* PresentCastInfo(NativeCharacter* character) => &((CharacterWithCast*)character)->Cast;

    [UnmanagedCallersOnly]
    private static unsafe StatusManager* PresentStatusManager(NativeCharacter* character) => &((CharacterWithStatuses*)character)->Statuses;

    private struct CharacterWithCast
    {
        public NativeCharacter Character;
        public CastInfo Cast;
    }

    private struct CharacterWithStatuses
    {
        public NativeCharacter Character;
        public StatusManager Statuses;
    }

    private sealed class FakeClock : IClock
    {
        public long ElapsedMs { get; set; }
        public long ElapsedMicroseconds => ElapsedMs * 1_000L;
    }

    // 无头测试进程中 UIState.Instance() 无原生签名解析器，包装器转发全部帧分区采样并仅关闭敌对列表查询。
    private sealed class HeadlessFrameSource(ICombatFrameSnapshotSource inner) : ICombatFrameSnapshotSource
    {
        public long MonotonicTimeMs => inner.MonotonicTimeMs;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => inner.ReadHeader(sampledAtMs);
        public PlayerSnapshot? ReadPlayer() => inner.ReadPlayer();
        public bool TryReadCurrentTarget(out CurrentTargetSnapshot target) => inner.TryReadCurrentTarget(out target);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) => inner.TryCopyEntities(destination, out count);
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) => inner.TryCopyParty(destination, out count);
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) => inner.TryCopyStatuses(destination, out count);
        public int CopyEvents(long windowStartMs, long windowEndMs, Span<CombatEvent> destination, out EventLoss loss) =>
            inner.CopyEvents(windowStartMs, windowEndMs, destination, out loss);
        public bool TryReadEncounter(out EncounterSnapshot encounter) => inner.TryReadEncounter(out encounter);
        public bool TryReadUserTargetObservation(out UserTargetObservation observation) => inner.TryReadUserTargetObservation(out observation);
        public bool SupportsEnemyList => false;
        public void OnPublished() => inner.OnPublished();
    }
}
