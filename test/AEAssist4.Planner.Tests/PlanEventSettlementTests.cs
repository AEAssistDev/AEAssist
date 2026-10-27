using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **同刻事件结算顺序**与"不同刻不合并"（<c>docs/contracts/planner-v1.md</c> "时间与时钟"）。
///
/// <para>
/// 契约把"同一毫秒内按 <c>(到期时刻, 事件种类序, 来源序号)</c> 全序结算"写成**契约**而不是实现细节，
/// 理由是它真的会改变结论：同一刻"GCD 转好"与"状态到期"的先后，决定本刻能不能续上一发；
/// 而同刻"旧身体消失、新身体出现"的先后决定目标身份会不会被误判成同一个 CONTINUOUS 目标。
/// </para>
/// <para>
/// <see cref="PlanEventOrder"/> 的顺序表本身已有边界测试；这里补的是两件此前完全没测的事：
/// 同刻多事件**真的按那个序排出来**，以及两个不同时刻的 oGCD **没有被合并成一个时刻**。
/// </para>
/// </summary>
public sealed class PlanEventSettlementTests
{
    // 一次搜索用的候选缓冲。
    private static PlanAction[] Buffer() => new PlanAction[64];

    /// <summary>
    /// 同刻多事件按 <see cref="PlanEventOrder"/> 的序结算：
    /// 合成的排序键在同一个到期时刻上排出的结果必须与契约序一致。
    /// </summary>
    [Fact]
    public void SameInstantEventsSettleInContractOrder()
    {
        const long atMs = 2_500;

        // 契约序：ActionConfirmed(1) → GcdReady(5) → BuffExpired(8) → ObligationDeadline(14) → WaitBoundary(15)。
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.ActionConfirmed, PlanEventKind.GcdReady));
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.GcdReady, PlanEventKind.BuffExpired));
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.BuffExpired, PlanEventKind.ObligationDeadline));
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.ObligationDeadline, PlanEventKind.WaitBoundary));

        // 故意逆序送入，排序后必须回到契约序。
        var keys = new[]
        {
            PlanEventOrder.Key(atMs, PlanEventKind.WaitBoundary, 0),
            PlanEventOrder.Key(atMs, PlanEventKind.ObligationDeadline, 0),
            PlanEventOrder.Key(atMs, PlanEventKind.BuffExpired, 0),
            PlanEventOrder.Key(atMs, PlanEventKind.GcdReady, 0),
            PlanEventOrder.Key(atMs, PlanEventKind.ActionConfirmed, 0)
        };
        PlanEventOrder.Sort(keys);

        Assert.Equal(PlanEventKind.ActionConfirmed, keys[0].Kind);
        Assert.Equal(PlanEventKind.GcdReady, keys[1].Kind);
        Assert.Equal(PlanEventKind.BuffExpired, keys[2].Kind);
        Assert.Equal(PlanEventKind.ObligationDeadline, keys[3].Kind);
        Assert.Equal(PlanEventKind.WaitBoundary, keys[4].Kind);
        Assert.Equal(PlanEventOrder.KindCount, PlanEventOrder.KindsInOrder.Length);
    }

    /// <summary>
    /// 同刻同种类的两个事件按**来源序号**排：这是三元组里最后那一维的用处
    /// （两个敌人同刻消失时，"按表里的顺序"必须是一个确定的事实，而不是取决于比较实现）。
    /// </summary>
    [Fact]
    public void SameInstantSameKindIsOrderedBySourceOrdinal()
    {
        const long atMs = 4_000;

        var keys = new[]
        {
            PlanEventOrder.Key(atMs, PlanEventKind.EnemyDisappeared, sourceOrdinal: 2),
            PlanEventOrder.Key(atMs, PlanEventKind.EnemyDisappeared, sourceOrdinal: 1)
        };
        PlanEventOrder.Sort(keys);

        Assert.Equal(1, keys[0].SourceOrdinal);
        Assert.Equal(2, keys[1].SourceOrdinal);
        // 两个键不相等：来源序号真的参与比较，不是被忽略的装饰。
        Assert.NotEqual(keys[0], keys[1]);
    }

    /// <summary>到期时刻不同的两个键永不相等，哪怕种类与来源都相同（"不同刻不合并"的键级保证）。</summary>
    [Fact]
    public void DifferentInstantKeysNeverCollide()
    {
        var earlier = PlanEventOrder.Key(500, PlanEventKind.GcdReady, 0);
        var later = PlanEventOrder.Key(1_000, PlanEventKind.GcdReady, 0);

        Assert.NotEqual(earlier, later);
        Assert.True(earlier.CompareTo(later) < 0);
        Assert.True(later.CompareTo(earlier) > 0);
    }

    /// <summary>
    /// **两个不同时刻的 oGCD 不会被合并**：动画锁 500ms 意味着两发 oGCD 生效在 0 与 500，
    /// 各自的 <c>effectiveAtMs</c> 必须不同。
    ///
    /// <para>
    /// 若把两个动作合并成一个时刻，第二发的收益会落在错的时刻上（窗口加成、DoT 快照都按生效时刻算），
    /// 而这类错在总收益上往往看不出来——所以必须在生效时刻这一层断言。
    /// </para>
    /// </summary>
    [Fact]
    public void TwoOgcdsLandOnDistinctInstants()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 10, Kind = PlanActionKind.Ogcd, GcdMs = 0, Potency = 50f }],
            horizonMs: 2_000);

        var trigger = PlanAction.Of(10, PlanActionKind.Ogcd, PlanTarget.Self);
        var start = kernel.CreateStart();

        Assert.True(kernel.Apply(start, trigger, out var afterFirst, out var firstEffectiveAtMs));
        Assert.True(kernel.Apply(afterFirst, trigger, out var afterSecond, out var secondEffectiveAtMs));

        // 手算：第一发生效于 0 并推进 500ms 动画锁；第二发生效于 500。
        Assert.Equal(0, firstEffectiveAtMs);
        Assert.Equal(0, start.NowMs);
        Assert.Equal(500, afterFirst.NowMs);
        Assert.Equal(500, secondEffectiveAtMs);
        Assert.Equal(1_000, afterSecond.NowMs);

        // 两个生效时刻是不同的时刻——没有被合并。
        Assert.NotEqual(firstEffectiveAtMs, secondEffectiveAtMs);

        // 对应的事件键也必须是两个不同的键，且按时刻排序。
        var firstKey = PlanEventOrder.Key(firstEffectiveAtMs, PlanEventKind.AnimationLockEnded, 0);
        var secondKey = PlanEventOrder.Key(secondEffectiveAtMs, PlanEventKind.AnimationLockEnded, 0);
        Assert.NotEqual(firstKey, secondKey);
        Assert.True(PlanEventOrder.Compare(firstKey, secondKey) < 0);
    }

    /// <summary>
    /// 推进落在**下一个真实事件**上：GCD 还剩 1200ms 时推进必须到 1200（而不是原地不动，
    /// 也不是一步跨到视界），事件种类是 <see cref="PlanEventKind.GcdReady"/>。
    /// </summary>
    [Fact]
    public void AdvanceToNextEventLandsOnTheNextPendingEvent()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);

        var start = kernel.CreateStart();
        // 手动摆一个"GCD 还在转"的状态：ToyKernel 每次 Apply 之后 GCD 都是就绪的，
        // 所以只有手动设置才能造出"有未来事件"的局面。
        start.GcdRemainingMs = 1_200;

        Assert.True(kernel.AdvanceToNextEvent(start, 5_000, out var advanced, out var atMs));

        Assert.Equal(1_200, advanced.NowMs);
        Assert.Equal(1_200, atMs.DueAtMs);
        Assert.Equal(PlanEventKind.GcdReady, atMs.Kind);
        Assert.True(advanced.NowMs > start.NowMs);
        Assert.True(advanced.NowMs <= 5_000);
        Assert.False(kernel.IsTerminal(advanced, 5_000));
    }

    /// <summary>
    /// 下一个事件**越过视界**时推进被裁到视界，且种类变成
    /// <see cref="PlanEventKind.WaitBoundary"/>（派生事件）。
    /// </summary>
    [Fact]
    public void AdvancingPastTheHorizonClampsAndMarksWaitBoundary()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);

        var start = kernel.CreateStart();
        start.GcdRemainingMs = 20_000; // 下一个 GCD 远在视界之外。

        Assert.True(kernel.AdvanceToNextEvent(start, 5_000, out var advanced, out var atMs));

        Assert.Equal(5_000, advanced.NowMs);
        Assert.Equal(5_000, atMs.DueAtMs);
        Assert.Equal(PlanEventKind.WaitBoundary, atMs.Kind);
        Assert.True(kernel.IsTerminal(advanced, 5_000));
    }

    /// <summary>未知到期时刻的事件不许进队列：排在"不知道什么时候"的事件会让事件驱动推进失去意义。</summary>
    [Fact]
    public void UnknownDueInstantCannotEnterTheQueue()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PlanEventOrder.Key(PlannerClock.UnknownMs, PlanEventKind.GcdReady));
    }

    /// <summary>oracle 在需要多发生效时刻的机制上仍然给出可证最优（推进语义与搜索口径一致）。</summary>
    [Fact]
    public void OracleWorksAcrossMultipleDistinctInstants()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 10, Kind = PlanActionKind.Ogcd, GcdMs = 0, Potency = 50f }],
            horizonMs: 1_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 1_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        // 两发生效于 0 与 500，各 50 = 100；第三发要到 1500（越过视界）。
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.Equal(2, result.Steps.Length);
    }
}
