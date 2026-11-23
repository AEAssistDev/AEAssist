using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 训练器跑道的药水接线：`TrainingWorld.Create` 必须声明共享药 spec
/// 并把"用户配了这瓶药"铺进去（`SetPotionItemId`），提交后三个建模值——1500ms 动画锁、自身状态 49、
/// 270 秒 HQ 复唱——落在训练器这条跑道上。
/// <para>
/// 钉的是接线而不是 spec 本身：spec 的建模值另由
/// `SimulatedCombatWorldTests.TheSharedPotionSpecLocksBuffsAndRecastsPerTheHqModel` 钉住。
/// 接线漏掉的失败形状是"训练世界里药水永远不可用 → 起手第 05 步永远 Skip"，与
/// `WorldExecutionHost.Request` 写死 `Action` 种类时的症状一样，而且同样不报错。
/// 提交种类用 `MemActionKind.Item`：那正是 `WorldExecutionHost.Request` 与生产
/// `CombatRoutineService`（`CombatRoutineService.cs:726`）真实发出的值。
/// </para>
/// </summary>
public class TrainingWorldPotionWiringTests
{
    static TrainingWorldPotionWiringTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void TrainerRunwayOwnsTheSharedPotion()
    {
        var world = TrainingWorld.Create();

        var state = world.ReadItemState(BardActionTable.BardPotionItemId);
        Assert.True(state.Owned, "训练器跑道必须声明共享药 spec 并铺 SetPotionItemId");
        Assert.False(state.RecastActive);
    }

    [Fact]
    public void TrainerPotionCommitCarriesLockBuffAndHqRecast()
    {
        var world = TrainingWorld.Create();

        Assert.True(world.TryUseAction(BardActionTable.BardPotionItemId, MemActionKind.Item,
            ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId)).Succeeded);

        // 动画锁 1500ms：起手里"药水之后的 oGCD 要等下一个 GCD 周期"就是它造成的。
        Assert.Equal(BardActionTable.BardPotionAnimationLockMs, world.AnimationLock);
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);  // 等 0.3s 状态落地
        // 状态 49「强化药」挂在自己身上（×1.10 增伤由 `BardDamageModifiers` 那一行接管）。
        Assert.True(OwnsStatus(world, TrainingWorld.PartyMemberObjectId, BardActionTable.BardPotionStatusId));
        // 复唱 270 秒（HQ 口径）——不是 `ItemRecastMs` 的 30 秒占位值。
        var state = world.ReadItemState(BardActionTable.BardPotionItemId);
        Assert.True(state.RecastActive);
        Assert.Equal(BardActionTable.BardPotionRecastMs, state.RecastTotalMs);
    }

    private static bool OwnsStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
        if (!world.TryCopyStatuses(buffer, out var count))
            return false;
        for (var index = 0; index < count; index++)
            if (buffer[index].TargetObjectId == targetObjectId && buffer[index].StatusId == statusId)
                return true;
        return false;
    }
}
