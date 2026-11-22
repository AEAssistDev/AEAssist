using Xunit;

namespace AEAssist4.CombatRoutine.Tests.DeathRecovery;

/// <summary>
/// `dotDowntimeMs` 的口径：活着、目标可选中、但两条 DoT 没有同时挂着的那几帧才算停摆。
/// 死亡窗与不可选中窗是场景强制的，不算策略漏刷新；这里把四个事实的真值表钉住。
/// </summary>
public sealed class DeathRecoveryDotDowntimeTests
{
    [Fact]
    public void OnlyAliveTargetableFramesWithAMissingDotCount()
    {
        DotDowntimeFrame[] frames =
        [
            // 活着、可选中、缺一条：算。
            new(DtMs: 500, PlayerAlive: true, TargetSelectable: true, CausticUp: true, StormUp: false),
            // 两条都在：不算。
            new(DtMs: 500, PlayerAlive: true, TargetSelectable: true, CausticUp: true, StormUp: true),
            // 死了：不算（死亡窗里世界会清状态，掉 DoT 是场景强制的）。
            new(DtMs: 1_000, PlayerAlive: false, TargetSelectable: true, CausticUp: false, StormUp: false),
            // 目标不可选中：不算（没得打，不是漏刷新）。
            new(DtMs: 1_000, PlayerAlive: true, TargetSelectable: false, CausticUp: false, StormUp: false),
            // 两条都缺、活着且可选中：算。
            new(DtMs: 250, PlayerAlive: true, TargetSelectable: true, CausticUp: false, StormUp: false),
        ];

        Assert.Equal(750, DeathRecoveryDotDowntime.Compute(frames));
    }

    [Fact]
    public void BothDotsUpNeverCounts()
    {
        var frame = new DotDowntimeFrame(10_000, PlayerAlive: true, TargetSelectable: true, CausticUp: true, StormUp: true);
        Assert.False(DeathRecoveryDotDowntime.Counts(frame));
        Assert.Equal(0, DeathRecoveryDotDowntime.Accumulate(0, frame));
    }

    [Fact]
    public void NegativeFrameLengthDoesNotShrinkTheReading()
    {
        var frame = new DotDowntimeFrame(DtMs: -200, PlayerAlive: true, TargetSelectable: true, CausticUp: false, StormUp: true);
        Assert.Equal(400, DeathRecoveryDotDowntime.Accumulate(400, frame));
    }

    [Fact]
    public void ComputeIsTheSumOfAccumulate()
    {
        DotDowntimeFrame[] frames =
        [
            new(1_200, true, true, false, false),
            new(300, true, true, true, false),
            new(2_000, false, false, false, false),
        ];
        var accumulated = 0L;
        foreach (var frame in frames)
            accumulated = DeathRecoveryDotDowntime.Accumulate(accumulated, in frame);

        Assert.Equal(1_500, accumulated);
        Assert.Equal(accumulated, DeathRecoveryDotDowntime.Compute(frames));
    }
}
