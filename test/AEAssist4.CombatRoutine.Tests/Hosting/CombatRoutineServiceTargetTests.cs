using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine.Tests;

// CombatRoutineServiceTarget相关测试。
public sealed class CombatRoutineServiceTargetTests
{
    // 目录声明的目标形态优先于作者意图里写的目标。
    //
    // 钉的是一次真机故障（2026-10-17）：诗人切歌的意图默认对"当前目标"，而三首歌都是射程 0 的自身技，
    // 宿主据此拿敌人做射程判定 → 566 超距 → 那首歌永远切不动（106 帧连续 OutOfRange）。
    // 声明在 catalog 里的 `TargetCompatibility` 必须是**唯一真相**：作者漏写一次不该等于静默失效。
    [Fact]
    public void ACatalogSelfDeclarationOverridesTheAuthorIntentTarget()
    {
        Assert.Equal(ActionTargetKind.Self, ActionTargetResolver.DeclaredTarget(Snapshot(ActionTargetCompatibility.Self), ActionTarget.CurrentTarget).Kind);
        // 非 Self 声明不动作者意图——作者可以合法地对任意形态出招（敌对、队友、地面坐标）。
        Assert.Equal(ActionTargetKind.CurrentTarget, ActionTargetResolver.DeclaredTarget(Snapshot(ActionTargetCompatibility.Hostile), ActionTarget.CurrentTarget).Kind);
        // 条目不在帧里（key 解析不出来）或这一帧没采到兼容性：没有声明可依，照抄意图。
        Assert.Equal(ActionTargetKind.CurrentTarget, ActionTargetResolver.DeclaredTarget(null, ActionTarget.CurrentTarget).Kind);
        Assert.Equal(ActionTargetKind.CurrentTarget, ActionTargetResolver.DeclaredTarget(Snapshot(null), ActionTarget.CurrentTarget).Kind);
        // 本来就写给自己的意图不受影响。
        Assert.Equal(ActionTargetKind.Self, ActionTargetResolver.DeclaredTarget(Snapshot(ActionTargetCompatibility.Self), ActionTarget.Self).Kind);
    }

    private static ActionStateSnapshot Snapshot(ActionTargetCompatibility? compatibility) => new(
        new("song"), Availability.Available, 3_559, 3_559, true, true, 30_000, 0, null, null, null, null, null, null, null, compatibility);

    [Fact]
    public void FinalValidationMapsEveryContractSelectorToItsFrozenTarget()
    {
        var memory = new TargetMemory();
        memory.ObserveSelection(Entity(2, CombatEntityCategory.Hostile), 1, 1, 1);
        memory.ObserveSelection(Entity(3, CombatEntityCategory.PartyMember), 1, 1, 1);
        memory.ObserveSelection(Entity(4, CombatEntityCategory.Friendly), 1, 1, 1);
        var source = new Source();
        source.Entities.AddRange([Entity(1, CombatEntityCategory.Friendly), Entity(2, CombatEntityCategory.Hostile), Entity(3, CombatEntityCategory.PartyMember), Entity(4, CombatEntityCategory.Friendly), Entity(5, CombatEntityCategory.PartyMember), Entity(6, CombatEntityCategory.Hostile)]);
        source.Party.AddRange([Member(1, 3), Member(2, 5)]);

        AssertObjectId(Resolve(source, memory, ActionTarget.Self), 1);
        AssertObjectId(Resolve(source, memory, ActionTarget.LastSelectedHostile), 2);
        AssertObjectId(Resolve(source, memory, new(ActionTargetKind.LastSelectedPartyMember)), 3);
        AssertObjectId(Resolve(source, memory, new(ActionTargetKind.LastSelectedFriendly)), 4);
        AssertObjectId(Resolve(source, memory, new(ActionTargetKind.PartySlot, 2)), 5);
        AssertObjectId(Resolve(source, memory, new(ActionTargetKind.ObjectId, 6)), 6);

        var location = new Vector3(10, 20, 30);
        var resolvedLocation = Resolve(source, memory, ActionTarget.ForLocation(location));
        Assert.True(resolvedLocation.Succeeded);
        Assert.Equal(ResolvedActionTargetKind.Location, resolvedLocation.Target!.Value.Kind);
        Assert.Equal(location, resolvedLocation.Target!.Value.Location);
    }

    [Fact]
    public void PartySlotIsOneBased()
    {
        // 槽位从 1 数起（与采样器填的 index+1、以及"单人时以玩家自身作为 1 号成员"一致）。
        // 传 0 不会命中任何成员——它落到 TargetMissing，而不是静默解析到 1 号槽位上。
        var memory = new TargetMemory();
        var source = new Source();
        source.Entities.AddRange([Entity(3, CombatEntityCategory.PartyMember), Entity(5, CombatEntityCategory.PartyMember)]);
        source.Party.AddRange([Member(1, 3), Member(2, 5)]);

        AssertObjectId(Resolve(source, memory, ActionTarget.ForPartySlot(1)), 3);
        AssertObjectId(Resolve(source, memory, ActionTarget.ForPartySlot(2)), 5);

        var zero = Resolve(source, memory, ActionTarget.ForPartySlot(0));
        Assert.False(zero.Succeeded);
        Assert.Equal(ErrorCode.TargetMissing, zero.ErrorCode);
    }

    [Fact]
    public void FinalValidationDoesNotReplaceExpiredTargets()
    {
        var memory = new TargetMemory();
        memory.ObserveSelection(Entity(2, CombatEntityCategory.Hostile), 1, 1, 1);
        var source = new Source();
        source.Entities.Add(Entity(9, CombatEntityCategory.Hostile));

        var result = Resolve(source, memory, ActionTarget.LastSelectedHostile);

        Assert.False(result.Succeeded);
        Assert.Equal(ErrorCode.TargetMissing, result.ErrorCode);
    }

    [Fact]
    public void UnavailableEntitiesSkipTheWholeFrameInsteadOfFailingResolution()
    {
        // 分区不可用分支已不存在：来源故障表现为整帧跳过，目标解析永远不会看到残缺帧。
        var source = new Source { EntitiesAvailable = false };
        var invoked = false;
        Assert.False(new CombatFramePublisher(source, new TargetMemory(), 16, 16, 16, 16).TryPublish(_ => invoked = true));
        Assert.False(invoked);
    }

    private static void AssertObjectId(TargetResolution result, ulong objectId)
    {
        Assert.True(result.Succeeded);
        Assert.Equal(ResolvedActionTargetKind.ObjectId, result.Target!.Value.Kind);
        Assert.Equal(objectId, result.Target!.Value.ObjectId);
    }

    private static TargetResolution Resolve(Source source, TargetMemory memory, ActionTarget target)
    {
        TargetResolution result = default;
        Assert.True(new CombatFramePublisher(source, memory, 16, 16, 16, 16).TryPublish(frame => result = ActionTargetResolver.Resolve(frame, target)));
        return result;
    }

    private static EntitySnapshot Entity(ulong objectId, CombatEntityCategory category) => new(objectId, 1, category, default, 0, 0, null, null, null, null, true, null, false, null, null, null, null, null, null);
    private static PartyMemberSnapshot Member(byte slot, ulong objectId) => new(slot, objectId, null, null, null, null, null, null, null);

    private sealed class Source : ICombatFrameSnapshotSource
    {
        public bool EntitiesAvailable { get; set; } = true;
        public List<EntitySnapshot> Entities { get; } = [];
        public List<PartyMemberSnapshot> Party { get; } = [];
        public long MonotonicTimeMs => 100;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
        public PlayerSnapshot? ReadPlayer() => new(1, null, null, default, 0, 100, 100, null, null);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = Entities.Count; if (!EntitiesAvailable) return false; for (var i = 0; i < Math.Min(count, destination.Length); i++) destination[i] = Entities[i]; return true; }
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = Party.Count; for (var i = 0; i < Math.Min(count, destination.Length); i++) destination[i] = Party[i]; return true; }
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
        public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
        public bool TryReadGauge(out JobGaugePayload gauge) { gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)); return true; }
    }
}
