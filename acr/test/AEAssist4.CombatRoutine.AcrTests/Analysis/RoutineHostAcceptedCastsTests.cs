using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 重放跑道的施放来源：<c>AcceptedCasts</c> 必须只数<b>世界真的提交了</b>的动作。
///
/// <para>
/// 之前重放跑道的窗读 <c>DecisionLog</c>——那是提交决策，包含 weave 拒收 / 未就绪 /
/// 目标不可打，于是一个没打出去的团辅决策也能开出一个窗（实测 reference#1 的碎心箭读成 52 发，
/// 真施放量级是 49）。这条用例钉住新读数的两个方向：成功的逐 id 数量与世界自己的账逐位相等；
/// 成功数不超过决策数（被拒的也在决策日志里）。
/// </para>
/// </summary>
public class RoutineHostAcceptedCastsTests
{
    [Fact]
    public void AcceptedCasts_MatchTheWorldsOwnActionCounts()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();

        RoutineHost? host = null;
        var reading = ScenarioRunner.Run(parse, "synthetic", inspect: captured => host = captured);

        Assert.Null(reading.Error);
        Assert.NotNull(host);
        Assert.NotEmpty(host!.DecisionLog);
        Assert.NotEmpty(host.AcceptedCasts);

        // 每一发成功施放都真的记进了世界：按游戏 id 数要逐位相等。
        var acceptedById = host.AcceptedCasts
            .GroupBy(cast => cast.GameId)
            .ToDictionary(group => group.Key, group => group.Count());
        foreach (var (gameId, count) in acceptedById)
            Assert.Equal(host.World.UsedActionCount(gameId), count);

        // 被拒的决策也在 DecisionLog 里，所以成功施放不可能比决策多。
        Assert.True(host.AcceptedCasts.Count <= host.DecisionLog.Count);
    }
}
