using AEAssist4.Framework.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 亚帧读数的两条判据：它必须真的比毫秒细，且换算不能溢出。
//
// 为什么值得单独一个文件：`ElapsedMicroseconds` 是"帧内搜索预算"这一整条链的地基。
// 如果它退化成 `ElapsedMilliseconds * 1_000`（一个看起来等价、写起来更短的实现），
// 一帧几毫秒的预算就只剩三个可区分的档，规划器的 deadline 搜索会在帧边界上跳档——
// 而那件事没有任何别的测试会红。
public sealed class ClockPrecisionTests
{
    // 连续读 1000 次必须出现至少两个不同的值。
    //
    // 这条恰好否证"用毫秒乘一千"的实现：那样每次读都是 1ms 的整数倍，而 1000 次紧邻的读
    // 几乎不可能跨过一次毫秒边界——它会稳定地给出同一个数。
    [Fact]
    public void ConsecutiveReadsAdvanceFinerThanAMillisecond()
    {
        IClock clock = new Clock();
        var first = clock.ElapsedMicroseconds;
        var distinct = 1;
        for (var index = 0; index < 1_000 && distinct == 1; index++)
        {
            if (clock.ElapsedMicroseconds != first) distinct++;
        }

        Assert.True(
            distinct > 1,
            "1000 consecutive reads of ElapsedMicroseconds all returned the same value, "
            + "so the reading is quantised to a millisecond or coarser; a frame-long search "
            + "budget cannot be expressed at that resolution.");
    }

    // 微秒读数与毫秒读数必须同源：微秒除以一千不早于毫秒。
    //
    // 允许"早于"是给实现留的余量（毫秒读数是另一次取样），但不允许反过来差出一个数量级——
    // 那说明两个读数来自不同的表。
    [Fact]
    public void MicrosecondsAndMillisecondsShareOneTimebase()
    {
        IClock clock = new Clock();
        var micros = clock.ElapsedMicroseconds;
        var millis = clock.ElapsedMs;

        Assert.True(micros >= 0, $"ElapsedMicroseconds must never be negative, got {micros}.");
        Assert.True(
            micros / 1_000 >= millis - 1,
            $"ElapsedMicroseconds ({micros}) and ElapsedMs ({millis}) disagree by more than a "
            + "rounding step, so they are not readings of the same stopwatch.");
    }

    // 换算必须对**大 ticks** 也给正数。
    //
    // 朴素式 `ticks * 1_000_000 / frequency` 在 uptime 约 10.68 天（10MHz QPC）时越过 long 上限：
    // 乘积从 +9.22e18 翻成 -9.22e18，读数变成负数。它仍然单调，所以不会"永久算错"，
    // 但一条 deadline 的构造与判定只要跨过那次翻转，就会拿到一个荒谬的剩余预算。
    // 这条测试用远小于真实 uptime 的 ticks 直接打到那一段。
    [Theory]
    [InlineData(1_000_000L)]              // 1 秒 @ 1MHz
    [InlineData(86_400_000_000L)]         // 1 天 @ 1MHz
    [InlineData(200_000_000_000L)]        // 约 2315 天 @ 1MHz，远超朴素式的溢出点
    [InlineData(9_000_000_000_000_000L)]  // 贴近 long 上限
    public void TheConversionStaysPositiveAtLargeTickCounts(long ticks)
    {
        const long frequency = 1_000_000L;
        var micros = Clock.MicrosecondsOf(ticks, frequency);

        Assert.True(
            micros > 0,
            $"MicrosecondsOf({ticks}, {frequency}) returned {micros}; a non-positive reading at a "
            + "large tick count is the overflow the naive ticks*1000000/frequency form produces.");
    }

    // 小刻度上必须与朴素式逐点相等——防的是"为了不溢出而改到另一个错的算式"。
    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(1L, 1L)]
    [InlineData(999L, 999L)]
    [InlineData(1_000_000L, 1_000_000L)]
    [InlineData(123_456_789L, 123_456_789L)]
    public void TheConversionMatchesTheObviousAnswerAtSmallScales(long ticks, long expected)
    {
        Assert.Equal(expected, Clock.MicrosecondsOf(ticks, 1_000_000L));
    }
}
