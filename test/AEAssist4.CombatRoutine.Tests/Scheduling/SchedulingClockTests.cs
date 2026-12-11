using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调度链时间统一使用插件级单调帧时钟，禁止混用系统开机时钟（如 `Environment.TickCount64` / `Stopwatch.GetTimestamp()`）。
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
        // 帧时钟基准为插件启动而非系统启动（读取值在秒/分钟量级，不回退为九位数开机毫秒）。
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 1_234;
        harness.Publish(frame => Assert.Equal(1_234, frame.Header.SampledAtMs));
    }
}
