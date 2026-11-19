using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
// 两个同名枚举数值不同，不能混：Contracts 那个是 catalog 声明，MemApi 那个是提交时告诉宿主的种类。
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// W1 §4.2 ② 的第二批手算反例，专打目标实例生命周期：两个 boss 交替、add 消失后以新实例回来、
// 一个目标不可选中而另一个照常可选。每一条都把期望值算在注释里，断言直接比那个数。
//
// 与 `SimulatedCombatWorldTimelineTests` 的分工：那一批守"边沿是否按声明发生"（布尔与存在性），
// 这一批守"发生了以后账上算出多少"（威力与事件归属）。两者都要，少任何一个都可能让对账表
// 把两类缺口混成一类——比如把"新实例的 DoT 被算到旧实例头上"读成"世界多打了一发"。
public sealed class TargetLifecycleCounterexampleTests
{
    private const uint CausticBiteId = 7_406;
    private const uint CausticStatusId = 1_200;
    private const uint CausticPotency = 150;
    private const float CausticTick = 20f;
    private const uint FirstBossDataId = 101;
    private const uint SecondBossDataId = 102;
    private const uint AddDataId = 201;

    private static readonly TimelineInterval[] WholeFight = [];

    /// <summary>
    /// 两个 boss 交替：A 在 `[0,8000)` 在场、B 在 `[8000,20000)` 在场，两个不相邻的实例。
    /// 手算：t=0 给 A 挂 DoT，全局 3 秒节拍在 t=3000 与 t=6000 各跳一次 20 → A 累计 40；
    /// t=8000 A 离场、B 上场，给 B 挂 DoT，t=9000 跳一次 20 → B 累计 20。全场 60。
    /// 若把两个 boss 合并成"主目标一个实例"，A 的 40 会被算到 B 头上，B 只剩 20 而 A 消失。
    /// </summary>
    [Fact]
    public void TwoBossesAlternateAndEachKeepsItsOwnDots()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [],
                [
                    new TimelineTarget("a", FirstBossDataId, TimelineTargetRole.Focus, 0, 8_000, WholeFight),
                    new TimelineTarget("b", SecondBossDataId, TimelineTargetRole.Focus, 8_000, 20_000, WholeFight),
                ],
                []),
            DotAction());
        world.SetDotTickPhase(0);

        var first = world.TimelineTargets[0].ObjectId;
        Assert.NotEqual(0UL, first);
        Assert.Equal(0UL, world.TimelineTargets[1].ObjectId);          // B 还没出现

        Assert.True(Dot(world, first));
        world.Advance(3_000);                                          // t=3000：A 跳 20
        world.Advance(3_000);                                          // t=6000：A 再跳 20
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);

        world.Advance(2_000);                                          // t=8000：A 离场、B 上场
        Assert.False(world.TimelineTargets[0].IsPresent);
        var second = world.TimelineTargets[1].ObjectId;
        Assert.NotEqual(0UL, second);
        Assert.NotEqual(first, second);                                 // 两个独立实例，不是同一个 id 复用
        Assert.True(world.TryGetEntity(second, out _));

        Assert.True(Dot(world, second));
        world.Advance(1_000);                                          // t=9000：只有 B 跳 20

        Assert.Equal(60d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.Equal(40d, DotPotencyOn(world, first), 3);
        Assert.Equal(20d, DotPotencyOn(world, second), 3);
    }

    /// <summary>
    /// add 消失后以新实例回来：同一个 DataId 先后出现两次，中间有 2 秒空窗。
    /// 手算：第一只 t=0 挂 DoT、t=3000 跳 20，t=4000 消失；第二只 t=6000 出现、t=9000 跳 20，
    /// 合计 40，且两跳必须记在两个不同的目标 object id 上。
    /// 若第二只被绑到第一只留下的实体上，两跳会落在同一个 id 上，"add 重入"在账上就读不出来了。
    /// </summary>
    [Fact]
    public void AnAddThatDespawnsAndComesBackIsANewInstanceWithItsOwnDots()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [],
                [
                    new TimelineTarget("add-1", AddDataId, TimelineTargetRole.Focus, 0, 4_000, WholeFight),
                    new TimelineTarget("add-2", AddDataId, TimelineTargetRole.Focus, 6_000, 12_000, WholeFight),
                ],
                []),
            DotAction());
        world.SetDotTickPhase(0);

        var firstInstance = world.TimelineTargets[0].ObjectId;
        Assert.NotEqual(0UL, firstInstance);
        Assert.True(Dot(world, firstInstance));
        world.Advance(3_000);                                          // t=3000：第一只跳 20
        Assert.Equal(20d, DotPotencyOn(world, firstInstance), 3);

        world.Advance(1_000);                                          // t=4000：第一只消失
        Assert.False(world.TimelineTargets[0].IsPresent);
        Assert.False(world.TryGetEntity(firstInstance, out _));

        world.Advance(2_000);                                          // t=6000：第二只出现
        var secondInstance = world.TimelineTargets[1].ObjectId;
        Assert.NotEqual(0UL, secondInstance);
        Assert.NotEqual(firstInstance, secondInstance);
        Assert.True(world.TryGetEntity(secondInstance, out _));

        Assert.True(Dot(world, secondInstance));
        world.Advance(3_000);                                          // t=9000：第二只跳 20

        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.Equal(20d, DotPotencyOn(world, firstInstance), 3);
        Assert.Equal(20d, DotPotencyOn(world, secondInstance), 3);
        Assert.Equal(2, world.DamageLog.Count(e => e.IsDot));
    }

    /// <summary>
    /// 一个目标不可选中、另一个照常可选：可选中是逐目标的事实，不是全局开关。
    /// 手算：A 只在 `[0,3000)` 与 `[6000,20000)` 可选中，B 全程可选中。
    /// t=0 两个都可选；t=3000 A 不可选而 B 仍可选；t=6000 A 恢复可选。
    /// 单看全局 `FightWindow.Untargetable` 会把这一段读成"整场都没得打"，
    /// 而实际只是 A 这一个实例掉了可选中——账上的 unmatchedWorld 会因此整段错位。
    /// </summary>
    [Fact]
    public void OneTargetCanBeUntargetableWhileTheOtherStaysSelectable()
    {
        var world = WorldWith(
            new TimelineSchedule(
                20_000,
                [],
                [],
                [
                    new TimelineTarget("a", FirstBossDataId, TimelineTargetRole.Focus, 0, 20_000,
                        [new TimelineInterval(0, 3_000), new TimelineInterval(6_000, 20_000)]),
                    new TimelineTarget("b", SecondBossDataId, TimelineTargetRole.Focus, 0, 20_000, WholeFight),
                ],
                []),
            DotAction());

        Assert.True(world.TimelineTargets[0].IsTargetable);
        Assert.True(world.TimelineTargets[1].IsTargetable);
        Assert.False(world.IsTargetInvulnerable);                       // 不可选中与免疫是两件事

        world.Advance(3_000);                                          // t=3000：A 掉可选中，B 不受影响
        Assert.False(world.TimelineTargets[0].IsTargetable);
        Assert.True(world.TimelineTargets[1].IsTargetable);
        Assert.True(world.TimelineTargets[0].IsPresent);                // 只是选不中，人还在

        world.Advance(3_000);                                          // t=6000：A 恢复
        Assert.True(world.TimelineTargets[0].IsTargetable);
        Assert.True(world.TimelineTargets[1].IsTargetable);
    }

    private static bool Dot(SimulatedCombatWorld world, ulong targetObjectId) =>
        world.TryUseAction(CausticBiteId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(targetObjectId))
            .Succeeded;

    // 逐目标读跳伤威力：`PotencyByStatus` 把两个目标加在一起，分不出"这两跳各是谁的"。
    private static double DotPotencyOn(SimulatedCombatWorld world, ulong targetObjectId) =>
        world.DamageLog
            .Where(e => e.IsDot && e.TargetObjectId == targetObjectId)
            .Sum(e => (double)e.Potency);

    private static SimulatedCombatWorld WorldWith(TimelineSchedule timeline, params SimulatedActionSpec[] specs)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.SetHitRates(SimulatedHitRates.None);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.DeclareRange(specs);
        world.SetSchedule(new FightSchedule(timeline));
        return world;
    }

    private static SimulatedActionSpec DotAction() =>
        SimulatedActionSpec.Gcd(CausticBiteId, recastMs: 1, animationLockMs: 0) with
        {
            Level = 64,
            Potency = CausticPotency,
            AppliedStatuses = [new SimulatedAppliedStatus(CausticStatusId, 45_000, Potency: CausticTick)]
        };

    private static SimEntity Dummy(ulong objectId, uint dataId) =>
        new(new EntitySnapshot(objectId, dataId, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null,
            null, true, true, false, true, 100_000, 100_000, null, null, null), "Training Dummy");
}
