using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 「脱战动作」开关：默认关闭时，脱战且没有倒计时连 Pull 队列都不跑——选中敌对目标不会让 ACR 立刻出手。
// 打开后恢复旧的脱战预铺 / 自动开怪能力；倒计时始终是开怪信号，不受开关影响。
public sealed class OutOfCombatGateTests
{
    // 真机脱战时游戏明确报 InCombat=false；帧来源不覆写遭遇快照时是 Unknown，走不到这条 gate。
    private static readonly EncounterSnapshot OutOfCombat =
        new(false, null, null, 1, null, DutyState.None, 0, false, false, null, null);

    [Fact]
    public void OutOfCombatFramesDoNotRunThePullLaneByDefault()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new PullRotation();
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Empty(scheduler.Attempts);
        // 整条 Pull 链都不跑，而不是"跑了但被提交门挡回"。
        Assert.Equal(0, rotation.Calls);
    }

    [Fact]
    public void OutOfCombatActionsSwitchRunsThePullLane()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { AllowOutOfCombatActions = true }, null);
        var rotation = new PullRotation();
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(1, rotation.Calls);
    }

    [Fact]
    public void CountdownRunsTheResolverChainEvenWhenOutOfCombatActionsAreOff()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        // 倒计时是开怪信号：开关关着也照常进入 resolver 链（是否出手由倒计时窗口的 PrePull 规则决定）。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false),
            countdownMs: 13_000, nowMs: 100);

        Assert.True(rotation.Calls > 0);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void SchedulerWithoutSettingsKeepsTheOldOutOfCombatBehaviour()
    {
        // 纯夹具路径（不注入配置）没有用户开关可读，保持旧行为：脱战也能跑 Pull 队列。
        var scheduler = new CombatScheduler();
        var rotation = new PullRotation();
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Single(scheduler.Attempts);
    }

    private static void WithOutOfCombatFrame(Action<CombatFrame> callback, long nowMs = 100) =>
        new CombatFramePublisher(new Source([], nowMs, OutOfCombat), new TargetMemory(), eventCapacity: 16)
            .TryPublish(callback);

    // 只注册 Pull lane 的 rotation 替身：用来观察脱战时整条链是否被调用。
    private sealed class PullRotation() : TestRotation(Intent(10))
    {
        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
            [new("pull", ResolverLane.Pull)];
    }
}
