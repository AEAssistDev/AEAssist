using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 世界侧的"哪些动作被成功提交过"账：`--combat-run` 的验收要读它。
//
// 这份账在世界侧的理由是它随战斗变化：`--combat-run` 要读"本场推演里哪些动作被成功提交过"，
// 而模拟器不得持有会随战斗变化的状态（`test/AEAssist4.Simulator/AGENTS.md` 的约定 6）。
public class SimulatedActionLedgerTests
{
    [Fact]
    public void TheLedgerCountsSuccessfulSubmissionsPerAction()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.SetEntities([Dummy(7)]);

        for (var round = 0; round < 3; round++)
        {
            world.Advance(3_000);                       // 让 GCD 转好
            Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        }

        Assert.Equal(3, world.UsedActionCount(98));
    }

    // 失败的提交不记账：未声明的动作是最省事的一次失败（"表里没有"这条路径连状态都不碰）。
    [Fact]
    public void AFailedSubmissionDoesNotTouchTheLedger()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));

        Assert.False(world.TryUseAction(999_999, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        Assert.Equal(0, world.UsedActionCount(999_999));
        Assert.Equal(0, world.UsedActionCount(98));
    }

    // 换场景（`Reset`）要把账清回零，与其余战斗态一致——否则上一场的提交会算进这一场的"用过哪些"。
    [Fact]
    public void ResetClearsTheLedger()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.SetEntities([Dummy(7)]);
        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        world.Reset();

        Assert.Equal(0, world.UsedActionCount(98));
    }

    // "本场推演里被用过（次数 > 0）的动作 id 有哪些"——`--combat-run` 的"两条 lane 都出过手"要读它。
    // 只列用过的，不是把整张技能表列出来。
    [Fact]
    public void CopyUsedActionsListsOnlyTheActionsThatWereUsed()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98, animationLockMs: 0));
        world.Declare(SimulatedActionSpec.Ogcd(3558, animationLockMs: 0));
        world.Declare(SimulatedActionSpec.Gcd(100, animationLockMs: 0));
        world.SetEntities([Dummy(7)]);

        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        Span<uint> buffer = stackalloc uint[8];
        var count = world.CopyUsedActions(buffer);

        Assert.Equal(2, count);
        Assert.Equal([98u, 3558u], buffer[..count].ToArray().Order().ToArray());
    }

    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");
}
