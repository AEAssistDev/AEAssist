using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// M1：暂停是**线性化**的——只关"这一帧的新提交"，不撤销已经在途/已确认的账。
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
}
