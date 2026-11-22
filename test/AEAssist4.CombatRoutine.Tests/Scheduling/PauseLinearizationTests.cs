using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// M1：暂停是线性化的——只关"这一帧的新提交"，不撤销已经在途/已确认的账。
// 世界的 application（伤害/状态/复唱）在 `TryUseAction` 那一刻就落地了，暂停不碰世界；
// 这里钉调度器这一侧：暂停帧里 `host.Request` 一次都不许发生。
public class PauseLinearizationTests
{
    [Fact]
    public void APausedFrameSubmitsNothing()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new TestRotation(Intent(10));

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), nowMs: 100);
        Assert.Equal(1, host.Requests);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, true), nowMs: 200);
        Assert.Equal(1, host.Requests); // 暂停帧没有第二次请求

        // 那一发仍在途：暂停只关"新提交"，不取消/超时已有 attempt。
        var entries = scheduler.LastFrame.ExecutionHistory.Entries.ToArray();
        Assert.Contains(entries, entry => entry.State == ExecutionHistoryState.Submitted);
    }

    [Fact]
    public void ResumingSubmitsAgain()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new TestRotation(Intent(10));

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, true), nowMs: 100);
        Assert.Equal(0, host.Requests);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), nowMs: 200);
        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public void StopCastingStatusMustBeOnTheLocalPlayerAndStillPresent()
    {
        var ids = new HashSet<uint> { 639, 960 };
        WithFrame(frame =>
        {
            var player = frame.Player.ObjectId;
            StatusSnapshot[] statuses = [new(player + 1, 639, null, 500, null), new(player, 639, null, 0, null), new(player, 960, null, null, null)];

            Assert.Null(CombatRoutineService.FindNoCastingStatus(frame with { Statuses = statuses }, null));
            Assert.Equal(639u, CombatRoutineService.FindNoCastingStatus(frame with { Statuses = statuses }, ids));
            Assert.Equal(960u, CombatRoutineService.FindNoCastingStatus(frame with { Statuses = statuses.AsMemory(2) }, ids));
            Assert.Null(CombatRoutineService.FindNoCastingStatus(frame with { Statuses = statuses.AsMemory(0, 1) }, ids));
        });
    }

    [Theory]
    [InlineData(ActionLane.Gcd)]
    [InlineData(ActionLane.Ogcd)]
    public void StatusSuppressionClosesBothLanesAndPreservesManualPause(ActionLane lane)
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var gcd = lane == ActionLane.Gcd ? 0 : 1_000;
        scheduler.RequestUtility(Intent(10, lane));

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd) with { ActionsSuppressed = true }, host, null, true, false), nowMs: 100);
        Assert.False(scheduler.LastWindow.CanSubmitGcd);
        Assert.False(scheduler.LastWindow.CanSubmitOgcd);
        Assert.Equal(0, host.Requests);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd), host, null, true, true), nowMs: 200);
        Assert.Equal(0, host.Requests);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(300, gcd), host, null, true, false), nowMs: 300);
        Assert.Equal(1, host.Requests);
    }
}
