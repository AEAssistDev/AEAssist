using AEAssist4.Simulation;
using Xunit;
// 环境那份技能表侧的动作 id 与 BardAI 包 catalog 声明的 id 是**两份独立的声明**，这条测试是它们之间唯一的网。
using BardActions = AEAssist.ACR.BardAI.Valuation.BardActions;

namespace AEAssist4.CombatRoutine.Tests;

// `SimulatedActionSpecs` 的 catalog key ↔ 动作 id 对照表（`TryGetBardActionId`）的完整性。
//
// 为什么值得单独一组断言：两份声明会漂——key 由 ACR 包的 catalog 给，id 在环境持有的技能表里，真机上它们是
// 同一行数据表的两列，模拟环境里没有那张表可查。漂了的后果是 `--combat-run` 的"被拒的提交里没有『未声明』
// 那一类"变成一句空话（那个动作永远打不出去，而失败消息只会说"GCD lane 一个动作都没成功提交过"）。
//
// **注意这里验不到什么**：`--combat-run` 起手那条"选中的 rotation 声明了什么"检查（缺包 / 没选中 rotation /
// 两条 lane 都有条目）**在 xUnit 里验不了**——测试宿主的 `RotationManager.AcrRootDirectory` 落在测试输出目录，
// 那里没有 `Output/ACR/`，所以根本没有 rotation 被加载（同一条限制也让
// `SimulatorBardScenarioTests` 只敢用 `BardScenarioController` 自己的世界读数）。那一条归模拟器进程：
// `CombatRunCheck.RequirePreconditions` 会在起手当场抛，退出码非零。
public class SimulatedActionKeyTableTests
{
    // 对照表必须与 AI 包 catalog 逐条对上：key 一字不差、id 是同一个数。
    //
    // **比的是 `ActionId`（技能表的键，提交时真正发出去的那个），不是 `CanonicalId`**：`burst-shot` 的
    // 规范 id 是 16495（它自己），而 `heavy-shot` 的规范 id 是 97、在 90 级解析成 16495——两条 key
    // 各指向表里**自己那一行**。拿规范 id 去比会把 `heavy-shot` 那一行比成 16495。
    [Fact]
    public void TheKeyTableMatchesTheAiCatalog()
    {
        foreach (var entry in BardActions.Entries)
        {
            // 药水：`CanonicalId` 声明成 0（物品 id 由宿主按用户配置解析），key 表里它的值是 null。
            var isPotion = entry.Kind is AEAssist4.CombatRoutine.Contracts.ActionKind.Potion;
            Assert.True(SimulatedActionSpecs.TryGetBardActionId(entry.Key.Value, out var actionId),
                $"catalog 的 key '{entry.Key.Value}' 不在 key 表里。");
            if (isPotion)
            {
                Assert.Equal(0u, actionId);
                continue;
            }

            Assert.NotEqual(0u, actionId);
            // 那一行必须真的在表里，且**它自己的 id** 就是这张表给的那个数。
            Assert.True(SimulatedActionSpecs.BardDefaults.Any(spec => spec.ActionId == actionId),
                $"key '{entry.Key.Value}' 对到 {actionId}，但表里没有这一行。");
        }
    }

    // 反方向：AI 包 catalog 里的每个 key 都该在这张表里——**这一条与上面那条是同一次对称检查的两半**
    //（上面问"表里的 id 对不对"，这里问"有没有漏 key"），合起来才是"两份声明没有漂"。
    //
    // 断的是**覆盖**而不是相等：技能表是环境那一份、按 1-100 的替换链声明，条目比单个包的 catalog 多
    //（低级形态 heavy-shot / straight-shot / windbite 等只有表里有；包只声明 100 级形态），所以"表比
    // catalog 多"是设计。真正会漂的是**漏 key**——那一条由上面那条逐条遍历兜住，这里补上"数目不会
    // 少于 catalog"这层下界，免得某次清理把表删到只剩半张还照样绿。
    [Fact]
    public void TheKeyTableCoversEveryCatalogEntry()
    {
        Assert.True(SimulatedActionSpecs.BardActionKeyCount >= BardActions.Entries.Length,
            $"key 表只注册了 {SimulatedActionSpecs.BardActionKeyCount} 条，少于 catalog 的 {BardActions.Entries.Length} 条。");
        Assert.All(BardActions.Entries, entry =>
            Assert.True(SimulatedActionSpecs.TryGetBardActionId(entry.Key.Value, out _),
                $"catalog 的 key '{entry.Key.Value}' 不在 key 表里。"));
    }

    // 未知 key 报"没有这条 key"，而**药水那种"有 key 但没固定 id"报的是另一件事**（`true` + 0）。
    // 两者分开是起手检查能给出正确诊断的前提：把前者写成后者，消息会说"key 表漏了这条"而真相是
    // "这类动作本来就不该在这张表里"。
    [Fact]
    public void UnknownKeysAndIdlessKeysAreDifferentFacts()
    {
        Assert.False(SimulatedActionSpecs.TryGetBardActionId("no-such-action", out var unknown));
        Assert.Equal(0u, unknown);

        Assert.True(SimulatedActionSpecs.TryGetBardActionId("potion", out var potion));
        Assert.Equal(0u, potion);
    }
}

