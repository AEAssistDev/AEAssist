using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 亚帧读数的判据：它必须真的比毫秒细、换算不能溢出且不能倒退、契约层必须原样转发。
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
    // 朴素式 `ticks * 1_000_000 / frequency` 的读数是**每一段都跳一下的锯齿**：周期
    // 2^64 / 1_000_000 个 tick，本机 10MHz QPC 下约 21.35 天，第一次越界在 tick 9 223 372 036 854。
    // 过了第一个周期也不会自己好，所以"正数"是这一段唯一能低成本判的性质。
    //
    // 三个刻度要区别对待（下面那条注释按**实际算过**的写，不再估）：
    //   · 1e6 与 8.64e10：朴素式不溢出，它们只验"正常刻度上别算错"；
    //   · 2e11：朴素式的乘积 2e17 仍远小于 long.MaxValue，**也拦不住**，同样只验正常刻度；
    //   · 9e15：乘积 9e21 越界，**这一条才是真正打中溢出的那条**。
    [Theory]
    [InlineData(1_000_000L)]              // 1 秒 @ 1MHz
    [InlineData(86_400_000_000L)]         // 1 天 @ 1MHz
    [InlineData(200_000_000_000L)]        // 2.315 天 @ 1MHz（不是溢出处：乘积 2e17 < 9.22e18）
    [InlineData(9_000_000_000_000_000L)]  // 乘积 9e21 越界 —— 唯一打中溢出的刻度
    public void TheConversionStaysPositiveAtLargeTickCounts(long ticks)
    {
        const long frequency = 1_000_000L;
        var micros = Clock.MicrosecondsOf(ticks, frequency);

        Assert.True(
            micros > 0,
            $"MicrosecondsOf({ticks}, {frequency}) returned {micros}; a non-positive reading at a "
            + "large tick count is the overflow the naive ticks*1000000/frequency form produces.");
    }

    // 单调性必须在朴素式翻转的那个 tick 上仍然成立。
    //
    // 上面那条只判"正负"，所以它看不见更糟的一种退化：读数在翻转处**倒退**。1MHz 下
    // ticks = 9 223 372 036 854 读到 +9 223 372 036 854，下一个 tick 读到 -9 223 372 036 854，
    // 一次倒退 18 446 744 073 708 微秒；10MHz 下同样是 922 337 203 685 → -922 337 203 685。
    // 一旦如此，跨过翻转的那一次 `截止 - 现在` 会被夸大成二十几天，`IsExpired` 恒为假。
    // 所以这条要判的是**不倒退**，而不只是"还是正数"。
    [Fact]
    public void TheConversionNeverGoesBackwardsAcrossTheTickCountWhereTheNaiveFormFlips()
    {
        const long frequency = 1_000_000L;

        // 朴素式的乘积 = ticks * 1_000_000，越过 long.MaxValue 的临界点。
        const long flip = long.MaxValue / 1_000_000L;
        Assert.Equal(9_223_372_036_854L, flip);

        var previous = Clock.MicrosecondsOf(flip - 2, frequency);
        for (var ticks = flip - 1; ticks <= flip + 3; ticks++)
        {
            var micros = Clock.MicrosecondsOf(ticks, frequency);
            Assert.True(
                micros >= previous,
                $"MicrosecondsOf went backwards at ticks={ticks}: {previous} then {micros}. "
                + "A negative reading that also decreases is worse than a negative reading: every "
                + "deadline built before the flip would report a huge positive remaining budget.");
            previous = micros;
        }

        // 1MHz 上两级换算是恒等的，逐点对上才说明它不是靠某个巧合躲过去的。
        for (var ticks = flip - 2; ticks <= flip + 3; ticks++)
        {
            Assert.Equal(ticks, Clock.MicrosecondsOf(ticks, frequency));
        }
    }

    // 契约层那个 provider 必须是**转发**微秒，不是把毫秒乘一千。
    //
    // 这一条不能靠容器里的断言：模拟环境的 `IClock` 是虚拟时钟，它的微秒读数本来就等于
    // "毫秒 × 1000"，于是"转发"与"把毫秒乘一千"在那个容器里给出同一个数（变异实测：
    // 把 provider 改成 `clock.ElapsedMs * 1_000L`，容器里那条断言仍然全绿）。
    // 所以这里用一个微秒读数**不是**毫秒整数倍的替身，让两种实现分道扬镳。
    [Fact]
    public void TheProviderForwardsMicrosecondsInsteadOfRescalingMilliseconds()
    {
        var clock = new FractionalClock();
        ICombatRoutineClock routine = new CombatRoutineClockProvider(clock);

        Assert.Equal(1_234_567L, routine.ElapsedMicroseconds);

        // 毫秒读数在这里是 1_234，乘一千会得到 1_234_000 —— 差 567，足够分开两种实现。
        Assert.Equal(1_234_567L, clock.ElapsedMicroseconds);
        Assert.Equal(1_234L, clock.ElapsedMs);
    }

    // **预算时钟必须来自环境时钟之外的那一个。**
    //
    // 这条钉的是 R3.2 之前整整一轮的真实缺陷：provider 注入的是 `IClock`，而模拟环境把
    // `IClock` 换成只随 `world.Advance()` 前进的虚拟时钟 ⇒ 一次 `PlanDeadlineSearch.Run`
    // 内部读数恒定 ⇒ `PlanDeadline.IsExpired` 恒假 ⇒ `Deadline` 这一档**结构上不可达**。
    // 静态断言：provider 的构造参数类型必须是 `IComputeClock`——把它改回 `IClock`，这条编译失败，
    // 而运行期没有任何读数能区分（那正是上一轮没被发现的原因）。
    [Fact]
    public void TheProviderIsBuiltOnTheComputeClockAndNotOnTheEnvironmentClock()
    {
        var parameters = typeof(CombatRoutineClockProvider).GetConstructors().Single().GetParameters();

        Assert.Equal([typeof(IComputeClock)], parameters.Select(parameter => parameter.ParameterType));
        Assert.DoesNotContain(typeof(IClock), parameters.Select(parameter => parameter.ParameterType));
    }

    // 微秒读数刻意不落在毫秒边界上。
    private sealed class FractionalClock : IClock, IComputeClock
    {
        public long ElapsedMs => 1_234L;

        public long ElapsedMicroseconds => 1_234_567L;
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
