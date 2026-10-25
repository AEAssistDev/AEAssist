using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调度链上的时间只有一个来源：帧。
//
// 这条测试守的是"帧时钟与别的时间轴被混用"这一类回归。帧时间轴用的是插件级单调毫秒
// （插件启动后几千到几十万），而历史上同一段代码里还混过 `Environment.TickCount64`
// （自开机，五亿量级）。两者量级差三个数量级，混一次算出来的差值就是天文数字——
// 步骤超时要么永远不触发、要么立刻触发，而且单元测试测不出来，只有在游戏里跑久了才暴露。
public sealed class SchedulingClockTests
{
    [Fact]
    public void PlanStepBudgetStaysOnTheFrameClockAcrossPauseAndResume()
    {
        var harness = new HeadlessCombatHarness();
        var scheduler = new CombatScheduler(false);
        scheduler.RegisterPlans([PlanDefinition.Create("waiting", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new PlanStepDeclaration("wait")])
            .WithCallback((_, _) => PlanStepResult.Wait)]);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("waiting", "test")));

        var host = new HarnessExecutionHost();
        for (var index = 0; index < 5; index++)
        {
            harness.NowMs += 50;
            harness.Publish(frame => scheduler.ExecuteFrame(frame, harness.OpenState(), host, null, true, false));
        }

        // 暂停再恢复——这是整条链上唯一一处"在帧外"把时间交给调度状态的地方，
        // 也是最容易顺手取错时钟的地方。
        scheduler.SetPaused(true, scheduler.LastFrame.Header.SampledAtMs);
        harness.NowMs += 500;
        harness.Publish(frame => scheduler.ExecuteFrame(frame, harness.OpenState(), host, null, true, false));
        scheduler.SetPaused(false, scheduler.LastFrame.Header.SampledAtMs);

        var deadline = scheduler.ActivePlanSnapshot?.StepDeadlineMs;
        Assert.NotNull(deadline);
        // 步骤预算 1000ms，已经走过约 250ms，所以推算出来的用尽时刻就在当前帧时间之后不到 1 秒。
        // 如果基准被灌成了另一个时钟，这个数会落在五亿量级，直接越界。
        Assert.InRange(deadline!.Value, harness.NowMs, harness.NowMs + 1_000);
    }

    [Fact]
    public void FrameTimestampsStartNearZeroInsteadOfSystemUptime()
    {
        // 帧时钟的基准是插件启动，不是系统启动：日志和诊断里的 SampledAtMs 得是人能读的
        // 量级（启动后几秒 / 几分钟），不是九位数。这条把基准钉住，避免有人把它换回
        // Stopwatch.GetTimestamp() 或 Environment.TickCount64。
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 1_234;
        harness.Publish(frame => Assert.Equal(1_234, frame.Header.SampledAtMs));
    }
}
