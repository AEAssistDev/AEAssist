using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 时间口径（<c>docs/contracts/planner-v1.md</c> "时间与时钟"）：毫秒、<see cref="long"/>、
/// 区间半开、未知与 0 严格区分。
///
/// <para>
/// 这些断言看着琐碎，但每一条都对应一种会静默出错的写法：把未知当 0、把相邻区间算成相交、
/// 允许零步推进（那会让等待退化成毫秒穷举）。所以每条都成对写"该成立的"与"该抛的"。
/// </para>
/// </summary>
public sealed class PlannerTimeTests
{
    /// <summary>未知哨兵不等于 0：0 毫秒是真实事实（"刚好到期"），未知不是。</summary>
    [Fact]
    public void UnknownMsIsDistinctFromZero()
    {
        Assert.NotEqual(0L, PlannerClock.UnknownMs);
        Assert.False(PlannerClock.IsKnown(PlannerClock.UnknownMs));
        Assert.True(PlannerClock.IsKnown(0));
    }

    /// <summary>零步推进必须抛：内核不做"时间不动的推进"，否则事件驱动会原地打转。</summary>
    [Fact]
    public void ZeroAdvanceIsRejected()
    {
        Assert.Equal(500, PlannerClock.RequireAdvance(500));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerClock.RequireAdvance(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerClock.RequireAdvance(-1));
    }

    /// <summary>在未知时刻上推进必须抛，而不是算出一个数字。</summary>
    [Fact]
    public void AdvancingUnknownInstantThrows()
    {
        Assert.Equal(1_500, PlannerClock.Advance(1_000, 500));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerClock.Advance(PlannerClock.UnknownMs, 500));
    }

    /// <summary>剩余量：未到期给差值，已到期给 0（不给负数——负的剩余量会让"还差多久"变成"超了多久"）。</summary>
    [Fact]
    public void RemainingClampsAtZero()
    {
        Assert.Equal(300, PlannerClock.Remaining(1_000, 700));
        Assert.Equal(0, PlannerClock.Remaining(1_000, 1_000));
        Assert.Equal(0, PlannerClock.Remaining(1_000, 1_300));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerClock.Remaining(PlannerClock.UnknownMs, 0));
    }

    /// <summary>到期判定含"恰好等于"：半开区间 <c>[start, end)</c> 里 <c>end</c> 已经到期。</summary>
    [Fact]
    public void ElapsedIncludesExactInstant()
    {
        Assert.True(PlannerClock.HasElapsed(1_000, 1_000));
        Assert.False(PlannerClock.HasElapsed(1_000, 999));
        Assert.False(PlannerClock.HasElapsed(PlannerClock.UnknownMs, 10_000));
    }

    /// <summary>半开区间：相邻不算相交。这条错了会让两个首尾相接的窗口把边界算两次。</summary>
    [Fact]
    public void HalfOpenIntervalsDoNotTouchAtBoundary()
    {
        Assert.True(PlannerClock.IsWithin(5_000, 5_000, 25_000));
        Assert.False(PlannerClock.IsWithin(25_000, 5_000, 25_000));

        Assert.False(PlannerClock.Overlaps(0, 100, 100, 200));
        Assert.True(PlannerClock.Overlaps(0, 101, 100, 200));
    }

    /// <summary>覆盖判定：相等算覆盖，两端各偏一毫秒就不算。</summary>
    [Fact]
    public void CoversRequiresFullContainment()
    {
        Assert.True(PlannerClock.Covers(0, 100, 0, 100));
        Assert.True(PlannerClock.Covers(0, 100, 10, 90));
        Assert.False(PlannerClock.Covers(0, 100, -1, 90));
        Assert.False(PlannerClock.Covers(0, 100, 10, 101));
    }

    /// <summary>视界夹取与到达判定：到视界即终止，越过视界一律按视界处理。</summary>
    [Fact]
    public void HorizonClampsAndTerminates()
    {
        Assert.Equal(30_000, PlannerClock.ClampToHorizon(45_000, 30_000));
        Assert.Equal(20_000, PlannerClock.ClampToHorizon(20_000, 30_000));
        Assert.True(PlannerClock.IsHorizonReached(30_000, 30_000));
        Assert.False(PlannerClock.IsHorizonReached(29_999, 30_000));
    }
}
