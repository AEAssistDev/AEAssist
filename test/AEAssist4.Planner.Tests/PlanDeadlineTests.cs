using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **按截止时刻搜索的预算与停止原因**（P5 第一项的前提）。
///
/// <para>
/// 这组测试钉两件事，它们都是"实时性"那一行必过门能否被诚实回答的前提：
/// </para>
/// <list type="number">
/// <item><description>**时间可以注入**，于是"到点必须停"是可断言的，而不是"大概"；</description></item>
/// <item><description>**停止原因可分**，于是"没时间了"不会被报成"这就是最好的"。</description></item>
/// </list>
/// </summary>
public sealed class PlanDeadlineTests
{
    /// <summary>
    /// **每次读时钟都推进 ⇒ 一定会在截止时刻停下**，且停下时知道自己是超时。
    ///
    /// <para>
    /// 判据不止"停了"：还要 `IsExpired` 为真、`RemainingMicroseconds` 已经不为正。
    /// 只断言"循环退出"会漏掉"退出了但原因是别的"。
    /// </para>
    /// </summary>
    [Fact]
    public void AClockThatAdvancesOnEveryReadWillExpire()
    {
        // 每次读推进 3 us，预算 30 us ⇒ 第 10 次读之后到期。
        var clock = new FakeClock { MicrosecondsPerRead = 3 };
        var deadline = PlanDeadline.After(clock, 30);

        var reads = 0;
        while (deadline.HasBudget && reads < 1_000)
            reads++;

        Assert.True(reads < 1_000, "the loop must terminate on the deadline, not on the guard");
        Assert.True(deadline.IsExpired);
        Assert.True(deadline.RemainingMicroseconds <= 0);

        // **不要断言具体读数**：`ElapsedMicroseconds` 自己也会读时钟，于是读它会推进它。
        // 这种断言看似精确，实际是在测量"我读了几次"，与"到期判定对不对"无关。
        // 真正要钉的是行为：预算耗尽 ⇒ 到期，且用掉的量已经达到预算。
        Assert.True(deadline.ElapsedMicroseconds >= 30);
    }

    /// <summary>
    /// **零预算立刻到期**——"没有预算"不能被当成"无限预算"。
    ///
    /// <para>
    /// 这是一个很容易反向的默认值：把"没设置"实现成"不限制"会让一次配置遗漏变成
    /// 一帧卡死。所以 <c>budget &lt;= 0</c> 必须是**立刻停**。
    /// </para>
    /// </summary>
    [Fact]
    public void AZeroOrNegativeBudgetExpiresImmediately()
    {
        Assert.True(PlanDeadline.After(new FakeClock(), 0).IsExpired);
        Assert.True(PlanDeadline.After(new FakeClock(), -5).IsExpired);
    }

    /// <summary>
    /// **不推进的时钟下预算一直可用**——这排除"到期判定本身写成了恒真"。
    /// </summary>
    [Fact]
    public void AClockThatNeverAdvancesNeverExpires()
    {
        var deadline = PlanDeadline.After(new FakeClock(), 1_000);
        for (var index = 0; index < 100; index++)
            Assert.True(deadline.HasBudget);

        Assert.False(deadline.IsExpired);
    }

    /// <summary>
    /// **只有"穷尽"能当完整结论。** 其余三档都是"有界搜索的结果"。
    ///
    /// <para>
    /// 这条是整套实时性读数诚实性的地基：若 <see cref="PlanSearchStopReason.Deadline"/>
    /// 也算完整，那"到点停下"就会被读成"搜完了"，而两者对能否采用这个方案含义完全相反。
    /// </para>
    /// </summary>
    [Fact]
    public void OnlyExhaustionCountsAsACompleteConclusion()
    {
        Assert.True(PlanSearchStopReason.Exhausted.IsComplete());

        Assert.False(PlanSearchStopReason.Deadline.IsComplete());
        Assert.False(PlanSearchStopReason.NodeBudget.IsComplete());
        Assert.False(PlanSearchStopReason.Depth.IsComplete());
        Assert.False(PlanSearchStopReason.None.IsComplete());
    }

    /// <summary>
    /// **每一档都有各自可读的名字**，不能有两条映射到同一个字符串——
    /// 否则读数里分不出来，等于没有分档。
    /// </summary>
    [Fact]
    public void EveryStopReasonHasItsOwnName()
    {
        var reasons = Enum.GetValues<PlanSearchStopReason>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reason in reasons)
        {
            var name = reason.Describe();
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.DoesNotContain(name, "unknown", StringComparison.Ordinal);
            Assert.True(names.Add(name), $"{reason} shares the name '{name}' with another reason");
        }

        Assert.Equal(reasons.Length, names.Count);
    }

    /// <summary>
    /// **宿主注入的时钟按毫秒换算成微秒**，且起点归零。
    ///
    /// <para>
    /// 这一层不自己起表（分析器 `AEAS0008` 禁止直接 `Stopwatch.StartNew`，帧内要用
    /// `SampledAtMs`、帧外要用宿主 `IClock`），所以它只是把宿主读数**换算**过来。
    /// 判据：构造时归零，随后按毫秒增量 ×1000 走。
    /// </para>
    /// </summary>
    [Fact]
    public void TheHostClockConvertsMillisecondsAndStartsAtZero()
    {
        var nowMs = 1_000L;
        var clock = new HostMonotonicClock(() => nowMs);

        // 构造即以当时的读数为原点 —— 绝对值无意义，只用于求差。
        Assert.Equal(0, clock.ElapsedMicroseconds);

        nowMs += 7;
        Assert.Equal(7_000, clock.ElapsedMicroseconds);
    }

    /// <summary>**缺少时间源必须抛**，不能静默退化成零预算或无限预算。</summary>
    [Fact]
    public void AMissingClockIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new HostMonotonicClock(null!));
        Assert.Throws<ArgumentNullException>(() => new HostMicrosecondClock(null!));
        Assert.Throws<ArgumentNullException>(() => PlanDeadline.After(null!, 100));
    }

    /// <summary>
    /// **宿主注入的微秒时钟按原样使用，不乘一千**，且起点归零。
    ///
    /// <para>
    /// 这个类之所以存在：帧内的搜索预算必须能在一帧中途到期，而宿主能给的亚帧读数
    /// 已经是**微秒**。用 <see cref="HostMonotonicClock"/> 接它会把读数放大一千倍，
    /// 预算看起来永远用不完——两个类收的是同一个 `Func&lt;long&gt;`，编译器分不出对错，
    /// 所以判据必须落在行为上：喂 7 微秒就得走 7 微秒。
    /// </para>
    /// </summary>
    [Fact]
    public void TheMicrosecondHostClockDoesNotScaleWhatItIsGiven()
    {
        var nowMicroseconds = 5_000_000L;
        var clock = new HostMicrosecondClock(() => nowMicroseconds);

        // 构造即以当时的读数为原点 —— 绝对值无意义，只用于求差。
        Assert.Equal(0, clock.ElapsedMicroseconds);

        nowMicroseconds += 7;
        Assert.Equal(7, clock.ElapsedMicroseconds);

        // 反向钉住：走 1 毫秒就是 1000 微秒，而不是 1 或 1_000_000。
        nowMicroseconds += 1_000;
        Assert.Equal(1_007, clock.ElapsedMicroseconds);
    }

    /// <summary>
    /// **时间与节点预算是两件事**：注入的时钟能让搜索在**任何**节点数上停下，
    /// 不受节点预算约束。
    ///
    /// <para>
    /// 这条挡住"把时间预算偷偷换成节点预算"的实现——那样一来
    /// "按截止时刻搜索"就只是改了名字，而实测节点数与耗时的关系是**非线性**的
    /// （20/60/200 节点 ⇒ 1.1/3.8/19.8 倍耗时），换算根本不成立。
    /// </para>
    /// </summary>
    [Fact]
    public void TimeBudgetIsIndependentOfAnyNodeCount()
    {
        // 每次读推进 10 us，预算 50 us ⇒ 大约 5 次读就到期；与节点数无关。
        var clock = new FakeClock { MicrosecondsPerRead = 10 };
        var deadline = PlanDeadline.After(clock, 50);

        var ticks = 0;
        while (!deadline.IsExpired && ticks < 1_000)
            ticks++;

        Assert.InRange(ticks, 1, 6);
        Assert.True(deadline.ElapsedMicroseconds >= 50);
    }
}
