using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// 事件驱动时间：世界只在事件时刻停，停下来的那一毫秒把同一时刻的事件成批处理完再继续。
// 这一族用例钉住四件事：队列是全序的、同一时刻只结算一次、排队窗口真的在 GCD 就绪前 500ms 打开、
// DoT 跳伤落在真实的 3 秒网格上而不是 100ms 步进的边界上。
public sealed class SimulatedCombatWorldEventTests
{
    private const ulong TargetObjectId = 7;
    private const uint DotActionId = 7406;
    private const uint DotStatusId = 1200;
    private const uint GcdActionId = 16495;

    // 一个可打的木桩：敌对、可选中、没死、有血量。
    private static SimEntity Dummy() =>
        new(new EntitySnapshot(TargetObjectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null,
            null, null, true, true, false, true, 10_000, 10_000, null, null, null), "Training Dummy");

    // 一个"能打"的起点：宿主跑纯机制测试，没有注册职业包，默认量谱就是空的
    // （没有歌也没有诗心，4% 每层的 GCD 加速不会出现），声明给定的动作规格，摆一个可打的目标。
    private static SimulatedCombatWorld World(params SimulatedActionSpec[] specs)
    {
        var world = new SimulatedCombatWorld();
        world.DeclareRange(specs);
        world.SetEntities([Dummy()]);
        world.SetCurrentTarget(TargetObjectId);
        return world;
    }

    // 一条 20 威力的 DoT，45 秒时长，瞬发无动画锁：跳伤时刻只由世界的 3 秒网格决定。
    private static SimulatedActionSpec DotAction(long durationMs = 45_000) =>
        SimulatedActionSpec.Gcd(DotActionId, animationLockMs: 0) with
        {
            Level = 64,
            Potency = 150,
            AppliedStatuses = [new SimulatedAppliedStatus(DotStatusId, durationMs, Potency: 20f)]
        };

    // 一个瞬发、无动画锁的 GCD：复唱 2500ms，用来观察排队窗口与 GCD 就绪。
    private static SimulatedActionSpec GcdAction() =>
        SimulatedActionSpec.Gcd(GcdActionId, animationLockMs: 0) with { Potency = 100 };

    // 同一时刻的全序：先按时刻，再按种类序（InputQueueOpen 在最前、DotTick 在 BuffExpire 之前），
    // 再按来源序号，最后按入队序号。打乱入队顺序之后弹出顺序必须仍然唯一。
    [Fact]
    public void EventQueueOrderIsTotalAndTieBreaksByKindThenSourceThenSequence()
    {
        var queue = new WorldEventQueue(8);
        queue.Push(new WorldEvent(100, WorldEventKind.DotTick, 0, 4));
        queue.Push(new WorldEvent(100, WorldEventKind.BuffExpire, 9, 1));
        queue.Push(new WorldEvent(100, WorldEventKind.DotTick, 0, 2));
        queue.Push(new WorldEvent(100, WorldEventKind.DotTick, 1, 0));
        queue.Push(new WorldEvent(99, WorldEventKind.CombatEnd, 0, 7));
        queue.Push(new WorldEvent(100, WorldEventKind.InputQueueOpen, 3, 5));

        var popped = new List<WorldEvent>();
        while (queue.TryPop(out var next))
            popped.Add(next);

        Assert.Equal(6, popped.Count);
        Assert.Equal([99L, 100L, 100L, 100L, 100L, 100L], popped.Select(x => x.TimeMs));
        Assert.Equal(
            [
                WorldEventKind.CombatEnd,
                WorldEventKind.InputQueueOpen,
                WorldEventKind.DotTick,
                WorldEventKind.DotTick,
                WorldEventKind.DotTick,
                WorldEventKind.BuffExpire,
            ],
            popped.Select(x => x.Kind));
        // 同一时刻、同一种类：先按来源序号（0 的两条），来源相同再按入队序号。
        Assert.Equal([0, 0, 1], popped.Where(x => x.Kind == WorldEventKind.DotTick).Select(x => x.SourceOrdinal));
        Assert.Equal([2L, 4L, 0L], popped.Where(x => x.Kind == WorldEventKind.DotTick).Select(x => x.Sequence));

        // `Compare` 与 `Precedes` 对同一个问题给出同一个答案。
        var first = new WorldEvent(100, WorldEventKind.DotTick, 0, 2);
        var second = new WorldEvent(100, WorldEventKind.DotTick, 0, 4);
        Assert.True(WorldEventQueue.Precedes(first, second));
        Assert.False(WorldEventQueue.Precedes(second, first));
        Assert.True(WorldEventQueue.Compare(first, second) < 0);
        Assert.True(WorldEventQueue.Compare(second, first) > 0);
        Assert.Equal(0, WorldEventQueue.Compare(first, first));
    }

    // 世界推进停在事件时刻上：2500ms 的 GCD 就绪前 500ms（2000ms）先停在整批 InputQueueOpen 上，
    // 再停在 2500ms 的 GcdReady/CooldownReady 上。不是"每 100ms 看一眼碰上了就算"。
    [Fact]
    public void AdvanceStopsExactlyOnEveryEventInstant()
    {
        var world = World(GcdAction());
        Assert.True(world.TryUseAction(GcdActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        Assert.Equal(2_000, world.NextEventAtMs);
        world.Advance(100);
        Assert.Equal(100, world.MonotonicTimeMs);
        Assert.Equal(2_000, world.NextEventAtMs);

        world.Advance(1_900);
        Assert.Equal(2_000, world.MonotonicTimeMs);
        Assert.Equal(2_000, world.LastBatchEvents.ToArray().Single().TimeMs);
        Assert.Equal(WorldEventKind.InputQueueOpen, world.LastBatchEvents[0].Kind);

        world.Advance(499);
        Assert.Equal(2_499, world.MonotonicTimeMs);
        Assert.Equal(2_500, world.NextEventAtMs);

        world.Advance(1);
        Assert.Equal(2_500, world.MonotonicTimeMs);
        var atReady = world.LastBatchEvents.ToArray();
        Assert.Contains(atReady, x => x.Kind == WorldEventKind.GcdReady);
        Assert.All(atReady, x => Assert.Equal(2_500, x.TimeMs));
    }

    // 排队窗口：InputQueueOpen 那一刻把下一发排进去，它必须在 GCD 就绪的同一毫秒放出来。
    // 这条是"织入与爆发对齐"的前提——策略在 500ms 之前就该知道 GCD 要好了。
    [Fact]
    public void InputQueueOpenQueuesTheNextActionAndItFiresAtTheGcdReadyInstant()
    {
        var world = World(GcdAction());
        Assert.True(world.TryUseAction(GcdActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        Assert.Equal(1, world.ActionRequests);

        Assert.True(world.AdvanceToNextEvent());
        Assert.Equal(2_000, world.MonotonicTimeMs);
        Assert.Equal(WorldEventKind.InputQueueOpen, world.LastBatchEvents[0].Kind);

        // 冷却还剩 500ms：真机允许提前排进队列，世界按同一扇门收下它。
        Assert.True(world.TryUseAction(GcdActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        Assert.True(world.HasQueuedGcd);
        Assert.Equal(2_500L, world.QueuedActionFireAtMs);
        Assert.Equal(1, world.ActionRequests);

        Assert.True(world.AdvanceToNextEvent());
        Assert.Equal(2_500, world.MonotonicTimeMs);
        Assert.Equal(2, world.ActionRequests);
        Assert.Equal(1, world.QueuedActionsFired);
        Assert.True(world.LastQueuedFireSucceeded);
        Assert.Equal(2_500L, world.LastQueuedFiredAtMs);
        Assert.False(world.HasQueuedGcd);
        Assert.Equal(2_500f, world.GetRemainingGCDMs());
    }

    // DoT 跳伤落在真实的 3 秒网格上：1000ms 补的 DoT 第一跳在 3000ms，第二跳在 6000ms，
    // 不是"施加后 3 秒"（4000/7000），更不是 100ms 步进的边界。
    [Fact]
    public void DotTicksLandOnTheGlobalThreeSecondGridNotOnStepBoundaries()
    {
        var world = World(DotAction());
        world.Advance(1_000);
        Assert.True(world.TryUseAction(DotActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        world.Advance(1_900);
        Assert.Equal(0d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
        world.Advance(100);
        Assert.Equal(3_000, world.MonotonicTimeMs);
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
        Assert.Contains(world.LastBatchEvents.ToArray(), x => x.Kind == WorldEventKind.DotTick);

        world.Advance(2_900);
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
        world.Advance(100);
        Assert.Equal(6_000, world.MonotonicTimeMs);
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));

        // 伤害 ledger 里的每一跳都落在 3 的倍数上：没有 1100/4100 这种"施加后满 3 秒"的时刻。
        var dotTicks = world.DamageLog.Where(x => x.IsDot).Select(x => x.AtMs).ToArray();
        Assert.Equal([3_000L, 6_000L], dotTicks);
    }

    // 同一时刻的两件事（第二跳 DoT + 状态到期）必须一次性成批处理：跳伤先结算，然后状态被移除，
    // 两条都只发生一次。再推进一步也不能补出第三跳。
    [Fact]
    public void EventsAtTheSameInstantAreConsumedAsOneBatchAndDamageCountsOnlyOnce()
    {
        // 时长取 5 700 ms 而不是 6 000：状态在 `use + StatusLandDelayMs`（300 ms）落地，
        // 到期 = 300 + 5 700 = 6 000，正好与第二跳同刻——这条用例要的就是"同刻两件事成批处理"。
        // 写成 6 000 的话到期落到 6 300，第二跳那一刻批量里只有跳伤，测不到排序。
        var world = World(DotAction(durationMs: 5_700));
        Assert.True(world.TryUseAction(DotActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        world.Advance(3_000);
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));

        world.Advance(3_000);
        Assert.Equal(6_000, world.MonotonicTimeMs);
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
        var batch = world.LastBatchEvents.ToArray();
        Assert.Contains(batch, x => x.Kind == WorldEventKind.DotTick);
        Assert.Contains(batch, x => x.Kind == WorldEventKind.DebuffExpire);
        Assert.All(batch, x => Assert.Equal(6_000, x.TimeMs));
        // 种类序把跳伤排在到期之前：正好在到期那一刻的这一跳仍然算数。
        Assert.True(Array.FindIndex(batch, x => x.Kind == WorldEventKind.DotTick)
            < Array.FindIndex(batch, x => x.Kind == WorldEventKind.DebuffExpire));
        Assert.Equal(2, world.DamageLog.Count(x => x.IsDot));

        var statuses = new StatusSnapshot[8];
        Assert.True(world.TryCopyStatuses(statuses, out var statusCount));
        for (var index = 0; index < statusCount; index++)
            Assert.NotEqual(DotStatusId, statuses[index].StatusId);

        world.Advance(3_000);
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
        Assert.Equal(2, world.DamageLog.Count(x => x.IsDot));
    }

    // 计数不变量：每个事件恰好被消费一次。`EmittedEvents == ConsumedEvents + PendingEvents` 在
    // 任意推进点成立，且一次 `AdvanceToNextEvent` 消费的事件数就是那一批的大小。
    [Fact]
    public void EveryEmittedEventIsConsumedExactlyOnce()
    {
        var world = World(DotAction());
        world.DeclareProcSeed(11);
        Assert.True(world.TryUseAction(DotActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        var consumed = 0;
        var batches = 0;
        for (var step = 0; step < 400; step++)
        {
            Assert.Equal(world.EmittedEvents, world.ConsumedEvents + world.PendingEvents);
            if (!world.AdvanceToNextEvent())
            {
                world.Advance(100);
                continue;
            }

            batches++;
            consumed += world.LastBatchSize;
            Assert.Equal(consumed, world.ConsumedEvents);
            var batch = world.LastBatchEvents.ToArray();
            Assert.Equal(world.LastBatchSize, batch.Length);
            if (batch.Length > 0)
                Assert.All(batch, x => Assert.Equal(batch[0].TimeMs, x.TimeMs));
        }

        Assert.Equal(world.EmittedEvents, world.ConsumedEvents + world.PendingEvents);
        Assert.True(batches > 0);
        // 45 秒的 DoT 在 60 秒的推进里正好跳 15 次，一次不多一次不少。
        Assert.Equal(15, world.DamageLog.Count(x => x.IsDot));
        Assert.Equal(300d, world.PotencyByStatus.GetValueOrDefault(DotStatusId));
    }

    // 同一段推演，切成 100ms 一刀、7ms 一刀与一刀推到底必须逐位相同：事件时刻上世界停过，
    // 所以"调用方分几刀"不影响任何一笔账。
    [Fact]
    public void AdvanceChunkingDoesNotChangeTheLedger()
    {
        static string Ledger(int stepMs)
        {
            var world = World(DotAction());
            world.DeclareProcSeed(7);
            Assert.True(world.TryUseAction(DotActionId, MemApiActionKind.Action,
                ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
            while (world.MonotonicTimeMs < 30_000)
                world.Advance(Math.Min(stepMs, 30_000 - world.MonotonicTimeMs));

            return string.Join('|',
                world.MonotonicTimeMs,
                world.TotalPotency,
                world.DotPotency,
                world.TotalDamageDealt,
                world.DamageEvents,
                world.ActionRequests,
                world.EmittedEvents,
                world.ConsumedEvents,
                world.PendingEvents,
                string.Join(';', world.DamageLog.Select(x =>
                    $"{x.AtMs},{x.SourceId},{x.TargetObjectId},{x.Potency},{x.IsDot}")));
        }

        var stepped = Ledger(100);
        Assert.Equal(stepped, Ledger(100));
        Assert.Equal(stepped, Ledger(7));
        Assert.Equal(stepped, Ledger(30_000));
    }
}
