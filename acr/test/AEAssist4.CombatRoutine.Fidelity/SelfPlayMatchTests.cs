using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 自对弈判决（R3）：两条尺子的分工。
//
// 钉三件事：威力涨但伤害跌的候选必须被拒（严格版 G2）；威力持平、伤害变好才是对齐收益该走的路；
// 伤害中位为 0 不算"更好"（严格大于 0 才过）。
public sealed class SelfPlayMatchTests
{
    [Fact]
    public void AWeakChallengerFailsThePotencyGate()
    {
        var match = SelfPlayJudge.Decide("challenger", "opponent", Eval([-5, -4, -3], [10, 20, 30]));

        Assert.False(match.Potency.Passed);
        Assert.True(match.Damage.Passed);
        Assert.False(match.Accepted);
        Assert.Contains("potency", match.Potency.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AChallengerThatTradesDamageForPotencyIsRejected()
    {
        var match = SelfPlayJudge.Decide("challenger", "opponent", Eval([5, 6, 7], [-10, -20, -30]));

        Assert.True(match.Potency.Passed);
        Assert.False(match.Damage.Passed);
        Assert.False(match.Accepted);
        Assert.Contains("damage", match.Damage.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void FlatPotencyWithMoreDamageIsAccepted()
    {
        var match = SelfPlayJudge.Decide("challenger", "opponent", Eval([0, 0, 0], [10, 20, 30]));

        Assert.True(match.Potency.Passed);
        Assert.True(match.Damage.Passed);
        Assert.True(match.Accepted);
    }

    [Fact]
    public void FlatDamageIsNotEnough()
    {
        var match = SelfPlayJudge.Decide("challenger", "opponent", Eval([1, 2, 3], [0, 0, 0]));

        Assert.True(match.Potency.Passed);
        Assert.False(match.Damage.Passed);
        Assert.False(match.Accepted);
    }

    [Fact]
    public void TheVerdictReportsBothMedians()
    {
        var match = SelfPlayJudge.Decide("challenger", "opponent", Eval([2, 4, 6], [100, 200, 300]));

        Assert.Contains("median=4", match.Potency.Detail, StringComparison.Ordinal);
        Assert.Contains("median=200", match.Damage.Detail, StringComparison.Ordinal);
        Assert.Equal("challenger", match.Challenger);
        Assert.Equal("opponent", match.Opponent);
    }

    private static SearchEval Eval(double[] potencyDeltas, double[] damageDeltas) =>
        new(
            "reference",
            potencyDeltas.Length,
            PairedDelta.Of(potencyDeltas.Select(delta => delta / 1000d).ToList()),
            PairedDelta.Of(potencyDeltas),
            PairedDelta.Of(damageDeltas),
            0);
}
