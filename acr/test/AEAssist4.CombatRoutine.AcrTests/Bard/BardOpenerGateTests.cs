using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 起手期望剩下的唯一落点：药水时点（起手是配置项，训练只产出"第 N 拍开完团辅" + "要不要喝药"）。
///
/// <para>
/// 压制三件自增伤的那个用法已随位策略一起删除：候选域不再有"压到第几拍"的过滤，
/// 开窗时机由时间轴与候选收益回答。这里只钉"这一段喝不喝"。
/// </para>
/// </summary>
public sealed class BardOpenerGateTests
{
    /// <summary>没有起手期望时不算活跃、不算过期，药水照喝。</summary>
    [Fact]
    public void WithoutAnExpectationTheGateIsInactive()
    {
        var gate = BardOpenerGate.None;
        Assert.False(gate.IsActive);
        Assert.False(gate.IsExpired);
        Assert.True(gate.AllowsPotion);
    }

    /// <summary>序数读不到（0）时不算活跃：缺失读数不能被当成"刚开打第一拍"。</summary>
    [Fact]
    public void AMissingOrdinalIsNeverActive()
    {
        var gate = new BardOpenerGate(targetBurstGcd: 3, ordinal: 0);
        Assert.False(gate.IsActive);
        Assert.True(gate.AllowsPotion);
    }

    /// <summary>过了目标拍就整段解除：起手被打断时继续等一个不会来的拍等于整场不开爆发。</summary>
    [Fact]
    public void AfterTheTargetGcdTheGateIsExpired()
        => Assert.True(new BardOpenerGate(targetBurstGcd: 3, ordinal: 4).IsExpired);

    /// <summary>
    /// 药水：默认这一段要喝；声明不喝时压满整段起手爆发窗（目标拍起 8 拍），窗过了第一瓶落在下一个窗头。
    ///
    /// <para>
    /// 压制终点是"第一个爆发窗走完"而不是"目标拍"——`BardPotionRule` 本来就要求双团辅已落地才喝，
    /// 而那正好发生在目标拍，压到目标拍等于没压。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePotionOnlyWaitsWhenTheOpenerSaysSo()
    {
        Assert.True(new BardOpenerGate(targetBurstGcd: 3, 1).AllowsPotion);
        Assert.False(new BardOpenerGate(targetBurstGcd: 3, 1, usePotion: false).AllowsPotion);
        // 目标拍那一格仍然压着（这正是压制有意义的地方）。
        Assert.False(new BardOpenerGate(targetBurstGcd: 3, 3, usePotion: false).AllowsPotion);
        // 起手爆发窗的最后一拍仍压，再往后一拍放行。
        Assert.False(new BardOpenerGate(targetBurstGcd: 3, 11, usePotion: false).AllowsPotion);
        Assert.True(new BardOpenerGate(targetBurstGcd: 3, 12, usePotion: false).AllowsPotion);
        Assert.True(BardOpenerGate.None.AllowsPotion);
    }
}
