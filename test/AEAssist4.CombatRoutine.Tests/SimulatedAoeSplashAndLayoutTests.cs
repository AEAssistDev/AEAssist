using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// 方案2：AoE 溅射按圆内敌对结算、站位表驱动目标位置、木桩认领、以及 boss 轴的目标槽位。
// 每条断言都只描述世界的可观测行为（伤害日志、实体位置、目标 ObjectId），不依赖 AI 决策。
public sealed class SimulatedAoeSplashAndLayoutTests
{
    private const uint QuickNockId = 106;
    private const uint PlainGcdId = 7406;

    private static readonly TimelineInterval[] WholeFight = [];

    [Fact]
    public void AoeSplashHitsEveryHostileInsideTheRadiusOnceAndSkipsTheOutsideOne()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.DeclareRange([QuickNockSpec(radius: 5f)]);
        world.SetEntities([
            Hostile(7, dataId: 100, position: Vector3.Zero),
            Hostile(8, dataId: 101, position: new Vector3(3f, 0f, 0f)),
            Hostile(9, dataId: 102, position: new Vector3(30f, 0f, 0f)),
        ]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("main", 100, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])));
        world.Advance(1_000);

        var result = world.TryUseAction(QuickNockId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7));
        Assert.True(result.Succeeded);

        var hit = world.DamageLog.Where(e => e.SourceId == QuickNockId).Select(e => e.TargetObjectId).ToArray();
        Assert.Contains(7UL, hit);
        Assert.Contains(8UL, hit);
        Assert.DoesNotContain(9UL, hit);
        Assert.Equal(1, hit.Count(id => id == 8UL));
    }

    [Fact]
    public void AoeWithoutRadiusStaysSingleTarget()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.DeclareRange([SimulatedActionSpec.Gcd(QuickNockId, rangeYalms: 25f) with { Level = 18, Potency = 110 }]);
        world.SetEntities([
            Hostile(7, dataId: 100, position: Vector3.Zero),
            Hostile(8, dataId: 101, position: new Vector3(1f, 0f, 0f)),
        ]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("main", 100, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])));
        world.Advance(1_000);

        Assert.True(world.TryUseAction(QuickNockId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.DoesNotContain(world.DamageLog, e => e.SourceId == QuickNockId && e.TargetObjectId == 8UL);
    }

    [Fact]
    public void LayoutMovesATimelineTargetAlongItsKeyframesAndHoldsBetweenThem()
    {
        var layout = new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["deep-blue"] = [new TargetKeyframe(0, 5f, 0f), new TargetKeyframe(100_000, 18.4f, 0f), new TargetKeyframe(200_000, 13f, 0f)],
        });

        Assert.True(layout.TryPositionAt("deep-blue", 0, out var start));
        Assert.Equal(new Vector3(5f, 0f, 0f), start);

        Assert.True(layout.TryPositionAt("deep-blue", 99_999, out var beforeStep));
        Assert.Equal(new Vector3(5f, 0f, 0f), beforeStep);

        Assert.True(layout.TryPositionAt("deep-blue", 100_000, out var atStep));
        Assert.Equal(new Vector3(18.4f, 0f, 0f), atStep);

        Assert.True(layout.TryPositionAt("deep-blue", 150_000, out var held));
        Assert.Equal(new Vector3(18.4f, 0f, 0f), held);

        Assert.False(layout.TryPositionAt("unknown", 0, out _));
    }

    [Fact]
    public void LayoutRejectsUnsortedNegativeOrEmptyTracks()
    {
        Assert.Throws<ArgumentException>(() => new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["a"] = [new TargetKeyframe(10, 0f, 0f), new TargetKeyframe(10, 1f, 0f)],
        }));
        Assert.Throws<ArgumentException>(() => new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["a"] = [new TargetKeyframe(-1, 0f, 0f)],
        }));
        Assert.Throws<ArgumentException>(() => new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["a"] = [],
        }));
    }

    [Fact]
    public void LayoutPlacesTheTimelineTargetEntityAtItsKeyframe()
    {
        var layout = new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["deep-blue"] = [new TargetKeyframe(0, 6f, 0f)],
        });
        var world = new SimulatedCombatWorld();
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("deep-blue", 200, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])).WithLayout(layout));

        world.Advance(1);
        var target = world.TimelineTargets[0];
        Assert.True(world.TryGetEntity(target.ObjectId, out var entity));
        Assert.Equal(new Vector3(6f, 0f, 0f), entity.Snapshot.PositionYalms);
    }

    [Fact]
    public void DummyHostClaimsTheTrainingDummyInsteadOfCreatingASecondHostile()
    {
        var layout = new FightScheduleLayout(
            new Dictionary<string, IReadOnlyList<TargetKeyframe>>
            {
                ["red-hot"] = [new TargetKeyframe(0, 0f, 0f)],
            },
            dummyHost: "red-hot");
        var world = new SimulatedCombatWorld();
        world.SetEntities([Hostile(7, dataId: FightScheduleLayout.DummyDataId, position: Vector3.Zero)]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("red-hot", 19287, TimelineTargetRole.Focus, 0, 20_000, WholeFight)],
            [])).WithLayout(layout));

        Assert.Single(world.Entities.ToArray());
        Assert.Equal(7UL, world.TimelineTargets[0].ObjectId);
    }

    [Fact]
    public void WithTimelineKeepsTheLayoutAndWithLayoutNullDropsIt()
    {
        var layout = new FightScheduleLayout(new Dictionary<string, IReadOnlyList<TargetKeyframe>>
        {
            ["a"] = [new TargetKeyframe(0, 1f, 0f)],
        });
        var timeline = new TimelineSchedule(10_000, [], [], [], []);

        var withLayout = new FightSchedule(timeline).WithLayout(layout);
        Assert.Same(layout, withLayout.WithTimeline(timeline).Layout);
        Assert.Null(withLayout.WithLayout(null).Layout);
    }

    private static SimulatedActionSpec QuickNockSpec(float radius) =>
        SimulatedActionSpec.Gcd(QuickNockId, rangeYalms: 25f) with
        {
            Level = 18,
            Potency = 110,
            AoeRadiusYalms = radius,
        };

    private static SimEntity Hostile(ulong objectId, uint dataId, Vector3 position) =>
        new(new EntitySnapshot(objectId, dataId, CombatEntityCategory.Hostile, position, 1, 0, null, null, null, null,
            true, true, false, true, 10_000, 10_000, null, null, null), "Hostile");
}
