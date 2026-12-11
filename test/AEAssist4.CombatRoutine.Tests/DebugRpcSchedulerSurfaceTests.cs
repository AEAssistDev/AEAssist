using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器调试投影面测试：验证向投影暴露的 `LastFrame` 与 `ExecutionHostState` 为当前帧真实值。
public sealed class DebugRpcSchedulerSurfaceTests
{
    [Fact]
    public void TheSchedulerKeepsTheLastFrameAndHostState()
    {
        var harness = new HeadlessCombatHarness();
        var scheduler = new CombatScheduler();
        harness.NowMs = 4242;
        var state = harness.OpenState() with { GcdRemainingMs = 1234, GcdDurationMs = 2500 };

        harness.Execute(scheduler, new HarnessExecutionHost(), state: state);

        Assert.Equal(1234, scheduler.LastHostState.GcdRemainingMs);
        Assert.Equal(2500, scheduler.LastHostState.GcdDurationMs);
        Assert.Equal(4242, scheduler.LastHostState.NowMs);
        Assert.Equal(4242, scheduler.LastFrame.Header.SampledAtMs);
    }
}
