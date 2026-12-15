using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.NativeActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴目标生命周期在世界里的落地。覆盖出现/消失边沿、逐目标可选中、两个焦点各带 DoT、
// DoT 黑名单拒绝，以及"目标消失 ≠ 玩家死亡"这几条会互相串味的事实。
public sealed class SimulatedCombatWorldTimelineTests
{
    private const uint CausticBiteId = 7406;
    private const uint BurstShotId = 16495;
    private const uint CausticStatusId = 1200;

    private static readonly TimelineInterval[] WholeFight = [];

    [Fact]
    public void TimelineTargetsSpawnAndDespawnAtTheirEdges()
    {
        var world = WorldWith(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("boss", 100, TimelineTargetRole.Focus, 1_000, 10_000, WholeFight)],
            []));

        Assert.Equal(1, world.TimelineTargets.Length);
        Assert.False(world.TimelineTargets[0].IsPresent);
        Assert.Equal(0UL, world.TimelineTargets[0].ObjectId);

        world.Advance(999);
        Assert.False(world.TimelineTargets[0].IsPresent);

        world.Advance(1);
        var target = world.TimelineTargets[0];
        Assert.True(target.IsPresent);
        Assert.True(target.IsTargetable);
        Assert.NotEqual(0UL, target.ObjectId);
        Assert.Equal(target.ObjectId, world.CurrentTargetObjectId);
        Assert.True(world.TryGetEntity(target.ObjectId, out var entity));
        Assert.Equal(100u, entity.Snapshot.DataId);
        Assert.Equal(CombatEntityCategory.Hostile, entity.Snapshot.Category);

        world.Advance(8_999);
        Assert.True(world.TimelineTargets[0].IsPresent);

        world.Advance(1);
        Assert.False(world.TimelineTargets[0].IsPresent);
        Assert.False(world.TryGetEntity(target.ObjectId, out _));
        Assert.Null(world.CurrentTargetObjectId);
    }

    [Fact]
    public void TargetableIntervalsComposeWithTheGlobalWindowAndDoNotCrossPlayerDeath()
    {
        var world = WorldWith(new TimelineSchedule(
            20_000,
            [
                new TimelineSegment(3_000, 4_000, TimelineWindowFlags.PlayerDead),
                new TimelineSegment(6_000, 7_000, TimelineWindowFlags.Untargetable),
            ],
            [],
            [new TimelineTarget("boss", 100, TimelineTargetRole.Focus, 0, 20_000,
                [new TimelineInterval(2_000, 5_000), new TimelineInterval(8_000, 12_000)])],
            []));

        Assert.False(world.TimelineTargets[0].IsTargetable);

        world.Advance(2_000);
        Assert.True(world.TimelineTargets[0].IsTargetable);
        Assert.False(world.IsPlayerDead);

        // 玩家死亡（3..4 秒）与"目标不可选中"是两条独立事实：目标仍然可以选中。
        world.Advance(1_000);
        Assert.True(world.IsPlayerDead);
        Assert.True(world.TimelineTargets[0].IsTargetable);
        Assert.False(world.IsTargetInvulnerable);

        world.Advance(1_000);
        Assert.False(world.IsPlayerDead);
        Assert.True(world.TimelineTargets[0].IsTargetable);

        world.Advance(1_000);
        Assert.False(world.TimelineTargets[0].IsTargetable);

        world.Advance(1_000);
        Assert.False(world.TimelineTargets[0].IsTargetable);

        world.Advance(1_000);
        Assert.False(world.TimelineTargets[0].IsTargetable);

        world.Advance(1_000);
        Assert.True(world.TimelineTargets[0].IsTargetable);
    }

    [Fact]
    public void TwoFocusTargetsKeepIndependentDotsAndTheSurvivorKeepsTicking()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [],
                [
                    new TimelineTarget("a", 101, TimelineTargetRole.Focus, 0, 20_000, WholeFight),
                    new TimelineTarget("b", 102, TimelineTargetRole.Focus, 0, 10_000, WholeFight),
                ],
                []),
            DotAction());

        var first = world.TimelineTargets[0].ObjectId;
        var second = world.TimelineTargets[1].ObjectId;
        Assert.NotEqual(first, second);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(first)).Succeeded);
        world.Advance(1);
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(second)).Succeeded);

        world.Advance(2_999);                                    // t=3000：两条 DoT 各跳一次
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId));
        Assert.True(HasStatus(world, first, CausticStatusId));
        Assert.True(HasStatus(world, second, CausticStatusId));

        world.SetCurrentTarget(second);
        world.Advance(7_000);                                    // t=10000：b 消失，a 的 DoT 继续
        Assert.False(world.TimelineTargets[1].IsPresent);
        Assert.True(world.TimelineTargets[1].IsDead);
        Assert.False(HasStatus(world, second, CausticStatusId));
        Assert.True(HasStatus(world, first, CausticStatusId));
        Assert.Equal(first, world.CurrentTargetObjectId);

        world.Advance(2_000);                                    // t=12000：只跳 a 这一条
        Assert.Equal(140d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId));
    }

    [Fact]
    public void DotBlacklistRejectsDotApplicationButNotDirectDamage()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [new TimelineDotBlacklistEntry(200, "dot-immune")],
                [new TimelineTarget("boss", 200, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
                []),
            DotAction(),
            SimulatedActionSpec.Gcd(BurstShotId, recastMs: 1, animationLockMs: 0) with { Level = 76, Potency = 220 });

        var target = world.TimelineTargets[0].ObjectId;
        var rejected = world.TryUseAction(CausticBiteId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(target));
        Assert.False(rejected.Succeeded);
        Assert.Contains("DoT", world.LastFailureReason);
        Assert.False(HasStatus(world, target, CausticStatusId));
        Assert.Equal(0d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId));

        Assert.True(world.TryUseAction(BurstShotId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(target)).Succeeded);
    }

    [Fact]
    public void FocusConcurrencyAboveTwoIsRejectedAtSetup()
    {
        var timeline = new TimelineSchedule(
            20_000,
            [],
            [],
            [
                new TimelineTarget("a", 101, TimelineTargetRole.Focus, 0, 20_000, WholeFight),
                new TimelineTarget("b", 102, TimelineTargetRole.Focus, 0, 20_000, WholeFight),
                new TimelineTarget("c", 103, TimelineTargetRole.Focus, 0, 20_000, WholeFight),
            ],
            []);

        Assert.Throws<ArgumentException>(() => new SimulatedCombatWorld().SetSchedule(new FightSchedule(timeline)));
    }

    [Fact]
    public void KillingATimelineTargetStopsItsDotsAndClearsTheCurrentTarget()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [],
                [new TimelineTarget("boss", 200, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
                []),
            DotAction());

        var target = world.TimelineTargets[0].ObjectId;
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(target)).Succeeded);
        world.Advance(3_000);
        var before = world.PotencyByStatus.GetValueOrDefault(CausticStatusId);
        Assert.True(before > 0);

        Assert.True(world.ApplyDamage(target, 1_000_000));
        Assert.True(world.TimelineTargets[0].IsDead);
        Assert.False(world.TimelineTargets[0].IsTargetable);
        Assert.False(HasStatus(world, target, CausticStatusId));
        Assert.Null(world.CurrentTargetObjectId);

        world.Advance(3_000);
        Assert.Equal(before, world.PotencyByStatus.GetValueOrDefault(CausticStatusId));
    }

    [Fact]
    public void ReplacingTheScheduleKeepsAScenarioOwnedTargetEntity()
    {
        var world = new SimulatedCombatWorld();
        world.SetEntities([Dummy(7, dataId: 100)]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("boss", 100, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])));

        Assert.Equal(7UL, world.TimelineTargets[0].ObjectId);

        world.SetSchedule(FightSchedule.Free);
        Assert.Empty(world.TimelineTargets.ToArray());
        Assert.True(world.TryGetEntity(7, out _));
        Assert.Null(world.CurrentTargetObjectId);
    }

    [Fact]
    public void TimelineTargetBindsToAScenarioEntityWithTheSameDataId()
    {
        var world = new SimulatedCombatWorld();
        world.SetEntities([Dummy(7, dataId: 100)]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("boss", 100, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])));

        Assert.Single(world.Entities.ToArray());
        Assert.Equal(7UL, world.TimelineTargets[0].ObjectId);
        Assert.Equal(7UL, world.CurrentTargetObjectId);
    }

    [Fact]
    public void NpcCastsAndStatusesEmitCombatEventsIntoPublishedFrames()
    {
        var world = new SimulatedCombatWorld();
        world.SetEntities([Dummy(7, dataId: 100)]);

        var publisher = new CombatFramePublisher(world, new TargetMemory());
        CombatEvent[] captured = [];

        world.StartNpcCast(7, 5001, 2_000, targetObjectId: world.Player.ObjectId);
        Assert.True(publisher.TryPublish(frame => captured = frame.Events.Events.ToArray()));
        Assert.Contains(captured, e => e.Kind == CombatEventKind.CastStarted && e.ActorObjectId == 7 && e.ActionId == 5001);

        world.Advance(2_000);
        Assert.True(publisher.TryPublish(frame => captured = frame.Events.Events.ToArray()));
        Assert.Contains(captured, e => e.Kind == CombatEventKind.CastFinished && e.ActorObjectId == 7 && e.ActionId == 5001);
        Assert.Contains(captured, e => e.Kind == CombatEventKind.ActionEffect && e.ActorObjectId == 7 && e.ActionId == 5001);

        world.StartNpcCast(7, 5002, 2_000, targetObjectId: world.Player.ObjectId);
        Assert.True(publisher.TryPublish(frame => _ = frame.Events.Events.Length));
        Assert.True(world.CancelNpcCast(7));
        Assert.True(publisher.TryPublish(frame => captured = frame.Events.Events.ToArray()));
        Assert.Contains(captured, e => e.Kind == CombatEventKind.CastCancelled && e.ActorObjectId == 7 && e.ActionId == 5002);

        world.ApplyNpcStatus(7, 2218, sourceObjectId: 7, durationMs: 3_000, stacks: 2);
        Assert.True(publisher.TryPublish(frame => captured = frame.Events.Events.ToArray()));
        Assert.Contains(captured, e => e.Kind == CombatEventKind.StatusApplied && e.ActionId == 2218 && e.TargetObjectId == 7 && e.AuxiliaryValue == 2);

        world.Advance(3_000);
        Assert.True(publisher.TryPublish(frame => captured = frame.Events.Events.ToArray()));
        Assert.Contains(captured, e => e.Kind == CombatEventKind.StatusRemoved && e.ActionId == 2218 && e.TargetObjectId == 7);
    }

    [Fact]
    public void SimulationPhaseGraphMatchesEncounterPhaseTrackerTriggers()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new("p1", "Phase 1", null, [], [],
                [new("p2", TimelinePhaseTrigger.ActionEffect(5001, entityDataId: 100, occurrence: 2))], []),
            new("p2", "Phase 2", null, [], [],
                [new("p3", TimelinePhaseTrigger.StatusChanged(2218, gained: true, minStacks: 2, entityDataId: 100))], []),
            new("p3", "Phase 3", null, [], [],
                [new("p4", TimelinePhaseTrigger.ActorDespawn(entityDataId: 200, allCleared: true))], []),
            new("p4", "Phase 4", null, [], [],
                [new("p5", TimelinePhaseTrigger.All([
                    TimelinePhaseTrigger.HpBelow(10f, entityDataId: 100),
                    TimelinePhaseTrigger.TargetableChanged(false, entityDataId: 100)]))], []),
            new("p5", "Phase 5", null, [], [], [], []),
        ]);

        var world = new SimulatedCombatWorld();
        var boss = new SimEntity(
            new EntitySnapshot(7, 100, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
                true, true, false, true, 10_000, 10_000, null, null, null) { IsBoss = true },
            "Boss");
        var add = new SimEntity(
            new EntitySnapshot(8, 200, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
                true, true, false, true, 1_000, 1_000, null, null, null),
            "Add");
        world.SetEntities([boss, add]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(60_000, [], [], [], [], [], graph)));

        Assert.Equal("p1", world.CurrentPhaseId);

        // ActionEffect x2 via NPC casts -> p1 -> p2.
        world.StartNpcCast(7, 5001, 500);
        world.Advance(500);
        Assert.Equal("p1", world.CurrentPhaseId);

        world.StartNpcCast(7, 5001, 500);
        world.Advance(500);
        Assert.Equal("p2", world.CurrentPhaseId);

        // StatusChanged with MinStacks=2 -> p2 -> p3.
        world.ApplyNpcStatus(7, 2218, sourceObjectId: 7, stacks: 1);
        world.Advance(100);
        Assert.Equal("p2", world.CurrentPhaseId);

        world.ApplyNpcStatus(7, 2218, sourceObjectId: 7, stacks: 2);
        world.Advance(100);
        Assert.Equal("p3", world.CurrentPhaseId);

        // ActorDespawn (kill add) -> p3 -> p4.
        Assert.True(world.ApplyDamage(8, 1_000));
        world.Advance(100);
        Assert.Equal("p4", world.CurrentPhaseId);

        // All(HpBelow, TargetableChanged) same-instance retirement -> p4 -> p5.
        Assert.True(world.ApplyDamage(7, 9_500));
        world.SetEntities([
            boss with { Snapshot = boss.Snapshot with { CurrentHp = 500, IsTargetable = false } },
            add with { Snapshot = add.Snapshot with { CurrentHp = 0, IsDead = true, IsTargetable = false } }
        ]);
        world.Advance(100);
        Assert.Equal("p5", world.CurrentPhaseId);
    }

    private static SimulatedCombatWorld WorldWith(TimelineSchedule timeline, params SimulatedActionSpec[] specs)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.DeclareRange(specs);
        world.SetSchedule(new FightSchedule(timeline));
        return world;
    }

    private static SimulatedActionSpec DotAction() =>
        SimulatedActionSpec.Gcd(CausticBiteId, recastMs: 1, animationLockMs: 0) with
        {
            Level = 64,
            Potency = 150,
            AppliedStatuses = [new SimulatedAppliedStatus(CausticStatusId, 45_000, Potency: 20f)]
        };

    private static bool HasStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> statuses = stackalloc StatusSnapshot[16];
        Assert.True(world.TryCopyStatuses(statuses, out var count));
        for (var index = 0; index < count; index++)
        {
            if (statuses[index].TargetObjectId == targetObjectId && statuses[index].StatusId == statusId)
                return true;
        }

        return false;
    }

    private static SimEntity Dummy(ulong objectId, uint dataId) =>
        new(new EntitySnapshot(objectId, dataId, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 10_000, 10_000, null, null, null), "Training Dummy");
}
