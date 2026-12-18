using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>优化 GCD 偏移使用的平滑帧间隔采样器：中位数、卡顿忽略与会话/区域复位。</summary>
public sealed class FrameIntervalSamplerTests
{
    [Fact]
    public void ReturnsMedianOfRecentValidIntervalsAndIgnoresHitches()
    {
        var sampler = new FrameIntervalSampler();

        Assert.Equal(0f, sampler.Observe(0, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(16, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(32, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(49, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(65, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(81, session: 1, territory: 10));

        // 单帧 200ms 卡顿超过 100ms 阈值，不进入样本，也不改变当前中位数。
        Assert.Equal(16f, sampler.Observe(281, session: 1, territory: 10));
        // 卡顿后的第一帧正常间隔重新从当前锚点算起。
        Assert.Equal(16f, sampler.Observe(297, session: 1, territory: 10));

        sampler.Reset();
        Assert.Equal(0f, sampler.Observe(313, session: 1, territory: 10));
    }

    [Fact]
    public void ResetsAnchorAndSamplesOnSessionTerritoryOrTimestampRegression()
    {
        var sampler = new FrameIntervalSampler();
        Assert.Equal(0f, sampler.Observe(0, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(16, session: 1, territory: 10));
        Assert.Equal(16f, sampler.Observe(32, session: 1, territory: 10));

        Assert.Equal(0f, sampler.Observe(48, session: 2, territory: 10));
        Assert.Equal(17f, sampler.Observe(65, session: 2, territory: 10));

        Assert.Equal(0f, sampler.Observe(81, session: 2, territory: 11));
        Assert.Equal(16f, sampler.Observe(97, session: 2, territory: 11));

        // 时间回退不累加样本，返回当前中位数，并把下一次采样锚点拉回当前时刻。
        Assert.Equal(16f, sampler.Observe(90, session: 2, territory: 11));
        Assert.Equal(16f, sampler.Observe(106, session: 2, territory: 11));
    }
}
