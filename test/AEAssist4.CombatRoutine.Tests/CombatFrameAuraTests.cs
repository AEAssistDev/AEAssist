using AEAssist4.CombatRoutine;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulator.DalamudMock;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 帧外标量那条链的端到端钉子：世界说在战斗中 → 真实 `MemApiAura`（读 `ICondition`）也说在，
// 而它正是热键门控与执行门的输入（`CombatRoutineService` 的 `_auras.IsInCombat()`）。
//
// `MockCondition` 的 flag 全由世界回答；它若恒 false，"帧里说在战斗中、帧外说不在"就成了
// 同一批事实的两个答案。这条从世界一路断到真实适配器，中间不换任何一个替身。
//
// 放在宿主侧而不是 ACR 侧：`MemApiAura` 是 Core 的 internal 类型，`InternalsVisibleTo` 只给了
// 宿主测试程序集；这条钉子测的是宿主自己的适配器，职业定义与它无关。
public sealed class CombatFrameAuraTests
{
    [Fact]
    public void FrameOutsideCombatFlagFollowsTheWorldThroughTheRealAuraAdapter()
    {
        var world = new SimulatedCombatWorld();
        var auras = new MemApiAura(new MockCondition(world));
        var publisher = new CombatFramePublisher(world, new TargetMemory());

        // 默认遭遇在战斗中：帧内帧外一个答案。
        Assert.True(auras.IsInCombat());
        Assert.False(auras.IsBetweenAreas());
        Assert.True(publisher.TryPublish(frame => Assert.Equal(auras.IsInCombat(), frame.Player.InCombat == true)));

        // 换一份遭遇：两处一起翻，不存在"只翻了一边"。
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { InCombat = false, IsBetweenAreas = true });
        Assert.False(auras.IsInCombat());
        Assert.True(auras.IsBetweenAreas());
        Assert.True(publisher.TryPublish(frame => Assert.Equal(auras.IsInCombat(), frame.Player.InCombat == true)));
    }
}
