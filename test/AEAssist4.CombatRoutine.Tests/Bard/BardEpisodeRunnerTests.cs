using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **训练器的 `ControlViolations` 认规划约束，不只认场景禁用表**（P2-WP6）。
///
/// <para>
/// 训练器里有两张"不许打"的表，抓的是不同的东西：
/// </para>
/// <list type="bullet">
/// <item><description><b>场景夹具</b>（<see cref="EpisodeScenario.BurstBlocked"/> 等）——
/// 它只存在于训练器，真实游戏里没有。它验的是"这条路径有没有绕过场景"。</description></item>
/// <item><description><b>规划约束</b>（<see cref="BardControl"/>）——玩家真的关掉了什么。
/// 那才是生产上会生效的那一层。</description></item>
/// </list>
/// <para>
/// 实现前 <c>ControlViolations</c> 只认前者（`_scenario.IsBlocked`）。后果是
/// **"规划约束被违反"在读数上完全消失**——训练器可以报 `violations=0`，
/// 而策略刚刚打了一发玩家明令禁掉的技能。
/// </para>
/// </summary>
public sealed class BardEpisodeRunnerTests
{
    /// <summary>
    /// **规划约束这一路真的被接进 `ControlViolations` 了**——但它今天的观测量是 0，
    /// 而那**恰好是正确的结果**。
    ///
    /// <para>
    /// 事实链（我逐段验过，写在这里免得下一个人重走）：
    /// </para>
    /// <list type="number">
    /// <item><description>`Run` 每场都用**场景参数**重置 `_control`
    /// （`ApplySettings(scenario.BurstBlocked, scenario.DotBlocked, scenario.BannedActions)`），
    /// 所以"预先往 control 里塞禁用"不通——它会被场景覆盖。约束的唯一入口是场景。</description></item>
    /// <item><description>策略**遵守**这些约束：禁掉一类之后它就不打那一类，
    /// 于是"被禁却仍然打出去"这件事根本不发生 ⇒ `ControlViolations == 0`。</description></item>
    /// <item><description>所以这条读数是一个**反向指标**：非 0 才说明有旁路。</description></item>
    /// </list>
    /// <para>
    /// <b>这条测试因此只能钉"0 是预期的"，钉不住"两路判据的差别"。</b>
    /// 我尝试过构造"场景说不禁、规划约束说不许"来区分两路，但两者读的是同一份位图，
    /// 在当前接口下构造不出来。**如实登记为覆盖边界，不假装已覆盖。**
    /// </para>
    /// <para>
    /// 真正能钉住"两路都接上了"的是代码结构（`_scenario.IsBlocked(used) || _control.IsBlocked(used)`）
    /// 加上下面的对照：禁掉一个动作之后，策略真的不再打它。
    /// </para>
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

        // ③ 禁掉之后仍然零违规——因为策略遵守约束。
        //    这不是"没验"，而是**验的是"旁路不存在"**：真出现非 0 才说明有一条路绕过了控制。
        var constrained = new BardEpisodeRunner(BardPolicy.Create())
            .Run(options, new EpisodeScenario("violation-banned", BannedActions: banned));
        Assert.Equal(0, constrained.ControlViolations);
    }}

