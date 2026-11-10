using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 起手期望的落点（用户 2026-11-10：起手是配置项，训练只产出"第 N 拍开完团辅"+ "要不要喝药"）。
///
/// <para>
/// 这里钉的是**压制区间**，不是序列：目标拍之前压住、目标拍及以后放行、过了目标拍一律放行。
/// 三个动作的允许窗不同（猛者要包住 15 秒双团辅，所以更早），但都不写"第几步打哪个"。
/// </para>
/// </summary>
public sealed class BardOpenerGateTests
{
    private static readonly int RagingStrikes = (int)BardActions.Of(BardAction.RagingStrikes).CanonicalId;
    private static readonly int BattleVoice = (int)BardActions.Of(BardAction.BattleVoice).CanonicalId;
    private static readonly int RadiantFinale = (int)BardActions.Of(BardAction.RadiantFinale).CanonicalId;
    private static readonly int BurstShot = (int)BardActions.Of(BardAction.BurstShot).CanonicalId;

    /// <summary>没有起手期望时一个动作都不压：与没有这条规则逐位相同。</summary>
    [Fact]
    public void WithoutAnExpectationNothingIsHeld()
    {
        var gate = BardOpenerGate.None;
        Assert.False(gate.IsActive);
        Assert.False(gate.IsExpired);
        Assert.False(gate.Holds(RagingStrikes));
        Assert.False(gate.Holds(BattleVoice));
        Assert.False(gate.Holds(RadiantFinale));
        Assert.True(gate.AllowsPotion);
    }

    /// <summary>双团辅只在目标拍放行：之前每一拍都压，目标拍与之后都放。</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void PartyBuffsAreHeldUntilTheirTargetGcd(int ordinal, bool held)
    {
        var gate = new BardOpenerGate(targetBurstGcd: 3, ordinal);
        Assert.Equal(held, gate.Holds(BattleVoice));
        Assert.Equal(held, gate.Holds(RadiantFinale));
    }

    /// <summary>
    /// 猛者的允许窗是 `[max(1, target − 2), target − 1]`：3G 起手下第 1、2 拍都可以开，
    /// 第 3 拍（双团辅那一拍）已经晚了——再开就包不住那 15 秒。
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void RagingStrikesOpensTwoGcdsAheadOfTheParty(int ordinal, bool held)
        => Assert.Equal(held, new BardOpenerGate(targetBurstGcd: 3, ordinal).Holds(RagingStrikes));

    /// <summary>2G 起手只有一拍提前量：第 1 拍就要能开猛者，第 2 拍不行。</summary>
    [Fact]
    public void TwoGLeavesOnlyOneGcdForRagingStrikes()
    {
        Assert.False(new BardOpenerGate(targetBurstGcd: 2, 1).Holds(RagingStrikes));
        Assert.True(new BardOpenerGate(targetBurstGcd: 2, 2).Holds(RagingStrikes));
    }

    /// <summary>过了目标拍就整段解除：起手被打断时继续等一个不会来的拍等于整场不开爆发。</summary>
    [Fact]
    public void AfterTheTargetGcdEverythingIsReleased()
    {
        var gate = new BardOpenerGate(targetBurstGcd: 3, ordinal: 4);
        Assert.True(gate.IsExpired);
        Assert.False(gate.HoldsRagingStrikes);
        Assert.False(gate.HoldsPartyBuffs);
        Assert.False(gate.Holds(RagingStrikes));
        Assert.False(gate.Holds(BattleVoice));
    }

    /// <summary>序数读不到（0）时一律不压：缺失读数不能被当成"刚开打第一拍"。</summary>
    [Fact]
    public void AMissingOrdinalNeverHoldsAnything()
    {
        var gate = new BardOpenerGate(targetBurstGcd: 3, ordinal: 0);
        Assert.False(gate.IsActive);
        Assert.False(gate.Holds(RagingStrikes));
        Assert.False(gate.Holds(BattleVoice));
    }

    /// <summary>除三件自带增伤之外的动作一概不压：起手期望不是序列，它不管载荷与填充。</summary>
    [Fact]
    public void TheGateOnlyKnowsTheThreeOwnBuffs()
        => Assert.False(new BardOpenerGate(targetBurstGcd: 3, ordinal: 1).Holds(BurstShot));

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
