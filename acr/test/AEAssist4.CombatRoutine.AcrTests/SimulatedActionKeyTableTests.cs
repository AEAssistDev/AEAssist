using AEAssist4.Simulation;
using Xunit;
// 环境那份技能表侧的动作 id 与 BardAI 包 catalog 声明的 id 是两份独立的声明，这条测试是它们之间唯一的网。
using BardActions = AEAssist.ACR.BardAI.Valuation.BardActions;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Tests;

// `SimulatedActionSpecs` 的 catalog key ↔ 动作 id 对照表（`TryGetBardActionId`）的完整性。
//
// 为什么值得单独一组断言：两份声明会漂——key 由 ACR 包的 catalog 给，id 在环境持有的技能表里，真机上它们是
// 同一行数据表的两列，模拟环境里没有那张表可查。漂了的后果是 `--combat-run` 的"被拒的提交里没有『未声明』
// 那一类"变成一句空话（那个动作永远打不出去，而失败消息只会说"GCD lane 一个动作都没成功提交过"）。
//
// 注意这里验不到什么：`--combat-run` 起手那条"选中的 rotation 声明了什么"检查（缺包 / 没选中 rotation /
// 两条 lane 都有条目）在 xUnit 里验不了——测试宿主的 `RotationManager.AcrRootDirectory` 落在测试输出目录，
// 那里没有 `Output/<配置>/ACR/`，所以根本没有 rotation 被加载（同一条限制也让
// `SimulatorBardScenarioTests` 只敢用 `BardScenarioController` 自己的世界读数）。那一条归模拟器进程：
// `CombatRunCheck.RequirePreconditions` 会在起手当场抛，退出码非零。
public class SimulatedActionKeyTableTests
{
    // 未知 key 报"没有这条 key"，而药水那种"有 key 但没固定 id"报的是另一件事（`true` + 0）。
    // 两者分开是起手检查能给出正确诊断的前提：把前者写成后者，消息会说"key 表漏了这条"而真相是
    // "这类动作本来就不该在这张表里"。
    [Fact]
    public void UnknownKeysAndIdlessKeysAreDifferentFacts()
    {
        Assert.False(BardActionTable.TryGetBardActionId("no-such-action", out var unknown));
        Assert.Equal(0u, unknown);

        Assert.True(BardActionTable.TryGetBardActionId("potion", out var potion));
        Assert.Equal(0u, potion);
    }
}

