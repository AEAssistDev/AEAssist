using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 世界支撑的 Dalamud 对象层，以及"接回真实适配器"之后它在两个真实实现上的行为。
//
// 这一组用例的核心是**同一个事实只有一个出处**：世界里有三个实体，对象表就枚举得出三个；
// 世界推进之后、同一个 objectId 的读数跟着变，不需要任何同步步骤。以前对象表恒空、队伍表恒空、
// 目标表两个写死的假人，而帧里另有内容——同一批事实两个答案，而真实适配器读到的永远是错的那个。
public sealed class SimulatedObjectLayerTests
{
    private const ulong PlayerObjectId = 1;
    private const ulong TargetObjectId = 7;
    private const uint DummyHp = 10_000;

    // 一个可打的目标：敌对、可选中、没死、有血量，位置/朝向/碰撞箱都由调用方给（身位几何要它们）。
    private static SimEntity Hostile(ulong objectId, Vector3 position, float rotation = 0f, float hitbox = 1f) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, position, hitbox, rotation, null, null, null, null,
            true, true, false, true, DummyHp, DummyHp, null, null, null), $"Dummy{objectId}");

    private static SimulatedCombatWorld WorldWith3Entities()
    {
        var world = new SimulatedCombatWorld();
        world.SetEntities([
            new SimEntity(new EntitySnapshot(PlayerObjectId, 1, CombatEntityCategory.PartyMember, Vector3.Zero, 0.5f, 0f,
                null, null, null, null, true, false, false, null, 100, 100, null, null, null), "SimPlayer"),
            Hostile(TargetObjectId, new(0f, 0f, 5f)),
            Hostile(8, new(2f, 0f, 0f))
        ]);
        world.SetParty([new PartyMemberSnapshot(1, PlayerObjectId, JobId.Bard, 90, 100, 100, 10_000, 10_000, false)]);
        return world;
    }

    // ── 对象层：世界有几个实体，对象表就查到几个 ────────────────────

    // 同一条记录在"这一帧的实体分区"与"提交前的实时读取"两条路上必须是同一个 DataId。
    //
    // 提交前的 live 校验拿锁定时抄下来的 DataId 当同一性佐证，两条路对不上就会把**正常**的提交判成
    // `TargetUnavailable`——而这条缝在这里是真实的：`TryReadLiveEntity` 给本地玩家那一支曾经写死
    // `DataId: 0`，而帧的实体分区里那条记录带的是场景铺的值。弱判据（只比 ObjectId）看不到这个分歧，
    // 所以它一直没被发现。对象层早就报的是 `(uint)player.Job`（`WorldObjectReader` 的玩家支），
    // 这里钉的就是"三处说的是同一件事"。
    [Fact]
    public void LiveEntityReadAgreesWithTheEntityPartitionOnDataId()
    {
        var world = WorldWith3Entities();
        world.Advance(0);

        var partition = new Dictionary<ulong, EntitySnapshot>();
        var entities = new EntitySnapshot[8];
        Assert.True(world.TryCopyEntities(entities, out var count));
        for (var index = 0; index < count; index++)
            partition[entities[index].ObjectId] = entities[index];

        foreach (var (objectId, expected) in partition)
        {
            Assert.True(world.TryReadLiveEntity(objectId, out var live), $"实时读取读不到 {objectId}");
            Assert.True(
                (expected.DataId, expected.Category, expected.IsTargetable, expected.IsDead) == (live.DataId, live.Category, live.IsTargetable, live.IsDead),
                $"{objectId}: 帧的实体分区 ({expected.DataId}, {expected.Category}, {expected.IsTargetable}, {expected.IsDead}) " +
                $"vs 实时读取 ({live.DataId}, {live.Category}, {live.IsTargetable}, {live.IsDead})");
        }

        // 本地玩家那一支是这条用例补的那条缝：对象层报的是 `(uint)player.Job`，而这里的实时读取
        // 曾经写死 `DataId: 0`。两者必须是同一个数——玩家记录才是玩家那条记录的权威来源。
        Assert.True(world.TryReadLiveEntity(PlayerObjectId, out var player));
        Assert.Equal((uint)JobId.Bard, player.DataId);
        Assert.Equal(1u, partition[TargetObjectId].DataId);
        Assert.True(world.TryReadLiveEntity(TargetObjectId, out var hostile));
        Assert.Equal(1u, hostile.DataId);
    }

    [Fact]
    public void ObjectTableEnumeratesExactlyTheWorldEntities()
    {
        var world = WorldWith3Entities();
        var table = new MockObjectTable(world);

        Assert.Equal(3, table.Length);
        Assert.Equal(3, table.Count());
        Assert.Equal(
            new ulong[] { PlayerObjectId, TargetObjectId, 8 }.Order(),
            table.Select(o => o.GameObjectId).Order());

        // 本地玩家不再是 null：它是世界玩家记录的那一个。
        var localPlayer = Assert.IsAssignableFrom<IPlayerCharacter>(table.LocalPlayer);
        Assert.Equal(PlayerObjectId, localPlayer.GameObjectId);
        Assert.Equal("SimPlayer", localPlayer.Name.TextValue);
        Assert.Equal(ObjectKind.Pc, localPlayer.ObjectKind);

        // 按 id / 按实体 id 查找是同一件事——这个仓里两者是同一个游戏实体 id。
        Assert.Equal(TargetObjectId, table.SearchById(TargetObjectId)?.GameObjectId);
        Assert.Equal(TargetObjectId, table.SearchByEntityId((uint)TargetObjectId)?.GameObjectId);
        Assert.Null(table.SearchById(999));

        // 索引器给出世界的第 index 个实体，越界报 null（不编一个空壳）。
        Assert.Equal(PlayerObjectId, table[0]?.GameObjectId);
        Assert.Null(table[99]);

        // 与帧里那份实体分区读数一致：同一批事实的两个读法不该有两个答案。
        var entity = world.Entities[2];
        var dummy8 = table.SearchById(8)!;
        Assert.Equal(entity.Snapshot.DataId, dummy8.BaseId);
        Assert.Equal(entity.Snapshot.PositionYalms!.Value, dummy8.Position);
        Assert.Equal(entity.Snapshot.HitboxRadiusYalms!.Value, dummy8.HitboxRadius);
        Assert.Equal(entity.Snapshot.IsTargetable, dummy8.IsTargetable);
    }

    [Fact]
    public void EntityChangesShowUpThroughTheObjectTableWithoutASyncStep()
    {
        var world = WorldWith3Entities();
        var table = new MockObjectTable(world);

        var dummy = table.SearchById(TargetObjectId)!;
        Assert.False(dummy.IsDead);
        Assert.True(dummy.IsTargetable);

        // 血量归零：对象表里同一个对象（甚至是**同一个引用**）立刻报已死亡且不可选中。
        Assert.True(world.ApplyDamage(TargetObjectId, DummyHp));

        Assert.True(dummy.IsDead);
        Assert.False(dummy.IsTargetable);
        Assert.Equal(0u, Assert.IsAssignableFrom<ICharacter>(dummy).CurrentHp);
    }

    // 对象层是世界的**视图**，不是读出来的一份快照。
    [Fact]
    public void TheObjectLayerIsAViewNotASnapshot()
    {
        var world = WorldWith3Entities();
        var table = new MockObjectTable(world);
        var dummy = Assert.IsAssignableFrom<IBattleChara>(table.SearchById(TargetObjectId));

        Assert.Equal(DummyHp, dummy.CurrentHp);
        Assert.Equal(new Vector3(0f, 0f, 5f), dummy.Position);

        world.ApplyDamage(TargetObjectId, 4_000);
        Assert.Equal(DummyHp - 4_000, dummy.CurrentHp);

        // 位置也读得动：同一个引用，世界一变它就变。
        world.SetEntities([
            new SimEntity(new EntitySnapshot(PlayerObjectId, 1, CombatEntityCategory.PartyMember, Vector3.Zero, 0.5f, 0f,
                null, null, null, null, true, false, false, null, 100, 100, null, null, null), "SimPlayer"),
            Hostile(TargetObjectId, new(0f, 0f, 9f))
        ]);
        Assert.Equal(new Vector3(0f, 0f, 9f), dummy.Position);

        // 实体被移除之后不再是有效对象——`IsValid` 就是问"世界还有没有它"。
        Assert.True(dummy.IsValid());
        world.SetEntities([]);
        Assert.False(dummy.IsValid());
    }

    [Fact]
    public void PartyListReflectsTheWorldParty()
    {
        var world = WorldWith3Entities();
        var party = new MockPartyList(world);

        Assert.Single(party);
        Assert.Equal(party.Length, party.Count);
        Assert.Equal(1u, party.PartyLeaderIndex);
        var member = Assert.Single(party)!;
        // 注意用 `EntityId`：`IPartyMember.ObjectId` 在 Dalamud 里已标记为过时（改名为 EntityId），
        // 而对象层与队伍层报的是同一个游戏实体 id。
        Assert.Equal((uint)PlayerObjectId, member.EntityId);
        Assert.Equal(100u, member.CurrentHP);
        Assert.Equal(JobId.Bard, (JobId)member.ClassJob.RowId);
        // 队伍表里没有名字，按 id 去实体表取。
        Assert.Equal("SimPlayer", member.Name.TextValue);
        // 按 id 造的对象与队伍成员指向同一个实体。
        Assert.Equal(PlayerObjectId, member.GameObject?.GameObjectId);
        Assert.Null(party[9]);
    }

    [Fact]
    public void TargetManagerReadsAndWritesTheWorld()
    {
        var world = WorldWith3Entities();
        var targets = new MockTargetManager(world);

        Assert.Equal(TargetObjectId, targets.Target?.GameObjectId);
        targets.Target = WorldObjects.Create(world, 8);
        Assert.Equal(8ul, world.CurrentTargetObjectId);

        targets.Target = null;
        Assert.Null(world.CurrentTargetObjectId);
        Assert.Null(targets.Target);

        // 鼠标指向与焦点目标也是世界的事实，读写都落在世界上。
        targets.FocusTarget = WorldObjects.Create(world, TargetObjectId);
        Assert.Equal(TargetObjectId, world.FocusTargetObjectId);
        targets.MouseOverTarget = WorldObjects.Create(world, 8);
        Assert.Equal(8ul, world.MouseOverTargetObjectId);

        // 世界没有这条事实的槽位：读报 null，写明确抛——静默吞掉一次写会让调用方以为切换成功了。
        Assert.Null(targets.SoftTarget);
        Assert.Throws<NotSupportedException>(() => targets.SoftTarget = null);
        Assert.Throws<NotSupportedException>(() => targets.PreviousTarget = null);
        Assert.Throws<NotSupportedException>(() => targets.GPoseTarget = null);
        Assert.Throws<NotSupportedException>(() => targets.MouseOverNameplateTarget = null);
    }

    // `StatusList` 是对象层唯一一处**给不出来**的成员：Dalamud 的 StatusList 没有公开构造函数。
    // 它明确报不可用而不是返回 null——状态在帧的 StatusSnapshot 里，读它是走错了路。
    [Fact]
    public void GameObjectStatusListIsNotAvailableAndSaysSo()
    {
        var world = WorldWith3Entities();
        var dummy = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, TargetObjectId));

        var thrown = Assert.Throws<NotSupportedException>(() => dummy.StatusList);
        Assert.Contains("StatusList", thrown.Message, StringComparison.Ordinal);
    }

    // ── 真实适配器（归接表里说"跑真代码"的那几个）────────────────────

    [Fact]
    public void RealClientAdapterReadsTheWorld()
    {
        var world = WorldWith3Entities();
        var client = new MemApiClient(new MockClientState(world), new MockPlayerState(world), new MockObjectTable(world));

        Assert.True(client.IsLoggedIn);
        var player = Assert.IsType<PlayerInfo>(client.LocalPlayer);
        Assert.Equal("SimPlayer", player.Name);
        Assert.Equal((byte)90, player.Level);
        Assert.Equal((uint)PlayerObjectId, player.EntityId);
        Assert.Equal(JobId.Bard, client.CurrentJob);

        // 死亡状态随世界的血量走（这正是它要对象层的那两处读取之一）。
        Assert.False(client.IsDead);
        Assert.True(world.ApplyDamage(PlayerObjectId, 100));
        Assert.True(client.IsDead);

        // 有没有目标随世界的当前目标走。
        Assert.True(client.HasTarget);
        world.SetCurrentTarget(null);
        Assert.False(client.HasTarget);

        // 未登录时本地玩家与职业都报"读不到"（`MemApiClient` 的 null 分支）。
        world.SetLoggedIn(false);
        Assert.False(client.IsLoggedIn);
        Assert.Null(client.LocalPlayer);
        Assert.Null(client.CurrentJob);

        // 未知职业归为 null：ClassJob 行的 RowId 不在已知职业表里。
        world.SetLoggedIn(true);
        world.SetPlayer(world.Player with { Job = (JobId)200 });
        Assert.Null(client.CurrentJob);
    }

    [Fact]
    public void RealTargetAdapterComputesPositionalGeometryFromWorldData()
    {
        var world = WorldWith3Entities();
        var targets = RealTargets(world);
        var dummy = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, TargetObjectId));

        // 目标在 (0,0,5)、朝向 0（游戏约定下 facing 0 指向 +Z）、碰撞箱 1 → 站位距离是 3 + 1 = 4。
        AssertVector(new Vector3(0f, 0f, 9f), targets.FrontPosition(dummy));   // 前方 = 朝向那一侧
        AssertVector(new Vector3(0f, 0f, 1f), targets.BehindPosition(dummy));  // 后方 = 反侧
        AssertVector(new Vector3(-4f, 0f, 5f), targets.SidePosition(dummy));   // 侧方 = 朝向顺时针 90°

        // 转 90°（朝向 +X）之后前方与后方跟着转，间距不变——几何是从世界的朝向算出来的，不是常量。
        var turned = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(Rotated(world, MathF.PI / 2f), TargetObjectId));
        var turnedTargets = RealTargets(Rotated(world, MathF.PI / 2f));
        AssertVector(new Vector3(4f, 0f, 5f), turnedTargets.FrontPosition(turned));
        AssertVector(new Vector3(-4f, 0f, 5f), turnedTargets.BehindPosition(turned));

        // 最近攻击位：在"目标 → 玩家"的连线上、距目标 3 + 碰撞箱，高度取目标的高度。
        world.SetPlayer(world.Player with { PositionYalms = new(2f, 0f, 0f) });
        var closest = targets.ClosestAttackPosition(dummy);
        Assert.Equal(4f, HorizontalDistance(closest, dummy.Position), 3);
        Assert.Equal(dummy.Position.Y, closest.Y, 3);

        // 侧翼位：距目标的距离等于玩家到目标的距离（两个候选点都在那个圆上），方向在**后方偏一侧**——
        // 与目标朝向的夹角严格落在 90° 与 180° 之间（正后方是 180°）。注意"侧翼点比目标中心离玩家更近"
        // 不是这条方法的性质：候选点到目标的距离就是玩家到目标的距离，两者可以更远。
        var flank = targets.FlankPosition(dummy);
        Assert.Equal(HorizontalDistance(world.Player.PositionYalms, dummy.Position), HorizontalDistance(flank, dummy.Position), 3);
        var behindDot = FlankFacingDot(flank, dummy);
        Assert.True(behindDot < 0f, "侧翼位应当落在目标的背面半区");
        Assert.True(MathF.Abs(behindDot) < 0.99f, "侧翼位不应当正好在正后方");

        // 空目标报零向量而不是抛。
        Assert.Equal(Vector3.Zero, targets.FrontPosition(null));
        Assert.Equal(Vector3.Zero, targets.ClosestAttackPosition(null));
    }

    [Fact]
    public void RealTargetAdapterReadsTargetsFromTheObjectTable()
    {
        var world = WorldWith3Entities();
        var targets = RealTargets(world);

        // 距离 / 范围判定都读世界。
        Assert.True(targets.InRange(WorldObjects.Create(world, TargetObjectId), 6f));
        Assert.False(targets.InRange(WorldObjects.Create(world, TargetObjectId), 4f));
        Assert.Equal(5f, targets.DistanceToPlayer(WorldObjects.Create(world, TargetObjectId)), 3);

        // `IsPlayer` 看 ObjectKind：本地玩家是 Pc，敌人是 BattleNpc。
        Assert.True(targets.IsPlayer(WorldObjects.Create(world, PlayerObjectId)));
        Assert.False(targets.IsPlayer(WorldObjects.Create(world, TargetObjectId)));

        // 按名字找：`SeString` 的 TextValue 是真的（世界实体的名字）。找得到玩家自己。
        Assert.True(targets.TryFindByName("SimPlayer", 50f, out var found));
        Assert.Equal(PlayerObjectId, found?.GameObjectId);
        Assert.False(targets.TryFindByName("没有人叫这个名字", 50f, out var _));
        // 注意 `MemApiTarget.TryFindByName` 会跳过 `ObjectKind.BattleNpc`——它找的是友方目标。
        // 这是生产实现本来的行为（`MemApiTarget.cs:139`），这里钉住它，免得当成"对象层没接上"。
        Assert.False(targets.TryFindByName("Dummy7", 50f, out _));

        // `InStoryline` 读 `OnlineStatus`：世界没有这条事实，rowId 报 0，于是结论是 false 而**不是抛**。
        Assert.False(targets.InStoryline(Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, TargetObjectId))));
    }

    [Fact]
    public void RealTargetAdapterHasPositionalFollowsTheDeclaredFact()
    {
        var world = WorldWith3Entities();
        var targets = RealTargets(world);
        var dummy = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, TargetObjectId));
        var baseId = dummy.BaseId;

        // 没声明过：口子报"读不到"，不猜一个值——猜 true/false 都会让某条分支永远走不到。
        Assert.Throws<NotSupportedException>(() => targets.HasPositional(dummy));

        world.DeclareOmnidirectional(baseId, false);
        Assert.True(targets.HasPositional(dummy));

        world.DeclareOmnidirectional(baseId, true);
        Assert.False(targets.HasPositional(dummy));

        // 空目标不碰口子，直接报 false。
        Assert.False(targets.HasPositional(null));

        // 能否对目标用某个动作同样是声明出来的事实。
        Assert.Throws<NotSupportedException>(() => targets.CanUseActionOn(dummy, 16495));
        world.DeclareActionUsableOnTarget(TargetObjectId, 16495, false);
        Assert.False(targets.CanUseActionOn(dummy, 16495));
        world.DeclareActionUsableOnTarget(TargetObjectId, 16495, true);
        Assert.True(targets.CanUseActionOn(dummy, 16495));
        Assert.False(targets.CanUseActionOn(null, 16495));
    }

    [Fact]
    public void RealTargetAdapterReadsShieldPercentFromTheWorldEntity()
    {
        var world = new SimulatedCombatWorld();
        world.SetEntities([
            new SimEntity(new EntitySnapshot(TargetObjectId, 1, CombatEntityCategory.Hostile, new(0f, 0f, 5f), 1f, 0f,
                null, null, null, null, true, true, false, true, DummyHp, DummyHp, null, null, null) { ShieldPercent = 40 },
                "Shielded")
        ]);
        var targets = RealTargets(world);

        Assert.Equal(40u, targets.ShieldPercent(WorldObjects.Create(world, TargetObjectId)));
        // 世界没有这个对象时报 0（"没有护盾"）而不是编一个值。
        Assert.Equal(0u, targets.ShieldPercent(WorldObjects.Create(world, 999)));
        Assert.Equal(0u, targets.ShieldPercent(null));
    }

    // ── 真实适配器在 Address == 0 下绝不解引用 ──────────────────────
    //
    // 世界的对象 `Address` 恒为 0（`WorldGameObject.cs:42` 写明"0 不是可用的地址"），真机上对应的窗口期是
    // 登录 / 切图 / 换区。
    //
    // **这里防的是"地址无效"这一类，而 `Address == 0` 本身在托管代码里可捕获的 `NullReferenceException`
    // ——实测如此，不是 AV。** 真正无法捕获的那种 AV 来自**陈旧/过期指针**：换区窗口期内存被回收之后
    // `Address` 不是 0，判空拦不住，解引用会读到垃圾内存（错答案）或者真的撞内存（进程死）。
    // 所以这一组的判据是"要么给值、要么抛**可隔离**的托管异常"，NRE 与 AV 都算失败——
    // 见下面 `Probe` 的异常过滤器。
    //
    // **覆盖边界**：模拟器进程里 `ICombatFrameSnapshotSource` 与 `IMemApiAction` 是被整体替换的，
    // 所以这条测试盯的是"没人读"的那几个适配器**直接被构造**起来的这一条路，
    // 不是"生产每帧链上这些路径可达"。按任务要求，不为了制造 RED 去构造生产里不存在的调用路径。

    [Fact]
    public void RealCombatAdaptersNeverDereferenceAZeroAddress()
    {
        var world = WorldWith3Entities();
        var action = RealActions(world);
        var duty = RealDuty(world);
        var combat = RealCombat(world);

        // 每一个可能走到 `Address == 0` 或 `Instance()` 的成员都过一遍。返回什么都行，抛**可隔离的**
        // 托管异常也行；**NRE 与 AV 不行**——NRE 就是解引用本身（见 `Probe` 的过滤器），
        // 而真撞内存的那种 AV 在本运行时上是 fail-fast，直接终止宿主，连 `[FAIL]` 行都不会有。
        Assert.True(Probe(() => action.GetRemainingGCDMs()));
        Assert.True(Probe(() => action.GetGCDDurationMs()));
        Assert.True(Probe(() => action.CurrentCastingActionId()));
        Assert.True(Probe(() => action.GetNextChargeMs(16495)));
        Assert.True(Probe(() => action.GetCooldownMs(16495)));
        Assert.True(Probe(() => action.RecastGroup(16495)));
        Assert.True(Probe(() => duty.GetWeatherId()));
        Assert.True(Probe(() => duty.GetCurrentTerritoryId()));
        Assert.True(Probe(() => duty.LevelSyncLevel() is not null));
        Assert.True(Probe(() => duty.IsPvP()));
        Assert.True(Probe(() => duty.InDeepDungeon()));
        Assert.True(Probe(() => combat.IsMoving()));
        Assert.True(Probe(() => combat.LastGcdRemainingMs()));

        // 写操作也要不炸：`SetRotation` 往这个 0 地址写入之前必须先判空。
        var dummy = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, TargetObjectId));
        Assert.True(Probe(() => { combat.SetRotation(1.5f); return null; }));
        Assert.True(Probe(() => { combat.FaceTarget(dummy); return null; }));
        Assert.True(Probe(() => { combat.FaceAwayFromTarget(dummy); return null; }));

        // **有保守方向的那几个不只要能跑通，还要断言取到了保守的那一侧。**
        // 只 Probe 不判返回值的话，"判空了但返回乐观值"与"判空了且返回保守值"长得一模一样——
        // 那正是本任务 Review Focus 第 5 条要抓的东西。
        Assert.False(combat.IsTargetable(dummy), "Address == 0 的目标不许被报成可选中");
        Assert.False(combat.IsTargetable(Assert.IsAssignableFrom<ICharacter>(WorldObjects.Create(world, PlayerObjectId))),
            "Address == 0 的玩家不许被报成可选中");

        // Boss / 训练假人两条判定现在只有 `MemApiCombat` 一处实现（S15 收掉了 `MemApiParty` 那一份、
        // 以及帧快照源与扩展方法里各自硬编码的 541）。这里钉两件事：0 地址的实体上不给假答案（不抛、
        // 取名而非 541 时报 false），以及**只有世界把它声明成训练假人时才算训练假人**。
        Assert.False(combat.IsDummy(null));
        Assert.False(combat.IsDummy(dummy), "world 没把这条实体声明成 IsDummy，它的 NameId 是 0");
        Assert.False(combat.IsDummy(Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(world, PlayerObjectId))));
        Assert.True(Probe(() => combat.IsBoss(dummy)));

        var dummyWorld = new SimulatedCombatWorld();
        dummyWorld.SetEntities([
            new SimEntity(new EntitySnapshot(TargetObjectId, 1, CombatEntityCategory.Hostile, new(0f, 0f, 5f), 1f, 0f,
                null, null, null, null, true, true, false, true, DummyHp, DummyHp, null, null, null, IsDummy: true),
                "TrainingDummy")
        ]);
        var dummyCombat = RealCombat(dummyWorld);
        var declaredDummy = Assert.IsAssignableFrom<IBattleChara>(WorldObjects.Create(dummyWorld, TargetObjectId));
        Assert.True(dummyCombat.IsDummy(declaredDummy), "IsDummy 声明为 true 的实体报 NameId 541");
        Assert.True(dummyCombat.IsBoss(declaredDummy), "训练假人算 Boss——541 是 IsBoss 的第一条判据");
    }

    [Fact]
    public void AnUnreadableGcdDoesNotReportTheGcdAsReady()
    {
        var action = RealActions(WorldWith3Entities());

        // 只断言"不崩"是不够的：它发现不了"判空之后返回了 0，于是多插一个 GCD"这类回归。
        // 读不到复唱组时的返回值必须落在**两条 lane 都关**的那一段里——
        //   v > 500  → GCD 排队窗口关闭（`CombatScheduler.cs:249`）；
        //   (v-180)/600 截断为 0 → AllowedWeaves = 0 → 容量闸门挡住所有 oGCD（`:239-252`）。
        // 0 会让 GCD lane 放行；+∞ 也不行——自 .NET 9 起 float→int 是**饱和**的，
        // `(int)((∞-180)/600)` 得到 int.MaxValue → AllowedWeaves = 2 → oGCD lane 反而敞开。
        var remaining = action.GetRemainingGCDMs();

        Assert.True(remaining > 500f && remaining < 780f,
            $"读不到 GCD 时必须落在两条 lane 都关的区间 (500, 780) 内，实际 {remaining}");

        // 上界的意义与下界一样实：既有测试钉住了 600 这个点（`CombatSchedulerTests.cs:115-117`：
        // gcd = 600 ⇒ CanSubmitGcd == false 且 CanSubmitOgcd == false）。把窗口真的算一遍，
        // "保守值确实保守"才是被证明的而不是被声明的。
        var scheduler = new CombatScheduler();
        var window = scheduler.CalculateWindow(new ExecutionHostState(
            NowMs: 0,
            ActorId: PlayerObjectId,
            GcdRemainingMs: remaining,
            GcdDurationMs: action.GetGCDDurationMs(),
            AnimationLockMs: 0f,
            IsCasting: false,
            MaxWeaves: 2,
            LatencyMs: 80,
            SafetyMarginMs: 100,
            GcdCycle: 1,
            AllowTripleWeave: false));
        Assert.False(window.CanSubmitGcd, "读不到 GCD 时不许说 GCD 可以提交");
        Assert.False(window.CanSubmitOgcd, "读不到 GCD 时不许说 oGCD 可以插");

        // 另外两个"还要多久"同一条口径：读不到时报"未知"（+∞），**不许报 0**。
        // 0 在这个域里是"现在就能按"，会通过 `FrameQuery.ActionReadySoon` 的 `remaining <= withinMs`，
        // 于是"没采到"被读成"就绪在即"，作者侧的保留/对齐判定提前开闸。
        Assert.Equal(float.PositiveInfinity, action.GetCooldownMs(16495));
        Assert.Equal(float.PositiveInfinity, action.GetNextChargeMs(16495));
    }

    // 只放过"可隔离的读不到"，**不放过解引用本身**。
    //
    // `InvalidOperationException` 是合法的失败方向：`Instance()` 取不到时 FFXIVClientStructs 抛的就是它，
    // 而那正是本任务收敛成 `null` 的那一类（`App.RunUpdates` 的 per-service 隔离能兜住）。
    //
    // **过滤器真正起作用的一半是排除 `NullReferenceException`**：它是 `Address == 0` 解引用的实测形态，
    // 也是这条网要抓的那个东西。早期版本这里 `catch (Exception)` 一把抓，于是本测试对"解引用了一个
    // 0 地址"完全免疫——它只对不可捕获的故障有反应，而那恰好是这类缺陷在本环境下**不会**产生的东西。
    // 换句话说：那条网永远不可能红。现在 NRE 会让测试以真实的失败信息红掉。
    //
    // `and not AccessViolationException` **永远不会执行，是纯防御性的**：本运行时上非托管 AV 是
    // fail-fast（` corrupted state`），进程直接终止，托管 catch 根本没机会跑。留着它是为了表达意图
    // （"这两种都不算通过"），不是因为它能兜住什么——**别以为写了这个子句就能从 AV 里恢复**。
    private static bool Probe(Func<object?> probe)
    {
        try { _ = probe(); return true; }
        catch (Exception ex) when (ex is not NullReferenceException and not AccessViolationException)
        {
            return true;
        }
    }

    private static MemApiAction RealActions(SimulatedCombatWorld world) =>
        new(new MockDataManager(), new MockObjectTable(world));

    private static MemApiCombat RealCombat(SimulatedCombatWorld world) =>
        new(new MockObjectTable(world), new MockDataManager(), new MockCommandManager());

    // `MemApiDuty` 在 S15 之后只注入 `IPartyList`（`IMemApiParty` 那份人数兜底跟着那个适配器一起删了）。
    private static MemApiDuty RealDuty(SimulatedCombatWorld world) =>
        new(new MockCondition(world), new MockClientState(world), new MockDataManager(),
            new MockPartyList(world));

    // ── 补上的两处活雷 ──────────────────────────────────────────────

    [Fact]
    public void MockIconReportsNothingAvailable()
    {
        var icon = new MockMemApiIcon();

        // 取图一律"取不到"——调用方走既有的降级分支，而不是拿一个编造的 id 去查表。
        Assert.False(icon.GetActionTexture(16495, out var actionTexture));
        Assert.Null(actionTexture);
        Assert.False(icon.GetIconTexture(1, out var iconTexture));
        Assert.Null(iconTexture);
        Assert.False(icon.TryGetTexture("some/path.tex", out var pathTexture));
        Assert.Null(pathTexture);

        // 爆发药图标 id 返 0：这是修掉设置窗口那个断面的那一条（`ConfigWindow.TryGetIconHandle` 见 0 就返回）。
        Assert.Equal(0, icon.GetPotionIconId(49235));

        // 职业图标 id 是纯算术，与真实实现同式，没有理由在模拟环境下给出别的答案。
        Assert.Equal(62000u + 23u, icon.GetJobIconIdByJob(23));
    }

    [Fact]
    public void MockJobGaugeReportsOnlyTheWorldsGauge()
    {
        var world = new SimulatedCombatWorld();
        var gauge = new MockMemApiJobGauge(world);

        // 世界的默认量谱是诗人那一份：诗人答得出，别的职业答形状正确的空值。
        Assert.Equal(BardSong.WanderersMinuet, gauge.Bard.ActiveSong);
        Assert.Equal(30_000, gauge.Bard.SongRemainingMs);
        Assert.Equal(default, gauge.Paladin);
        Assert.False(gauge.HasPet);

        // 世界换成骑士量谱之后，答得出的就换成骑士——同一份世界状态，没有第二份缓存。
        world.SetGauge(new(JobGaugeKind.Paladin, 1, null) { Paladin = new PaladinGauge((byte)77) });
        Assert.Equal((byte)77, gauge.Paladin.Oath);
        Assert.Equal(default, gauge.Bard);
    }

    // ── 辅助 ────────────────────────────────────────────────────────

    private static MemApiTarget RealTargets(SimulatedCombatWorld world) =>
        new(new MockTargetManager(world), new MockObjectTable(world), new MockTargetFacts(world));

    private static SimulatedCombatWorld Rotated(SimulatedCombatWorld world, float rotation)
    {
        world.SetEntities([
            new SimEntity(new EntitySnapshot(PlayerObjectId, 1, CombatEntityCategory.PartyMember, Vector3.Zero, 0.5f, 0f,
                null, null, null, null, true, false, false, null, 100, 100, null, null, null), "SimPlayer"),
            Hostile(TargetObjectId, new(0f, 0f, 5f), rotation)
        ]);
        return world;
    }

    private static void AssertVector(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
        Assert.Equal(expected.Z, actual.Z, 3);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b) =>
        MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Z - b.Z) * (a.Z - b.Z)));

    // 侧翼点相对目标的朝向是偏前还是偏后：与"目标朝向"在 XZ 平面上的点积（>0 偏前、<0 偏后）。
    private static float FlankFacingDot(Vector3 flank, IBattleChara target)
    {
        var offset = flank - target.Position;
        var length = HorizontalDistance(flank, target.Position);
        if (length < 0.001f)
            return 0f;

        // 游戏约定：朝向 f 对应方向 (sin f, cos f)。
        return ((offset.X / length) * MathF.Sin(target.Rotation)) + ((offset.Z / length) * MathF.Cos(target.Rotation));
    }
}
