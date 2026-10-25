using AEAssist4.CombatRoutine;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 倒计时归零后的"开怪窗口"。
//
// resolver 在 `InCombat == false` 时被宿主的战斗相关性 gate 关着，而倒计时归零到第一发动作落地
// 之间游戏仍然报"不在战斗"（2026-10-18 真机日志：`countdown=-`、`inCombat=0`、`attempts=+0`）。
// 于是任何**没有脚本化 opener** 的 ACR（如 AI 诗人包）在倒计时结束后一发都不出手——
// "倒计时结束时也不工作"。
//
// 这组用例钉的是"倒计时自己就是开怪信号"：不需要任何 plan，归零后 resolver 必须出得了手；
// 而中途取消的倒计时不许把它变成一个"随手开怪"的开关。四条各管一个输入形状：
// 归一帧、最后一秒被跳过的消失、中途取消、以及窗口有界。
public sealed class PullWindowTests
{
    [Fact]
    public void CountdownEndLetsTheResolverLaneOpenWithoutAnyOpenerPlan()
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        // 倒计时还有 13 秒：战斗外，resolver 不许出手（否则整个倒计时都在乱打）。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 13_000, nowMs: 100);
        Assert.Empty(scheduler.Attempts);

        // 归零那一帧：**没有任何 plan**，resolver 必须出得了手——那就是开怪的那一发。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_000), host, rotation, true, false), countdownMs: 0, nowMs: 1_000);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void CountdownDisappearingInItsLastSecondAlsoOpensTheWindow()
    {
        // 60fps 下最后一秒常被帧间隔整个跳过：读到 1.4 秒，下一帧就直接没有倒计时了（真机读到 349ms）。
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 1_400, nowMs: 100);
        Assert.Empty(scheduler.Attempts);

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), countdownMs: null, nowMs: 200);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void ACancelledCountdownDoesNotOpenThePullWindow()
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        // 8 秒时取消：这不是"马上开打"，而是一把不拉了。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 8_000, nowMs: 100);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), countdownMs: null, nowMs: 200);
        Assert.Empty(scheduler.Attempts);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(300), host, rotation, true, false), countdownMs: null, nowMs: 300);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void TheWindowClosesOnItsOwnWhenCombatNeverStarts()
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 0, nowMs: 100);
        Assert.Single(scheduler.Attempts);

        // 窗口是 3 秒：拉怪失败（没选中/不在射程）时 ACR 必须回到"战斗外不出手"，
        // 而不是从此永远每帧往外扔动作。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(3_200), host, rotation, true, false), countdownMs: null, nowMs: 3_200);
        Assert.Single(scheduler.Attempts);
    }
}
