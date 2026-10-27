using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 敌人的**可行动性**（<c>docs/contracts/planner-v1.md</c> "状态"：每个字段带来源与置信度）。
///
/// <para>
/// 契约要求状态字段分三档来源（观测 / 自己施加 / 跨帧推断）与四档置信度。
/// 这些档位不是标注，而是**能不能用来判死的开关**：估计值（<see cref="PlanFactConfidence.Estimated"/>）
/// 是跨帧推出来的，可以拿来排序候选，但拿它去证明"这一发打得到"就是把猜测当证据。
/// </para>
/// <para>
/// 复审指出 <see cref="PlanEnemySlot.IsActionable"/> 当年只要求"不是完全的未知"，
/// 于是 <c>Estimated</c> 也能通过——这里把那条缝钉死：只有
/// <see cref="PlanFactConfidence.Measured"/> 与 <see cref="PlanFactConfidence.Exact"/> 算数。
/// </para>
/// </summary>
public sealed class PlanEnemySlotTests
{
    // 造一个"其余条件都满足、只有 Stamp 可变"的槽位。
    private static PlanEnemySlot Actionable(PlanFactStamp stamp) => new()
    {
        Identity = PlanTargetId.For(objectId: 4_000u, lifecycleOrdinal: 1),
        Hp = 80_000,
        MaxHp = 100_000,
        HasKnownHp = true,
        IsTargetable = true,
        IsInvulnerable = false,
        Stamp = stamp
    };

    /// <summary>
    /// **复审 #9 的核心断言**：<see cref="PlanFactConfidence.Estimated"/> 的敌人**不可行动**。
    /// 估计值不是证据——拿它判硬可行性会让"这一发打得到"变成猜测。
    /// </summary>
    [Fact]
    public void EstimatedEnemyIsNotActionable()
    {
        var slot = Actionable(PlanFactStamp.Estimated);

        Assert.False(slot.IsActionable);
        // 但它仍然"已知"：可以被排序、可以被报给上层。两件事必须分开。
        Assert.True(slot.Stamp.IsKnown);
        Assert.False(slot.Stamp.IsReliable);
    }

    /// <summary>只有可靠档（<see cref="PlanFactConfidence.Measured"/> / <see cref="PlanFactConfidence.Exact"/>）才可行动。</summary>
    [Theory]
    [InlineData(nameof(PlanFactStamp.Observed), true)]
    [InlineData(nameof(PlanFactStamp.Applied), true)]
    [InlineData(nameof(PlanFactStamp.Estimated), false)]
    [InlineData(nameof(PlanFactStamp.Unknown), false)]
    public void OnlyReliableStampsAreActionable(string stampName, bool expected)
    {
        var stamp = stampName switch
        {
            nameof(PlanFactStamp.Observed) => PlanFactStamp.Observed,
            nameof(PlanFactStamp.Applied) => PlanFactStamp.Applied,
            nameof(PlanFactStamp.Estimated) => PlanFactStamp.Estimated,
            _ => PlanFactStamp.Unknown
        };

        Assert.Equal(expected, Actionable(stamp).IsActionable);
    }

    /// <summary>可选中/不免疫/槽位已用 三个条件缺一不可（都不能被"高置信度"顶替）。</summary>
    [Fact]
    public void AllHardConditionsAreRequired()
    {
        var untargetable = Actionable(PlanFactStamp.Applied);
        untargetable.IsTargetable = false;
        Assert.False(untargetable.IsActionable);

        var invulnerable = Actionable(PlanFactStamp.Applied);
        invulnerable.IsInvulnerable = true;
        Assert.False(invulnerable.IsActionable);

        var unused = Actionable(PlanFactStamp.Applied);
        unused.Identity = PlanTargetId.None;
        Assert.False(unused.IsActionable);

        // 三个条件都满足 + 可靠档 → 可行动。
        Assert.True(Actionable(PlanFactStamp.Applied).IsActionable);
    }

    /// <summary>未初始化的槽位（零值）不可行动：零值的 Stamp 就是 <see cref="PlanFactStamp.Unknown"/>。</summary>
    [Fact]
    public void DefaultSlotIsNotActionable()
    {
        var slot = default(PlanEnemySlot);

        Assert.False(slot.IsUsed);
        Assert.False(slot.IsActionable);
        Assert.Equal(PlanFactStamp.Unknown, slot.Stamp);
    }

    /// <summary>同一 ObjectId 的新生命周期是两个不同槽位：旧快照不跟着新身体走。</summary>
    [Fact]
    public void NewLifecycleIsADifferentSlot()
    {
        var old = Actionable(PlanFactStamp.Observed);
        var next = Actionable(PlanFactStamp.Observed);
        next.Identity = old.Identity.NextLifecycle();

        Assert.NotEqual(old.Identity, next.Identity);
        Assert.Equal(old.Identity.ObjectId, next.Identity.ObjectId);
        Assert.Equal(old.Identity.LifecycleOrdinal + 1, next.Identity.LifecycleOrdinal);
    }
}
