using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器把 `LastFrame` 与 `ExecutionHostState` 暴露给调试投影：读到的是这一帧的值。
//
// 调试投影要回答"宿主此刻看到了什么"，而这两样只活在调度器内部：`ExecutionHostState` 是
// `RunFrame` 的局部变量、`CombatFrame` 只躺在 `CombatScheduler.LastFrame`（私有给包侧视图用）。
// 这条把"它们能被读到、且就是这一帧的值"钉住。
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
