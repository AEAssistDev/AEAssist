using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 单帧零分配自动机制感知器（CastLocation/CastRotation + MockMemApiData 几何解析 + 黑白名单 + 事件原语与三态归属）测试。
/// </summary>
public sealed class AutoHazardSensorTests
{
    [Fact]
    public void SensesExactPrimitivesFromCastGeometryAndRespectsWhitelistBlacklistAndOverrides()
    {
        var data = new MockMemApiData();
        // 1001: 地面圆形（CastType=7, r=6）
        data.SetActionGeometry(1001u, new ActionGeometryInfo(CastType: 7, EffectRange: 6, XAxisModifier: 0, TargetArea: true));
        // 1002: 直线矩形（CastType=4, len=20, width=6 => halfWidth=3）
        data.SetActionGeometry(1002u, new ActionGeometryInfo(CastType: 4, EffectRange: 20, XAxisModifier: 6));
        // 1003: 黑名单技能（应被屏蔽）
        data.SetActionGeometry(1003u, new ActionGeometryInfo(CastType: 5, EffectRange: 8, XAxisModifier: 0));
        // 1004: 超大半径 50y（默认忽略，加入白名单后必须生成）
        data.SetActionGeometry(1004u, new ActionGeometryInfo(CastType: 10, EffectRange: 50, XAxisModifier: 10));

        var manifest = new DungeonManifest
        {
            TerritoryId = 1193,
            HazardWhitelistActionIds = [1004u],
            HazardBlacklistActionIds = [1003u],
            MechanicOverrides =
            [
                new MechanicOverrideRule
                {
                    Id = "tank-ignore-1002",
                    ActionId = 1002u,
                    Kind = MechanicOverrideKind.IgnoreHazard,
                    RoleFilter = ManifestRoleFilter.Tank,
                    ModeFilter = ManifestModeFilter.Any
                }
            ]
        }.Normalize();

        var sensor = new AutoHazardSensor(data);
        sensor.BindManifest(manifest);

        var entities = new EntitySnapshot[]
        {
            CreateCastingHostile(objectId: 10, actionId: 1001u, castRemainingMs: 3000, pos: new Vector3(0f, 0f, 0f), castLocation: new Vector3(12f, 0f, -4f), castRotation: 0f),
            CreateCastingHostile(objectId: 11, actionId: 1002u, castRemainingMs: 2500, pos: new Vector3(0f, 0f, 0f), castLocation: null, castRotation: MathF.PI * 0.5f),
            CreateCastingHostile(objectId: 12, actionId: 1003u, castRemainingMs: 2000, pos: new Vector3(5f, 0f, 5f), castLocation: null, castRotation: 0f),
            CreateCastingHostile(objectId: 13, actionId: 1004u, castRemainingMs: 4000, pos: new Vector3(-2f, 0f, 3f), castLocation: null, castRotation: 0f)
        };

        var workspace = new SolverWorkspace();
        var frameDps = BuildFrame(playerId: 1, JobRole.MeleeDps, entities, party: [], events: []);
        var countDps = sensor.SenseIntoWorkspace(in frameDps, workspace, nowSec: 10.0f);

        // 应产出 3 个原语：1001 圆 + 1002 矩形 + 1004 月环；1003 黑名单被屏蔽。
        Assert.Equal(3, countDps);

        var circle = workspace.ActiveHazards[0];
        Assert.Equal(HazardKind.Circle, circle.Kind);
        Assert.Equal(HazardCertainty.DeterministicStatic, circle.Certainty);
        Assert.Equal(new Vector2(12f, -4f), circle.Origin);
        Assert.Equal(6f, circle.Param1);
        Assert.InRange(circle.StartSec, 12.99f, 13.01f); // 10.0s + 3.0s 读条结算时刻
        Assert.True(circle.EndSec > circle.StartSec);
        Assert.True(circle.SignedDistance(new Vector2(12f, -4f)) < 0f);
        Assert.True(circle.SignedDistance(new Vector2(20f, -4f)) > 0f);

        var rect = workspace.ActiveHazards[1];
        Assert.Equal(HazardKind.Rect, rect.Kind);
        Assert.InRange(rect.FacingRadians, 1.56f, 1.58f);
        Assert.Equal(20f, rect.Param1);
        Assert.Equal(3f, rect.Param2);
        // 朝向 +X（sin(pi/2)=1, cos(pi/2)=0）：点 (10, 0) 在直线危险内，点 (10, 6) 在外。
        Assert.True(rect.SignedDistance(new Vector2(10f, 0f)) < 0f);
        Assert.True(rect.SignedDistance(new Vector2(10f, 6f)) > 0f);

        var donut = workspace.ActiveHazards[2];
        Assert.Equal(HazardKind.Donut, donut.Kind);
        Assert.Equal(50f, donut.Param1);
        Assert.Equal(10f, donut.Param2);
        Assert.True(donut.SignedDistance(new Vector2(-2f, 3f)) > 0f); // 内环安全

        // 切为坦克职能时，RoleFilter=Tank 的 IgnoreHazard 生效屏蔽 1002 矩形 → 剩余 2 个原语。
        var frameTank = BuildFrame(playerId: 1, JobRole.Tank, entities, party: [], events: []);
        var countTank = sensor.SenseIntoWorkspace(in frameTank, workspace, nowSec: 10.0f);
        Assert.Equal(2, countTank);
    }

    [Fact]
    public void ClassifiesSelfAndAllyOwnedDynamicHazardsAndTracksMapEffectTetherAndHeadmarker()
    {
        var data = new MockMemApiData();
        data.SetActionGeometry(2001u, new ActionGeometryInfo(CastType: 2, EffectRange: 5, XAxisModifier: 0));
        var sensor = new AutoHazardSensor(data);

        var party = new PartyMemberSnapshot[]
        {
            new(Slot: 2, ObjectId: 200UL, JobId: JobId.WhiteMage, Level: 93, CurrentHp: 80000, MaxHp: 80000, CurrentMp: 10000, MaxMp: 10000, IsDead: false)
            {
                Role = JobRole.Healer,
                PositionYalms = new Vector3(15f, 0f, 0f)
            }
        };

        var entities = new EntitySnapshot[]
        {
            // 点名本地玩家的圆形读条 → SelfOwnedDynamic
            CreateCastingHostile(objectId: 50, actionId: 2001u, castRemainingMs: 3000, pos: Vector3.Zero, castLocation: null, castRotation: 0f, castTargetId: 100UL),
            // 点名队友 200 的圆形读条 → AllyOwnedDynamic
            CreateCastingHostile(objectId: 51, actionId: 2001u, castRemainingMs: 3000, pos: new Vector3(0f, 0f, 10f), castLocation: null, castRotation: 0f, castTargetId: 200UL)
        };

        var events = new CombatEvent[]
        {
            new(CombatEventKind.Headmarker, ActorObjectId: 50, ActionId: 0x008Bu, ObservedAtMs: 1000, SourceOrdinal: 1, SourceSequence: 1, TargetObjectId: 100UL),
            new(CombatEventKind.Tether, ActorObjectId: 51, ActionId: 17u, ObservedAtMs: 1000, SourceOrdinal: 2, SourceSequence: 2, TargetObjectId: 200UL),
            new(CombatEventKind.MapEffect, ActorObjectId: 0, ActionId: 0x00020001u, ObservedAtMs: 1000, SourceOrdinal: 3, SourceSequence: 3, AuxiliaryValue: 7u)
            {
                EffectPositionYalms = new Vector3(-8f, 0f, -8f)
            }
        };

        var workspace = new SolverWorkspace();
        var frame1 = BuildFrame(playerId: 100UL, JobRole.MeleeDps, entities, party, events);
        var count1 = sensor.SenseIntoWorkspace(in frame1, workspace, nowSec: 1.0f);

        Assert.Equal(5, count1);
        Assert.Contains(workspace.ActiveHazards.ToArray(), h => h.Kind == HazardKind.Circle && h.Certainty == HazardCertainty.SelfOwnedDynamic && h.OwnerEntityId == 100UL);
        Assert.Contains(workspace.ActiveHazards.ToArray(), h => h.Kind == HazardKind.Circle && h.Certainty == HazardCertainty.AllyOwnedDynamic && h.OwnerEntityId == 200UL);
        Assert.Contains(workspace.ActiveHazards.ToArray(), h => h.Kind == HazardKind.Capsule && h.Certainty == HazardCertainty.AllyOwnedDynamic && h.OwnerEntityId == 200UL);
        Assert.Contains(workspace.ActiveHazards.ToArray(), h => h.Kind == HazardKind.Circle && h.Certainty == HazardCertainty.DeterministicStatic && h.Origin == new Vector2(-8f, -8f));

        // 收到 TetherBroken 后，连线胶囊原语应立即移除。
        var breakEvents = new CombatEvent[]
        {
            new(CombatEventKind.TetherBroken, ActorObjectId: 51, ActionId: 17u, ObservedAtMs: 1500, SourceOrdinal: 1, SourceSequence: 4, TargetObjectId: 200UL)
        };
        var frame2 = BuildFrame(playerId: 100UL, JobRole.MeleeDps, entities, party, breakEvents);
        var count2 = sensor.SenseIntoWorkspace(in frame2, workspace, nowSec: 1.5f);
        Assert.Equal(4, count2);
        Assert.DoesNotContain(workspace.ActiveHazards.ToArray(), h => h.Kind == HazardKind.Capsule);
    }

    [Fact]
    public void AutoHazardSensorHotPathAllocatesZeroBytes()
    {
        var data = new MockMemApiData();
        data.SetActionGeometry(3001u, new ActionGeometryInfo(CastType: 7, EffectRange: 6, XAxisModifier: 0, TargetArea: true));
        data.SetActionGeometry(3002u, new ActionGeometryInfo(CastType: 4, EffectRange: 18, XAxisModifier: 4));

        var sensor = new AutoHazardSensor(data);
        sensor.BindManifest(BuiltInDungeonCatalog.CreateWorqorZormorManifest());

        var entities = new EntitySnapshot[]
        {
            CreateCastingHostile(objectId: 10, actionId: 3001u, castRemainingMs: 3000, pos: Vector3.Zero, castLocation: new Vector3(5f, 0f, 5f), castRotation: 0f),
            CreateCastingHostile(objectId: 11, actionId: 3002u, castRemainingMs: 2500, pos: new Vector3(1f, 0f, 1f), castLocation: null, castRotation: 1.2f)
        };

        var workspace = new SolverWorkspace();
        var frame = BuildFrame(playerId: 100UL, JobRole.MeleeDps, entities, party: [], events: []);

        // 预热 JIT 与缓存。
        var warmCount = sensor.SenseIntoWorkspace(in frame, workspace, nowSec: 5.0f);
        Assert.Equal(2, warmCount);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var totalSensed = 0;
        for (var i = 0; i < 64; i++)
            totalSensed += sensor.SenseIntoWorkspace(in frame, workspace, nowSec: 5.0f + (i * 0.016f));

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(128, totalSensed);
        Assert.Equal(0L, allocated);
    }

    private static EntitySnapshot CreateCastingHostile(
        ulong objectId,
        uint actionId,
        long castRemainingMs,
        Vector3 pos,
        Vector3? castLocation,
        float castRotation,
        ulong? castTargetId = null) =>
        new(
            ObjectId: objectId,
            DataId: 1000u,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 1.0f,
            FacingRadians: castRotation,
            IsMoving: null,
            IsCasting: true,
            CastActionId: actionId,
            CastRemainingMs: castRemainingMs,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 100000,
            MaxHp: 100000,
            CurrentMp: 0,
            MaxMp: 0,
            CurrentTargetObjectId: castTargetId)
        {
            CastLocation = castLocation,
            CastRotation = castRotation,
            CastTargetObjectId = castTargetId
        };

    private static CombatFrame BuildFrame(
        ulong playerId,
        JobRole role,
        EntitySnapshot[] entities,
        PartyMemberSnapshot[] party,
        CombatEvent[] events) =>
        new(
            Header: new CombatFrameHeader(SampledAtMs: 1000, TerritoryId: 1193, RuntimeSessionId: 1),
            Player: new PlayerSnapshot(
                ObjectId: playerId,
                JobId: JobId.Reaper,
                Level: 93,
                PositionYalms: Vector3.Zero,
                FacingRadians: 0f,
                CurrentHp: 100000,
                MaxHp: 100000,
                CurrentMp: 10000,
                MaxMp: 10000,
                IsMoving: false,
                IsCasting: false,
                CastActionId: 0,
                CastRemainingMs: 0,
                IsDead: false,
                InCombat: true)
            {
                Role = role
            },
            CurrentTarget: new CurrentTargetSnapshot(null),
            Party: party,
            Entities: entities,
            Statuses: ReadOnlyMemory<StatusSnapshot>.Empty,
            JobGauge: null,
            ActionStates: ReadOnlyMemory<ActionStateSnapshot>.Empty,
            Encounter: default,
            ExecutionWindow: default,
            Events: new CombatEventBatch(0, 1000, new EventLoss(EventLossKind.Complete, null), events),
            ExecutionHistory: default,
            PriorityRequestHistory: default,
            TargetMemory: default);
}
