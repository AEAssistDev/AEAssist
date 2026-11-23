using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Framework.MemApi;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 重放跑道的施放时刻：<c>AcceptedCasts</c> 必须报<b>世界真的放行</b>那一拍，不是提交决策那一拍。
///
/// <para>
/// 世界的动作队列允许提前 <c>CombatScheduler.ActionQueueWindowMs</c>（500ms）收下一次提交并当场回
/// <c>Success</c>（此时 <c>ActionRequests</c> 不增），真正出手要等复唱转好。旧实现是拿
/// <c>ActionRequests</c> 的增量去反推"最后 N 条决策"，于是这一发被记在决策时刻上（最多早 500ms），
/// 而且被拒的提交会被张冠李戴成成功。窗沿是从这批时刻推出来的，所以整段窗都会跟着漂。
/// </para>
/// <para>
/// 这里先用世界自己的时钟造一次"提前入队、延后放行"，再断言账把这一发算进窗内——
/// 换成决策时刻它会掉到窗外的 <c>spentOutside</c> 里。两个方向都钉住。
/// </para>
/// </summary>
public class RoutineHostCastTimingTests
{
    // 碎心箭：3 层充能、单层复唱 15 秒——可以先把充能打空，再在"快转好"的那一拍提前入队。
    private const uint HeartbreakGameId = 36_975u;

    // 开窗用的团辅 id（账认 101/118/25785 三个）。窗表这一段是纯函数，
    // 开窗推导本身由 `Windows_*` 用例覆盖，这里只借它把一根窗沿摆到决策与放行之间。
    private const uint BattleVoiceGameId = 118u;

    private const ulong TargetObjectId = TrainingWorld.MainTargetObjectId;

    static RoutineHostCastTimingTests()
    {
        TrainingWorld.Configure(allowResearch: true);
    }

    [Fact]
    public void AcceptedCasts_ReportTheReleaseTimeOfAQueuedCast_NotTheSubmitTime()
    {
        var world = TrainingWorld.Create(pullReady: true);
        var host = new RoutineHost(world);
        var target = ResolvedActionTarget.ForObjectId(TargetObjectId);

        // 打空三层充能：每一发都是立即出手，actionRequests 逐发上涨（步长留够动画锁）。
        for (var index = 0; index < 3; index++)
        {
            Assert.True(world.TryUseAction(HeartbreakGameId, MemApiActionKind.Action, target).Succeeded);
            Assert.Equal(index + 1, world.ActionRequests);
            world.Advance(1_000);
        }

        // 复唱还差一点点的那一拍提交：世界收下并回 Success，但还没出手。
        var decidedAtMs = -1L;
        while (decidedAtMs < 0)
        {
            world.Advance(50);
            if (world.TryUseAction(HeartbreakGameId, MemApiActionKind.Action, target).Succeeded)
            {
                Assert.Equal(3, world.ActionRequests);
                decidedAtMs = world.MonotonicTimeMs;
            }
        }

        // 放行：世界的时钟走到复唱转好的那一刻。
        world.Advance(500);
        Assert.Equal(4, world.UseLog.Count);
        Assert.Equal(4, world.ActionRequests);

        var firedAtMs = world.UseLog[^1].AtMs;
        Assert.Equal(HeartbreakGameId, world.UseLog[^1].ActionId);
        Assert.True(firedAtMs > decidedAtMs, "the world must release the queued cast after the submit");
        Assert.Equal(world.LastQueuedFiredAtMs, firedAtMs);

        // 读数：世界自己记的出手时刻，逐位透传到账里。
        var casts = host.AcceptedCasts;
        Assert.Equal(world.UseLog.Count, casts.Count);
        Assert.Equal(firedAtMs, casts[^1].AtMs);
        Assert.Equal(HeartbreakGameId, casts[^1].GameId);

        // 这一发只出现一次，而且只在放行时刻那一拍：决策时刻不在日志里。
        Assert.DoesNotContain(casts, cast => cast.AtMs == decidedAtMs && cast.GameId == HeartbreakGameId);
        Assert.Equal(1, casts.Count(cast => cast.AtMs == firedAtMs && cast.GameId == HeartbreakGameId));

        // 决策日志是空的（这条用例没走策略）：读数只可能来自世界，不可能来自决策。
        Assert.Empty(host.DecisionLog);

        // 把一根窗沿摆在决策与放行之间：窗 [窗头, 窗头+20 秒)。
        var windowOpenMs = decidedAtMs + 250;
        var samples = new[]
        {
            Sample(0),
            Sample(windowOpenMs),
            Sample(firedAtMs),
            Sample(windowOpenMs + 20_000),
        };
        var opened = casts
            .Append((AtMs: windowOpenMs, GameId: BattleVoiceGameId))
            .OrderBy(cast => cast.AtMs)
            .ToArray();

        var window = Assert.Single(WindowInventoryLedger.From(samples, opened, windowOpenMs + 20_000).Windows);
        Assert.Equal(windowOpenMs, window.StartMs);

        var row = window.RowOf("heartbreak-shot");
        Assert.Equal(1, row.UsedInside);
        Assert.Equal(3, row.SpentOutside);

        // 换成决策时刻：同一发掉到窗外，窗内变 0。这正是旧读数的偏差形状。
        var withDecisionTimes = opened
            .Select(cast => cast.GameId == HeartbreakGameId && cast.AtMs == firedAtMs
                ? (AtMs: decidedAtMs, GameId: cast.GameId)
                : cast)
            .OrderBy(cast => cast.AtMs)
            .ToArray();
        var drifted = WindowInventoryLedger.From(samples, withDecisionTimes, windowOpenMs + 20_000)
            .Windows
            .Single()
            .RowOf("heartbreak-shot");
        Assert.Equal(0, drifted.UsedInside);
        Assert.Equal(4, drifted.SpentOutside);
    }

    private static InventorySample Sample(long atMs) => new(atMs, 0, 0, 0, 0, 3, 0, 0, 0);
}
