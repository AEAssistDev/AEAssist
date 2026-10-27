using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 同刻事件**总序**（<c>docs/contracts/planner-v1.md</c> "时间与时钟"）：
/// <c>(到期时刻, 事件种类序, 来源序号)</c> 三元全序。
///
/// <para>
/// 这是整个内核最容易被"顺手改一下"破坏的一处：顺序错了不会编译失败，只会让某些同刻情形
/// 静默算错（刷新与到期同时发生、确认与 DoT 跳同刻、等待边界抢在机制事件之前）。
/// 所以这里逐项钉住序，并对每个分量单独写"仅靠它就够判先后"的用例。
/// </para>
/// </summary>
public sealed class PlanEventOrderTests
{
    /// <summary>种类的声明顺序就是结算序，且 <see cref="PlanEventOrder.KindsInOrder"/> 与枚举逐项一致。</summary>
    [Fact]
    public void KindOrderTableMatchesEnum()
    {
        var kinds = PlanEventOrder.KindsInOrder;
        Assert.Equal(PlanEventOrder.KindCount, kinds.Length);
        for (var index = 0; index < kinds.Length; index++)
            Assert.Equal(index, PlanEventOrder.OrderOf(kinds[index]));
    }

    /// <summary>枚举里没有漏掉任何一个值：总数与表长相同（加了枚举忘了加表会当场红）。</summary>
    [Fact]
    public void EveryEnumValueAppearsExactlyOnce()
    {
        var seen = new int[PlanEventOrder.KindCount];
        foreach (var kind in PlanEventOrder.KindsInOrder)
            seen[(int)kind]++;
        foreach (var count in seen)
            Assert.Equal(1, count);
    }

    /// <summary>第一个分量：到期时刻不同，早的在前，与种类无关。</summary>
    [Fact]
    public void DueTimeDominatesKind()
    {
        var earlier = new PlanEventKey(1_000, PlanEventKind.WaitBoundary, 99);
        var later = new PlanEventKey(1_001, PlanEventKind.CombatTerminal, 0);
        Assert.True(earlier < later);
        Assert.True(later > earlier);
        Assert.True(earlier.CompareTo(later) < 0);
    }

    /// <summary>第二个分量：同刻时按种类序，字节值小者先。</summary>
    [Fact]
    public void KindBreaksTiesAtSameInstant()
    {
        var confirmed = new PlanEventKey(1_000, PlanEventKind.ActionConfirmed, 5);
        var expired = new PlanEventKey(1_000, PlanEventKind.BuffExpired, 0);
        // 确认（1）早于到期（8）：确认晚到不得判机制失败，也不得触发重复补招。
        Assert.True(confirmed < expired);
    }

    /// <summary>第三个分量：时刻与种类都相同时才轮到来源序号，且它必须能拆开两发 oGCD。</summary>
    [Fact]
    public void SourceOrdinalBreaksFinalTie()
    {
        var first = new PlanEventKey(1_000, PlanEventKind.StatusApplied, 1);
        var second = new PlanEventKey(1_000, PlanEventKind.StatusApplied, 2);
        Assert.True(first < second);
        Assert.False(first.Equals(second));
    }

    /// <summary>三元组完全相同时才算相等事件。</summary>
    [Fact]
    public void IdenticalTriplesCompareEqual()
    {
        var left = new PlanEventKey(2_500, PlanEventKind.GcdReady, 3);
        var right = new PlanEventKey(2_500, PlanEventKind.GcdReady, 3);
        Assert.Equal(0, left.CompareTo(right));
        Assert.True(left <= right);
        Assert.True(left >= right);
        Assert.False(left < right);
    }

    /// <summary>刷新早于到期：同刻发生"续期"与"到期"时，续期先结算，不能把一次续期算成两跳。</summary>
    [Fact]
    public void RefreshPrecedesExpiry()
    {
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.StatusApplied, PlanEventKind.BuffExpired));
        Assert.False(PlanEventOrder.Precedes(PlanEventKind.BuffExpired, PlanEventKind.StatusApplied));
    }

    /// <summary>确认早于一切到期类：本地确认晚到不得判机制失败。</summary>
    [Fact]
    public void ConfirmationPrecedesAllExpiries()
    {
        foreach (var kind in new[] { PlanEventKind.BuffExpired, PlanEventKind.DotTick })
            Assert.True(PlanEventOrder.Precedes(PlanEventKind.ActionConfirmed, kind));
    }

    /// <summary>DoT 跳伤早于义务截止：截止前的最后一跳不能被义务判定吞掉。</summary>
    [Fact]
    public void DotTickPrecedesObligationDeadline()
    {
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.DotTick, PlanEventKind.ObligationDeadline));
    }

    /// <summary>敌人出现早于消失：同刻"旧身体消失、新身体出现"按先出现再消失结算。</summary>
    [Fact]
    public void EnemyAppearsBeforeItDisappears()
    {
        Assert.True(PlanEventOrder.Precedes(PlanEventKind.EnemyAppeared, PlanEventKind.EnemyDisappeared));
    }

    /// <summary>等待边界排在最后：派生事件不许抢在真实机制事件之前。</summary>
    [Fact]
    public void WaitBoundaryIsLast()
    {
        var last = PlanEventOrder.KindsInOrder[^1];
        Assert.Equal(PlanEventKind.WaitBoundary, last);
        foreach (var kind in PlanEventOrder.KindsInOrder)
        {
            if (kind == PlanEventKind.WaitBoundary)
                continue;
            Assert.True(PlanEventOrder.Precedes(kind, PlanEventKind.WaitBoundary));
        }
    }

    /// <summary>战斗终止最先：已经结束的战斗不该再结算任何后续事件。</summary>
    [Fact]
    public void CombatTerminalIsFirst()
    {
        Assert.Equal(PlanEventKind.CombatTerminal, PlanEventOrder.KindsInOrder[0]);
    }

    /// <summary>排序：一批乱序事件按总序排好（<see cref="PlanEventOrder.Sort"/> 用的是 <see cref="PlanEventKey.CompareTo"/>）。</summary>
    [Fact]
    public void SortProducesTotalOrder()
    {
        Span<PlanEventKey> events =
        [
            new(2_000, PlanEventKind.GcdReady, 0),
            new(1_000, PlanEventKind.WaitBoundary, 0),
            new(1_000, PlanEventKind.CombatTerminal, 0),
            new(1_000, PlanEventKind.DotTick, 7),
            new(1_000, PlanEventKind.DotTick, 2)
        ];

        PlanEventOrder.Sort(events);

        Assert.Equal(1_000, events[0].DueAtMs);
        Assert.Equal(PlanEventKind.CombatTerminal, events[0].Kind);
        Assert.Equal(PlanEventKind.DotTick, events[1].Kind);
        Assert.Equal(2, events[1].SourceOrdinal);
        Assert.Equal(7, events[2].SourceOrdinal);
        Assert.Equal(PlanEventKind.WaitBoundary, events[3].Kind);
        Assert.Equal(2_000, events[4].DueAtMs);
    }

    /// <summary>未知到期时刻不许进队：排在"不知道什么时候"的事件会让事件驱动推进失去意义。</summary>
    [Fact]
    public void UnknownDueTimeCannotEnterQueue()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanEventOrder.Key(PlannerClock.UnknownMs, PlanEventKind.GcdReady));
        Assert.Equal(500, PlanEventOrder.Key(500, PlanEventKind.GcdReady).DueAtMs);
    }

    /// <summary>到期/未到期的键上判定。</summary>
    [Fact]
    public void KeyElapsedPredicates()
    {
        var key = new PlanEventKey(1_000, PlanEventKind.GcdReady, 0);
        Assert.True(key.HasElapsedAt(1_000));
        Assert.False(key.HasElapsedAt(999));
        Assert.True(key.IsAfter(999));
        Assert.False(key.IsAfter(1_000));
    }
}
