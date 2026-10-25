using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// GcdCycleTracker：GCD 周期经推算结束点绕回检测校准真实 GCD 边界。
public sealed class GcdCycleTrackerTests
{
    [Fact]
    public void FirstObservationDoesNotIncrement()
    {
        var tracker = new GcdCycleTracker();
        Assert.Equal(0, tracker.Advance(1_000, 2_000, 2_500));
        Assert.Equal(0, tracker.Cycle);
    }

    [Fact]
    public void NaturalGcdAdvanceIncrementsExactlyOnce()
    {
        var tracker = new GcdCycleTracker();
        tracker.Advance(1_000, 2_500, 2_500);
        // 下一周期：推算结束点前移约一个 GCD 时长。
        Assert.Equal(1, tracker.Advance(3_480, 2_480, 2_500));
        Assert.Equal(2, tracker.Advance(5_960, 2_480, 2_500));
    }

    [Fact]
    public void SameCycleDriftDoesNotIncrement()
    {
        var tracker = new GcdCycleTracker();
        tracker.Advance(1_000, 2_500, 2_500);
        // 同一 GCD 内的常规流逝：结束点不变，不换周期。
        Assert.Equal(0, tracker.Advance(1_500, 2_000, 2_500));
        // 结束点小幅回退（采样误差）同样不换周期。
        Assert.Equal(0, tracker.Advance(1_600, 1_880, 2_500));
        // 当前 GCD 的窗口尾段（归零前）不换周期。
        Assert.Equal(0, tracker.Advance(3_380, 20, 2_500));
    }

    [Fact]
    public void GcdResetToZeroThenRestartIncrementsOnce()
    {
        var tracker = new GcdCycleTracker();
        tracker.Advance(1_000, 2_500, 2_500);
        // GCD 归零（战斗结束/停手）：周期不变，跟踪点收到当前时刻。
        Assert.Equal(0, tracker.Advance(4_000, 0, 2_500));
        Assert.Equal(0, tracker.Advance(5_000, 0, 0));
        // 重新起手：恰好 +1。
        Assert.Equal(1, tracker.Advance(6_000, 2_500, 2_500));
    }

    [Fact]
    public void ZeroDurationTreatedAsNoGcd()
    {
        var tracker = new GcdCycleTracker();
        tracker.Advance(1_000, 2_500, 2_500);
        Assert.Equal(0, tracker.Advance(1_100, 0, 0));
        // 之后正常 GCD 仍绕回（跟踪点已前移到当前时刻）。
        Assert.Equal(1, tracker.Advance(1_200, 2_500, 2_500));
    }
}
