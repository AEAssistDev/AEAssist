using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// 宿主世界核心机制的合成数据门禁：用 `HostTestKit.TestJobPack`（Pugilist / Monk 的合成职业包），
// 不注册任何真实职业包，确认世界的提交、复唱、跳帧与停点四条机制不依赖职业内容。
// 真实职业（诗人/机工）的数值与内容断言已经搬到 ACR 侧（`AcrTests/World/`）。
public sealed class SimulatedCombatWorldCoreTests
{
    private const ulong TargetObjectId = 7;

    // 合成包的一个 GCD（id 1，威力 100）与一个 oGCD（id 2）：表就是 `TestJobPack.World.Actions`。
    private static readonly TestJobPack Pack = new();
    private static readonly SimulatedActionSpec[] Specs = [.. Pack.World.Actions];

    // 一个可打的木桩：敌对、可选中、没死、有血量。
    private static SimEntity Dummy() =>
        new(new EntitySnapshot(TargetObjectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null,
            null, null, true, true, false, true, 10_000, 10_000, null, null, null), "Training Dummy");

    private static SimulatedCombatWorld World()
    {
        var world = new SimulatedCombatWorld();
        world.DeclareRange(Specs);
        world.SetEntities([Dummy()]);
        world.SetCurrentTarget(TargetObjectId);
        return world;
    }

    // 提交：合成包的动作表进世界后，提交一门已声明的 GCD 就被收下并计数。
    [Fact]
    public void SubmittedActionsComeFromTheDeclaredSyntheticTable()
    {
        var world = World();
        Assert.Equal(2, world.DeclaredActionCount);
        Assert.True(world.IsDeclared(1, out var kind));
        Assert.Equal(SimulatedActionKind.Gcd, kind);

        var result = world.TryUseAction(1, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId));
        Assert.True(result.Succeeded);
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(1, world.UsedActionCount(1));
    }

    // 复唱：GCD 用完后按时间口径进入 2500ms 复唱，期间不可再提交，到点才恢复。
    [Fact]
    public void SyntheticGcdRecastFollowsTheWorldTiming()
    {
        var world = World();
        world.TryUseAction(1, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId));
        Assert.Equal(2_500f, world.GetGCDDurationMs());
        Assert.False(world.IsReady(1));

        world.Advance(2_499);
        Assert.False(world.IsReady(1));

        world.Advance(1);
        Assert.Equal(2_500, world.MonotonicTimeMs);
        Assert.True(world.IsReady(1));
    }

    // 跳帧：推进不是"每次走固定一步"，而是停在事件时刻上（动画锁结束 600ms、GCD 前 500ms 的排队窗口）。
    [Fact]
    public void AdvanceStopsOnEventInstantsNotOnFixedSteps()
    {
        var world = World();
        world.TryUseAction(1, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId));
        Assert.Equal(600, world.NextEventAtMs);

        Assert.True(world.AdvanceToNextEvent());
        Assert.Equal(600, world.MonotonicTimeMs);
        Assert.Equal(WorldEventKind.AnimationLockEnd, world.LastBatchEvents[0].Kind);
        Assert.Equal(2_000, world.NextEventAtMs);

        Assert.True(world.AdvanceToNextEvent());
        Assert.Equal(2_000, world.MonotonicTimeMs);
        Assert.Equal(WorldEventKind.InputQueueOpen, world.LastBatchEvents[0].Kind);
        Assert.Equal(2_500, world.NextEventAtMs);
    }

    // 停点：`AdvanceToNextStop` 在上界之前没有事件时停在上界，有事件时停在事件时刻。
    [Fact]
    public void AdvanceToNextStopStopsAtTheLimitOrTheNextEvent()
    {
        var world = World();
        world.TryUseAction(1, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId));

        Assert.True(world.AdvanceToNextStop(500));
        Assert.Equal(500, world.MonotonicTimeMs);
        Assert.Empty(world.LastBatchEvents.ToArray());

        Assert.True(world.AdvanceToNextStop(1_500));
        Assert.Equal(600, world.MonotonicTimeMs);
        Assert.Equal(WorldEventKind.AnimationLockEnd, world.LastBatchEvents[0].Kind);

        Assert.True(world.AdvanceToNextStop(2_500));
        Assert.Equal(2_000, world.MonotonicTimeMs);
        Assert.Equal(WorldEventKind.InputQueueOpen, world.LastBatchEvents[0].Kind);
    }
}
