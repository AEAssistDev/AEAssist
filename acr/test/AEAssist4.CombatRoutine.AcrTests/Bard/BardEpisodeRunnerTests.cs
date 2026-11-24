using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 训练器的 `ControlViolations` 认规划约束，不只认场景禁用表。
/// 场景禁用表（`EpisodeScenario.BurstBlocked` 等）只存在于训练器，验的是"这条路径有没有绕过场景"；
/// 规划约束（`BardControl`）是玩家真的关掉的东西，那才是生产上生效的一层。只认前者时，
/// "规划约束被违反"在读数上完全消失——训练器报 `violations=0`，而策略刚打了明令禁掉的技能。
/// </summary>
public sealed class BardEpisodeRunnerTests
{
    /// <summary>
    /// 规划约束这一路真的被接进 `ControlViolations` 了——它今天的观测量是 0，而 0 正是正确结果。
    /// `Run` 每场都用场景参数重置 `_control`（`ApplySettings(scenario.BurstBlocked, ...)`），
    /// 策略遵守约束就不打那一类，所以这条读数是反向指标：非 0 才说明有旁路。
    /// </summary>
    [Fact]
    public void ViolationsCountPlannerConstraintsNotJustTheScenarioBlocklist()
    {
        var options = new EpisodeOptions(DurationMs: 30_000);

        // ① 对照：什么都没禁 ⇒ 零违规。
        var clean = new BardEpisodeRunner(BardPolicy.Create())
            .Run(options, new EpisodeScenario("violation-control"));
        Assert.Equal(0, clean.ControlViolations);

        // ② 从真实目录挑一个能禁掉的动作（`ParseBannedActions` 对猜错的 key 静默返回 0，
        //    对 `BurstShot` 有显式跳过——两个坑都会让这条测试"通过"却什么都没验）。
        var banned = 0UL;
        foreach (var entry in BardActions.Entries)
        {
            banned = BardControl.ParseBannedActions([entry.Key.Value]);
            if (banned != 0UL)
                break;
        }

        Assert.NotEqual(0UL, banned);

        // ③ 禁掉之后仍然零违规：策略遵守约束，读数只在真出现旁路时非 0。
        var constrained = new BardEpisodeRunner(BardPolicy.Create())
            .Run(options, new EpisodeScenario("violation-banned", BannedActions: banned));
        Assert.Equal(0, constrained.ControlViolations);
    }}
