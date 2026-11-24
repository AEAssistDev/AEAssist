using AEAssist4.Simulation;
using Xunit;
// 环境那份技能表侧的动作 id 与 BardAI 包 catalog 声明的 id 是两份独立的声明，这条测试是它们之间唯一的网。
using BardActions = AEAssist.ACR.BardAI.Valuation.BardActions;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Tests;

// `SimulatedActionSpecs` 的 catalog key ↔ 动作 id 对照表（`TryGetBardActionId`）的完整性。
// key 由 ACR 包 catalog 给、id 在环境技能表里，两份声明会漂；漂了会让「被拒提交里没有『未声明』那一类」
// 变成空话。`--combat-run` 起手那条 rotation 声明检查在 xUnit 里验不了（测试宿主没有 `Output/<配置>/ACR/`），
// 归模拟器进程的 `CombatRunCheck.RequirePreconditions`。
public class SimulatedActionKeyTableTests
{
    // 未知 key 报 false；药水那种「有 key 但没固定 id」报 true + 0。两者分开，起手检查才能给出正确诊断。
    [Fact]
    public void UnknownKeysAndIdlessKeysAreDifferentFacts()
    {
        Assert.False(BardActionTable.TryGetBardActionId("no-such-action", out var unknown));
        Assert.Equal(0u, unknown);

        Assert.True(BardActionTable.TryGetBardActionId("potion", out var potion));
        Assert.Equal(0u, potion);
    }
}
