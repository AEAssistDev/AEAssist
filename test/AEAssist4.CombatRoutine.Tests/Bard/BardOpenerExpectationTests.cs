using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 起手期望（§9 Step 1）：三套起手只差一个"第几拍开双团辅"，其余全是性质。
///
/// <para>
/// 这里钉两件事：**目标拍**（双团辅只在那里）与**猛者窗口**（前一拍或再前一拍）。
/// 不钉"第几步打哪个动作"——那正是 §9 要删掉的东西，钉它等于把序列又写回来一遍。
/// </para>
/// </summary>
public class BardOpenerExpectationTests
{
    [Theory]
    [InlineData("opener.2g100", 2)]
    [InlineData("opener.3g100", 3)]
    [InlineData("opener.4g100", 4)]
    public void EachOpenerDeclaresTheGcdThatCarriesTheParty(string key, byte target)
    {
        var expectation = BardOpenerExpectation.For(key);
        Assert.True(expectation.IsActive);
        Assert.Equal(target, expectation.TargetBurstGcd);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("opener.1g100")]
    public void AnUnknownOpenerMeansNoExpectation(string? key)
    {
        var expectation = BardOpenerExpectation.For(key);
        Assert.False(expectation.IsActive);
        Assert.Equal(BardOpenerExpectation.None, expectation);
        Assert.False(expectation.PartyBuffsDueAt(1));
        Assert.False(expectation.RagingStrikesDueAt(1));
        Assert.False(expectation.IsExpiredAt(99));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    public void ThreeGAlwaysOpensThePartyOnTheThirdGcd(int ordinal, bool due)
        => Assert.Equal(due, BardOpenerExpectation.For("opener.3g100").PartyBuffsDueAt(ordinal));

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void ThreeGRagingStrikesHasTwoWindowsAheadOfTheParty(int ordinal, bool due)
        => Assert.Equal(due, BardOpenerExpectation.For("opener.3g100").RagingStrikesDueAt(ordinal));

    [Fact]
    public void TwoGRagingStrikesHasOnlyTheWindowBeforeTheParty()
    {
        var expectation = BardOpenerExpectation.For("opener.2g100");
        Assert.True(expectation.RagingStrikesDueAt(1));
        Assert.False(expectation.RagingStrikesDueAt(2));
        Assert.True(expectation.PartyBuffsDueAt(2));
    }

    [Fact]
    public void FourGRagingStrikesSitsInTheTwoWindowsBeforeTheParty()
    {
        var expectation = BardOpenerExpectation.For("opener.4g100");
        Assert.False(expectation.RagingStrikesDueAt(1));
        Assert.True(expectation.RagingStrikesDueAt(2));
        Assert.True(expectation.RagingStrikesDueAt(3));
        Assert.False(expectation.RagingStrikesDueAt(4));
        Assert.True(expectation.PartyBuffsDueAt(4));
    }

    [Fact]
    public void TheExpectationExpiresOnlyAfterItsOwnGcd()
    {
        var expectation = BardOpenerExpectation.For("opener.3g100");
        Assert.False(expectation.IsExpiredAt(3));
        Assert.True(expectation.IsExpiredAt(4));
    }

    [Fact]
    public void TheOrdinalSubtractsTheOpenerBaseBecauseTheCycleCounterNeverResets()
    {
        // 战斗第 100 个 GCD 周期开起手：第 1 拍是 100、目标那拍是 102。
        Assert.Equal(1, BardOpenerExpectation.OrdinalOf(100, 100));
        Assert.Equal(3, BardOpenerExpectation.OrdinalOf(102, 100));
        // 未知基址 -> 0（消费方据此判"这条读数不存在"）。
        Assert.Equal(0, BardOpenerExpectation.OrdinalOf(102, -1));
        // 计数比基址还小（读到了另一场战斗的计数）：夹到 1，不产生负序数。
        Assert.Equal(1, BardOpenerExpectation.OrdinalOf(7, 100));
    }

    [Fact]
    public void ThePhaseAndTheTargetAreDifferentStates()
    {
        var idle = new PlannerState();
        var running = idle;
        running.OpenerPhase = 1;
        running.OpenerTargetBurstGcd = 3;

        Assert.False(idle.ValueEquals(in running));

        var done = running;
        done.OpenerPhase = 2;
        Assert.False(running.ValueEquals(in done));

        var sameTargetOtherPhase = running;
        Assert.True(running.ValueEquals(in sameTargetOtherPhase));
    }
}
